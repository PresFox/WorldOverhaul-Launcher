# Offline contract tests for repository build scripts. All compiler/process calls
# are mocked; these tests do not compile, deploy, touch the registry, or run a game.
param([string]$OutputRoot = '')
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
if (!$OutputRoot) { $OutputRoot = Join-Path $repository 'artifacts/build-script-tests' }
. (Join-Path $PSScriptRoot 'build-paths.ps1')
$OutputRoot = Resolve-LauncherOutputPath $OutputRoot
$evidenceRoot = Join-Path $OutputRoot ('run-' + [guid]::NewGuid().ToString('N'))
Microsoft.PowerShell.Management\New-Item -ItemType Directory -Path $evidenceRoot -Force | Out-Null
$temporaryBase = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
$fixtureRoot = Join-Path $temporaryBase ('launcher-build-scripts-' + [guid]::NewGuid().ToString('N'))
$checkout = Join-Path $fixtureRoot 'checkout'
Microsoft.PowerShell.Management\New-Item -ItemType Directory -Path $checkout -Force | Out-Null
$ancestor = $checkout
while ($ancestor) {
    if (Test-Path -LiteralPath (Join-Path $ancestor 'SOVIET64.exe')) {
        throw "The fixture must have no game installation ancestor: $ancestor"
    }
    $ancestor = Split-Path $ancestor -Parent
}
$launcherMockState = [pscustomobject]@{
    Trace = [Collections.Generic.List[object]]::new()
    Results = [Collections.Generic.List[object]]::new()
    ConfiguredBuilds = @{}
    Case = 'setup'
}
$oldProgramFiles = ${env:ProgramFiles(x86)}
$global:LASTEXITCODE = 0

