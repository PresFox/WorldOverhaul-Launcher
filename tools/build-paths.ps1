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

function Resolve-LauncherGameRoot {
    param([string]$GameRoot)
    if (!$GameRoot) { throw 'An explicit -GameRoot is required for deployment or integration. Building does not need a game installation.' }
    $resolved = [IO.Path]::GetFullPath($GameRoot).TrimEnd('\', '/')
    if (!(Test-Path -LiteralPath (Join-Path $resolved 'SOVIET64.exe') -PathType Leaf)) { throw "GameRoot does not contain SOVIET64.exe: $resolved" }
    return $resolved
}
