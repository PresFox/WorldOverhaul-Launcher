# Building Editor checkpoint

Goal and scope: native C# / .NET 8 / Avalonia replacement of the web tool `tools\nmf_viewer`,
built phase by phase per `C:\Users\PresFox\.claude\plans\i-want-you-to-atomic-moonbeam.md`
(7 phases). The user's standing instruction (2026-09-22): keep going as far as possible, DeepSeek
workers write all code through the fable-orchestrate skill, Fable plans, reviews and accepts; the
user is away and has allowed launching the program and GUI checks.
Spec / plan: the plan file above; briefs and reports under `docs\agent-work\phase-N\`.
Workspace and baseline: `WorldOverhaul\src\BuildingEditor` (no Git). Published exe:
`<game root>\WorldOverhaul\buildingEditor.exe` (single-file bundle, user decision: "just put it in
root, next to worldoverhaul.exe"); its log: `WorldOverhaul\logs\building_editor.log`.
Routing: `models=deepseek-flash[1m]` on the T1 runs, `deepseek-v4-pro` on every run from T2 on
(report lines of the worker script).

## Accepted work and fixed contracts
- T1 (formats, store, geometry, camera, self-tests, placeholder window, build.ps1): accepted
  2026-09-22 after one correction round. Worker session `0436ac24-f715-45be-bef2-c312d584de4b`
  (141 + 22 turns; in=101258/5899, out=138221/19874 tokens). Evidence: `--self-test` 12/12 from
  `dotnet run` and from the published exe (612 native NMF files parse), read-only inputs
  unchanged (2517 files compared), window screenshot of the placeholder.
- Contracts fixed by T1: `SceneModel`/`SceneMesh`/`SceneRange`, `NmfReader` (loader-faithful,
  no padding, tolerant vertex cap, flag 0x1 ignored), `MtlMaterials`, `DdsImage`, `RenderConfig`,
  `PathGuard`, `GameRoot`, `BuildingStore.Load/Summaries`, `Bounds3`/`Ray`/`Pick`/`Project`,
  `ViewportCamera` (drag down raises the camera, pan drags the world, WASD on the ground plane).
- T2 (GlBindings, GlProgram, ShaderDialect, Shaders, BuildingScene, BuildingViewport (+Render),
  ViewportOverlay, BuildingViewportHost, Ui\EditorWindow, App\ScreenshotMode, `--screenshot`,
  build.ps1 with Start-Process): accepted 2026-09-22. Worker session
  `7ceaa116-1fec-4572-8826-fde4b601db7c` on deepseek-v4-pro; first run aborted at 38 turns on the
  32,000 output-token cap (nothing written), resumed run 87 turns / 1366 s (in=96506+143740,
  out=131157+154619 tokens). Evidence: `build.ps1` green end to end (publish, 17/17 checks from
  the exe, `WorldOverhaul\logs\phase1.png` 1552x1242 with 75 distinct colours showing the
  textured fixture on the grid; log shows `GL ready: ANGLE ... OpenGL ES 3.0.0`, no GL error
  lines); read-only inputs unchanged. Fable fixed one word in build.ps1 (`$run` collided with the
  `-Run` switch; now `$selfTest`). Two findings carried into T3: the viewport marks every key
  handled, and `EditorWindow.Loaded` shadows Avalonia's member (rename to `BuildingShown`).

- T3 (window shell, EditorControls, headless UI smoke test `--ui-smoke-test`, status.md, README,
  the two T2 findings): accepted 2026-09-22 22:10. Worker session
  `5db56582-a96a-43f8-948a-1474697412dd` on deepseek-v4-pro, 174 turns / 2246 s (in=333250,
  out=257684 tokens). Evidence: read-only inputs unchanged (4,495 files, 0 changed, 0 new);
  `build.ps1` green end to end from the published exe (17/17 self-test, 6/6 `ui.*`, phase1.png
  1552x1242 / 75 colours, `GL ready: ANGLE ...`, no GL errors); the two T2 findings verified in
  the code (`BuildingViewport.OnKeyDown/OnKeyUp` mark only Shift and W A S D Q E handled;
  `EditorWindow.BuildingShown`). Fable's direct fixes after review: `UiSmokeTests.Capture` takes a
  throwaway frame after a resize (the 1500x950 capture used to show the previous 1100x700 layout,
  `CaptureRenderedFrame` returns the last compositor frame); a stale README sentence; the status
  entry's phase attribution of the mode radio. Documented deviation: `ui.open` asserts
  `!IsGlReady` + `IsWatchdogActive` instead of the banner text (DispatcherTimers never fire in the
  `SetupWithoutStarting` + `RunJobs` headless session). Phase 1 is closed.

- P2-T1 (document layer: BuildingText, IniModel port, BuildingDocument, BuildingSchema,
  DirectiveValues, EditHistory, Problems, AtomicFile, BuildingStore.TargetOf/Save, 11 suites):
  accepted 2026-09-22 22:58. Worker session `2a0680ec-e94e-42b2-8651-483e305cb942` on
  deepseek-v4-pro, 258 turns / 2472 s (in=352407, out=318087). Evidence: read-only inputs
  unchanged (4,495 rows, 0 missing, 0 changed; the 14 "new" files were the fixture folder the T1
  baseline never covered, now added); `--self-test` 28/28 from `dotnet run` (496 shipped files /
  24,175 directives rewrite byte-identically, 403 token defaults validate); the 34 cases of
  `ini_model.test.js` ported one for one. Fable's direct fixes after review: the schema JSONs are
  copies in `Editor\assets\building_editor\` embedded from there (the worker's sandbox blocked the
  copy, so it had embedded them from `tools\nmf_viewer`); `BuildingDocument.WithLines` gives a
  formerly-last line without an ending the dominant ending when lines follow it (appends used to
  glue to it); `DirectiveValues.FormatNumber` never returns "-0" (the JS oracle gives "0");
  `EditHistory` ends a coalescing run on Undo/Redo (a drag after an undo is its own step); three
  checks added; README intro. Contracts fixed by P2-T1: the `Document` namespace API as briefed
  plus `IniModel` (internal), `LineEdit`; `EditorMode` lives in BuildingSchema.cs.
- P2-T2 (editing UI: EditorSession, Outline with add picker, Inspector with InspectorField and
  block rows, Problems tab, editable Text tab with a 300 ms debounce, Undo/Redo/Save, dirty title,
  unsaved-changes dialog with the `ConfirmDiscard` seam, six `ui.edit.*` checks): accepted
  2026-09-22 23:45 after one correction round. Worker session
  `b43762d3-1b69-4b3e-bbc7-97e642b1a462` on deepseek-v4-pro: run 1 169 turns / 1830 s (in=233051,
  out=214208), correction round 59 turns / 646 s (in=90305, out=83258). The round fixed: the
  smoke test ran on the user's real fixture (now a throwaway game root under
  `%TEMP%\building-editor-ui\<guid>\media_soviet\workshop_wip\...`, deleted in a finally; the
  fixture's bytes were never altered, only its timestamp on 23:25, re-recorded in the baselines);
  the Text-tab timer (one timer, one stopping handler, CommitText no-op on equal text);
  Undo/Redo, Remove, required-Warning, duplicate-`$TYPE_` assertions; file-level problems at
  Line -1 and 1-based "L<n>" labels; a clean Save is refused with "Nothing to save.". Evidence:
  `build.ps1` green end to end from the published exe (28/28 self-test, 12/12 ui checks,
  screenshot 1552x1242 / 75 colours), read-only compare clean, no temp leftovers. Phase 2 is
  closed. Contracts fixed by P2-T2: `EditorSession` (Apply/Undo/Redo/Save/ReplaceText, Analyses,
  NodeNames, Selected, Changed), `EditorWindow(buildingFolder, gameRoot)` with `Session`,
  `AddableTokens()`, `AddDirective(token)`, `FlushTextDebounce()`, `ConfirmDiscard`, `IsClosed`;
  named controls OutlineSearch/OutlineList/AddButton/RemoveButton/InspectorScroll/Arg_<field>/
  Comment/AddBlockRow/ProblemsHeader/ProblemsList/TextBox/UndoButton/RedoButton/SaveButton/
  NativeMode/WorldMode. Known cosmetic: the five tab headers wrap onto two rows at 420 px and
  the smoke captures show the Meshes tab (both queued as the first items of the P3-T2 brief).
- P3-T1 (spatial objects as pure code: SpatialSpec, MarkerModel, ConnectionModel (+Placement),
  AssemblyModel, SnapRules, UndergroundMesh, BuildingStore.LoadUnderground/ImportModelFiles,
  BuildingSchema.SpatialOf, seven objects.* suites): accepted 2026-09-23 00:41. Worker session
  `bfef79db-2206-4449-b6b1-428928c25cf6` on deepseek-v4-pro, 300 turns (the cap) / 3176 s
  (in=808260, out=408711), complete at the cap. Evidence: read-only compare clean (0/0/0);
  `--self-test` 35/35 from `dotnet run` (all 60 static cases of markers.test.js ported, decomposed
  into 79 assertions; the brief's "61" counted the definition line; objects.shipped: 496 files,
  13,399 markers / 3,061 connections / 1,533 assemblies rewrite byte-identically); the lock file
  was rewritten by a restore with the same five packages. Worker decisions accepted:
  `BuildingSchema.SpatialOf(name)`; `LoadUnderground` returns `UndergroundModel?` (model, bounds,
  paths) with `out string? error`; `ImportModelFiles` returns the two destination paths; "Only one
  underground model is supported." keeps its full stop; no README section (Fable added the
  layout row). Fable's direct fix: `ImportModelFiles(..., bool overwrite = false)` refuses an
  existing destination ("already holds ...") and checks both files before copying either, so an
  import can never silently replace the building's own model (test added; the P3-T2 brief tells
  the UI to ask "Replace?" and retry with overwrite). Contracts fixed by P3-T1: the `Objects`
  namespace API as in its report (`Marker`, `Connection`, `Assembly` records; `Problem` kinds
  "spacing"/"crossing" at the directive line; `SpatialSpec.From` logs an unknown kind once to
  stderr).
- P3-T2 (overlay layers: `OverlayBatch`, `DrawOverlay`, `IViewportInputHandler`; `ToolState`
  (arm/place/select/drag/wheel lift/copies/delete, Escape/Delete/Enter/Ctrl+D); palettes as a
  `PaletteTabs` TabControl under a `ToolsRow`; Inspector Position card; the connection
  spacing/crossing analysis registered in `Session.Analyses`; underground view with import and a
  "Replace?" dialog; 25 + 12 icon PNGs as AvaloniaResources; six `ui.spatial.*` checks; the
  phase 2 polish): accepted 2026-09-23 02:39 after one resume round. Worker session
  `220a7eb0-e9e0-45cc-9d08-dce400e4964e` on deepseek-v4-pro: run 1 hit the 300-turn cap
  (301 turns / 4202 s, in=1550505, out=445053; milestones 1-5 done, unreported), resume 155
  turns / 2113 s (in=346511, out=218771). Evidence: read-only compare clean (4,509 rows,
  0/0/0), no temp leftovers; `build.ps1` green end to end from the published exe
  (94,271,930 bytes; 35/35 self-test, 18/18 ui checks with four captures in
  `WorldOverhaul\logs\ui-smoke`, screenshot 1552x1056 / 93 colours showing the road decal and
  the dead square; `GL ready: ANGLE ...`, no GL error lines). Worker decisions accepted: the
  underground load reads the live document (`session.Building with { IniText = ... }`),
  placement anchors asserted to 2 cm (screen-to-world round trip), `ui.spatial.save` re-saves
  the rewound fixture so later checks see no false conflict, the 350 px viewport floor is
  asserted on the default Connections tab (the Markers tab wraps to about 192 px at 1100x700).
  Fable's direct fixes: the Outline Remove button's Content is a TextBlock (a string went
  through AccessText and showed "$NAMESTR"); `ImportUndergroundAsync` keeps its pickers inside
  the try (an async void). Known limits carried forward: every drag step refreshes
  Outline/Inspector/Text; `DrawOverlay` uploads one dynamic VBO per primitive; a failed
  underground load with unchanged paths is not retried until the paths change. Contracts fixed
  by P3-T2: the `ToolState` public API as in its report (Markers/Connections/Assemblies,
  Selection, Tool, ArmedKey, ArmMarker/ArmConnection/ArmAssembly/Disarm, SelectByLine,
  DeleteSelected, DuplicateSelected(side), LiftSelected(direction),
  SetMarkerPoint/SetConnection/SetAssembly, CycleRailDirection, SetEndOfLine, UndergroundView,
  ConnectUnderground, SnapStep, SpacingByStyle, Changed), `IViewportInputHandler` +
  `ViewportPointerEvent`, `BuildingViewport` Overlay/UndergroundScene/ShowUnderground/
  InputHandler/PlanePoint/SurfacePoint/ToScreen/SceneBounds, `EditorWindow.ToolState`, named
  controls PaletteTabs, ToolsRow, PaletteConnections, PaletteAssemblies, PaletteMarkers, SnapBox,
  UndergroundToggle, ConnectUndergroundToggle, ImportUndergroundButton, RailDirectionButton,
  EndOfLineToggle, StatusUnderground. Phase 3 is closed.
- P4-T1 (pure roads and graph: `Editor\Roads\RoadModel.cs`, `GraphModel.cs`,
  `RoadsAnalysis.cs`; suites roads.parse/geometry/generate/cut/block/graph/problems porting
  all 74 `check(...)` assertions of routing_graph.test.js as 82 checks plus the D3
  byte-identical section 3 block): accepted 2026-09-23 04:30. Worker session
  `e367d7fa-97de-45c8-89b8-2006d8cf6a46` on deepseek-v4-pro: run 1 (02:41) died at turn 29 on
  the 32,000 output-token cap (1408 s, in=119347, out=173666); resume 1 (03:06, "write in
  parts") died the same way after 4 turns (1206 s, in=1038, out=128000): every failed response
  was one `thinking` block of ~110,000 characters, private reasoning that never reached a
  write. Facts established 03:30: DeepSeek's Anthropic endpoint ignores `budget_tokens`, a
  `MAX_THINKING_TOKENS=0` probe still produced a thinking block (thinking is the endpoint's
  default mode, no documented toggle), both models allow 384K output tokens; the worker script
  gained `-MaxOutputTokens` (CLAUDE_CODE_MAX_OUTPUT_TOKENS), `-MaxThinkingTokens` (ineffective
  here) and `-ApiTimeoutMs` (~100 tokens/s). Resume 2 (03:31, `-MaxOutputTokens 131072
  -ApiTimeoutMs 2400000`, brief `P4-T1-resume-2.md`: function-by-function literal port, an
  80-line first file, ≤120 lines per response, no whole-port deliberation) completed in 111
  turns / 3391 s (in=285719, out=287373; largest thinking block ~48,000 characters).
  Evidence: read-only compare clean (4,509 rows, 0/0/0); `--self-test` 42/42 from `dotnet run`
  (again after Fable's fix); the lock file was rewritten by a restore with the same packages.
  Worker decision accepted: JS `Math.round` is `Math.Floor(x + 0.5)` (.NET's
  `MidpointRounding.ToPositiveInfinity` is directed rounding; found through a failing geometry
  check). Fable's direct fix: `RoadsAnalysis.Problems` maps a graph-level finding without a
  line to -1 (the file-level convention the Problems tab shows as "file"), not 0. Contracts
  fixed by P4-T1: the `Roads` namespace API as in the brief (VehicleRoad/Binding/RoadLines
  records; RoadModel; GraphModel with ContextOf/Generate/Validate/GraphBlock/WriteGraph/InSync;
  `RoadsAnalysis.Problems(document, mode)` and `Commit(document)` → (Document, Changed)).
- P4-T2 (road tools in the viewport: `Editor\Ui\ToolState.Roads.cs` (RoadTool Select/Road/
  Curve, `SnapAt` junction 14 px → connection 14 px → bays 14 px → interior split 9 px → free
  with the 1.5 m reachability gate and occlusion, `SketchClick`, `CreateRoad` continuing from
  the end, `CommitRoads` through `RoadsAnalysis.Commit`, drags coalesced under
  `drag:road:<id>`, wheel lift with a 350 ms flush and the `FlushRoadCommit()` seam,
  `CommitRoadRow`/`FlipSelectedRoad`/`StraightenSelectedRoad`/`RemoveSelectedRoad`/
  `RegenerateGraph`, ribbons, lane edges with chevrons, node discs and rings, handles, sketch
  preview, snap ring, labels, HUD); `EditorWindow.Roads.cs` (the Roads tab: tool buttons
  RoadToolSelect/RoadToolRoad/RoadToolCurve, options row RoadsOptions, road cards in RoadsList,
  RoadsProblems, RoadsGenerated note + RoadsRewrite, RoadsCount, RoadsPanel; hidden text in
  Native mode); `ToolKind.PlaceRoad`, `RoadSelection(Road, Handle)`; `RoadsAnalysis.Problems`
  registered in `Session.Analyses`; eight `ui.roads.*` checks (tools, draw, curve, snap, edit,
  panel, remove, save), `TotalChecks` 26): accepted 2026-09-23 06:11. Worker session
  `ebdc4962-d4a1-4619-bac3-f78eacb07224` on deepseek-v4-pro, one run of 279 turns / 5185 s
  (in=697990, out=308881; no cap hit with `-MaxOutputTokens 131072 -ApiTimeoutMs 2400000`).
  Evidence: read-only compare clean (4,509 rows, 0/0/0), no temp leftovers; own runs 42/42
  and 26/26 from the Debug build; `build.ps1` green end to end from the published exe
  (94,472,634 bytes; 42/42 self-test, 26/26 ui checks, screenshot 1552x1056 / 93 colours);
  `--screenshot --building <road-fixture>` 1552x1056 / 100 colours showing the road ribbon,
  lanes and port discs. Worker findings acted on by Fable: (1) `GraphModel.AppendIndex` put the
  first road and the graph block right before the file's closing `end`, which in a file that
  closes a last `$TEXT_CAPTION` with that same `end` (the fixture and the shipped files) landed
  inside the caption's block ("must end with end", Save refused); the web tool has the same
  latent defect (its `appendIndex` comment claims the caption has no terminator, its schema says
  `end`). Fixed: when the last directive owns the file's `end`, insert before that directive;
  `roads.block` asserts the placement, the terminated caption and no errors; `ui.roads.save` no
  longer splices the fixture by hand and asserts Save is enabled after drawing. (2) The Roads
  tab's Select button armed `ToolKind.PlaceRoad` (a click started a sketch): `ArmRoadTool(Select)`
  now returns to `ToolKind.Select` and keeps the selection. (3) No drag check: `ui.roads.edit`
  now drags the end handle through the pointer path (+3 m, graph in sync after release). The
  worker's `UndoBaseline`/`UndoToBaseline` idiom (checks after `ui.edit.save` unwind only their
  own edits) accepted. Known limits: a drag of a road end is two undo steps (move, then the graph
  rewrite on release); the smoke test writes `road-fixture\` beside its output folder (so
  `WorldOverhaul\logs\road-fixture` under build.ps1). Artifacts moved to the scratchpad
  (`P4T2-artifacts\`). Phase 4 is closed.
- P5-T1 (building sources: `Editor\Sources\BuildingSources.cs` (`BuildingSource` enum,
  `BuildingLocation`/`BuildingPage` records, `NaturalComparer`/`NaturalKey` with `long` digit
  runs, `List`/`All`/`SourceHint`/`Invalidate`, 300 s cache for native/workshop keyed by
  mtimes), `WorkshopInventory.cs` (`ReadCache`, `IsInstalled`), `WorkshopConfig.cs`
  (`WorkshopConfigParser.Read/Parse`), `BuildingStore.Load(BuildingLocation)` /
  `LocationOf(folder, gameRoot)` / `LoadedBuilding.Location`+`Writable` / native MODEL against
  the media root / `Save` refusing read-only; `RenderConfigParser.FromLines`;
  `Ui\OpenBuildingDialog.cs` (`ShowAsync(owner)`, `LoadPageAsync(source, query, offset)`, named
  controls SourceEditor/SourceWip/SourceNative/SourceWorkshop/OpenSearch/OpenCount/OpenList/
  OpenPlaceholder/OpenShowMore/DialogOpen/DialogCancel); `EditorWindow(BuildingLocation,
  gameRoot, workshopCachePath)` with the folder constructor wrapping it, the `Open ▾` button
  (`OpenButton`), `OpenLocationAsync(location)` (dirty check through `ConfirmDiscard`), title
  `<name> — <source>`, status "read-only (native building)"; `App\Program.ResolveBuilding`
  with `--native <name>` and `--workshop-cache <file>`; six `sources.*` checks, four
  `ui.open.*` checks (dialog, native, workshop, dirty), `TotalChecks` 30): accepted 2026-09-23
  06:51. Worker session `d4a648ee-596c-4e4f-9a5f-4775b4cd6ea3` on deepseek-v4-pro, one run of
  185 turns / 2123 s (in=369245, out=178263). Evidence: read-only compare clean (4,509 rows,
  0/0/0; the launcher's cache file unchanged, 3,504 bytes of 2026-09-16), no temp leftovers
  (the worker's own smoke output sits in `%TEMP%\building-editor-smoke`); own runs 48/48 and
  30/30; `build.ps1` green end to end from the published exe (94,538,170 bytes; 48/48, 30/30,
  screenshot 1552x1056 / 93 colours); D2: `--native bus_endstation_big --screenshot` exits 0
  (1552x1056 / 123 colours, the textured station with its road decal, bays and markers);
  through the built library: workshop 20 entries from the cache (items 2238002203 ×1,
  2425431206 ×1, 2495773868 ×3, 2790417208 ×6, 3799259914 ×9) and the same 20 through the scan
  fallback with its hint, native 488 / 0 disabled, editor 8, WIP 2 (the fixture as "Two Floor
  Routing Test" and `_marker_test`). Worker decisions accepted: `sources.native` pins 488
  (this machine's count; update when the game changes); the dialog's buttons are exercised by
  review only; the label "Open ▾" (the long label clipped the tool bar at 1100 px). Fable's
  direct fixes: the dialog highlights the active source button and exposes `CurrentSource`;
  `WorkshopConfigParser` puts the position back when a bare `$OBJECT_BUILDING` is followed by
  the next key (it used to swallow that key). Known limit: a failed open leaves the previous
  session active under the new title (openable rows rarely fail). Phase 5 is closed.
- P6-T1 (the Building editor page in the launcher: `Editor\EditorEnvironment.cs` (record
  `EditorEnvironment(GameRoot, WorkshopItems = null, Log = null, WorkshopCachePath = null)`),
  `EditorWindow(EditorEnvironment, BuildingLocation initial)` + `Location` + `TryCloseAsync()`
  (the two older constructors wrap it), `BuildingSources(EditorEnvironment, workshopContentRoot)`
  (a non-null provider result replaces the cache read), `OpenBuildingDialog(EditorEnvironment)`;
  launcher: `Configuration.DefaultMenu` entry `building_editor` between workshop and settings
  (menu count 16), `LoadMenu` insert-when-missing, `Navigate` case, `BuildingEditorPage.cs`
  (partial `MainWindow`: description, `OpenBuildingEditor` button → the editor's Open dialog →
  `internal void OpenBuildingEditor(BuildingLocation)` which reuses/activates the one
  `EditorWindow` named `BuildingEditorWindow`, `EditorEnvironment()` from the game root, the
  live-or-cached inventory mapped to `WorkshopInventoryItem`, `log.Write` and the cache path),
  `Closing` guard (editor first, `TryCloseAsync`, confirmed flag, second `Close()` posted),
  `Closed` closes a still-open editor, `SelfTests.Run` calling `BuildingEditorTests.Run(gameRoot)`
  (NOTE when no game root), `RunUi` page loop + `BuildingEditorPageTests.RunUi`,
  `WorldOverhaul.Injector.csproj` ProjectReference, `installer\build-installer.ps1` required +
  signing arrays, `release\guiinjector\navigation.ini` `$PAGE building_editor|root|Building
  editor|`, docs): accepted 2026-09-23 07:33. Worker session
  `f73d3025-5782-4ebe-b50a-55481b148776` on deepseek-v4-pro, one run of 143 turns / 1223 s
  (in=343926, out=87588). Evidence: P6 compare 6,617 rows with exactly the two expected changes
  (`release\guiinjector\navigation.ini` 706→751, `WorldOverhaul\status.md` one bullet; the
  worker's edit had rewritten that file with LF endings, the first 1,390 of its 1,641 lines
  verified identical from the worker transcript, Fable restored CRLF); editor `build.ps1` green
  (94,541,754 bytes, 48/48, 30/30, 93 colours); launcher `build.ps1` Debug green with the
  published `--self-test` (editor 48/48 + 13 checks) and `include\WorldOverhaul.BuildingEditor.dll`
  in the publish tree; published `--ui-smoke-test` green against the dev root (older
  navigation.ini, entry inserted) and a temp root with the shipped navigation.ini (both
  `building_editor.png` show Workshop / Building editor / Settings); provider probe through the
  built library: 15 launcher items → 20 workshop entries with the launcher-list hint, one item →
  6, empty → 0, null → cache 20; `build.ps1 -Deploy` done 07:32 (backup of the previous
  `worldOverhaul.exe`, `include\` and `bin\workshopManager.dll` in the scratchpad's
  `P6T1-launcher-backup\`), deployed `--self-test` green. Fable's direct fixes: the second
  `Close()` posted via the dispatcher (a clean editor closes synchronously, so the worker's code
  re-entered `Close()` inside `Closing`); window `Name`, `Closed` tracking of the field and the
  last opened building; `EditorEnvironment` defaults; the editor's `packages.lock.json`
  restored to keep its `net8.0/win-x64` section; the page test extended (name, cleared field,
  launcher close with a clean editor). Worker decisions accepted: editor-first close order;
  the confirmed flag reset only on a fresh window; the report was written to
  `GuiInjector\P6-T1-report.md` (moved to `docs\agent-work\phase-6\`). Litter moved out:
  `GuiInjector\artifacts\` (1,211 files) → scratchpad `P6T1-artifacts\`. Known limits: the
  dirty-editor launcher close is reviewed, not driven headlessly; `EditorLog.Sink` stays on the
  launcher log; busy launcher still asks the editor first.
- P6-T2 (retire the web tool: `tools\building_schema\` (generate_token_schema.py,
  generate_requirements.py with `GAME = HERE.parents[1]`, `STEAM = GAME.parents[1]`, the four
  research inputs under `research\`, the regenerated JSONs, `compare_embedded.py` which exits 1
  while the editor's embedded copies are stale, a 12-line README), `VEHICLE_GRAPH_FORMAT.md` in
  the BuildingEditor root, the OBJ + official-NMF sample pairs in
  `Editor\Tests\fixtures\samples\samples` and `samples_material` (read from the game root at run
  time, nothing added to the csproj), `Fixtures.SamplesRoot/Samples/SamplesMaterial/
  SamplesDirectory` (SKIP with a note when the source tree is absent: 47/48 + 1 skipped on a
  release machine), the re-embedded JSONs, csproj comment, README "Retired web tool" section,
  `verify_samples.py` `SAMPLE_DIRS` and the `obj_to_nmf.py` docstring in
  `WorldOverhaul\assets\two_floor_test\tools`, two provenance comments in `NmfReader.cs` and
  `RoadTests.cs`): accepted 2026-09-23 07:56. Worker session
  `b1b9f00f-9102-4969-9bdd-70a54f3e990d` on deepseek-flash, one run of 150 turns / 533 s
  (in=110625, out=64891). Evidence: P6 compare with only the expected changes (the two python
  tools, one refreshed `__pycache__`, the P6-T1 files, the deployed exe); `tools\nmf_viewer`
  untouched by the worker (106 files); Fable's own generator runs + `compare_embedded.py`:
  both JSONs identical to the embedded copies; editor `build.ps1` green from the published exe
  after the retirement (94,541,754 bytes 07:55; 48/48 with `nmf.samples` parsing 12 sample NMFs,
  10 against their OBJ twins, from the new fixture path; 30/30; screenshot 93 colours); the
  D3 grep over the game root finds `nmf_viewer` only in the retirement notes (README, status,
  VEHICLE_GRAPH_FORMAT, the two python tools), the two launch configs and the historical docs.
  Decisions: the regenerated JSONs are accepted (the only content drift is four `usage` counts
  one building smaller than on 2026-09-18 plus the `generated` date and the two research paths;
  the deployed launcher still carries the 2026-09-18 copy until the phase 7 rebuild); the two
  reworded comments accepted; the 13 sample DDS textures (10 MB, read by no check) moved out of
  the fixtures to the scratchpad's `P6T2-artifacts\samples_material-textures` (the originals
  stay in the retired folder); Fable moved `tools\nmf_viewer` to `tools\_retired\nmf_viewer`
  (Move-Item, 106 files, 07:53) and repointed the two `.claude\launch.json` preview entries at
  it; the user's `.vscode\launch.json` "Building Editor (viewer server)" entry still names the
  old path (left alone, user's file). Root-cause fix by Fable: the Editor csproj sets
  `<RuntimeIdentifiers>win-x64</RuntimeIdentifiers>` so a RID-less `dotnet run`/`build` no
  longer drops the `net8.0/win-x64` target from `Editor\packages.lock.json` (verified: RID-less
  restore keeps the 1,501-byte lock; the win-x64 publish keeps it too). Phase 6 is closed.
- P7-T1 (OBJ import by conversion: `Editor\Formats\Convert\ObjReader.cs` (`ObjModel`,
  `ObjMesh`, `Vector3d`, a line-for-line port of `parse_obj`), `NmfWriter.cs` (`Write(ObjModel)`
  and `Write(SceneModel)`, refuses > 65,536 corners and odd triangle counts), `DdsWriter.cs`
  (DXT1/DXT5 with a full mip chain, the Python header), `MtlWriter.cs`, `ModelConverter.cs`
  (`ConvertObj`, `SingleConvertibleModel`, `RewriteRenderConfig`, `RenderConfigTemplate`);
  `BuildingSources.FolderLocation` and `BuildingStore.LocationOf/LoadCore` convert-on-open;
  `EditorWindow.ImportModel` with the `PickModelFile` seam and `ImportModelButton` in the tools
  row; `App\Program.cs --convert <obj> <folder>`; `Editor\Tests\ConvertTests.cs` (`convert.obj`,
  `convert.writer`, `convert.python-identity` over 12 `.py.nmf` references generated once by
  `fixtures\samples\python\_gen_refs.py`, `convert.official-tolerance`, `convert.launcher` with a
  private port of `NmfDimensions.Parse`), `ConvertAssetTests.cs` (`convert.dds`, `convert.mtl`,
  `convert.renderconfig`, `convert.flow`), `ui.import.obj`, `TotalChecks` 31, self-test 57):
  accepted 2026-09-23 09:20. Worker session `ec9791d0-a9ce-4519-aa84-1f778dd4b7b4` on
  deepseek-v4-pro, one run of 259 turns / 4172 s (in=466346, out=230983). Evidence: P7 compare
  clean (the six "new" files are pre-existing `__pycache__` entries the baseline skipped), the
  fixture's `building.ini` hash unchanged, `tools\_retired` untouched; Fable's `build.ps1` green
  from the published exe (94,617,530 bytes; 57/57, 31/31, 93 colours); `--convert` of the asset
  OBJ byte-identical to the reference and to the deployed fixture NMF (SHA-256 50e41c1b…c9a65c);
  convert-on-open of a `workshop_wip` folder with only `building.ini` + OBJ/MTL renders through
  `--screenshot` and leaves the Wavefront MTL intact. Fable's direct fixes: the DXT1
  endpoint-swap index inversion (MAE 67/255 on such blocks; a swap-path check added); the game
  material named `<stem>.nmf.mtl` (`GameMaterialName`) so it never replaces Blender's `<stem>.mtl`;
  `FindTexture` (relative / absolute / by file name beside the OBJ) instead of `PathGuard` on the
  read side; a DDS already in the folder referenced in place; `$TEXTURE_MTL` for folders outside
  media_soviet (`TextureReference`, `MtlWriter` `BesideMtl`); a default material for an OBJ
  without `usemtl`. Worker decisions accepted: the plaza pair stays known-stale; DDS compared by
  MAE; the Import button in the tools row. Fable also exported the D3 fixture for P7-T2:
  `Editor\Tests\fixtures\two_floor_test_src.glb` (28,544 bytes) from the user's `.blend` in a
  headless Blender 5.2 run (the `.blend` untouched; the same run's OBJ export equals the fixture
  OBJ line for line). Known limits: Blender's OBJ export carries no `map_Kd` unless an image
  texture is assigned; `--convert` has no image decoder (blankdiffuse + warning).
- P7-T2 (glTF/GLB import: `Editor\Formats\Convert\GltfReader.cs` (`Read(path, out warnings, out
  materials, decodeBytes, decodeImage)` → `ObjModel` through SharpGLTF.Core 1.0.7, the project's
  only new package: one mesh per node primitive, world transforms baked, node → mesh → `Node{i}`
  naming with `_2`/`_3`, strips/fans expanded, points/lines skipped, base-colour textures through
  the seams else the factor), `ModelConverter.Convert` dispatching by extension, `ConvertGltf`
  (per material `<stem>_<material>.dds`, `SolidColour` for a factor without a texture,
  `ResizeToPowerOfTwo` internal), `.gltf`/`.glb` in `IsConvertible` / `SingleConvertibleModel` /
  `PickModelPathAsync` / `--convert`, `EditorWindow.DecodeBytes`; `Editor\Tests\ConvertTests.Gltf.cs`
  (`convert.gltf` on synthetic GLBs built with SharpGLTF's toolkit, `convert.gltf-vs-obj` on the
  fixture GLB matched by name); both lock files carry SharpGLTF.Core; README and status):
  accepted 2026-09-23 10:27. Worker session `eec0b863-d2b7-4088-937a-29a6ee2f9af1` on
  deepseek-v4-pro, one run of 175 turns / 3112 s (in=256481, out=155915). Evidence: P7 compare
  clean (only `buildingEditor.exe` changed; the six "new" files are the pre-existing `__pycache__`
  entries), the fixture's `building.ini` hash unchanged, `tools\_retired` untouched; locked
  restores of both projects succeed; Fable's `build.ps1` green from the published exe (95,241,235
  bytes; 59/59 incl. `convert.gltf` and `convert.gltf-vs-obj`, `convert.python-identity` still
  12/12; 31/31; 93 colours); `--convert` of `Editor\Tests\fixtures\two_floor_test_src.glb` gives
  the same four mesh names, vertex/triangle counts (24/12, 48/24, 72/36, 576/288) and bounds
  (difference 0) as the accepted OBJ conversion, every sampled vertex coinciding; convert-on-open
  of a `workshop_wip` folder holding only `building.ini` + the GLB writes the identical NMF and
  renders through `--screenshot`; a GLB with an embedded 16x16 PNG (built with SharpGLTF from
  PowerShell, red/blue halves) converts on open through the editor's real Avalonia decode into a
  16x16 DXT1 whose pixels read back (222,28,33) / (33,28,222). Fable's direct fixes: convert-on-open
  still called `ConvertObj` on the lone model (a GLB folder failed with "contains no faces"):
  `BuildingStore.Load/LoadCore` gained the `decodeBytes` seam and call `Convert`; a mirroring
  node transform (negative determinant) now flips the triangle winding and baked normals are
  re-normalised (a stretched node); the solid-colour DDS stores the linear factor sRGB-encoded;
  the per-material DDS name goes through `SafeFileStem`; `DecodeTexture` prefers the bytes
  SharpGLTF already holds over the source path. Worker decisions accepted: name-matched
  comparison in `convert.gltf-vs-obj`; `--convert` passes no decoders (factor fallback with a
  warning); SharpGLTF.Core 1.0.7. Litter moved to the scratchpad (`P7T2-artifacts-apiprobe`);
  the worker's `%TEMP%\be-publish-check` publish output is harmless. Phase 7 close (10:24-10:27):
  the launcher's `build.ps1 -Deploy` (Debug) rebuilt and redeployed `worldOverhaul.exe`
  (10:24:42) with `include\WorldOverhaul.BuildingEditor.dll` and `include\SharpGLTF.Core.dll`;
  the launcher's `packages.lock.json` gained only the transitive SharpGLTF.Core entry; the
  installer's `$required` list names `include/SharpGLTF.Core.dll` (unsigned third-party, like the
  Avalonia assemblies); the deployed launcher's `--self-test` (59/59 editor checks inside) and
  `--ui-smoke-test` (Building editor page PASS) exit 0; the previous launcher files are in the
  scratchpad's `P7-launcher-backup\` (220 files). Known limits: `--convert` decodes no images
  (a textured glTF gets the factor colour there); a glTF without normals writes zero normals like
  an OBJ without `vn`; the fixture GLB carries no texture (the Blender material has no image), so
  the embedded-texture path is proven by the synthetic GLB only; no in-game placement of a
  converted building yet (only after asking the user). Phase 7 is closed; all seven phases done.

## Active or unfinished work
- None. The plan's seven phases are accepted. Open follow-ups for the user: an in-game placement
  of a converted building (asks first); the fixture `_marker_test` folder removal (user's call);
  the user's `.vscode\launch.json` still names `tools\nmf_viewer`.
- Compares for phase 7 use the scratchpad's `P7-baseline.csv` (6,755
  rows taken before the P7-T1 dispatch, `__pycache__` folders excluded on both sides: `tools\_retired`,
  `tools\building_schema`, `WorldOverhaul\assets`, GuiInjector sources, media_soviet buildings /
  paths / buildings_types / workshop_wip / buildingeditor, `WorldOverhaul\release` without
  `.publisher`, the WorldOverhaul root files) with `-Exclude` BuildingEditor, logs, GuiInjector
  bin/obj/artifacts/test-work, `release\.publisher`; the fixture's `building.ini` hash is in
  `P7-fixture-ini.sha256` and `tools\_retired` must stay untouched.
- Phase 4: rules map `docs\agent-work\phase-4\web-tool-roads-map.md`; briefs
  `P4-T1-roads-and-graph.md` and `P4-T2-road-tools.md`. Both accepted.
- Phase 5: sources map `docs\agent-work\phase-5\web-tool-sources-map.md`; brief
  `P5-T1-building-sources.md`. Accepted.
- Phase 6: map `docs\agent-work\phase-6\launcher-integration-map.md`; briefs
  `P6-T1-launcher-page.md` (ProjectReference, EditorEnvironment, menu entry for everyone, page,
  separate resizable window, closing guard, launcher self-tests, installer lists, docs; worker
  working directory = GuiInjector) and `P6-T2-retire-web-tool.md` (generators to
  `tools\building_schema`, VEHICLE_GRAPH_FORMAT.md and the sample pairs into the editor;
  deepseek-flash). Decision: the web tool folder is moved by Fable to `tools\_retired\nmf_viewer`
  after the parity check, never deleted (no Git here). Launchers `P6T1-launch.ps1`,
  `P6T2-launch.ps1`. Phase 6 compares use the scratchpad's `P6-baseline.csv` (7,273 rows:
  the T1 rows plus `WorldOverhaul\release` without `.publisher`, which is partly access-denied,
  plus the `WorldOverhaul` root files without the rebuilt `buildingEditor.exe`); run the compare
  before the launcher's `build.ps1 -Deploy`, which rewrites `release\guiinjector`.
- Phase 7: map `docs\agent-work\phase-7\pipeline-map.md` (measured 2026-09-22: the Python
  writer `obj_to_nmf.py` is NOT byte-identical to the official converter; `verify_samples.py`
  reports a tolerant MATCH; so the acceptance rule is C# == Python bytes, official samples under
  the tolerance rules, all maths in double). Briefs `P7-T1-nmf-writer-and-obj.md` (ObjReader,
  NmfWriter, DdsWriter DXT1/DXT5 with the 0xA1007/0x401008 header, MtlWriter, ModelConverter,
  open flow, `--convert`) and `P7-T2-gltf.md` (SharpGLTF, the project's only new package; the
  fixture GLB check is SKIPPED when Fable has not exported one). Dispatch after P6-T2.
- Launchers ready in the scratchpad: `P2T1-launch.ps1`, `P2T2-launch.ps1`, `P3T1-launch.ps1`,
  `P3T2-launch.ps1`, `P3T2r1-launch.ps1`, `P4T1-launch.ps1`, `P4T2-launch.ps1`, `P5T1-launch.ps1`, `P6T1-launch.ps1`,
  `P6T2-launch.ps1`, `P7T1-launch.ps1`, `P7T2-launch.ps1`; baseline compare
  `compare-baseline.ps1` against `T1-baseline.csv` (4,496 rows incl. buildings_types,
  buildingeditor, paths).

## Verification and blockers
- Green: all seven phases: the editor's `build.ps1` end to end on 2026-09-23 10:21 (publish
  95,241,235-byte single file, 59/59 self-test incl. the eleven `convert.*` suites, 31/31 headless
  UI checks incl. `ui.import.obj`, GL screenshot 93 colours); `--convert` of the fixture OBJ
  byte-identical to `two_floor_test.nmf`, `--convert` of the fixture GLB matching it in names,
  counts and bounds; the launcher's `build.ps1 -Deploy` (Debug) on 10:24 (the dev launcher in
  `WorldOverhaul\` is that build, `worldOverhaul.exe` 10:24:42, with SharpGLTF.Core in
  `include\`), its deployed `--self-test` and `--ui-smoke-test` exit 0.
- Not verified: an in-game placement of a converted building (only after asking the user).
- Found by the user after the phase 7 close (2026-09-23): the camera did nothing in the real
  window. Cause: `OpenGlControlBase` has no draw list of its own, so `BuildingViewport` was not
  hit-testable and no pointer event (or the focus the keys need) ever reached it; every headless
  check raised events on the control directly, which skips hit-testing. Fix: a transparent
  `Render` fill in `BuildingViewport` (redrawn on resize); `ui.viewport.input` now drives the
  wheel, a right drag, a middle drag and a focusing click through `HeadlessWindowExtensions` (it
  failed before the fix, 31/32, and passes after, 32/32). Also `ViewportCamera.AllowBelowGround`,
  set by `ShowUnderground`, lets the camera dive under the building in the underground view.
  Rule for future UI checks: drive the window's input pipeline for anything that claims a control
  receives input; raising events on the control proves only the handler.
- Second user round (2026-09-23, after "camera works now"): the right button (or left + Alt) now
  orbits and the middle button pans; a textured grass plane (`media_soviet\tiles_normal\grass2.dds`,
  8,000 m, 12 m tiles, polygon offset behind the slab and grid) sits under every building; in the
  underground view it is drawn after the model at 45 % alpha without depth writes, so the soil is
  see-through (`uAlpha` in the mesh shader, `BuildingViewport.GroundTexture`,
  `EditorWindow.LoadGroundTextureAsync`, `EditorWindow.ShowUndergroundView`, `--screenshot
  --underground`). Evidence from the Debug build (12:50): 59/59, 32/32 with the swapped
  `ui.viewport.input`, `--screenshot` of the fixture on the grass (819 colours), `--screenshot
  --underground` of a WIP copy of the fixture with a 20x20x8 m box buried at -10..-2 m showing the
  box through the soil (742 colours); the copy was moved to the scratchpad
  (`ground-test-fixture\`). The launcher's `build.ps1 -Deploy` (Debug) redeployed
  `worldOverhaul.exe` and `include\WorldOverhaul.BuildingEditor.dll` at 12:55 with the deployed
  `--self-test` green (the standalone exe does not lock those files). The single-file publish of
  `buildingEditor.exe` had to wait for the user's running instance of the 12:32 build (the
  published exe is locked while it runs); the user then allowed Fable to close the app itself
  before builds ("You can close the app yourself when building", 13:10), and the editor's
  `build.ps1` went green from the published exe at 13:14 (95,248,403 bytes; 59/59, 32/32,
  screenshot 819 colours with the grass).
- Third user round (2026-09-23, two annotated screenshots): the Wire / Grid / Labels toggles and
  the Cut slider moved from the tool bar into small controls floating over the top-left corner
  of the 3D view (`EditorWindow.BuildViewStrip`, placed by `BuildingViewportHost.SetControls`
  between the label overlay and the banner, named `ViewStrip`; no background of their own so
  clicks beside them reach the viewport; 60 % of the view's height, clamped 180..560 px): the
  vertical Cut slider with ∞ at the top and its readout under it, then the compact toggles. A
  first version as a strip docked beside the viewport (published 13:32, launcher 13:33) was
  rejected by the user ("inside the viewer, with a transparent background, and smaller"). The
  tools row lost Connect underground, Import underground model…, Import model…, Rail: Direction
  and End of line ("Those strokes mean, remove those controls"); Snap and the Underground toggle
  stay. `ImportModel` and `ImportUndergroundAsync` remain as internal actions without a control
  (`ui.import.obj` calls the former directly); rail direction, end-of-line and
  connect-underground have no UI entry point (the `ToolState` API stays). `ui.toggles` asserts
  the vertical slider, the transparent panel and its placement inside the viewport, `ui.layout`
  its bounds and clipping at both window sizes. Evidence: 59/59 and 32/32 from the Debug build
  (captures in the scratchpad's `overlay-ui\`, plus `real-window.png` of the live window with the
  controls over the grass, taken with `capture-window.ps1`) and again from the published exe
  (`build.ps1` green 13:45, GL screenshot 1552x1083 / 848 colours); the launcher redeployed 13:45
  (`build.ps1 -Deploy`, editor 59/59 inside). Fable closed the user's clean editor windows itself
  before each publish (CloseMainWindow; they exited within the wait), as the user allowed at 13:10.
- Fourth user round (2026-09-23, third sketch plus "Rename wire to wireframe and make sure it
  actually functions as such"): a second floating row along the top edge of the view
  (`EditorWindow.BuildViewTopRow`, `ViewTopRow`, right-aligned, transparent): a Snap checkbox
  with a step dropdown (`SnapSteps` 0.25 / 0.5 / 1 m, default 0.5 m; unchecked = step 0;
  `SnapStepSetting` also seeds each new `ToolState`), the Underground toggle and the Wireframe
  toggle (renamed from Wire, `WireToggle` name kept). The palette strip's tools row is gone
  (`BuildPaletteStrip` returns the tabs). `DrawMeshes` draws edge lines only in wireframe mode
  (the solids used to be drawn under the edges, so the toggle never looked like a wireframe);
  `--screenshot --wireframe` and `EditorWindow.ShowWireframe(bool)` added; the host's slot is
  `BuildingViewportHost.AddControls(panel, fitHeight)` (renamed from the hour-old `SetControls`).
  `ui.toggles` asserts the row's placement and label and the snap semantics through
  `window.ToolState.SnapStep`; `ui.layout` the row's bounds. Evidence: 59/59, 32/32, the
  wireframe screenshot (scratchpad `toprow-ui\wireframe.png`, 787 colours, the fixture as dark
  lines over the grass and grid), `build.ps1` green from the published exe 13:54 (95,253,011
  bytes; 837 colours), launcher redeployed 13:54 (`build.ps1 -Deploy`, editor 59/59 inside); the
  published `buildingEditor.exe` was launched for the user at the end ("Launch the program when
  done").
- Fifth user round (2026-09-23, "the slider has to be much smaller and give it a transparent
  black background; the buttons in the top right are completely unreadable"), the first round
  built by a DeepSeek worker since the user asked for the fable-orchestrate loop for everything
  (UI-R5, session fc13654d-36bc-4bfb-ae92-ebe51d228db0, models=deepseek-v4-pro, 92 turns, 1678 s,
  in=115922 out=94746): `Editor\Ui\OverlayTheme.cs` (new) shadows the Fluent state-brush keys in
  each card's `Resources`; `ViewStrip` and `ViewTopRow` are translucent black `Border` cards
  (`#A0000000`); `ControlsHeightShare` 0.32, clamp 150..320. Fable's review: the diff against
  `UI5-baseline.csv` held the five expected files plus the new theme file; build 0 warnings,
  59/59, 32/32 rerun; smoke captures and a live capture (`ui5-review\live.png`) read well.
  Accepted; `build.ps1` green from the published exe 14:35 (95,519,763 bytes; 837 colours);
  launcher redeployed 14:36; the published editor launched for the user.
