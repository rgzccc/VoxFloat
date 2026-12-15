# Produce repeatable, local-only pronunciation probes. SAPI never opens the microphone or speakers.
$ErrorActionPreference = 'Stop'
$base = Join-Path $PSScriptRoot '..\.work\terms'
New-Item -Path $base -ItemType Directory -Force | Out-Null
$voice = New-Object -ComObject SAPI.SpVoice
foreach ($token in $voice.GetVoices()) {
    if ($token.Id -match 'ZH-CN') {
        $samples = @{
            'zh-mixed' = '我把代码提交到 GitHub 上了。'
            'zh-homophone' = '欢迎使用浮言字幕。'
            'zh-negative' = '今天的天气非常好，我们一起出去玩吧。'
        }
    } elseif ($token.Id -match 'EN-US') {
        $samples = @{
            'en-name' = 'Find my project on GitHub.'
            'en-intro' = 'Welcome to VoxFloat.'
            'en-letters' = 'W T H.'
            'en-greeting' = 'Ciallo.'
            'en-negative' = 'Please get a cup of coffee on your way home.'
        }
    } else { continue }
    foreach ($pair in $samples.GetEnumerator()) {
        $stream = New-Object -ComObject SAPI.SpFileStream
        $stream.Format.Type = 18
        $stream.Open((Join-Path $base "$($pair.Key).wav"),3,$false)
        try {
            $voice.Voice = $token
            $voice.AudioOutputStream = $stream
            $null = $voice.Speak($pair.Value,0)
        } finally { $stream.Close() }
        Write-Host "$($pair.Key)  $($pair.Value)"
    }
}
