# UI-R21 report: Building before Mesh in the dock, the origin at the bottom centre, the vertical axis last

STATUS: **DONE**, verified, **including Fable's addition of 14:30 (Designs 5 and 6)**. Debug build
**0 errors / 0 warnings**, `--ui-smoke-test` **39/39** (`TotalChecks` unchanged at 39; the self-test was
not run this round, as the brief directs). Executor: Claude subagent (Opus), 2026-09-24. Nothing ever
failed: the first verification pass (Designs 1–3) was green first time, and so was the correction cycle
that added Designs 5 and 6.

Built exactly the Design section plus the 14:30 addition and nothing more: no new controls, no new
shortcuts, no new files. `GizmoMath.cs`, `SceneTransform.cs`, `SpatialTransform.cs`, `EditorSession.cs`,
`EditHistory.cs`, `BuildingEditorTests.cs`, the assets, the csproj and `build.ps1` were not touched;
`ToolState.Gizmo.cs` was changed only in the `GizmoTarget` record and the one clamp the addition allows.
**`ToolState.cs` was not touched by me** — Fable edited it at 15:16, mid-round, to fix the highlight
labels' edge placement this round's renaming exposed (see risk 1); the verified numbers below are of a
tree that already contains that edit. No Git command, no package, nothing deleted or renamed; the editor
exe, the game and the launcher were never started.

## The two helpers, as coded

Both live in `Editor\Ui\EditorWindow.Transform.cs`, which is now the one place the round's two
conventions are written down (`EditorWindow.Mesh.cs` uses them through the partial class):

```csharp
/// The bottom centre of a box: what "the origin" means since UI-R21. FILE axes.
static Vector3 OriginOf(Bounds3 bounds) =>
    bounds.IsEmpty ? Vector3.Zero : new Vector3(bounds.Center.X, bounds.Min.Y, bounds.Center.Z);

/// A FILE triple (X across, Y up, Z depth) as it is SHOWN: X across, Y depth, Z up LAST.
static Vector3 ToShown(Vector3 file) => new(file.X, file.Z, file.Y);
static Vector3 ToFile(Vector3 shown) => new(shown.X, shown.Z, shown.Y);
```

`OriginOf` guards the empty box (`Bounds3.Empty` is `Min = +inf, Max = -inf`, so the naive form would
hand the gizmo a NaN pivot for a model with no meshes). Only the order is permuted — no sign is
flipped — so the gizmo's Blender colours still read correctly: red X, green Y (depth), blue Z (up).

Fable's addition of 14:30 brought two more, beside them:

```csharp
/// How far down a box may still move before it would go below the floor.
static float MaxDownOf(Bounds3 bounds) => bounds.IsEmpty ? 0f : MathF.Max(0f, bounds.Min.Y);

/// The lowest Y a target may be taken to: the floor, or its own bottom when the file already sinks it.
static float FloorOf(Bounds3 bounds) => bounds.IsEmpty ? 0f : MathF.Min(0f, bounds.Min.Y);
```

`MaxDownOf` is the gizmo's clamp, `FloorOf` the typed field's refusal threshold; they are the same rule
written from the two ends (`MaxDown = minY - Floor`). An empty box is pinned rather than free, since
there is no geometry to protect either way.

## The Euler order as coded, with its derivation

`ModelOrientation.FromEuler` now takes the **shown** triple and applies the vertical axis last:

```csharp
public static Quaternion FromEuler(Vector3 shownDegrees)   // Concatenate(Concatenate(Rx, Rz), Ry)
{
    var x = Quaternion.CreateFromAxisAngle(Vector3.UnitX, Radians(shownDegrees.X));   // file X
    var y = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Radians(shownDegrees.Y));   // file Z, depth
    var z = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Radians(shownDegrees.Z));   // file Y, up — LAST
    return Normalise(Quaternion.Concatenate(Quaternion.Concatenate(x, y), z));
}
```

