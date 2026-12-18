[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [ValidateSet('x64', 'AnyCPU', 'x86')]
    [string]$Platform = 'x64',
    # Discard the previous intermediate output before compiling.
    [switch]$Rebuild,
    # Stop an instance already running from the same output folder. Without this switch such an
    # instance stops the script, because the build cannot replace its executable in place.
    [switch]$CloseRunning,
    [string]$MSBuildPath
)

$ErrorActionPreference = 'Stop'
# Builds the application project (the solution's installer project only builds inside Visual
# Studio) and starts Inventory Kamera from its output folder.
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repositoryRoot 'InventoryKamera\InventoryKamera.csproj'
# The project's OutputPath: AnyCPU writes to bin\<Configuration>, the other platforms to bin\<Platform>\<Configuration>.
$outputDirectory = if ($Platform -eq 'AnyCPU') { Join-Path $repositoryRoot "InventoryKamera\bin\$Configuration" }
    else { Join-Path $repositoryRoot "InventoryKamera\bin\$Platform\$Configuration" }
$executable = Join-Path $outputDirectory 'InventoryKamera.exe'

$visualStudioLocator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not $MSBuildPath -and (Test-Path -LiteralPath $visualStudioLocator)) {
    $MSBuildPath = & $visualStudioLocator -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
}
if (-not $MSBuildPath) {
    # A Developer Command Prompt or Developer PowerShell for Visual Studio puts MSBuild on PATH.
    $onPath = Get-Command MSBuild.exe -ErrorAction SilentlyContinue
    if ($onPath) { $MSBuildPath = $onPath.Source }
}
if (-not $MSBuildPath -or -not (Test-Path -LiteralPath $MSBuildPath)) {
    throw 'MSBuild was not found. Install Visual Studio with the .NET desktop development workload, run from a Developer PowerShell, or pass -MSBuildPath.'
}

# Only instances started from this output folder block the build; another configuration keeps running.
$running = @(foreach ($instance in @(Get-Process -Name 'InventoryKamera' -ErrorAction SilentlyContinue)) {
    # The path is unreadable for processes started by another account; those are left alone.
    $path = $null
    try { $path = $instance.Path } catch { }
    if ($path -and [string]::Equals($path, $executable, [StringComparison]::OrdinalIgnoreCase)) { $instance }
})
if ($running.Count -gt 0) {
    $identifiers = $running.Id -join ', '
    if (-not $CloseRunning) {
        throw "Inventory Kamera is already running from $outputDirectory (PID $identifiers). Close it before building, or pass -CloseRunning to let this script stop it."
    }
    Write-Host "Stopping the running Inventory Kamera (PID $identifiers)."
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
}

$target = if ($Rebuild) { 'Rebuild' } else { 'Build' }
Write-Host "Building $Configuration $Platform"
& $MSBuildPath $projectPath '/restore' "/t:$target" '/nologo' '/verbosity:minimal' "/p:Configuration=$Configuration" "/p:Platform=$Platform"
if ($LASTEXITCODE -ne 0) { throw "$Configuration $Platform build failed with exit code $LASTEXITCODE." }
if (-not (Test-Path -LiteralPath $executable)) { throw "The build reported success but did not produce $executable." }

$process = Start-Process -FilePath $executable -WorkingDirectory $outputDirectory -PassThru
Write-Host "Started Inventory Kamera (PID $($process.Id)) from $outputDirectory"
