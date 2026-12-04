# Builds the standalone WorldOverhaul injector updater (worldoverhaul_updater.exe).
#
# This is the only supported way to produce the shipped updater: it is a small
# static-CRT Win32 executable that has no dependency on the shipped include/
# runtime, so the launcher can download and run it before the launcher closes.
# The script builds and self-tests; it never deploys, copies into the game or
# touches a live installation.
#
# The Release binary is also written to the output root as
# worldoverhaul_updater.exe, which is the newest-binary root the release
# pipeline reads (Releaser config default INJECTOR_UPDATER). A build with
# -TestHooks is a test-only artifact and is deliberately never placed there.
param(
    [ValidateSet('Release', 'RelWithDebInfo', 'Debug')][string]$Configuration = 'Release',
    [string]$Version = '',
    [switch]$TestHooks,
    [switch]$RunProcessTests,
    [string]$BuildRoot = '',
    [string]$OutputRoot = ''
)
$ErrorActionPreference = 'Stop'

$sourceRoot = $PSScriptRoot
$launcherRoot = Split-Path $sourceRoot -Parent
. (Join-Path $launcherRoot 'tools/build-paths.ps1')
if ($Version -and $Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?$') {
    throw "The updater version must be major.minor.patch[.revision]: $Version"
}
if ($RunProcessTests -and -not $TestHooks) {
    throw 'The process tests need -TestHooks: they drive --test-crash-after-mutations and --timeout-seconds.'
}

if (-not $OutputRoot) { $OutputRoot = Join-Path $launcherRoot 'artifacts/InjectorUpdater' }
if (-not $BuildRoot) {
    # The artifact root is scanned recursively for the newest
    # worldoverhaul_updater.exe, so a test-hook build lives in its own tree and
    # its binaries are renamed below: no file named worldoverhaul_updater.exe is
    # ever left in a test build.
    $prefix = if ($TestHooks) { 'testbuild-' } else { 'build-' }
    $BuildRoot = Join-Path $OutputRoot ($prefix + $Configuration.ToLowerInvariant())
}
$OutputRoot = Resolve-LauncherOutputPath $OutputRoot
$BuildRoot = Resolve-LauncherOutputPath $BuildRoot

$configurationArguments = @('-DINJECTOR_UPDATER_TEST_HOOKS=ON')
if (-not $TestHooks) { $configurationArguments = @('-DINJECTOR_UPDATER_TEST_HOOKS=OFF') }
if ($Version) {
    $configurationArguments += ('-DWORLD_OVERHAUL_INJECTOR_UPDATER_VERSION=' + $Version)
    Write-Host "Stamping version resource $Version"
}

Write-Host "Configuring $BuildRoot"
& cmake -S $sourceRoot -B $BuildRoot -G 'Visual Studio 17 2022' -A x64 @configurationArguments
if ($LASTEXITCODE -ne 0) { throw 'Updater configuration failed.' }

$targets = @('worldoverhaul_updater')
if ($TestHooks) { $targets += 'updater_test_parent' }
Write-Host "Building $($targets -join ', ') ($Configuration)"
& cmake --build $BuildRoot --config $Configuration --target @targets --parallel 6
if ($LASTEXITCODE -ne 0) { throw 'Updater build failed.' }

New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
$builtExe = Join-Path (Join-Path $BuildRoot $Configuration) 'worldoverhaul_updater.exe'
$builtParent = Join-Path (Join-Path $BuildRoot $Configuration) 'updater_test_parent.exe'
if (-not (Test-Path -LiteralPath $builtExe -PathType Leaf)) { throw "The build did not produce $builtExe" }
if ($TestHooks -and -not (Test-Path -LiteralPath $builtParent -PathType Leaf)) {
    throw "The test-hook build did not produce $builtParent"
}
if ($TestHooks) {
    # A test-hook binary must never be mistaken for the shipped updater, so the
    # test build keeps its own names in its own tree.
    $testUpdater = Join-Path (Join-Path $BuildRoot $Configuration) 'worldoverhaul_updater.testhook.exe'
    $testParent = Join-Path (Join-Path $BuildRoot $Configuration) 'updater_test_parent.testhook.exe'
    Move-Item -LiteralPath $builtExe -Destination $testUpdater -Force
    Move-Item -LiteralPath $builtParent -Destination $testParent -Force
    $builtExe = $testUpdater
    $builtParent = $testParent
}

# The updater must stay a single self-contained executable: a shared runtime
# (vcruntime/msvcp/UCRT) or a managed host import would break the download-and-run
# handshake before the launcher closes.
function Test-UpdaterDependencies([string]$exe) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) { Write-Warning 'vswhere.exe is missing; skipping the dependency check.'; return }
    $installation = (& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1)
    if (-not $installation) { Write-Warning 'No Visual Studio C++ toolset found; skipping the dependency check.'; return }
    $dumpbin = Get-ChildItem -LiteralPath (Join-Path $installation 'VC\Tools\MSVC') -Directory |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName 'bin\Hostx64\x64\dumpbin.exe' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Select-Object -First 1
    if (-not $dumpbin) { Write-Warning 'dumpbin.exe is missing; skipping the dependency check.'; return }
    $dependents = & $dumpbin /nologo /dependents $exe | Select-String -Pattern '^\s+[A-Za-z0-9_.\-]+\.dll$' | ForEach-Object { $_.Line.Trim() }
    if (-not $dependents) { throw "dumpbin reported no dependencies for $exe" }
    $forbidden = @($dependents | Where-Object { $_ -match '(?i)(vcruntime|msvcp|concrt|ucrtbase|api-ms-win-crt|hostfxr|coreclr)' })
    if ($forbidden) { throw ('The updater must not depend on a shared or managed runtime; found: ' + ($forbidden -join ', ')) }
    Write-Host ('Dependencies verified (static CRT, Win32 only): ' + ($dependents -join ', '))
}
Test-UpdaterDependencies $builtExe

$selfTestOutput = Join-Path $OutputRoot ('self-test.' + $Configuration + '.stdout.log')
$selfTestErrors = Join-Path $OutputRoot ('self-test.' + $Configuration + '.stderr.log')
$selfTest = Start-Process -FilePath $builtExe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput $selfTestOutput -RedirectStandardError $selfTestErrors
Get-Content -LiteralPath $selfTestOutput | Select-Object -Last 1
if ($selfTest.ExitCode -ne 0) { throw "The updater self-test failed (exit $($selfTest.ExitCode)); see $selfTestOutput" }

if ($RunProcessTests) {
    Write-Host 'Running the isolated updater process tests'
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $sourceRoot 'tests\run_process_tests.ps1') -UpdaterExe $builtExe -ParentExe $builtParent
    if ($LASTEXITCODE -ne 0) { throw 'The updater process tests failed.' }
}

if ($Configuration -eq 'Release' -and -not $TestHooks) {
    $shipped = Join-Path $OutputRoot 'worldoverhaul_updater.exe'
    Copy-Item -LiteralPath $builtExe -Destination $shipped -Force
    Write-Output ('Release updater copied to ' + $shipped)
}
Write-Output ('Built ' + $builtExe)