`ToEuler` is its exact inverse. The derivation (also in the file as a comment): `m` is the row-vector
product `A = Rx(a) · Rz(b) · Ry(c)` and System.Numerics' rotations are
`Rx = [1,0,0; 0,ca,sa; 0,-sa,ca]`, `Rz = [cb,sb,0; -sb,cb,0; 0,0,1]`, `Ry = [cc,0,-sc; 0,1,0; sc,0,cc]`,
so

```
M11 = cb·cc              M12 = sb        M13 = -cb·sc
M21 = sa·sc - ca·sb·cc   M22 = ca·cb     M23 = ca·sb·sc + sa·cc
M31 = sa·sb·cc + ca·sc   M32 = -sa·cb    M33 = ca·cc - sa·sb·sc
```

Hence `b = asin(M12)`; away from the gimbal `M32 / M22 = -tan a` and `M13 / M11 = -tan c`, i.e.
`a = atan2(-M32, M22)`, `c = atan2(-M13, M11)`. At `|sin b| >= 0.999999` (`cb = 0`) the matrix depends
only on `a + c` for `sb = +1` and only on `c - a` for `sb = -1`, so the rule **first = 0, third takes the
rest** is `a = 0`, `c = atan2(M31, M33)` — one expression for both signs. The gimbal case is therefore a
building **rolled ±90° about the depth axis**, not the common quarter turn about the vertical, which now
always reads back exactly as typed. `ui.mesh.panel`'s round trip and its three single-axis readbacks
prove it.

## The floor rule and the upward scale (Designs 5 and 6, the 14:30 addition)

**Design 5, the gizmo.** `GizmoTarget` gained a third positional member with a default, so no
construction site outside `RefreshGizmo` had to change:

```csharp
public sealed record GizmoTarget(int? MeshIndex, Vector3 Pivot, float MaxDown = float.PositiveInfinity);
```

`RefreshGizmo` fills it with `MaxDownOf` of the same box it took the pivot from — the whole model's or the
selected node's — so the headroom is recomputed after every commit. In `ToolState.Gizmo.cs`
`MoveGizmoDrag`, the Move case ends with

```csharp
if (_gizmoTarget is { } moveTarget)
    drag.Delta.Y = MathF.Max(drag.Delta.Y, -moveTarget.MaxDown);
```

which sits **after** both snap calls, so the clamp wins over the snap and a snapped drag stops exactly on
the floor rather than a step below it. One clamp covers all three Move handles (axis arrows, plane
squares, view circle) because they all land in that case. `BuildGizmoLayout` draws a Move gizmo at
`pivot + drag.Delta`, so the drawn handles stop with the target and the two never separate. A drag that
is clamped to nothing leaves `drag.Moved` false, so its release comes through as **Cancel**: no preview,
no history entry, no dirty flag — which is exactly right and the checks assert it. Reading `_gizmoTarget`
rather than a frozen copy is safe because `SetGizmo` cancels any running drag and `ApplyModel` skips
`RefreshGizmo` while one runs, so the target cannot change mid-drag.

**Design 5, the panel.** `CommitTransformField`'s Move branch refuses a below-floor vertical before it
builds anything, alongside the other invalid cases:

```csharp
if (index == 2 && typed < FloorOf(TransformTargetBounds(target)) - TransformMetreEpsilon)
{
    field.BorderBrush = EditorTheme.DangerText;
    return;
}
```

The epsilon lets an already-sunken target be retyped at its own value (a no-op) instead of reddening.
Rotations are not clamped, as asked.

**Design 6** needed no code: with the pivot at the bottom centre, a Height field, a vertical cube drag, a
plane square and the white ring all keep the target's lowest point where it is and grow it upward. The
tests prove it in four places (see below).

## Changed paths and what they do now

* **`Editor\Ui\ToolState.Gizmo.cs`** — the `GizmoTarget` record's new `MaxDown` member with its doc, and
  the one clamp in `MoveGizmoDrag`. Nothing else in the file: not the layout, the hit test, the other two
  tools, `GizmoMatrixOf` or the three `Invoke` sites. `GizmoTarget` is a record, so `SetGizmo`'s
  `_gizmoTarget == target` short circuit now also compares `MaxDown` — which is what you want, since a
  target that has used up its headroom is a different target.
