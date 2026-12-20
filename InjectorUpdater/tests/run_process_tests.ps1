# End-to-end process tests for worldoverhaul_updater.exe.
#
# These run the shipped executable the way the launcher does. Every fixture lives
# under the work root (a temporary folder), the stand-in launcher is the compiled
# updater_test_parent.exe copied into the fixture as worldOverhaul.exe, and
# nothing here touches the game, the real launcher or a live installation.
#
#   success        payload applied, receipt committed, launcher restarted
#   migration      authenticated replacement plan runs once per installation
#   handshake      the ready file exists before anything is mutated
#   identity       a wrong creation stamp or a dead parent is refused
#   tamper         manifest digest, payload digest and version mismatches are refused
#   concurrency    a second updater for the same install root is refused
#   timeout        a launcher that never exits leaves the install root alone
#   interrupted    a forced mid-apply stop is recovered by the next launch
#   restart        a launcher that disappeared is reported after the update applied
#   ready-path     a handshake file outside cache/gui_injector is refused before anything is written
#   reparse        a junction anywhere under the install root is refused before a byte is written
#
# Requires a build configured with -DINJECTOR_UPDATER_TEST_HOOKS=ON: the crash
# hook (--test-crash-after-mutations) and --timeout-seconds only exist there.
param(
    [Parameter(Mandatory = $true)][string]$UpdaterExe,
    [Parameter(Mandatory = $true)][string]$ParentExe,
    [string]$WorkRoot,
    [switch]$CompareOnly
)

$ErrorActionPreference = 'Stop'

$script:Checks = 0
$script:Failures = 0
$script:Fixtures = @()
$defaultLeaf = 'worldoverhaul-updater-process-tests'

