# 离线 C# 编译检查（不开编辑器）
#
# 用途：本机编辑器被其它任务占用时，用 Roslyn 直接编译 game/ 下的脚本，
# 验证「改动能不能编过」这一层，不涉及运行期行为。
#
# 用法：
#   pwsh -File game/Tools/compile-check.ps1 [-Project <game 目录>] [-Out <输出目录>]
#
# 依赖：团结引擎安装目录下的 Data/Managed 与 Data/DotNetSdkRoslyn。
# 只做只读编译，产物写到临时目录，不碰工程目录。
#
# 2026-12-15 修订：按 .asmdef 分组编译。
# 旧实现把所有 .cs 无条件塞进 Assembly-CSharp，同时又把 Library 里已编译的
# SZDQ.*.dll 作为引用加回去，导致同一类型（如 RoutePlan/RouteSpec）同时存在于
# 两个程序集，触发 CS0433 假报错；即便不报错，也等于抹平了 asmdef 的程序集边界，
# 「全部通过」不再代表真实依赖成立。现在按 asmdef 依赖拓扑逐个编成独立 dll，
# 只有确实没有 asmdef 覆盖的脚本才归入 Assembly-CSharp / Assembly-CSharp-Editor。

param(
    # 默认工程目录 = 本脚本所在 Tools 的上一级（…/game）。
    [string]$Project = (Split-Path -Parent $PSScriptRoot),
    # 第三方程序集（URP / TextMeshPro 等）从哪个工程的 Library\ScriptAssemblies 取。
    # worktree 自己没有 Library（被 gitignore），留空则自动指向仓库主工程 game\。
    [string]$RefProject = '',
    [string]$EditorRoot = 'D:\Program Files\Tuanjie 2022.3.62t20\Editor',
    [string]$Out = "$env:TEMP\ebike-compile-check",
    # 只编译这几个分组（runtime = 运行期程序集，editor = 编辑器程序集），可覆盖，用来单独验证子集
    [string[]]$Only = @()
)

$ErrorActionPreference = 'Stop'

$managed  = Join-Path $EditorRoot 'Data\Managed'
$unityEng = Join-Path $managed 'UnityEngine'
$roslyn   = Join-Path $EditorRoot 'Data\DotNetSdkRoslyn\csc.dll'
$dotnet   = Join-Path $EditorRoot 'Data\NetCoreRuntime\dotnet.exe'

foreach ($p in @($managed, $unityEng, $roslyn, $dotnet)) {
    if (-not (Test-Path $p)) { throw "缺少依赖：$p" }
}

New-Item -ItemType Directory -Force -Path $Out | Out-Null
# 清掉上一轮的产物，避免旧 dll 被当成「已编译」混进引用。
Get-ChildItem $Out -Filter '*.dll' -ErrorAction SilentlyContinue | Remove-Item -Force

$assetsDir = Join-Path $Project 'Assets'

# ---- 1. 解析 asmdef：程序集名、所在目录、引用、meta guid ----
$asmdefFiles = @(Get-ChildItem $assetsDir -Recurse -Filter '*.asmdef' -ErrorAction SilentlyContinue)
$nameToDir   = @{}
$nameToRefs  = @{}
$guidToName  = @{}

foreach ($a in $asmdefFiles) {
    $json = Get-Content $a.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
    $nm = [string]$json.name
    if (-not $nm) { continue }
    $nameToDir[$nm]  = $a.DirectoryName
    $nameToRefs[$nm] = @($json.references | Where-Object { $_ })
    $metaPath = "$($a.FullName).meta"
    if (Test-Path $metaPath) {
        $hit = Select-String -Path $metaPath -Pattern 'guid:\s*([0-9a-f]{32})' | Select-Object -First 1
        if ($hit) { $guidToName[$hit.Matches[0].Groups[1].Value] = $nm }
    }
}
$projectAsmNames = @($nameToDir.Keys)

function Resolve-RefName([string]$r) {
    if ($r -like 'GUID:*') {
        $g = $r.Substring(5)
        if ($guidToName.ContainsKey($g)) { return $guidToName[$g] }
        return ''
    }
    return $r
}

