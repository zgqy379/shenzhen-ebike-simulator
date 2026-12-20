# 线 A（模型精度 + 城市视觉）回归串行脚本：持 GPU 锁 → 依次跑 5 项 → 释放锁
$ErrorActionPreference = 'Continue'
$root = 'E:\深圳电鸡模拟器'
Set-Location $root
$ev = '验收\M0\Web模型精度-20261220'
$lock = '验收\M0\.gpu-lock'
Set-Content -LiteralPath $lock -Value "lineA-regressions $(Get-Date -Format o)"
try {
  foreach ($n in @('model-precision-review', 'content-visual-review', 'ecology-review', 'iteration-review', 'play-smoke')) {
    Add-Content -LiteralPath "$ev\regress-all.log" -Value "=== $n start $(Get-Date -Format 'HH:mm:ss') ==="
    & node "web/checks/$n.cjs" *> "$ev\regress-$n.log"
    $code = $LASTEXITCODE
    Add-Content -LiteralPath "$ev\regress-all.log" -Value "=== $n exit=$code end $(Get-Date -Format 'HH:mm:ss') ==="
  }
} finally {
  Remove-Item -LiteralPath $lock -ErrorAction SilentlyContinue
  Add-Content -LiteralPath "$ev\regress-all.log" -Value "=== ALL DONE $(Get-Date -Format 'HH:mm:ss') lock removed ==="
}