function Write-Text([string]$path, [string]$text) {
    [System.IO.File]::WriteAllText($path, $text, (New-Object System.Text.UTF8Encoding($false)))
}
function Read-Text([string]$path) { [System.IO.File]::ReadAllText($path) }
function File-Hash([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Quote-Arg([string]$value) { '"' + $value + '"' }

function Assert-True([bool]$condition, [string]$what) {
    $script:Checks++
    if ($condition) { Write-Host ('  ok   ' + $what); return }
    $script:Failures++
    Write-Host ('  FAIL ' + $what)
}
function Assert-Equal($expected, $actual, [string]$what) {
    Assert-True ($expected -eq $actual) ($what + ' (expected ' + $expected + ', found ' + $actual + ')')
}
function Assert-FileEqual([string]$path, [string]$expected, [string]$what) {
    if (Test-Path -LiteralPath $path) { Assert-Equal $expected (Read-Text $path) $what }
    else { Assert-True $false ($what + ' (file is missing: ' + $path + ')') }
}
function Start-Case([string]$name) {
    Write-Host ''
    Write-Host ('== ' + $name)
}

function Wait-File([string]$path, [int]$timeoutMs) {
    for ($waited = 0; $waited -le $timeoutMs; $waited += 20) {
        if (Test-Path -LiteralPath $path) { return $true }
        Start-Sleep -Milliseconds 20
    }
    return $false
}
function Wait-Lines([string]$path, [int]$count, [int]$timeoutMs) {
    for ($waited = 0; $waited -le $timeoutMs; $waited += 25) {
        if (Test-Path -LiteralPath $path) {
            if (@(Get-Content -LiteralPath $path).Count -ge $count) { return $true }
        }
        Start-Sleep -Milliseconds 25
    }
    return $false
}
function Wait-Updater($process) { $process.WaitForExit(); return $process.ExitCode }
function Stop-Parent($process) {
    if ($null -ne $process) {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue }
    }
}

function New-Fixture([string]$name) {
    $root = Join-Path $script:WorkRoot $name
    $install = Join-Path $root 'install'
    $package = Join-Path $root 'package'
    New-Item -ItemType Directory -Path (Join-Path $package 'payload') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $install 'include') -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $root 'handshake') -Force | Out-Null
    Write-Text (Join-Path $install 'launcher-baseline.json') '{"schemaVersion":1,"version":"0.1.8"}'
    Copy-Item -LiteralPath $ParentExe -Destination (Join-Path $install 'worldOverhaul.exe') -Force
    $fixture = [pscustomobject]@{
        Name      = $name
        Root      = $root
        Install   = $install
        Package   = $package
        Ready     = Join-Path $install 'cache\gui_injector\launcher-update.ready'
        Identity  = Join-Path $root 'handshake\identity.txt'
        Journal   = Join-Path $install 'logs\updater\transaction.json'
        Log       = Join-Path $install 'logs\updater\updater.log'
        Receipt   = Join-Path $install 'state\gui_injector\injector-update-receipt.json'
        ParentLog = Join-Path $install 'updater-parent.log'
    }
    $script:Fixtures += $fixture
    return $fixture
}
function Add-Payload($fixture, [string]$relative, [string]$content) {
    $path = Join-Path (Join-Path $fixture.Package 'payload') ($relative.Replace('/', '\'))
    New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
    Write-Text $path $content
    return File-Hash $path
}
function Write-Manifest($fixture, [string[]]$operations, [string]$version = '0.1.8', [string]$branch = 'stable',
                        [ValidateSet('manifest.json','migrate.json')][string]$name = 'manifest.json') {
    $text = '{"schemaVersion":1,"type":"injector","branch":"' + $branch + '","version":"' + $version +
            '","minimumInstallerVersion":"0.1.8","operations":[' + ($operations -join ',') + ']}'
    Write-Text (Join-Path $fixture.Package $name) $text
    return File-Hash (Join-Path $fixture.Package $name)
}
function Copy-Op([string]$source, [string]$destination, [string]$sha) {
    return '{"operation":"copy","source":"' + $source + '","destination":"' + $destination + '","sha256":"' + $sha + '"}'
}
function Reset-Handshake($fixture) {
    foreach ($handshake in @($fixture.Identity, $fixture.Ready)) {
        if (Test-Path -LiteralPath $handshake) { Remove-Item -LiteralPath $handshake -Force }
    }
}

function Start-TestParent($fixture, [string]$extra = '') {
    if (Test-Path -LiteralPath $fixture.Identity) { Remove-Item -LiteralPath $fixture.Identity -Force }
    $exe = Join-Path $fixture.Install 'worldOverhaul.exe'
    $arguments = '--identity-file ' + (Quote-Arg $fixture.Identity)
    if ($extra) { $arguments = $arguments + ' ' + $extra }
    return Start-Process -FilePath $exe -ArgumentList $arguments -PassThru -WindowStyle Hidden
}
function Get-ParentIdentity($fixture, [int]$timeoutMs = 10000) {
    for ($waited = 0; $waited -le $timeoutMs; $waited += 25) {
        if (Test-Path -LiteralPath $fixture.Identity) {
            $text = Read-Text $fixture.Identity
            $found = [regex]::Match($text, 'pid=(\d+)\s+ticks=(\d+)')
            if ($found.Success) {
                return [pscustomobject]@{ Pid = $found.Groups[1].Value; Ticks = $found.Groups[2].Value }
            }
        }
        Start-Sleep -Milliseconds 25
    }
    throw 'the test parent did not write its identity file: ' + $fixture.Identity
}
function Start-TestUpdater {
    param(
        [Parameter(Mandatory = $true)]$Fixture,
        [Parameter(Mandatory = $true)][string]$ParentPid,
        [Parameter(Mandatory = $true)][string]$ParentTicks,
        [string]$ManifestSha,
        [string]$Version = '0.1.8',
        [string]$Branch = 'stable',
        [string]$Extra = '',
        [string]$ReadyFile = ''
    )
    if (-not $ManifestSha) { $ManifestSha = File-Hash (Join-Path $Fixture.Package 'manifest.json') }
    if (-not $ReadyFile) { $ReadyFile = $Fixture.Ready }
    $arguments = @(
        '--package', (Quote-Arg $Fixture.Package),
        '--install-root', (Quote-Arg $Fixture.Install),
        '--ready-file', (Quote-Arg $ReadyFile),
        '--manifest-sha256', $ManifestSha,
        '--branch', $Branch,
        '--version', $Version,
        '--parent-pid', $ParentPid,
        '--parent-start-ticks', $ParentTicks
    )
    if ($Extra) { $arguments += $Extra }
    return Start-Process -FilePath $UpdaterExe -ArgumentList ($arguments -join ' ') -PassThru -WindowStyle Hidden
}

function Invoke-SuccessAndRestart {
    Start-Case 'success: applies the payload, commits the receipt and restarts the launcher'
    $f = New-Fixture 'success'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD-1'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))

    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --hold-ms 200')
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest
    $code = Wait-Updater $updater

    Assert-Equal 0 $code 'exit code 0'
    Assert-True (Test-Path -LiteralPath $f.Ready) 'ready handshake written'
    Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'PAYLOAD-1' 'payload applied'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install '.migrated'))) 'normal update leaves migration available'
    Assert-True (-not (Test-Path -LiteralPath $f.Journal)) 'no journal is left behind'
    Assert-True (Test-Path -LiteralPath $f.Log) 'updater log written'

    if (Test-Path -LiteralPath $f.Ready) {
        $ready = Read-Text $f.Ready | ConvertFrom-Json
        Assert-Equal 1 $ready.schemaVersion 'ready: schemaVersion'
        Assert-Equal 'ready' $ready.status 'ready: status'
        Assert-Equal 'stable' $ready.branch 'ready: branch'
        Assert-Equal '0.1.8' $ready.version 'ready: version'
        Assert-Equal $manifest $ready.manifestSha256 'ready: manifest digest'
        Assert-Equal $identity.Pid $ready.parentPid 'ready: parent pid'
        Assert-Equal $identity.Ticks $ready.parentStartTicks 'ready: parent creation stamp'
        Assert-Equal ([string]$f.Install).TrimEnd('\') ([string]$ready.installRoot).TrimEnd('\') 'ready: install root'
        Assert-Equal ([string]$f.Package).TrimEnd('\') ([string]$ready.packageRoot).TrimEnd('\') 'ready: package root'
        Assert-True ([int64]$ready.updaterPid -gt 0) 'ready: names the updater process'
    }

    if (Test-Path -LiteralPath $f.Receipt) {
        $receipt = Read-Text $f.Receipt | ConvertFrom-Json
        Assert-Equal 1 $receipt.schemaVersion 'receipt: schemaVersion'
        Assert-Equal 'stable' $receipt.branch 'receipt: branch'
        Assert-Equal '0.1.8' $receipt.version 'receipt: version'
        Assert-Equal $manifest $receipt.manifestSha256 'receipt: manifest digest'
    }
    else { Assert-True $false 'installed-version receipt written' }

    Assert-True (Wait-Lines $f.ParentLog 2 5000) 'launcher restarted once (two starts logged in total)'
}

function Invoke-OneTimeMigration {
    Start-Case 'migration: interrupted first attempt, full retry, then ordinary updates only'
    $f = New-Fixture 'migration'
    $marker = Join-Path $f.Install '.migrated'
    $asset = Join-Path $f.Install 'vfx\launcher\item.json'
    $normal = Join-Path $f.Install 'include\normal.txt'
    $old = Join-Path $f.Install 'vfx\launcher\item.json\old'
    New-Item -ItemType Directory -Path $old -Force | Out-Null
    Write-Text (Join-Path $old 'retired.txt') 'OLD'
    Write-Text (Join-Path $f.Install 'vfx\launcher-extra.txt') 'KEEP'
    Write-Text (Join-Path $f.Install 'include\obsolete.dll') 'OLD'
    Write-Text (Join-Path $f.Install 'navigation.ini') 'OLD'
    $sha = Add-Payload $f 'item.json' 'MIGRATION'
    $nav = Add-Payload $f 'navigation.ini' 'UPDATED'
    $migration = Write-Manifest $f @(
        '{"operation":"remove-dir","destination":"vfx/launcher"}',
        '{"operation":"create-dir","destination":"vfx/launcher"}',
        (Copy-Op 'payload/item.json' 'vfx/launcher/item.json' $sha),
        '{"operation":"remove-dir","destination":"include"}',
        '{"operation":"create-dir","destination":"include"}',
        (Copy-Op 'payload/navigation.ini' 'navigation.ini' $nav),
        '{"operation":"create-dir","destination":"reports/empty"}'
    ) -name 'migrate.json'
    $regular = Add-Payload $f 'normal.txt' 'REGULAR'
    $outer = Write-Manifest $f @((Copy-Op 'migrate.json' 'include/migrate.json' $migration),
                                 (Copy-Op 'payload/normal.txt' 'include/normal.txt' $regular))
    foreach ($attempt in 'interrupt','retry','next') {
        Reset-Handshake $f
        $extra = if ($attempt -eq 'interrupt') { '--test-crash-after-mutations 1' } else { '' }
        $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready))
        $identity = Get-ParentIdentity $f
        $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -Extra $extra
        $code = Wait-Updater $updater
        if ($attempt -eq 'interrupt') {
            Assert-Equal 70 $code 'interrupted after recursive removal, before migration marker'
            Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install 'vfx\launcher'))) 'old subtree removed'
            Assert-FileEqual (Join-Path $f.Install 'vfx\launcher-extra.txt') 'KEEP' 'sibling preserved'
            Assert-True (-not (Test-Path -LiteralPath $marker)) 'interrupted migration stays retryable'
            Assert-True (-not (Test-Path -LiteralPath $f.Receipt)) 'interruption has no receipt'
            continue
        }
        Assert-Equal 0 $code "migration $attempt succeeds"
        Assert-True (Test-Path -LiteralPath $marker -PathType Leaf) 'root marker present'
        Assert-Equal $outer (Read-Text $f.Ready | ConvertFrom-Json).manifestSha256 'ready uses published digest'
        Assert-Equal $outer (Read-Text $f.Receipt | ConvertFrom-Json).manifestSha256 'receipt uses published digest'
        if ($attempt -eq 'retry') {
            Assert-FileEqual $asset 'MIGRATION' 'migration payload installed'
            Assert-FileEqual (Join-Path $f.Install 'navigation.ini') 'UPDATED' 'copy overwrites existing file'
            Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install 'include\obsolete.dll'))) 'top-level tree reset'
            Assert-True (Test-Path -LiteralPath (Join-Path $f.Install 'reports\empty') -PathType Container) 'empty directory created'
            Assert-True (-not (Test-Path -LiteralPath $normal)) 'regular commands were skipped'
            Assert-Equal $migration (File-Hash (Join-Path $f.Install 'include\migrate.json')) 'installed migration record'
            Write-Text $asset 'PRESERVE'
            Write-Text $marker ''
        } else {
            Assert-FileEqual $asset 'PRESERVE' 'migration did not repeat'
            Assert-FileEqual $normal 'REGULAR' 'ordinary commands used on next run'
            Assert-FileEqual $marker '' 'even an empty marker is sufficient and stays untouched'
        }
    }

    foreach ($bad in 'unlisted','tampered','reserved','missing') {
        $f = New-Fixture ('migration-' + $bad)
        $target = if ($bad -eq 'reserved') { '.MiGrAtEd' } else { 'old.txt' }
        $badMigration = Write-Manifest $f @(('{"operation":"remove","destination":"' + $target + '"}')) -name 'migrate.json'
        $ops = @('{"operation":"remove","destination":"include/keep.txt"}')
        if ($bad -ne 'unlisted') { $ops += Copy-Op 'migrate.json' 'include/migrate.json' $badMigration }
        $null = Write-Manifest $f $ops
        $file = Join-Path $f.Package 'migrate.json'
        if ($bad -eq 'tampered') { Write-Text $file ((Read-Text $file) + ' ') }
        if ($bad -eq 'missing') { Remove-Item -LiteralPath $file }
        $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --ready-timeout-ms 4000')
        try {
            $identity = Get-ParentIdentity $f
            $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks
            Assert-Equal 5 (Wait-Updater $updater) "invalid migration ($bad) fails preflight"
            Assert-True (-not (Test-Path -LiteralPath $f.Ready)) 'no handoff on invalid migration'
            Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install '.migrated'))) 'no marker on failure'
        } finally { Stop-Parent $parent }
    }
}

