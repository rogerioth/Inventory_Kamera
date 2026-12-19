[CmdletBinding()]
param(
    [string]$SourceDirectory,
    [string]$PreviousSourceDirectory,
    [string]$Version,
    [string]$PreviousVersion,
    [string]$DependencyDirectory,
    [string]$CompilerPath,
    [switch]$BuildProject
)

$ErrorActionPreference = 'Stop'
# The compile-and-run recipe shared by the harness runners.
. (Join-Path $PSScriptRoot 'harness.ps1')
$repositoryRoot = Split-Path -Parent $PSScriptRoot
if ($PreviousSourceDirectory -and -not $SourceDirectory) {
    throw 'An incremental replay needs -SourceDirectory for the newer saved game-data dump.'
}

# Default checks feed synthetic documents to the updater. The saved dumps stay local and
# uncommitted, so their replays are requested explicitly.
$testArguments = @()
if ($SourceDirectory) { $testArguments += @('--source-directory', (Resolve-Path -LiteralPath $SourceDirectory).Path) }
if ($PreviousSourceDirectory) { $testArguments += @('--previous-source-directory', (Resolve-Path -LiteralPath $PreviousSourceDirectory).Path) }
if ($Version) { $testArguments += @('--version', $Version) }
if ($PreviousVersion) { $testArguments += @('--previous-version', $PreviousVersion) }

# Compile the exact project sources, with a console entry point, so the production
# updater runs without a test framework, network access or any application input.
Invoke-TestHarness -Name 'LookupUpdateTests' -OutputDirectory (Join-Path $repositoryRoot 'artifacts\lookup-update-tests') -TestArguments $testArguments -DependencyDirectory $DependencyDirectory -CompilerPath $CompilerPath -BuildProject:$BuildProject
