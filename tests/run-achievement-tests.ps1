[CmdletBinding()]
param(
    [string]$ScreenshotPath,
    [string]$CaptureDirectory,
    [string]$SidebarDirectory,
    [Parameter(HelpMessage='Replay saved Fontaine/Natlan category suffix failures, selected references, and unresolved completion stamps using the saved catalog.')]
    [string]$CategoryCaptureDirectory,
    [Parameter(HelpMessage='Replay position-sensitive category failures, including the previous Natlan II reference, using the saved catalog.')]
    [string]$SelectionCaptureDirectory,
    [string]$DependencyDirectory,
    [string]$CompilerPath,
    [switch]$BuildProject
)

$ErrorActionPreference = 'Stop'
# The compile-and-run recipe shared by the harness runners.
. (Join-Path $PSScriptRoot 'harness.ps1')
$repositoryRoot = Split-Path -Parent $PSScriptRoot

$testArguments = @()
if ($ScreenshotPath) {
    $testArguments += @('--screenshot', (Resolve-Path -LiteralPath $ScreenshotPath).Path)
}
if ($CaptureDirectory) {
    $testArguments += @('--capture-directory', (Resolve-Path -LiteralPath $CaptureDirectory).Path)
}
if ($SidebarDirectory) {
    $testArguments += @('--sidebar-directory', (Resolve-Path -LiteralPath $SidebarDirectory).Path)
}
if ($CategoryCaptureDirectory) {
    $testArguments += @('--category-capture-directory', (Resolve-Path -LiteralPath $CategoryCaptureDirectory).Path)
}
if ($SelectionCaptureDirectory) {
    $testArguments += @('--selection-capture-directory', (Resolve-Path -LiteralPath $SelectionCaptureDirectory).Path)
}

# Compile the exact project source list into the console harness. Internal pure
# recognition helpers remain testable without adding public APIs or a NuGet test framework.
Invoke-TestHarness -Name 'AchievementTests' -OutputDirectory (Join-Path $repositoryRoot 'artifacts\achievement-tests') -TestArguments $testArguments -DependencyDirectory $DependencyDirectory -CompilerPath $CompilerPath -BuildProject:$BuildProject