function Invoke-Compare {
    foreach ($name in 'manifest.json','migrate.json') {
        Start-Case "compare in ${name}: reject conflicting defaults, merge, then retry"
        $f = New-Fixture "compare-$name"
        $file = Join-Path $f.Install 'navigation.ini'
        $original = @('Keep=player', 'Obsolete=yes', '$old retired', '$Mode player',
                      '[Section]', 'OLD=retired', 'custom=yes', '[Other]', 'old=keep') -join "`r`n"
        Write-Text $file $original
        $defaults = @('keep=default', '$MODE default', 'added=yes', '[section]', 'custom=no',
                      'extra=1', '[other]', 'old=default') -join "`r`n"
        foreach ($attempt in 'conflict','apply','retry') {
            Reset-Handshake $f
            $content = if ($attempt -eq 'conflict') { "KEEP=duplicate`r`n$defaults" } else { $defaults }
            $sha = Add-Payload $f 'navigation.ini' $content
            $op = '{"operation":"compare","source":"payload/navigation.ini","destination":"navigation.ini",' +
                  '"sha256":"' + $sha + '"}'
            if ($name -eq 'migrate.json') {
                $migration = Write-Manifest $f @($op) -name $name
                $op = Copy-Op 'migrate.json' 'include/migrate.json' $migration
            }
            $manifest = Write-Manifest $f @($op)
            $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --ready-timeout-ms 4000')
            try {
                $identity = Get-ParentIdentity $f
                $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks
                $code = Wait-Updater $updater
                if ($attempt -eq 'conflict') {
                    Assert-Equal 5 $code 'duplicate default fails preflight'
                    Assert-True (-not (Test-Path -LiteralPath $f.Ready)) 'no handoff'
                    Assert-True (-not (Test-Path -LiteralPath $f.Receipt)) 'no receipt'
                    Assert-FileEqual $file $original 'settings untouched'
                    continue
                }
                Assert-Equal 0 $code "compare $attempt succeeds"
                Assert-Equal $manifest (Read-Text $f.Receipt | ConvertFrom-Json).manifestSha256 'published digest recorded'
                if ($attempt -eq 'retry') {
                    Assert-FileEqual $file $merged 'repeat leaves merged settings intact'
                    continue
                }
                $merged = Read-Text $file
                $lines = $merged -split '\r?\n'
                foreach ($line in 'Keep=player','$Mode player','custom=yes','old=keep','added=yes','extra=1') {
                    Assert-True ($lines -contains $line) "merged settings contain $line"
                }
                Assert-True (-not ($lines -match '^(obsolete=|\$old\s|old=retired|keep=default|\$mode default|custom=no|old=default)')) 'absent keys dropped and matching defaults do not override player values'
            } finally { Stop-Parent $parent }
        }
    }
}

