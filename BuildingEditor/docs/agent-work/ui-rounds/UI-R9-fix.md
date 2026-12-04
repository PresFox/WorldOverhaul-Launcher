# UI-R9 fix: the Menu window must fit its content, the mode bar stays beside the title, the category scroll lands at the top

You are resuming the UI-R9 session once more. Fable's review of the finished tree (build 0
warnings, 63/63, 37/37) found three things in the live Debug build. Fix them, run the build and
the two suites once, extend the report and reply.
Working directory: C:\Program Files (x86)\Steam\steamapps\common\SovietRepublic_Dev\WorldOverhaul\src\BuildingEditor
(edits accepted only here; the ownership rules of the UI-R9 brief still apply, plus the report).

## 1. The Menu window clips its last control
In the live window (380 x 560 DIPs at 143 % scaling) the Editor card's "Quit" button is cut off
by the bottom edge: three cards with headers, twelve controls, 10 px spacing and 16 px margins
need more than 560 px. Required: every control of `MenuWindow` lies fully inside the window's
client area. Implementation: `SizeToContent = SizeToContent.Height` on the window (keep
`Width = 380`, `CanResize = false`, the centred start) and drop the fixed `Height`; if the
headless test then sees a zero or stale height, measure the root StackPanel at width 380 instead
and set `Height` from `DesiredSize.Height` plus the window chrome. Test: in `ui.menu`, after
`ShowMenu()`, `Dispatcher.UIThread.RunJobs()` and a `ForceLayout` of the menu window (like the
main window gets), assert for each of the thirteen named controls that its bounds translated to
the menu window lie inside the window's `Bounds` (reuse `CheckNamedBounds(menu, names)` if it
fits, else a local loop) and that `MenuQuit`'s bottom edge is above the window's client height.
`TotalChecks` stays 37.

## 2. The mode bar sits far from the title
`EditorWindow.cs` ~146-155: the title is in a star column and `leftControls` in an Auto column,
so at 1500 px the title column swallows the free space and the Menu and mode buttons end up
against Undo / Redo. In the earlier rounds they followed the title directly, which the user
placed by screenshot. Required: at every width the Menu button follows the title (its left edge
at most 32 px right of `AppTitle`'s right edge, both translated to the window), the free space
lies between the mode bar and Undo / Redo, and at the 1100 px minimum the title trims first
(ellipsis) with no button clipped. Implementation suggestion: `left` gets `ColumnDefinitions`
"*,Auto,*" where column 0 (the title) is a star column whose `MaxWidth` is the title's desired
width (`appTitle.Measure(Size.Infinity)` once after creation, `DesiredSize.Width` rounded up;
the TextBlock keeps `MinWidth = 160`) and column 2 is an empty spacer star column; or any layout
with the same result. Test: `ui.layout` at 1500x950 asserts the MenuButton-follows-title rule
and `ModeMesh`'s left edge right of `MenuButton`'s right edge; at 1100x700 the existing
assertions stay (nothing clipped, `ModeRouting` left of `UndoButton`) plus the same
MenuButton-follows-title rule.

## 3. The category scroll lands at the bottom
`ScrollOutlineToCategory` uses `ScrollIntoView`, which brings a row below the viewport to the
bottom edge, so Effects / Connections / Assembly / Construction show the header as the last
visible row. Required: the header is the first visible row whenever enough rows follow it;
otherwise the list is scrolled to its end. Implementation: scroll to the last item first
(`ScrollIntoView(items[^1])`), run the layout, then `ScrollIntoView(header)` so the header aligns
to the top edge; or set the ScrollViewer's offset directly. Test: in `ui.modes` for Effects
assert that the "visualization" header row's top edge (translated to `OutlineList`) is within
one row height of the list's top edge, or that the list's ScrollViewer is at its end
(`Offset.Y >= Extent.Height - Viewport.Height - 1`).

## Verification and the report
Run once, after the edits: `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug`
(0 errors), `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --self-test`
(63/63), `dotnet run --project App\WorldOverhaul.BuildingEditor.App.csproj -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke`
(37/37); fix what fails and rerun only the failing suite. Append a section
"## Fix (Fable's review)" to `docs\agent-work\ui-rounds\UI-R9-report.md` with the three changes
and the verification results, and repeat that section in your reply. Budget 60 turns; no other
builds or test runs; never delete anything.
