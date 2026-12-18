#requires -Version 5.1
<#
.SYNOPSIS
  团结引擎 ULF 许可静默续期（无前台弹窗）。

.DESCRIPTION
  背景：团结引擎个人版是「权益永久、激活态滚动 3 天」，官方口径为每 3 天至少登录一次
  Tuanjie Hub 保持激活，超过 3 天需在 Hub 重新获取（免费）。实测（2026-12-19）：
    - 启动一次 Tuanjie Hub 即会刷新 C:\ProgramData\Tuanjie\Tuanjie_lic.ulf 的 StopDate；
    - Tuanjie.Licensing.Client.exe --update-ulf 需要 accessToken / 账号密码；
    - Tuanjie.Licensing.Client.exe --syncEntitlements 报缺 licensingServiceBaseUrl。
  因此本脚本采用「需要时才隐藏启动 Hub，等 ULF 刷新后立即关闭」的方式续期。

  逻辑：
    1. 读 ULF 的 StopDate / UpdateDate；为稳妥起见，同时按本地时与 UTC 解释并取更早者；
    2. 剩余 > 阈值（默认 48h）→ 记日志退出，不做任何事；
    3. Hub 已在运行 → 不动它（避免把已有窗口抢到前台），仅记录；
    4. 否则以 -WindowStyle Hidden 启动 Hub，轮询 ULF mtime / StopDate 最多等 90s；
    5. 刷新成功 → 优雅关闭本次启动的 Hub 进程；失败 → 记日志并以非 0 退出。

  退出码：0=已刷新或无需处理；3=未到阈值跳过；1=刷新失败。

.PARAMETER ThresholdHours
  剩余有效期低于该小时数才触发续期，默认 48。

.PARAMETER Force
  忽略阈值强制走一次刷新流程（用于手动验证）。

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File tools\tuanjie-license-refresh.ps1
#>
[CmdletBinding()]
param(
    [double]$ThresholdHours = 48,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$UlfPath     = 'C:\ProgramData\Tuanjie\Tuanjie_lic.ulf'
$HubExe      = 'C:\Program Files\Tuanjie Hub\Tuanjie Hub.exe'
$LogDir      = Join-Path $PSScriptRoot '..\.temp'
$LogFile     = Join-Path $LogDir 'tuanjie-license-refresh.log'
$WaitSeconds = 90

function Write-Log {
    param([string]$Message)
    $line = '{0}  {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
    if (-not (Test-Path $LogDir)) { New-Item -ItemType Directory -Path $LogDir -Force | Out-Null }
    Add-Content -Path $LogFile -Value $line -Encoding UTF8
}

function Get-UlfDates {
    $text = Get-Content -Path $UlfPath -Raw -Encoding UTF8
    $stop = [regex]::Match($text, '<StopDate\s+Value="([^"]+)"').Groups[1].Value
    $upd  = [regex]::Match($text, '<UpdateDate\s+Value="([^"]+)"').Groups[1].Value
    if ([string]::IsNullOrWhiteSpace($stop)) { throw 'ULF 中未找到 StopDate' }

    # 同一字符串分别按本地时与 UTC 解析，取更早的到期时间（保守口径）。
    $candidates = @()
    foreach ($raw in @($stop)) {
        $dto = [DateTimeOffset]::Parse($raw)
        $candidates += $dto.DateTime
        $candidates += $dto.ToUniversalTime().DateTime
    }
    $earliest = ($candidates | Sort-Object | Select-Object -First 1)
    return [pscustomobject]@{
        StopDateRaw   = $stop
        UpdateDateRaw = $upd
        EarliestLocal = $earliest
        FileMtimeUtc  = (Get-Item $UlfPath).LastWriteTimeUtc
    }
}

try {
    if (-not (Test-Path $UlfPath)) { throw "未找到 ULF：$UlfPath" }

    $info = Get-UlfDates
    $remainingHours = ($info.EarliestLocal - (Get-Date)).TotalHours
    Write-Log ("check stopDate={0} updateDate={1} remainingHours={2:N1}" -f $info.StopDateRaw, $info.UpdateDateRaw, $remainingHours)

    if (-not $Force -and $remainingHours -gt $ThresholdHours) {
        Write-Log 'skip: 剩余充足，无需续期'
        exit 3
    }

    $existing = @(Get-Process -Name 'Tuanjie Hub' -ErrorAction SilentlyContinue)
    if ($existing.Count -gt 0 -and -not $Force) {
        Write-Log ('skip: Hub 已在运行(PID {0})，不抢占前台' -f ($existing.Id -join ','))
        exit 0
    }

    $before = $info.FileMtimeUtc
    Write-Log 'launch: 隐藏启动 Tuanjie Hub'
    $started = @(Start-Process -FilePath $HubExe -WindowStyle Hidden -PassThru)

    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $refreshed = $false
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 3
        if (-not (Test-Path $UlfPath)) { continue }
        $nowMtime = (Get-Item $UlfPath).LastWriteTimeUtc
        if ($nowMtime -gt $before.AddSeconds(2)) { $refreshed = $true; break }
        $fresh = Get-UlfDates
        if ($fresh.FileMtimeUtc -gt $before.AddSeconds(2)) { $refreshed = $true; break }
    }

    # 只关闭本次启动的进程；已有进程不动。
    foreach ($p in $started) {
        $proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
        if ($proc) {
            $null = $proc.CloseMainWindow()
            Start-Sleep -Seconds 2
            if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
        }
    }

    if ($refreshed) {
        $after = Get-UlfDates
        Write-Log ('ok: 已刷新 stopDate={0} remainingHours={1:N1}' -f $after.StopDateRaw, ($after.EarliestLocal - (Get-Date)).TotalHours)
        exit 0
    }

    Write-Log 'fail: 等待 90s 未见 ULF 更新'
    exit 1
}
catch {
    Write-Log ('error: {0}' -f $_.Exception.Message)
    exit 1
}