function Invoke-HandshakeOrder {
    Start-Case 'handshake: the ready file is written before the install root is touched'
    $f = New-Fixture 'handshake'
    Write-Text (Join-Path $f.Install 'include\a.dll') 'OLD-BYTES'
    $sha = Add-Payload $f 'a.dll' 'NEW-BYTES'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))

    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --hold-ms 1500 --lock-file ' + (Quote-Arg (Join-Path $f.Install 'include\a.dll')))
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest

    $readySeen = Wait-File $f.Ready 10000
    Assert-True $readySeen 'ready handshake observed while the launcher is still running'
    Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'OLD-BYTES' 'the payload was not applied before the launcher exits'
    Assert-True (-not (Test-Path -LiteralPath $f.Receipt)) 'no receipt before the launcher exits'

    $code = Wait-Updater $updater
    Assert-Equal 0 $code 'exit code 0'
    Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'NEW-BYTES' 'the payload was applied after the launcher exited'
}

function Invoke-ExtraLaunchers {
    Start-Case 'extra launchers: stop same-install copies, preserve other installations'
    $f = New-Fixture 'extra-launchers'
    $other = New-Fixture 'other-installation'
    Write-Text (Join-Path $f.Install 'include\a.dll') 'OLD-BYTES'
    $sha = Add-Payload $f 'a.dll' 'NEW-BYTES'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))
    $extra = Start-TestParent $f ('--hold-ms 60000 --lock-file ' + (Quote-Arg (Join-Path $f.Install 'include\a.dll')))
    $null = Get-ParentIdentity $f
    Remove-Item -LiteralPath $f.Identity
    $unrelated = Start-TestParent $other '--hold-ms 60000'
    $null = Get-ParentIdentity $other
    try {
        $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --hold-ms 1500')
        $identity = Get-ParentIdentity $f
        $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest
        Assert-True (Wait-File $f.Ready 10000) 'ready handshake reached'
        Assert-True (-not $extra.HasExited) 'extra instance remains alive until initiating launcher exits'
        Assert-Equal 0 (Wait-Updater $updater) 'update succeeds with a second launcher holding the DLL'
        Assert-True ($extra.WaitForExit(5000)) 'same-install extra launcher stopped'
        Assert-True (-not $unrelated.HasExited) 'other-install launcher preserved'
        Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'NEW-BYTES' 'locked DLL replaced'
    } finally { Stop-Parent $extra; Stop-Parent $unrelated }
}

