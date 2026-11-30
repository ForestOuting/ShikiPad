[CmdletBinding()]
param(
    [ValidateSet('SendInput', 'Interception')]
    [string]$InputBackend = 'Interception',
    [switch]$PackageOnly,
    [switch]$AllowUnsigned,
    [switch]$AllowDirty
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'ShikiPad.csproj'
$releaseDir = Join-Path $root 'release'
$buildDir = Join-Path $releaseDir 'builds'
$publishDir = Join-Path $buildDir "publish-$InputBackend"
$packageDir = Join-Path $buildDir "ShikiPad-$InputBackend"
$driverBuild = $InputBackend -eq 'Interception'
$deployRootExe = $driverBuild -and !$PackageOnly
$zipName = if ($driverBuild) { 'ShikiPad-release-Interception.zip' } else { 'ShikiPad.zip' }
$zipPath = Join-Path $root $zipName
$temporaryZip = Join-Path $buildDir "$InputBackend.tmp.zip"
$rootExe = Join-Path $root 'ShikiPad.exe'
$hashFile = Join-Path $root 'SHA256SUMS.txt'

function Assert-NotLinked([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        $item = Get-Item -LiteralPath $Path -Force
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to use a linked release directory: $Path"
        }
    }
}

function Assert-GeneratedDirectory([string]$Path) {
    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $expectedRoot = [System.IO.Path]::GetFullPath($buildDir).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($fullPath) -ne $expectedRoot) {
        throw "Refusing to clean a path outside the staging directory: $fullPath"
    }
    Assert-NotLinked $releaseDir
    Assert-NotLinked $buildDir
    Assert-NotLinked $fullPath
}

[xml]$projectXml = Get-Content -LiteralPath $project -Raw
$configuredVersion = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
if ($null -eq $configuredVersion -or $configuredVersion.InnerText -notmatch '^\d+\.\d+\.\d+$') {
    throw 'ShikiPad.csproj must specify a three-part release version.'
}
$releaseVersion = $configuredVersion.InnerText
$expectedFileVersion = "$releaseVersion.0"
[xml]$manifestXml = Get-Content -LiteralPath (Join-Path $root 'assets\ShikiPad.manifest') -Raw
$manifestIdentity = $manifestXml.DocumentElement.SelectSingleNode('*[local-name()="assemblyIdentity"]')
if ($null -eq $manifestIdentity -or $manifestIdentity.GetAttribute('version') -ne $expectedFileVersion) {
    throw "Application manifest version does not match $expectedFileVersion."
}

$gitStatus = @(& git -C $root status --porcelain --untracked-files=all)
if ($LASTEXITCODE -ne 0) {
    throw "Unable to read Git working-tree status."
}
$isDirty = $gitStatus.Count -gt 0
if ($isDirty -and !$AllowDirty) {
    throw "The Git working tree is not clean. Commit or discard changes before a formal release; use -AllowDirty only for an internal test package."
}
$gitCommit = (& git -C $root rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) {
    throw "Unable to resolve the Git commit."
}

