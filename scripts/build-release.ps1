<#
.SYNOPSIS
    Build, test, publish and package Fluent Markdown for Windows.

.DESCRIPTION
    Runs the Core test suite, publishes the WinUI 3 app as a self-contained
    folder (Windows App SDK + .NET runtime bundled), then produces in dist/:
      - FluentMarkdown-<version>-<runtime>.zip (+ .sha256): portable folder archive
      - FluentMarkdown-Setup-<version>-<runtime>.exe (+ .sha256): self-extracting
        per-user installer/uninstaller (compiled with the .NET Framework csc.exe,
        no external installer tool required).

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER Runtime
    Target runtime identifier: win-x64 (default) or win-arm64.

.PARAMETER OutputDirectory
    Directory for the generated zip package. Defaults to <repo>/dist.

.PARAMETER SkipTests
    Skip running the Core test suite (not recommended for releases).

.PARAMETER SkipInstaller
    Skip compiling the self-extracting setup executable.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',

    [string]$OutputDirectory = '',

    [switch]$SkipTests,

    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $repoRoot 'src\FluentMarkdown.App\FluentMarkdown.App.csproj'
$testProject = Join-Path $repoRoot 'tests\FluentMarkdown.Core.Tests\FluentMarkdown.Core.Tests.csproj'

function Resolve-Dotnet {
    $candidates = @()
    if ($env:DOTNET_EXE) { $candidates += $env:DOTNET_EXE }
    if ($env:DOTNET_ROOT) { $candidates += (Join-Path $env:DOTNET_ROOT 'dotnet.exe') }
    $candidates += (Join-Path $env:USERPROFILE '.dotnet\dotnet.exe')
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) { $candidates += $command.Source }

    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }

    throw 'dotnet executable not found. Set DOTNET_ROOT / DOTNET_EXE or add dotnet to PATH.'
}

$dotnet = Resolve-Dotnet
$dotnetRoot = Split-Path -Parent $dotnet
# Scope the SDK path to this process only, without touching system settings.
$env:DOTNET_ROOT = $dotnetRoot
$env:PATH = "$dotnetRoot;$env:PATH"

$platform = if ($Runtime -eq 'win-arm64') { 'ARM64' } else { 'x64' }

[xml]$projectXml = Get-Content -LiteralPath $appProject -Raw -Encoding UTF8
$versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
$version = if ($versionNode -and $versionNode.InnerText.Trim()) { $versionNode.InnerText.Trim() } else { '0.0.0' }

$packageName = "FluentMarkdown-$version-$Runtime"
$artifactsRoot = Join-Path $repoRoot 'artifacts\publish'
$stagingDir = Join-Path $artifactsRoot $packageName
$distDir = if ($OutputDirectory) { [System.IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $repoRoot 'dist' }

Write-Host "== Fluent Markdown package ==" -ForegroundColor Cyan
Write-Host "dotnet      : $dotnet ($(& $dotnet --version))"
Write-Host "configuration: $Configuration"
Write-Host "runtime     : $Runtime (Platform=$platform)"
Write-Host "version     : $version"

if (-not $SkipTests) {
    Write-Host ''
    Write-Host '[1/4] Running tests...' -ForegroundColor Cyan
    & $dotnet test $testProject -c $Configuration --nologo -v:m
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed with exit code $LASTEXITCODE."
    }
}
else {
    Write-Host ''
    Write-Host '[1/4] Skipping tests (-SkipTests).' -ForegroundColor Yellow
}

Write-Host ''
Write-Host '[2/4] Publishing self-contained app...' -ForegroundColor Cyan
if (Test-Path -LiteralPath $stagingDir) {
    Remove-Item -LiteralPath $stagingDir -Recurse -Force
}

New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

& $dotnet publish $appProject `
    -c $Configuration `
    -r $Runtime `
    -p:Platform=$platform `
    -p:Version=$version `
    --self-contained true `
    -p:WindowsAppSDKSelfContained=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    --nologo `
    -v:m `
    -o $stagingDir
if ($LASTEXITCODE -ne 0) {
    throw "Publish failed with exit code $LASTEXITCODE."
}

$exePath = Join-Path $stagingDir 'FluentMarkdown.App.exe'
if (-not (Test-Path -LiteralPath $exePath)) {
    throw "Published executable not found: $exePath"
}

Write-Host ''
Write-Host '[3/4] Creating zip package...' -ForegroundColor Cyan
if (-not (Test-Path -LiteralPath $distDir)) {
    New-Item -ItemType Directory -Path $distDir -Force | Out-Null
}

$zipPath = Join-Path $distDir "$packageName.zip"
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

Compress-Archive -Path $stagingDir -DestinationPath $zipPath -CompressionLevel Optimal

$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumPath = "$zipPath.sha256"
Set-Content -LiteralPath $checksumPath -Value "$hash  $packageName.zip" -Encoding ASCII

$zipSizeMb = [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1)

$setupPath = $null
$setupHash = $null
$setupSizeMb = 0
$setupChecksumPath = $null

