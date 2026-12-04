# P7-T1 — OBJ import by conversion

## 1. STATUS

**ready_for_review**

## 2. Task ID and workspace

- **Task:** P7-T1 ("OBJ import by conversion")
- **Workspace:** `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor` (not a git repo)

## 3. Changed paths and behaviour

### New — the converter (namespace `WorldOverhaul.BuildingEditor.Formats.Convert`, pure, no Avalonia)

- `Editor\Formats\Convert\ObjReader.cs` — parses a Wavefront OBJ: one vertex per corner, triangles fanned
  from the last corner `(0,1,n-1),(1,2,n-1)`, UV V-flip (`1-v`), negative indices, UTF-8-with-replacement,
  a default `Object` name, and a lost pre-`o` `usemtl` attached to the default object.
- `Editor\Formats\Convert\NmfWriter.cs` — writes a `fromObj` NMF (little-endian header `0x14`
  `<8sIII`, material records, object records, draw-group headers, payload). Vertex flags `0x4013A`
  (`0x02|0x08|0x10|0x20|0x100|0x40000`). All math in `double` (hand-written cross/normalize,
  `Math.Sqrt`), float casts only at write, so output is byte-identical to `obj_to_nmf.py`.
- `Editor\Formats\Convert\DdsWriter.cs` — DXT1/DXT5 DDS encoding: `0xA1007` flags / `0x401008` caps,
  full mip chain to 1×1, DXT1 range-fit (principal axis via power iteration + swap/xor when c0≤c1),
  DXT5 8-entry interpolated alpha.
- `Editor\Formats\Convert\MtlWriter.cs` — writes `<stem>.mtl` referencing the produced DDS textures.
- `Editor\Formats\Convert\ModelConverter.cs` — drives the conversion: OBJ → `<stem>.nmf`,
  `<stem>.mtl`, `<stem>_<image>.dds`, and a rewritten `renderconfig.ini` (`MODEL`/`MATERIAL`). Exposes
  `SingleConvertibleModel(folder)` (the lone `*.obj`, or null) for the convert-on-open detection.

### New — tests

- `Editor\Tests\ConvertTests.cs` — `convert.obj`, `convert.writer`, `convert.mtl`, `convert.renderconfig`
  suites.
- `Editor\Tests\ConvertAssetTests.cs` — `convert.python-identity` (12 sample pairs), `convert.official-tolerance`
  (matching=9 / known-stale plaza=1 / unexplained=0), `convert.launcher`, `convert.dds`, `convert.flow`.
- `Editor\Tests\BuildingEditorTests.cs` — registers the nine `convert.*` suites.

### Modified — open flow, import button, CLI

- `Editor\Sources\BuildingSources.cs` — `FolderLocation` now marks a writable folder with no
  `renderconfig.ini` but exactly one OBJ as openable and tags it "converts on open".
- `Editor\Sources\BuildingStore.cs` — `Load`/`LoadCore` take `Func<string, RgbaImage?>? decodeImage`;
  `LoadCore` runs `ModelConverter.ConvertObj` first for convert-on-open; `LocationOf` honours it.
- `Editor\Ui\EditorWindow.cs` — `PickModelFile` seam property, `DecodeImage` (Avalonia PNG/JPG/BMP),
  `ImportModel` handler + "Converting …" status, `ConvertOnOpenObj` helper, passes `decodeImage` on load.
- `Editor\Ui\EditorWindow.Palettes.cs` — **Import model…** tools-row button (disabled for native).
- `Editor\Ui\EditorWindow.Underground.cs` — renamed `PickModelFile(string,string,string)` →
  `PickStorageFileAsync` (seam-name collision); optional `ConfirmReplaceAsync` title.
- `App\Program.cs` — `--convert <obj> <folder>` switch + `Sha256Hex` helper.
- `Editor\Tests\UiSmokeTests.cs` — `ui.import.obj` smoke check; TotalChecks 30 → 31.

### Docs

- `README.md`, `status.md` — Phase 7 entry, `--convert` argument, Import model… button, the
  `Editor\Formats\Convert` layout row, and the smoke-check count bump to thirty-one.

## 4. Verification

| Command | Exit | Salient result |
| --- | --- | --- |
| `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj` | 0 | 0 warnings, 0 errors |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj` | 0 | 0 warnings, 0 errors |
| `dotnet run --project App\... --self-test` | 0 | **57/57 checks, 0 failed, 0 skipped** |
|   — `convert.python-identity` | | **12/12 byte-identical** to the Python writer |
|   — `convert.official-tolerance` | | matching=9, known-stale-sources=1, **unexplained=0** |
|   — `convert.dds` | | DXT1 round-trip MAE 0.30/255, DXT5 alpha MAE 3.41/255 (limit 8/255) |
| `--ui-smoke-test` | 0 | 31/31 checks pass, including the new `ui.import.obj` |
| `--convert <fixture obj> <temp folder>` | 0 | NMF SHA-256 `50e41c1b8e61a9fab3a4f34c9d854035a9a5198a4f7d21706d54fa2ae9c9a65c` (matches fixture) |

## 5. Outstanding risks and decisions

- **Known-stale plaza sample (1):** its NMF was written by an older converter, so byte identity
  against it would be wrong; it stays excluded and documented in `nmf.samples`. Decision for Fable:
  confirm this exclusion is the intended "known-stale" allowance (no unexplained samples remain).
- **DDS is lossy by design:** re-encoded images are compared by mean-absolute-error (8/255), not byte
  identity — that is the brief's own tolerance, noted for the record.
- **Windowed runs skipped:** per the brief, `--ui-smoke-test` was not re-run with a real window at
  1100×700; the Import model… button was placed in the palette strip (matching Import underground…)
  rather than the main tool bar to avoid a layout-overflow risk I could not observe headlessly.

## 6. Resume checkpoint

Done. No unfinished steps; the bundle is ready for review.
