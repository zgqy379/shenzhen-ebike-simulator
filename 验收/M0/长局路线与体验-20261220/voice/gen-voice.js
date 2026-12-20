// 生成 clips.json（UTF8）与带 BOM 的 gen-voice.ps1，规避 PowerShell 5.1 无 BOM 误读中文。
const fs = require('fs');
const dir = __dirname;
const clips = [
  { file: 'leg1.wav', text: '下班了，骑上车，慢慢往家走。' },
  { file: 'leg2.wav', text: '晚高峰，跟着车流再绕一圈。' },
  { file: 'leg3.wav', text: '落雨了，躲躲雨，再往前。' },
  { file: 'leg4.wav', text: '雨大，走好路基，别慌。' },
  { file: 'leg5.wav', text: '入夜了，夜市热闹，补点热的。' },
  { file: 'leg6.wav', text: '风起来了，穿过巷子，就到家。' },
  { file: 'call-sugar.wav', text: '糖水铺，绿豆汤，尝尝啦。' },
  { file: 'call-tea.wav', text: '手打柠檬茶，冰的，来一杯。' }
];
fs.writeFileSync(pathJoin(dir, 'clips.json'), JSON.stringify(clips, null, 2), 'utf8');
const outDir = 'E:\\深圳电鸡模拟器\\web\\play\\assets\\voice';
const clipsJson = pathJoin(dir, 'clips.json');
const ps1 = [
  'Add-Type -AssemblyName System.Speech',
  `$outDir = '${outDir}'`,
  'New-Item -ItemType Directory -Force -Path $outDir | Out-Null',
  `$clips = Get-Content -Raw -Encoding UTF8 '${clipsJson}' | ConvertFrom-Json`,
  '$syn = New-Object System.Speech.Synthesis.SpeechSynthesizer',
  "try { $syn.SelectVoice('Microsoft Huihui Desktop') } catch {}",
  '$syn.Rate = -1; $syn.Volume = 100',
  'foreach ($c in $clips) { $path = Join-Path $outDir $c.file; $syn.SetOutputToWaveFile($path); $syn.Speak($c.text); Write-Output (\'written \' + $c.file) }',
  '$syn.SetOutputToNull(); $syn.Dispose()'
].join('\r\n');
fs.writeFileSync(pathJoin(dir, 'gen-voice.ps1'), '﻿' + ps1, 'utf8');
console.log('ok', clips.length);
function pathJoin(a, b) { return a.endsWith('\\') ? a + b : a + '\\' + b; }
