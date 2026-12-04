# P2-T2 correction round 1: F1–F6

## STATUS
ready_for_review

Task: P2-T2 correction round 1 · Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`

All six findings are addressed. Both projects build clean, `--self-test` is green (28/28) and
`--ui-smoke-test` is green (12/12). The smoke test now opens the window on a throwaway copy of the
fixture in the user's temp folder, saves only there, and deletes the copy in a `finally`, so it
never writes into the game.

## Verification

```
dotnet build Editor\WorldOverhaul.BuildingEditor.csproj         -> exit 0, 0 warnings, 0 errors
dotnet build App\WorldOverhaul.BuildingEditor.App.csproj        -> exit 0, 0 warnings, 0 errors
dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test  -> exit 0, 28/28
dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --ui-smoke-test artifacts\ui -> exit 0, 12/12
```

Smoke-test output:

```
PASS ui.open
PASS ui.toggles
PASS ui.fit
PASS ui.layout
PASS ui.screenshot
PASS ui.edit.name
PASS ui.edit.add
PASS ui.edit.text
PASS ui.edit.problems
PASS ui.edit.save
PASS ui.edit.close
PASS ui.close
12/12 checks, 0 failed, 0 skipped
```

**No file under `media_soviet` was written.** Verified with `Get-Item` on the real fixture's
`building.ini` before and after the smoke run; its `LastWriteTimeUtc` is unchanged at
`22/09/2026 21:25:35` both times. The only writes during the smoke run go to the temp copy under
`%TEMP%\building-editor-ui\<guid>\…` (deleted in a `finally`) and to `artifacts\ui` (the two
screenshots, left for Fable to remove).

## Changed paths and behaviour

All under `src\BuildingEditor`. The only `Editor\Document` change is `Problems.cs`, which F4
explicitly permits; everything else is `Editor\Ui`, `Editor\Tests`, and docs.

- **F1** — `Editor\Tests\UiSmokeTests.cs`: `Run` no longer opens the real fixture. It builds a temp
  game root at `%TEMP%\building-editor-ui\<guid>\media_soviet\workshop_wip\9000000042\two_floor_test`,
  copies the fixture folder into it (`CopyFixture`), opens `EditorWindow` on that copy, and deletes
  the root in a `finally` after `window.Close()` (`TryDeleteTempRoot`, failure logged as a NOTE).
  `CheckEditSave` now implements brief item 5 in full on the copy: a name edit + Save changes exactly
  one line (`-19.00 0.00 14.50` untouched); a second Save with no changes is refused as "nothing to
  save" and leaves the file byte-identical; and a conflict (foreign bytes written behind the window's
  back, then an edit + Save) returns `Saved == false` with the "changed on disk" message, leaves the
  foreign bytes in place, and leaves no `*.tmp` beside the file.
- **F1** — `Editor\Ui\EditorSession.cs`: `Save` now refuses a clean session
  (`new SaveResult(false, "Nothing to save.")`) before any other check; the `Save` and `SaveResult`
  doc comments record that a clean session is a refused save, not a successful no-op write.
- **F2** — `Editor\Ui\EditorWindow.Text.cs`: the debounce timer is created once with a single Tick
  handler that stops the timer then commits (no handler accumulation, no fire-and-fire-again);
  `CommitText` returns without applying when the box text already equals `Document.ToPlainText()`.
  `CheckEditSave` asserts the observable consequence: after Save, a `FlushTextDebounce()` leaves
  `IsDirty == false` and the undo count unchanged.
- **F3** — `Editor\Tests\UiSmokeTests.cs` (still 12 checks; the extra assertions live inside the six
  edit checks): `ui.edit.name` adds Undo-restores-the-old-head-line and Redo-reapplies; `ui.edit.add`
  adds Remove-takes-it-out with Outline and Text agreeing; `ui.edit.problems` keeps the
  invalid-argument case and adds a removed-Required-token → Warning `required`, and a duplicated
  `$TYPE_` line typed into the Text tab → Error `type` that disables Save.
- **F4** — `Editor\Document\Problems.cs`: file-level `type`/`end` problems now carry `Line = -1`
  (and the `Problem` record doc notes `-1` = file-level). `Editor\Ui\EditorWindow.Problems.cs`: rows
  show `file` for `Line < 0` and 1-based `L{Line + 1}` otherwise, and `OnProblemSelected` navigates
  for `Line >= 0`. `Editor\Tests\ProblemsTests.cs`: the two-types case asserts `p.Line == -1`.
- **F5** — `status.md` and `README.md`: both now state the smoke test runs on a temp copy and never
  writes into the game; the Phase 1 entry is untouched.
- **F6** — this report.

## Decisions for Fable

1. **A clean `Save` refuses** — it returns `Saved == false` with the message "Nothing to save."
   rather than reporting a successful no-op write. Documented in the `SaveResult` doc comment and in
   this report. This is what the F1 no-op smoke assertion checks.
2. **The F2 "save then flush" assertion lives in `ui.edit.save`, not `ui.edit.text`.** `CheckEditText`
   already covers "text edit → `FlushTextDebounce` → re-parse" (the apply path of the guard); the
   "clean, then flush is a no-op" path needs a real `Save`, and doing that in `CheckEditText` would
   write the temp copy's `building.ini` before `CheckEditSave` reads its pristine one-line-diff
   baseline and would move the session's saved snapshot ahead of the original, so a later
   `ResetToClean` could no longer return to clean. Putting the flush-after-save assertion in
   `CheckEditSave` (immediately after its real save) tests the same guard against the same
   box-matches-document precondition without either side effect.
3. **`CopyFixture` copies the whole fixture folder** (building.ini, renderconfig.ini, the NMF, the
   MTL, the DDS, and the other side files) rather than only the five named files. The extra files are
   not loaded by `BuildingStore`, so copying them is harmless and keeps the copy byte-for-byte with
   the real fixture.

## Risks

- The add picker's own dialog (`ShowPicker`) is still exercised only via `AddDirective` and Fable's
  manual D2 pass, not headlessly — unchanged from the previous round.
- No windowed run was performed (per the brief, Fable does the manual pass), so real keyboard focus
  and the on-screen discard dialog remain asserted only headlessly.

## Resume checkpoint

None — the correction round is complete and ready for review. Fable: remove `artifacts\ui` again
after reviewing (the two screenshots were rewritten there).
