# Development entry point for the sourceCode/launcher checkout in _WODEV.
param(
    [ValidateSet('Debug', 'RelWithDebInfo', 'Release')][string]$Configuration = 'RelWithDebInfo',
    [switch]$ShowPaths
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools/build-paths.ps1')

$sourceCode = Split-Path $PSScriptRoot -Parent
if ((Split-Path $sourceCode -Leaf) -ne 'sourceCode') {
    throw 'This command expects the sourceCode/launcher workspace layout. For a standalone build, use GuiInjector/build.ps1.'
}
$workspace = Split-Path $sourceCode -Parent
# A mounted projects directory (for example C:\projects) can point to another
# drive. Resolve that workspace mount before checking the build and game paths.
$projects = Get-Item -LiteralPath (Split-Path $workspace -Parent) -Force
if ($projects.LinkType -eq 'Junction') {
    $workspace = Join-Path ([string]$projects.Target) (Split-Path $workspace -Leaf)
}
$buildRoot = Resolve-LauncherOutputPath (Join-Path $workspace 'build/launcher')
$publishRoot = Resolve-LauncherOutputPath (Join-Path $buildRoot "publish/$Configuration")
$gameRoot = Resolve-LauncherGameRoot (Join-Path $workspace 'gameDev')
$runtime = Resolve-LauncherOutputPath (Join-Path $gameRoot 'WorldOverhaul')

if ($ShowPaths) {
    [pscustomobject]@{
        Configuration = $Configuration
        Source        = $PSScriptRoot
        Build         = $buildRoot
        Publication   = $publishRoot
        GameRoot      = $gameRoot
        LauncherExe   = Join-Path $runtime 'worldOverhaul.exe'
        LauncherDll   = Join-Path $runtime 'include/WorldOverhaul.Injector.dll'
        UpdaterExe    = Join-Path $runtime 'worldoverhaul_updater.exe'
    }
    return
}

& (Join-Path $PSScriptRoot 'GuiInjector/build.ps1') -Configuration $Configuration `
    -BuildRoot $buildRoot -OutputRoot $publishRoot -Deploy -GameRoot $gameRoot -LauncherRuntimeOnly