function Invoke-ParentIdentity {
    Start-Case 'identity: a wrong creation stamp or a dead parent is refused'
    $f = New-Fixture 'identity-stamp'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))

    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --ready-timeout-ms 6000')
    $identity = Get-ParentIdentity $f
    $wrongTicks = [string]([int64]$identity.Ticks + 1)
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $wrongTicks -ManifestSha $manifest
    $code = Wait-Updater $updater
    Assert-Equal 3 $code 'exit code 3 for a creation-stamp mismatch'
    Assert-True (-not (Test-Path -LiteralPath $f.Ready)) 'no ready handshake for a rejected parent'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install 'include\a.dll'))) 'nothing applied for a rejected parent'
    Assert-True (Read-Text $f.Log).Contains('creation stamp mismatch') 'the log names the mismatch'
    Stop-Parent $parent

    $dead = New-Fixture 'identity-dead'
    $deadSha = Add-Payload $dead 'a.dll' 'PAYLOAD'
    $deadManifest = Write-Manifest $dead @((Copy-Op 'payload/a.dll' 'include/a.dll' $deadSha))
    $deadUpdater = Start-TestUpdater -Fixture $dead -ParentPid '4294967295' -ParentTicks '1' -ManifestSha $deadManifest
    $deadCode = Wait-Updater $deadUpdater
    Assert-Equal 3 $deadCode 'exit code 3 when the parent is not running'
    Assert-True (-not (Test-Path -LiteralPath $dead.Ready)) 'no ready handshake without a live parent'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $dead.Install 'include\a.dll'))) 'nothing applied without a live parent'
}

function Invoke-PreflightTamper {
    Start-Case 'preflight: manifest digest, payload digest and version tampering are refused'

    $f = New-Fixture 'tamper-manifest'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))
    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --ready-timeout-ms 4000')
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha ('0' * 64)
    $code = Wait-Updater $updater
    Assert-Equal 5 $code 'exit code 5 for a manifest digest mismatch'
    Assert-True (-not (Test-Path -LiteralPath $f.Ready)) 'no ready handshake for a rejected manifest'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install 'include\a.dll'))) 'nothing applied for a rejected manifest'
    Stop-Parent $parent

    $p = New-Fixture 'tamper-payload'
    Add-Payload $p 'a.dll' 'PAYLOAD' | Out-Null
    $payloadManifest = Write-Manifest $p @((Copy-Op 'payload/a.dll' 'include/a.dll' ('f' * 64)))
    $payloadParent = Start-TestParent $p ('--wait-ready ' + (Quote-Arg $p.Ready) + ' --ready-timeout-ms 4000')
    $payloadIdentity = Get-ParentIdentity $p
    $payloadUpdater = Start-TestUpdater -Fixture $p -ParentPid $payloadIdentity.Pid -ParentTicks $payloadIdentity.Ticks -ManifestSha $payloadManifest
    $payloadCode = Wait-Updater $payloadUpdater
    Assert-Equal 5 $payloadCode 'exit code 5 for a payload digest mismatch'
    Assert-True (-not (Test-Path -LiteralPath $p.Ready)) 'no ready handshake for a tampered payload'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $p.Install 'include\a.dll'))) 'nothing applied for a tampered payload'
    Stop-Parent $payloadParent

    $v = New-Fixture 'tamper-version'
    $versionSha = Add-Payload $v 'a.dll' 'PAYLOAD'
    $versionManifest = Write-Manifest $v @((Copy-Op 'payload/a.dll' 'include/a.dll' $versionSha))
    $versionParent = Start-TestParent $v ('--wait-ready ' + (Quote-Arg $v.Ready) + ' --ready-timeout-ms 4000')
    $versionIdentity = Get-ParentIdentity $v
    $versionUpdater = Start-TestUpdater -Fixture $v -ParentPid $versionIdentity.Pid -ParentTicks $versionIdentity.Ticks -ManifestSha $versionManifest -Version '0.1.9'
    $versionCode = Wait-Updater $versionUpdater
    Assert-Equal 5 $versionCode 'exit code 5 for a version mismatch'
    Assert-True (-not (Test-Path -LiteralPath $v.Ready)) 'no ready handshake for a version mismatch'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $v.Install 'include\a.dll'))) 'nothing applied for a version mismatch'
    Stop-Parent $versionParent
}

