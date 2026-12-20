# Windows 端实机录屏：启动玩家包 -> 把窗口固定到左上角 1280x720 客户区并置顶 -> gdigrab 抓客户区 -> ffmpeg 落 mp4。
# 用法（PowerShell 7）：
#   pwsh -File <本脚本> -Exe <ShenzhenEbikeSim.exe> -Tag windows-city -GameArgs "-city","-cityauto" -Seconds 75
# 说明：只读运行构建产物，不修改游戏；录制期间游戏窗口会置顶盖住屏幕 1 分钟左右，请勿操作鼠标键盘。
param(
  [Parameter(Mandatory=$true)][string]$Exe,
  [Parameter(Mandatory=$true)][string]$Tag,
  [string]$OutDir = "E:\深圳电鸡模拟器\验收\M0\录屏视觉审查-20261219\raw",
  [string[]]$GameArgs = @(),
  [int]$Seconds = 80,
  [int]$Warmup = 8,
  [int]$Fps = 30,
  [int]$ClientW = 1280,
  [int]$ClientH = 720
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$mp4 = Join-Path $OutDir "$Tag.mp4"
$log = Join-Path $OutDir "$Tag.game.log"
if (Test-Path $mp4) { Remove-Item $mp4 -Force }
if (Test-Path $log) { Remove-Item $log -Force }

Add-Type @"
using System;
using System.Runtime.InteropServices;
public struct RECT { public int Left, Top, Right, Bottom; }
public struct POINT { public int X, Y; }
public class W32 {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
"@
[W32]::SetProcessDPIAware() | Out-Null   # 本进程按物理像素取窗口矩形（系统缩放 150% 时不做虚拟化）

$full = @("-screen-fullscreen", "0", "-screen-width", "$ClientW", "-screen-height", "$ClientH", "-popupwindow", "-logFile", $log) + $GameArgs
$p = Start-Process -FilePath $Exe -ArgumentList $full -PassThru
$sw = [Diagnostics.Stopwatch]::StartNew()
$h = [IntPtr]::Zero
while ($sw.Elapsed.TotalSeconds -lt 40) {
  Start-Sleep -Milliseconds 400
  $p.Refresh()
  if ($p.HasExited) { throw "游戏进程提前退出，exit=$($p.ExitCode)" }
  $h = $p.MainWindowHandle
  if ($h -ne [IntPtr]::Zero -and [W32]::IsWindowVisible($h)) { break }
}
if ($h -eq [IntPtr]::Zero) { Stop-Process -Id $p.Id -Force; throw "40 s 内没有出现游戏窗口" }

# 把客户区固定为 ClientW x ClientH 物理像素，移到 (0,0)，并置顶
$wr = New-Object RECT; $cr = New-Object RECT
[W32]::GetWindowRect($h, [ref]$wr) | Out-Null; [W32]::GetClientRect($h, [ref]$cr) | Out-Null
$bw = ($wr.Right - $wr.Left) - ($cr.Right - $cr.Left)
$bh = ($wr.Bottom - $wr.Top) - ($cr.Bottom - $cr.Top)
[W32]::ShowWindow($h, 9) | Out-Null   # SW_RESTORE
[W32]::SetWindowPos($h, [IntPtr](-1), 0, 0, $ClientW + $bw, $ClientH + $bh, 0x0040) | Out-Null   # HWND_TOPMOST | SWP_SHOWWINDOW
[W32]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Seconds $Warmup
$p.Refresh()
if ($p.HasExited) { throw "游戏在预热阶段退出，exit=$($p.ExitCode)" }

$rc = New-Object RECT; $pt = New-Object POINT
[W32]::GetClientRect($h, [ref]$rc) | Out-Null
[W32]::ClientToScreen($h, [ref]$pt) | Out-Null
$w = $rc.Right - $rc.Left; $ht = $rc.Bottom - $rc.Top
$w = $w - ($w % 2); $ht = $ht - ($ht % 2)
Write-Output "window client rect (physical px): x=$($pt.X) y=$($pt.Y) w=$w h=$ht"

$dur = $Seconds + 2
$ffArgs = "-hide_banner -loglevel error -y -f gdigrab -framerate $Fps -offset_x $($pt.X) -offset_y $($pt.Y) -video_size ${w}x${ht} -i desktop -t $dur -c:v libx264 -preset ultrafast -crf 18 -pix_fmt yuv420p `"$mp4`""
$ff = Start-Process -FilePath "ffmpeg" -ArgumentList $ffArgs -PassThru -WindowStyle Hidden
Start-Sleep -Seconds $Seconds
$still = -not $p.HasExited
if ($still) { try { $p.CloseMainWindow() | Out-Null } catch {}; Start-Sleep -Milliseconds 1000; if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force } }
$ff.WaitForExit()
$info = [ordered]@{ tag = $Tag; exe = $Exe; args = $full; startedAt = (Get-Date).ToString('o'); seconds = $Seconds; window = @{ x = $pt.X; y = $pt.Y; w = $w; h = $ht }; mp4 = $mp4; gameAliveAtEnd = $still; ffmpegExit = $ff.ExitCode }
$info | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 (Join-Path $OutDir "$Tag.meta.json")
Write-Output ($info | ConvertTo-Json -Compress)