# P5-T1 report — "more buildings": open any building from editor / WIP / native / workshop

## STATUS: ready_for_review

## Task and workspace

- **Task:** P5-T1 — replace the single-fixture editor with one that opens any building from four
  sources: editor buildings, workshop WIP, native `buildings_types`, and the launcher's workshop
  cache (with a folder-scan fallback). Phase 5 bundle 1 of 1.
- **Workspace:** `WorldOverhaul\src\BuildingEditor`

## Changed paths

New (in scope, all within the allowed folder):

- `Editor\Sources\BuildingSources.cs` — the four-source lister (`BuildingSource` enum,
  `BuildingLocation`/`BuildingPage` records, `NaturalComparer`, and `BuildingSources` itself):
  natural sort, 60 per page, substring search over name + detail, newest first for editor/WIP,
  five-minute cache for native/workshop, `SourceHint`, `Invalidate`, and `NaturalKey` (digit runs
  as `long`, since workshop IDs like 3799259914 exceed `int.MaxValue`).
- `Editor\Sources\WorkshopInventory.cs` — reads the launcher's Steam inventory cache (AppId
  784150) with `ReadCache` and `IsInstalled` (`(state & 4) != 0 && (state & (8|16|32)) == 0`).
- `Editor\Sources\WorkshopConfig.cs` — `WorkshopConfig` record + `WorkshopConfigParser`: the
  launcher tokeniser (quotes, `#` comments, BOM, NUL rejection, 1 MiB cap) extended with
  `$OBJECT_BUILDING` and `$TYPE_BUILDING`; `IsBuilding` from `$ITEM_TYPE` or `$TYPE_BUILDING`.
- `Editor\Ui\OpenBuildingDialog.cs` — the Open dialog: four source buttons (Names `SourceEditor`/
  `SourceWip`/`SourceNative`/`SourceWorkshop`), a 150 ms debounced search (`OpenSearch`), the
  `${shown} of ${total} building(s)` count, paged list rows with "read-only"/"no model" tags
  (disabled rows not selectable), "Show N more", a loading/empty placeholder, double-click/Open,
  and `ShowAsync(Window)` / `LoadPageAsync(source, query, offset)` with per-request cancellation.
- `Editor\Tests\SourceTests.cs` — the six `sources.*` self-test checks.

Modified (allowed):

- `Editor\Formats\RenderConfig.cs` — `FromLines(IReadOnlyList<string>)` (last-wins MODEL/MATERIAL)
  so the synthesised native `$TYPE` block parses without a file.
- `Editor\Sources\BuildingStore.cs` — `LoadedBuilding` gains `Location` + `Writable`; `Load
  (BuildingLocation)`, `LocationOf(folder, gameRoot)`, native render-config-from-lines in
  `LoadCore`, `ResolveTextures(mediaRoot, workshopRoot, …)`, the read-only `Save` guard, and
  `WorkshopRootOrNull`.
- `Editor\Ui\EditorSession.cs` — `IsWritable` now reads `building.Writable`.
- `Editor\Ui\EditorWindow.cs` — `EditorWindow(BuildingLocation, gameRoot, workshopCachePath)`
  constructor (the folder constructor wraps it), the **Open ▾** tool-bar button (`OpenButton`),
  title/status showing name + source, `LoadCore(location)`, and `OpenLocationAsync` (dirty check
  then swap).
- `Editor\Tests\ViewportTests.cs` — a synthetic `BuildingLocation` for the `LoadedBuilding`
  fixture (the record gained two fields).
- `Editor\Tests\BuildingEditorTests.cs` — registers the six `sources.*` checks.
- `Editor\Tests\UiSmokeTests.cs` — `TotalChecks` 26 → 30; four `ui.open.*` checks.
- `App\Program.cs` — `--native <name>` (open a native building by `$TYPE` name) and
  `--workshop-cache <file>`; `ResolveBuilding` returns a `BuildingLocation`.
- `App\EditorApp.cs`, `App\ScreenshotMode.cs` — construct the window from the resolved location.
- `README.md` — smoke count, new arguments, Open-dialog/sources paragraph, layout lines.
- `status.md` — the Phase 5 entry.