* **`Editor\Ui\EditorWindow.cs`** — `BuildModeDock` inserts `WorkspaceMode.Building` before
  `WorkspaceMode.Mesh`; the dock adds its children in `_modeButtons`' insertion order, so that one swap
  is the whole change. Names, assets, sizes, tooltips, `SetMode`, the default mode at start and the
  `WorkspaceMode` enum are untouched. The doc comment now states the order.
* **`Editor\Ui\EditorWindow.Transform.cs`** — the five helpers above; `RefreshTransformPanel`'s Move
  branch is now caption **"Origin"** with labels X / Y / Z and values `ToShown(OriginOf(bounds))`;
  `CommitTransformField`'s Move branch refuses a below-floor vertical and otherwise builds the slide in
  shown axes and converts it back,
  `Matrix4x4.CreateTranslation(ToFile(WithComponent(Vector3.Zero, index, typed - shown)))`, so a typed X
  moves along file X, a typed Y along file Z and a typed Z along file Y. The Scale and Rotate branches
  are unchanged code — they already went through `target.Pivot` and `_transformShown`, which now carry
  the new pivot and the new axis order — with their comments corrected.
* **`Editor\Ui\EditorWindow.Mesh.cs`** — `RefreshGizmo` builds both targets with `OriginOf` and
  `MaxDownOf`: `new GizmoTarget(null, OriginOf(bounds), MaxDownOf(bounds))` for the whole model and the
  same pair off the node's own box for a node. The pivot and the headroom both follow
  the model after every commit through the existing `ApplyModel` → `RefreshGizmo` path.
  `UpdateMeshHighlight` labels the selected node with `ToShown(mesh.Bounds.Extent)`, so "X" is the file X
  extent, "Y" the file Z extent and "Z" the file Y extent. `RotateModel` / `ScaleModel` keep the **world**
  origin (API-only; their doc comments now say so in as many words, and why).
* **`Editor\Ui\ModelOrientation.cs`** — `FromEuler` / `ToEuler` as above, with the derivation as a
  comment and the gimbal constant's doc rewritten (it is the *second* shown turn that locks now).
  Everything else in the file — the `ConditionalWeakTable`, `Of`, `Set`, `Carry`, `Forget`, `Delta`,
  `MatrixAbout` — is unchanged.
