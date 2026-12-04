# P5-T1: more buildings (sources, Open dialog, native read-only, workshop from the launcher's cache)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 5 (more buildings), one bundle
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools\nmf_viewer  (server.py 22-205 and app.js 1095-1198 are the listing oracles)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector  (WorkshopCatalogue.cs, SteamInventory.cs, InfrastructurePage.cs, WorkshopPage.cs)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildings  (buildingtypes.ini and the native models)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildings_types
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\buildingeditor
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip
  - C:\Program Files (x86)\Steam\steamapps\workshop\content\784150  (installed workshop items)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\cache\gui_injector\workshop_inventory.json (read only; never rewrite it)
Baseline: phases 1 to 4 are accepted. Read docs\agent-work\CHECKPOINT.md, then
  docs\agent-work\phase-5\web-tool-sources-map.md in full, then Editor\Sources\*.cs,
  Editor\Formats\RenderConfig.cs, Editor\Ui\EditorWindow.cs, EditorSession.cs, App\Program.cs,
  Editor\Tests\StoreTests.cs and UiSmokeTests.cs. No Git.
Dependencies: P4-T2 (done).
Report path: docs\agent-work\phase-5\P5-T1-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: the editor opens any building from four sources through an Open dialog: editor buildings
(`media_soviet\buildingeditor\userbuildings`), WIP (`media_soviet\workshop_wip`, one entry per
`$OBJECT_BUILDING`), native (`media_soviet\buildings_types\*.ini` with the model and material from
the `$TYPE` block of `buildings\buildingtypes.ini`, read-only), and workshop buildings from the
launcher's Steam inventory cache (installed items of type building, one entry per
`$OBJECT_BUILDING`), with a folder scan fallback when no cache exists. Listing rules mirror the
web tool: natural sort, 60 per page, substring search over name and detail, newest first for
editor and WIP, five-minute cache for native and workshop. Non-goals: launcher integration
(phase 6), import (phase 7), any Steam API call.

## Done when
- D1 builds; `--self-test` green with `sources.*`; `--ui-smoke-test` green with `ui.open.*`.
- D2 Fable opens the native bus station (`bus_endstation_big`) from the dialog through the
  smoke test's scripted path and through `--building`: it loads (trailing transform record,
  DXT1 and DXT5 materials), its bays, strips and squares are drawn, Save is disabled and the
  status says read-only; the workshop list shows the 5 building items as 20 entries; deleting
  the cache (Fable does it on a copy of the path via `--workshop-cache <file>`) shows the scan
  fallback with its hint.

## Amendments after phases 3 and 4 (read before the contracts)
- Delivered shapes to build on: `BuildingStore.Load(string folder, string gameRoot)` returns the
  `LoadedBuilding` record (Folder, IniPath, IniBytes, IniText, the render config, Model, ...);
  `EditorSession(LoadedBuilding, BuildingSchema, gameRoot)` derives `IsWritable` from
  `BuildingStore.TargetOf(folder, gameRoot)`: a native `BuildingLocation` must make that false
  through the new `Writable` flag, and `Save` must refuse it with the read-only message.
  `EditorWindow(string buildingFolder, string gameRoot)` is the existing constructor; the new
  one takes a `BuildingLocation` and the old one wraps it. `LoadSceneAsync` creates the session,
  registers the analyses, creates `ToolState` and populates the marker palette: the open path
  must go through that same method (a new location, then the same load), never a second copy.
- The smoke test (`Tests\UiSmokeTests.cs`) opens the window on a throwaway temp game root that
  holds a copy of the fixture; `ui.open.*` must open the native bus station from the REAL game
  root read-only (never write there) and then return the window to the temp fixture (or open a
  second window on the temp root) so the later `ui.edit.*` checks keep saving into temp only.
  `TotalChecks` grows by your checks (it is 26 after P4-T2: `ui.open`, `ui.toggles`, `ui.fit`,
  `ui.layout`, `ui.screenshot`, six `ui.spatial.*`, six `ui.edit.*`, eight `ui.roads.*`,
  `ui.close`); README's and status.md's counts follow. Idioms to copy: `ResetToClean(window)`,
  `Find<T>(window, name)`, `ForceLayout`, `WaitUntil`, and the roads checks' `UndoBaseline` /
  `UndoToBaseline` pair (checks that run after `ui.edit.save` unwind only their own edits). The
  roads checks run after `ui.edit.save` and before `ui.close`; put `ui.open.*` after `ui.screenshot`
  and before `ui.spatial.fixture`, and leave the window on the temp fixture afterwards.
