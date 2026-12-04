# UI-R10: lights in Effects mode, edited in renderconfig.ini with one undo history

PARKED 2026-09-23 15:55 (user: "don't go too fast and populate the menus already, just make
them"). Not dispatched. The baseline paragraph below assumes the Effects palette and Sounds card
from `PARKED-effects-content.md`; re-cut before dispatch.

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 260)
Phase: post-plan UI rounds (user feedback on the Building Editor)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor (edits are accepted only here)
Read-only inputs: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildings\buildingtypes.ini (the game's own light lines; read for evidence, never write)
Baseline: no Git in this tree. The tree is as UI-R9 left it (accepted by Fable before this
dispatch): eight modes, the side panel driven by the mode (`PanelHost`, `BuildingPanel` with
`ModeCardHost`, `ProblemsDock`), Effects mode with `PaletteEffects` and the `SoundsCard`. The
Debug build has 0 errors, `--self-test` passes 63/63 and `--ui-smoke-test` passes every check
(read `TotalChecks`). Read the files as they are.
Dependencies: UI-R9 (accepted).
Report path: docs\agent-work\ui-rounds\UI-R10-report.md

## Goal and non-goals
The user (2026-09-23): the Effects menu "is for adding light, but also for adding things like
smoke" and sounds. Smoke and sounds landed in UI-R9 through building.ini. Lights are not in
building.ini: the game reads them from the building's render config (renderconfig.ini for
workshop and editor buildings; the `$TYPE` block of buildingtypes.ini for native ones) as
lines without a `$`:

    LIGHT x y z radius
    LIGHT_RGB x y z radius r g b
    LIGHT_RGB_BLICK x y z radius r g b

Evidence in the game's buildingtypes.ini (read-only): 1216 `LIGHT` lines with four numbers
(radius 6 to 16, typically 12), 374 `LIGHT_RGB` and 86 `LIGHT_RGB_BLICK` lines with seven
(`LIGHT_RGB_BLICK -14.71 89.02 -19.31 8 1 0 0` is a blinking red aircraft warning light on a
chimney: x y z, radius, then r g b in 0..1), and one malformed line (`LIGHT 72.294812.36 -8.5612
8`, three fields) that a parser must skip without failing. Coordinates are in the file frame the
editor already uses for markers (x, y up, z).

Goal: Effects mode shows the building's lights in the viewport, lets the user add, move, lift,
edit and delete them, and Save writes renderconfig.ini next to building.ini, with both files in
one undo history and one dirty flag. Non-goals: no light rendering (no illumination of the
model; the lights are markers), no editing of native buildings (read-only as everywhere), no
change to the Text panel (it stays building.ini), no new packages.