No file outside the workspace changed. No packages added. No `tools\nmf_viewer`, `GuiInjector`,
`media_soviet\buildings`, `buildings_types`, `buildingeditor`, `workshop_wip`, `workshop\content\
784150` or `workshop_inventory.json` read-only input changed. No Git operations. No credentials or
production configuration touched. `artifacts\` left in place.

## Behaviour delivered

- **Natural sort** — `NaturalKey` lower-cases and splits on digit runs kept as `long` values, so
  "b2" < "b10" and "A1" == "a1" (stable); the native/workshop lists sort by name then detail.
- **Editor** — `media_soviet\buildingeditor\userbuildings`, newest first (final.nmf mtime, else the
  folder mtime); `Openable` = a `renderconfig.ini` exists.
- **WIP** — `media_soviet\workshop_wip`; a config with `$OBJECT_BUILDING` becomes one entry per
  object named `${title} / ${obj}` (or just `${title}` for a single named object); a flat folder
  keeps its folder name.
- **Native** — `media_soviet\buildings_types\*.ini` matched against `$TYPE` blocks in
  `buildings\buildingtypes.ini`; MODEL/MATERIAL resolve against the media root; a block without
  MODEL (or a missing block) is disabled with a reason; entries are read-only, and the render
  config is the synthesised block (never a file on disk).
- **Workshop** — the launcher's inventory cache (AppId 784150), `IsInstalled` filter, folder
  exists, `IsBuilding`, one entry per `$OBJECT_BUILDING`; a missing cache falls back to a folder
  scan of `steamapps\workshop\content\784150` and the hint says so.
- **Open dialog** — paged listing on `Task.Run` with per-request cancellation (a newer request
  cancels the previous one, so a stale result can never win), search, count line, tags and
  double-click/Open.
- **Window open path** — the **Open ▾** button swaps the session (asking before discarding unsaved
  changes); the title shows `${name} — ${source}` with a dirty star; native buildings show
  "read-only (native building)" and Save stays disabled.

## Verification

| Command | Exit | Result |
| --- | --- | --- |
| `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj -c Debug` | 0 | Build succeeded, 0 warnings, 0 errors |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | Build succeeded, 0 warnings, 0 errors |
| `dotnet build Editor\WorldOverhaul.BuildingEditor.csproj -c Release` | 0 | Build succeeded, 0 warnings, 0 errors |
| `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Release` | 0 | Build succeeded, 0 warnings, 0 errors |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` | 0 | **48/48 checks, 0 failed, 0 skipped** (six `sources.*` suites added over the phase-4 42) |
| `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --ui-smoke-test <temp>\building-editor-smoke` | 0 | **30/30 checks, 0 failed, 0 skipped** (four `ui.open.*` added over the phase-4 26) |

The `sources.*` checks pass: `natural` (natural key + final.nmf newest-first), `listing` (130
editor folders paged 60/60/10, name/detail search, two-object + flat WIP), `native` (488 entries,
0 disabled, `bus_endstation_big` detail `buildings/bus_endstation_big.nmf`), `native.disabled`
(synthetic block lacking MODEL), `workshop` (sample inventory: states 1/13/21/37, a missing
folder and a VEHICLE excluded, a 3-object building → 3 entries, and the scan fallback), and
`workshopconfig` (quoted multi-line desc, `$TYPE_BUILDING`, unterminated-quote and NUL rejection).

The four `ui.open.*` checks pass: `dialog` (lists native via `LoadPageAsync` and narrows on
"bus_end"), `native` (opens `bus_endstation_big` in a window: title names it, Save disabled, status
"read-only (native building)", Meshes listed), `workshop` (cache hint + `>= 1` entry, every folder
exists) and `dirty` (a dirty session consults `ConfirmDiscard` before a swap and stays put when
refused).

The smoke test runs against a throwaway temp game root and the native/workshop checks only read
the real game, so nothing is written into the game.

## Notable fix this session

The **Open building ▾** label pushed the tool bar past the 1100 px window width and the `ui.layout`
check failed with "CutValue is clipped". Shortened the button to **Open ▾** (name stays
`OpenButton`, per the brief's "shorten to 'Open ▾' if it causes clipping"); the layout check then
passed.

## Findings / decisions for Fable

- **`sources.native` pins 488 entries.** That is this machine's current `buildings_types\*.ini`
  count, matching the brief. If the game adds or removes a building, that check (and `CheckOpen
  Dialog`'s `>= 1` guard is safe, but the 488 is exact) will fail until the constant is updated.
- **Workshop count is 20 as expected.** The cache holds 15 installed items; 5 are
  `WORKSHOP_ITEMTYPE_BUILDING` (2238002203, 2425431206, 2495773868, 2790417208, 3799259914) with
  1 + 1 + 3 + 6 + 9 = 20 `$OBJECT_BUILDING` entries. The smoke test asserts `>= 1` and folder
  existence (as the brief instructed); the exact 20 is left to Fable's D2 manual check.
- **Native load relies on the synthesised `$TYPE` block.** A native `building.ini` whose MODEL or
  MATERIAL line sits in `buildingtypes.ini` is read from the media root; if `bus_endstation_big`
  ever gets its own `renderconfig.ini`-style override, the behaviour would change. Not changed
  here — it mirrors the web tool.
- **No `ui.open.drag`/dialog-button click check.** The dialog is exercised through `LoadPageAsync`
  and the window open path, not by clicking its buttons headlessly; the button wiring (source
  select, show-more, Open/Cancel) is code-reviewed but not auto-clicked. Flagging in case Fable
  wants an explicit click-through.

## Resume checkpoint

Complete. Nothing unfinished in this bundle.