# ---- 2. 收集引用（引擎 + 第三方），排除「本工程 asmdef 自己产出」的同名 dll ----
$refs = New-Object System.Collections.Generic.List[string]

$netStandard = Join-Path $EditorRoot 'Data\NetStandard\ref\2.1.0\netstandard.dll'
if (Test-Path $netStandard) { $refs.Add($netStandard) }

# 部分第三方程序集（如 NUnit 的 net35 版）是按 .NET Framework 的 mscorlib 2.0 编的，
# 直接引用会报 CS0012；用 Unity 自带的 netfx 兼容 shim 兜住这些老程序集。
$netfxShimDir = Join-Path $EditorRoot 'Data\NetStandard\compat\2.1.0\shims\netfx'
if (Test-Path $netfxShimDir) {
    Get-ChildItem $netfxShimDir -Filter '*.dll' | ForEach-Object { $refs.Add($_.FullName) }
}

Get-ChildItem $unityEng -Filter '*.dll' | ForEach-Object { $refs.Add($_.FullName) }
foreach ($n in @('UnityEditor.dll', 'UnityEditor.CoreModule.dll', 'UnityEngine.dll', 'UnityEngine.CoreModule.dll')) {
    $p = Join-Path $managed $n
    if (Test-Path $p) { $refs.Add($p) }
}

if (-not $RefProject) {
    $cand = $Project
    if (-not (Test-Path (Join-Path $cand 'Library\ScriptAssemblies'))) {
        # worktree 自己没有 Library（被 ignore）。无论路径写成正斜杠还是反斜杠，
        # 都靠「向上找带 Library 的 game 目录」定位，不依赖路径字符串形态。
        $probe = $cand
        for ($i = 0; $i -lt 5; $i++) {
            $probe = Split-Path -Parent $probe
            if (-not $probe) { break }
            $g = Join-Path $probe 'game'
            if (Test-Path (Join-Path $g 'Library\ScriptAssemblies')) { $cand = $g; break }
        }
    }
    $RefProject = $cand
}
$lib = Join-Path $RefProject 'Library\ScriptAssemblies'
if (-not (Test-Path $lib)) {
    throw "找不到第三方程序集目录：$lib。先用编辑器构建一次主工程，或用 -RefProject 指定已构建过的工程。"
}
Write-Host "[CHECK] 引用程序集来源：$lib"
Get-ChildItem $lib -Filter '*.dll' | Where-Object {
    $n = [System.IO.Path]::GetFileNameWithoutExtension($_.Name)
    $_.Name -notlike '*.pdb' -and
    $_.Name -notlike 'Assembly-CSharp*' -and
    ($projectAsmNames -notcontains $n)
} | ForEach-Object { $refs.Add($_.FullName) }

# NUnit 不在 Data\Managed 里，测试程序集（SZDQ.Tests.EditMode）需要它。
# 从扩展包目录自动探测，版本号用通配，避免写死。
$nunitHits = @(Get-ChildItem (Join-Path $RefProject 'Library\PackageCache') -Directory -Filter 'com.unity.ext.nunit*' -ErrorAction SilentlyContinue |
    ForEach-Object { Join-Path $_.FullName 'net35\unity-custom\nunit.framework.dll' } |
    Where-Object { Test-Path $_ })
foreach ($p2 in $nunitHits) { $refs.Add($p2) }
if ($nunitHits.Count -eq 0) {
    Write-Host "[WARN] 未找到 nunit.framework.dll，含 EditMode 测试的 asmdef 会因缺引用编译失败。" -ForegroundColor Yellow
}

$refs = $refs | Sort-Object -Unique

# ---- 3. 把每个 .cs 归到「最近的祖先 asmdef 目录」，没有归属的才进 Assembly-CSharp ----
$allCs = @(Get-ChildItem $assetsDir -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue)
$dirsByDepth = @($nameToDir.Values | Sort-Object { $_.Length } -Descending)

