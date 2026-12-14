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

param(
    # 默认工程目录 = 本脚本所在 Tools 的上一级（…/game）。
    [string]$Project = (Split-Path -Parent $PSScriptRoot),
    # 第三方程序集（URP / TextMeshPro 等）从哪个工程的 Library\ScriptAssemblies 取。
    # worktree 自己没有 Library（被 gitignore），留空则自动指向仓库主工程 game\。
    [string]$RefProject = '',
    [string]$EditorRoot = 'D:\Program Files\Tuanjie 2022.3.62t20\Editor',
    [string]$Out = "$env:TEMP\ebike-compile-check",
    # 只编译这几个目录下的脚本（可覆盖，用来单独验证某个子集）
    [string[]]$Only = @()
)

$ErrorActionPreference = 'Stop'

$managed   = Join-Path $EditorRoot 'Data\Managed'
$unityEng  = Join-Path $managed 'UnityEngine'
$roslyn    = Join-Path $EditorRoot 'Data\DotNetSdkRoslyn\csc.dll'
$dotnet    = Join-Path $EditorRoot 'Data\NetCoreRuntime\dotnet.exe'

foreach ($p in @($managed, $unityEng, $roslyn, $dotnet)) {
    if (-not (Test-Path $p)) { throw "缺少依赖：$p" }
}

New-Item -ItemType Directory -Force -Path $Out | Out-Null

# ---- 收集引用 ----
$refs = New-Object System.Collections.Generic.List[string]

# BCL：apiCompatibilityLevel=6 对应 .NET Standard 2.1，用编辑器自带的参考程序集。
$netStandard = Join-Path $EditorRoot 'Data\NetStandard\ref\2.1.0\netstandard.dll'
if (Test-Path $netStandard) { $refs.Add($netStandard) }

Get-ChildItem $unityEng -Filter '*.dll' | ForEach-Object { $refs.Add($_.FullName) }
foreach ($n in @('UnityEditor.dll', 'UnityEditor.CoreModule.dll', 'UnityEngine.dll', 'UnityEngine.CoreModule.dll')) {
    $p = Join-Path $managed $n
    if (Test-Path $p) { $refs.Add($p) }
}
# 工程内已编译的第三方程序集（URP / TextMeshPro 等），从 Library 的 ScriptAssemblies 取。
if (-not $RefProject) {
    if ($Project -match '\\\.worktrees\\') {
        # worktree 布局：<repo>/.worktrees/<name>/game → 第三方程序集去 <repo>/game 取
        $repoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $Project))
        $RefProject = Join-Path $repoRoot 'game'
    }
    else {
        $RefProject = $Project
    }
}
$lib = Join-Path $RefProject 'Library\ScriptAssemblies'
if (-not (Test-Path $lib)) {
    throw "找不到第三方程序集目录：$lib。先用编辑器构建一次主工程，或用 -RefProject 指定已构建过的工程。"
}
Write-Host "[CHECK] 引用程序集来源：$lib"
Get-ChildItem $lib -Filter '*.dll' | Where-Object {
    $_.Name -notlike 'Assembly-CSharp*' -and $_.Name -notlike '*.pdb'
} | ForEach-Object { $refs.Add($_.FullName) }
$refs = $refs | Sort-Object -Unique

# ---- 源文件 ----
$runtime = Get-ChildItem (Join-Path $Project 'Assets\Scripts') -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue
$editor  = Get-ChildItem (Join-Path $Project 'Assets\Editor') -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue

# 只把「无 asmdef 祖先」的脚本当作预定义程序集（Assembly-CSharp / Editor）源文件；
# 带 asmdef 的模块目录由 Unity 分别编译，其产物已作为引用从 Library\ScriptAssemblies 取，
# 同名类型若再编入预定义程序集会触发 CS0433。
function Test-HasAsmdefAncestor([string]$file) {
    $dir = Split-Path -Parent $file
    while ($dir -and $dir.StartsWith((Join-Path $Project 'Assets'))) {
        if (Test-Path (Join-Path $dir '*.asmdef')) { return $true }
        $dir = Split-Path -Parent $dir
    }
    return $false
}
$runtime = $runtime | Where-Object { -not (Test-HasAsmdefAncestor $_.FullName) }
$editor  = $editor  | Where-Object { -not (Test-HasAsmdefAncestor $_.FullName) }

if ($Only.Count -gt 0) {
    $runtime = $runtime | Where-Object { $Only -contains 'runtime' }
    $editor  = $editor  | Where-Object { $Only -contains 'editor' }
}

$defs = 'UNITY_2022_3_OR_NEWER;UNITY_EDITOR;UNITY_EDITOR_WIN;UNITY_STANDALONE_WIN;UNITY_64;ENABLE_LEGACY_INPUT_MANAGER;'

function Invoke-Csc {
    param([string[]]$Sources, [string]$OutDll, [string]$Defines, [string]$Label, [string[]]$ExtraRefs = @())

    # 日志走 stderr，避免被返回值赋值吞掉。
    [Console]::Error.WriteLine("=== $Label : $($Sources.Count) 个源文件 ===")
    $args = @(
        $roslyn, '/nologo', '/target:library', '/nostdlib+', '/langversion:9.0',
        "/out:`"$OutDll`"", "/define:$Defines", '/warn:0', '/noconfig'
    )
    foreach ($r in ($refs + $ExtraRefs)) { $args += "/r:`"$r`"" }
    foreach ($s in $Sources) { $args += "`"$s`"" }

    & $dotnet $args 2>&1 | ForEach-Object { [Console]::Error.WriteLine($_) }
    if ($LASTEXITCODE -eq 0) { [Console]::Error.WriteLine("[OK] $Label 编译通过"); return $true }
    [Console]::Error.WriteLine("[FAIL] $Label 编译失败（退出码 $LASTEXITCODE）")
    return $false
}

$ok = $true
# 零源文件必须判失败：否则「路径写错导致没编译」会被误读成编译通过。
if (-not $runtime -and -not $editor) {
    [Console]::Error.WriteLine("[FAIL] $Project 下没找到任何 C# 源文件（路径写错了？）")
    exit 1
}
$runtimeDll = Join-Path $Out 'Assembly-CSharp.dll'
if ($runtime) {
    $ok = (Invoke-Csc -Sources $runtime.FullName -OutDll $runtimeDll -Defines $defs -Label 'Runtime (Assembly-CSharp)') -and $ok
}
if ($editor) {
    # 编辑器程序集引用运行期程序集（M0SceneBuilder 要用 RiderController / M0TrafficPool 等）。
    $extra = @()
    if (Test-Path $runtimeDll) { $extra += $runtimeDll }
    $ok = (Invoke-Csc -Sources $editor.FullName -OutDll (Join-Path $Out 'Assembly-CSharp-Editor.dll') -Defines ($defs + 'UNITY_EDITOR;') -Label 'Editor (Assembly-CSharp-Editor)' -ExtraRefs $extra) -and $ok
}

if (-not $ok) { exit 1 }
Write-Host "全部通过" -ForegroundColor Green
exit 0
