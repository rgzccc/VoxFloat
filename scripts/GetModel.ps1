#Requires -Version 7.2
# Fetch just the pinned streaming bilingual release, keeping only the chosen components.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$model = Join-Path $root 'models'
$work = Join-Path $root '.work'
New-Item -ItemType Directory -Force -Path $model,$work | Out-Null
$archive = Join-Path $work 'bilingual.tar.bz2'
$sha = '27FFBD9EE24AD186D99ACC2F6354D7992B27BCAB490812510665FA8F9389C5F8'
$url = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-streaming-zipformer-bilingual-zh-en-2023-02-20.tar.bz2'
$hashes = Get-Content -LiteralPath "$root\src\Audio\ModelChecksums.json" -Raw | ConvertFrom-Json -AsHashtable
$archiveFiles = @($hashes.Keys | Where-Object { $_ -ne 'bpe.vocab' })
$fixtures = @('README.md','test_wavs\0.wav','test_wavs\1.wav','test_wavs\2.wav','test_wavs\3.wav','test_wavs\8k.wav')

function Test-VoxFloatModelFile([string]$Name) {
    $file = Join-Path $model $Name
    return (Test-Path -LiteralPath $file -PathType Leaf) -and (Get-FileHash -LiteralPath $file).Hash -eq $hashes[$Name]
}

# Existing 0.2 checkouts only need the new 12 KiB vocabulary. Do not fetch the
# full model archive again if the deployed files still match their pinned hashes.
$needed = @($archiveFiles | Where-Object { !(Test-VoxFloatModelFile $_) })
$missing = @($fixtures | Where-Object { !(Test-Path -LiteralPath (Join-Path $model $_) -PathType Leaf) })
if ($needed.Count -gt 0 -or $missing.Count -gt 0) {
    if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $sha) {
        curl.exe --fail --location --retry 3 --output $archive $url
        if ($LASTEXITCODE -ne 0) { throw 'Model download failed' }
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $sha) { throw 'Unexpected model archive hash' }
    $patterns = @($archiveFiles | ForEach-Object { "*/$_" })
    tar.exe -xf $archive -C $model --strip-components 1 @patterns '*/test_wavs/*.wav' '*/README.md'
    if ($LASTEXITCODE -ne 0) { throw 'Model extraction failed' }
}
if (!(Test-VoxFloatModelFile 'bpe.vocab')) {
    $candidate = Join-Path $work 'bilingual-vocab.txt'
    $vocabHash = $hashes['bpe.vocab']
    if (!(Test-Path -LiteralPath $candidate) -or (Get-FileHash -LiteralPath $candidate).Hash -ne $vocabHash) {
        curl.exe --fail --location --retry 3 --output $candidate 'https://huggingface.co/csukuangfj/sherpa-onnx-streaming-zipformer-bilingual-zh-en-2023-02-20/resolve/main/bpe.vocab'
        if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $candidate).Hash -ne $vocabHash) { throw 'Invalid bilingual hotword vocabulary' }
    }
    Copy-Item -LiteralPath $candidate -Destination (Join-Path $model 'bpe.vocab') -Force
}
foreach ($name in $hashes.Keys) {
    if (!(Test-VoxFloatModelFile $name)) { throw "Unexpected model checksum: $name" }
}
Get-ChildItem -LiteralPath $model | Select-Object Name,Length
