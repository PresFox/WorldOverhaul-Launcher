param(
    [ValidateSet("RelWithDebInfo", "Debug")][string]$BuildConfiguration = "RelWithDebInfo",
    [string]$GameRoot = '',
    [string]$ModBuildRoot = '',
    [string]$BuildRoot = ''
)
$ErrorActionPreference = "Stop"
$launcherSourceRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $launcherSourceRoot 'tools/build-paths.ps1')
$GameRoot = Resolve-LauncherGameRoot $GameRoot
if (!$ModBuildRoot) { throw 'Provide -ModBuildRoot containing prebuilt mod binaries and PDBs. This script never compiles mod source.' }
$ModBuildRoot = [IO.Path]::GetFullPath($ModBuildRoot)
if (!$BuildRoot) { $BuildRoot = Join-Path $launcherSourceRoot 'artifacts/DebugInjector' }
$launcherBuildDirectory = Resolve-LauncherOutputPath $BuildRoot
$worldOverhaulRoot = Join-Path $GameRoot 'WorldOverhaul'
$buildOutput = Join-Path $ModBuildRoot "bin/$BuildConfiguration"
$loaderBuild = Join-Path $buildOutput "WorldOverhaulLoader.dll"
$injectorBuild = Join-Path $launcherBuildDirectory "bin/$BuildConfiguration/DebugInjector.exe"
$packageBuild = Join-Path $buildOutput "WorldOverhaul.dll"
$configuration = Join-Path $worldOverhaulRoot "configuration.ini"
$binaryRoot = Join-Path $worldOverhaulRoot "bin"
$injectorRuntime = Join-Path $worldOverhaulRoot "DebugInjector.exe"
$dumpDirectory = Join-Path $worldOverhaulRoot "dumps"
$logDirectory = Join-Path $worldOverhaulRoot "logs"

function Copy-NewerArtifact {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Leaf)) {
        throw "$BuildConfiguration artifact does not exist: $Source"
    }

    $destinationDirectory = Split-Path -Parent $Destination
    New-Item -ItemType Directory -Path $destinationDirectory -Force | Out-Null

    if (-not (Test-Path -LiteralPath $Destination -PathType Leaf)) {
        Copy-Item -LiteralPath $Source -Destination $Destination -Force
        Write-Host "Deployed missing artifact: $Destination"
        return
    }

    $sourceHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $Source).Hash
    $destinationHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $Destination).Hash
    if ($sourceHash -eq $destinationHash) {
        Write-Host "Artifact is current: $Destination"
        return
    }

    Copy-Item -LiteralPath $Source -Destination $Destination -Force
    Write-Host "Synchronized changed $BuildConfiguration artifact: $Destination"
}

function Get-ConfiguredRuntimeBinaries {
    param(
        [Parameter(Mandatory = $true)][string]$ConfigurationPath
    )

    $runtimeBinaries = [System.Collections.Generic.List[string]]::new()
    $inRuntimeBinarySection = $false

    foreach ($rawLine in Get-Content -LiteralPath $ConfigurationPath) {
        $line = $rawLine.Trim()
        if ($line.Length -eq 0 -or $line.StartsWith("#")) {
            continue
        }

        if ($line -match '^\[(?<section>[^\]]+)\]$') {
            $inRuntimeBinarySection =
                $Matches.section.StartsWith(
                    "component.",
                    [System.StringComparison]::OrdinalIgnoreCase) -or
                $Matches.section.StartsWith(
                    "package.",
                    [System.StringComparison]::OrdinalIgnoreCase)
            continue
        }

        if ($inRuntimeBinarySection -and
            $line -match '^(?i:binary)\s*=\s*(?<binary>.+?)\s*$') {
            $binary = $Matches.binary.Trim()
            if ($binary.Length -eq 0) {
                throw "A configured runtime binary path is empty in: $ConfigurationPath"
            }

            if (-not $runtimeBinaries.Contains($binary)) {
                $runtimeBinaries.Add($binary)
            }
        }
    }

    return $runtimeBinaries
}