## Done when
- UI-R10-A: `Document\RenderDocument.cs` (pure). `RenderDocument` is immutable and
  line-preserving over a `BuildingText` (the same bytes/lines round trip building.ini uses):
  `RenderDocument.Parse(BuildingText)`; `Text`; `Lights` (`IReadOnlyList<LightEntry>`, in file
  order) where `LightEntry(int Line, LightKind Kind, double X, double Y, double Z, double Radius,
  double R, double G, double B)` and `LightKind { Plain, Rgb, RgbBlick }` (Plain has R = G = B =
  1). A line whose first field is `LIGHT`, `LIGHT_RGB` or `LIGHT_RGB_BLICK` (case-insensitive,
  leading whitespace allowed) with the right field count and finite numbers is an entry; any
  other line (including the malformed one above) is kept verbatim and ignored. Edits return a new
  document and touch only their own lines: `WithLight(int index, LightEntry)` rewrites that line,
  `AddLight(LightEntry)` inserts after the last light line, else after the `MATERIAL` line, else
  before a trailing `END` line, else at the end; `RemoveLight(int index)` deletes the line.
  Formatting of a written line: the kind keyword, x y z with four decimals (ties away from zero,
  `-0` written as `0`, the editor's coordinate rule), the radius and r g b with the shortest
  round-trip invariant form (`12`, `8.5`, `0.25`), single spaces. An unchanged line re-encodes to
  its original bytes. `Model` and `Material` as `RenderConfigParser` reads them stay available
  (either from the document or by keeping `RenderConfig` alongside).
- UI-R10-B: one history over both files. `EditHistory` becomes generic (`EditHistory<T> where T :
  class`, same API: `Current`, `Push`, `Undo`, `Redo`, `CanUndo`, `CanRedo`, `IsDirty`, `Labels`,
  `MarkSaved`); `EditorSession` keeps `History` over a `DocumentSet(BuildingDocument Building,
  RenderDocument Render)` record: `Document` stays `History.Current.Building`, a new `Render`
  property is `History.Current.Render`, `Apply(BuildingDocument next, label, key)` keeps its
  signature and pushes `Current with { Building = next }`, and a new `ApplyRender(RenderDocument
  next, string label, string? coalesceKey = null)` pushes `Current with { Render = next }`. Undo,
  Redo, `IsDirty`, `Changed` and the problems cover both. `RenderDocument` is parsed from
  `LoadedBuilding.RenderConfigBytes` (see C); a native building (synthesised lines, no file)
  parses its lines and is never saved.
- UI-R10-C: load and save. `LoadedBuilding` gains `string? RenderConfigPath` and `byte[]?
  RenderConfigBytes` (null for a synthesised native config); `BuildingStore.LoadCore` fills them
  from the file it already reads. `BuildingStore.SaveRenderConfig(LoadedBuilding, BuildingText,
  string gameRoot)` writes through `AtomicFile.Save(path, bytes, expectedBytes)` exactly like
  `Save` does for building.ini and returns the building with fresh bytes. `EditorSession.Save`
  writes building.ini when the building text changed since the last save and renderconfig.ini
  when the render text changed (each with its own expected bytes; a conflict in either becomes
  the failed `SaveResult` with the IOException's message, and a file already written stays
  written), then `MarkSaved`. A building without a renderconfig.ini path (native) refuses a render
  save with a clear message and never gets there because such sessions are read-only.
- UI-R10-D: lights in the viewport. `ToolState` gains a light layer next to markers: `Lights`
  (`IReadOnlyList<LightEntry>` from `session.Render`), `LightSelection(int Index) :
  SpatialSelection` (with a `DirectiveLine` of -1 so nothing in building.ini resolves to it),
  `ArmLight(LightKind kind)` (tool kind `Light`; `ArmedKey` = "light:plain" / "light:rgb" /
  "light:blick"), and `Disarm` covers it. Drawing, in the existing retained line/triangle layers:
  a vertical stem from the ground (y = 0) to the light's point, a small 3-axis cross (0.6 m) at
  the point, and a horizontal ring of 32 segments with the light's radius at the light's height,
  in the light's colour (Plain -> warm white (1, .95, .7), RGB kinds -> their r g b), brighter
  and with a filled 0.6 m diamond when selected; a blinking light's ring is dashed (every other
  segment). A world label "LIGHT r 12" / "LIGHT_RGB r 8" (radius) above the point through the
  overlay's world labels. Hover preview while armed: the cross and ring at the surface point plus
  the wheel lift, like markers; a click adds `LightEntry` at that point with radius 12 and, for
  RGB kinds, r g b = 1 1 1, through `session.ApplyRender(render.AddLight(...), "Add light")`, then
  selects it and disarms. Hit test: a screen-space circle of `HandleHitPx` around the projected
  point, tested before markers. Drag moves x and z on the ground plane through the light's
  height (same surface/plane logic as point markers), Shift straightens against the drag start,
  the wheel while selected lifts y in the snap step, Delete removes, Ctrl+D duplicates 2 m
  sideways (+x), Escape / right click cancels; a drag is one undo step (coalesce key per drag)
  through `ApplyRender`. Lights are visible in every mode but hit-testable, draggable and
  deletable only in Effects mode (so a light never steals a click from a marker elsewhere); the
  light tools follow `IsWritable` exactly as the marker tools do. `HitTest` prefers a selected
  light's point over marker bodies.
- UI-R10-E: the Lights card. `LightsCard` (an `EditorControls.Card` titled "Lights", named
  `LightsCard`) sits in `ModeCardHost` above the `SoundsCard`, visible only in Effects mode.
  Contents: a ListBox `LightList` with one row per light ("LIGHT  12.25 5.26 5.34  r 12",
  "LIGHT_RGB  … r 8  (1 0 0)", "LIGHT_RGB_BLICK …", the numbers as written in the file), whose
  selection follows and drives `ToolState`'s selection (selecting a row selects the light in the
  viewport and clears `session.Selected`; selecting a light in the viewport selects its row and
  clears the Outline selection); three add buttons `AddLight` ("Add light"), `AddLightRgb`
  ("Add colour light"), `AddLightBlink` ("Add blinking light") arming `ArmLight` and taking part
  in the armed highlight; `RemoveLight`; and, for the selected light, the fields `LightX`,
  `LightY` ("Height"), `LightZ`, `LightRadius`, `LightR`, `LightG`, `LightB` (TextBoxes, invariant
  floats, committed on Enter or focus loss through `ApplyRender(render.WithLight(...), "Edit
  light")`; r g b enabled only for RGB kinds) and a CheckBox `LightBlink` that switches Rgb <->
  RgbBlick (a Plain light becomes Rgb with 1 1 1 when checked). The card refreshes on
  `session.Changed`; read-only sessions show the list and the values with the controls disabled.
  `ToolState`'s HUD names a selected light like other selections ("Light 3 (LIGHT_RGB)").
