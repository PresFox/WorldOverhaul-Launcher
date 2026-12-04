param(
    [Parameter(Mandatory=$true)][string]$BuildRoot,
    [switch]$Apply
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($BuildRoot).TrimEnd('\','/')
function Assert-PlainPath([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    while ($null -ne $item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked path: $($item.FullName)" }
        $item = $item.Parent
    }
}
Assert-PlainPath $root
# Serialize pruning; incomplete builds have no marker and cannot be candidates.
$lock = [IO.File]::Open((Join-Path $root '.retention.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
    $completed = @(Get-ChildItem -LiteralPath $root -Directory -Force | Where-Object {
        $_.Name -match '^\d+\.\d+\.\d+-[0-9a-f]{32}$' -and
        !($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
        (Test-Path -LiteralPath (Join-Path $_.FullName '.build-complete') -PathType Leaf)
    } | Sort-Object @{Expression={(Get-Item -LiteralPath (Join-Path $_.FullName '.build-complete') -Force).LastWriteTimeUtc};Descending=$true}, @{Expression={$_.Name};Descending=$true})
    foreach ($candidate in ($completed | Select-Object -Skip 2)) {
        $target = [IO.Path]::GetFullPath($candidate.FullName)
        if (![string]::Equals((Split-Path $target -Parent), $root, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Installer build escaped retention root: $target"
        }
        Assert-PlainPath $target
        # Walk explicitly so junctions are refused before descending into them.
        $queue = New-Object 'System.Collections.Generic.Queue[string]'
        $queue.Enqueue($target)
        while ($queue.Count) {
            foreach ($entry in Get-ChildItem -LiteralPath $queue.Dequeue() -Force) {
                if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked build entry: $($entry.FullName)" }
                if ($entry.PSIsContainer) { $queue.Enqueue($entry.FullName) }
            }
        }
        if ($Apply) {
            Assert-PlainPath $target
            Remove-Item -LiteralPath $target -Recurse -Force
            Write-Output "Removed old installer build: $target"
        } else { Write-Output $target }
    }
} finally { $lock.Dispose() }
