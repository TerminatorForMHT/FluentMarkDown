<#
.SYNOPSIS
    Build, test, publish and package Fluent Markdown for Windows.

.DESCRIPTION
    Runs the Core test suite, publishes the WinUI 3 app as a self-contained
    folder (Windows App SDK + .NET runtime bundled), then zips it into dist/
    together with a SHA256 checksum file.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER Runtime
    Target runtime identifier: win-x64 (default) or win-arm64.

.PARAMETER OutputDirectory
    Directory for the generated zip package. Defaults to <repo>/dist.

.PARAMETER SkipTests
    Skip running the Core test suite (not recommended for releases).
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',

    [string]$OutputDirectory = '',

    [switch]$SkipTests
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
    Write-Host "[1/3] Running tests..." -ForegroundColor Cyan
    & $dotnet test $testProject -c $Configuration --nologo -v:m
    if ($LASTEXITCODE -ne 0) {
        throw "Tests failed with exit code $LASTEXITCODE."
    }
}
else {
    Write-Host ''
    Write-Host "[1/3] Skipping tests (-SkipTests)." -ForegroundColor Yellow
}

Write-Host ''
Write-Host "[2/3] Publishing self-contained app..." -ForegroundColor Cyan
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
Write-Host "[3/3] Creating zip package..." -ForegroundColor Cyan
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
Write-Host ''
Write-Host 'Package ready:' -ForegroundColor Green
Write-Host "  Folder : $stagingDir"
Write-Host "  Zip    : $zipPath ($zipSizeMb MB)"
Write-Host "  SHA256 : $checksumPath"
Write-Host "  Hash   : $hash"
