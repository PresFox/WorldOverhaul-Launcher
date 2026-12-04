# P2-T2: editing UI (Outline, Inspector, Problems, editable Text, Save, undo/redo)

## Assignment
Executor: deepseek worker (model deepseek-v4-pro, effort high, max turns 300)
Phase: 2 (editing that building), bundle 2 of 2
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
Read-only inputs (never edit anything there):
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\GuiInjector
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\tools\nmf_viewer (properties_tab.js shows the web tool's behaviour; inspiration, not a port)
  - C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\media_soviet\workshop_wip\9000000042
Baseline: phase 1 and P2-T1 are accepted. Read docs\agent-work\CHECKPOINT.md,
  docs\agent-work\phase-2\P2-T1-document-layer.md and P2-T1-report.md, then the code:
  Editor\Document\*, Editor\Sources\BuildingStore.cs, Editor\Ui\*, Editor\Tests\UiSmokeTests.cs,
  App\Program.cs. No Git.
Dependencies: P2-T1 (done), T3 (done).
Report path: docs\agent-work\phase-2\P2-T2-report.md (write it, and also return it as your reply).

## Goal and non-goals
Goal: the fixed building can be edited and saved from the window: an Outline of its directives
grouped by schema category with requirement hints and an add picker, an Inspector that edits the
selected directive as typed fields and block rows, a Problems tab, an editable Text tab that
re-parses on the fly, Save (dirty and writable only, errors block it, conflicts are reported),
Undo/Redo, a dirty marker and an unsaved-changes dialog on close. Non-goals: spatial objects in
the viewport (phase 3), roads (phase 4), other buildings (phase 5).

## Done when
- D1 builds, `--self-test` green, `--ui-smoke-test` green with the new checks below.
- D2 Fable's manual check: in the running app, edit the name in the Inspector and see it in Text;
  add `$WORKERS_NEEDED` from the picker; Save; a file diff shows only the touched lines;
  undo/redo; close dirty shows the dialog.

## Contracts

### Editor state (Ui\EditorSession.cs)
    public sealed class EditorSession {
        public LoadedBuilding Building { get; }  public BuildingSchema Schema { get; }  public EditorMode Mode { get; set; }
        public EditHistory History { get; }      public BuildingDocument Document => History.Current;
        public IReadOnlyList<Problem> Problems { get; }   // recomputed after every change: Problems.Analyse(Document, Mode) followed by every Analyses entry
        public IList<Func<BuildingDocument, IReadOnlyList<Problem>>> Analyses { get; }     // extra analyses later phases register (phase 3 adds connection spacing and rail crossing errors); their Errors block Save like any other
        public IReadOnlyList<string> NodeNames { get; }   // the model's mesh names, for `node` fields and DirectiveValues.Default
        public bool IsDirty => History.IsDirty;  public bool IsWritable { get; }             // BuildingStore.TargetOf == Writable
        public Directive? Selected { get; set; }   public event Action? Changed;             // raised after any document, selection, mode or problems change (UI thread)
        public void Apply(BuildingDocument next, string label, string? coalesceKey = null);   // History.Push + problems + Changed
        public void Undo(); public void Redo();
        public SaveResult Save(string gameRoot);   // blocked when !IsWritable or Problems has an Error; conflict -> IOException message in the result
        public void ReplaceText(string plainText);  // Text tab: BuildingText from the plain text keeping the original encoding, BOM and per-index endings (new lines take the dominant ending); label "Edit text", coalesce key "text"
    }
    public sealed record SaveResult(bool Saved, string Message);

### Outline (Ui\EditorWindow.Outline.cs, replaces the placeholder tab)
- A search TextBox (filters by token, label or argument text, case-insensitive).
- A ListBox grouped by category in `Schema.CategoryOrder` with a header row per category
  (label from `Schema.Categories`); "type" tokens ($TYPE_/$SUBTYPE_/$CATEGORY_ per
  `Schema.CategoryOf(name, Mode)`) sit in the "type" group. Each directive row: the token label
  (or the raw token when unrecognised, in grey), a one-line summary of its args and row count,
  a star when the token is in the file type's Required list, a dot when Typical, and a red
  marker when Problems has an Error on it. Selecting a row sets `Selected`.
- Buttons: Add (opens the picker), Remove (removes the selected directive; label "Remove <token>").
- Picker (a small Window or Flyout): search box and a list of tokens ranked: Required-and-absent
  first, then Typical-and-absent, then the rest alphabetically; non-repeatable tokens already
  present are hidden; each shows label, token and description. Choosing one inserts
  `DirectiveValues.Default(spec, Schema, nodeNames)` at `Document.InsertionIndex(category, Mode)`
  and selects it.

### Inspector (Ui\EditorWindow.Inspector.cs)
- Header: token, label, description, category; the Comment as a TextBox.
- One control per arg field from the TokenSpec: int and float -> TextBox with validation (invalid
  input shows red and is not applied); string -> TextBox; enum-like (FieldOptions non-null) ->
  editable ComboBox with the options; `node` -> ComboBox of the model's node names (editable);
  `bool01` -> CheckBox; anything else -> TextBox. Extra tokens beyond the spec are shown
  read-only ("extra: ...").
- Block rows: a grid with one row per block row and one column per field of the row's spec;
  repeat blocks get "Add row" and per-row "Remove" buttons; the terminator row is not shown but
  is kept. Unrecognised tokens show their raw block lines as a multiline TextBox.
- Every committed change (Enter, focus loss, selection change) builds a `DirectiveEdit` through
  `DirectiveValues.SerializeArgs/SerializeBlock` and calls `Session.Apply(Document.Replace(...), "Edit <token>")`.
  Only the touched lines change (that is what the document layer guarantees).

### Problems tab (Ui\EditorWindow.Problems.cs)
A ListBox of `Session.Problems` ordered Error, Warning, Info then line; each row shows a level
glyph, the line number and the message; clicking selects the directive covering that line
(or nothing for line 0). The tab header shows counts, e.g. "Problems (1 / 2 / 3)".

### Text tab (Ui\EditorWindow.Text.cs)
The TextBox becomes editable when `IsWritable`. Changes re-parse after a 300 ms debounce through
`Session.ReplaceText`; while the text has focus the Outline and Inspector refresh but do not
steal focus. Selecting a directive elsewhere moves the caret to its head line. When the document
changes elsewhere, the text is replaced only if it differs (caret kept when possible).

### Tool bar and status (Ui\EditorWindow.cs)
Add Undo, Redo (enabled by CanUndo/CanRedo; Ctrl+Z, Ctrl+Y), Save (enabled when IsDirty and
IsWritable and no Error; Ctrl+S). The window title gets " *" when dirty. The status bar shows
"read-only (native building)" when not writable, and the last SaveResult message for 5 seconds.
The Native | WorldOverhaul radio buttons drive `Session.Mode`.
Closing with IsDirty asks "Discard unsaved changes to <name>?" with Discard / Cancel (copy the
idiom of GuiInjector\InfrastructureEditorPage.cs `ConfirmDefinitionLeave`); expose
`Func<Task<bool>>? ConfirmDiscard` so the smoke test can answer without a dialog.

### Smoke test additions (Tests\UiSmokeTests.cs, `ui.edit.*`)
1. ui.edit.name: select $NAME_STR in the Outline, change the string in the Inspector, commit;
   the Text tab's first line is the new head line, IsDirty, Undo restores, Redo reapplies.
2. ui.edit.add: the picker adds `$WORKERS_NEEDED` (or another absent required/typical token);
   it appears in the Outline and Text at the insertion index; Remove takes it out.
3. ui.edit.text: typing a changed line into the Text tab re-parses (after the debounce; force it
   through a public `FlushTextDebounce()` on the window) and the Outline reflects it.
4. ui.edit.problems: an invalid float in the Inspector is refused; a directive removed so that a
   Required token is missing yields a Warning in Problems; a duplicated `$TYPE_` line typed in
   Text yields an Error and disables Save.
5. ui.edit.save: on a temp copy of the fixture folder (copy building.ini, renderconfig.ini, the
   NMF, MTL and DDS into Path.GetTempPath()\building-editor-ui\<guid>, opened with the temp
   folder), edit the name, Save; the file differs from the original in exactly one line; a
   second Save is a no-op (not dirty); after writing different bytes to the file behind the
   window's back, an edit plus Save reports a conflict and leaves the file unchanged. Delete the
   temp folder afterwards.
6. ui.edit.close: with a dirty session, closing calls `ConfirmDiscard`; answering false keeps the
   window open, true closes it.

## Context to read
Editor\Document\* (the API you call), Editor\Ui\EditorWindow*.cs, Editor\Ui\EditorControls.cs,
Editor\Tests\UiSmokeTests.cs, GuiInjector\InfrastructureEditorPage.cs (the confirm dialog idiom;
search for ConfirmDefinitionLeave), GuiInjector\RoadLayoutEditor.cs (field helpers),
tools\nmf_viewer\properties_tab.js lines 1-200 (how the web tool ranks and groups; inspiration only).

## Files and ownership
May create/change: Editor\Ui\*, Editor\Tests\UiSmokeTests.cs (+ new test files), App\Program.cs
(only if a switch needs it), README.md, status.md (phase 2 entry). Must not change:
Editor\Document, Formats, Sources (report a needed fix instead), Viewport (a property exposure
is allowed and must be named in the report). No new packages.

## Verification
- both builds; `--self-test` green; `--ui-smoke-test artifacts\ui` green (all `ui.*` PASS), then delete artifacts\ui
- no windowed runs (Fable does D2)

## Budget and stop rules
Up to 300 turns. One large file per response (about 350 lines), partial classes for the window.
Milestones: session + tool bar; Outline; Inspector; Problems; Text; Save/close; smoke checks.

## Required return
STATUS; changed paths and behaviour; each command with exit status and salient output; decisions
for Fable; resume checkpoint if unfinished.