* **`Editor\Tests\UiSmokeTests.cs`** — `TotalChecks` still 39, no check added or removed.
  * `ui.modes`: the order array and `CheckOnlyModeToggle`'s list are Building-then-Mesh;
    `CheckDockButtonsUniform`'s left-to-right order likewise (it measures the nine gaps, so its order is
    load-bearing); the `NamedControls` list follows for consistency.
  * `ui.mesh.transform`: the whole model's pivot is asserted to be the bottom centre of the loaded
    bounds (1e-4) **and** provably not the box centre; every `AimAt(window, Vector3.Zero)` became
    `AimAt(window, GizmoWorld(window))`; the Y-ring turn now measures the connection's offset from the
    **pivot** rather than its distance from the world origin (the pivot moved, so the old form no longer
    describes the same physics); the white-ring ×2 additionally asserts the model's `Min.Y` is unchanged
    (1e-3) and checks the dead square's corners against `pivot + ratio · (corner - pivot)` with the
    ratio read back off the model; the node target's pivot and the pivot it follows to are the node's
    bottom centre. Plus the floor rule: the loaded fixture's `MaxDown` is 0 and a Y-arrow drag pushed
    220 px back through the pivot leaves its min Y at −0.40 with no entry and no dirty flag, while the
    same drag upwards raises it; lifted to 0.50 through the Origin field its `MaxDown` is 0.50 and the
    same downward drag lands it on exactly 0 with no headroom left; and node 2, lifted to 0.50 through
    its own Origin field (so the assertion holds whatever the fixture's node 2 looks like), lands on
    exactly 0 too while node 0 stays put.
  * `ui.mesh.panel`: caption "Origin"; fields = (centre X, centre Z, **min Y**) formatted "0.00", with
    an assertion that the fixture's bottom differs from its mid-height so field 2 is provably the bottom
    (on the fixture: `-0.40`, not `2.10`); typing **Z = 0** stands the model on the floor with its X and
    Z bounds untouched and the connection front raised by the same 0.40; typing **Y = 10** moves along
    file Z with the connection following in Z and unchanged in X; typing **X = 10** moves along file X;
    the three undo; Size unchanged except that the Height scale now also asserts the floor stays put and
    the Length scale's dead-square corners are measured about the pivot; Rotation types the quarter turn
    on the **third** field, zeroes it again, then rolls 90° about the depth field and turns 90° about the
    vertical on top for the round trip, and zeroes all three; the node section reads (centre X, centre Z,
    min Y) and asserts the three highlight labels; the gizmo ring check reads ±90.0 on the third field.
    Plus the floor rule and the upward scale: standing on the floor, a typed Origin Z of `-1` only
    reddens the border with no entry and no change, and retyping `0` clears it again without an entry;
    the typed Height of 10 also asserts the model's min Y is unchanged (1e-3), i.e. it grew upward.
  * New helpers `BottomCentre(Bounds3)` (the rule spelled out again on purpose — the window's `OriginOf`
    is private, so the checks fail if it ever stops being the bottom centre) and `GizmoWorld(window)`.
* **`README.md`** — the mode-button list reads "Building, Mesh, …" with the user's quote; "The transform
  gizmo" gained a paragraph on the origin (bottom centre, model and node alike, Rotate and Scale about
  it, the pivot following the model), a paragraph on the floor rule and the upward scale with the user's
  quote (every Move handle and the typed field, the clamp after the snap, the gizmo stopping with the
  building, rotations explicitly not clamped), and now says `RotateModel` / `ScaleModel` keep the world
  origin deliberately; "The transform panel" renames Move's row to **Origin**, explains 0 / 0 / 0 and
  typing Z = 0, notes that Scale grows upward from the origin, lists the below-floor Origin Z among the
  red-border cases, adds the Blender-style axis paragraph (file X, then file Z, then file Y; order only,
  no sign flip; Size and the Inspector unchanged) and rewrites the absolute-rotation paragraph for the
  X → Y → Z-in-the-shown-frame order with the gimbal case named as a depth roll; the Edit nodes
  paragraph now says what the three highlight labels mean.
* **`docs\agent-work\ui-rounds\UI-R21-report.md`** — this report.

## Verification (from `…\src\BuildingEditor`, PowerShell 7)

| # | Command | Exit | Result |
| --- | --- | --- | --- |
| 1 | `dotnet build App\WorldOverhaul.BuildingEditor.App.csproj -c Debug` | 0 | **Build succeeded. 0 Warning(s), 0 Error(s)** |
| 2 | `dotnet run --project App\… -c Debug --no-build -- --ui-smoke-test test-work\ui-smoke` | 0 | **39/39 checks, 0 failed, 0 skipped** |

