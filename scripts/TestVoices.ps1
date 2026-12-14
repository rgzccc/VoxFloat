# Generate deterministic offline smoke-test fixtures only. SAPI writes to files, never speakers.
$ErrorActionPreference = 'Stop'
$base = Join-Path $PSScriptRoot '..\.work\voices'
New-Item -Path $base -ItemType Directory -Force | Out-Null
$voice = New-Object -ComObject SAPI.SpVoice
foreach ($token in $voice.GetVoices()) {
    if($token.Id -match 'ZH-CN') {
        $sample = '你好，欢迎使用实时字幕。现在我们开始测试语音识别。'
        $filename = 'zh.wav'
    } elseif ($token.Id -match 'EN-US') {
        $sample = 'Hello, welcome to the world of live captions. This is a simple test of speech recognition.'
        $filename = 'en.wav'
    } else { continue }
    $stream = New-Object -ComObject SAPI.SpFileStream
    $stream.Format.Type = 18
    $stream.Open((Join-Path $base $filename),3,$false)
    try {
        $voice.Voice = $token
        $voice.AudioOutputStream = $stream
        $null = $voice.Speak($sample,0)
    } finally { $stream.Close() }
    Get-Item (Join-Path $base $filename) | Select-Object Name,Length
}
