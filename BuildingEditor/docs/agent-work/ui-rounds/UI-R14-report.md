# UI-R14 report: a Storage mode button in the bottom dock

## STATUS
Done. All three verification commands passed on the first run; nothing needed a fix or a rerun.
`Editor\assets\icons\topbar\storage.png` (192x170) already existed in the tree when work started, so
`ModeStorage` renders with its real icon, not a transparent placeholder.

## Changed paths and behaviour

- `Editor\Ui\WorkspaceMode.cs` — the enum gained `Storage`, appended last:
  `{ Mesh, Building, Connections, Assembly, Routing, Construction, Effects, EditIni, Storage }`. Enum
  order stays irrelevant to dock order (insertion order into `_modeButtons` in `BuildModeDock` is
  what drives the dock), so appending it does not reorder anything. The doc comment's button count
  ("eight" -> "nine") was updated.

- `Editor\Ui\EditorWindow.cs`:
  - `ModeButtonSize` 56 -> 50, `ModeButtonWidth` 68 -> 60 (doc comments updated: button count nine ->
    ten, the PNG aspect-ratio range 1.144–1.297 -> 1.129–1.297 now that `storage.png`'s 192x170
    ratio, 1.129, is the new low end, and the max non-uniform stretch onto the box's own 1.2 aspect
    ratio recalculates to ~8.1 % — `effects.png` at 192x148 is the binding case — so the comment now
    says "at most 8 %" instead of the stale "7 %").
  - `BuildModeDock` — one new line between the Construction and Effects toggle assignments:
    `_modeButtons[WorkspaceMode.Storage] = ImageButtons.Toggle("ModeStorage", "topbar/storage.png",
    "Storage mode", ModeButtonSize, () => SetMode(WorkspaceMode.Storage), ModeButtonWidth);`. Because
    `_modeButtons` is a `Dictionary<WorkspaceMode, ToggleButton>` walked by `.Values` in insertion
    order (the same mechanism the existing eight toggles already rely on), this alone puts the new
    button between Construction and Effects in the rendered dock: Menu, Mesh, Building, Connections,
    Assembly, Construction, Storage, Effects, Edit ini, Routing. Nothing else in `BuildModeDock`
    changed — same 4 px `ModeBar` spacing, same card padding (6), same bottom-centre placement.
  - `SetMode`'s `switch (mode)` gained `case WorkspaceMode.Storage: ScrollOutlineToCategory("storage");
    break;`, placed between the `Construction` and `Effects` cases. `ScrollOutlineToCategory` is
    already generic over the category id string, so no change was needed in
    `EditorWindow.Outline.cs` — confirmed the schema (`Editor\assets\building_editor\building_ini_tokens.json`)
    already has category id `"storage"` / label `"Storage"` and several tokens (e.g. `$STORAGE_FUEL`,
    the one the two_floor_test fixture actually uses) already filed under it, so this needed no schema
    change either.
  - Grepped the whole `Editor\Ui` folder for every remaining `WorkspaceMode.` reference after the
    edits (see below) to confirm nothing else needed a Storage case: `_workspaceMode` field default,
    the Mesh-mode checks, and the Routing/Native fallback are all mode-specific to other values and
    correctly ignore Storage by omission.

- `Editor\Ui\EditorWindow.Panels.cs` — `ShowModePanel`'s `building` boolean gained
  `or WorkspaceMode.Storage`, so Storage now shows the shared Building panel (Outline over Inspector)
  exactly like Construction, Connections, Assembly and Effects. The `BuildBuildingPanel` doc comment's
  mode list was updated to include Storage.

- `Editor\Ui\EditorWindow.Palettes.cs` — **not changed**. `ShowPaletteRow` only checks
  `mode == WorkspaceMode.Connections` and `mode == WorkspaceMode.Assembly`; Storage matches neither,
  so the palette row is already hidden in Storage mode with no code change, and the method's doc
  comment ("the other modes show nothing") already covers it correctly. Verified this holds via
  `ui.modes`'s `AssertMode(WorkspaceMode.Storage, "BuildingPanel", Array.Empty<string>())`.

- `Editor\Tests\UiSmokeTests.cs` — extended to cover the ninth mode without adding a new named
  `Report(...)` (`TotalChecks` stays 38):
  - `NamedControls` gained `"ModeStorage"` so `CheckLayout`'s bounds/no-clip sweep covers the new
    button.
  - `CheckDockButtonsUniform`'s `order` array gained `"ModeStorage"` between `"ModeConstruction"` and
    `"ModeEffects"` (now ten names: Menu + nine toggles), and its doc comment/nearby comments were
    reworded from "nine dock buttons / eight mode toggles / eight equal gaps / 68 x 56" to "ten dock
    buttons / nine mode toggles / nine equal gaps / 60 x 50".
  - `CheckModes`: added `AssertMode(WorkspaceMode.Storage, "BuildingPanel", Array.Empty<string>())`
    between the Construction and Effects lines (Building panel visible, palette row hidden, exactly
    one toggle checked — `AssertMode` already asserts all of this generically). The dock left-to-right
    order check's `order` array gained `"ModeStorage"` in the same slot, and its comment now lists
    all nine toggle names in dock order. Added a new block mirroring the existing Effects/visualization
    one: `window.SetMode(WorkspaceMode.Storage); ForceLayout(window);
    CheckOutlineCategoryAtTop(window, "storage");`, placed right before the Effects/visualization
    block — this is the check that the Storage category header lands as the first visible Outline
    row (or the list scrolls to its end if too few rows follow, same tolerance as every other
    category). `CheckOnlyModeToggle`'s tuple list gained `(WorkspaceMode.Storage, "ModeStorage")`
    between Construction and Effects.
  - Verified by inspecting the fixture directly
    (`media_soviet\workshop_wip\9000000042\two_floor_test\building.ini`, the real building the smoke
    test copies into a temp game root) that it carries a `$STORAGE_FUEL RESOURCE_TRANSPORT_OIL 20`
    directive, which the schema files under category `storage` — so the Storage category header
    genuinely exists in the Outline for this fixture and `CheckOutlineCategoryAtTop(window, "storage")`
    is exercising real scroll behaviour, not a no-op. Category order in the schema
    (`identity, type, workforce, production, storage, utilities, attraction, footprint, connections,
    stations, visualization, construction, other`) plus the fixture's other directives put roughly 20
    Outline rows after the Storage header, so scrolling to end-then-back-to-header (the existing
    `ScrollOutlineToCategory` algorithm) reliably lands it at the top with a non-zero scroll offset —
    confirmed empirically by the passing `ui.modes` run, not just by this reasoning.

- `README.md` — four sentences updated to match: the Building-panel mode list ("...Construction,
  Storage and Effects..."), the tool-bar dock sentence ("...the nine image mode buttons (Mesh,
  Building, Connections, Assembly, Construction, Storage, Effects, EditIni, Routing)... all ten are
  uniform 60 x 50 px boxes..."), the view-controls paragraph's "...the **Menu** button and the nine
  mode buttons...", and the `--ui-smoke-test` argument description's "...the nine-mode `ui.modes` /
  `ui.layout` checks...".

- `docs\agent-work\ui-rounds\UI-R14-report.md` — created (this report).

Nothing else was touched: no assets, no `.csproj`, no `EditorTheme.cs` / `ImageButtons.cs` /
`OverlayTheme.cs`, no `src\GuiInjector`, no packages, no interactive run of the game, the launcher,
`build.ps1` or the editor exe. Every pre-existing control name was kept.

## Verification (run once, from the working directory, PowerShell 7)

1. `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
   Exit 0. Result: "Build succeeded. 0 Warning(s) 0 Error(s)." — no new warnings.

2. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
   Exit 0. Result: `63/63 checks, 0 failed, 0 skipped`. The known stale `plaza.obj: FAIL` line inside
   a passing check still appears, as expected, and is unrelated to this round (the self-test has no
   `WorkspaceMode` / dock references at all — confirmed by grep before touching anything).

3. `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
   Exit 0. Result: `38/38 checks, 0 failed, 0 skipped`, including `PASS ui.modes` (now covering all
   nine modes, Storage after Construction, plus the Storage category Outline-scroll assertion) and
   `PASS ui.layout` (the ten-button uniform-size/uniform-gap dock check at both 1500x950 and
   1100x700).

All three passed on the first attempt; no fixes or reruns were needed.

## Risks for Fable

- The dock actually got *narrower* even with a tenth button: 10 x 60 + 9 x 4 + 12 = 648 px, versus
  the old nine-button dock's 9 x 68 + 8 x 4 + 12 = 656 px. So the 1100x700 clearance margin (the
  `ui.layout` "≥ 8 px each side" assertion) has slightly more slack than before UI-R14, not less —
  confirmed passing, no follow-up needed.
- Every dock PNG now stretches non-uniformly onto a 60 x 50 (1.2 aspect) box instead of 68 x 56
  (1.214 aspect). The two box aspect ratios are close, but `effects.png` (192x148, ratio 1.297) is
  now the most-stretched icon at ~8.1 % on one axis (was ~6.8 % in the old box); `storage.png`
  (192x170, ratio 1.129) itself stretches ~5.9 %. Both are small, and the smoke test's `ui.screenshot`
  check only asserts colour variety, not per-pixel appearance — worth a glance at the next real
  capture since I did not run the editor interactively (outside this round's ownership).
- `storage.png` already existed before I started (not a placeholder — a real 192x170 PNG under
  `Editor\assets\icons\topbar\`), so Fable's parallel OpenArt icon drop apparently finished before or
  during this round. If Fable's icon pipeline produces a *different* `storage.png` later (e.g. a
  redo), no code here depends on its exact pixel content or aspect ratio beyond the doc-comment
  numbers above — those would just go slightly stale again, same as any other icon swap.
- `CheckOutlineCategoryAtTop(window, "storage")` depends on the two_floor_test fixture
  (`media_soviet\workshop_wip\9000000042\two_floor_test\building.ini`, which the user edits by hand
  per existing project notes) continuing to carry at least one `storage`-category directive
  (currently `$STORAGE_FUEL`). If that line is ever removed from the fixture without another
  storage-category directive replacing it, the Storage header disappears from the Outline entirely
  and this assertion will fail with a clear "header top NaN" style message rather than silently
  passing — worth knowing if that fixture is edited again.
- An unrelated pre-existing stderr line, `objects: unknown spatial kind 'mystery'`, prints during
  `--self-test` alongside the known stale `plaza.obj: FAIL`; both were present and the run still
  reported 63/63 with 0 failed, and neither is touched by anything in this round (self-test has no
  `WorkspaceMode` references). Flagging only so it isn't mistaken for new fallout from this change.