Nothing failed at any point, so nothing was rerun for a fix. The pair was run three times in all: once
after Designs 1–3 were written (green), once after a one-line stale comment was corrected, and once more
after the 14:30 addition's Designs 5 and 6 went in (green again). A fourth smoke run confirms the tree as
delivered after the node floor check was rewritten to lift node 2 to a known 0.50 m first, so that its
assertion does not depend on where the fixture happens to put that node's bottom. The self-test was not
run (the brief: none of its checks touch this round's files; the publish gate runs it).

What the run proves beyond the behaviour it keeps: the dock lists Building before Mesh with all ten
boxes still uniform and equally spaced at 1500x950 and 1100x700; the gizmo's pivot is the bottom centre
for the whole model and for node 2, and follows a committed drag; a whole-model scale leaves the model's
floor where it was; a quarter turn about the vertical still swaps the card's Length and Width, still
carries the connection (now about the pivot) and still swaps the dead square's extents; the panel's first
row reads the origin with the vertical last; typing Z = 0 lifts the building onto the floor and takes the
connection with it; typing Y moves along file Z; the Euler round trip holds for a depth roll plus a
vertical turn and zeroing the three restores the loaded extents; the node's highlight labels carry the
shown order; the save step still zeroes the rotation fields and the reload still hands the pristine
fixture to the 27 checks that follow. For the addition: the fixture cannot be dragged down at all, the
same drag up works, a model or a node lifted clear comes down and stops on exactly 0, a typed Origin Z of
−1 only reddens, and every vertical scale — the typed Height and the white ring — leaves the lowest point
where it was.

## Risks for Fable

1. ~~**The node highlight's labels sit on the wrong edges.**~~ **Fixed in the tree by Fable at 15:16, not
   by me.** For the record: renaming the labels in the shown order (Design 3) left `ToolState.BuildLabels`
   drawing "Y" (the depth extent) along the box's **vertical** edge and "Z" (the height) along its
   **depth** edge, because that method places `Labels[1]` on the vertical edge and `Labels[2]` on the
   depth edge. `ToolState.cs` is forbidden by "Files and ownership" (the Addition's carve-out covers
   `ToolState.Gizmo.cs` only), so this round could only produce the mismatch and flag it. Fable swapped
   the second and third `Vector3` placements in `BuildLabels` while the round was running, which is
   exactly right: "X" now sits on the bottom X edge, "Y" on the bottom depth edge and "Z" up the
   vertical edge. That edit is in the tree **before** the last green build and smoke run, so the verified
   numbers below include it. Nothing else in `ToolState.cs` changed and the checks needed no adjustment
   (they assert the label strings, which are unaffected by where the labels are drawn).
2. **The gizmo now sits on the floor under the building**, not out at the world origin. Its −Y half and
   its three plane squares are inside or under the building's base and the terrain decals. The README
   says the gizmo is drawn on top of the building, so it should stay visible and grabbable, but no frame
   has ever been looked at: worth one live check with Move, Rotate and Scale on a tall building, and on a
   building whose model is far from the world origin.
3. **`RotateModel` / `ScaleModel` still use the world origin**, which is now a *different* point from the
   gizmo's pivot rather than the same one. They are API-only with no control bound to them and the tests
   drive them that way, but the gap is wider than it was; if either ever gets a button it must go through
   `CommitTransform`. Their doc comments and the README now say this out loud.
4. **A depth or X turn moves the origin, so typing it back to 0 does not put the building back where it
   stood.** A turn about the *vertical* is idempotent — the pivot's XZ is the box's own footprint centre,
   which a vertical turn leaves in place, so the model returns exactly (the check asserts it). A 90° roll
   about the depth axis moves the bottom centre by (−2.5, −18, 0) on the fixture, and the reverse turn
   then happens about the new pivot: the extents come back but the position does not. The user will see
   the new numbers in the Origin row and can type them back, but "undo by retyping 0" only works axis by
   axis for the vertical. The smoke test asserts extents only, exactly as the brief specified.
5. **A whole-model Scale now grows the dead squares about the model's footprint centre**, not about the
   world origin. For a building whose ini objects are laid out around the world origin while the model
   sits off-centre, the squares now *move* as well as grow. This is the direct consequence of Design 2
   (Scale about the origin) and is what makes a typed Length keep the footprint centred, but it is a
   behaviour change the user has not seen on screen. UI-R20a's enclosing-rectangle rule still applies on
   top of it for odd-angle turns.
6. **The floor rule is about the bounding box, not the geometry.** A building whose lowest *vertex* is a
   foundation stub is held up by that stub; and because a turned model's box grows, a rotation followed by
   a move has less headroom than the same move before the turn. Rotations themselves are not clamped (not
   asked), so a turn about X or the depth axis can push a corner below zero — after which the model cannot
   be moved down at all any more, because its box is then underground. The way out of that is undo or a
   typed Origin Z, not a drag.
7. **A fully clamped drag reports as a cancel.** Press the Y arrow on a model that is already on the
   floor, push down, release: nothing happens at all — no move, no history entry, no dirty star (the check
   asserts exactly that). It is the right outcome, but on screen it may read as "the gizmo did not
   respond", because the handle simply stops following the pointer downward. There is no feedback saying
   "you have hit the floor"; the addition asked for none, so none was added.
8. **`MaxDown` is part of a public record's equality.** `SetGizmo` short circuits on
   `_gizmoTarget == target`, so a target that has used up its headroom now counts as a different target
   and forces a rebuild — which is what you want, and in practice the pivot changes with it anyway. Note
   that anything outside the editor constructing a `GizmoTarget` gets `float.PositiveInfinity`, i.e. no
   floor, by default. `GizmoTarget`'s doc comment was rewritten for both the new pivot and `MaxDown`, so
   the stale wording that UI-R21's first pass had to leave behind is gone.
9. **`asin` near ±90° is coarse.** `b = asin(M12)` loses about half the float precision at the gimbal, so
   a typed 90° depth roll reads back as ≈89.98° internally; the panel's "0.0" format hides it and the
   quaternion round trip is unaffected (gap ≈ 1e-8), but a future readout with more decimals would show
   it. The gimbal threshold is unchanged from UI-R20b (`0.999999`), and the common case — a quarter turn
   about the vertical — no longer goes anywhere near it, which is a genuine improvement over UI-R20b.
10. **What the headless test cannot see.** The "Origin" caption is one character wider than "Center", so
    the panel's card grew slightly (`ui.layout` still passes at both sizes, with no overlap and inside the
    view); a sunken model shows a negative number in the third field, which has never been looked at in
    the 84 px right-aligned box; nothing checks that the user reads "Y" as depth rather than height
    without a hint in the UI — the panel has no legend, per "build exactly this and nothing more"; and the
    feel of a clamped drag (the handle going dead against the floor while the pointer keeps moving) has
    only ever been measured in numbers, never seen.

