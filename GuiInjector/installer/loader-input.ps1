function Read-InstallerLoader {
    param([Parameter(Mandatory)][string]$LoaderPath)

    if (!(Test-Path -LiteralPath $LoaderPath -PathType Leaf)) { throw "Missing prebuilt Loader: $LoaderPath" }
    $loader = Get-Item -LiteralPath $LoaderPath
    if ($loader.Name -ine 'WorldOverhaulLoader.dll') { throw 'LoaderPath must name WorldOverhaulLoader.dll.' }
    # Snapshot the input while verifying its native identity. No input DLL is loaded.
    $stream = [IO.File]::OpenRead($loader.FullName)
    try {
        $identity = Get-ItemPropertyValue -LiteralPath $loader.FullName -Name VersionInfo
        if ($identity.OriginalFilename -ine 'WorldOverhaulLoader.dll' -or !$identity.FileVersion) { throw 'The input DLL does not identify itself as a versioned WorldOverhaulLoader.dll.' }
        $bytes = [IO.BinaryReader]::new($stream).ReadBytes([int]$stream.Length)
        $pe = if ($bytes.Length -ge 64) { [BitConverter]::ToInt32($bytes, 60) } else { -1 }
        if ($pe -lt 64 -or $pe -gt $bytes.Length - 26 -or
            [BitConverter]::ToUInt16($bytes, 0) -ne 0x5A4D -or
            [BitConverter]::ToUInt32($bytes, $pe) -ne 0x4550 -or
            [BitConverter]::ToUInt16($bytes, $pe + 4) -ne 0x8664 -or
            !([BitConverter]::ToUInt16($bytes, $pe + 22) -band 0x2000) -or
            [BitConverter]::ToUInt16($bytes, $pe + 24) -ne 0x20B) { throw 'The prebuilt Loader must be a Windows x64 DLL.' }
    } finally { $stream.Dispose() }
    return ,$bytes
}
