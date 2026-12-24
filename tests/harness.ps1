# The recipe shared by the offline harness runners (run-*-tests.ps1): compile the exact
# project sources with a console entry point, without a test framework, then run the
# harness from its artifact folder. A runner dot-sources this file and passes the
# replay options of its own checks.

# vswhere answers for a Visual Studio installation that has the tool; a Developer
# Command Prompt or Developer PowerShell answers through PATH.
function Find-VisualStudioTool {
    param([string]$RelativePath, [string]$CommandName, [string]$VisualStudioLocator)
    if (Test-Path -LiteralPath $VisualStudioLocator) {
        $tool = & $VisualStudioLocator -latest -products '*' -find $RelativePath | Select-Object -First 1
        if ($tool) { return $tool }
    }
    $command = Get-Command $CommandName -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
}

# A built application folder with its restored runtime DLLs. The usual output folders
# are searched when none is given.
function Resolve-DependencyDirectory {
    param([string]$DependencyDirectory, [string]$ApplicationRoot)
    if (-not $DependencyDirectory) {
        foreach ($relativeDirectory in @('bin\x64\Debug', 'bin\Debug', 'bin\Release', 'bin\Redesign')) {
            $candidateDirectory = Join-Path $ApplicationRoot $relativeDirectory
            if ((Test-Path -LiteralPath (Join-Path $candidateDirectory 'Newtonsoft.Json.dll')) -and
                (Test-Path -LiteralPath (Join-Path $candidateDirectory 'Tesseract.dll'))) {
                $DependencyDirectory = $candidateDirectory
                break
            }
        }
    }
    if (-not $DependencyDirectory -or -not (Test-Path -LiteralPath $DependencyDirectory)) {
        throw 'Build InventoryKamera first, use -BuildProject, or pass -DependencyDirectory containing its restored runtime DLLs.'
    }
    return (Resolve-Path -LiteralPath $DependencyDirectory).Path
}

# Elements of the application project file that match an MSBuild XPath.
function Get-ProjectElement {
    param([string]$ProjectPath, [string]$XPath)
    [xml]$projectXml = Get-Content -LiteralPath $ProjectPath -Raw
    $namespaceManager = [System.Xml.XmlNamespaceManager]::new($projectXml.NameTable)
    $namespaceManager.AddNamespace('build', 'http://schemas.microsoft.com/developer/msbuild/2003')
    return $projectXml.SelectNodes($XPath, $namespaceManager)
}

