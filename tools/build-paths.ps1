# Shared by repository build scripts, not loaded by the launcher at runtime.
function Resolve-LauncherOutputPath {
    param([Parameter(Mandatory = $true)][string]$Path, [switch]$AllowRepositoryAncestor)
    $resolved = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    $repository = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent)).TrimEnd('\', '/')
    $artifacts = Join-Path $repository 'artifacts'
    $separator = [IO.Path]::DirectorySeparatorChar
    if (!$resolved -or $resolved -eq [IO.Path]::GetPathRoot($resolved).TrimEnd('\', '/')) {
        throw "A build output cannot be a drive root: $Path"
    }
    if ($repository -eq $resolved -or (!$AllowRepositoryAncestor -and $repository.StartsWith($resolved + $separator, [StringComparison]::OrdinalIgnoreCase)) -or
        ($resolved.StartsWith($repository + $separator, [StringComparison]::OrdinalIgnoreCase) -and
         $resolved -ne $artifacts -and !$resolved.StartsWith($artifacts + $separator, [StringComparison]::OrdinalIgnoreCase))) {
        throw "Build output would overwrite launcher source; use artifacts/ or an external output directory: $Path"
    }
    $ancestor = $resolved
    while ($ancestor) {
        if (Test-Path -LiteralPath $ancestor) {
            $item = Get-Item -LiteralPath $ancestor -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Build output traverses a link: $ancestor" }
            if (!$item.PSIsContainer) { throw "Build output traverses a file: $ancestor" }
        }
        $ancestor = Split-Path $ancestor -Parent
    }
    return $resolved
}

function Resolve-LauncherGameRoot {
    param([string]$GameRoot)
    if (!$GameRoot) { throw 'An explicit -GameRoot is required for deployment or integration. Building does not need a game installation.' }
    $resolved = [IO.Path]::GetFullPath($GameRoot).TrimEnd('\', '/')
    if (!(Test-Path -LiteralPath (Join-Path $resolved 'SOVIET64.exe') -PathType Leaf)) { throw "GameRoot does not contain SOVIET64.exe: $resolved" }
    return $resolved
}
