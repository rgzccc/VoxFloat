# Install the pinned Inno Setup compiler in this checkout only.
$ErrorActionPreference = 'Stop'
$tools = Join-Path (Split-Path $PSScriptRoot -Parent) '.work\release-tools'
$compiler = Join-Path $tools 'inno-6.7.4'
$exe = Join-Path $tools 'innosetup-6.7.4.exe'
$sha = 'A549929319F9120716677C685535CA4671E4B937B5FDC87E2585F32D8EB30E8C'
New-Item -ItemType Directory -Path $tools -Force | Out-Null
if (!(Test-Path $exe) -or (Get-FileHash $exe).Hash -ne $sha) {
    curl.exe -fsSL --retry 3 --retry-all-errors --connect-timeout 12 -o $exe 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe'
    if ($LASTEXITCODE -ne 0) { throw 'Download Inno Setup failed' }
}
if ((Get-FileHash $exe).Hash -ne $sha) { throw 'Unexpected Inno Setup installer checksum' }
$arguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /PORTABLE=1 /CURRENTUSER /NOICONS /DIR="' + $compiler + '"'
$result = Start-Process -FilePath $exe -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
if ($result.ExitCode -ne 0) { throw "Compiler setup failed ($($result.ExitCode))" }
Get-Item -LiteralPath "$compiler\ISCC.exe"
