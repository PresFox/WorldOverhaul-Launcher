param(
    [Parameter(Mandatory=$true)][string]$Msi,
    [Parameter(Mandatory=$true)][string]$Destination
)
$ErrorActionPreference = 'Stop'
$Msi = (Resolve-Path -LiteralPath $Msi).Path
$name = Split-Path -Leaf $Msi
if ($name -notmatch '^WorldOverhaul-\d+\.\d+\.\d+-win-x64\.msi$') {
    throw 'Expected the versioned WorldOverhaul MSI filename.'
}
$hash = (Get-FileHash -LiteralPath $Msi -Algorithm SHA256).Hash.ToLowerInvariant()
# Read the actual package, including when regenerating a helper from a download.
# An independent flag could incorrectly describe a destructive MSI as an update.
$installer = $database = $view = $record = $null
try {
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $installer.OpenDatabase($Msi, 0)
    $view = $database.OpenView("SELECT ``Value`` FROM ``Property`` WHERE ``Property`` = 'CLEANRELEASE'")
    $view.Execute()
    $record = $view.Fetch()
    $cleanRelease = $false
    if ($null -ne $record) {
        $mode = $record.StringData(1)
        if ($mode -ne '1') { throw 'Unknown CLEANRELEASE value in MSI.' }
        $cleanRelease = $true
    }
} finally {
    foreach ($object in @($record,$view,$database,$installer)) {
        if ($null -ne $object) { [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($object) }
    }
}
$template = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'install-linux.sh'))
$python = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'linux_installer.py'))
foreach ($token in @('@WORLDOVERHAUL_MSI_NAME@','@WORLDOVERHAUL_MSI_SHA256@','@WORLDOVERHAUL_CLEAN_RELEASE@')) {
    if (($python.Split(@($token), [StringSplitOptions]::None)).Count -ne 2) { throw "Missing or duplicated helper token: $token" }
}
$marker = '# @WORLDOVERHAUL_PYTHON@'
if (($template.Split(@($marker), [StringSplitOptions]::None)).Count -ne 2) { throw 'Missing or duplicated Python embedding marker.' }
$python = $python.Replace('@WORLDOVERHAUL_MSI_NAME@',$name).Replace('@WORLDOVERHAUL_MSI_SHA256@',$hash).Replace('@WORLDOVERHAUL_CLEAN_RELEASE@',([int][bool]$cleanRelease).ToString())
$text = $template.Replace($marker,$python.TrimEnd()).Replace("`r`n","`n")
if ($text -match '(?m)^WORLDOVERHAUL_PYTHON$[\s\S]+^WORLDOVERHAUL_PYTHON$') { throw 'Unexpected embedded heredoc terminator.' }
$Destination = [IO.Path]::GetFullPath($Destination)
[IO.Directory]::CreateDirectory((Split-Path -Parent $Destination)) | Out-Null
[IO.File]::WriteAllText($Destination,$text,[Text.UTF8Encoding]::new($false))
Write-Output "Created Linux helper for $name (SHA256 $hash)"