if ($deployRootExe -and (Test-Path -LiteralPath $rootExe)) {
    try {
        $probe = [System.IO.File]::Open($rootExe, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $probe.Dispose()
    } catch {
        throw "ShikiPad.exe is in use. Close the running app or dismiss its UAC prompt before packaging."
    }
}

foreach ($path in @($publishDir, $packageDir)) {
    Assert-GeneratedDirectory $path
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
    New-Item -ItemType Directory -Path $path | Out-Null
}

& dotnet publish $project -c Release -r win-x64 --self-contained false `
    "-p:InputBackend=$InputBackend" -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$publishedExe = Join-Path $publishDir 'ShikiPad.exe'
$version = (Get-Item -LiteralPath $publishedExe).VersionInfo
if ($version.FileVersion -ne $expectedFileVersion -or $version.ProductVersion -ne "$releaseVersion-classic-layout-$InputBackend") {
    throw "Unexpected published version: $($version.FileVersion) / $($version.ProductVersion)."
}

$signature = Get-AuthenticodeSignature -LiteralPath $publishedExe
if (!$AllowUnsigned -and $signature.Status -ne 'Valid') {
    throw "ShikiPad.exe failed Authenticode validation ($($signature.Status)). Pass -AllowUnsigned to explicitly allow an unsigned package."
}

$packageFiles = @(
    @{ Source = 'README.md'; Destination = 'README.md' },
    @{ Source = 'docs\RELEASE_NOTES.md'; Destination = 'docs\RELEASE_NOTES.md' },
    @{ Source = 'docs\KEYBOARD_LAYOUTS.md'; Destination = 'docs\KEYBOARD_LAYOUTS.md' },
    @{ Source = 'docs\COMMON_SEQUENCES.md'; Destination = 'docs\COMMON_SEQUENCES.md' },
    @{ Source = 'docs\LAYOUT_EVALUATION.json'; Destination = 'docs\LAYOUT_EVALUATION.json' },
    @{ Source = 'docs\THIRD_PARTY_NOTICES.md'; Destination = 'docs\THIRD_PARTY_NOTICES.md' },
    @{ Source = 'assets\readme\shikipad-home.png'; Destination = 'assets\readme\shikipad-home.png' },
    @{ Source = 'assets\readme\shikipad-keymap.png'; Destination = 'assets\readme\shikipad-keymap.png' }
)
if ($driverBuild) {
    Copy-Item -LiteralPath (Join-Path $publishDir 'interception.dll') -Destination $packageDir
    foreach ($file in @('driver\install-interception.exe', 'scripts\manage_driver.ps1', '安装驱动.cmd', '卸载驱动.cmd')) {
        $packageFiles += @{ Source = $file; Destination = $file }
    }
}
foreach ($packageFile in $packageFiles) {
    $destination = Join-Path $packageDir $packageFile.Destination
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $packageFile.Source) -Destination $destination -Force
}
Copy-Item -LiteralPath $publishedExe -Destination (Join-Path $packageDir 'ShikiPad.exe') -Force
@(
    "Version: $($version.ProductVersion)",
    "GitCommit: $gitCommit",
    "WorkingTreeDirty: $isDirty"
) | Set-Content -LiteralPath (Join-Path $packageDir 'BUILD_INFO.txt') -Encoding ascii

$hashLines = Get-ChildItem -LiteralPath $packageDir -File -Recurse |
    Sort-Object FullName |
    ForEach-Object {
        $relative = $_.FullName.Substring($packageDir.Length + 1).Replace('\', '/')
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $relative"
    }
$hashLines | Set-Content -LiteralPath (Join-Path $packageDir 'SHA256SUMS.txt') -Encoding utf8

if (Test-Path -LiteralPath $temporaryZip) {
    Remove-Item -LiteralPath $temporaryZip -Force
}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open(
    $temporaryZip,
    [System.IO.Compression.ZipArchiveMode]::Create
)
try {
    Get-ChildItem -LiteralPath $packageDir -File -Recurse |
        Sort-Object FullName |
        ForEach-Object {
            $relative = $_.FullName.Substring($packageDir.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,
                $_.FullName,
                $relative,
                [System.IO.Compression.CompressionLevel]::Optimal
            ) | Out-Null
        }
} finally {
    $archive.Dispose()
}

if ($deployRootExe) {
    Copy-Item -LiteralPath $publishedExe -Destination $rootExe -Force
    Copy-Item -LiteralPath (Join-Path $packageDir 'BUILD_INFO.txt') -Destination $root -Force
    Copy-Item -LiteralPath (Join-Path $packageDir 'SHA256SUMS.txt') -Destination $hashFile -Force
}
Move-Item -LiteralPath $temporaryZip -Destination $zipPath -Force

$zipHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
foreach ($path in @($publishDir, $packageDir)) {
    Assert-GeneratedDirectory $path
    if (Test-Path -LiteralPath $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
if ((Test-Path -LiteralPath $releaseDir) -and @(Get-ChildItem -LiteralPath $releaseDir -Force).Count -eq 0) {
    Remove-Item -LiteralPath $releaseDir -Force
}
Write-Host "ShikiPad $releaseVersion classic-layout $InputBackend package created: $zipPath"
Write-Host "ZIP SHA256: $zipHash"
Write-Host "Upload this ZIP as a GitHub Release asset; do not commit it to the repository."