function Resolve-PathWithinRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][string]$RelativePath
    )

    $normalizedRelativePath = $RelativePath.Replace('/', '\')
    if ([System.IO.Path]::IsPathRooted($normalizedRelativePath)) {
        throw "Component binary path must be relative: $RelativePath"
    }

    $rootPath = [System.IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $resolvedPath = [System.IO.Path]::GetFullPath(
        (Join-Path $rootPath $normalizedRelativePath))
    $rootPrefix = $rootPath + [System.IO.Path]::DirectorySeparatorChar
    if (-not $resolvedPath.StartsWith(
            $rootPrefix,
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Component binary path escapes WorldOverhaulRoot: $RelativePath"
    }

    return $resolvedPath
}

function Get-BuildArtifactPath {
    param(
        [Parameter(Mandatory = $true)][string]$BuildRoot,
        [Parameter(Mandatory = $true)][string]$RuntimeRelativePath,
        [Parameter(Mandatory = $true)][string]$Configuration
    )

    $normalizedRelativePath = $RuntimeRelativePath.Replace('/', '\')
    $relativeDirectory = Split-Path -Parent $normalizedRelativePath
    $fileName = Split-Path -Leaf $normalizedRelativePath
    $artifactDirectory = Join-Path $BuildRoot $relativeDirectory
    return Join-Path (Join-Path $artifactDirectory $Configuration) $fileName
}

# The production package and its symbols must come from the selected build,
# even when Loader/Injector already exist. Never fall back to cached Debug files.
function Test-ArtifactsMissing {
    param([Parameter(Mandatory = $true)][string[]]$Artifacts)
    return @($Artifacts | Where-Object {
            -not (Test-Path -LiteralPath $_ -PathType Leaf)
        }).Count -gt 0
}

# Check every supplied artifact and destination before stopping a process,
# changing dump settings, or writing the selected installation.
if (-not (Test-Path -LiteralPath $configuration -PathType Leaf)) {
    throw "WorldOverhaul configuration is missing: $configuration"
}
$configuredBinaries = @(Get-ConfiguredRuntimeBinaries -ConfigurationPath $configuration)
$modBuildArtifacts = @($loaderBuild, $packageBuild)
foreach ($configuredBinary in $configuredBinaries) {
    $null = Resolve-PathWithinRoot -Root $worldOverhaulRoot -RelativePath $configuredBinary
    $modBuildArtifacts += Get-BuildArtifactPath -BuildRoot $ModBuildRoot -RuntimeRelativePath $configuredBinary -Configuration $BuildConfiguration
}
$modBuildArtifacts = @($modBuildArtifacts | Select-Object -Unique | ForEach-Object { $_; [IO.Path]::ChangeExtension($_, '.pdb') })
foreach ($artifact in $modBuildArtifacts) {
    if (-not (Test-Path -LiteralPath $artifact -PathType Leaf)) { throw "Required prebuilt $BuildConfiguration artifact does not exist: $artifact" }
}
$injectorBuildArtifacts = @($injectorBuild, [IO.Path]::ChangeExtension($injectorBuild, '.pdb'))
if (Test-ArtifactsMissing -Artifacts $injectorBuildArtifacts) {
    & cmake -S $launcherSourceRoot -B $launcherBuildDirectory -G 'Visual Studio 17 2022' -A x64 "-DWORLD_OVERHAUL_DEBUG_INJECTOR_OUTPUT_DIR=$(Join-Path $launcherBuildDirectory 'bin')" -DBUILD_TESTING=OFF
    if ($LASTEXITCODE -ne 0) { throw 'Launcher CMake configuration failed.' }
    & cmake --build $launcherBuildDirectory --config $BuildConfiguration --target DebugInjector
    if ($LASTEXITCODE -ne 0) { throw "DebugInjector $BuildConfiguration build failed." }
}
foreach ($artifact in $injectorBuildArtifacts) {
    if (-not (Test-Path -LiteralPath $artifact -PathType Leaf)) { throw "Required local artifact does not exist: $artifact" }
}
# Only the explicitly selected installation can be stopped by this debug command.
$processPaths = @((Join-Path $GameRoot 'SOVIET64.exe'), $injectorRuntime, (Join-Path $worldOverhaulRoot 'debug-injector.exe'))
$selectedProcesses = @(Get-Process -Name SOVIET64,DebugInjector,debug-injector -ErrorAction SilentlyContinue | Where-Object { $_.Path -in $processPaths })
foreach ($process in $selectedProcesses) { Stop-Process -Id $process.Id -Force; Wait-Process -Id $process.Id -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Path $dumpDirectory,$logDirectory,$binaryRoot -Force | Out-Null
$dumpKey = 'HKCU:\Software\Microsoft\Windows\Windows Error Reporting\LocalDumps\SOVIET64.exe'
New-Item -Path $dumpKey -Force | Out-Null
New-ItemProperty -Path $dumpKey -Name 'DumpFolder' -PropertyType ExpandString -Value $dumpDirectory -Force | Out-Null
New-ItemProperty -Path $dumpKey -Name 'DumpType' -PropertyType DWord -Value 2 -Force | Out-Null
New-ItemProperty -Path $dumpKey -Name 'DumpCount' -PropertyType DWord -Value 10 -Force | Out-Null

Copy-NewerArtifact -Source $loaderBuild -Destination (Join-Path $worldOverhaulRoot "WorldOverhaulLoader.dll")
$loaderPdbBuild = [System.IO.Path]::ChangeExtension($loaderBuild, ".pdb")
if (Test-Path -LiteralPath $loaderPdbBuild -PathType Leaf) {
    Copy-NewerArtifact -Source $loaderPdbBuild -Destination (Join-Path $worldOverhaulRoot "WorldOverhaulLoader.pdb")
}

foreach ($configuredBinary in $configuredBinaries) {
    $componentBuild = Get-BuildArtifactPath `
        -BuildRoot $ModBuildRoot `
        -RuntimeRelativePath $configuredBinary `
        -Configuration $BuildConfiguration

    $componentRuntime = Resolve-PathWithinRoot `
        -Root $worldOverhaulRoot `
        -RelativePath $configuredBinary
    Copy-NewerArtifact -Source $componentBuild -Destination $componentRuntime

    $componentPdbBuild = [System.IO.Path]::ChangeExtension($componentBuild, ".pdb")
    if (Test-Path -LiteralPath $componentPdbBuild -PathType Leaf) {
        $componentPdbRuntime = [System.IO.Path]::ChangeExtension($componentRuntime, ".pdb")
        Copy-NewerArtifact -Source $componentPdbBuild -Destination $componentPdbRuntime
    }
}

Copy-NewerArtifact -Source $injectorBuild -Destination $injectorRuntime
$injectorPdbBuild = [System.IO.Path]::ChangeExtension($injectorBuild, ".pdb")
if (Test-Path -LiteralPath $injectorPdbBuild -PathType Leaf) {
    $injectorPdbRuntime = Join-Path $worldOverhaulRoot "DebugInjector.pdb"
    Copy-NewerArtifact -Source $injectorPdbBuild -Destination $injectorPdbRuntime
}

Start-Process -FilePath $injectorRuntime -WindowStyle Hidden

Write-Host "$BuildConfiguration runtime and symbols synchronized. DebugInjector is waiting for VS Code to launch SOVIET64.exe."
