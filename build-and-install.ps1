$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\build.ps1"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$vsix = Join-Path $PSScriptRoot 'publish\DebugWindowLayout.vsix'
if (-not (Test-Path -LiteralPath $vsix -PathType Leaf)) { throw "No VSIX found at $vsix after build." }
Start-Process $vsix
