#Requires -Version 7.2
# Check the unpacked files before compression and again before running a downloaded build.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$dir = (Resolve-Path -LiteralPath $Directory).Path
$hashes = Get-Content -LiteralPath "$PSScriptRoot\..\src\Audio\ModelChecksums.json" -Raw | ConvertFrom-Json -AsHashtable
$allowed = @('VoxFloat.exe','createdump.exe','VoxFloat.deps.json','VoxFloat.runtimeconfig.json',
    'QUICKSTART.txt','CHANGELOG.md','THIRD-PARTY.md','词库示例.csv','licenses/model.md',
    'licenses/dotnet-LICENSE.txt','licenses/dotnet-NOTICES.txt','licenses/windowsdesktop-LICENSE.txt')
$allowed += Get-ChildItem -LiteralPath "$PSScriptRoot\..\licenses" -Filter '*.txt' -File | ForEach-Object { 'licenses/' + $_.Name }
foreach ($name in $hashes.Keys) {
    if ((Get-FileHash -LiteralPath "$dir\models\$name").Hash -ne $hashes[$name]) { throw "Incomplete model: $name" }
    $allowed += "models/$name"
}

# Look for token-shaped literals in text and compiled assemblies. Never read the user's
# credential store, print matches or include file contents in error messages.
$prefixes = 'sk-','github_pat_','ghp_','gho_','ghu_','ghs_','ghr_'
function Test-TokenLiteral([string]$Text) {
    foreach ($prefix in $prefixes) {
        $index = $Text.IndexOf($prefix, [StringComparison]::Ordinal)
        while ($index -ge 0) {
            # Exclude suffixes of longer words in runtime binaries.
            $start = $index + $prefix.Length
            if (($index -eq 0 -or $Text[$index - 1] -cnotmatch '[A-Za-z0-9]') -and
                $start + 17 -le $Text.Length -and $Text.Substring($start, 17) -cmatch '^[A-Za-z0-9_.-]{17}$') { return $true }
            $index = $Text.IndexOf($prefix, $start, [StringComparison]::Ordinal)
        }
    }
    return $false
}
$buffer = [byte[]]::new(1MB)
$files = @(Get-ChildItem -LiteralPath $dir -File -Recurse -Force)
foreach ($file in $files) {
    $relative = [IO.Path]::GetRelativePath($dir, $file.FullName).Replace('\','/')
    if ((Test-TokenLiteral $relative) -or ($relative -notin $allowed -and $relative -notmatch '^(?:[a-z]{2,3}(?:-[a-z]+)?/)?[^/]+\.dll$')) {
        throw 'Unexpected file in the release payload. Check for local settings, credentials or debug files.'
    }
    $stream = $file.OpenRead()
    try {
        $tail = ''
        while (($count = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $text = $tail + [Text.Encoding]::Latin1.GetString($buffer, 0, $count)
            # Check ASCII and UTF-16 separately, including unaligned strings in DLLs.
            $wide = $text.Contains("s`0k`0-") -or $text.Contains("g`0h") -or $text.Contains("g`0i`0t`0h")
            if ((Test-TokenLiteral $text) -or ($wide -and (Test-TokenLiteral $text.Replace("`0", '')))) {
                throw 'Possible embedded API key or token. Publication stopped.'
            }
            $tail = $text.Substring([Math]::Max(0, $text.Length - 64))
        }
    } finally { $stream.Dispose() }
}
Write-Host "PASS payload: $($files.Count) files, pinned model hashes, file types and credential patterns"
