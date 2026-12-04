# P3-T2 resume: finish milestone 6 (smoke checks, palette layout, docs, report)

Your previous run stopped at the 300-turn cap right after copying the icons and adding the
csproj resource, before the `ui.spatial.*` smoke checks, the docs and the report. Fable checked
the tree you left: both projects build, `--self-test` 35/35, `--ui-smoke-test` 12/12, and a real
`--screenshot` run (1552x991, 83 colours) shows the road decal at the model edge and the dead
square, so D2 is satisfied. Milestones 1-5 stay as they are unless a smoke check finds a bug.
Do not rewrite ToolState or the rendering; finish what is listed here, in this order, keeping
both builds green after each item.

Fable already changed one line while you were stopped: `EditorWindow.Outline.cs` now sets the
Remove button's Content to a `TextBlock` (a string Content goes through AccessText and showed
"$NAMESTR"). Keep that. Apply the same rule to any Button/TabItem/CheckBox whose string
content can contain an underscore (token names): use a TextBlock or double the underscore.

## 1. Palette strip layout (found in the 1500x950 and 1100x700 captures)

The strip is a horizontal StackPanel inside a horizontal ScrollViewer, so at 1500 px only the
Connections group and half of Bays & strips are visible; Markers and Tools are off-screen and no
scrollbar shows. The Tools group (four rows) and the Markers group also make the strip about
200 px tall. And the Markers palette includes the 44 `connection`-style tokens, which
`ConnectionModel` owns. Change `EditorWindow.Palettes.cs` to:

- Markers palette: exclude every token whose `SpatialSpec.Style` is `connection` (the
  Connections palette covers the 24 common kinds; the remaining connection kinds are added
  through the Outline's Add picker, as in the web tool) and the three bay tokens as now. That
  leaves about 43 buttons over 14 styles.
- The three palettes go into a `TabControl` named `PaletteTabs` with TabItems "Connections",
  "Bays & strips", "Markers" (header FontSize 12, TabItem content = the existing WrapPanel with
  its existing Name; keep `_connectionButtons` etc.). Each WrapPanel wraps within the viewport
  column width: no horizontal ScrollViewer anywhere in the strip. In the Markers tab keep the
  style grouping as a small caption inside each button's tooltip, "<label> (<style>)", and sort
  the buttons by style then label; the per-style columns go away (they cannot wrap).
- The tools (Snap caption + SnapBox, UndergroundToggle, ConnectUndergroundToggle,
  ImportUndergroundButton, RailDirectionButton, EndOfLineToggle) move into one `WrapPanel`
  named `ToolsRow` placed above the PaletteTabs, so at 1100 px wide they wrap to a second row
  instead of overflowing. Arming a palette button must still select its tab's content as
  today; `RefreshArmedHighlight` keeps working.
- Both captures must show the palettes fully inside the window; the viewport host must keep at
  least 350 px of height at 1100x700 (assert this in `ui.layout`, see below).

## 2. Smoke checks (Tests\UiSmokeTests.cs)

Add the six `ui.spatial.*` checks exactly as the brief's "Smoke checks" section lists them
(fixture, place, connection, assembly, save, underground), driven through
`IViewportInputHandler` with synthetic events at positions from `Viewport.ToScreen` (or the
ToolState methods directly where the brief names them: ArmMarker, DuplicateSelected,
LiftSelected, DeleteSelected, ArmConnection, ArmAssembly, SetAssembly). Notes:

- They run on the same throwaway temp copy of the fixture the current checks use; nothing is
  written into the game folders.
- `ui.spatial.fixture` also asserts the icon resources load headless: `PaletteConnections` has
  24 Buttons each containing an `Image` with a non-null Source, `PaletteAssemblies` has 12
  Buttons with images (the source folders hold 25 connection and 12 assembly PNGs, not the
  28/13 the brief said; say so in the report).
- `ui.spatial.place` and `ui.spatial.connection` write the captures
  `spatial-after-place.png` and `spatial-after-copy.png` into the output directory after the
  place and after the copy (window 1500x950, Inspector tab shown for the selection). Headless
  has no GL, so the captures show labels, HUD, palettes and Inspector, not decals; say so in
  the report.
- Extend `ui.layout`: at 1500x950 and 1100x700 every descendant of `ToolsRow` and of the
  selected palette tab content lies inside the window bounds, and `Host` (the viewport host)
  is at least 350 px tall at 1100x700.
- Every check ends by restoring the document to the fixture text (Undo or `ReplaceText`) so the
  following checks keep their expectations; `ui.edit.*` and `ui.close` must keep passing.
- Update the `TotalChecks` constant and the README's check count (twelve becomes eighteen).

## 3. Docs

- README.md: describe the palette strip (tabs, tools row), placing with two clicks, the
  Inspector Position card, copies, wheel lift, Delete/Escape, the Underground view and the
  import button, and the new smoke checks. Keep the existing sections.
- status.md: one phase 3 entry (P3-T1 spatial layer + P3-T2 viewport tools) in the file's
  existing style, mentioning that only building.ini and the imported underground NMF/MTL are
  written into the building folder, and only for writable buildings.

## 4. Verification and report

- `dotnet build Editor\...csproj`, `dotnet build App\...csproj`;
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --self-test` (35/35);
  `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --ui-smoke-test artifacts\ui`
  (18/18, all `ui.*` PASS). Leave `artifacts\` in place; Fable moves it out (do not delete).
- `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -- --screenshot artifacts\phase3.png`
  exits 0; report the printed size and colour count.
- Write `docs\agent-work\phase-3\P3-T2-report.md`: STATUS; every changed path with its
  behaviour (milestones 1-6, including what the first run built); each command with exit status
  and the smoke lines; the icon counts; decisions for Fable (anything you deviated from the
  brief, with the reason); known limits.

Budget: up to 200 turns. Stop rules as in the brief: never leave a half-wired handler; if the
budget runs low, write the report with a resume checkpoint first.
