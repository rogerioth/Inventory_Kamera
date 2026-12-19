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
    # Stopping one that runs as administrator asks for that permission again.
    [switch]$CloseRunning,
    [string]$MSBuildPath
)

$ErrorActionPreference = 'Stop'
# Builds the application project (the solution's installer project only builds inside Visual
# Studio) and starts Inventory Kamera from its output folder as administrator.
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

# An instance that runs as administrator, as the one started below, hides its path from a shell
# that does not (Process.Path is empty). Windows still answers a query limited to the image
# name for the current account. Without it such an instance would slip past the check below and
# only fail the build on the locked executable.
function Get-InstancePath($instance) {
    $path = $null
    try { $path = $instance.Path }
    # Unreadable, as for an instance that runs as administrator: the limited query below is tried instead.
    catch { $path = $null }
    if ($path) { return $path }
    if (-not ('ProcessImagePath' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class ProcessImagePath
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    // Returns null for a process the current account cannot open.
    public static string Read(int processId)
    {
        // PROCESS_QUERY_LIMITED_INFORMATION
        IntPtr process = OpenProcess(0x1000, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            uint size = 1024;
            StringBuilder name = new StringBuilder((int)size);
            return QueryFullProcessImageNameW(process, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(process); }
    }
}
'@
    }
    return [ProcessImagePath]::Read($instance.Id)
}

# Only instances started from this output folder block the build; another configuration keeps running.
$running = @(foreach ($instance in @(Get-Process -Name 'InventoryKamera' -ErrorAction SilentlyContinue)) {
    # The path is unreadable for processes started by another account; those are left alone.
    $path = Get-InstancePath $instance
    if ($path -and [string]::Equals($path, $executable, [StringComparison]::OrdinalIgnoreCase)) { $instance }
})
if ($running.Count -gt 0) {
    $identifiers = $running.Id -join ', '
    if (-not $CloseRunning) {
        throw "Inventory Kamera is already running from $outputDirectory (PID $identifiers). Close it before building, or pass -CloseRunning to let this script stop it."
    }
    Write-Host "Stopping the running Inventory Kamera (PID $identifiers)."
    # An instance that runs as administrator refuses the stop of a shell that does not.
    $elevated = @(foreach ($instance in $running) {
        try { Stop-Process -InputObject $instance -Force -ErrorAction Stop } catch { $instance }
    })
    if ($elevated.Count -gt 0) {
        Write-Host 'Allow the administrator prompt that stops the elevated instance.'
        $argumentList = @('/F')
        foreach ($instance in $elevated) { $argumentList += "/PID $($instance.Id)" }
        try {
            Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\taskkill.exe') -ArgumentList $argumentList -Verb RunAs -Wait | Out-Null
        }
        catch {
            throw "The elevated Inventory Kamera (PID $($elevated.Id -join ', ')) was not stopped ($($_.Exception.Message)): the administrator prompt was declined or failed. Close it yourself and run again."
        }
    }
    $running | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue
    $left = @($running | Where-Object { -not $_.HasExited })
    if ($left.Count -gt 0) { throw "Inventory Kamera (PID $($left.Id -join ', ')) could not be stopped." }
}

$target = if ($Rebuild) { 'Rebuild' } else { 'Build' }
Write-Host "Building $Configuration $Platform"
& $MSBuildPath $projectPath '/restore' "/t:$target" '/nologo' '/verbosity:minimal' "/p:Configuration=$Configuration" "/p:Platform=$Platform"
if ($LASTEXITCODE -ne 0) { throw "$Configuration $Platform build failed with exit code $LASTEXITCODE." }
if (-not (Test-Path -LiteralPath $executable)) { throw "The build reported success but did not produce $executable." }

# A game started as administrator only takes the clicks and keys of a program that is an
# administrator as well; the scan otherwise stops with "The cursor could not reach the game".
# Windows asks for consent unless this shell already is one.
$administrator = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $administrator) { Write-Host 'Allow the administrator prompt that starts Inventory Kamera.' }
try {
    $process = Start-Process -FilePath $executable -WorkingDirectory $outputDirectory -Verb RunAs -PassThru
}
catch {
    throw "Inventory Kamera was not started from ${outputDirectory}: Windows did not grant administrator rights ($($_.Exception.Message)). The prompt was declined or cannot be shown by this session; start the script from an elevated shell instead."
}
Write-Host "Started Inventory Kamera (PID $($process.Id)) from $outputDirectory"