# The framework assemblies the project references, inside the targeting pack.
function Get-FrameworkReference {
    param([string]$ProjectPath, [string]$ReferenceDirectory)
    foreach ($reference in Get-ProjectElement -ProjectPath $ProjectPath -XPath '//build:Reference') {
        $assemblyName = ([string]$reference.Include).Split(',')[0]
        $referencePath = Join-Path $ReferenceDirectory ($assemblyName + '.dll')
        if (-not (Test-Path -LiteralPath $referencePath)) {
            $referencePath = Join-Path $ReferenceDirectory ('WPF\' + $assemblyName + '.dll')
        }
        if (-not (Test-Path -LiteralPath $referencePath)) {
            throw "Framework reference $assemblyName was not found in the .NET Framework 4.7.2 targeting pack."
        }
        $referencePath
    }
}

# The application's Compile items: the exact sources the project builds.
function Get-ProjectSource {
    param([string]$ProjectPath)
    $applicationRoot = Split-Path -Parent $ProjectPath
    foreach ($source in Get-ProjectElement -ProjectPath $ProjectPath -XPath '//build:Compile') {
        $sourcePath = Join-Path $applicationRoot ([string]$source.Include)
        if (-not (Test-Path -LiteralPath $sourcePath)) { throw "Project source does not exist: $sourcePath" }
        $sourcePath
    }
}

# Builds the application first; the harness needs the restored runtime DLLs of a build.
function Invoke-ApplicationBuild {
    param([string]$ProjectPath, [string]$VisualStudioLocator)
    $buildTool = Find-VisualStudioTool -RelativePath 'MSBuild\**\Bin\MSBuild.exe' -CommandName 'MSBuild.exe' -VisualStudioLocator $VisualStudioLocator
    if (-not $buildTool) { throw 'MSBuild was not found. Run from a Visual Studio Developer PowerShell.' }
    & $buildTool $ProjectPath '/restore' '/nologo' '/verbosity:minimal' '/p:Configuration=Debug' '/p:Platform=x64'
    if ($LASTEXITCODE -ne 0) { throw "Application build failed with exit code $LASTEXITCODE." }
}

# What the harness loads at run time, beside its executable: the application's DLLs and
# native folders, the committed OCR model, and the application's binding redirects.
function Copy-HarnessDependency {
    param([string]$DependencyDirectory, [string]$ApplicationRoot, [string]$OutputDirectory, [string]$TestExecutable)
    foreach ($runtimeLibrary in (Get-ChildItem -LiteralPath $DependencyDirectory -Filter '*.dll' -File)) {
        Copy-Item -LiteralPath $runtimeLibrary.FullName -Destination $OutputDirectory -Force
    }
    foreach ($architectureDirectory in @('x64', 'x86')) {
        $nativeDirectory = Join-Path $DependencyDirectory $architectureDirectory
        if (Test-Path -LiteralPath $nativeDirectory) {
            Copy-Item -LiteralPath $nativeDirectory -Destination $OutputDirectory -Recurse -Force
        }
    }
    # The scanner checks initialize the production OCR engines, which load the committed model.
    $modelDirectory = Join-Path $OutputDirectory 'tessdata'
    New-Item -ItemType Directory -Path $modelDirectory -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $ApplicationRoot 'tessdata\genshin_fast_09_04_21.traineddata') -Destination $modelDirectory -Force
    $applicationConfig = Join-Path $DependencyDirectory 'InventoryKamera.exe.config'
    if (Test-Path -LiteralPath $applicationConfig) {
        Copy-Item -LiteralPath $applicationConfig -Destination ($TestExecutable + '.config') -Force
    }
}