$asmSources  = @{}   # asmdef 名 -> List[string]
$looseScript = New-Object System.Collections.Generic.List[string]  # → Assembly-CSharp
$looseEditor = New-Object System.Collections.Generic.List[string]  # → Assembly-CSharp-Editor
$editorDir   = Join-Path $assetsDir 'Editor'

foreach ($f in $allCs) {
    $owner = $null
    foreach ($d in $dirsByDepth) {
        if ($f.DirectoryName -eq $d -or $f.DirectoryName.StartsWith($d + '\')) {
            $owner = $nameToDir.GetEnumerator() | Where-Object { $_.Value -eq $d } |
                     Select-Object -First 1 -ExpandProperty Key
            break
        }
    }
    if ($owner) {
        if (-not $asmSources.ContainsKey($owner)) { $asmSources[$owner] = New-Object System.Collections.Generic.List[string] }
        $asmSources[$owner].Add($f.FullName)
    }
    else {
        if ($f.DirectoryName -eq $editorDir -or $f.DirectoryName.StartsWith($editorDir + '\')) {
            $looseEditor.Add($f.FullName)
        }
        else {
            $looseScript.Add($f.FullName)
        }
    }
}

# ---- 4. 依赖拓扑排序 ----
$visitState = @{}
$order = New-Object System.Collections.Generic.List[string]

function Visit-Asm([string]$n) {
    if ($visitState.ContainsKey($n)) {
        # 已访问（含检测到循环，Unity 本身也不允许循环，这里只避免死循环）
        return
    }
    $visitState[$n] = 'in'
    foreach ($raw in @($nameToRefs[$n])) {
        $r = Resolve-RefName $raw
        if ($r -and $nameToRefs.ContainsKey($r)) { Visit-Asm $r }
    }
    $visitState[$n] = 'done'
    $script:order.Add($n)
}

foreach ($n in $projectAsmNames) { Visit-Asm $n }

# 某程序集的依赖闭包（不含自身）：只把声明过的依赖（含传递依赖）的产物作为引用，
# 不能用「已编译过的全部 dll 一把塞」，那等于绕过 asmdef 边界，B 没引用 A 也能编过。
function Get-DepClosure([string]$n) {
    $seen = @{}
    $stack = New-Object System.Collections.Generic.Stack[string]
    $stack.Push($n)
    while ($stack.Count -gt 0) {
        $cur = $stack.Pop()
        foreach ($raw in @($nameToRefs[$cur])) {
            $r = Resolve-RefName $raw
            if ($r -and $nameToRefs.ContainsKey($r) -and -not $seen.ContainsKey($r)) {
                $seen[$r] = $true
                $stack.Push($r)
            }
        }
    }
    return @($seen.Keys)
}

# ---- 5. 编译 ----
# -Only：只编指定程序集（写 asmdef 名，或 runtime / editor 两个匿名组），
# 被选中项的依赖自动补齐，避免少编依赖导致的假 CS0246。
$canonName = @{}
foreach ($n in $projectAsmNames) { $canonName[$n.ToLower()] = $n }
$mustBuild = @{}
if ($Only.Count -gt 0) {
    foreach ($o in $Only) {
        $key = $o.ToLower()
        if ($canonName.ContainsKey($key)) {
            $orig = $canonName[$key]
            foreach ($d in (Get-DepClosure $orig)) { $mustBuild[$d.ToLower()] = $true }
            $key = $orig.ToLower()
        }
        $mustBuild[$key] = $true
    }
}
function Test-NeedBuild([string]$n) {
    if ($mustBuild.Count -eq 0) { return $true }
    return $mustBuild.ContainsKey($n.ToLower())
}

$defs = 'UNITY_2022_3_OR_NEWER;UNITY_EDITOR;UNITY_EDITOR_WIN;UNITY_STANDALONE_WIN;UNITY_64;ENABLE_LEGACY_INPUT_MANAGER;'
$built = New-Object System.Collections.Generic.List[string]
$builtMap = @{}   # asmdef 名 -> 产物 dll
$ok = $true
$compiledGroups = 0

function Invoke-Csc {
    param([string[]]$Sources, [string]$OutDll, [string]$Defines, [string]$Label, [string[]]$ExtraRefs = @())

    # 日志走 stderr，避免被返回值赋值吞掉。
    [Console]::Error.WriteLine("=== $Label : $($Sources.Count) 个源文件 ===")
    $cargs = @(
        $roslyn, '/nologo', '/target:library', '/nostdlib+', '/langversion:9.0',
        "/out:`"$OutDll`"", "/define:$Defines", '/warn:0', '/noconfig'
    )
    $allRefs = @($script:refs) + @($ExtraRefs) | Where-Object { $_ } | Sort-Object -Unique
    foreach ($r in $allRefs) { $cargs += "/r:`"$r`"" }
    foreach ($s in $Sources) { $cargs += "`"$s`"" }

    & $dotnet $cargs 2>&1 | ForEach-Object { [Console]::Error.WriteLine($_) }
    if ($LASTEXITCODE -eq 0) { [Console]::Error.WriteLine("[OK] $Label 编译通过"); return $true }
    [Console]::Error.WriteLine("[FAIL] $Label 编译失败（退出码 $LASTEXITCODE）")
    return $false
}

# 5a. asmdef 程序集，按拓扑序
foreach ($nm in $order) {
    if (-not (Test-NeedBuild $nm)) {
        [Console]::Error.WriteLine("[SKIP] $nm : 被 -Only 排除")
        continue
    }
    if (-not $asmSources.ContainsKey($nm)) {
        [Console]::Error.WriteLine("[SKIP] $nm : 无源文件")
        continue
    }
    $src = @($asmSources[$nm])
    $outDll = Join-Path $Out "$nm.dll"
    $depRefs = @()
    foreach ($d in (Get-DepClosure $nm)) {
        if ($builtMap.ContainsKey($d)) { $depRefs += $builtMap[$d] }
    }
    $rc = Invoke-Csc -Sources $src -OutDll $outDll -Defines $defs -Label $nm -ExtraRefs $depRefs
    if ($rc) { $built.Add($outDll); $builtMap[$nm] = $outDll } else { $ok = $false }
    $compiledGroups++
}

# 5b. Assembly-CSharp（无 asmdef 覆盖的运行期脚本）
$runtimeDll = Join-Path $Out 'Assembly-CSharp.dll'
if ($looseScript.Count -gt 0 -and (Test-NeedBuild 'runtime')) {
    $rc = Invoke-Csc -Sources @($looseScript) -OutDll $runtimeDll -Defines $defs -Label 'Runtime (Assembly-CSharp)' -ExtraRefs @($built)
    if ($rc) { $built.Add($runtimeDll) } else { $ok = $false }
    $compiledGroups++
}

# 5c. Assembly-CSharp-Editor（无 asmdef 覆盖的编辑器脚本）
if ($looseEditor.Count -gt 0) {
    if (-not (Test-NeedBuild 'editor')) {
        [Console]::Error.WriteLine("[SKIP] Editor (Assembly-CSharp-Editor) : 被 -Only 排除")
    }
    else {
        $extra = @($built)
        if (Test-Path $runtimeDll) { $extra += $runtimeDll }
        $rc = Invoke-Csc -Sources @($looseEditor) -OutDll (Join-Path $Out 'Assembly-CSharp-Editor.dll') `
                         -Defines ($defs + 'UNITY_EDITOR;') -Label 'Editor (Assembly-CSharp-Editor)' -ExtraRefs $extra
        if (-not $rc) { $ok = $false }
        $compiledGroups++
    }
}

# 零源文件必须判失败：否则「路径写错导致没编译」会被误读成编译通过。
if ($compiledGroups -eq 0) {
    [Console]::Error.WriteLine("[FAIL] $Project 下没找到任何可编译的 C# 源文件（路径写错了？）")
    exit 1
}

if (-not $ok) { exit 1 }
Write-Host "全部通过（$compiledGroups 个程序集）" -ForegroundColor Green
exit 0
