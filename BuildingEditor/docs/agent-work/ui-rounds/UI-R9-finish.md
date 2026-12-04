# UI-R9 finish: one failing smoke check, the README and the report

You are resuming the UI-R9 session (brief `docs\agent-work\ui-rounds\UI-R9-panels-by-mode.md`).
It stopped at the turn cap. Fable verified the tree as you left it: the Debug build succeeds
with 0 warnings, `--self-test` passes 63/63, `--ui-smoke-test` passes 36/37. One check fails,
the README is not updated and the report is not written. Finish exactly these three things.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits accepted only here; the ownership rules of the UI-R9 brief still apply).

## 1. `ui.edit.add` fails with a NullReferenceException
Stack: `IniModel.Remove(lines, directive)` at `Editor\Document\IniModel.cs:128` (`directive.Line`
on a null directive), called from `BuildingDocument.Remove` from `UiSmokeTests.CheckEditAdd`
line 1790: `session.Apply(session.Document.Remove(added), …)` where `added = session.Selected!`
is null. Cause: the check adds `$WORKERS_NEEDED` (it becomes `session.Selected`, asserted at
line 1780) and then calls `window.SetMode(WorkspaceMode.EditIni)` to see the Text panel. Your
`SetMode` (EditorWindow.cs ~501) calls `_toolState?.Disarm()`, and `ToolState.Disarm()`
(ToolState.cs ~208) ends with `Select(null)`, which clears the directive selection. Before
UI-R9 the check switched tabs (`SelectTab`), which never disarmed, so the selection survived.
Required behaviour: a workspace mode switch cancels an armed tool, pending points, a drag and
the road tool, but keeps the selected directive (a user who selects a directive and presses
"Edit ini" expects the caret on that directive; the Inspector keeps showing it in Building
mode). Implementation: add `public void CancelTool()` to `ToolState` that does everything
`Disarm()` does except `Select(null)`, make `Disarm()` call `CancelTool()` then `Select(null)`
(Escape and right-click keep clearing the selection), and let `SetMode` call `CancelTool()`
instead of `Disarm()`. Leaving Mesh mode keeps calling `SelectMesh(null)` as today. Add one
assertion to `ui.modes`: with `$NAME_STR` selected through the Outline in Building mode,
`SetMode(EditIni)` and `SetMode(Building)` leave `window.Session.Selected` on `$NAME_STR`.
`TotalChecks` stays 37.

## 2. README
Update the tool bar, Menu, side panel and modes paragraphs of `README.md` as UI-R9-G asked:
the eight modes and their panels (Mesh -> Meshes panel, EditIni -> Text panel, Routing ->
Roads panel, the others -> the Building panel with the Outline over the Inspector), the
Problems dock under every panel, the Menu window and which of its entries are placeholders
("Not available yet": Create new building, Save building as, Upload to workshop), the Labels
toggle acting at once, the Effects toggle (on by default, hides the particle-style markers), and
the smoke-test count sentence (still thirty-seven checks; name the rewritten `ui.menu` and the
eight-mode `ui.modes` / `ui.layout`).

## 3. Verification and the report
Run once, in this order, after the code and README edits: `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
(0 errors), `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
(63/63), `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
(37/37). Fix what fails and rerun only the failing suite. Then write
`docs\agent-work\ui-rounds\UI-R9-report.md` (STATUS, task and workspace, every changed path
with its behaviour, incl. `EditorWindow.Panels.cs` and `MenuWindow.cs`, the verification
commands with exit status and result, outstanding risks and decisions for Fable) and repeat it
in your reply. Budget 70 turns; no other builds or test runs; never delete anything; do not touch
files outside the "may change" list of the UI-R9 brief plus `README.md` and the report.