# The .resources the application build compiled its forms' .resx files into, under the
# object folder that matches the dependency folder. A harness that shows a form needs them:
# the form takes its icon and images from there.
function Get-FormResource {
    param([string]$DependencyDirectory, [string]$ApplicationRoot)
    $binDirectory = Join-Path $ApplicationRoot 'bin'
    if (-not $DependencyDirectory.StartsWith($binDirectory + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
        return
    }
    $objectDirectory = Join-Path (Join-Path $ApplicationRoot 'obj') $DependencyDirectory.Substring($binDirectory.Length + 1)
    if (Test-Path -LiteralPath $objectDirectory) {
        Get-ChildItem -LiteralPath $objectDirectory -Filter '*.resources' -File | ForEach-Object { $_.FullName }
    }
}

# Compiles tests\<Name>.cs, the class InventoryKamera.Tests.<Name>, together with the
# application sources into <OutputDirectory>\<Name>.exe.
function Invoke-HarnessCompilation {
    param([string]$Name, [string]$OutputDirectory, [string]$ProjectPath, [string]$ReferenceDirectory, [string]$DependencyDirectory, [string]$CompilerPath, [string[]]$ResourcePath = @())
    $testExecutable = Join-Path $OutputDirectory ($Name + '.exe')
    $compilerArguments = [System.Collections.Generic.List[string]]::new()
    foreach ($argument in @('/nologo', '/target:exe', '/platform:x64', '/langversion:7.3', '/nostdlib+', '/optimize+', "/main:InventoryKamera.Tests.$Name")) {
        $compilerArguments.Add($argument)
    }
    $compilerArguments.Add('/out:"' + $testExecutable + '"')
    $compilerArguments.Add('/reference:"' + (Join-Path $ReferenceDirectory 'mscorlib.dll') + '"')
    $compilerArguments.Add('/reference:"' + (Join-Path $ReferenceDirectory 'Facades\netstandard.dll') + '"')
    foreach ($referencePath in Get-FrameworkReference -ProjectPath $ProjectPath -ReferenceDirectory $ReferenceDirectory) {
        $compilerArguments.Add('/reference:"' + $referencePath + '"')
    }
    foreach ($runtimeLibrary in (Get-ChildItem -LiteralPath $DependencyDirectory -Filter '*.dll' -File)) {
        $compilerArguments.Add('/reference:"' + $runtimeLibrary.FullName + '"')
    }
    foreach ($sourcePath in Get-ProjectSource -ProjectPath $ProjectPath) {
        $compilerArguments.Add('"' + $sourcePath + '"')
    }
    foreach ($resource in $ResourcePath) {
        $compilerArguments.Add('/resource:"' + $resource + '"')
    }
    $compilerArguments.Add('"' + (Join-Path $PSScriptRoot ($Name + '.cs')) + '"')
    $responseFile = Join-Path $OutputDirectory 'compile.rsp'
    [System.IO.File]::WriteAllLines($responseFile, $compilerArguments, [System.Text.UTF8Encoding]::new($false))
    & $CompilerPath ('@' + $responseFile)
    if ($LASTEXITCODE -ne 0) { throw "$Name compilation failed with exit code $LASTEXITCODE." }
}

# Builds and runs one offline harness from artifacts\<folder> with the given arguments.
# A runner passes -DependencyDirectory, -CompilerPath and -BuildProject of its own parameters.
function Invoke-TestHarness {
    [CmdletBinding()]
    param(
        # Test class of tests\<Name>.cs; it declares the entry point.
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$OutputDirectory,
        [string[]]$TestArguments = @(),
        [string]$DependencyDirectory,
        [string]$CompilerPath,
        [switch]$BuildProject,
        # The harness shows one of the application's forms, which needs the resources its build compiled.
        [switch]$WithFormResources
    )
    $ErrorActionPreference = 'Stop'
    $repositoryRoot = Split-Path -Parent $PSScriptRoot
    $projectPath = Join-Path $repositoryRoot 'InventoryKamera\InventoryKamera.csproj'
    $applicationRoot = Split-Path -Parent $projectPath
    $visualStudioLocator = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'

    if (-not $CompilerPath) {
        $CompilerPath = Find-VisualStudioTool -RelativePath 'MSBuild\**\Bin\Roslyn\csc.exe' -CommandName 'csc.exe' -VisualStudioLocator $visualStudioLocator
    }
    if (-not $CompilerPath -or -not (Test-Path -LiteralPath $CompilerPath)) {
        throw 'A modern C# compiler was not found. Install Visual Studio with .NET desktop development, or pass -CompilerPath to Roslyn csc.exe.'
    }
    if ($BuildProject) { Invoke-ApplicationBuild -ProjectPath $projectPath -VisualStudioLocator $visualStudioLocator }
    $DependencyDirectory = Resolve-DependencyDirectory -DependencyDirectory $DependencyDirectory -ApplicationRoot $applicationRoot
    $referenceDirectory = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.2'
    if (-not (Test-Path -LiteralPath (Join-Path $referenceDirectory 'mscorlib.dll'))) {
        throw 'The .NET Framework 4.7.2 targeting pack was not found. Install it through Visual Studio Installer.'
    }

    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $testExecutable = Join-Path $OutputDirectory ($Name + '.exe')
    Copy-HarnessDependency -DependencyDirectory $DependencyDirectory -ApplicationRoot $applicationRoot -OutputDirectory $OutputDirectory -TestExecutable $testExecutable
    $resourcePath = @()
    if ($WithFormResources) {
        $resourcePath = @(Get-FormResource -DependencyDirectory $DependencyDirectory -ApplicationRoot $applicationRoot)
        if ($resourcePath.Count -eq 0) {
            throw "The application's compiled form resources were not found beside $DependencyDirectory. Build the application first."
        }
    }
    Invoke-HarnessCompilation -Name $Name -OutputDirectory $OutputDirectory -ProjectPath $projectPath -ReferenceDirectory $referenceDirectory -DependencyDirectory $DependencyDirectory -CompilerPath $CompilerPath -ResourcePath $resourcePath

    # The harness loads its model and DLLs next to its executable.
    Push-Location -LiteralPath $OutputDirectory
    try {
        & $testExecutable @TestArguments
        if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE." }
    }
    finally { Pop-Location }
}
