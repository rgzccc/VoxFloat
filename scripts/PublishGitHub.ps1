#Requires -Version 7.2
# Run after TestRelease.ps1. Use the workflow's ephemeral token or an existing GH_TOKEN.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][ValidatePattern('^v\d+\.\d+\.\d+-beta\.\d+$')][string]$Tag,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Commit
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$version = ([xml](Get-Content "$root\src\VoxFloat.csproj" -Raw)).Project.PropertyGroup.Version
if ($Tag -cne "v$version" -or (git -C $root rev-parse HEAD) -ne $Commit) { throw 'Checkout and version mismatch' }
if (!$env:GH_TOKEN) { throw 'Missing GitHub authentication' }
$api = 'https://api.github.com/repos/rgzccc/VoxFloat'
$headers = @{Authorization = "Bearer $env:GH_TOKEN"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'VoxFloat-Release'}
function Get-ReleaseData([string]$Uri) {
    Invoke-RestMethod -Headers $headers -Uri $Uri -TimeoutSec 60 -MaximumRetryCount 2
}
$repo = Get-ReleaseData $api
# Pin both the repository identity and its intended visibility before creating a public release.
if ($repo.id -ne 1496470274 -or $repo.full_name -cne 'rgzccc/VoxFloat' -or $repo.visibility -cne 'public') {
    throw 'Unexpected VoxFloat repository or visibility'
}
$head = Get-ReleaseData "$api/commits/$Tag"
if ($head.sha -ne $Commit) { throw 'Remote tag changed' }
$dir = (Resolve-Path -LiteralPath $Directory).Path
$files = @("VoxFloat-$version-Setup-x64.exe","VoxFloat-$version-Portable-x64.zip",'SHA256SUMS.txt')
$hashes = @(Get-Content -LiteralPath "$dir\SHA256SUMS.txt")
foreach ($name in $files[0..1]) {
    if ($hashes -notcontains ((Get-FileHash "$dir\$name").Hash + '  ' + $name)) { throw "Bad digest for $name" }
}
$notes = Get-Content -LiteralPath "$root\docs\releases\$Tag.md" -Raw
$existing = @(Get-ReleaseData "$api/releases?per_page=100" | ForEach-Object { $_ } | Where-Object tag_name -eq $Tag)
if ($existing.Count -ne 0) { throw 'Existing release or draft. Inspect before retrying. No files overwritten.' }
$body = @{ tag_name = $Tag; target_commitish = $Commit; name = "VoxFloat $Tag · Windows x64"; body = $notes; draft = $true; prerelease = $true } | ConvertTo-Json
$draft = Invoke-RestMethod -Uri "$api/releases" -Headers $headers -Method Post -ContentType 'application/json; charset=utf-8' -Body $body
$id = $draft.id
Write-Host "Draft $id created for $Tag at $Commit"
$upload = "https://uploads.github.com/repos/rgzccc/VoxFloat/releases/$id/assets"
foreach ($name in $files) {
    $file = Get-Item -LiteralPath "$dir\$name"
    $expected = 'sha256:' + (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()
    $asset = Invoke-RestMethod -Uri "${upload}?name=$name" -Headers $headers -Method Post -ContentType 'application/octet-stream' -InFile $file.FullName -TimeoutSec 900
    if ($asset.state -ne 'uploaded' -or $asset.size -ne $file.Length -or $asset.digest -ne $expected) { throw "Unexpected upload: $name" }
    Write-Host "Verified $name $expected"
}
$check = Get-ReleaseData "$api/releases/$id"
if (!$check.draft -or !$check.prerelease -or $check.tag_name -ne $Tag -or $check.assets.Count -ne 3) { throw 'Unexpected draft state' }
if ((Get-ReleaseData "$api/commits/$Tag").sha -ne $Commit) { throw 'Tag moved during upload' }
$published = Invoke-RestMethod -Uri "$api/releases/$id" -Headers $headers -Method Patch -ContentType 'application/json' -Body '{"draft":false,"prerelease":true,"make_latest":"false"}'
if ($published.draft -or !$published.prerelease) { throw 'Verify release state on GitHub' }
Write-Host $published.html_url
