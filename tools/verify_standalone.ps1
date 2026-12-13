param(
    [Parameter(Mandatory=$true)][string]$VerificationRoot,
    [string]$SourceRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$GameFixtureRoot,
    [ValidateSet('RelWithDebInfo','Release','Debug')][string]$Configuration = 'RelWithDebInfo'
)
$ErrorActionPreference = 'Stop'
$SourceRoot = (Resolve-Path -LiteralPath $SourceRoot).Path
$VerificationRoot = [IO.Path]::GetFullPath($VerificationRoot)
if (Test-Path -LiteralPath $VerificationRoot) { throw 'Use a new verification directory; existing evidence is never overwritten.' }
if ($VerificationRoot.StartsWith($SourceRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The verification checkout must be outside the source tree.'
}
$checkout = Join-Path $VerificationRoot 'checkout'
$logs = Join-Path $VerificationRoot 'logs'
New-Item -ItemType Directory -Path $checkout,$logs -Force | Out-Null
if ($GameFixtureRoot) { $GameFixtureRoot = (Resolve-Path -LiteralPath $GameFixtureRoot).Path }

function Invoke-Logged([string]$Name, [string]$Command, [string[]]$Arguments) {
    Write-Host "Running $Name"
    $log = Join-Path $logs "$Name.log"
    & $Command @Arguments *> $log
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $log -Tail 50 | Write-Host
        throw "$Name failed ($LASTEXITCODE). See $log"
    }
}

# Include dirty and untracked source, but exclude ignored compiler outputs.
$files = @(& git -C $SourceRoot ls-files --cached --others --exclude-standard)
if ($LASTEXITCODE -ne 0 -or !$files.Count) { throw 'Could not inventory working source.' }
$manifest = @(foreach ($relative in $files) {
    $source = Join-Path $SourceRoot $relative
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { continue }
    if ((Get-Item -LiteralPath $source).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Source links are not allowed in the isolated proof: $source"
    }
    $destination = Join-Path $checkout $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination
    [pscustomobject]@{ Path=$relative; Sha256=(Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash }
})
$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $VerificationRoot 'source-manifest.json') -Encoding utf8

$native = Join-Path $VerificationRoot 'native'
$configure = @('-S',$checkout,'-B',$native,'-A','x64','-DBUILD_TESTING=ON')
if ($GameFixtureRoot) { $configure += "-DNATIVE_VIEWER_TEST_GAME_ROOT=$GameFixtureRoot" }
Invoke-Logged 'native-configure' 'cmake' $configure
Invoke-Logged 'native-build' 'cmake' @('--build',$native,'--config',$Configuration,'--parallel','4')
Invoke-Logged 'native-tests' 'ctest' @('--test-dir',$native,'-C',$Configuration,'--output-on-failure')

$publish = Join-Path $VerificationRoot 'publish'
$managed = Join-Path $VerificationRoot 'managed'
$validator = Join-Path $VerificationRoot 'publish-validator'
$viewer = Join-Path $VerificationRoot 'publish-viewer'
$launcherProject = Join-Path $checkout 'GuiInjector/WorldOverhaul.Injector.csproj'
Invoke-Logged 'launcher-publish' 'dotnet' @('publish',$launcherProject,'-c',$Configuration,'-r','win-x64','--self-contained','true',
    '--artifacts-path',$managed,'-o',$publish,'-p:RestoreLockedMode=true',"-p:DefinitionValidatorBuildDir=$validator","-p:NativeViewerBuildDir=$viewer")
if (Test-Path -LiteralPath (Join-Path $publish 'include/buildingGraph.dll')) {
    throw 'Standalone launcher verification requires a pre-sync installation without the Infrastructure graph DLL.'
}
$buildingProject = Join-Path $checkout 'BuildingEditor/App/WorldOverhaul.BuildingEditor.App.csproj'
Invoke-Logged 'building-publish' 'dotnet' @('publish',$buildingProject,'-c',$Configuration,'-r','win-x64','--self-contained','true',
    '--artifacts-path',$managed,'-o',(Join-Path $VerificationRoot 'building-publish'),'-p:RestoreLockedMode=true')

# The console host makes diagnostics observable without displaying any UI.
Invoke-Logged 'launcher-self-tests' 'dotnet' @((Join-Path $publish 'include/WorldOverhaul.Injector.dll'),'--self-test')
# Tests write private scratch data beside the managed entry point. Keep it as
# evidence outside the publication, rather than shipping it or deleting it.
$testWork = [IO.Path]::GetFullPath((Join-Path $publish 'include/test-work'))
$testEvidence = [IO.Path]::GetFullPath((Join-Path $VerificationRoot 'self-test-fixtures'))
if (!$testWork.StartsWith($publish + '\', [StringComparison]::OrdinalIgnoreCase) -or
    !$testEvidence.StartsWith($VerificationRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Invalid self-test evidence paths.'
}
if (Test-Path -LiteralPath $testWork) { Move-Item -LiteralPath $testWork -Destination $testEvidence }
if ($GameFixtureRoot) {
    Write-Host 'Asset-backed native tests used the explicit copied fixture. Managed missing-fixture skips are listed individually in their log.'
}
$exports = @()
foreach ($project in @($launcherProject,$buildingProject,(Join-Path $checkout 'BuildingEditor/Editor/WorldOverhaul.BuildingEditor.csproj'))) {
    $name = [IO.Path]::GetFileNameWithoutExtension($project)
    $export = Join-Path $logs "$name-items.json"
    & dotnet msbuild $project -nologo '-getItem:Compile,ProjectReference,EmbeddedResource,AvaloniaResource' > $export
    if ($LASTEXITCODE -ne 0) { throw "MSBuild inventory failed: $project" }
    $exports += $export
}
$audit = @((Join-Path $checkout 'tools/audit_source_boundary.py'),'--source',$checkout,
    '--build',$native,'--build',$validator,'--build',$viewer,'--build',$managed,
    '--allow',"${env:ProgramFiles}/Microsoft Visual Studio",'--allow',"${env:ProgramFiles(x86)}/Windows Kits",
    '--allow',"${env:ProgramFiles}/dotnet",'--report',(Join-Path $VerificationRoot 'source-boundary.json'))
foreach ($export in $exports) { $audit += @('--msbuild-items',$export) }
Invoke-Logged 'source-boundary' 'python' $audit
Write-Host "Standalone build and offline checks complete: $VerificationRoot"
