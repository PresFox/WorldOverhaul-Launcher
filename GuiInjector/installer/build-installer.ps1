param(
    [string]$Payload,
    [string]$Version,
    [string]$OutputDirectory,
    [string]$BuildRoot,
    [string]$ToolsRoot,
    [string]$CertificateThumbprint,
    [string]$TimestampUrl,
    [switch]$AllowUnsigned,
    [switch]$CleanRelease
)
$ErrorActionPreference = 'Stop'
$launcherRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
. (Join-Path $launcherRoot 'tools/build-paths.ps1')
if (!$Payload) { throw 'Provide -Payload with the complete prebuilt Windows launcher publish directory.' }
$Payload = (Resolve-Path -LiteralPath $Payload).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $launcherRoot 'artifacts/Installer/packages' }
$OutputDirectory = Resolve-LauncherOutputPath $OutputDirectory
if (!$BuildRoot) { $BuildRoot = Join-Path $launcherRoot 'artifacts/Installer/build' }
if (!$ToolsRoot) { $ToolsRoot = Join-Path $launcherRoot 'artifacts/Installer/tools' }
$BuildRoot = Resolve-LauncherOutputPath $BuildRoot
$tools = Resolve-LauncherOutputPath $ToolsRoot
if (!$Version) {
    $Version = [string](Get-Content -LiteralPath (Join-Path $Payload 'launcher-baseline.json') -Raw | ConvertFrom-Json).version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Version must be an MSI three-part version, e.g. 0.1.1.' }
$parts = $Version.Split('.') | ForEach-Object { [int]$_ }
if ($parts[0] -gt 255 -or $parts[1] -gt 255 -or $parts[2] -gt 65535) { throw 'MSI version exceeds 255.255.65535.' }
if (!$CertificateThumbprint -and !$AllowUnsigned) { throw 'Provide -CertificateThumbprint and -TimestampUrl for a signed package, or explicitly use -AllowUnsigned for local pre-alpha testing.' }
if ($CertificateThumbprint -and !$TimestampUrl) { throw 'Signing requires a timestamp URL.' }
$build = Join-Path $BuildRoot ($Version + '-' + [guid]::NewGuid().ToString('N'))
foreach ($entry in Get-ChildItem -LiteralPath $Payload -Recurse -Force) {
    if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Payload contains a reparse point: $($entry.FullName)" }
}
# Older launcher publications inherited the editor's test DLL. Only Infrastructure
# installs it, so it must never reach staging, signing or the MSI file inventory.
$files = @(Get-ChildItem -LiteralPath $Payload -Recurse -File -Force |
    Where-Object { $_.Name -ine 'buildingGraph.dll' } | Sort-Object FullName)
$topLevelPrograms = @('worldOverhaul.exe', 'worldoverhaul_updater.exe', 'WorldOverhaulLoader.dll')
$launcherFiles = $topLevelPrograms + @('launcher-baseline.json', 'navigation.ini', 'README.txt')
# A dependency can replace the entire config/launcher folder in the input.
# Never stage a developer's settings, even briefly, in the Windows or Linux installer.
$settingsRelative = 'config/launcher/settings.ini'
$defaultsPath = Join-Path $launcherRoot "GuiInjector/distribution/$settingsRelative"
$defaultsFile = Get-Item -LiteralPath $defaultsPath
if ($defaultsFile.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Launcher defaults must be a regular file.' }
$settingsBytes = [IO.File]::ReadAllBytes($defaultsFile.FullName)
$settingsText = [Text.UTF8Encoding]::new($false, $true).GetString($settingsBytes).TrimStart([char]0xFEFF)
if (!$settingsText.Trim() -or $settingsText -match '(?im)^[ \t]*(?:is_dev[ \t]*=|(?:injector_guid|discord_username|launch_debug|dll_allowed)[ \t]*=[ \t]*\S)') {
    throw 'Restore the blank launcher defaults in GuiInjector/distribution/config/launcher/settings.ini before packaging.'
}
$launcherLibrariesAndTools = @(
    'include/WorldOverhaul.Injector.dll',
    'include/WorldOverhaul.BuildingEditor.dll',
    'include/WorldOverhaul.CoreValidator.exe',
    'include/WorldOverhaul.DefinitionValidator.exe',
    'include/WorldOverhaul.NativeViewer.exe'
)
$required = $launcherFiles + $launcherLibrariesAndTools + @(
    'include/WorldOverhaul.Injector.deps.json',
    'include/WorldOverhaul.Injector.runtimeconfig.json',
    'include/WorldOverhaul.NativeSupport.LICENSE.txt',
    'include/SharpGLTF.Core.dll',
    'include/hostfxr.dll',
    'include/hostpolicy.dll',
    'include/coreclr.dll',
    'include/System.Private.CoreLib.dll',
    'include/Avalonia.dll'
)
foreach ($name in $required) { if (!(Test-Path -LiteralPath (Join-Path $Payload $name) -PathType Leaf)) { throw "Incomplete payload: $name" } }
foreach ($file in $files) {
    $relative = $file.FullName.Substring($Payload.Length+1).Replace('\','/')
    if ($relative -eq 'include/installed.json') { throw 'Component installation records belong to the local game and cannot be packaged.' }
    # Only the launcher's own asset trees belong in the MSI. Models can contain .bin data.
    $asset = $relative -match '^(config|vfx|tutorials)/launcher/'
    if (($relative -notin $launcherFiles -and !$relative.StartsWith('include/', [StringComparison]::OrdinalIgnoreCase) -and !$asset) -or
        ($asset -and $relative -match '\.(dll|exe|sys|com|msi|ps1|bat|cmd)$') -or
        $relative -match '(\.pdb$|(^|/)test-work/|.+/(injector|navigation)\.ini$|\.state(/|$))') {
        throw "Unexpected release payload file: $relative"
    }
}
. (Join-Path $PSScriptRoot 'loader-input.ps1')
$loaderBytes = Read-InstallerLoader (Join-Path $Payload 'WorldOverhaulLoader.dll')
# The updater needs the baseline installer exactly once, so the marker must be
# the real payload version and must never be stale or hand written.
try { $baseline = Get-Content -LiteralPath (Join-Path $Payload 'launcher-baseline.json') -Raw | ConvertFrom-Json } catch { throw "launcher-baseline.json is not valid JSON: $($_.Exception.Message)" }
if ($baseline.schemaVersion -ne 1 -or [string]$baseline.version -ne $Version) { throw "launcher-baseline.json must be schemaVersion 1 and version $Version." }
New-Item -ItemType Directory -Path $build,$OutputDirectory -Force | Out-Null
$wix = Join-Path $tools 'wix.exe'
if (!(Test-Path -LiteralPath $wix)) {
    dotnet tool install wix --version 6.0.2 --tool-path $tools
    if ($LASTEXITCODE -ne 0) { throw 'Could not install pinned WiX 6.0.2.' }
}
if ((& $wix --version) -notmatch '^6\.0\.2') { throw 'This script requires WiX 6.0.2.' }
& $wix extension add --global WixToolset.UI.wixext/6.0.2
if ($LASTEXITCODE -ne 0) { throw 'WiX UI extension restore failed.' }
# Snapshot the input. Signing only modifies this private copy, never the supplied payload.
$stage = Join-Path $build 'payload'
$settingsTarget = Join-Path $stage $settingsRelative
New-Item -ItemType Directory -Path (Split-Path $settingsTarget -Parent) -Force | Out-Null
[IO.File]::WriteAllBytes($settingsTarget, $settingsBytes)
foreach ($file in $files) {
    $relative = $file.FullName.Substring($Payload.Length+1).Replace('\','/')
    if ($relative -eq $settingsRelative) { continue }
    $target = Join-Path $stage $relative
    New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
    if ($file.FullName -eq (Join-Path $Payload 'WorldOverhaulLoader.dll')) {
        [IO.File]::WriteAllBytes($target, $loaderBytes)
    } else {
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
}

# Add installer-owned Steam artwork to this private copy only. The Linux helper
# reads it back from <InstallFolder>/steam-artwork/ after a successful MSI install.
$artworkSource = Join-Path $PSScriptRoot 'steam-artwork'
$slots = @{ cover = 'cover.png'; landscape = 'landscape.png'; hero = 'hero.png'; logo = 'logo.png'; icon = 'icon.png' }
$artworkStage = Join-Path $stage 'steam-artwork'
New-Item -ItemType Directory -Path $artworkStage -Force | Out-Null
foreach ($slot in $slots.Keys | Sort-Object) {
    $source = Join-Path $artworkSource $slots[$slot]
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing Steam artwork slot: $source" }
    $bytes = [IO.File]::ReadAllBytes($source)
    if ($bytes.Length -lt 8 -or $bytes[0] -ne 0x89 -or $bytes[1] -ne 0x50 -or $bytes[2] -ne 0x4e -or $bytes[3] -ne 0x47) { throw "Steam artwork is not a PNG: $source" }
    Copy-Item -LiteralPath $source -Destination $artworkStage
}
if (@(Get-ChildItem -LiteralPath $artworkStage -File -Filter *.png).Count -ne 5) { throw 'Steam artwork staging must contain exactly the five bundled PNG slots.' }
cmake -S $PSScriptRoot -B (Join-Path $build 'native') -G 'Visual Studio 17 2022' -A x64 "-DWO_CLEAN_RELEASE=$([int][bool]$CleanRelease)"
if ($LASTEXITCODE -ne 0) { throw 'Installer action configuration failed.' }
cmake --build (Join-Path $build 'native') --config Release
if ($LASTEXITCODE -ne 0) { throw 'Installer action compilation failed.' }
$actions = Join-Path $build 'native/Release/InstallerActions.dll'
$signTool = $null
if ($CertificateThumbprint) {
    $signTool = (Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe' | Sort-Object FullName -Descending | Select-Object -First 1).FullName
    if (!$signTool) { throw 'Windows SDK SignTool was not found.' }
    foreach ($name in ($topLevelPrograms + $launcherLibrariesAndTools)) {
        & $signTool sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 (Join-Path $stage $name)
        if ($LASTEXITCODE -ne 0) { throw "Signing failed: $name" }
    }
    & $signTool sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $actions
    if ($LASTEXITCODE -ne 0) { throw 'Signing installer actions failed.' }
}
function EscapeXml([string]$value) { [Security.SecurityElement]::Escape($value) }
function Identity([string]$path) {
    $hash = [Security.Cryptography.SHA256]::Create()
    try { ([BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($path.ToLowerInvariant())))).Replace('-','').Substring(0,32) } finally { $hash.Dispose() }
}
$xml = [Text.StringBuilder]::new()
[void]$xml.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment><DirectoryRef Id="INSTALLFOLDER">')
$dirs = @{ '' = 'INSTALLFOLDER' }
$allDirs = @('cache','dumps','logs','state') + @(Get-ChildItem -LiteralPath $stage -Directory -Recurse -Force | ForEach-Object { $_.FullName.Substring($stage.Length+1).Replace('\','/') })
foreach ($dir in $allDirs | Sort-Object -Unique) { $dirs[$dir] = 'd' + (Identity $dir) }
foreach ($dir in $dirs.Keys | Where-Object { $_ } | Sort-Object) {
    $parent = $dir -replace '/[^/]+$',''; if ($parent -eq $dir) { $parent='' }
    # DirectoryRef lets us define nested directories independently of traversal order.
    [void]$xml.AppendLine('</DirectoryRef><DirectoryRef Id="' + $dirs[$parent] + '"><Directory Id="' + $dirs[$dir] + '" Name="' + (EscapeXml (($dir -split '/')[-1])) + '" /></DirectoryRef><DirectoryRef Id="INSTALLFOLDER">')
}
[void]$xml.AppendLine('</DirectoryRef><ComponentGroup Id="Payload">')
$inventory = @()
foreach ($file in Get-ChildItem -LiteralPath $stage -File -Recurse -Force | Sort-Object FullName) {
    $relative = $file.FullName.Substring($stage.Length+1).Replace('\','/')
    $inventory += [ordered]@{path=$relative;size=$file.Length;sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}
    # Navigation follows the versioned apphost, overriding MSI's normal rule
    # that preserves edited unversioned files. Keep the existing apphost key/GUID.
    if ($relative -eq 'navigation.ini') { continue }
    $parent = $relative -replace '/[^/]+$',''; if ($parent -eq $relative) { $parent='' }
    $id = Identity $relative
    $guid = ([guid]::ParseExact($id,'N')).ToString('B')
    # Seed launcher defaults once. Only settings.ini participates in legacy migration.
    $keep = if ($relative.StartsWith('config/launcher/', [StringComparison]::OrdinalIgnoreCase)) {
        if ($CleanRelease) { ' Permanent="yes"' } else { ' Permanent="yes" NeverOverwrite="yes"' }
    } else { '' }
    if ($relative -eq $settingsRelative -and !$CleanRelease) {
        # Defer first-run conversion to the launcher when old preferences exist.
        # Otherwise an installed default would mask the user's legacy settings.
        $keep += ' Condition="NOT LEGACYLAUNCHERSETTINGS"'
    }
    [void]$xml.AppendLine('<Component Id="c'+$id+'" Guid="'+$guid+'" Directory="'+$dirs[$parent]+'" Bitness="always64"'+$keep+'><File Id="f'+$id+'" Name="'+(EscapeXml $file.Name)+'" Source="'+(EscapeXml $file.FullName)+'" KeyPath="yes" />')
    if ($relative -eq 'worldOverhaul.exe') {
        [void]$xml.AppendLine('<File Id="f'+(Identity 'navigation.ini')+'" Name="navigation.ini" Source="'+(EscapeXml (Join-Path $stage 'navigation.ini'))+'" CompanionFile="f'+$id+'" />')
    }
    [void]$xml.AppendLine('</Component>')
}
foreach ($dir in @('cache','dumps','logs','state')) {
    $id=Identity ('empty/'+$dir); $guid=([guid]::ParseExact($id,'N')).ToString('B')
    [void]$xml.AppendLine('<Component Id="c'+$id+'" Guid="'+$guid+'" Directory="'+$dirs[$dir]+'" Bitness="always64"><CreateFolder /><RemoveFolder Id="r'+$id+'" On="uninstall" /><RegistryValue Root="HKLM" Key="Software\WorldOverhaul\Installer\Folders" Name="'+$dir+'" Value="1" Type="integer" KeyPath="yes" /></Component>')
}
[void]$xml.AppendLine('</ComponentGroup></Fragment></Wix>')
$payloadWxs = Join-Path $build 'Payload.wxs'
[IO.File]::WriteAllText($payloadWxs,$xml.ToString())
$msi = Join-Path $build "WorldOverhaul-$Version-win-x64.msi"
$productCode = ([guid]::ParseExact((Identity ('worldoverhaul-installer-product/'+$Version)),'N')).ToString('B')
& $wix build (Join-Path $PSScriptRoot 'Package.wxs') (Join-Path $PSScriptRoot 'UI.wxs') $payloadWxs -arch x64 -ext WixToolset.UI.wixext/6.0.2 -d "Version=$Version" -d "ProductCode=$productCode" -d "Actions=$actions" -d "CleanRelease=$([int][bool]$CleanRelease)" -o $msi
if ($LASTEXITCODE -ne 0) { throw 'MSI build or validation failed.' }
if ($CertificateThumbprint) {
    & $signTool sign /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $msi
    if ($LASTEXITCODE -ne 0) { throw 'MSI signing failed.' }
    & $signTool verify /pa $msi
    if ($LASTEXITCODE -ne 0) { throw 'MSI signature verification failed.' }
}
$destination = Join-Path $OutputDirectory (Split-Path $msi -Leaf)
if (Test-Path -LiteralPath $destination) { throw "Output already exists; increment Version or select a new output directory: $destination" }
Copy-Item -LiteralPath $msi -Destination $destination
[ordered]@{version=$Version;cleanRelease=[bool]$CleanRelease;signed=[bool]$CertificateThumbprint;msiSha256=(Get-FileHash $msi).Hash.ToLowerInvariant();files=$inventory} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$destination.manifest.json" -Encoding UTF8
& (Join-Path $PSScriptRoot 'write-linux-helper.ps1') -Msi $destination -Destination (Join-Path $OutputDirectory 'install-linux.sh')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination $OutputDirectory -Force
Write-Output "Created $destination; no installation or game launch performed."

# Only completed, exported builds enter retention; failed/in-progress builds stay available.
[IO.File]::WriteAllText((Join-Path $build '.build-complete'), [DateTime]::UtcNow.ToString('O'))
try {
    & (Join-Path $PSScriptRoot 'prune-installer-builds.ps1') -BuildRoot (Split-Path $build -Parent) -Apply
} catch { Write-Warning "Installer build retention deferred: $($_.Exception.Message)" }
