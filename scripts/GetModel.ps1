# Fetch just the pinned streaming bilingual release, keeping only the chosen components.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$model = Join-Path $root 'models'
$work = Join-Path $root '.work'
New-Item -ItemType Directory -Force -Path $model,$work | Out-Null
$archive = Join-Path $work 'bilingual.tar.bz2'
$sha = '27FFBD9EE24AD186D99ACC2F6354D7992B27BCAB490812510665FA8F9389C5F8'
$url = 'https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-streaming-zipformer-bilingual-zh-en-2023-02-20.tar.bz2'
if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $sha) {
    curl.exe --fail --location --retry 3 --output $archive $url
    if ($LASTEXITCODE -ne 0) { throw 'Model download failed' }
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $sha) { throw 'Unexpected model archive hash' }
tar.exe -xf $archive -C $model --strip-components 1 '*/tokens.txt' '*/encoder-epoch-99-avg-1.int8.onnx' '*/decoder-epoch-99-avg-1.onnx' '*/joiner-epoch-99-avg-1.onnx' '*/test_wavs/*.wav' '*/README.md'
if ($LASTEXITCODE -ne 0) { throw 'Model extraction failed' }
Get-ChildItem -LiteralPath $model | Select-Object Name,Length
