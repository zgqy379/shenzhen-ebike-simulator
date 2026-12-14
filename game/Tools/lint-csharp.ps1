# C# 静态自检（不开编辑器）
#
# 挡住这几类在本项目反复出现的问题：
#   1. 文件编码损坏（出现 U+FFFD 替换字符）——曾直接把 Assembly-CSharp-Editor 编译搞挂
#   2. CRLF 换行（AGENTS.md 要求仓库文件统一 LF）
#   3. 硬编码本机绝对路径（E:\、C:\ 之类，换机器就废）
#   4. 在交互式编辑器里调用 EditorApplication.Exit（会把编辑器实例直接杀掉）
#
# 用法：
#   pwsh -File game/Tools/lint-csharp.ps1 [-Project <game 目录>]
#
# 退出码：0 = 无 FAIL（可带 WARN）；1 = 有 FAIL。

param(
    # 默认工程目录 = 本脚本所在 Tools 的上一级（…/game）。
    [string]$Project = (Split-Path -Parent $PSScriptRoot)
)

$ErrorActionPreference = 'Stop'

$files = Get-ChildItem (Join-Path $Project 'Assets') -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue
if (-not $files) { throw "没找到 C# 文件：$Project\Assets" }

$fail = 0
$warn = 0

function Report {
    param([string]$Level, [string]$File, [string]$Msg)
    if ($Level -eq 'FAIL') { $script:fail++; $color = 'Red' } else { $script:warn++; $color = 'Yellow' }
    Write-Host ("[{0}] {1}: {2}" -f $Level, (Resolve-Path -Relative $File), $Msg) -ForegroundColor $color
}

foreach ($f in $files) {
    $bytes = [System.IO.File]::ReadAllBytes($f.FullName)
    $text = [System.Text.Encoding]::UTF8.GetString($bytes)

    if ($text.Contains([char]0xFFFD)) {
        $n = ([regex]::Matches($text, [string][char]0xFFFD)).Count
        Report 'FAIL' $f.FullName "编码损坏：$n 个 U+FFFD 替换字符（多半是中文被写坏）"
    }
    if ($text.Contains("`r`n")) {
        Report 'FAIL' $f.FullName 'CRLF 换行：仓库统一用 LF'
    }

    $lines = $text -split "`n"
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line -match '[A-Za-z]:\\') {
            Report 'WARN' $f.FullName ("第 {0} 行疑似硬编码绝对路径：{1}" -f ($i + 1), $line.Trim())
        }
        if ($line -match 'EditorApplication\.Exit' -and $text -notmatch 'isBatchMode') {
            Report 'WARN' $f.FullName ("第 {0} 行调用 EditorApplication.Exit 且文件里没有 isBatchMode 守卫：交互式编辑器里会直接被杀" -f ($i + 1))
        }
    }
}

Write-Host ("检查 {0} 个 C# 文件：FAIL {1}，WARN {2}" -f $files.Count, $fail, $warn)
if ($fail -gt 0) { exit 1 }
exit 0