## Fable's review (2026-09-24, after the report)

Accepted on the report and on live captures of the Debug build (`scratchpad\ui21-*.png`): the dock reads
Menu, Building, Mesh, …; the Move, Rotate and Scale gizmos sit on the fixture's bottom centre under the
upper slab and stay readable there (risk 2 looked at); the Origin row reads 0.00 / −1.90 / −0.40, the
third number being the file's sunken bottom; with Edit nodes on, `upper_slab` shows "X 36.00 m" along
its X edge, "Y 34.30 m" along its depth edge and "Z 0.40 m" up its corner (the `BuildLabels` fix of
risk 1), and its Origin Z reads 3.60, the slab's bottom.

One defect found and fixed by Fable, older than this round: the Size row's Length field showed "44.8C" —
the "0" clipped by the box's right border — in this round's capture and in UI-R20's
(`ui20-panel-scale.png`), while a node's "34.30" in the same field was fine. The fields right-aligned the
TEXT PRESENTER inside the box (`HorizontalContentAlignment = Right`), and the presenter kept the width it
had been measured with for the narrower "0.00" of the Origin row, so the wider text set on the Move →
Scale switch started at the old left edge and overflowed. The fields now right-align through the text
layout instead (`TextAlignment = TextAlignment.Right`, `EditorWindow.Transform.cs`), which stretches the
presenter to the box; rebuilt Debug (0 warnings) and captured again: `ui21-zoom-scale-fixed.png` shows
"44.80" inside its padding, `ui21-zoom-move-fixed.png` the Origin row unchanged. The publish gate's own
run of the suites covers the change.

Also for the record: the capture script's dock formula `(252 + i·64 + 30)·1.4373 + 10` put Mesh at
x 599, which is the gap before Connections on the 2176-px frame; the measured centres are Menu 368,
Building 461, Mesh 555, Connections 648, … Routing 1203 at y 1315 (`ui21-capture.ps1`,
`ui21-capture2.ps1`).