function Invoke-ConcurrentRejection {
    Start-Case 'concurrency: a second updater for the same install root is refused'
    $f = New-Fixture 'concurrent'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))

    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --hold-ms 4000')
    $identity = Get-ParentIdentity $f
    $first = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest
    Assert-True (Wait-File $f.Ready 10000) 'the first updater reached the handshake and holds the update mutex'

    $secondReady = Join-Path $f.Install 'cache\gui_injector\second.ready'
    $second = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest -ReadyFile $secondReady
    $secondCode = Wait-Updater $second
    Assert-Equal 4 $secondCode 'exit code 4 for the concurrent updater'
    Assert-True (-not (Test-Path -LiteralPath $secondReady)) 'the refused updater wrote no handshake'

    $firstCode = Wait-Updater $first
    Assert-Equal 0 $firstCode 'the first updater still completes'
    Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'PAYLOAD' 'the first updater applied its payload'
}

function Invoke-ParentExitTimeout {
    Start-Case 'timeout: a launcher that never exits leaves the install root alone'
    $f = New-Fixture 'timeout'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))

    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --hold-ms 8000')
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest -Extra '--timeout-seconds 2'
    $code = Wait-Updater $updater
    Assert-Equal 6 $code 'exit code 6 when the launcher does not exit'
    Assert-True (Test-Path -LiteralPath $f.Ready) 'the handshake was still written'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install 'include\a.dll'))) 'nothing applied after a timeout'
    Assert-True (-not (Test-Path -LiteralPath $f.Journal)) 'no journal after a timeout'
    Stop-Parent $parent
}

function Invoke-InterruptedRetry {
    Start-Case 'interrupted copy retries directly; old journals and backups are ignored'
    $f = New-Fixture 'retry'
    Write-Text (Join-Path $f.Install 'include\a.dll') 'OLD-A'
    Write-Text (Join-Path $f.Install 'include\b.dll') 'OLD-B'
    $shaA = Add-Payload $f 'a.dll' 'NEW-A'
    $shaB = Add-Payload $f 'b.dll' 'NEW-B'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $shaA), (Copy-Op 'payload/b.dll' 'include/b.dll' $shaB))
    New-Item -ItemType Directory -Path (Split-Path $f.Journal) -Force | Out-Null
    Write-Text $f.Journal '{"state":"applying","invalidOldJournal":true}'
    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready))
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest -Extra '--test-crash-after-mutations 1'
    Assert-Equal 70 (Wait-Updater $updater) 'interruption after first copy'
    Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'NEW-A' 'first copy retained'
    Assert-True (-not (Test-Path $f.Receipt)) 'no success receipt on interruption'
    Reset-Handshake $f
    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready))
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest
    Assert-Equal 0 (Wait-Updater $updater) 'retry completes without recovery'
    Assert-FileEqual (Join-Path $f.Install 'include\b.dll') 'NEW-B' 'remaining file copied'
    Assert-FileEqual $f.Journal '{"state":"applying","invalidOldJournal":true}' 'stale journal untouched'
    Assert-True (-not (Test-Path (Join-Path $f.Install 'logs\updater\work'))) 'no staging or backups created'
}

function Invoke-PackageChangedDuringWait {
    Start-Case 'changed Workshop payload after ready is rejected without receipt'
    $f = New-Fixture 'changed-after-ready'
    Write-Text (Join-Path $f.Install 'include\a.dll') 'OLD'
    $sha = Add-Payload $f 'a.dll' 'NEW'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))
    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --hold-ms 1500')
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest
    Assert-True (Wait-File $f.Ready 10000) 'handshake observed'
    Write-Text (Join-Path $f.Package 'payload\a.dll') 'CHANGED'
    Assert-Equal 7 (Wait-Updater $updater) 'changed package rejected after exit'
    Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'OLD' 'destination untouched'
    Assert-True (-not (Test-Path $f.Receipt)) 'no success receipt'
}

