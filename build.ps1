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

$modernDirectory = Join-Path $PSScriptRoot 'src\DebugWindowLayout'
$legacyDirectory = Join-Path $PSScriptRoot 'src\DebugWindowLayout.VS2019'
[xml]$modernProject = Get-Content (Join-Path $modernDirectory 'DebugWindowLayout.csproj') -Raw
[xml]$legacyProject = Get-Content (Join-Path $legacyDirectory 'DebugWindowLayout.VS2019.csproj') -Raw
[xml]$modernManifest = Get-Content (Join-Path $modernDirectory 'source.extension.vsixmanifest') -Raw
[xml]$legacyManifest = Get-Content (Join-Path $legacyDirectory 'source.extension.vsixmanifest') -Raw

foreach ($name in @('Version', 'AssemblyVersion', 'FileVersion')) {
    $modernVersion = $modernProject.SelectSingleNode("/Project/PropertyGroup/$name")
    $legacyVersion = $legacyProject.SelectSingleNode("/Project/PropertyGroup/$name")
    if (-not $modernVersion -or -not $legacyVersion -or $modernVersion.InnerText -ne $legacyVersion.InnerText) {
        throw "The project $name values must match."
    }
}

$version = $modernProject.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
foreach ($manifest in @($modernManifest, $legacyManifest)) {
    $identity = $manifest.SelectSingleNode("/*[local-name()='PackageManifest']/*[local-name()='Metadata']/*[local-name()='Identity']")
    if (-not $identity -or $identity.GetAttribute('Version') -ne $version) {
        throw 'Both VSIX manifest versions must match the project version.'
    }
}

& $msbuild "$PSScriptRoot\DebugWindowLayout.sln" /restore /t:Rebuild /p:Configuration=Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $msbuild (Join-Path $legacyDirectory 'DebugWindowLayout.VS2019.csproj') /restore /t:Rebuild /p:Configuration=Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$packages = @(
    @{ Name = 'Visual Studio 2022/2026'; Path = (Join-Path $modernDirectory 'bin\Release\net48\DebugWindowLayout.vsix') },
    @{ Name = 'Visual Studio 2019'; Path = (Join-Path $legacyDirectory 'bin\Release\net48\DebugWindowLayout.VS2019.vsix') }
)
foreach ($package in $packages) {
    if (-not (Test-Path -LiteralPath $package.Path -PathType Leaf)) {
        throw "Build succeeded, but the $($package.Name) VSIX was not found at $($package.Path)."
    }
}

$publishDirectory = Join-Path $PSScriptRoot 'publish'
New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null
foreach ($package in $packages) {
    $destination = Join-Path $publishDirectory (Split-Path $package.Path -Leaf)
    Copy-Item -LiteralPath $package.Path -Destination $destination -Force
    Write-Host "$($package.Name) VSIX: $destination"
}
