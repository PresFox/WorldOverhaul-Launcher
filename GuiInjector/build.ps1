param(
    [switch]$Deploy,
    [ValidateSet('Debug', 'RelWithDebInfo', 'Release')][string]$Configuration = 'RelWithDebInfo',
    [string]$BuildRoot = '',
    [string]$OutputRoot = '',
    [string]$GameRoot = '',
    [string]$Version = '',
    # Optional legacy installer payload only. These are prebuilt artifacts, never source.
    [string]$ModArtifactsRoot = '',
    [switch]$LauncherRuntimeOnly
)
$ErrorActionPreference = 'Stop'
$sourceRoot = $PSScriptRoot
$launcherRoot = Split-Path $sourceRoot -Parent
. (Join-Path $launcherRoot 'tools/build-paths.ps1')
if (!$BuildRoot) { $BuildRoot = Join-Path $launcherRoot 'artifacts/GuiInjector' }
if (!$OutputRoot) { $OutputRoot = Join-Path $BuildRoot "publish/$Configuration" }
$BuildRoot = Resolve-LauncherOutputPath $BuildRoot
$OutputRoot = Resolve-LauncherOutputPath $OutputRoot
if ($BuildRoot -eq $OutputRoot -or $BuildRoot.StartsWith($OutputRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'OutputRoot must not contain or equal BuildRoot.'
}
if ($LauncherRuntimeOnly -and !$Deploy) { throw '-LauncherRuntimeOnly requires -Deploy.' }
if ($Deploy) { $GameRoot = Resolve-LauncherGameRoot $GameRoot }
$defaults = Join-Path $sourceRoot 'distribution'
foreach ($name in @('configuration.ini','config/launcher/settings.ini','navigation.ini','README.txt','settings.ini','launcher-baseline.json')) {
    if (!(Test-Path -LiteralPath (Join-Path $defaults $name) -PathType Leaf)) { throw "Missing launcher-owned distribution default: $name" }
}
$baseline = Get-Content -LiteralPath (Join-Path $defaults 'launcher-baseline.json') -Raw | ConvertFrom-Json
if ($baseline.schemaVersion -ne 1 -or $baseline.version -notmatch '^\d+\.\d+\.\d+(\.0)?$') { throw 'Invalid authored launcher baseline.' }
if (!$Version) { $Version = [string]$baseline.version }
if ($Version -notmatch '^\d+\.\d+\.\d+(\.0)?$' -or @($Version.Split('.') | Where-Object { [long]$_ -gt 65535 }).Count) {
    throw 'Version must be major.minor.patch[.0] with components in 0..65535.'
}
if ($ModArtifactsRoot) {
    $ModArtifactsRoot = [IO.Path]::GetFullPath($ModArtifactsRoot)
    foreach ($name in @('WorldOverhaulLoader.dll','bin/workshopManager.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $ModArtifactsRoot $name) -PathType Leaf)) { throw "Missing explicit prebuilt legacy artifact: $name" }
    }
}
if (Test-Path -LiteralPath $OutputRoot) {
    if (@(Get-ChildItem -LiteralPath $OutputRoot -Force).Count -gt 0 -and !(Test-Path -LiteralPath (Join-Path $OutputRoot 'worldOverhaul.exe') -PathType Leaf)) {
        throw 'OutputRoot is not an empty directory or a previous launcher publication.'
    }
}
New-Item -ItemType Directory -Path $BuildRoot -Force | Out-Null
$publishRoot = Join-Path $BuildRoot ('publish-pending-' + [guid]::NewGuid().ToString('N'))
$buildArguments = @("-p:Version=$Version", "-p:DefinitionValidatorBuildDir=$(Join-Path $BuildRoot 'native-validator')",
    "-p:NativeViewerBuildDir=$(Join-Path $BuildRoot 'native-viewer')")
if ($Configuration -ne 'Debug') { $buildArguments += '-p:Optimize=true' }
dotnet publish (Join-Path $sourceRoot 'WorldOverhaul.Injector.csproj') -c $Configuration -r win-x64 --self-contained true --artifacts-path (Join-Path $BuildRoot 'dotnet') -o $publishRoot @buildArguments
if ($LASTEXITCODE -ne 0) { throw 'Injector build failed.' }
# Exercise the published apphost and its bundled runtime without a global dotnet host.
$testOutput = Join-Path $BuildRoot "self-test.$Configuration.stdout.log"
$testErrors = Join-Path $BuildRoot "self-test.$Configuration.stderr.log"
$validation = Start-Process -FilePath (Join-Path $publishRoot 'worldOverhaul.exe') -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput $testOutput -RedirectStandardError $testErrors
Get-Content -LiteralPath $testOutput
Get-Content -LiteralPath $testErrors
if ($validation.ExitCode -ne 0) { throw 'Injector validation failed.' }
$updaterOutput = Join-Path $BuildRoot 'updater'
& (Join-Path $launcherRoot 'InjectorUpdater/build-updater.ps1') -Configuration $Configuration -Version $Version -OutputRoot $updaterOutput -BuildRoot (Join-Path $BuildRoot 'updater-build')
Copy-Item -LiteralPath (Join-Path $BuildRoot "updater-build/$Configuration/worldoverhaul_updater.exe") -Destination $publishRoot
foreach ($name in @('configuration.ini','navigation.ini','README.txt')) {
    Copy-Item -LiteralPath (Join-Path $defaults $name) -Destination $publishRoot
}
New-Item -ItemType Directory -Path (Join-Path $publishRoot 'config/core') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $defaults 'settings.ini') -Destination (Join-Path $publishRoot 'config/core/settings.ini')
New-Item -ItemType Directory -Path (Join-Path $publishRoot 'config/launcher') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $defaults 'config/launcher/settings.ini') -Destination (Join-Path $publishRoot 'config/launcher/settings.ini')
New-Item -ItemType Directory -Path (Join-Path $publishRoot 'bin-exp') -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $defaults 'bin-exp') -Filter '*.menu' -File | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $publishRoot ('bin-exp/' + $_.Name))
}
# Only the generated package marker reflects a version override; authored defaults are immutable inputs.
[ordered]@{schemaVersion=1;version=$Version} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $publishRoot 'launcher-baseline.json') -Encoding UTF8
if ($ModArtifactsRoot) {
    New-Item -ItemType Directory -Path (Join-Path $publishRoot 'bin') -Force | Out-Null
    foreach ($name in @('WorldOverhaulLoader.dll','bin/workshopManager.dll')) {
        Copy-Item -LiteralPath (Join-Path $ModArtifactsRoot $name) -Destination (Join-Path $publishRoot $name)
    }
}
# Test fixtures are never publication content.
$testWork = [IO.Path]::GetFullPath((Join-Path $publishRoot 'include/test-work'))
if (!$testWork.StartsWith($publishRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe test cleanup path.' }
if (Test-Path -LiteralPath $testWork) { Remove-Item -LiteralPath $testWork -Recurse -Force }
if ($Configuration -eq 'Release') { Get-ChildItem -LiteralPath $publishRoot -Filter '*.pdb' -File -Recurse | Remove-Item -Force }
# Promote only a validated package, with a rollback copy of the preceding publication.
$backup = $null
New-Item -ItemType Directory -Path (Split-Path $OutputRoot -Parent) -Force | Out-Null
if (Test-Path -LiteralPath $OutputRoot) {
    $backup = Resolve-LauncherOutputPath ($OutputRoot + '.previous-' + [guid]::NewGuid().ToString('N'))
    Move-Item -LiteralPath $OutputRoot -Destination $backup
}
try { Move-Item -LiteralPath $publishRoot -Destination $OutputRoot } catch {
    if ($backup) { Move-Item -LiteralPath $backup -Destination $OutputRoot }
    throw
}
if ($Deploy) {
    $destination = Resolve-LauncherOutputPath (Join-Path $GameRoot 'WorldOverhaul') -AllowRepositoryAncestor
    $deployFiles = @(Get-ChildItem -LiteralPath $OutputRoot -File -Recurse)
    if ($LauncherRuntimeOnly) {
        # gameDev has its own settings, component packages, building editor and viewer.
        $deployFiles = @($deployFiles | Where-Object {
            $relative = $_.FullName.Substring($OutputRoot.Length + 1).Replace('\','/')
            $relative -in @('worldOverhaul.exe','worldoverhaul_updater.exe') -or
                ($relative.StartsWith('include/', [StringComparison]::OrdinalIgnoreCase) -and
                 $_.Name -notlike 'WorldOverhaul.BuildingEditor.*' -and
                 $_.Name -notlike 'WorldOverhaul.NativeViewer.*' -and
                 $_.Name -notlike 'buildingGraph.*')
        })
    }
    foreach ($file in $deployFiles) {
        $relative = $file.FullName.Substring($OutputRoot.Length + 1)
        $target = Join-Path $destination $relative
        $null = Resolve-LauncherOutputPath (Split-Path $target -Parent) -AllowRepositoryAncestor
        if ((Test-Path -LiteralPath $target) -and ((Get-Item -LiteralPath $target -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Deployment target is a link: $target"
        }
    }
    foreach ($file in $deployFiles) {
        $relative = $file.FullName.Substring($OutputRoot.Length + 1)
        $target = Join-Path $destination $relative
        # Authored defaults seed absent files; installation settings remain user-owned.
        if ($relative.EndsWith('.ini', [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $target)) { continue }
        # Leave the new settings path absent so first launch can import the user's
        # existing preferences instead of mistaking release defaults for a choice.
        if ($relative.Replace('\','/') -eq 'config/launcher/settings.ini' -and
            @('injector.ini','config/gui_injector/injector.ini','config/gui_injector/preferences.ini').Where({ Test-Path -LiteralPath (Join-Path $destination $_) -PathType Leaf }).Count) { continue }
        New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target -Force
    }
    Write-Output "Deployed launcher files to $destination; existing INI files preserved."
}
Write-Output "Published self-contained $Configuration launcher to $OutputRoot"
