# Generate short, reproducible local fixtures. No microphone or speaker access.
$ErrorActionPreference = 'Stop'
$base = Join-Path $PSScriptRoot '..\.work\pronunciation'
New-Item -Path $base -ItemType Directory -Force | Out-Null
$voice = New-Object -ComObject SAPI.SpVoice
$token = $voice.GetVoices() | Where-Object { $_.Id -match 'ZH-CN' } | Select-Object -First 1
if (!$token) { throw 'A Mandarin SAPI voice is required.' }
$voice.Voice = $token
$samples = [ordered]@{
    'greeting' = '恰咯'
    'polyphone' = '恰咯。'
    'greeting-variant' = '恰罗。'
    'greeting-other' = '恰洛。'
    'phrase' = '大家好，恰罗！'
    'name' = '伽罗。'
    'control-name' = '我今天玩伽罗。'
    'control-player' = '我选伽罗。'
    'control-radish' = '你喜欢吃萝卜吗？'
    'control-ordinary' = '今天天气真不错。'
    'control-close' = '恰好我也在这里。'
}
foreach ($pair in $samples.GetEnumerator()) {
    $stream = New-Object -ComObject SAPI.SpFileStream
    $stream.Format.Type = 18
    $stream.Open((Join-Path $base "$($pair.Key).wav"),3,$false)
    try {
        $voice.AudioOutputStream = $stream
        $null = $voice.Speak($pair.Value,0)
    } finally { $stream.Close() }
    Write-Host "$($pair.Key)  $($pair.Value)"
}