- UI-R10-F: tests. Self-tests (`Editor\Tests\RenderDocumentTests.cs`, registered in
  `BuildingEditorTests`): `render.parse` (the three kinds, case, whitespace, the malformed line
  skipped, Model/Material still read), `render.roundtrip` (unchanged lines byte-identical for
  CRLF and LF inputs with and without BOM), `render.edit` (WithLight rewrites exactly one line
  with the formatting rules incl. `-0` -> `0` and shortest radius; AddLight placement after the
  last light / after MATERIAL / before END / at the end; RemoveLight), `render.history` (a
  `DocumentSet` history: building and render pushes interleave, undo restores both, `IsDirty`
  covers a render-only edit, `MarkSaved` clears it), `render.save` (a temp folder copy of the
  fixture: a render-only edit saves renderconfig.ini and leaves building.ini's bytes untouched; a
  conflict on renderconfig.ini fails with the IOException message and leaves no `*.tmp`). Update
  `ViewportTests.cs:217`'s synthetic `LoadedBuilding` for the new fields. `--self-test` reports
  63 + the new checks. UI smoke `ui.lights` (new): the fixture copy gets two light lines appended
  to its renderconfig.ini before the window opens (the smoke test already works on a throwaway
  copy under `%TEMP%`); in Effects mode `LightList` has two rows, the ToolState has two lights, a
  click on `AddLightRgb` arms the tool, a pointer click in the viewport at a surface point adds a
  third light (one undo step, `ApplyRender`), a pointer drag of the selected light moves it (one
  undo step, x/z changed, y unchanged), the wheel lifts it by the snap step, typing a radius in
  `LightRadius` + Enter rewrites the line, `LightBlink` switches the kind, `RemoveLight` deletes,
  `session.Undo()` restores each step, Save writes renderconfig.ini with the new lines and leaves
  building.ini unchanged, and in Building mode a click on a light's point does not select it.
  `ui.modes` / `ui.layout` include `LightsCard` in Effects mode (visible only there, inside the
  window at both sizes). `TotalChecks` grows by one.
- UI-R10-G: `dotnet build` 0 errors and no new warnings, both suites green, README (a "Lights"
  paragraph in the Effects mode section: the three line forms, where they are written, the
  card, the tools, the shared undo), the report.

