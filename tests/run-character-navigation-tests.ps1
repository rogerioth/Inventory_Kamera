[CmdletBinding()]
param(
    [string]$CaptureDirectory,
    [Parameter(HelpMessage='Replay all saved Unknown world frames and Paimon entry frames through recognition and initial navigation.')]
    [string]$NavigationCaptureDirectory,
    [Parameter(HelpMessage='Replay saved glowing constellation base panes and negative detail overlays through real recognition and pane selection.')]
    [string]$PaneCaptureDirectory,
    [Parameter(HelpMessage='Replay the saved roster-count Attributes failure and its Attributes/Paimon entry frames without roster input.')]
    [string]$CountCaptureDirectory,
    [Parameter(HelpMessage='Replay saved character header and talent screen OCR failures, including pooled OCR isolation, using the saved lookup tables.')]
    [string]$CharacterOcrCaptureDirectory,
    [Parameter(HelpMessage='Replay saved character frames against a warm display tint; every frame must keep its screen identity (issue #48).')]
    [string]$WhiteCaptureDirectory,
    [Parameter(HelpMessage='Replay the saved frames of confirmed second passes (tolerant_detection..._<State>.png) through real recognition; each must be recognized again.')]
    [string]$ScreenCaptureDirectory,
    [string]$PaimonScreenshotPath,
    [string]$DependencyDirectory,
    [string]$CompilerPath,
    [switch]$BuildProject
)

$ErrorActionPreference = 'Stop'
# The compile-and-run recipe shared by the harness runners.
. (Join-Path $PSScriptRoot 'harness.ps1')
$repositoryRoot = Split-Path -Parent $PSScriptRoot

$testArguments = @()
if ($CaptureDirectory) { $testArguments += @('--capture-directory', (Resolve-Path -LiteralPath $CaptureDirectory).Path) }
if ($NavigationCaptureDirectory) { $testArguments += @('--navigation-capture-directory', (Resolve-Path -LiteralPath $NavigationCaptureDirectory).Path) }
if ($PaneCaptureDirectory) { $testArguments += @('--pane-capture-directory', (Resolve-Path -LiteralPath $PaneCaptureDirectory).Path) }
if ($CountCaptureDirectory) { $testArguments += @('--count-capture-directory', (Resolve-Path -LiteralPath $CountCaptureDirectory).Path) }
if ($CharacterOcrCaptureDirectory) { $testArguments += @('--character-ocr-capture-directory', (Resolve-Path -LiteralPath $CharacterOcrCaptureDirectory).Path) }
if ($WhiteCaptureDirectory) { $testArguments += @('--white-capture-directory', (Resolve-Path -LiteralPath $WhiteCaptureDirectory).Path) }
if ($ScreenCaptureDirectory) { $testArguments += @('--screen-capture-directory', (Resolve-Path -LiteralPath $ScreenCaptureDirectory).Path) }
if ($PaimonScreenshotPath) { $testArguments += @('--paimon-screenshot', (Resolve-Path -LiteralPath $PaimonScreenshotPath).Path) }

# Fake navigation invokes only the controller's injected callbacks. Compile the
# exact source list with a console entry point; neither the app nor game opens.
Invoke-TestHarness -Name 'CharacterNavigationTests' -OutputDirectory (Join-Path $repositoryRoot 'artifacts\character-navigation-tests') -TestArguments $testArguments -DependencyDirectory $DependencyDirectory -CompilerPath $CompilerPath -BuildProject:$BuildProject
