Add-Type -AssemblyName System.Speech
$syn = New-Object System.Speech.Synthesis.SpeechSynthesizer
foreach ($v in $syn.GetInstalledVoices()) {
  $vi = $v.VoiceInfo
  Write-Output ($vi.Name + ' | ' + $vi.Culture.Name + ' | ' + $vi.Gender + ' | ' + $vi.Id)
}
