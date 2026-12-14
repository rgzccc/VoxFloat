param([switch]$NoRestore, [switch]$Zip)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\VoxFloat.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
$dir = Join-Path $root "dist\VoxFloat-$version"
$files = 'encoder-epoch-99-avg-1.int8.onnx','decoder-epoch-99-avg-1.onnx','joiner-epoch-99-avg-1.onnx','tokens.txt'
foreach ($file in $files) {
    if (!(Test-Path -LiteralPath (Join-Path $root "models\$file"))) {
        throw 'Missing model files. Run scripts\GetModel.ps1 first.'
    }
}
$arguments = @('publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false', '-o', $dir, '-p:DebugType=None')
if ($NoRestore) { $arguments += '--no-restore' }
dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
Copy-Item -LiteralPath (Join-Path $root 'QUICKSTART.txt') -Destination $dir
Copy-Item -LiteralPath (Join-Path $root 'THIRD-PARTY.md') -Destination $dir
$licenseDir = Join-Path $dir 'licenses'
New-Item -ItemType Directory -Force -Path $licenseDir | Out-Null
Copy-Item -Path (Join-Path $root 'licenses\*.txt') -Destination $licenseDir
Copy-Item -LiteralPath (Join-Path $root 'models\README.md') -Destination (Join-Path $licenseDir 'model.md')
foreach ($file in $files) {
    $target = Join-Path $dir "models\$file"
    if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root "models\$file")).Hash) {
        throw "Incomplete model: $file"
    }
}
if ($Zip) {
    $zipPath = Join-Path $root "dist\VoxFloat-$version-win-x64.zip"
    Compress-Archive -LiteralPath $dir -DestinationPath $zipPath -Force -CompressionLevel Fastest
    Get-FileHash -LiteralPath $zipPath
}
Get-Item (Join-Path $dir 'VoxFloat.exe')
