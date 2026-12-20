Add-Type -AssemblyName System.Speech
$outDir = 'E:\深圳电鸡模拟器\web\play\assets\voice'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$clips = Get-Content -Raw -Encoding UTF8 'E:\深圳电鸡模拟器\验收\M0\长局路线与体验-20261220\voice\clips.json' | ConvertFrom-Json
$syn = New-Object System.Speech.Synthesis.SpeechSynthesizer
try { $syn.SelectVoice('Microsoft Huihui Desktop') } catch {}
$syn.Rate = -1; $syn.Volume = 100
foreach ($c in $clips) { $path = Join-Path $outDir $c.file; $syn.SetOutputToWaveFile($path); $syn.Speak($c.text); Write-Output ('written ' + $c.file) }
$syn.SetOutputToNull(); $syn.Dispose()