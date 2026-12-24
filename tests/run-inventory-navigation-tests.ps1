[CmdletBinding()]
param(
    [Parameter(HelpMessage='Replay a saved Paimon menu frame through recognition and inventory entry.')]
    [string]$PaimonScreenshotPath,
    [Parameter(HelpMessage='Replay a saved inventory page frame; it must not be read as the Paimon menu or the world.')]
    [string]$InventoryScreenshotPath,
    [string]$DependencyDirectory,
    [string]$CompilerPath,
    [switch]$BuildProject
)

$ErrorActionPreference = 'Stop'
# The compile-and-run recipe shared by the harness runners.
. (Join-Path $PSScriptRoot 'harness.ps1')
$repositoryRoot = Split-Path -Parent $PSScriptRoot

$testArguments = @()
if ($PaimonScreenshotPath) { $testArguments += @('--paimon-screenshot', (Resolve-Path -LiteralPath $PaimonScreenshotPath).Path) }
if ($InventoryScreenshotPath) { $testArguments += @('--inventory-screenshot', (Resolve-Path -LiteralPath $InventoryScreenshotPath).Path) }

# The input is fake and records the controller's keys; neither the app nor the game opens.
# The default checks need no saved frames; the replays need local, ignored screenshots.
Invoke-TestHarness -Name 'InventoryNavigationTests' -OutputDirectory (Join-Path $repositoryRoot 'artifacts\inventory-navigation-tests') -TestArguments $testArguments -DependencyDirectory $DependencyDirectory -CompilerPath $CompilerPath -BuildProject:$BuildProject
