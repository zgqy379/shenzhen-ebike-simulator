# 离线 C# 编译检查（不开编辑器）
#
# 用途：本机编辑器被其它任务占用时，用引擎自带的 Roslyn 直接编译 game/ 下的脚本，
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
    [string]$Out = "$env:TEMP\ebike-compile-check"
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

# 数据底座 + 单测这一组单独编：它不依赖 UnityEngine，
# 用 .NET Framework 4.x 参考程序集 + 真实 nunit.framework.dll 编，
# 既能验语法，也能验 NUnit API 用法（Unity 自带的 nunit 是 net35 的，混 netstandard 会报 mscorlib 冲突）。
$dataSources = @()
foreach ($sub in @('Core', 'Config', 'Save')) {
    $dataSources += Get-ChildItem (Join-Path $Project "Assets\Scripts\$sub") -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue
}
$tests = Get-ChildItem (Join-Path $Project 'Assets\Tests') -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue
$dataSources += $tests

$defs = 'UNITY_2022_3_OR_NEWER;UNITY_EDITOR;UNITY_EDITOR_WIN;UNITY_STANDALONE_WIN;UNITY_64;ENABLE_LEGACY_INPUT_MANAGER;'

function Invoke-Csc {
    param([string[]]$Sources, [string]$OutDll, [string]$Defines, [string]$Label, [string[]]$ExtraRefs = @(), [bool]$UseDefaultRefs = $true)

    # 日志走 stderr，避免被返回值赋值吞掉。
    [Console]::Error.WriteLine("=== $Label : $($Sources.Count) 个源文件 ===")
    $args = @(
        $roslyn, '/nologo', '/target:library', '/nostdlib+', '/langversion:9.0',
        "/out:`"$OutDll`"", "/define:$Defines", '/warn:0', '/noconfig'
    )
    $allRefs = @()
    if ($UseDefaultRefs) { $allRefs += $refs }
    $allRefs += $ExtraRefs
    foreach ($r in $allRefs) { $args += "/r:`"$r`"" }
    foreach ($s in $Sources) { $args += "`"$s`"" }

    & $dotnet $args 2>&1 | ForEach-Object { [Console]::Error.WriteLine($_) }
    if ($LASTEXITCODE -eq 0) { [Console]::Error.WriteLine("[OK] $Label 编译通过"); return $true }
    [Console]::Error.WriteLine("[FAIL] $Label 编译失败（退出码 $LASTEXITCODE）")
    return $false
}

$ok = $true
# 零源文件必须判失败：否则「路径写错导致没编译」会被误读成编译通过。
if (-not $runtime -and -not $editor -and $dataSources.Count -eq 0) {
    [Console]::Error.WriteLine("[FAIL] $Project 下没找到任何 C# 源文件（路径写错了？）")
    exit 1
}

$runtimeDll = Join-Path $Out 'Assembly-CSharp.dll'
if ($runtime) {
    $ok = (Invoke-Csc -Sources $runtime.FullName -OutDll $runtimeDll -Defines $defs -Label 'Runtime (Assets/Scripts)') -and $ok
}
if ($editor) {
    # 编辑器程序集引用运行期程序集（M0SceneBuilder 要用 RiderController / M0TrafficPool 等）。
    $extra = @()
    if (Test-Path $runtimeDll) { $extra += $runtimeDll }
    $ok = (Invoke-Csc -Sources $editor.FullName -OutDll (Join-Path $Out 'Assembly-CSharp-Editor.dll') -Defines ($defs + 'UNITY_EDITOR;') -Label 'Editor (Assets/Editor)' -ExtraRefs $extra) -and $ok
}
if ($dataSources.Count -gt 0) {
    # .NET Framework 4.x 参考程序集（Unity 自带 nunit 是 net35 的，只能配 mscorlib 编）。
    $fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
    $fwRefs = @()
    foreach ($n in @('mscorlib.dll', 'System.dll', 'System.Core.dll')) {
        $p = Join-Path $fw $n
        if (-not (Test-Path $p)) { throw "找不到 .NET Framework 参考程序集：$p" }
        $fwRefs += $p
    }
    $nunit = Join-Path $RefProject 'Library\PackageCache\com.unity.ext.nunit@1.0.6\net35\unity-custom\nunit.framework.dll'
    if (-not (Test-Path $nunit)) { throw "找不到 nunit.framework.dll：$nunit" }
    $fwRefs += $nunit

    $ok = (Invoke-Csc -Sources $dataSources.FullName -OutDll (Join-Path $Out 'SZDQ.DataFoundation.Tests.dll') -Defines 'UNITY_2022_3_OR_NEWER;UNITY_INCLUDE_TESTS;' -Label '数据底座 + 单测 (netfx)' -ExtraRefs $fwRefs -UseDefaultRefs:$false) -and $ok
}

if (-not $ok) { exit 1 }
Write-Host "全部通过" -ForegroundColor Green
exit 0
