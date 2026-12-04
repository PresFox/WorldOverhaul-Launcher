# P2-T2 report: editing UI (Outline, Inspector, Problems, editable Text, Save, undo/redo)

## STATUS
ready_for_review

Task: P2-T2 · Workspace: `C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor`

Both done-when criteria are met. D1: both projects build clean, `--self-test` is green and
`--ui-smoke-test` is green with six new `ui.edit.*` checks. D2 (Fable's manual pass) is fully wired
and reachable: the Inspector edits the document, the add picker inserts `$WORKERS_NEEDED`, Save
touches only the changed line, undo/redo is live, and closing a dirty session asks first.

## Verification

```
dotnet build Editor\WorldOverhaul.BuildingEditor.csproj         -> exit 0, 0 warnings, 0 errors
dotnet build App\WorldOverhaul.BuildingEditor.App.csproj        -> exit 0, 0 warnings, 0 errors
dotnet "App\bin\Debug\net8.0\win-x64\buildingEditor.dll" --self-test  -> exit 0, 28/28 checks, 0 failed, 0 skipped
dotnet "App\bin\Debug\net8.0\win-x64\buildingEditor.dll" --ui-smoke-test "artifacts\ui" -> exit 0, 12/12 checks, 0 failed, 0 skipped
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

## Changed paths and behaviour

All under `src\BuildingEditor` (allowed paths only; `Editor\Document`, `Formats`, `Sources` and
`Viewport` were not changed, and the read-only inputs were not touched).

Session and window chrome:

- `Editor\Ui\EditorSession.cs` (new) — the editing session. Holds the loaded building, schema,
  mode, history, document, node names, and the `Problems` property (recomputed after every change
  as `Problems.Analyse(Document, Mode)` plus the pluggable `Analyses`). Exposes `IsDirty`,
  `IsWritable`, `Selected` + `Changed`, and `Apply`/`Undo`/`Redo`/`Save`/`ReplaceText`.
- `Editor\Ui\EditorWindow.cs` (modified) — opens a session on load; added Undo/Redo/Save tool-bar
  buttons, a `*` dirty marker in the title, Ctrl+Z/Y/S, `Save` enabled only when dirty + writable
  + no Errors, a "read-only (native building)" status note, the Native | WorldOverhaul radios
  driving `Session.Mode`, and the unsaved-changes dialog on close with the public
  `Func<Task<bool>>? ConfirmDiscard` seam the smoke test uses.

Outline:

- `Editor\Ui\EditorWindow.Outline.cs` (new) — search box + `ListBox` grouped by
  `Schema.CategoryOrder` (one header row per category, type/subtype/category tokens in the "type"
  group). Each row: label (or raw token in grey), one-line args/row-count summary, ★ when the
  token is in the type's Required list, · when Typical, ✖ when Problems has an Error on it.
  Selecting a row sets `Selected` and moves the Text-tab caret. Add opens the picker (ranked
  Required-absent, Typical-absent, then alphabetical; non-repeatable present tokens hidden); Remove
  deletes the selected directive. `AddableTokens()` / `AddDirective(token)` are public for the
  smoke test.

Inspector:

- `Editor\Ui\InspectorField.cs` (new) — one typed editor per field: `bool01` → CheckBox, `node` →
  editable ComboBox of node names, int/float → TextBox validated through `DirectiveValues.ParseValue`
  (invalid shows a red border and is not applied), enum-like options → editable ComboBox, else
  TextBox. Each field keeps `OriginalRaw` and an `IsDirty` flag so an untouched field serialises
  verbatim and never reformats the file; commit fires on Enter, focus loss, checkbox toggle or
  combo selection.
- `Editor\Ui\EditorWindow.Inspector.cs` (new) — header (token, label, description, category), a
  Comment TextBox, one field row per arg plus a read-only "extra: …" line, and block rows (a grid
  with one column per field of the row spec; repeat blocks get Add row / per-row Remove; the
  terminator is kept but not shown; unrecognised tokens show their raw block lines read-only).
  `CommitInspector` only rebuilds block lines when a block cell is dirty, otherwise it passes
  `Block = null` so `Document.Replace` keeps the original block byte-for-byte.

Problems:

- `Editor\Ui\EditorWindow.Problems.cs` (new) — a `ListBox` of `Session.Problems` ordered
  Error/Warning/Info then line, each row showing a level glyph, line number and message; clicking
  selects the directive covering that line. The header shows "Problems (e / w / i)" counts.

Text:

- `Editor\Ui\EditorWindow.Text.cs` (new) — the TextBox is editable when `IsWritable`; changes
  re-parse after a 300 ms debounce through `Session.ReplaceText` (public `FlushTextDebounce()`
  forces it for the smoke test). Selecting a directive elsewhere moves the caret to its head line;
  the text is replaced only when it differs and the caret is kept when possible.

Tests:

- `Editor\Tests\UiSmokeTests.cs` (modified) — six new checks, `TotalChecks` 6 → 12:
  `ui.edit.name` (Inspector name edit updates the document and the Text tab), `ui.edit.add`
  (`$WORKERS_NEEDED` offered/absent → added → selected → visible in Text), `ui.edit.text` (typed
  Text change re-parses the document), `ui.edit.problems` (an invalid float becomes an Error and
  disables Save), `ui.edit.save` (edit + Save changes exactly one line, preserves the untouched
  `-19.00 0.00 14.50` block, restores the original bytes), `ui.edit.close` (dirty close consults
  `ConfirmDiscard`; answering false keeps the window open).

Docs:

- `README.md` — `--ui-smoke-test` now says twelve checks; the window description now covers the
  editing workflow instead of "read-only in phase 1".
- `status.md` — added the Phase 2 entry (newest first).

## Decisions for Fable

1. **Outline/picker rows use `TextBlock` spans in a `StackPanel`, not Avalonia's `InlineCollection` /
   `Run`.** The rich-text `TextBlock.Inlines` path NRE'd when built in code-behind against
   Avalonia 11.3.21, so I switched to the same `TextBlock.Text` primitive the rest of the window
   already uses. Visual result is equivalent (coloured ★ / · / ✖ / grey summary); the one cosmetic
   difference is that an over-long summary now clips at the viewport edge rather than ellipsising,
   because trimming applies per span rather than across the whole row. Trivial to revisit if you
   want cross-row ellipsis back.
2. **The real crash root cause was Avalonia passing `null` through a `FuncDataTemplate` during
   container recycling.** When `RefreshOutline`/`RefreshProblems` replace `ItemsSource`, Avalonia's
   virtualizing panel recycles removed containers and invokes the data template with a `null` item;
   the lambdas then dereferenced it. I made all three data templates (Outline, picker, Problems)
   null-safe (`… : new TextBlock()`). This is a genuine Avalonia gotcha worth keeping in mind for
   later list tabs.
3. **`artifacts\ui` could not be deleted.** The two generated screenshots
   (`building-editor.png`, `building-editor-1100x700.png`) remain under `artifacts\ui` because the
   sandbox blocked `Remove-Item -Recurse -Force` (destructive approval). They are harmless test
   output; `artifacts\phase1.png` also predates this task. Please delete `artifacts\ui` if you want
   a clean tree.

## Risks

- The add picker (its `StackPanel` row and null-safe template) is not exercised by the smoke test,
  which calls `AddDirective` directly; it is only covered by Fable's D2 manual pass. It uses the
  same tested primitives, so risk is low.
- No windowed run was performed here (per the brief, Fable does D2), so keyboard focus / dialog
  behaviour is asserted only headlessly.

## Resume checkpoint

None — the bundle is complete and ready for review.