- The tool bar is checked for clipping at 1100 px by `ui.layout`; "Open building ▾" must not push
  the right-hand group out of the window (shorten to "Open ▾" if it does).
- Deletion is blocked in your sandbox: leave `artifacts\` in place for Fable.

## Contracts

### Sources\BuildingSources.cs
    public enum BuildingSource { Editor, Wip, Native, Workshop }
    public sealed record BuildingLocation(BuildingSource Source, string Name, string Detail, string Folder, string IniPath, string? RenderConfigPath,
        IReadOnlyList<string>? RenderConfigLines, string MediaRoot, string? WorkshopRoot, bool Writable, bool Openable, double Modified, string? Disabled);
        // native: Folder = the media root, IniPath = buildings_types\<name>.ini, RenderConfigLines synthesised ("# Generated by the Building Editor from media_soviet/buildings/buildingtypes.ini ($TYPE <name>); it is not a file on disk." then MODEL/MATERIAL/other lines verbatim), Writable false;
        // editor/wip/workshop: Folder = the object folder, IniPath = Folder\building.ini, RenderConfigPath = Folder\renderconfig.ini, Writable per BuildingStore.TargetOf; Openable = renderconfig exists (native: model present); Disabled = the reason when not openable
    public sealed record BuildingPage(IReadOnlyList<BuildingLocation> Entries, int Total, int Offset, int Limit);
    public sealed class BuildingSources
    {
        public BuildingSources(string gameRoot, string? workshopCachePath = null, string? workshopContentRoot = null);   // defaults: <game>\WorldOverhaul\cache\gui_injector\workshop_inventory.json and <steamapps>\workshop\content\784150 (GameRoot.SteamAppsRoot)
        public BuildingPage List(BuildingSource source, string query, int offset, int limit = 60);   // limit clamped 1..500; search after sort, before slicing
        public IReadOnlyList<BuildingLocation> All(BuildingSource source);   // the sorted, cached list
        public string SourceHint(BuildingSource source);                      // the four eyebrow/path texts; workshop adds " · from the launcher's Steam list" or " · folder scan: refresh the launcher's Workshop page to use the Steam list" when the cache is missing
        public void Invalidate();
        public static IEnumerable<object> NaturalKey(string text);            // the python key; comparer NaturalComparer implements IComparer<string>
    }
    // Sources\WorkshopInventory.cs
    public sealed record WorkshopInventoryItem(ulong Id, uint State, string Folder);
    public static class WorkshopInventory { public static IReadOnlyList<WorkshopInventoryItem>? ReadCache(string path); /* null when missing; > 32 MiB or AppId != 784150 -> InvalidDataException with the launcher's messages */ public static bool IsInstalled(uint state); /* (state & 4) != 0 && (state & (8|16|32)) == 0 */ }
    // Sources\WorkshopConfig.cs: port of WorkshopCatalogue.Parse's tokenizer plus the web tool's fields: ItemId, ItemType, ItemName, Objects ($OBJECT_BUILDING, in order), IsBuilding (ITEM_TYPE == WORKSHOP_ITEMTYPE_BUILDING or a $TYPE_BUILDING line); 1 MiB cap, strict UTF-8 else Latin-1 fallback (report which files needed it)
Listing rules per source exactly as the map's section 1 (entries per object, names, details,
modified times, `final.nmf` timestamp for editor buildings, folder mtime fallback); native from
the `$TYPE` blocks (first MODEL line; a missing block -> Disabled "no $TYPE block in
buildingtypes.ini"); workshop from the cache's installed items whose folder holds a building
workshopconfig.ini, else (no cache) a scan of the content root with the same rule. Sorting:
editor/wip by (-modified, natural name), native/workshop by (natural name, natural detail).
Cache: native keyed by (mtime buildingtypes.ini, mtime buildings_types), workshop by (mtime of
the cache file, mtime of the content root), 300 s TTL; editor/wip rescanned every call.

### BuildingStore changes
    public static LoadedBuilding Load(BuildingLocation location);   // native: ini bytes from IniPath, render config from RenderConfigLines, MODEL/MATERIAL resolved against MediaRoot; others: as today; texture roots: the folder, MediaRoot, and WorkshopRoot for `workshop_subscribed/` paths
    LoadedBuilding gains `Location` and `Writable` (native false); TargetOf unchanged for folders; Save refuses !Writable with "native buildings are read-only".

### Ui\OpenBuildingDialog.cs
A Window (900x640, owner-centred) with four source buttons (eyebrow + path hint from
SourceHint; Names "SourceEditor", "SourceWip", "SourceNative", "SourceWorkshop"), a search TextBox
("OpenSearch", 150 ms debounce), the count line (`${shown} of ${total} building(s)`), a ListBox
of rows (name, detail in grey, tags "read-only" for native and "no model" + the reason for
disabled rows, which are not selectable), "Show N more" appending the next page, "Loading
buildings…" / "No matching buildings." states, double click or Open button opens. Listing runs
on `Task.Run` with a CancellationToken per request; stale results are discarded. Returns the
chosen `BuildingLocation` (null on cancel). Expose `Task<BuildingLocation?> ShowAsync(Window owner)`
and, for tests, `Task<BuildingPage> LoadPageAsync(BuildingSource, string query, int offset)`.

### Window and app
Tool bar gains "Open building ▾" (Name "OpenButton") before Reload; opening replaces the session
(dirty check first through ConfirmDiscard); the title shows the building name and source; the
status bar shows "read-only (native building)" for native ones. `EditorWindow` gets a
constructor taking a `BuildingLocation`; the old folder constructor stays and wraps it.
`App\Program.cs`: `--building <folder>` stays; add `--native <name>` (opens a native building by
`$TYPE` name) and `--workshop-cache <file>` (overrides the cache path; tests and Fable's D2 use
it); no `--building` means the fixture as today.

### Tests
sources.*: over a temp tree with 130 editor folders (paging 60/60/10, count line values), search
by name and detail, natural sort ("b2" < "b10", "A1" == "a1" order stable), WIP with two
`$OBJECT_BUILDING` -> two entries named `${title} / ${obj}`, a flat WIP folder named by folder,
editor `final.nmf` timestamp ordering newest first, native listing of the real game (488 entries,
0 disabled, `bus_endstation_big` detail = `buildings/bus_endstation_big.nmf`), a synthetic
buildingtypes.ini with a block lacking MODEL -> Disabled, workshop from a sample inventory JSON
(installed states 5 listed; 1, 13, 21, 37 excluded; missing folder excluded; a VEHICLE item
excluded; a building item with 3 objects -> 3 entries) and the scan fallback when the cache path
does not exist; WorkshopConfig parsing of a quoted multi-line description and of `$TYPE_BUILDING`.
ui.open.*: the dialog lists native, searches "bus_end", opens `bus_endstation_big` through
LoadPageAsync + the window's open path; the window shows the read-only status and Save is
disabled; Meshes tab lists its meshes; the workshop source lists the cache's building entries
(count = 20 on this machine; assert >= 1 and that every entry's folder exists); the dirty check
fires when opening another building with unsaved edits.

## Context to read
web-tool-sources-map.md (all), server.py 22-205, app.js 1095-1198, GuiInjector\WorkshopCatalogue.cs
1-120, SteamInventory.cs 1-20, SteamDownloads.cs 125-135, InfrastructurePage.cs 90-184,
WorkshopPage.cs 70-180, Editor\Sources\BuildingStore.cs, GameRoot.cs, Editor\Formats\RenderConfig.cs,
Editor\Ui\EditorWindow.cs, App\Program.cs.

## Files and ownership
May create/change: Editor\Sources\*.cs, Editor\Ui\OpenBuildingDialog.cs, Editor\Ui\EditorWindow*.cs
(the open path and status), App\Program.cs (switches), Editor\Tests\SourceTests.cs, UiSmokeTests.cs,
README.md, status.md (phase 5 entry). Must not change: Document, Objects, Roads, Viewport,
Formats (except RenderConfig gaining `FromLines`), the read-only inputs, the launcher's cache file.

## Verification
- both builds; `--self-test` green; `--ui-smoke-test artifacts\ui` green (leave artifacts\ui in place; deletion is blocked in your sandbox and Fable moves it out)
- `dotnet run ... -- --native bus_endstation_big --screenshot artifacts\native.png` exits 0; report size and colours; leave the file in place
- no interactive windowed runs

## Budget and stop rules
Up to 300 turns. Never emit more than about 250 lines of code in one response (the 32,000
output-token cap discards the whole response): Write a file's first part, then append the rest
with Edit calls of at most ~200 lines each. Milestones: natural sort + editor/wip listing +
tests; native listing + Load(location) + read-only; workshop cache + config parser + fallback;
dialog + window + switches; smoke checks + docs.

## Required return
STATUS; changed paths; commands with exit status and salient output (counts per source on this
machine); decisions for Fable; resume checkpoint if unfinished.
