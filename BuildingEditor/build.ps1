param(
    [switch]$Run,
    [switch]$Deploy,
    [switch]$SkipChecks,
    [ValidateSet('Debug', 'RelWithDebInfo', 'Release')][string]$Configuration = 'RelWithDebInfo',
    [string]$BuildRoot = '',
    [string]$OutputRoot = '',
    [string]$GameRoot = ''
)
$ErrorActionPreference = 'Stop'
$launcherRoot = Split-Path $PSScriptRoot -Parent
. (Join-Path $launcherRoot 'tools/build-paths.ps1')
if (!$BuildRoot) { $BuildRoot = Join-Path $launcherRoot 'artifacts/BuildingEditor' }
if (!$OutputRoot) { $OutputRoot = Join-Path $BuildRoot "publish/$Configuration" }
$BuildRoot = Resolve-LauncherOutputPath $BuildRoot
$target = Resolve-LauncherOutputPath $OutputRoot
if ($Run -or $Deploy -or $GameRoot) { $GameRoot = Resolve-LauncherGameRoot $GameRoot }
$exe = Join-Path $target 'buildingEditor.exe'
# Retire only the former editor binary in our own reusable publication directory.
# A custom output or an installed Infrastructure binary must never be cleaned up here.
if ($target -eq [IO.Path]::GetFullPath((Join-Path $BuildRoot "publish/$Configuration"))) {
    foreach ($directory in $target, (Join-Path $target 'include')) {
        $stale = Join-Path (Resolve-LauncherOutputPath $directory) 'buildingGraph.dll'
        if ((Test-Path -LiteralPath $stale -PathType Leaf) -and
            !((Get-Item -LiteralPath $stale -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -and
            (Get-FileHash -LiteralPath $stale -Algorithm SHA256).Hash -eq 'DF5ABC6CD5C338D2B6DDEA588C858F90A9BA25C6B118FFC2E4F55203445E4847') {
            Remove-Item -LiteralPath $stale
        }
    }
}
$nativeBuild = Resolve-LauncherOutputPath (Join-Path $BuildRoot 'native-viewer')
cmake -S (Join-Path $launcherRoot 'NativeViewer') -B $nativeBuild -A x64 -DBUILD_TESTING=OFF
if ($LASTEXITCODE -ne 0) { throw 'Native viewer configuration failed.' }
cmake --build $nativeBuild --config $Configuration --target WorldOverhaulNativeViewer --parallel 4
if ($LASTEXITCODE -ne 0) { throw 'Native viewer build failed.' }
$buildArguments = @()
if ($Configuration -ne 'Debug') { $buildArguments += '-p:Optimize=true' }
dotnet publish (Join-Path $PSScriptRoot 'App/WorldOverhaul.BuildingEditor.App.csproj') -c $Configuration -r win-x64 --self-contained true --artifacts-path (Join-Path $BuildRoot 'dotnet') -o $target @buildArguments
if ($LASTEXITCODE -ne 0) { throw 'Building editor build failed.' }
$helperDirectory = Join-Path $target 'include'
New-Item -ItemType Directory -Force -Path $helperDirectory | Out-Null
$helper = Join-Path $helperDirectory 'WorldOverhaul.NativeViewer.exe'
Copy-Item -LiteralPath (Join-Path $nativeBuild "$Configuration/WorldOverhaul.NativeViewer.exe") -Destination $helper -Force
foreach ($graph in 'buildingGraph.dll', 'include/buildingGraph.dll') {
    if (Test-Path -LiteralPath (Join-Path $target $graph)) {
        throw 'Use an empty editor output directory. Only Infrastructure may supply buildingGraph.dll.'
    }
}
foreach ($stray in 'buildingEditor.pdb', 'buildingEditor.dll', 'WorldOverhaul.BuildingEditor.dll', 'WorldOverhaul.BuildingEditor.pdb') {
    if (Test-Path -LiteralPath (Join-Path $target $stray)) { throw "Publish left $stray beside the exe; the bundle must be a single file." }
}
$logs = Join-Path $BuildRoot 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
$gameArguments = if ($GameRoot) { " --game-root `"$GameRoot`"" } else { '' }
if (!$SkipChecks) {
$selfTest = Start-Process -FilePath $exe -ArgumentList ("--self-test" + $gameArguments) -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput (Join-Path $logs 'self-test.stdout.log') -RedirectStandardError (Join-Path $logs 'self-test.stderr.log')
Get-Content -LiteralPath (Join-Path $logs 'self-test.stdout.log') | Select-Object -Last 1
if ($selfTest.ExitCode -ne 0) { throw "Self-test failed (exit $($selfTest.ExitCode)); see $logs" }
$uiSmokeDir = Join-Path $logs 'ui-smoke'
$uiSmoke = Start-Process -FilePath $exe -ArgumentList "--ui-smoke-test `"$uiSmokeDir`"" -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput (Join-Path $logs 'ui-smoke.stdout.log') -RedirectStandardError (Join-Path $logs 'ui-smoke.stderr.log')
Get-Content -LiteralPath (Join-Path $logs 'ui-smoke.stdout.log') | Select-Object -Last 2
if ($uiSmoke.ExitCode -ne 0) { throw "UI smoke test failed (exit $($uiSmoke.ExitCode)); see $logs" }
# The optional native-asset screenshot needs an explicitly selected game; synthetic tests do not.
if ($GameRoot) {
    $shot = Start-Process -FilePath $exe -ArgumentList ("--screenshot `"$(Join-Path $logs 'phase1.png')`"" + $gameArguments) -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput (Join-Path $logs 'screenshot.stdout.log') -RedirectStandardError (Join-Path $logs 'screenshot.stderr.log')
    if ($shot.ExitCode -ne 0) { throw "Screenshot failed (exit $($shot.ExitCode)); see $logs" }
}
}
if ($Deploy) {
    $destination = Resolve-LauncherOutputPath (Join-Path $GameRoot 'WorldOverhaul') -AllowRepositoryAncestor
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -LiteralPath $exe -Destination (Join-Path $destination 'buildingEditor.exe') -Force
    $installedHelperDirectory = Resolve-LauncherOutputPath (Join-Path $destination 'include')
    New-Item -ItemType Directory -Path $installedHelperDirectory -Force | Out-Null
    Copy-Item -LiteralPath $helper -Destination (Join-Path $installedHelperDirectory 'WorldOverhaul.NativeViewer.exe') -Force
    $exe = Join-Path $destination 'buildingEditor.exe'
}
if ($Run) { Start-Process -FilePath $exe -ArgumentList $gameArguments }
Write-Output "Built $Configuration building editor: $exe"
