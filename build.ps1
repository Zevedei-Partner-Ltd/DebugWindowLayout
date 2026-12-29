$ErrorActionPreference = 'Stop'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) {
    throw 'vswhere.exe not found. Install Visual Studio 2026 with the Visual Studio extension development workload.'
}

$installationPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -property installationPath
if (-not $installationPath) {
    throw 'No Visual Studio installation with MSBuild was found.'
}

$msbuild = Join-Path $installationPath 'MSBuild\Current\Bin\MSBuild.exe'
if (-not (Test-Path $msbuild)) {
    throw "MSBuild not found at $msbuild"
}

& $msbuild "$PSScriptRoot\DebugWindowLayout.sln" /restore /t:Rebuild /p:Configuration=Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# Older .vsix files linger in bin, so pick the one that was just written.
$vsix = Get-ChildItem "$PSScriptRoot\src\DebugWindowLayout\bin\Release" -Filter *.vsix -Recurse | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $vsix) {
    Write-Warning 'Build succeeded, but no .vsix file was found in the expected output folder.'
    exit
}

Write-Host "VSIX: $($vsix.FullName)"

# Copy the package to publish\ named after the version it was built with, e.g. DebugWindowLayout_1.1.1.vsix.
function Get-VsixVersion([string]$path) {
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
        try {
            $entry = $zip.Entries | Where-Object { $_.FullName -like '*extension.vsixmanifest' } | Select-Object -First 1
            if (-not $entry) { return $null }
            $reader = New-Object System.IO.StreamReader($entry.Open())
            [xml]$manifest = $reader.ReadToEnd()
            $reader.Close()
            return $manifest.PackageManifest.Metadata.Identity.Version
        } finally {
            $zip.Dispose()
        }
    } catch {
        return $null
    }
}

$version = Get-VsixVersion $vsix.FullName
if (-not $version) {
    # Fall back to the version declared in the project file.
    $declared = Select-String -Path "$PSScriptRoot\src\DebugWindowLayout\DebugWindowLayout.csproj" -Pattern '<Version>(.+?)</Version>' | Select-Object -First 1
    if ($declared) { $version = $declared.Matches[0].Groups[1].Value }
}

if ($version) {
    $publishDir = Join-Path $PSScriptRoot 'publish'
    New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
    $published = Join-Path $publishDir "DebugWindowLayout_$version.vsix"
    Copy-Item -Path $vsix.FullName -Destination $published -Force
    Write-Host "Published: $published"
} else {
    Write-Warning 'Could not determine the package version, so nothing was copied to publish.'
}