function Invoke-ReadyFilePinning {
    Start-Case 'ready path: a handshake file the launcher does not own is refused before anything is written'
    $f = New-Fixture 'ready-path'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))
    $parent = Start-TestParent $f '--hold-ms 5000'
    $identity = Get-ParentIdentity $f

    $outside = Join-Path $f.Root 'handshake\ready.json'
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest -ReadyFile $outside
    $code = Wait-Updater $updater
    Assert-Equal 2 $code 'exit code 2 for a handshake path outside cache/gui_injector'
    Assert-True (-not (Test-Path -LiteralPath $outside)) 'no file was created at the rejected path'
    Assert-True (-not (Test-Path -LiteralPath $f.Ready)) 'no handshake was written into the install root'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $f.Install 'include\a.dll'))) 'nothing was applied'
    Assert-True (-not (Test-Path -LiteralPath $f.Journal)) 'no transaction was started'

    # The right folder with a name the launcher would not produce is refused too:
    # the updater only ever creates the '.ready' handshake file it is told to.
    $wrongName = Join-Path $f.Install 'cache\gui_injector\handshake.json'
    $second = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest -ReadyFile $wrongName
    $secondCode = Wait-Updater $second
    Assert-Equal 2 $secondCode 'exit code 2 for a handshake file without the .ready suffix'
    Assert-True (-not (Test-Path -LiteralPath $wrongName)) 'no file was created with the wrong suffix'
    Stop-Parent $parent
}

function Invoke-RestartFailure {
    Start-Case 'restart: an unstartable launcher is reported after the update applied'
    $f = New-Fixture 'restart'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))

    $parent = Start-TestParent $f ('--wait-ready ' + (Quote-Arg $f.Ready) + ' --hold-ms 200')
    $identity = Get-ParentIdentity $f
    # A running image cannot delete its own file (DeleteFileW on a mapped image
    # fails), so the launcher is made unrestartable instead: an exclusive handle
    # denies CreateProcessW the image open and the updater must report the
    # restart failure after the payload was committed.
    $launcher = Join-Path $f.Install 'worldOverhaul.exe'
    $lock = [System.IO.File]::Open($launcher, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::None)
    try {
        $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest
        $code = Wait-Updater $updater
    }
    finally { $lock.Dispose() }
    Assert-Equal 9 $code 'exit code 9 when the launcher cannot be restarted'
    Assert-FileEqual (Join-Path $f.Install 'include\a.dll') 'PAYLOAD' 'the payload was applied before the restart failed'
    Assert-True (Test-Path -LiteralPath $f.Receipt) 'the receipt was committed before the restart failed'
    Assert-True (-not (Test-Path -LiteralPath $f.Journal)) 'the transaction completed'
}

function Invoke-ReparsePointRefusal {
    Start-Case 'reparse: a junction under the install root is refused before a byte is written'
    # A junction is the only directory link a non-elevated process can create on
    # NTFS (a symbolic link needs SeCreateSymbolicLinkPrivilege). A junction
    # planted inside the install tree must never be followed: the updater deletes
    # its work tree recursively, so following one could empty the folder it
    # points at, or create the handshake outside the install root.
    $f = New-Fixture 'reparse-destination'
    $sha = Add-Payload $f 'a.dll' 'PAYLOAD'
    $manifest = Write-Manifest $f @((Copy-Op 'payload/a.dll' 'include/a.dll' $sha))

    $outside = Join-Path $f.Root 'outside'
    New-Item -ItemType Directory -Path $outside -Force | Out-Null
    $include = Join-Path $f.Install 'include'
    Remove-Item -LiteralPath $include -Recurse -Force
    $linked = $true
    try { New-Item -ItemType Junction -Path $include -Target $outside -ErrorAction Stop | Out-Null } catch { $linked = $false }
    if ($linked -and -not (Test-Path -LiteralPath $include)) { $linked = $false }
    if (-not $linked) {
        Write-Host '  SKIP this platform could not create a junction; the reparse guard stays source-reviewed only'
        return
    }

    $parent = Start-TestParent $f '--hold-ms 6000'
    $identity = Get-ParentIdentity $f
    $updater = Start-TestUpdater -Fixture $f -ParentPid $identity.Pid -ParentTicks $identity.Ticks -ManifestSha $manifest
    $code = Wait-Updater $updater
    Assert-Equal 5 $code 'exit code 5 when a payload destination sits below a junction'
    Assert-True (-not (Test-Path -LiteralPath $f.Ready)) 'no handshake was written beside the junction'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $outside 'a.dll'))) 'nothing was written through the junction'
    Assert-True (-not (Test-Path -LiteralPath $f.Journal)) 'no transaction was started'
    Stop-Parent $parent

    $tree = New-Fixture 'reparse-remove-dir'
    $keep = Join-Path $tree.Install 'include\keep.txt'
    $sentinel = Join-Path $outside 'untouched.txt'
    Write-Text $keep 'KEEP'
    Write-Text $sentinel 'OUTSIDE'
    New-Item -ItemType Junction -Path (Join-Path $tree.Install 'include\link') -Target $outside | Out-Null
    $null = Write-Manifest $tree @('{"operation":"remove-dir","destination":"include"}')
    $parent = Start-TestParent $tree '--hold-ms 6000'
    try {
        $identity = Get-ParentIdentity $tree
        $updater = Start-TestUpdater -Fixture $tree -ParentPid $identity.Pid -ParentTicks $identity.Ticks
        Assert-Equal 5 (Wait-Updater $updater) 'remove-dir refuses a tree containing a junction before handoff'
        Assert-FileEqual $keep 'KEEP' 'preflight left ordinary siblings intact'
        Assert-FileEqual $sentinel 'OUTSIDE' 'junction target untouched'
    } finally { Stop-Parent $parent }

    # The same guard stops a junction above the handshake folder itself: without
    # it the ready document could be created outside the install root.
    $g = New-Fixture 'reparse-handshake'
    $gSha = Add-Payload $g 'a.dll' 'PAYLOAD'
    $gManifest = Write-Manifest $g @((Copy-Op 'payload/a.dll' 'include/a.dll' $gSha))
    $cacheOutside = Join-Path $g.Root 'cache-outside'
    New-Item -ItemType Directory -Path $cacheOutside -Force | Out-Null
    $cache = Join-Path $g.Install 'cache'
    $gLinked = $true
    try { New-Item -ItemType Junction -Path $cache -Target $cacheOutside -ErrorAction Stop | Out-Null } catch { $gLinked = $false }
    if ($gLinked -and -not (Test-Path -LiteralPath $cache)) { $gLinked = $false }
    if (-not $gLinked) {
        Write-Host '  SKIP the handshake-folder junction could not be created on this platform'
        return
    }

    $gParent = Start-TestParent $g '--hold-ms 6000'
    $gIdentity = Get-ParentIdentity $g
    $gUpdater = Start-TestUpdater -Fixture $g -ParentPid $gIdentity.Pid -ParentTicks $gIdentity.Ticks -ManifestSha $gManifest -ReadyFile $g.Ready
    $gCode = Wait-Updater $gUpdater
    Assert-Equal 5 $gCode 'exit code 5 when the handshake folder is a junction'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $cacheOutside 'gui_injector'))) 'nothing was created through the cache junction'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $g.Install 'include\a.dll'))) 'nothing was applied behind the junction'
    Stop-Parent $gParent
}

