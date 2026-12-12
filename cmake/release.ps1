# Only the shared projects mount may be a junction. The normal publisher
# checks every path below it before moving the finished package.
function Resolve-LauncherReleasePath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $projects = Get-Item -LiteralPath (Join-Path $PSScriptRoot '../../../..') -Force
    $prefix = $projects.FullName + '\'
    if ($projects.LinkType -eq 'Junction' -and $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        return Join-Path ([string]$projects.Target) $full.Substring($prefix.Length)
    }
    return $full
}

function Copy-LauncherAssetFolder([string]$Source, [string]$Destination, [switch]$ConfigRoot) {
    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
        # Never put the developer's personal settings in staging, even briefly.
        if ($item.Name -like '*.state' -or ($ConfigRoot -and $item.Name -eq 'settings.ini')) { continue }
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Linked launcher asset: $($item.FullName)"
        }
        $target = Join-Path $Destination $item.Name
        if ($item.PSIsContainer) {
            Copy-LauncherAssetFolder $item.FullName $target
        } else {
            Copy-Item -LiteralPath $item.FullName -Destination $target
        }
    }
}

function Copy-LauncherReleaseAssets([string]$Assets, [string]$Stage) {
    foreach ($folder in 'vfx', 'config', 'tutorials') {
        $relative = "$folder/launcher"
        $source = Resolve-LauncherOutputPath (Join-Path $Assets $relative)
        if (!(Test-Path -LiteralPath $source -PathType Container)) {
            if ($folder -eq 'tutorials') { continue }
            throw "Missing launcher release assets: $source"
        }
        Copy-LauncherAssetFolder $source (Join-Path $Stage $relative) -ConfigRoot:($folder -eq 'config')
    }
}