## Contracts
- `RenderDocument` as in A; `DocumentSet(BuildingDocument Building, RenderDocument Render)`
  (sealed record) in `Editor\Document\`.
- `EditHistory<T>`; `EditorSession.History : EditHistory<DocumentSet>`, `Document`, `Render`,
  `Apply(BuildingDocument, string, string?)`, `ApplyRender(RenderDocument, string, string?)`,
  `Undo`, `Redo`, `IsDirty`, `Save` (signature unchanged).
- `LoadedBuilding(... , string? RenderConfigPath, byte[]? RenderConfigBytes)` appended after
  `Writable` so existing positional constructions only gain two arguments.
- `ToolState.Lights`, `ToolState.ArmLight(LightKind)`, `ToolKind.Light`, `LightSelection`.
- Names kept: everything from UI-R9. New names as in E.
- The file frame (x, y up, z) and the four-decimal coordinate rule are the editor's existing
  ones; the light keywords are written upper-case exactly as the game writes them.

## Context to read
- `Editor\Document\BuildingText.cs` (bytes <-> lines, `Lines`, `WithLines`, `Encode`,
  `ToPlainText`, `DominantEnding`), `BuildingDocument.cs` (the immutable edit style to copy:
  `RewriteLine`, `Insert`, `RemoveLines`, and the coordinate formatting helper the markers use),
  `EditHistory.cs`, `Editor\Ui\EditorSession.cs`.
- `Editor\Formats\RenderConfig.cs`, `Editor\Sources\BuildingStore.cs` (`LoadedBuilding`,
  `LoadCore` ~lines 93-110 where renderconfig.ini is read, `Save`, `AtomicFile`), `Editor\Sources\PathGuard.cs`.
- `Editor\Ui\ToolState.cs` and its partials: the marker layer (`_markers`, `MarkerSelection`,
  `ArmMarker`, `HitTest`, the drag, lift, delete and duplicate paths, `BuildLabels`, the HUD),
  the retained layers (`AddMarker`, the line batch), `HandleHitPx`, the surface/plane helpers.
- `Editor\Objects\MarkerModel.cs` (`Geometry`, `ColorOf`, `Selected`/`Preview` colours) for the
  drawing conventions; `Editor\Viewport\Geometry.cs` (`Project`, `Pick`).
- `Editor\Ui\EditorWindow.Effects.cs` (UI-R9's Sounds card, the pattern for the Lights card),
  `EditorWindow.Panels.cs` (`ModeCardHost`), `EditorWindow.cs` (`SetMode`, `OnKeyDown`,
  `SaveBuilding`, the status cells), `EditorControls.cs`.
- `Editor\Tests\UiSmokeTests.cs` (the fixture copy setup, `ui.spatial.*` pointer paths through
  `window.MouseDown/MouseMove/MouseUp/MouseWheel`, `ui.effects`), `Editor\Tests\BuildingEditorTests.cs`
  (registration), `Editor\Tests\DocumentTests.cs` (the style of the pure tests),
  `Editor\Tests\ViewportTests.cs:217`.
- `README.md`: the Effects mode section, the saving paragraph.

## Files and ownership
May change: `Editor\Document\EditHistory.cs`, `Editor\Ui\EditorSession.cs`, `Editor\Sources\BuildingStore.cs`,
`Editor\Formats\RenderConfig.cs`, `Editor\Ui\ToolState*.cs`, `Editor\Ui\EditorWindow.cs`,
`Editor\Ui\EditorWindow.Effects.cs`, `Editor\Ui\EditorWindow.Panels.cs`, `Editor\Ui\EditorWindow.Palettes.cs`,
`Editor\Tests\UiSmokeTests.cs`, `Editor\Tests\BuildingEditorTests.cs`, `Editor\Tests\ViewportTests.cs`,
`README.md`, and any file that only needs the `LoadedBuilding` / `EditHistory<T>` signature
change to compile (say which in the report).
May create: `Editor\Document\RenderDocument.cs`, `Editor\Document\DocumentSet.cs`,
`Editor\Tests\RenderDocumentTests.cs`, `docs\agent-work\ui-rounds\UI-R10-report.md`, `test-work\`.
Must not change: `Editor\Viewport\BuildingViewport*.cs` (draw through the existing retained
layers), `Editor\Formats\Convert\*`, `Editor\Formats\Nmf*`, `Editor\Objects\*` (add a new file
there only if a pure helper needs a home), `Editor\assets\**`, `App\`, both `.csproj` files and
both `packages.lock.json`, `build.ps1`, `status.md`, `docs\` other than your report.
Never: delete anything, add packages, edit image files, touch files outside the working
directory, write to the read-only input.

## Implementation freedom
The light geometry details, how the card and the tool state exchange the selection, whether
`RenderDocument` keeps a `RenderConfig` or re-derives Model/Material, and the internal shape of
the generic history are yours. Keep every public and named surface listed above.

## Verification (run by the worker; Fable reruns the main command once)
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
- `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` -> "Build succeeded", 0 errors, no new warnings.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test` -> "68/68 checks, 0 failed, 0 skipped" (63 + the five render checks), exit 0.
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` -> "<TotalChecks + 1>/<TotalChecks + 1> checks, 0 failed, 0 skipped", exit 0.
Required test cases: as in F. Every existing check stays green.
Allow rules needed: PowerShell(dotnet:*), PowerShell(Get-ChildItem:*), PowerShell(Get-Content:*),
PowerShell(Select-String:*), PowerShell(Test-Path:*), PowerShell(New-Item:*),
PowerShell(Copy-Item:*), PowerShell(Get-Item:*), PowerShell(Measure-Object:*).

## Budget, checkpoint and stop rules
Turn budget 260. Milestones: (1) `RenderDocument` with `render.parse/roundtrip/edit` green;
(2) the generic history, `DocumentSet`, `EditorSession.Render/ApplyRender`, `render.history`;
(3) load/save of renderconfig.ini, `render.save`; (4) the light layer in `ToolState` (draw,
hit, add, drag, lift, delete, duplicate); (5) the Lights card; (6) `ui.lights`, README, report.
Never write more than about 250 lines of code in one response: write a file in parts (Write,
then Edit appends of at most ~200 lines). Take milestone 1 as a small concrete first step. If a
check outside your scope fails for a reason you cannot fix within the "may change" list, stop
and report it with the failing assertion text. Continue the in-scope test, code and fix loop
autonomously. Report missing contracts, unsafe conflicts, unavailable environment or repeated
failures instead of inventing requirements. No nested agents, no permission changes, no commits,
merges or deploys.

## Required return
The report from the role prompt: STATUS, task and workspace, changed paths and behaviour, each
verification command with exit status and result, outstanding risks and decisions for Fable,
resume checkpoint if unfinished. Write it to the report path and repeat it in your reply. Only
Fable accepts.
