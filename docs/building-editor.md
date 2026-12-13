# Building Editor

Start the editor with `gameDev/WorldOverhaul/buildingEditor.exe`. The launcher currently displays **Building editor · Coming soon** as a disabled button. Its retained integration shares the standalone host's Avalonia editor library. That library owns the building document, selection, picking, undo and saving. NativeViewer renders the building through the selected game's C3D engine. [Editor guide](../BuildingEditor/README.md) · [Launcher navigation](../GuiInjector/MainWindow.cs)

## What Routing opens

| Source | What the editor can do |
| --- | --- |
| Building INI | Read road connections, service and parking bays, ordered waypoints and vehicle rules. In **Legacy routing**, clicking **Routing** creates a missing legacy XML from the saved definition. In WorldOverhaul mode, **Infrastructure preview** converts the current draft in memory when the building has no enhanced file. |
| Legacy XML | Show the authored records directly on the building. In a writable building, place a connection, bay or waypoint, move its endpoints, change a waypoint's type, order or bay assignment, and remove components. A waypoint can apply to all eligible bays. This format has no lane or junction record. |
| Enhanced XML | Inspect Infrastructure lanes, ramps, door ports and bay entry and exit points. The game connects each vehicle to the lanes at runtime. Earlier graphs with fixed place nodes still show their per-bay routes. Both views are read-only. |

New legacy files are called `wo_legacy_graph.xml` and sit beside the INI. An existing matching `<building>.legacy.xml` stays in use under its original name. In a shared stock directory the fixed-name file's building identity determines ownership. If another building owns the name, the editor reports the collision. A stock INI can remain read-only while its folder permits first-time XML creation.

On a writable building, edits accumulate in the document's undo history. **Save** updates both the INI and its legacy XML. If the files disagree, the editor shows the XML and asks which routing to keep. Existing graph comments survive synchronization. A partially placed connection or bay can be cancelled with **Esc**. This creates no history entry. [File discovery](../BuildingEditor/Editor/Graphs/BuildingGraphSidecar.cs) · [Session and save behavior](../BuildingEditor/Editor/Ui/EditorSession.Legacy.cs)

## Format and dependency boundaries

Infrastructure installs the x64 `WorldOverhaul/include/buildingGraph.dll` for the selected game. Both hosts load it on demand for current XML, INI conversion, checks and lane sampling (API 3). The launcher and editor never build, publish or replace this library. If it is missing or incompatible, sync Infrastructure and select the graph again. The rest of the editor works before sync.

`$INFRASTRUCTURE.ENHANCED_GRAPH` names a file beside the building INI. It takes precedence over older filename conventions. Current graphs use format 1 with bays. Older place-based XML and raw `format="legacy"` records predate that API. The editor reads those documents directly to preserve older content and editable source indices. It leaves Infrastructure’s cache alone. The **WorldOverhaul road tools** panel has separate INI tokens. [API binding](../BuildingEditor/Editor/Graphs/BuildingGraphNative.cs) · [Road tool token format](../BuildingEditor/VEHICLE_GRAPH_FORMAT.md)

## Development direction

Use the standalone host for day-to-day editor work. Put document and UI changes in the shared assembly so the launcher can use them too. For routing changes, exercise a writable building through **Routing → edit → Save → reopen** and compare the INI and legacy XML. Enhanced graph authoring is a separate future step.

Keep model import shared across screens. OBJ with MTL and glTF/GLB use the same review and conversion flow for NMF, game MTL and DDS. Animation-capable destinations can export supported clips as NAF. The review explains why an unsupported clip would be lost. [Model import guide](../BuildingEditor/README.md#import-a-model)

## Verification history

| Installation | Result |
| --- | --- |
| Isolated Windows x64 Release editor, 8 December 2026 | The published standalone self-test passed all 43 checks that run without external fixtures and skipped 31. The OBJ check verified that the last `usemtl` before a face selects its material, and that both material assignments survive a mid-object switch and NMF export. |
| `_WODEV/gameDev`, 5 December 2026 | The x64 `RelWithDebInfo` build installed the standalone host and its three dependencies. All four SHA-256 hashes matched the publication. All 21 build-script contract checks passed. The standalone host converted the two-floor GLB fixture to NMF, game MTL and DDS. |
| Former Dev, 2 December 2026 | A native garage session verified two-click placement, endpoint height editing, cancellation, selection at shared waypoint positions, and saving and reopening both files. The full suites reported 68/74 core and 32/43 UI checks passing. [Dated journal](status/BuildingEditor.md) |

The new checkout's editor checks ran against `gameDev` and the restored source fixtures. The core suite passed 63/74, with nine failures and two skips. All eight routing checks passed. Failures covered differences in the building fixtures, catalogue counts and model conversion expectations. Two comparisons need an external `two_floor_test_src.obj` absent from this installation.

The headless UI suite passed 24/43. Open issues include fixture and control expectations, the OBJ import reload timeout and the legacy routing assertion for deleting two selected bays in one undoable edit. Per-check output from the workspace setup is in `_WODEV/build/building-editor/checks/workspace/core.txt` and `ui.txt`.

## Open work · 8 December 2026

- Reproduce the failed UI check for deleting two selected bays in one undoable edit, then check what survives saving and reopening. All eight core routing checks passed on 5 December. Triage the OBJ reload timeout and the other failing checks against the current fixtures and controls. Two skipped checks still need the external OBJ fixture.
- Enhanced routing graphs open for inspection. Creating, editing and saving them is future work. Legacy INI and XML already support those operations.
- The editor and viewer build changes, C3D compatibility fix and 11 OBJ fixtures are present locally and still need to be committed. Review the shared build-script changes with the launcher maintainer before staging them. The viewer’s C3D 1.2.0.9 fix passed its development-installation checks on 5 December. [Viewer verification](native-viewer.md#verification-history)

The migration comparison found every tracked file from the retired launcher checkout in the new import. All 11 authored OBJ fixtures also matched by SHA-256. No editor or viewer source change was found only in the retired checkout.
