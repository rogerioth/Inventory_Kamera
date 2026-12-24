[CmdletBinding()]
param(
    [string]$SourceDirectory,
    [string]$CaptureDirectory,
    [string]$PageCaptureDirectory,
    [int]$LastPageSelectedRow = -1,
    [string]$DependencyDirectory,
    [string]$CompilerPath,
    [switch]$BuildProject
)

$ErrorActionPreference = 'Stop'
# The compile-and-run recipe shared by the harness runners.
. (Join-Path $PSScriptRoot 'harness.ps1')
$repositoryRoot = Split-Path -Parent $PSScriptRoot
if ($CaptureDirectory -and -not $SourceDirectory) {
    throw 'Capture replay requires -SourceDirectory containing the saved source JSON files.'
}

$testArguments = @()
if ($SourceDirectory) { $testArguments += @('--source-directory', (Resolve-Path -LiteralPath $SourceDirectory).Path) }
if ($CaptureDirectory) { $testArguments += @('--capture-directory', (Resolve-Path -LiteralPath $CaptureDirectory).Path) }
# The inventory page frames a scan saved (ArtifactsInventory<N>_8x4 - weight 0.png): the rows a
# short scroll left captured already are found again. The last page's card still selected is the
# row the scan that saved them ended on, -1 for none.
if ($PageCaptureDirectory) {
    $testArguments += @('--page-capture-directory', (Resolve-Path -LiteralPath $PageCaptureDirectory).Path)
    $testArguments += @('--last-page-selected-row', $LastPageSelectedRow)
}

# Compile the exact project sources, with a console entry point, to exercise
# internal lookup generation without a test framework or any application input.
Invoke-TestHarness -Name 'ArtifactDatabaseTests' -OutputDirectory (Join-Path $repositoryRoot 'artifacts\artifact-database-tests') -TestArguments $testArguments -DependencyDirectory $DependencyDirectory -CompilerPath $CompilerPath -BuildProject:$BuildProject
