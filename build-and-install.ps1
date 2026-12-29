$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build.ps1"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Older .vsix files linger in bin, so pick the one that was just written.
$vsix = Get-ChildItem "$PSScriptRoot\src\DebugWindowLayout\bin\Release" -Filter *.vsix -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $vsix) { throw 'No VSIX found after build.' }
Write-Host "Installing: $($vsix.FullName)"
Start-Process $vsix.FullName