# ---------------------------------------------------------------------------
# Entry point
# ---------------------------------------------------------------------------

if (-not (Test-Path -LiteralPath $UpdaterExe)) { throw 'updater not found: ' + $UpdaterExe }
if (-not (Test-Path -LiteralPath $ParentExe)) { throw 'test parent not found: ' + $ParentExe }
$UpdaterExe = (Resolve-Path -LiteralPath $UpdaterExe).Path
$ParentExe = (Resolve-Path -LiteralPath $ParentExe).Path

if (-not $WorkRoot) { $WorkRoot = Join-Path ([System.IO.Path]::GetTempPath()) $defaultLeaf }
if ((Split-Path -Leaf $WorkRoot) -ne $defaultLeaf) {
    throw 'the work root must end in ' + $defaultLeaf + ' so the recursive cleanup cannot hit the wrong directory: ' + $WorkRoot
}
if ($WorkRoot -notmatch '^[A-Za-z]:\\') { throw 'the work root must be an absolute path: ' + $WorkRoot }
if (Test-Path -LiteralPath $WorkRoot) { Remove-Item -LiteralPath $WorkRoot -Recurse -Force }
New-Item -ItemType Directory -Path $WorkRoot -Force | Out-Null
$script:WorkRoot = $WorkRoot

Invoke-Compare
if ($CompareOnly) {
    Write-Host ('checks: ' + $script:Checks + '; failures: ' + $script:Failures)
    if ($script:Failures -gt 0) { exit 1 }
    exit 0
}
Invoke-SuccessAndRestart
Invoke-OneTimeMigration
Invoke-HandshakeOrder
Invoke-ExtraLaunchers
Invoke-ParentIdentity
Invoke-PreflightTamper
Invoke-ConcurrentRejection
Invoke-ParentExitTimeout
Invoke-InterruptedRetry
Invoke-PackageChangedDuringWait
Invoke-RestartFailure
Invoke-ReadyFilePinning
Invoke-ReparsePointRefusal

Write-Host ''
Write-Host ('checks: ' + $script:Checks + '; failures: ' + $script:Failures)
if ($script:Failures -gt 0) {
    Write-Host ''
    Write-Host 'updater logs from this run:'
    foreach ($fixture in $script:Fixtures) {
        if (Test-Path -LiteralPath $fixture.Log) {
            Write-Host ('--- ' + $fixture.Log)
            Get-Content -LiteralPath $fixture.Log | ForEach-Object { Write-Host ('    ' + $_) }
        }
    }
}
Write-Host ('fixtures kept under ' + $WorkRoot)
if ($script:Failures -gt 0) { exit 1 }
exit 0