Write-Host ''
if ($SkipInstaller) {
    Write-Host '[4/4] Skipping installer (-SkipInstaller).' -ForegroundColor Yellow
}
else {
    Write-Host '[4/4] Building self-extracting installer...' -ForegroundColor Cyan

    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $csc)) {
        $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    if (-not (Test-Path -LiteralPath $csc)) {
        throw 'csc.exe (.NET Framework 4.x) not found; cannot build the installer.'
    }

    $fxDir = Split-Path -Parent $csc
    $installerSource = Join-Path $repoRoot 'installer\Setup.cs'
    $iconPath = Join-Path $repoRoot 'src\FluentMarkdown.App\Resources\AppIcon.ico'
    if (-not (Test-Path -LiteralPath $installerSource)) { throw "Installer source not found: $installerSource" }
    if (-not (Test-Path -LiteralPath $iconPath)) { throw "Application icon not found: $iconPath" }

    $installerWork = Join-Path $repoRoot 'artifacts\installer'
    New-Item -ItemType Directory -Path $installerWork -Force | Out-Null

    $infoPath = Join-Path $installerWork 'SetupInfo.g.cs'
    $infoSource = @"
// <auto-generated> Written by scripts/build-release.ps1. </auto-generated>
internal static class SetupInfo
{
    internal const string Version = "$version";
    internal const string Runtime = "$Runtime";
}
"@
    [System.IO.File]::WriteAllText($infoPath, $infoSource, (New-Object System.Text.UTF8Encoding($false)))

    $manifestPath = Join-Path $installerWork 'Setup.manifest'
    $manifestXml = @'
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="FluentMarkdown.Setup"/>
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security>
      <requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
        <requestedExecutionLevel level="asInvoker" uiAccess="false" />
      </requestedPrivileges>
    </security>
  </trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" />
    </application>
  </compatibility>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true</dpiAware>
    </windowsSettings>
  </application>
</assembly>
'@
    [System.IO.File]::WriteAllText($manifestPath, $manifestXml, (New-Object System.Text.UTF8Encoding($false)))

    $stubPath = Join-Path $installerWork 'SetupStub.exe'
    if (Test-Path -LiteralPath $stubPath) { Remove-Item -LiteralPath $stubPath -Force }

    & $csc /nologo /target:winexe /optimize+ /codepage:65001 `
        "/out:$stubPath" `
        "/win32icon:$iconPath" `
        "/win32manifest:$manifestPath" `
        "/r:$fxDir\System.Windows.Forms.dll" `
        "/r:$fxDir\System.Drawing.dll" `
        "/r:$fxDir\System.IO.Compression.dll" `
        "/r:$fxDir\System.IO.Compression.FileSystem.dll" `
        "/r:$fxDir\System.Core.dll" `
        $installerSource $infoPath
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $stubPath)) {
        throw "Installer stub compilation failed with exit code $LASTEXITCODE."
    }

    # The payload is the published folder plus a copy of the stub acting as Uninstall.exe.
    $uninstallStub = Join-Path $installerWork 'Uninstall.exe'
    Copy-Item -LiteralPath $stubPath -Destination $uninstallStub -Force

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem

    $payloadZip = Join-Path $installerWork 'payload.zip'
    if (Test-Path -LiteralPath $payloadZip) { Remove-Item -LiteralPath $payloadZip -Force }

    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stagingDir,
        $payloadZip,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)

    $archive = [System.IO.Compression.ZipFile]::Open($payloadZip, [System.IO.Compression.ZipArchiveMode]::Update)
    try {
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $archive,
            $uninstallStub,
            'Uninstall.exe',
            [System.IO.Compression.CompressionLevel]::Optimal)
    }
    finally {
        $archive.Dispose()
    }

    $setupName = "FluentMarkdown-Setup-$version-$Runtime.exe"
    $setupPath = Join-Path $distDir $setupName
    if (Test-Path -LiteralPath $setupPath) { Remove-Item -LiteralPath $setupPath -Force }

    $stubLength = (Get-Item -LiteralPath $stubPath).Length
    $payloadLength = (Get-Item -LiteralPath $payloadZip).Length
    $lengthBytes = [BitConverter]::GetBytes([Int64]$payloadLength)
    $magicBytes = [System.Text.Encoding]::ASCII.GetBytes('FMDSTUP1')

    $stubStream = [System.IO.File]::OpenRead($stubPath)
    $payloadStream = [System.IO.File]::OpenRead($payloadZip)
    $output = [System.IO.File]::Create($setupPath)
    try {
        $stubStream.CopyTo($output)
        $payloadStream.CopyTo($output)
        $output.Write($lengthBytes, 0, $lengthBytes.Length)
        $output.Write($magicBytes, 0, $magicBytes.Length)
    }
    finally {
        $output.Dispose()
        $payloadStream.Dispose()
        $stubStream.Dispose()
    }

    $expectedLength = $stubLength + $payloadLength + 16
    $actualLength = (Get-Item -LiteralPath $setupPath).Length
    if ($actualLength -ne $expectedLength) {
        throw "Installer size mismatch: expected $expectedLength bytes, got $actualLength."
    }

    $setupHash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $setupChecksumPath = "$setupPath.sha256"
    Set-Content -LiteralPath $setupChecksumPath -Value "$setupHash  $setupName" -Encoding ASCII
    $setupSizeMb = [math]::Round($actualLength / 1MB, 1)
}

Write-Host ''
Write-Host 'Package ready:' -ForegroundColor Green
Write-Host "  Folder : $stagingDir"
Write-Host "  Zip    : $zipPath ($zipSizeMb MB)"
Write-Host "  SHA256 : $checksumPath"
Write-Host "  Hash   : $hash"
if ($setupPath) {
    Write-Host "  Setup  : $setupPath ($setupSizeMb MB)"
    Write-Host "  SHA256 : $setupChecksumPath"
    Write-Host "  Hash   : $setupHash"
}
