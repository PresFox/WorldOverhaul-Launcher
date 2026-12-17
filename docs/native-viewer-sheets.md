# NativeViewer quick guide for asset reviews

Run PowerShell from your own writable review folder. The viewer uses the installed
C3D engine without starting the game. Run this setup once per batch, then choose
the command for your asset. Replace the sample paths with your own.

```powershell
$game = 'D:\projects\_WODEV\gameDev'
$viewer = "$game\WorldOverhaul\include\WorldOverhaul.NativeViewer.exe"
$media = "$game\media_soviet"
$out = Join-Path $PWD ("sheets-" + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))
```

```powershell
# Whole trainset and a truck at 75% fill
& $viewer --vehicle "$media\cwc\vehicles\ej460_head\script.ini" --out "$out\train.png" | Write-Output
& $viewer --vehicle "$media\vehicles\gravel_gz53\script.ini" --cargo gravel --fill 0.75 --out "$out\truck.png" | Write-Output

# Just the body and its material
$wagon = "$media\trains\russian_vagon_covered"
& $viewer --model "$wagon\main.nmf" "$wagon\material.mtl" --out "$out\wagon.png" | Write-Output

# Loose vehicle export without script.ini
& $viewer --model '.\main.nmf' '.\material.mtl' --model-shader vehicle --out "$out\export.png" | Write-Output

# Building or prop
& $viewer --model "$media\buildings\firestation.nmf" "$media\buildings\firestation.mtl" --out "$out\building.png" | Write-Output

# Road surface
& $viewer --road "$media\paths\road1_nolines.mtl" --out "$out\road.png" | Write-Output

# Solid white edges and a dashed centre line
& $viewer --road "$media\paths\road1_nolines.mtl" --enable lines --out "$out\marked.png" | Write-Output

# Test a custom paint material on the same three lines
& $viewer --road "$media\paths\road1_nolines.mtl" --marker .\marker.mtl --out "$out\paint.png" | Write-Output
```

Use `--enable lines` with either `--out` or `--name`. It reads the installed
white solid and dashed markings. The middle line is centred on the divider
or on the lane seam with `--no-divider`. Omit both `--enable lines` and
`--marker` for bare pavement. Each marked frame records its profiles in `roadLayout.lines`.

**Try a different paint.** `--marker` enables the lines and applies the first
submaterial to both edges and the centre dashes. Save this as `marker.mtl`
beside your three textures. Check `frames[0].roadLayout.markerMaterial.slots`
in the JSON to see which maps loaded.

```text
$SUBMATERIAL marker
$TEXTURE_MTL 0 marker.dds
$TEXTURE_MTL 1 marker_spec.dds
$TEXTURE_MTL 2 marker_bump.dds
$DIFFUSECOLOR 1 1 1 1
$SPECULARCOLOR 0.6 0.6 0.6 1
$AMBIENTCOLOR 1 1 1 1
$SPECULARPOWER 22
$END
```

**Check the result.** The viewer prints the completed PNG path and writes a matching
JSON file. A model sheet has ten day views and one night view. Road sheets show
only the pictures. Read across for plan, three-quarter and grazing views and
down for dawn, day, dusk and night. The JSON holds the material and lighting
details. A failed command returns exit code 1.

**Inspect a vehicle script.** Pass `--vehicle <script.ini>` or `--model <script.ini>`.
With `--out`, the sheet frames the assembled vehicle at frame zero. The JSON
includes `vehicleMotion.bodies` with member paths, orientations, animation roles,
cargo slots and attached loads. The material swatches describe the lead vehicle.
Omit `--out` for [interactive playback](native-viewer-playback.md#open-a-vehicle-script).

**Check vehicle lettering.** A sibling `script.ini` with `$TYPE VEHICLETYPE_*`
selects the game's vehicle shader and X mirror automatically. For a loose vehicle,
keep `--model-shader vehicle` and leave the mesh and textures as authored.
Verify `modelShaderProfile` is `vehicle` and `mirrorX` is `true` in the JSON.
Buildings and props normally show `generic` and `false`.

**Preview world lights.** A generic model reads saved `$WORLDLIGHT.LAMP`
blocks from a sibling `building.ini`. For a test setup, add
`--world-lights ".\lights.json"` to either sheet command. The file replaces
the authored lights. Check `frames[].worldLights` in the output JSON for
the active Core effects and whether the lamps lit that frame.
[Example light file and requirements](../NativeViewer/README.md#world-lights)

- Keep the NMF and MTL next to each other on the command line. Inserting
  `--material` opens the interactive viewer.
- `--out` and `--output` are equivalent. Use a fresh filename for each capture.
  The viewer creates missing folders and protects existing PNG and JSON files.
- The shared `c3d-viewer.html` beside the executable is the engine log.
  Copy it into your review folder before the next run if you need it.

[Full capture options and JSON fields](../NativeViewer/README.md#generate-a-road-or-model-sheet)
