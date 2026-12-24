[CmdletBinding()]
param(
    [string]$DependencyDirectory,
    [string]$CompilerPath,
    [switch]$BuildProject
)

$ErrorActionPreference = 'Stop'
# The compile-and-run recipe shared by the harness runners.
. (Join-Path $PSScriptRoot 'harness.ps1')
$repositoryRoot = Split-Path -Parent $PSScriptRoot

# The real main window with lines from NLog, in a desktop session. No game is read and
# no input is sent to the system: the wheel, the keys and the pointer reach the controls
# through their own messages and handlers, and no setting is saved.
Invoke-TestHarness -Name 'LogPanelTests' -OutputDirectory (Join-Path $repositoryRoot 'artifacts\log-panel-tests') -WithFormResources -DependencyDirectory $DependencyDirectory -CompilerPath $CompilerPath -BuildProject:$BuildProject
