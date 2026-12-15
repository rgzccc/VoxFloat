#Requires -Version 7.2
[CmdletBinding()]
param([string]$OutputDir, [string]$Tag, [switch]$LocalPreview)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src\VoxFloat.csproj'
$props = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup
$version = $props.Version
$runtime = $props.PublishRuntimeVersion
if ($version -notmatch '^(\d+\.\d+\.\d+)-beta\.(\d+)$') { throw "Expected a Beta version, got $version" }
$fileVersion = $Matches[1] + '.' + $Matches[2]
if ($Tag -and $Tag -cne "v$version") { throw "Expected v$version, got $Tag" }
if ($Tag -and $LocalPreview) { throw 'Do not use a local preview for a tagged release' }
if (!$OutputDir) { $OutputDir = Join-Path $root "dist\$version" }
$dir = [IO.Path]::GetFullPath($OutputDir, $PWD.Path)
if ((Test-Path $dir) -and (Get-ChildItem $dir -Force)) { throw "Choose a fresh output directory: $dir" }
$compiler = Join-Path $root '.work\release-tools\inno-6.7.4\ISCC.exe'
if (!(Test-Path $compiler)) { & "$PSScriptRoot\GetCompiler.ps1" }
$payload = Join-Path $dir 'VoxFloat'
$prefix = "VoxFloat-$version"
New-Item -ItemType Directory -Path $payload -Force | Out-Null
$metadata = @()
if ($LocalPreview) {
    # An uncommitted preview is not a build of the preceding Git commit.
    $metadata = @('-p:IncludeSourceRevisionInInformationalVersion=false', "-p:InformationalVersion=$version+preview")
}
dotnet publish $project -c Release -r win-x64 --self-contained true -o $payload "-p:RuntimeFrameworkVersion=$runtime" -p:DebugType=None -p:PublishSingleFile=false -p:PublishTrimmed=false @metadata
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
if ($LocalPreview -and (Get-Item "$payload\VoxFloat.exe").VersionInfo.ProductVersion -cne "$version+preview") {
    throw 'Unexpected local preview metadata'
}
foreach ($name in 'QUICKSTART.txt','THIRD-PARTY.md') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $payload
}
$licenses = New-Item -ItemType Directory -Path "$payload\licenses" -Force
Copy-Item -Path "$root\licenses\*.txt" -Destination $licenses
Copy-Item -LiteralPath "$root\models\README.md" -Destination "$licenses\model.md"
$assets = Get-Content -LiteralPath "$root\src\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$packages = $assets.project.restore.packagesPath
Copy-Item "$packages\microsoft.netcore.app.runtime.win-x64\$runtime\LICENSE.TXT" "$licenses\dotnet-LICENSE.txt"
Copy-Item "$packages\microsoft.netcore.app.runtime.win-x64\$runtime\THIRD-PARTY-NOTICES.TXT" "$licenses\dotnet-NOTICES.txt"
Copy-Item "$packages\microsoft.windowsdesktop.app.runtime.win-x64\$runtime\LICENSE" "$licenses\windowsdesktop-LICENSE.txt"
$config = (Get-Content -LiteralPath "$payload\VoxFloat.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
if ($config.frameworks -or $config.framework -or $config.includedFrameworks.Count -lt 2) { throw 'Missing self-contained frameworks' }
foreach ($framework in $config.includedFrameworks) {
    if ($framework.version -ne $runtime) { throw "Unexpected runtime: $($framework.version)" }
}
foreach ($name in 'VoxFloat.exe','CHANGELOG.md','hostfxr.dll','coreclr.dll','PresentationFramework.dll','sherpa-onnx-c-api.dll','onnxruntime.dll') {
    if (!(Test-Path -LiteralPath "$payload\$name" -PathType Leaf)) { throw "Missing $name" }
}
$modelHashes = Get-Content -LiteralPath "$root\src\Audio\ModelChecksums.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($file in $modelHashes.Keys) {
    if ((Get-FileHash "$payload\models\$file").Hash -ne $modelHashes[$file]) { throw "Incomplete model: $file" }
}
if (Get-ChildItem $payload -File -Recurse -Include '*.pdb','*.wav','settings*.json','*.key','*.pfx') { throw 'Unexpected private or debug files' }
$setup = "$dir\$prefix-Setup-x64.exe"
$zip = "$dir\$prefix-Portable-x64.zip"
& $compiler /Q "/DAppVersion=$version" "/DFileVersion=$fileVersion" "/DOutputDir=$dir" "/DPayload=$payload" "$root\packaging\VoxFloat.iss"
if ($LASTEXITCODE -ne 0 -or !(Test-Path $setup)) { throw 'Inno Setup failed' }
[IO.Compression.ZipFile]::CreateFromDirectory($payload, $zip, [IO.Compression.CompressionLevel]::Fastest, $true)
$lines = foreach ($artifact in $setup,$zip) {
    (Get-FileHash -LiteralPath $artifact).Hash.ToLowerInvariant() + '  ' + (Split-Path $artifact -Leaf)
}
$lines | Set-Content -LiteralPath "$dir\SHA256SUMS.txt" -Encoding ascii
$lines