- Sixth user round (2026-09-23, remove the tool bar's name / Open / Reload / Fit and the palette
  tabs, a bigger padded title, image buttons for Mesh / Building / Connections / Assembly /
  Routing, then Construction and Menu, smaller Undo / Redo): the nine PNGs were made with OpenArt
  (GPT Image 2.5 Sunburst; sheet 1 text-to-image, sheets 2 and 3 image-to-image on sheet 1; sheet
  2 discarded for wider buttons; 3 x 210 credits) and cropped with `tools\topbar_icons\crop_buttons.py`
  into `Editor\assets\icons\topbar\`. Fable's decision: the WorldOverhaul / Native radios move
  into the Menu flyout (with a `StatusMode` status cell) so the bar fits the 1100 px minimum
  width. Brief `docs\agent-work\ui-rounds\UI-R6-topbar-modes.md`; worker dispatched 14:37
  (`UI6-launch.ps1`, 200 turns, baseline `UI6-baseline.csv` 249 rows). Accepted 15:05 (session
  f3416d42-4c61-4162-bba3-dcdddb8adf98, models=deepseek-v4-pro, 88 turns, 1373 s, in=182794
  out=87754): the diff held the expected files plus `WorkspaceMode.cs` and `ImageButtons.cs`;
  build 0 warnings, 59/59, 34/34 rerun; captures reviewed. The worker used `KeyPressQwerty`
  because the brief's `KeyPress` overload is obsolete (accepted).
- Seventh user round (2026-09-23: the Snap checkbox's box cut off, the Underground toggle greyed
  out without an underground model, F1 grid / snap cycle, F3 underground): brief
  `docs\agent-work\ui-rounds\UI-R7-snap-underground.md`, worker dispatched 15:06
  (`UI7-launch.ps1`, 80 turns, baseline `UI7-baseline.csv`). Accepted 15:18 (session
  d0b43bb7-8311-488f-8a1f-587888fa9fcd, models=deepseek-v4-pro, 47 turns, 750 s, in=123000
  out=49539): the diff held the five owned files; build 0 warnings, 59/59, 35/35 rerun; the
  zoomed live capture shows the whole checkbox box and an enabled Underground toggle. UI-R6 +
  UI-R7 published 15:19 (`build.ps1` green from the published exe, 95,543,315 bytes; launcher
  redeployed 15:19); the published editor launched for the user.
- Eighth user round, queued behind UI-R7 ("Start already on the mesh controls. Add ability to
  click the model, displaying sizes along all three axis and give the ability to rotate the
  model and to scale the model"): brief `docs\agent-work\ui-rounds\UI-R8-mesh-controls.md`
  (pure `SceneTransform` + `WriteBlocker`, `ToolState.MeshMode` / `MeshHighlight`, the Mesh card
  with sizes and rotate / scale / fit-size / reset, transforms in memory about the origin, Save
  writes the NMF beside a `.nmf.bak`, four self-tests and two smoke checks); launcher
  `UI8-launch.ps1` (220 turns). Fable's decisions: whole-model transforms only, building.ini
  objects are not moved, no undo history for the model (Reset instead). The user overruled the
  first draft's "only `fromObj` models with one material per mesh" limit ("everything should be
  converted to nmf when it is opened and kept as nmf in the editor. So the scaling / rotation
  controls should work on any model"): the brief now grows `NmfWriter.Write(SceneModel)` to keep
  every material range and to accept odd triangle counts, always in the `fromObj` layout, so
  every loaded model can be transformed and written back; the launcher's `NmfDimensions` 4-byte
  alignment for `fromObj` files (wrong for odd counts) gets its own launcher round afterwards.
  Accepted 16:36 (session ef3debf1-c683-4481-8b41-63c5b4de2ed1, models=deepseek-v4-pro, 170
  turns, 3559 s, in=489176 out=215707): the diff held the owned files plus `ConvertTests.cs`
  (the odd-count refusal test removed, consistent with the brief; the 65537-vertex rejection
  stays); Fable's rerun build 0 warnings, 63/63, 37/37 (`scratchpad\ui8-review-verify.txt`);
  live captures of the Debug exe (`scratchpad\ui8-live-1..6.png`): a click on the upper slab
  selects it through the pick path (status "upper_slab: triangle 0 at …", highlight box with
  the three axis labels, card X 36.00 / Y 0.40 / Z 34.30 m, list row selected), Rotate + about
  Y swaps the model's X/Z extents to 44.80 / 36.00 m, dirties the title and enables Save, Reset
  model restores and cleans the title; Save was never pressed. Not published: SOVIET64 was
  running (publish guard), so the publish waits for the game to close (Next actions 3).
  Worker-listed risks accepted as designed: transforms compound per click (each rebuilds the
  current model), `.nmf.bak` keeps the latest backup only, B3DMH sources are re-serialised in
  the fromObj layout. Noticed and handed to UI-R9: the status bar's pick coordinates format with
  the current culture ("2,01").
- Ninth to eleventh user rounds (15:25-15:50, briefs written while UI-R8 runs, dispatched in
  order after it): the user's messages "Snapping is not aligned correctly", "Move the routing
  button to the end of the row", "Add an Effects button (it's for lights and particles and such;
  the menu is for adding light, but also for adding things like smoke; and sounds)", "Add an edit
  ini button", "Remove those tab controls", "For the 'Menu' button, open a new window on top with
  the usual controls: Create new building, open saved building, Open native building, Open
  workshop building, Save building, Save building as, Upload to workshop, Quit" and "Also fix
  the labels button, right now I have to click in the window before the labels appear /
  disappear" (the Labels toggle only sets `Overlay.ShowLabels`; `Overlay.Update` runs after a
  rendered frame, so nothing moves until a redraw). Then, 15:55, the user pulled the scope back:
  "don't go too fast and populate the menus already, just make them": the buttons and the Menu
  window are built now, the behaviour behind the new entries and any Effects content wait.
  - `UI-R9-panels-by-mode.md` (launcher `UI9-launch.ps1`, 220 turns), the round to dispatch:
    Snap checkbox centred through the Fluent template's box grid, Labels toggle synchronous and
    hiding world labels too, `WorkspaceMode.Effects` / `EditIni` with the bar order Mesh,
    Building, Connections, Assembly, Construction, Effects, EditIni, Routing (MinWidth stays
    1100, the title trims first), `SidePanel` as a Grid with `PanelHost` (BuildingPanel = an
    empty ModeCardHost + Outline over Inspector; MeshesPanel; TextPanel; RoadsPanel) and a
    `ProblemsDock` in every mode, Effects showing the BuildingPanel scrolled to visualization,
    and the `MenuWindow` shell replacing the flyout: Create new building / Save building as /
    Upload to workshop present but disabled ("Not available yet"), the three Open entries on the
    existing dialog with an `initialSource`, Save, the mode radios, Reload, Fit view, Quit;
    `SelectTab` gone from the tests, `ui.menu` rewritten, TotalChecks unchanged. Added at
    16:05 on the user's request: an `EffectsToggle` under Labels in the view strip, on by
    default, bound to `ToolState.ShowEffects` (particle-style markers hidden when off; the
    switch for the later particle preview and lights).
  - `research-particles.md`: the user asked to "research the game's different particles for
    buildings and see or we can create something that looks like them inside the editor". The
    game's definitions are `media_soviet\particleeffect\particleeffects.ini` (effect recipes:
    spawn interval, emitter) and `particlesystems.ini` (appearance: texture atlas, colours,
    sizes, lifetime, gravity), textures `factory_black/gray/white.dds` (4-frame atlases) and
    `mudwater.dds` (fountains); the shader is a D3D11 billboard effect with alpha blending and
    no depth writes. Fifteen effects are used by buildings (residential_heating and the nine
    factory_* smokes, fountain1-3, discharge; one typo name). Verdict: an imitation is
    feasible in one worker round (pure definition parser + deterministic simulation + a GL
    billboard pass + a 33 ms timer gated by the Effects toggle); the decompiled parameter
    semantics (units of gravity / spawn power, interpolation modes, the two `$PARTICLE`
    modifiers) were being read by an Opus subagent when this line was written. The user then
    ruled (16:20): not a perfect copy, "more of an example"; ignore discharge, the reactor and
    snow-removal tokens and the typo; "build a very simple particle engine to mimic the
    others" -> brief `UI-R12-particle-preview.md` (a look table in code for the ten smokes and
    three fountains, a seeded simulation, the game's four textures with a generated fallback,
    one billboard pass, a 33 ms timer gated by the Effects toggle), queued after UI-R9.
  - `PARKED-effects-content.md`: the Effects palette, the Sounds card and the picker ranking cut
    from UI-R9, with the schema facts (sfx enum 137 names, particle enum 15, the spatial
    visualization tokens). Not dispatched.
  - `UI-R10-lights.md` (PARKED; launcher `UI10-launch.ps1`, 260 turns, `-AddDir media_soviet\buildings`
    read-only): lights are `LIGHT x y z radius`, `LIGHT_RGB x y z radius r g b` and
    `LIGHT_RGB_BLICK …` lines of renderconfig.ini (1216 / 374 / 86 in the game's
    buildingtypes.ini, radius 6..16, one malformed line to skip). Design decided by Fable: a pure
    `RenderDocument` over `BuildingText`, `EditHistory<T>` over a `DocumentSet(Building, Render)`
    so both files share undo and the dirty flag, `EditorSession.Render` / `ApplyRender`,
    `LoadedBuilding.RenderConfigPath/Bytes`, `BuildingStore.SaveRenderConfig`, a light layer in
    `ToolState` (stem, cross, radius ring, drag / lift / delete / duplicate in Effects mode only)
    and a `LightsCard` above the Sounds card; five self-tests and `ui.lights`.
  - `UI-R11-menu-window.md` (PARKED; launcher `UI11-launch.ps1`, 240 turns; re-cut against the
    UI-R9 shell before use): `MenuWindow` replaces the
    flyout (thirteen controls incl. the mode radios, Reload, Fit view), `NewBuildingDialog` +
    `CreateNewBuildingAsync` (folder under `buildingeditor\userbuildings` or inside an existing
    WIP item via `WorkshopConfigParser.AddObject`, template building.ini from the type's required
    tokens, the model copied in and converted on open), the Open dialog with an initial source,
    `SaveAsDialog` + `SaveBuildingAsAsync` (copy the folder, write the session's texts over the
    copy, switch without the prompt; native buildings allowed), an upload information dialog
    (the game uploads WIP items), Quit; three smoke checks and `workshop.addobject`.
  - Assets already in the tree: `Editor\assets\icons\topbar\effects.png` (OpenArt sheet 7,
    left variant: bulb, smoke stack, loudspeaker) and `editini.png` (sheet 4); the sheets and the
    crop commands are in `<game>\tools\topbar_icons\` (README updated). Seven sheets so far at
    210 credits each.
- Fixture note: `two_floor_test.nmf_debug` is stale (older structure mesh); the NMF on disk has
  structure = 576 vertices / 864 indices and the tests assert the on-disk values.
- Live interaction without an OS input tool: the scratchpad's `post-click.ps1 -ProcessId <pid>
  -Points x,y[,x,y…]` posts WM_MOUSEMOVE / WM_LBUTTONDOWN / WM_LBUTTONUP to the editor's main
  window (coordinates in the pixels of a `capture-window.ps1` PNG; the real cursor never moves
  and the game keeps the foreground). It drives buttons, list rows and viewport picks; the first
  posted click after a mode switch was swallowed once, a repeat worked. The headless smoke tests
  and `--screenshot` readbacks remain the primary checks.

## Next actions
0. Done 13:14: the single-file `buildingEditor.exe` carries the grass / soil / button changes
   (the launcher since 12:55). Guard for later publishes, refined 17:10: the editor's
   `build.ps1` writes only `WorldOverhaul\buildingEditor.exe` and `WorldOverhaul\logs\`, so it
   may run while the game runs; a running standalone `buildingEditor.exe` is closed by Fable
   first (graceful `CloseMainWindow`, force only when the title has no " *" dirty suffix; the
   user re-affirmed at 17:08 "you can cancel the exe when it is running while actively
   developing"). Only the launcher's `build.ps1 -Deploy` (it copies `WorldOverhaulLoader.dll`,
   `bin\workshopManager.dll`, `include\` and `worldOverhaul.exe` into `WorldOverhaul\`) waits
   until SOVIET64 and worldOverhaul are closed. Publish an accepted tree BEFORE dispatching the
   next worker into it: without Git there is no snapshot to publish from once a worker edits.
1. Nothing is pending from the plan. When the user wants the conversion called game-validated:
   ask, then place a converted building (for example the `--convert` output of the fixture OBJ
   or GLB in a `workshop_wip` folder) in the game once.
2. Any further bundle follows the same loop: brief under `docs\agent-work\phase-N\`, a detached
   worker launcher in the scratchpad, the P7 compare, review, the editor's `build.ps1`, and the
   launcher's `build.ps1 -Deploy` whenever the Editor project's public surface or packages change.
3. UI-R6 and UI-R7 are published (15:19). UI-R8 (mesh controls) is accepted (16:36, see the
   eighth-round bullet) but NOT published: Fable's guard held it back while SOVIET64 ran, and
   by 17:10 (game, launcher and editor all closed) the UI-R9 worker was already editing the same
   tree, so there is no accepted snapshot to publish. Publish right after UI-R9 is decided
   (accepted, or its changes reverted through a `-Resume` if it fails): close a clean standalone
   editor, `build.ps1` (expect 63/63 and the smoke total of the tree), then
   `src\GuiInjector\build.ps1 -Deploy` when the game is closed, launch
   `WorldOverhaul\buildingEditor.exe`.
4. UI-R9: the first run (session 086fa8bf-2bc0-4ebc-b177-1706df2bf13b, 16:40-17:51,
   models=deepseek-v4-pro, 221 turns, 4270 s, in=555174 out=258274) hit the turn cap without
   README or report; its last turns were denied diagnostic commands (`Select-Object`,
   `Where-Object`, `Out-String` were not in the allow list; every launcher now allows them).
   Fable's rerun of the tree it left: build 0 warnings, 63/63, 36/37 (`ui.edit.add`: NRE in
   `IniModel.Remove` because `SetMode(EditIni)` -> `ToolState.Disarm()` -> `Select(null)`
   clears the directive selection). Resumed 18:0x with `UI9-resume-launch.ps1` (`-Resume`, the
   finishing brief `UI-R9-finish.md`: a `ToolState.CancelTool()` that keeps the selection for
   mode switches, one `ui.modes` assertion, README, report; 70 turns). That resume finished
   18:06 (37 turns, 493 s, in=42382 out=28690): build 0 warnings, 63/63, 37/37, rerun by Fable
   (`ui9-review-verify.txt`). Fable's live review (`ui9-live-*.png`, `ui9-snap-zoom.png`,
   driven by `ui9-drive.ps1` with `post-click.ps1`, `capture-titled.ps1`, `post-key.ps1`):
   Snap aligned, Labels off/on at once, panels per mode, Problems dock, Effects toggle; three
   findings sent back 18:14 as a second resume (`UI9-fix-launch.ps1`, brief `UI-R9-fix.md`,
   60 turns): the Menu window clips "Quit" (SizeToContent height + a bounds assertion in
   `ui.menu`), the title's star column pushes the mode bar against Undo / Redo (title column
   capped at its desired width, a spacer star column, `ui.layout` assertion), the category
   scroll shows the header as the last row (scroll to the end first, then to the header).
   That DeepSeek fix run was stopped at 18:13 before it wrote anything: the user switched
   coding work to Claude subagents ("Let's not use deepseek for now but give your coding tasks
   to opus and or / sonnet") and then asked (18:15, annotated screenshot) to keep the top-left
   view controls where they are and to "put the row of top buttons in the center of the viewer
   on the bottom" (the Menu button and the eight mode buttons; Undo / Redo / Save and the title
   stay in the tool bar). Brief `UI-R9b-bottom-mode-bar.md` (the dock `ModeDock` over the
   viewport through `BuildingViewportHost.SetControls`, the Menu window height fix and the
   category-scroll fix folded in; `ui.layout` / `ui.menu` / `ui.modes` assertions; TotalChecks
   37) went to an Opus subagent through the Agent tool at 18:20; at 18:24 the user added
   "put the undo / redo button aligned with the viewer, and make sure they are wired to ctrl z
   and ctrl y" (brief sections H and I, sent to the running subagent: Undo / Redo right-aligned
   to the viewport column in the tool bar, Save stays far right; window-wide Ctrl+Z / Ctrl+Y /
   Ctrl+Shift+Z except inside the ini TextBox; `ui.keys` extended). Baseline for the compare stays
   `UI9-baseline.csv` (`status.md`, `CHECKPOINT.md`, the UI-R12* briefs, `UI-R9-finish.md`,
   `UI-R9-fix.md` and `UI-R9b-*.md` are Fable's). UI-R9b ACCEPTED 18:50: the Opus subagent
   delivered all nine items in 23 min (report `UI-R9b-report.md`; one correction: every focused
   TextBox keeps Ctrl+Z, not only the ini box), Fable's rerun build 0 warnings, 63/63, 37/37
   (`ui9b-review-verify-2.txt`), live captures `ui9b-live-1.png` (dock at the bottom centre,
   Undo / Redo flush with the view), `ui9b-live-menu.png` (every Menu control visible),
   `ui9b-live-effects.png` (header on top). PUBLISHED 18:50 (`ui9b-publish.txt`: `build.ps1`
   green from the published exe, 95,669,267 bytes, 63/63, 37/37, screenshot 871 colours; the
   editor launched for the user at 18:51; the game was running, which does not block the exe
   publish). STILL PENDING: the launcher `build.ps1 -Deploy` (it copies the loader DLL and
   `bin\`) as soon as SOVIET64 and worldOverhaul are closed; until then the launcher's embedded
   editor is the UI-R7 build. After that: HOLD (user 18:00, "stop for a moment when the R9 is
   done"): nothing is dispatched until the user speaks. UI-R9c (user 18:56, crop of the dock,
   "please make all buttons have the same amount of padding"): brief
   `UI-R9c-uniform-dock-buttons.md` to a Sonnet subagent at 18:58, report `UI-R9c-report.md`
   at 19:06 (6 min): `ImageButtons.Button` / `Toggle` take an optional `width` (the image is
   exactly width x height with `Stretch.Fill`; Undo / Redo unchanged), `BuildModeDock` builds
   the nine buttons as 68 x 56 boxes with 4 px gaps (the ModeBar's 8 px left margin dropped;
   dock 656 px wide), `ui.layout` asserts equal widths / heights / gaps at both sizes
   (TotalChecks 37), README line. ACCEPTED 19:08 after Fable's rerun (`ui9c-review-verify.txt`:
   build 0 warnings, 63/63, 37/37; the `plaza.obj: FAIL` line inside
   `convert.official-tolerance` is the pre-existing known-stale sample) and the live capture
   `ui9c-live-1.png` + `ui9c-dock-zoom.png` (nine equal boxes, equal gaps, faces not visibly
   distorted). PUBLISHED 19:09 (`ui9c-publish.txt`: both clean editor instances closed first,
   `build.ps1 -Run` green from the published exe, 95,671,315 bytes, 63/63, 37/37, screenshot
   871 colours; relaunched as the user's editor). At 19:11 the user objected to the recap's
   "pending" wording ("told you before, while actively developing, you can close the
   buildingeditor.exe and rebuild"): the exe HAD been closed, rebuilt and relaunched at 19:09;
   never call a rebuild pending again, just do it (memory close-editor-when-building). The
   launcher was then built from the accepted tree at 19:18 (`src\GuiInjector\build.ps1`, Debug,
   no deploy; publish folder `WorldOverhaul_build\GuiInjector\publish-worldoverhaul`, its
   self-test green including the editor's 63/63; log `scratchpad\launcher-build-1912.txt`);
   `bin\workshopManager.dll` is locked by the running game (its source is unchanged since the
   15:19 deploy), `worldOverhaul.exe` and `include\` are writable, but the hand copy of those
   two into `WorldOverhaul\` (backup to `scratchpad\UI9c-launcher-backup\`, then the deployed
   `--self-test`) was refused by the tool permission classifier ("Modify Shared Resources") at
   19:20. NEXT: `build.ps1 -Deploy` once the game is closed, or the user allows that copy.
   UI-R13 (user 19:25, screenshot of the launcher, "Can you make the overall look of the
   buildingeditor match the worldoverhaul gui?") LIFTS THE HOLD. Fable staged
   `Editor\Ui\EditorTheme.cs` (the launcher's design tokens from InjectorApp.axaml /
   MainWindow.cs / the pages: the contract of the round, add-only), `Editor\assets\icons\brand\`
   (256 px `worldoverhaullogo.png` + `world-overhaul-icon.ico`; the csproj now includes
   `assets\icons\**\*.ico`), `OverlayTheme`'s card = `EditorTheme.OverlayCard` (#E6272B28) and
   `CheckOverlayCard` comparing against it (build 0 warnings, smoke 37/37 at 19:34), copied the
   tree with `scratchpad\UI13b-copy-tree.ps1` to `scratchpad\ui13b\BuildingEditor`, and
   dispatched two subagents in parallel at 19:36: UI-R13a (Opus, the real tree, brief
   `UI-R13a-launcher-look-shell.md`: charcoal `ToolBar` band with the logo and a Georgia title,
   accent Save, cream `StatusBar`, cream side panel with cards, Outline / Inspector / Problems /
   Text / Meshes / Roads, Menu window, Open and unsaved dialogs, EditorControls helpers,
   `EditorTheme.Apply(Window)` for both hosts, `ui.theme` check, TotalChecks 38, README) and
   UI-R13b (Sonnet, the copy, brief `UI-R13b-launcher-look-overlay.md`: OverlayTheme state
   brushes, ImageButtons checked tint, EditorWindow.Palettes.cs armed colour,
   ViewportOverlay labels; its four files are off limits to R13a). UI-R13b reported 22:20
   (26 min; report `UI-R13b-report.md`; a Border sibling per label because `TextBlock.Render`
   is sealed; it ran the copy's smoke test with the shell at the game root because
   `--ui-smoke-test` has no `--game-root`), merged 22:22 with `UI13b-merge.ps1` (only its four
   files + report differed). UI-R13a reported 22:32 (39 min; report `UI-R13a-report.md`;
   `EditorTheme` made public for the App assembly, `Apply(Window)` + `AppStyles()`, the
   ListBoxItem row states as window-level template styles because the `ListBoxItem*` resource
   keys do not take, `CheckPixel` reads `locked.Format` because the headless framebuffer is
   RGBA, the unsaved dialog gained Save / Discard / Cancel). ACCEPTED 22:34 after Fable's rerun
   on the merged tree (`ui13-review-verify.txt`: build 0 warnings, 63/63, 38/38) and the live
   captures `ui13-live-1.png` (charcoal band, logo, Georgia title, red Save, cream panels and
   footer, red toggles and slider over the view, dock tint), `ui13-live-menu.png` (dark card
   titles, choice toggles, faded disabled accent), `ui13-live-effects.png`. PUBLISHED 22:35
   (`ui13-publish.txt`: both clean editor instances closed first, `build.ps1 -Run` green from
   the published exe, 95,989,779 bytes, 63/63, 38/38, screenshot 882 colours; relaunched as the
   user's editor). Follow-ups (not dispatched): `--ui-smoke-test --game-root` plumbing in
   `App\Program.cs` / `UiSmokeTests.Run` for relocated copies; the NumericUpDown /
   ButtonSpinner keys in `EditorControls.Restyle` are unverified (no such control yet);
   `ChoiceToggle` has no caller yet. LAUNCHER REDEPLOYED 22:38: the game and the launcher were
   closed, so `src\GuiInjector\build.ps1 -Deploy` ran (`scratchpad\launcher-deploy-2237.txt`:
   launcher self-test green with the editor's 63/63; deployed `worldOverhaul.exe` 22:37,
   `include\WorldOverhaul.BuildingEditor.dll` = the 22:35 build, `bin\workshopManager.dll`
   rebuilt); the previous launcher files are in `scratchpad\UI13-launcher-backup\` (include\,
   bin\, worldOverhaul.exe). UI-R14 (user 2026-09-24 morning, "Add a "Storage" button to the
   bottom bar, same theme"): Fable generated the icon on OpenArt (image2image from sheet 1,
   history `tPmUgz75j7TJOdIwSdn4`, saved as `tools\topbar_icons\sheet8.png`, cropped with
   `crop_buttons.py`, the shelf variant installed as `Editor\assets\icons\topbar\storage.png`)
   while a Sonnet subagent built the mode (brief `UI-R14-storage-mode.md`, report
   `UI-R14-report.md`, 13 min: `WorkspaceMode.Storage`, `ModeStorage` between Construction and
   Effects, all dock buttons 60 x 50, `SetMode` scrolls to the `storage` category, `ui.modes` /
   `ui.layout` extended, TotalChecks 38). ACCEPTED 10:15 after Fable's rerun
   (`ui14-review-verify.txt`: build 0 warnings, 63/63, 38/38) and the live captures
   `ui14-live-1.png`, `ui14-dock-zoom.png`, `ui14-live-storage.png` (the Outline scrolled to
   Storage; the first posted click on the new button was swallowed, the retry worked).
   PUBLISHED 10:16 (`ui14-publish.txt`: `build.ps1 -Run` green from the published exe,
   96,030,227 bytes, 63/63, 38/38, screenshot 882 colours; relaunched as the user's editor).
   PENDING: the launcher `build.ps1 -Deploy` (its embedded editor is the UI-R13 build) as soon
   as SOVIET64 and worldOverhaul are both closed (the 10:16 attempt was skipped because one of
   them was running). UI-R15 (user 2026-09-24 ~10:20, crossed-out Mesh panel: "Two rows, one
   for a main mesh, one for a underground mesh ... "import model" / "Replace model" ... name of
   the mesh ... amount of nodes ... "Edit node" button ... information panel for the length /
   width / height ... amount of polygons. Red when above 15000"): brief `UI-R15-model-rows.md`
   (Fable's design: `MainModelRow` / `UndergroundModelRow` with name, node count, Import /
   Replace action and an Edit node button when > 1 node; the `ModelInfo` card with Length = Z,
   Width = X, Height = Y and the polygon count, `DangerText` above 15 000; a non-modal
   `NodesWindow` holding the node list with viewport selection sync, node sizes and the old
   Transform tools under their old control names; the underground import gains .obj / .gltf /
   .glb conversion; `MeshList` and the texture lines are gone; TotalChecks stays 38) dispatched
   to an Opus subagent at ~10:25. Two user corrections sent to the running subagent
   (SendMessage) and written into the brief's "Corrections" section: "Edit nodes. One button"
   (10:3x), then "No, again too complicated. I want the controls to be user friendly and
   intuitive. That means that when edit nodes is pressed, the labels turn on, and the nodes can
   be individually selected. Nothing else yet." (10:4x) — so NO Nodes window and NO transform
   controls in the UI: `EditNodes` is a ToggleButton (labels on + viewport node selection on;
   off clears the selection; leaving Mesh mode turns it off), `NodeEditing` /
   `SetNodeEditing(bool)` for the tests, the transform methods stay as internal API driven by
   `ui.mesh.transform`. The subagent reported at ~11:05 (`UI-R15-report.md`; touched:
   README.md, UiSmokeTests.cs, EditorWindow.cs, EditorWindow.Mesh.cs,
   EditorWindow.Underground.cs). ACCEPTED 11:08 after Fable's rerun
   (`scratchpad\ui15-review-verify.txt`: build 0 warnings, 63/63, 38/38) and the live
   captures of the Debug exe (`ui15-capture.ps1` → `ui15-live-mesh.png` / `ui15-mesh-panel.png`
   with the two rows and the Model size card exactly as asked; then `post-click.ps1` on Edit
   nodes (1823,265) and on the upper slab (905,698) → `ui15-live-nodes.png` /
   `ui15-nodes-view.png`: toggle checked, labels on, upper_slab highlighted with its size
   labels). PUBLISHED 11:10 (`ui15-publish.txt`: both running editors closed cleanly,
   `build.ps1 -Run` green from the published exe, 96,040,467 bytes, 63/63, 38/38, screenshot
   882 colours; relaunched as the user's editor). status.md has the twelfth-round entry.
   PENDING: the launcher `build.ps1 -Deploy` (its embedded editor is still the UI-R13 build;
   the 11:10 attempt was skipped because SOVIET64 was running). Known gaps left on purpose:
   the transform tools are code-only (`ui.mesh.transform` drives them); the OBJ / glTF
   underground conversion branch has no smoke check; `RefreshMeshCard` keeps its old name.
   UI-R16 (user 2026-09-24 ~11:15: "Make main model and underground model two much more
   distinct blocks. Add an "Edit model" if there is a model loaded between replace model and
   edit nodes. Put the size per model, and add a smaller "Total polygons" counter under both
   panels"): brief `UI-R16-model-blocks.md` (Fable's design: both models as
   `EditorControls.Card` titled cards keeping the `MainModelRow` / `UndergroundModelRow`
   names; `EditModel` choice toggle between `MainModelAction` and `EditNodes`, shown with any
   loaded model, on = whole-model box + X/Y/Z size labels through `ToolState.MeshHighlight`,
   exclusive with Edit nodes, `ModelEditing` / `SetModelEditing(bool)`; per-model
   `MainModel*` / `UndergroundModel*` Length / Width / Height / Polygons, the underground ones
   from a `ModelStats` record read off the declared NMF; `TotalPolygons` line (11 px, muted,
   "Total polygons: N", red above 15 000); `ModelInfo` card removed; TotalChecks stays 38)
   dispatched to an Opus subagent at ~11:22. User correction ~11:30 (sent to the subagent
   through SendMessage and written into the brief's "Corrections" section): "NO. Replace
   model — Edit model — Edit nodes. 3 different buttons, the edit nodes button only visible
   when there are more then 1 nodes" — so `EditModel` is a plain cream `EditorControls.Button`
   with NO action yet (no toggle, no whole-model selection, no exclusivity, no `ModelEditing`),
   shown whenever a model is loaded; Edit nodes unchanged from UI-R15. The subagent reported
   ~11:36 (`UI-R16-report.md`, the correction applied; touched: README.md, UiSmokeTests.cs,
   EditorWindow.Mesh.cs, EditorWindow.Underground.cs). ACCEPTED 11:38 after Fable's rerun
   (`ui16-review-verify.txt`: build 0 warnings, 63/63, 38/38; the touched-file list also showed
   `Editor\Document\Problems.cs` + `ProblemsTests.cs` 11:33 and a new status.md entry at the top
   — the `$TOOLTIP_STR` silence — written by ANOTHER session, left as is and included in the
   publish) and the live capture `ui16-capture.ps1` → `ui16-mesh-panel.png` (two dark-titled
   cards, Replace model… / Edit model / Edit nodes, sizes per card, Total polygons: 360).
   Fable's own edit before publishing: a card hides its node line, size row and polygon line
   while it has no numbers (`ShowStats` takes the size row; `_mainSizeRow` /
   `_undergroundSizeRow`), so the empty Underground card is compact. PUBLISHED 11:42
   (`ui16-publish.ps1` → `ui16-publish.txt`: Debug build + smoke 38/38 after the edit; the
   first attempt failed because the Debug editor from the capture (pid 70728) still locked the
   Debug DLL — close every editor BEFORE the Debug build next time; `build.ps1 -Run` green from
   the published exe, 96,047,635 bytes, 63/63, 38/38, screenshot 882 colours; relaunched as the
   user's editor pid 66648; the published panel captured as `ui16-published-panel.png`).
   status.md has the thirteenth-round entry. PENDING: the launcher `build.ps1 -Deploy` (its
   embedded editor is still the UI-R13 build; SOVIET64 was running at 11:42). UI-R17 (user
   ~11:40, two screenshots with the palette strip above the 3D view crossed out: "remove those
   top submenu's"): brief `UI-R17-remove-palette-strip.md` (remove `BuildPaletteStrip` /
   `ShowPaletteRow` / `PopulateMarkerPalette` / `RefreshArmedHighlight` / `PaletteButton` /
   `IconImage` and the strip row in `EditorWindow.cs`; keep the Snap / Underground / Wireframe
   card, `ToolState` and its `Arm*` API, the icon assets; `ui.layout` / `ui.modes` /
   `ui.spatial` lose their palette assertions, TotalChecks stays 38; README updated; NO
   replacement UI) dispatched to an Opus subagent at ~11:44; it reported at 11:52
   (`UI-R17-report.md`; touched: EditorWindow.Palettes.cs, EditorWindow.cs, UiSmokeTests.cs,
   README.md). ACCEPTED 11:54 after Fable's rerun (`ui17-review-verify.txt`: build 0 warnings,
   63/63, 38/38) and the captures `ui17-capture.ps1` → `ui17-top-connections.png` /
   `ui17-top-assembly.png` (dock buttons 3 and 4 at x ≈ 648 and 740 px, y 1315 — button i
   sits at DIP 252 + i·64 + 30, px = DIP·1.4373 + 10; nothing between the tool bar and the
   view). PUBLISHED 11:55 (`ui17-publish.txt`: editors closed first, `build.ps1 -Run` green
   from the published exe, 96,145,939 bytes, 63/63, 38/38, screenshot 882 colours; relaunched
   as the user's editor pid 54368; the launcher deploy skipped, SOVIET64 running). status.md
   has the fourteenth-round entry. UI-R18 (user ~11:50: "Generate buttons for move, scale and
   rotate. Make them appear at the center top of the viewer when edit nodes or edit model is
   clicked. Also, set labels off by default"): Fable generated the three buttons on OpenArt
   (history `GTdhjOUNEXNquh9Q0Ahd`, `tools\topbar_icons\sheet9.png`, cropped by
   `crop_buttons.py` into `out9\`, copied 11:54 to `Editor\assets\icons\topbar\move.png` /
   `scale.png` / `rotate.png`, README there updated); brief `UI-R18-edit-dock.md` (an
   `EditDock` OverlayTheme card at the top centre of the view with `ToolMove` / `ToolScale` /
   `ToolRotate` image buttons at the mode-button size, empty handlers; visible while
   `NodeEditing || ModelEditing`; `EditModel` becomes a ChoiceToggle with `ModelEditing` /
   `SetModelEditing(bool)` whose only effect is the dock; at the 1100 px minimum the dock
   drops under the top-right `ViewTopRow` card instead of overlapping it; `_labelsToggle` and
   `ViewportOverlay.ShowLabels` default off; TotalChecks stays 38) dispatched to an Opus
   subagent at 11:57; it reported at 12:17 (`UI-R18-report.md`; touched: EditorWindow.cs,
   EditorWindow.Mesh.cs, ViewportOverlay.cs, UiSmokeTests.cs, README.md). ACCEPTED 12:19
   after Fable's rerun (`ui18-review-verify.txt`: build 0 warnings, 63/63, 38/38) and the
   captures `ui18-capture.ps1` → `ui18-top-mesh.png` (Labels off, no dock),
   `ui18-top-editmodel.png` / `ui18-panel-editmodel.png` (one posted click on Edit model at
   (1823,368) took; the dock at the top centre with Move / Scale / Rotate; the dock buttons
   sit at about (692,180) Move, (786,180) Scale, (879,180) Rotate in the 2176x1418 frame).
   PUBLISHED 12:19 (`ui18-publish.txt`: editors closed first, `build.ps1 -Run` green from the
   published exe, 96,153,619 bytes, 63/63, 38/38, screenshot 882 colours; relaunched as the
   user's editor pid 61836; the launcher deploy skipped, SOVIET64 running). status.md has the
   fifteenth-round entry. UI-R19 (user ~12:05 with three Blender gizmo
   screenshots: "When edit model is selected, the three buttons should be used to be able to
   move, rotate or scale the entire mesh, using markers like blender uses (see examples).
   When edit nodes is selected, I want to be able to do the same with individual nodes.
   Always select move as default"): brief `UI-R19-transform-gizmo.md` already written
   (exclusive tool toggles with Move default; Edit model ↔ Edit nodes exclusive; target =
   the model about the origin or the selected node about its bounds centre; `ToolState`
   owns the gizmo in `ToolState.Gizmo.cs` + pure `Viewport\GizmoMath.cs`, reports whole
   drag matrices through `GizmoChanged(GizmoEdit)` Preview / Commit / Cancel, the window
   applies them with `SceneTransform.Transform(model, matrix, meshIndex)` (inverse-transpose
   normals); the gizmo is an `OverlayBatch.Gizmo` triangle layer drawn depth-off (ribbons,
   ANGLE ignores line widths), 100 px radius, Blender colours by role (X red, up blue,
   depth green, white view handles); screen-space hit test and drag maths, Snap = step / 5°
   / 0.1, Escape cancels; self-tests 63 → 65, `ui.mesh.transform` drives the real input
   pipeline; no undo yet) — dispatched to an Opus subagent at 12:21, after the UI-R18
   publish; expect the longest round of the day. USER RULES 12:40 (in force from here):
   (1) "the game running does not matter, you can always stop buildingeditor.exe and deploy
   and start", and 12:50 "The launcher does not have to be redeployed... At this moment, the
   building editor is a seperate program" — so a publish is: close the editor, `build.ps1
   -Run`, relaunch; NO launcher `-Deploy` and no mention of it until the user brings the
   launcher integration back; (2) "Do not run tests unless there is a specific reason for it" — no
   Fable review reruns of a subagent's green suites (the `uiNN-review.ps1` scripts are
   retired; the publish gate's own run is the only routine one); (3) "Use multiple subagents
   whenever possible" — split rounds by file ownership from now on. UI-R19 reported at 12:56
   (`UI-R19-report.md`: 65/65 with `transform.node` + `gizmo.math`, 38/38; new
   `Viewport\GizmoMath.cs` and `Ui\ToolState.Gizmo.cs`; touched SceneTransform.cs,
   OverlayBatch.cs, BuildingViewport.Render.cs, ToolState.cs, EditorWindow.Mesh.cs,
   EditorWindow.cs, both test files, README; eight named deviations, all accepted).
   ACCEPTED 12:57 on the report plus `ui19-capture.ps1` → `ui19-view-move.png` /
   `ui19-view-rotate.png` / `ui19-view-scale.png` (the three gizmos on the model's origin as
   in the user's Blender screenshots; the first posted click on Edit model took; the dock
   tool toggles clicked twice stayed checked). No Fable rerun of the suites (user rule).
   PUBLISHED 12:58 (`publish-editor.ps1 -Tag ui19` → `ui19-publish.txt`: `build.ps1 -Run`
   green from the published exe, 96,202,259 bytes, 65/65, 38/38, screenshot 882 colours;
   relaunched as the user's editor pid 51096; no launcher step). status.md has the
   sixteenth-round entry. Follow-ups NOT started (only when the user asks): undo of a
   transform (Reset is API-only), a preview throttle for heavy models, mirroring the plane
   squares into the camera-facing octant, moving the building.ini objects with a whole-model
   move. UI-R20 (user ~13:10 with a screenshot of the plate left behind by a whole-model
   move: "Make edit model move the building.ini objects along too. Also, let's add a
   transparant background little menu there that gives the option to manually change center
   coordinates when moving, length, width and height when scaling and degrees per axis when
   rotating. Also, when scaling, do scale "structural" things on the model, but do not scale
   game objects like connections, vehicle stations, routing points etc."): the first round
   split across TWO Opus subagents by file ownership — UI-R20a (pure half, in the scratchpad
   copy `ui20-copy\BuildingEditor`, brief `UI-R20a-spatial-transform.md`: new
   `Objects\SpatialTransform.cs` with the one rule table — Move / Rotate carry every
   building.ini object, Scale carries only dead squares and strips; `EditHistory` entries
   carry modelBefore / modelAfter with `UndoStep` / `RedoStep`; `EditorSession.Preview` /
   `EndPreview` transient document; `MarkerModel.ApplyRotation`; `spatial.transform` check,
   65 → 66) and UI-R20b (UI half in the real tree, brief `UI-R20b-transform-panel.md`:
   `OnGizmoChanged` previews the document through `session.Preview(SpatialTransform.Apply)`
   and commits ONE history entry with both models through `CommitTransform`; `UndoEdit` /
   `RedoEdit` restore the model; new `Ui\EditorWindow.Transform.cs` = the translucent
   `TransformPanel` right of the Cut column (Center X/Y/Z, Size Length/Width/Height,
   Rotation X°/Y°/Z°, commit on Enter / focus loss, red border when invalid); new
   `Ui\ModelOrientation.cs`; `GizmoEdit` gained Axis / Angle; `EditorTheme.OverlayCardTranslucent`
   #80272B28; `ui.mesh.panel` check, TotalChecks 38 → 39). USER CORRECTIONS 13:35: "keep those
   values absolute, only reset them after saving the file" (so the rotation fields are the
   Euler XYZ of an orientation kept per SceneModel / SceneMesh instance in a
   ConditionalWeakTable, cleared only by a save; undo / redo restore it by instance) and
   "ignore unsaved changes during dev, nothing will get lost, just close it and rebuild"
   (`publish-editor.ps1` now closes a dirty editor too). Fable's one review fix on R20a: the
   box marker's yaw sign follows the overlay's drawing convention (`atan2(z, x)`, +90° about
   Y adds −π/2). Merged R20a's seven files into the real tree at 13:56 (B was resumed by
   message; it never had to wait). Both reports green (R20a 66/66; R20b 66/66 + 39/39, one
   smoke fix: `AimAt` now keeps the pivot clear of the headless banner). ACCEPTED 14:10 on the
   reports plus `ui20-capture.ps1` → `ui20-panel-move.png`, `ui20-panel-scale.png`,
   `ui20-view-rotated.png` (the plate and the road decal turned with the building), 
   `ui20-view-undone2.png` (two undos: model, plate, decal and the rotation fields back).
   PUBLISHED 14:11 (`publish-editor.ps1 -Tag ui20` → `ui20-publish.txt`: the user's dirty
   editor 51096 closed per the new rule, 96,280,595 bytes, 66/66, 39/39, screenshot 882
   colours; relaunched as the user's editor pid 36748). status.md has the seventeenth-round
   entry. Known gaps, not asked about: the document preview runs `SpatialTransform.Apply`
   per pointer move with no throttle (graph regeneration included); an odd-angle whole-model
   rotation grows dead squares and rect markers to their enclosing rectangle (lossy); a
   Scale leaves connections / stations / roads where they were, by the user's rule;
   `ResetModel` stays outside the history; the headless banner is still hit-testable
   (`BuildingViewportHost`); `RotateModel` / `ScaleModel` bypass `CommitTransform`. UI-R21
   (user ~14:20: "Swap building and mesh buttons from place / Set the origin on bottom, so
   0,0,0 means the building is both centered and on the floor / Make up the last of the three
   coordinates"; ~14:30, sent to the running agent by SendMessage: "Also, when moving, make
   sure that a building mesh cannot be moved underground, and when scaling z, only scale the
   upwards direction"): ONE Opus subagent in the real tree (the round touches one cluster of
   UI files, nothing to split), brief `UI-R21-origin-and-axes.md` (+ Addition section),
   report `UI-R21-report.md` (35 min for both runs; nothing failed): dock Building before
   Mesh; `OriginOf` = bottom centre as the pivot of the model and of a node and as the "Origin"
   row; `ToShown` / `ToFile` = (X, Z, Y) swap, no sign flip; `ModelOrientation.FromEuler` =
   Concatenate(Rx, R_fileZ, R_fileY) with `ToEuler` derived in the file; highlight labels
   X / Y / Z in the shown order; floor rule `GizmoTarget.MaxDown` + the clamp after the snap in
   `MoveGizmoDrag`, `FloorOf` refusal in the panel; upward scaling by construction. Fable's
   edits: `ToolState.BuildLabels` placements swapped (Y on the depth edge, Z on the vertical
   edge; flagged by the report's risk 1, `ToolState.cs` was outside the agent's ownership) and
   the panel fields' `TextAlignment.Right` in place of `HorizontalContentAlignment` (the Length
   field's "44.80" was clipped, since R20). ACCEPTED ~15:35 on the report plus
   `ui21-capture.ps1` / `ui21-capture2.ps1` → `ui21-dock.png`, `ui21-view-move.png`,
   `ui21-view-rotate.png`, `ui21-view-scale.png`, `ui21-view-nodes.png`,
   `ui21-zoom-scale-fixed.png` (dock centres on the 2176-px frame are MEASURED now: Menu 368,
   Building 461, Mesh 555, … Routing 1203, y 1315; the old formula's 599 is the gap before
   Connections). PUBLISHED 15:39 (`publish-editor.ps1 -Tag ui21` → `ui21-publish.txt`: the
   user's dirty editor 36748 and Fable's Debug instance closed, 96,291,859 bytes, 66/66, 39/39,
   screenshot 882 colours; relaunched as the user's editor pid 44244; no launcher step).
   status.md has the eighteenth-round entry. Known gaps, not asked about:
   the floor rule is a bounding-box rule (a stub holds the building up, a turned box is
   larger); rotations are not clamped, so a roll can sink a corner and the model then cannot be
   dragged down (undo / typed Origin Z); a fully clamped drag gives no feedback; a depth or X
   turn moves the origin (retyping 0 restores extents, not position); a whole-model Scale
   grows the dead squares about the footprint centre; `RotateModel` / `ScaleModel` keep the
   world origin. UI-R22 (user ~16:25: "Let's allow rotating the entire mesh only on the floor
   plane"): ONE Opus subagent, brief `UI-R22-floor-plane-rotation.md`, report
   `UI-R22-report.md` (16 min, green first time): `GizmoTarget.YawOnly` for the whole-model
   target; `AddRotateShapes` adds only the file-Y ring and no white ring for it; the panel's
   Rotation row is Z° alone for the model (`ShowTransformRow(lastRowOnly)`), all three for a
   node; the commit guard; README; `ui.mesh.transform` / `ui.mesh.panel` extended (the Euler
   round trip moved to node 2), TotalChecks 39. Fable's edit: the panel body drops to two row
   definitions while one row shows (`TransformRowsLastOnly` / `TransformRowsAll`), since a
   collapsed row still counts for `RowSpacing` (the lone Z° row sat 8 px low). ACCEPTED ~16:47
   on the report plus `ui22-capture.ps1` → `ui22-view-model.png` (one blue ring, Z° row),
   `ui22-view-node.png` (four rings, three fields), `ui22-panel-model.png` (row height fixed).
   PUBLISHED 16:49 (`publish-editor.ps1 -Tag ui22` → `ui22-publish.txt`: the user's editor
   44244 and Fable's Debug instance closed, 96,296,467 bytes, 66/66, 39/39, screenshot 882
   colours; relaunched as the user's editor pid 35624; no launcher step). status.md has the
   nineteenth-round entry. Known gaps, not asked about: a node can still be
   rolled about X / depth (corner below zero possible); the model's ring is edge-on at a low
   camera with no white fallback; a press where the removed rings were falls through to the
   viewport. NEXT: wait for the user's next round; split it across subagents by file ownership
   when it divides (user rule 3). The old text of this item follows.
   Resume (done): wait for the subagent's report
   (`docs\agent-work\ui-rounds\UI-R9b-report.md`), compare with
   `compare-baseline.ps1 -Baseline UI9-baseline.csv -Roots <BuildingEditor> -Exclude <bin/obj/logs/test-work full paths>`,
   rerun build + 63/63 + all smoke checks (TotalChecks unchanged), view
   `test-work\ui-smoke\building-editor*.png` and live captures of the Debug exe
   (`capture-window.ps1 -KeepRunning`, then `post-click.ps1` on the Menu button, the eight mode
   buttons, the Snap row and the Labels / Effects toggles), accept or one `-Resume`, then
   publish per item 3. HOLD after that: the user said at 18:00 "Let's stop for a moment when
   the R9 is done", so nothing is dispatched after the UI-R9 publish until the user speaks.
   Then UI-R12 as TWO PARALLEL WORKERS (the user asked at 17:55 to share
   the load; `UI-R12-particle-preview.md` is now the design only): (a) run
   `scratchpad\UI12-copy-tree.ps1` once the real tree is green (never while a worker edits it)
   to make `scratchpad\ui12a\BuildingEditor`; (b) start `UI12a-launch.ps1` (the pure half in
   the copy: looks, simulation, textures, `ParticleTests.cs`, 63 -> 67; 120 turns) and
   `UI12b-launch.ps1` (the viewport half in the real tree: GL pass, timer, ToolState wiring,
   `ui.effects.preview`, `--screenshot`, README; 160 turns) in the background at the same time;
   (c) when 12a reports: review its diff in the copy (only the five owned files may differ
   from the copy's baseline), rerun its build + self-test with `--game-root`, then copy
   `Editor\Viewport\ParticleLook.cs`, `ParticleSimulation.cs`, `ParticleTextures.cs`,
   `Editor\Tests\ParticleTests.cs`, `Editor\Tests\BuildingEditorTests.cs` and its report into
   the real tree; if 12b already stopped with STATUS `waiting_for_UI-R12a`, resume it
   (`-Resume <session>`: "the UI-R12a files are in; continue with the build step"); (d) when
   12b reports: compare the real tree against `UI12b-baseline.csv` (12a's five files are
   expected extras), rerun build + 67/67 + TotalChecks + 1, eye check with `--screenshot` of a
   temp copy of the fixture with `$PARTICLE factory_medium_black` and `$PARTICLE fountain1`
   added and a live capture, review the GL pass for state restore and the timer for idling
   headless / hidden, accept or one `-Resume`, publish. Both briefs say build and test only at
   the end (user request 17:50); every new brief follows that rule. UI-R10 (lights) and UI-R11 (the actions behind
   the disabled Menu entries) and `PARKED-effects-content.md` stay parked until the user asks;
   re-cut them against the accepted tree first (UI-R10: review the `EditHistory<T>` /
   `DocumentSet` refactor and the renderconfig.ini save path with care; UI-R11: review every
   path that creates folders or rewrites workshopconfig.ini).
5. Then the launcher round L1 (`docs\agent-work\ui-rounds\L1-nmfdimensions.md`, launcher
   `L1-launch.ps1`, working directory `src\GuiInjector`; it must not run while an editor worker
   builds, because the launcher build compiles the Editor project into the same `obj`): review
   its report, rerun the launcher Debug build and `--self-test`, then `build.ps1 -Deploy`.

## User authorization still relevant
Build scope: the whole plan, as far as possible; DeepSeek for all coding. No Git operations
(none exist here). Never start the game or copy DLLs into `WorldOverhaul\bin` while it runs;
never call an OBJ/NMF export game-validated without an in-game placement; the fixture's
`building.ini` belongs to the user. The DeepSeek key is never printed or written anywhere.
