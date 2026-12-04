# P2-T2 correction round 1 (resume of session b43762d3-1b69-4b3e-bbc7-97e642b1a462)

Your P2-T2 report is reviewed. The UI and session code is good and stays; the build is clean and
the checks pass. Six findings need one more round. Work in the same workspace
(C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor);
the ownership rules of the brief still apply except where a finding says otherwise. Fable
already moved `artifacts\ui` out of the workspace; write the smoke output there again and leave
it, Fable removes it.

## F1 (specification, must fix): the smoke test wrote into the user's real fixture
`CheckEditSave` edits, saves and then restores
`media_soviet\workshop_wip\9000000042\two_floor_test\building.ini`. That file is a read-only input
(brief line 7) and the brief's item 5 (lines 109-114) required the check on a temp copy. The
restore does not make this acceptable: the file's timestamp changed and a crash mid-check would
have left the user's building edited. Required:
- Build a temp game root before the window opens:
  `Path.GetTempPath()\building-editor-ui\<guid>\media_soviet\workshop_wip\9000000042\two_floor_test\`
  with copies of building.ini, renderconfig.ini, the NMF, the MTL and the DDS from the real fixture
  (found through `GameRoot.Discover()` as now). Open the whole smoke-test window on that copy:
  `new EditorWindow(tempBuilding, tempRoot)`. `BuildingStore.TargetOf` reports Writable for it
  because it sits under `<tempRoot>\media_soviet\workshop_wip`, `GameRoot.MediaRoot` is a plain
  `Path.Combine`, and the DDS resolves because it keeps its relative path under the temp media
  root. No check may touch the real fixture folder from now on; `ui.open` keeps its assertions
  (line count from the copy, 4 meshes + 1 texture).
- Implement the brief's item 5 in full: after the name edit and Save the copy differs from the
  original bytes in exactly one line (the `-19.00 0.00 14.50` row untouched, as now); a second
  Save without changes is a no-op (the session is not dirty; decide whether `Save` returns
  `Saved = true` with a "nothing to save" message or refuses, document the choice in the report
  and in the `SaveResult` doc comment); the conflict case: write different bytes to the copy's
  building.ini behind the window's back, make an edit, Save -> `Saved == false`, the message says
  the file changed on disk, the file still holds the foreign bytes, no `*.tmp` beside it.
- Delete the temp root in a `finally` after `ui.close` (Directory.Delete recursive; ignore a
  failure with a NOTE line).

## F2 (bug, must fix): the Text-tab debounce timer never stops and accumulates handlers
`EditorWindow.Text.cs` `OnTextChanged` does `_textTimer.Tick += ...` on every text change and never
stops the timer in the tick, so after the first edit the `DispatcherTimer` fires every 300 ms
forever, each tick runs `CommitText` once per accumulated handler, and each `CommitText` applies a
freshly parsed document, which makes the session dirty again 300 ms after every Save. Fix: create
the timer once with a single Tick handler that stops the timer and then commits; make
`CommitText` return without applying when the box text equals `Document.ToPlainText()`. Smoke
assertion (timers never fire headlessly, so assert structurally): after a Text edit, `FlushTextDebounce`,
Save (`!IsDirty`), a second `FlushTextDebounce()` leaves `IsDirty == false` and the undo count unchanged.

## F3 (specification, should fix): the ui.edit.* checks assert less than the brief lists
- ui.edit.name: also Undo restores the old head line and Redo reapplies (brief item 1).
- ui.edit.add: also Remove takes the added directive out again, Outline and Text agree (item 2).
- ui.edit.problems: keep the invalid-argument case, and add: removing a directive so that a
  Required token of the type is missing yields a Warning of kind "required"; a duplicated
  `$TYPE_` line typed into the Text tab yields an Error of kind "type" and disables Save (item 4).
Keep the total at 12 checks so README and status.md stay right; the extra assertions live inside
the existing six.

## F4 (bug, small): Problems tab line numbers
`L{problem.Line}` shows 0-based numbers. Show 1-based (`L{Line + 1}`). File-level problems
(kinds "type" and "end") carry `Line = 0`, which collides with a real directive at line 0, so
`OnProblemSelected` cannot tell them apart. For this round you may change
`Editor\Document\Problems.cs`: file-level problems use `Line = -1`; the tab shows "file" instead of
a line number for them and navigates for any `Line >= 0`. Update `Editor\Tests\ProblemsTests.cs`
(`p.Line == 0` -> `p.Line == -1` for the two-types case) and any smoke assertion that depends on it.

## F5 (docs): status.md and README
status.md claims the save check covers "no-op / conflict"; after F1 that is true, keep it and add
that the smoke test runs on a temp copy and never writes into the game. README: the
`--ui-smoke-test` paragraph gets the same sentence. Do not touch the phase 1 entry.

## F6 (report)
Return the same report format as before (STATUS, changed paths, commands with exit status and the
smoke-test output, decisions). Also state explicitly: "no file under media_soviet was written"
and how you verified it (for example the fixture building.ini's LastWriteTime before and after
your smoke run, read with Get-Item).

## Verification
- `dotnet build` both projects: 0 warnings, 0 errors
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` green (28/28)
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --ui-smoke-test artifacts\ui` green (12/12)
- `Get-Item` of the real fixture building.ini before and after the smoke run: same LastWriteTime
No windowed runs.
