<#
.SYNOPSIS
    Run Fluent Markdown from source.

.DESCRIPTION
    Resolves the .NET SDK (DOTNET_EXE / DOTNET_ROOT / ~/.dotnet / PATH) and
    launches the WinUI 3 app with `dotnet run`. Environment changes are scoped
    to this process only.

.PARAMETER Configuration
    Build configuration. Defaults to Debug.

.PARAMETER Platform
    Target platform: x64 (default) or ARM64.

.PARAMETER AppArgs
    Optional arguments forwarded to the application after `--`.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = 'x64',

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$AppArgs
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = $PSScriptRoot
$project = Join-Path $repoRoot 'src\FluentMarkdown.App\FluentMarkdown.App.csproj'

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
$env:DOTNET_ROOT = $dotnetRoot
$env:PATH = "$dotnetRoot;$env:PATH"

$arguments = @(
    'run',
    '--project', $project,
    '--configuration', $Configuration,
    "--property:Platform=$Platform"
)

if ($AppArgs) {
    $arguments += '--'
    $arguments += $AppArgs
}

& $dotnet @arguments
exit $LASTEXITCODE
