# 线 A：单独重跑 play-smoke（持锁）
$ErrorActionPreference = 'Continue'
$root = 'E:\深圳电鸡模拟器'
Set-Location $root
$ev = '验收\M0\Web模型精度-20261220'
$lock = '验收\M0\.gpu-lock'
Set-Content -LiteralPath $lock -Value "lineA-play-smoke $(Get-Date -Format o)"
try {
  Add-Content -LiteralPath "$ev\regress-all.log" -Value "=== play-smoke(rerun) start $(Get-Date -Format 'HH:mm:ss') ==="
  & node "web/checks/play-smoke.cjs" *> "$ev\regress-play-smoke.log"
  $code = $LASTEXITCODE
  Add-Content -LiteralPath "$ev\regress-all.log" -Value "=== play-smoke(rerun) exit=$code end $(Get-Date -Format 'HH:mm:ss') ==="
} finally {
  Remove-Item -LiteralPath $lock -ErrorAction SilentlyContinue
}