function Assert-True([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}
function Assert-Equal($Actual, $Expected, [string]$Message) {
    if ($Actual -cne $Expected) { throw "$Message (expected '$Expected', got '$Actual')" }
}
function Trace-Command([string]$Command, [object[]]$Arguments) {
    $launcherMockState.Trace.Add([pscustomobject]@{case=$launcherMockState.Case;command=$Command;arguments=@($Arguments)})
}
function Assert-OwnedOutput([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    Assert-True ($full -eq $fixtureRoot -or $full -eq $evidenceRoot -or
        $full.StartsWith($fixtureRoot + '\', [StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($evidenceRoot + '\', [StringComparison]::OrdinalIgnoreCase)) "Mock output escapes test ownership: $full"
}
function Write-FixtureFile([string]$Path, [string]$Content = 'test artifact') {
    Assert-OwnedOutput $Path
    Microsoft.PowerShell.Management\New-Item -ItemType Directory -Path (Split-Path $Path -Parent) -Force | Out-Null
    [IO.File]::WriteAllText($Path, $Content)
}
function Argument-After([string[]]$Arguments, [string]$Name) {
    $index = [Array]::IndexOf($Arguments, $Name)
    Assert-True ($index -ge 0 -and $index + 1 -lt $Arguments.Length) "Missing argument $Name"
    return $Arguments[$index + 1]
}
function Assert-Rejected([scriptblock]$Action, [string]$Pattern) {
    $before = $launcherMockState.Trace.Count
    $caught = $null
    try { & $Action | Out-Null } catch { $caught = $_.Exception.Message }
    Assert-True ($null -ne $caught) "Expected rejection matching $Pattern"
    Assert-True ($caught -match $Pattern) "Unexpected rejection: $caught"
    Assert-Equal $launcherMockState.Trace.Count $before 'Rejected inputs must fail before a compiler, process, or registry action'
}
function Test-Case([string]$Name, [scriptblock]$Action) {
    $launcherMockState.Case = $Name
    try {
        & $Action
        $launcherMockState.Results.Add([pscustomobject]@{name=$Name;passed=$true;error=$null})
        Write-Host "PASS $Name"
    } catch {
        $launcherMockState.Results.Add([pscustomobject]@{name=$Name;passed=$false;error=$_.ToString();position=$_.InvocationInfo.PositionMessage})
        Write-Host "FAIL $Name : $_"
    }
}
function Default-Hashes {
    return (@(Get-ChildItem -LiteralPath (Join-Path $checkout 'GuiInjector/distribution') -File -Recurse |
        Sort-Object FullName | ForEach-Object { $_.FullName.Substring($checkout.Length) + ':' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }) -join '\n')
}
function Assert-Publication([string]$Path, [string]$Version, [bool]$Symbols) {
    foreach ($relative in @('worldOverhaul.exe','include/WorldOverhaul.Injector.dll','include/System.Runtime.dll',
        'worldoverhaul_updater.exe','configuration.ini','config/launcher/settings.ini','navigation.ini','README.txt','config/core/settings.ini','bin-exp/diagnostics.menu')) {
        Assert-True (Test-Path -LiteralPath (Join-Path $Path $relative) -PathType Leaf) "Missing publication file $relative"
    }
    Assert-True (!(Test-Path -LiteralPath (Join-Path $Path 'include/test-work'))) 'Test fixtures were published'
    Assert-True (!(Test-Path -LiteralPath (Join-Path $Path 'injector.ini'))) 'Legacy launcher settings were published'
    Assert-True ((Get-Content -LiteralPath (Join-Path $Path 'config/launcher/settings.ini')) -contains 'language=en') 'Launcher language default is missing'
    Assert-Equal (Test-Path -LiteralPath (Join-Path $Path 'include/fake.pdb')) $Symbols 'Publication symbols policy'
    Assert-Equal ((Get-Content -LiteralPath (Join-Path $Path 'launcher-baseline.json') -Raw | ConvertFrom-Json).version) $Version 'Generated publication version'
    Assert-True (!(Test-Path -LiteralPath (Join-Path $Path 'WorldOverhaulLoader.dll'))) 'Ordinary publication included Loader'
    Assert-True (!(Test-Path -LiteralPath (Join-Path $Path 'bin/workshopManager.dll'))) 'Ordinary publication included retired WorkshopManager'
    Assert-Equal (Default-Hashes) $defaultsBefore 'Authored distribution defaults changed'
}

# Functions take precedence over executable lookup in the called scripts. Unknown
# compiler commands and any process/registry interaction fail closed.
function dotnet {
    $arguments = @($args | ForEach-Object { [string]$_ })
    Trace-Command 'dotnet' $arguments
    Assert-Equal $arguments[0] 'publish' 'Unexpected dotnet operation'
    $project = [IO.Path]::GetFullPath($arguments[1])
    Assert-True ($project -eq (Join-Path $checkout 'GuiInjector/WorldOverhaul.Injector.csproj') -or
        $project -eq (Join-Path $checkout 'BuildingEditor/App/WorldOverhaul.BuildingEditor.App.csproj')) 'Foreign project build requested'
    $output = Argument-After $arguments '-o'
    $artifacts = Argument-After $arguments '--artifacts-path'
    Assert-OwnedOutput $output
    Assert-OwnedOutput $artifacts
    Write-FixtureFile (Join-Path $artifacts 'mock-dotnet-output.txt')
    if ($project.EndsWith('WorldOverhaul.Injector.csproj')) {
        foreach ($name in @('worldOverhaul.exe','include/WorldOverhaul.Injector.dll','include/System.Runtime.dll',
            'include/test-work/should-not-ship.txt','include/fake.pdb')) { Write-FixtureFile (Join-Path $output $name) }
    } else { Write-FixtureFile (Join-Path $output 'buildingEditor.exe') }
    $global:LASTEXITCODE = 0
}
function cmake {
    $arguments = @($args | ForEach-Object { [string]$_ })
    Trace-Command 'cmake' $arguments
    if ($arguments -contains '-S') {
        $source = [IO.Path]::GetFullPath((Argument-After $arguments '-S'))
        $build = [IO.Path]::GetFullPath((Argument-After $arguments '-B'))
        Assert-True ($source -eq (Join-Path $checkout 'InjectorUpdater') -or $source -eq $checkout) 'Foreign CMake source requested'
        Assert-OwnedOutput $build
        $launcherMockState.ConfiguredBuilds[$build] = $source
        Write-FixtureFile (Join-Path $build 'CMakeCache.txt') ('CMAKE_HOME_DIRECTORY:INTERNAL=' + $source)
    } elseif ($arguments -contains '--build') {
        $build = [IO.Path]::GetFullPath((Argument-After $arguments '--build'))
        $configuration = Argument-After $arguments '--config'
        Assert-True $launcherMockState.ConfiguredBuilds.ContainsKey($build) 'Building a directory not configured in this test'
        $target = Argument-After $arguments '--target'
        Assert-Equal $target 'worldoverhaul_updater' 'Only local updater compilation is expected in publication tests'
        Write-FixtureFile (Join-Path $build "$configuration/worldoverhaul_updater.exe")
        if ($arguments -contains 'updater_test_parent') { Write-FixtureFile (Join-Path $build "$configuration/updater_test_parent.exe") }
    } else { throw 'Unexpected CMake invocation' }
    $global:LASTEXITCODE = 0
}
function Start-Process {
    param([string]$FilePath, [string[]]$ArgumentList, [string]$WindowStyle, [switch]$Wait,
        [switch]$PassThru, [string]$RedirectStandardOutput, [string]$RedirectStandardError)
    Trace-Command 'Start-Process' @($FilePath, ($ArgumentList -join ' '), $WindowStyle, [bool]$Wait)
    Assert-OwnedOutput $FilePath
    Assert-True (Test-Path -LiteralPath $FilePath -PathType Leaf) 'Mock executable is missing'
    Assert-True ($Wait -and $PassThru -and $WindowStyle -eq 'Hidden') 'Only hidden awaited self-tests are allowed'
    Assert-True (($ArgumentList -join ' ') -match '^--(self-test|ui-smoke-test)( |$)') 'Unexpected process operation'
    Write-FixtureFile $RedirectStandardOutput 'Mocked offline validation passed'
    Write-FixtureFile $RedirectStandardError ''
    return [pscustomobject]@{ExitCode=0}
}
function New-Item {
    param([string[]]$Path, [string]$ItemType, [switch]$Force, [object]$Value)
    foreach ($entry in $Path) {
        if ($entry -match '^(HKCU|HKLM|Registry):') { Trace-Command 'registry' @($entry); throw 'Unexpected registry write' }
        Assert-OwnedOutput $entry
    }
    Microsoft.PowerShell.Management\New-Item @PSBoundParameters
}
function New-ItemProperty { Trace-Command 'New-ItemProperty' $args; throw 'Unexpected registry write' }
function Get-Process { Trace-Command 'Get-Process' $args; throw 'Unexpected process enumeration' }
function Stop-Process { Trace-Command 'Stop-Process' $args; throw 'Unexpected process termination' }
function Wait-Process { Trace-Command 'Wait-Process' $args; throw 'Unexpected process wait' }
function powershell { Trace-Command 'powershell' $args; throw 'Nested process tests are outside the mocked build contract' }

try {
    ${env:ProgramFiles(x86)} = Join-Path $fixtureRoot 'no-installed-toolchain'
    $copied = @('tools/build-paths.ps1','GuiInjector/build.ps1','InjectorUpdater/build-updater.ps1',
        'BuildingEditor/build.ps1','debugInjector/prepare_debug.ps1')
    foreach ($relative in $copied) {
        $target = Join-Path $checkout $relative
        Microsoft.PowerShell.Management\New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $repository $relative) -Destination $target
    }
    $defaults = Join-Path $checkout 'GuiInjector/distribution'
    Microsoft.PowerShell.Management\New-Item -ItemType Directory -Path $defaults -Force | Out-Null
    foreach ($name in @('configuration.ini','config/launcher/settings.ini','navigation.ini','README.txt','settings.ini','launcher-baseline.json','bin-exp/diagnostics.menu')) {
        Microsoft.PowerShell.Management\New-Item -ItemType Directory -Path (Split-Path (Join-Path $defaults $name) -Parent) -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $repository "GuiInjector/distribution/$name") -Destination (Join-Path $defaults $name)
    }
    Write-FixtureFile (Join-Path $checkout 'GuiInjector/WorldOverhaul.Injector.csproj') '<Project />'
    Write-FixtureFile (Join-Path $checkout 'BuildingEditor/App/WorldOverhaul.BuildingEditor.App.csproj') '<Project />'
    $defaultsBefore = Default-Hashes
    $inputHashes = @($copied | ForEach-Object {
        [ordered]@{path=$_;sha256=(Get-FileHash -LiteralPath (Join-Path $checkout $_) -Algorithm SHA256).Hash}
    })
    $inputHashes | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $evidenceRoot 'script-inputs.json') -Encoding UTF8
    $launcher = Join-Path $checkout 'GuiInjector/build.ps1'
    $updater = Join-Path $checkout 'InjectorUpdater/build-updater.ps1'
    $building = Join-Path $checkout 'BuildingEditor/build.ps1'
    $debug = Join-Path $checkout 'debugInjector/prepare_debug.ps1'

    Test-Case 'Launcher defaults work without game/source siblings' {
        & $launcher -Version '7.8.9' | Out-Null
        Assert-Publication (Join-Path $checkout 'artifacts/GuiInjector/publish/RelWithDebInfo') '7.8.9' $true
        $call = @($launcherMockState.Trace | Where-Object { $_.case -eq $launcherMockState.Case -and $_.command -eq 'dotnet' })[0]
        Assert-Equal (Argument-After $call.arguments '-c') 'RelWithDebInfo' 'Default build configuration'
        Assert-True ($call.arguments -contains '-p:Optimize=true') 'RelWithDebInfo publish must optimize'
        Assert-True (@($call.arguments | Where-Object { $_ -like '-p:DefinitionValidatorBuildDir=*artifacts*' }).Count -eq 1) 'Validator build directory was not redirected'
        Assert-True (@($call.arguments | Where-Object { $_ -like '-p:NativeViewerBuildDir=*artifacts*' }).Count -eq 1) 'Viewer build directory was not redirected'
    }
    Test-Case 'Release explicit output preserves authored defaults' {
        $build = Join-Path $evidenceRoot 'release-build'
        $output = Join-Path $evidenceRoot 'release-publish'
        & $launcher -Configuration Release -BuildRoot $build -OutputRoot $output -Version '8.9.10' | Out-Null
        Assert-Publication $output '8.9.10' $false
        Assert-True (Test-Path -LiteralPath (Join-Path $build 'dotnet/mock-dotnet-output.txt')) 'Explicit dotnet artifacts root unused'
    }
    Test-Case 'Explicit prebuilt legacy payload is copied without compilation' {
        $payload = Join-Path $fixtureRoot 'prebuilt'
        Write-FixtureFile (Join-Path $payload 'WorldOverhaulLoader.dll') 'loader fixture'
        Write-FixtureFile (Join-Path $payload 'bin/workshopManager.dll') 'legacy workshop fixture'
        $output = Join-Path $evidenceRoot 'legacy-publish'
        & $launcher -Configuration Release -BuildRoot (Join-Path $evidenceRoot 'legacy-build') -OutputRoot $output -ModArtifactsRoot $payload | Out-Null
        foreach ($name in @('WorldOverhaulLoader.dll','bin/workshopManager.dll')) {
            Assert-Equal (Get-FileHash -LiteralPath (Join-Path $output $name)).Hash (Get-FileHash -LiteralPath (Join-Path $payload $name)).Hash 'Prebuilt payload bytes changed'
        }
        Assert-Equal (Default-Hashes) $defaultsBefore 'Legacy packaging changed authored defaults'
    }
    Test-Case 'Updater defaults work without game ancestor' {
        & $updater -Configuration Release | Out-Null
        Assert-True (Test-Path -LiteralPath (Join-Path $checkout 'artifacts/InjectorUpdater/worldoverhaul_updater.exe')) 'Updater default output escaped artifacts'
    }
    Test-Case 'Updater explicit roots work without game ancestor' {
        $build = Join-Path $evidenceRoot 'updater-build'
        $output = Join-Path $evidenceRoot 'updater-output'
        & $updater -Configuration RelWithDebInfo -BuildRoot $build -OutputRoot $output | Out-Null
        Assert-True (Test-Path -LiteralPath (Join-Path $build 'RelWithDebInfo/worldoverhaul_updater.exe')) 'Explicit updater build path unused'
        Assert-True (Test-Path -LiteralPath (Join-Path $output 'self-test.RelWithDebInfo.stdout.log')) 'Explicit updater output path unused'
    }
    Test-Case 'Building editor defaults require no game or asset screenshot' {
        & $building | Out-Null
        Assert-True (Test-Path -LiteralPath (Join-Path $checkout 'artifacts/BuildingEditor/publish/RelWithDebInfo/buildingEditor.exe')) 'Building editor default output escaped artifacts'
        $calls = @($launcherMockState.Trace | Where-Object { $_.case -eq $launcherMockState.Case -and $_.command -eq 'Start-Process' })
        Assert-Equal $calls.Count 2 'Synthetic building editor test count'
        Assert-True (!(@($calls | Where-Object { $_.arguments[1] -match '--game-root|--screenshot' }).Count)) 'Build without GameRoot requested native assets'
    }
    Test-Case 'Launcher deployment requires explicit GameRoot before building' {
        Assert-Rejected { & $launcher -Deploy } 'explicit -GameRoot'
    }
    Test-Case 'Building editor deployment requires explicit GameRoot before building' {
        Assert-Rejected { & $building -Deploy } 'explicit -GameRoot'
    }
    Test-Case 'Building editor run requires explicit GameRoot before building' {
        Assert-Rejected { & $building -Run } 'explicit -GameRoot'
    }
    Test-Case 'Incomplete explicit prebuilt legacy payload rejects before building' {
        $payload = Join-Path $fixtureRoot 'incomplete-prebuilt'
        Write-FixtureFile (Join-Path $payload 'WorldOverhaulLoader.dll')
        Assert-Rejected { & $launcher -ModArtifactsRoot $payload } 'Missing explicit prebuilt legacy artifact: bin/workshopManager.dll'
    }
    Test-Case 'All build scripts reject source output paths' {
        foreach ($scriptPath in @($launcher,$updater,$building)) {
            Assert-Rejected { & $scriptPath -BuildRoot (Join-Path $checkout 'GuiInjector') } 'overwrite launcher source'
            Assert-Rejected { & $scriptPath -OutputRoot (Join-Path $checkout 'GuiInjector/distribution') } 'overwrite launcher source'
            Assert-Rejected { & $scriptPath -OutputRoot $checkout } 'overwrite launcher source'
            Assert-Rejected { & $scriptPath -OutputRoot $fixtureRoot } 'overwrite launcher source'
        }
    }
    Test-Case 'Debug preparation requires explicit GameRoot' {
        Assert-Rejected { & $debug } 'explicit -GameRoot'
    }
    $fakeGame = Join-Path $fixtureRoot 'integration-game'
    Write-FixtureFile (Join-Path $fakeGame 'SOVIET64.exe') 'not executable'
    Write-FixtureFile (Join-Path $fakeGame 'WorldOverhaul/configuration.ini') "[package.example]`nbinary=bin/WorldOverhaul.dll`n"
    Test-Case 'Launcher deployment leaves legacy settings for first-run migration' {
        $runtime = Join-Path $fakeGame 'WorldOverhaul'
        Write-FixtureFile (Join-Path $runtime 'injector.ini') '$UI_MODE asset_creator'
        & $launcher -Deploy -GameRoot $fakeGame | Out-Null
        Assert-True (!(Test-Path -LiteralPath (Join-Path $runtime 'config/launcher/settings.ini'))) 'Default settings would mask legacy preferences'
        Assert-Equal (Get-Content -LiteralPath (Join-Path $runtime 'injector.ini') -Raw) '$UI_MODE asset_creator' 'Legacy settings changed'
        Assert-True (Test-Path -LiteralPath (Join-Path $runtime 'config/core/settings.ini')) 'Core settings were conflated with launcher settings'
    }
    Test-Case 'Launcher deployment preserves new key-value settings' {
        $settings = Join-Path $fakeGame 'WorldOverhaul/config/launcher/settings.ini'
        Write-FixtureFile $settings "language=ru`nui_mode=asset_creator`n"
        & $launcher -Deploy -GameRoot $fakeGame | Out-Null
        Assert-Equal (Get-Content -LiteralPath $settings -Raw) "language=ru`nui_mode=asset_creator`n" 'Existing launcher settings changed'
    }
    Test-Case 'Fresh launcher deployment seeds new language default' {
        $freshGame = Join-Path $fixtureRoot 'fresh-game'
        Write-FixtureFile (Join-Path $freshGame 'SOVIET64.exe') 'not executable'
        & $launcher -Deploy -GameRoot $freshGame | Out-Null
        Assert-True ((Get-Content -LiteralPath (Join-Path $freshGame 'WorldOverhaul/config/launcher/settings.ini')) -contains 'language=en') 'Fresh settings default missing'
        Assert-True (!(Test-Path -LiteralPath (Join-Path $freshGame 'WorldOverhaul/injector.ini'))) 'Fresh deployment recreated token settings'
    }
    Test-Case 'Debug preparation requires explicit prebuilt mod root' {
        Assert-Rejected { & $debug -GameRoot $fakeGame } 'Provide -ModBuildRoot'
    }
    Test-Case 'Debug missing binary or PDB rejects before process/registry side effects' {
        $mod = Join-Path $fixtureRoot 'debug-prebuilt'
        $before = (Get-ChildItem -LiteralPath $fakeGame -File -Recurse | ForEach-Object { $_.FullName + ':' + (Get-FileHash -LiteralPath $_.FullName).Hash }) -join '\n'
        Assert-Rejected { & $debug -GameRoot $fakeGame -ModBuildRoot $mod } 'Required prebuilt RelWithDebInfo artifact'
        foreach ($file in @('WorldOverhaulLoader.dll','WorldOverhaulLoader.pdb','WorldOverhaul.dll')) {
            Write-FixtureFile (Join-Path $mod "bin/RelWithDebInfo/$file")
        }
        Assert-Rejected { & $debug -GameRoot $fakeGame -ModBuildRoot $mod } 'Required prebuilt RelWithDebInfo artifact.*WorldOverhaul.pdb'
        $after = (Get-ChildItem -LiteralPath $fakeGame -File -Recurse | ForEach-Object { $_.FullName + ':' + (Get-FileHash -LiteralPath $_.FullName).Hash }) -join '\n'
        Assert-Equal $after $before 'Rejected debug preparation changed fixture installation'
        Assert-True (!(Test-Path -LiteralPath (Join-Path $fakeGame 'WorldOverhaul/dumps'))) 'Rejected debug preparation created dump directory'
    }
    Test-Case 'Debug malformed configured destination rejects before side effects' {
        Write-FixtureFile (Join-Path $fakeGame 'WorldOverhaul/configuration.ini') "[component.example]`nbinary=../escape.dll`n"
        Assert-Rejected { & $debug -GameRoot $fakeGame -ModBuildRoot (Join-Path $fixtureRoot 'debug-prebuilt') } 'escapes WorldOverhaulRoot'
    }
    Test-Case 'No foreign CMake source or mod compilation requested' {
        foreach ($entry in @($launcherMockState.Trace | Where-Object { $_.command -eq 'cmake' })) {
            Assert-True (!(@($entry.arguments | Where-Object { $_ -match '^(WorldOverhaulReleaseLatest|WorldOverhaulLoader|WorkshopManager|WorldOverhaul)$' }).Count)) 'A mod compilation target was requested'
            if ($entry.arguments -contains '-S') {
                Assert-Equal ([IO.Path]::GetFullPath((Argument-After $entry.arguments '-S'))) (Join-Path $checkout 'InjectorUpdater') 'Unexpected CMake source tree'
            }
        }
        Assert-Equal (Default-Hashes) $defaultsBefore 'Authored defaults changed across regression suite'
    }
} finally {
    ${env:ProgramFiles(x86)} = $oldProgramFiles
    $launcherMockState.Trace | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $evidenceRoot 'command-trace.json') -Encoding UTF8
    [ordered]@{fixture=$fixtureRoot;gameAncestor=$false;compilerAndProcessCalls='mocked';
        limitation='Script contracts only: project files are stubs, compiler outputs and self-tests are synthetic; native linkage, CRT imports and runtime behavior are not verified.';
        results=@($launcherMockState.Results.ToArray())} |
        ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $evidenceRoot 'results.json') -Encoding UTF8
}
$failures = @($launcherMockState.Results | Where-Object { !$_.passed })
Write-Output "Mocked build-script checks: $($launcherMockState.Results.Count - $failures.Count)/$($launcherMockState.Results.Count) passed. Evidence: $evidenceRoot"
if ($failures.Count) { throw "$($failures.Count) mocked build-script check(s) failed. Fixture retained: $fixtureRoot" }
# Remove only this invocation's generated, verified temp fixture. Retain the
# traces and explicit-output fixtures in OutputRoot for review.
$resolvedFixture = [IO.Path]::GetFullPath($fixtureRoot)
if ((Split-Path $resolvedFixture -Parent) -ne $temporaryBase -or (Split-Path $resolvedFixture -Leaf) -notmatch '^launcher-build-scripts-[0-9a-f]{32}$') {
    throw 'Unsafe fixture cleanup path'
}
Remove-Item -LiteralPath $resolvedFixture -Recurse -Force
