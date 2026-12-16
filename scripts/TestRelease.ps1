#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [switch]$Install,
    [string]$Tag,
    [string]$Commit
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dir = (Resolve-Path -LiteralPath $Directory).Path
$version = ([xml](Get-Content "$root\src\VoxFloat.csproj" -Raw)).Project.PropertyGroup.Version
if ($Tag -and $Tag -cne "v$version") { throw 'Version mismatch' }
$prefix = "VoxFloat-$version"
$setup = "$prefix-Setup-x64.exe"
$zip = "$prefix-Portable-x64.zip"
$hashes = @(Get-Content -LiteralPath "$dir\SHA256SUMS.txt")
if ($hashes.Count -ne 2) { throw 'Expected exactly two checksums' }
foreach ($name in $setup, $zip) {
    $hash = (Get-FileHash -LiteralPath "$dir\$name").Hash
    if ($hashes -notcontains "$hash  $name") { throw "Bad SHA256: $name" }
}
Write-Host "PASS SHA256: $prefix"
$work = Join-Path "$root\.work" ("beta-check-" + [guid]::NewGuid().ToString('N'))
$portable = "$work\便携 测试"
$installed = "$work\安装 测试"
$wave = (Resolve-Path "$root\models\test_wavs\0.wav").Path
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{47DBB7D6-5876-4A9A-9A80-F06064DE928E}_is1'
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'VoxFloat'

function Invoke-PackageProcess([string]$Program, [string]$Arguments) {
    $proc = Start-Process -FilePath $Program -ArgumentList $Arguments -PassThru -WindowStyle Hidden
    if (!$proc.WaitForExit(300000)) { throw "Timeout: $Program" }
    if ($proc.ExitCode -ne 0) { throw "Process failed ($($proc.ExitCode)): $Program" }
}

function Test-App([string]$Folder) {
    $app = Get-Item -LiteralPath "$Folder\VoxFloat.exe"
    $build = $app.VersionInfo.ProductVersion
    if ($build.Split('+')[0] -cne $version -or ($Commit -and $build -cne "$version+$Commit")) {
        throw "Unexpected product version $build"
    }
    foreach ($name in 'coreclr.dll','hostfxr.dll','PresentationFramework.dll','QUICKSTART.txt','THIRD-PARTY.md','licenses\model.md','licenses\pinyin-data.txt','CHANGELOG.md','词库示例.csv','models\bpe.vocab') {
        if (!(Test-Path -LiteralPath "$Folder\$name" -PathType Leaf)) { throw "Missing $name" }
    }
    $priorTemp = $env:TEMP
    $priorTmp = $env:TMP
    $scratch = New-Item -Path "$work\词库 临时目录" -ItemType Directory -Force
    try {
        $env:TEMP = $env:TMP = $scratch.FullName
        Invoke-PackageProcess $app.FullName ('--self-test "' + $wave + '"')
        if (Get-ChildItem -LiteralPath $scratch.FullName -Filter 'voxfloat-*.txt') { throw 'Hotwords cleanup failed' }
    } finally {
        $env:TEMP = $priorTemp
        $env:TMP = $priorTmp
    }
    Write-Host "PASS WPF, bilingual hotwords, WAV partial/final recognition, subtitle pixels: $build ($Folder)"
}

function Test-InstalledFiles {
    if (!(Test-Path -LiteralPath "$startMenu\浮言 VoxFloat.lnk")) { throw 'Missing Start menu entry' }
    $registered = Get-ItemProperty -LiteralPath $registry
    if ($registered.DisplayVersion -ne $version -or $registered.InstallLocation.TrimEnd('\') -ne $installed) {
        throw 'Incorrect uninstall registration'
    }
    $source = "$portable\VoxFloat"
    $files = @(Get-ChildItem -LiteralPath $source -File -Recurse)
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($source, $file.FullName)
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath "$installed\$relative").Hash) {
            throw "Installed file differs from portable: $relative"
        }
    }
    Write-Host "PASS all $($files.Count) installed payload files match"
}

New-Item -ItemType Directory -Path $work | Out-Null
[IO.Compression.ZipFile]::ExtractToDirectory("$dir\$zip", $portable)
if (Get-ChildItem -LiteralPath $portable -Force | Where-Object Name -cne 'VoxFloat') { throw 'Unexpected ZIP root entry' }
& "$PSScriptRoot\TestPayload.ps1" -Directory "$portable\VoxFloat"
Test-App "$portable\VoxFloat"
if (!$Install) { return }
if ((Test-Path -LiteralPath $registry) -or (Test-Path -LiteralPath $startMenu)) { throw 'Use a clean Windows account to avoid changing an existing installation.' }
$preferences = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'VoxFloat'
function Get-PreferenceHashes {
    foreach ($file in 'settings.json','settings-v2.json','settings-v3.json') {
        if (Test-Path -LiteralPath "$preferences\$file") { (Get-FileHash -LiteralPath "$preferences\$file").Hash }
    }
}
$before = (Get-PreferenceHashes) -join ','
$flags = '/VERYSILENT /NORESTART /SUPPRESSMSGBOXES /SP- /MERGETASKS="!desktopicon"'
try {
    Invoke-PackageProcess "$dir\$setup" ($flags + ' /DIR="' + $installed + '" /LOG="' + $work + '\install.log"')
    Test-InstalledFiles
    Test-App $installed
    # Reinstall via the stored destination, with the same AppId and no /DIR.
    Invoke-PackageProcess "$dir\$setup" ($flags + ' /LOG="' + $work + '\upgrade.log"')
    Test-InstalledFiles
    Test-App $installed
} finally {
    $uninstaller = "$installed\unins000.exe"
    if ((Test-Path -LiteralPath $uninstaller) -and (Test-Path -LiteralPath $registry) -and
        (Get-ItemProperty -LiteralPath $registry).InstallLocation.TrimEnd('\') -eq $installed) {
        Invoke-PackageProcess $uninstaller '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
    }
}
if ((Test-Path $registry) -or (Test-Path "$installed\VoxFloat.exe") -or (Test-Path "$installed\models") -or
    (Test-Path "$startMenu\浮言 VoxFloat.lnk")) { throw 'Uninstall incomplete' }
if ($before -ne ((Get-PreferenceHashes) -join ',')) { throw 'Preferences changed' }
Write-Host 'PASS per-user install, in-place reinstall, Start menu, uninstall and preference retention'
