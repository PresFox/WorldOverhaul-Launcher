using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The transform panel floating over the top-left of the 3D view, right of the Cut column (UI-R20,
/// the user's request of 2026-09-24 — "let's add a transparant background little menu there that
/// gives the option to manually change center coordinates when moving, length, width and height when
/// scaling and degrees per axis when rotating"). It shows exactly three numbers, whichever the active
/// transform tool is about, and a typed value goes through the same <c>CommitTransform</c> the gizmo's
/// own drags use, so it is one undo entry that carries the model and the <c>building.ini</c> objects
/// together.
/// <para>
/// This file also fixes the two conventions UI-R21 introduced for the whole of Mesh mode: where a
/// model's <b>origin</b> is (<see cref="OriginOf"/> — the bottom centre of a box, so 0 / 0 / 0 means
/// centred on the world origin and standing on the floor) and how a triple of coordinates is
/// <b>shown</b> (<see cref="ToShown"/> / <see cref="ToFile"/> — Blender's order, with the vertical
/// axis last).
/// </para>
/// </summary>
public sealed partial class EditorWindow
{
    /// <summary>The gap the panel keeps from the Cut column's right edge, and its width per field.</summary>
    const double TransformPanelGap = 12;
    const double TransformPanelTop = 8;
    const double TransformFieldWidth = 84;

    /// <summary>The panel body's rows: the caption over three label + field rows, or over the one
    /// row a yaw-only target's Rotation shows (UI-R22; see <see cref="ShowTransformRow"/>).</summary>
    const string TransformRowsAll = "Auto,Auto,Auto,Auto";
    const string TransformRowsLastOnly = "Auto,Auto";

    /// <summary>The number of decimals each mode shows (and parses back): metres to a centimetre,
    /// degrees to a tenth.</summary>
    const string TransformMetreFormat = "0.00";
    const string TransformDegreeFormat = "0.0";

    /// <summary>A typed value this close to the one on show changes nothing and pushes no history.</summary>
    const float TransformMetreEpsilon = 1e-4f;
    const float TransformDegreeEpsilon = 1e-3f;

    Border _transformPanel = null!;
    Grid _transformBody = null!;
    TextBlock _transformCaption = null!;
    readonly TextBlock[] _transformLabels = new TextBlock[3];
    readonly TextBox[] _transformFields = new TextBox[3];

    /// <summary>What each field currently shows, and in which format, so a commit can tell a real
    /// edit from a re-Enter and reformat the field afterwards. In Rotation mode the three are the
    /// target's Euler triple, which is what a typed value replaces one component of.</summary>
    readonly float[] _transformShown = new float[3];
    string _transformFormat = TransformMetreFormat;

    /// <summary>
    /// The <b>origin</b> of a box: its bottom centre — the centre of its footprint at its lowest point
    /// (UI-R21, the user's request of 2026-09-24 — "Set the origin on bottom, so 0,0,0 means the
    /// building is both centered and on the floor"). This is the point the transform panel's first mode
    /// reports and the point the gizmo sits on, turns about and scales about, for the whole model and
    /// for a single node alike, so a typed height keeps the building on the floor and a typed length
    /// keeps its footprint centred. In FILE axes (X across, Y up, Z depth); an empty box has no origin
    /// and reads as the world origin.
    /// </summary>
    static Vector3 OriginOf(Bounds3 bounds) =>
        bounds.IsEmpty ? Vector3.Zero : new Vector3(bounds.Center.X, bounds.Min.Y, bounds.Center.Z);

    /// <summary>
    /// How far down a box may still be moved, in metres, before it would go below the floor (UI-R21
    /// Design 5, the user's request of 2026-09-24 — "when moving, make sure that a building mesh cannot
    /// be moved underground"): <c>max(0, its min Y)</c>. So a box standing above ground may come down to
    /// Y = 0 and no further, a box already partly underground may not come down at all — and neither is
    /// ever pushed UP by the rule, because a sideways move leaves its min Y alone. An empty box has no
    /// geometry to protect and is pinned.
    /// </summary>
    static float MaxDownOf(Bounds3 bounds) => bounds.IsEmpty ? 0f : MathF.Max(0f, bounds.Min.Y);

    /// <summary>The lowest Y a target may be taken to: the floor, or its own bottom when the file
    /// already has it underground. The typed Origin Z is refused below this.</summary>
    static float FloorOf(Bounds3 bounds) => bounds.IsEmpty ? 0f : MathF.Min(0f, bounds.Min.Y);

    /// <summary>
    /// A FILE triple (X across, Y up, Z depth) as it is SHOWN to the user in Mesh mode: Blender's
    /// order, X across, Y depth and the vertical axis LAST (UI-R21, the user's request of 2026-09-24 —
    /// "Make up the last of the three coordinates"). Only the order changes; no sign is flipped, so the
    /// gizmo's own colours still match — red X, green Y (depth), blue Z (up).
    /// </summary>
    static Vector3 ToShown(Vector3 file) => new(file.X, file.Z, file.Y);

    /// <summary>The inverse of <see cref="ToShown"/>: a shown triple back in file axes. It is the same
    /// swap of the last two components, written out so a call site says which way it reads.</summary>
    static Vector3 ToFile(Vector3 shown) => new(shown.X, shown.Z, shown.Y);

    /// <summary>The panel over the view: a caption over three label + field rows.</summary>
    Control BuildTransformPanel()
    {
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto," + TransformFieldWidth.ToString(CultureInfo.InvariantCulture)),
            RowDefinitions = new RowDefinitions(TransformRowsAll),
            RowSpacing = 4,
        };
        _transformBody = body;

        _transformCaption = new TextBlock
        {
            Name = "TransformCaption",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = EditorTheme.BandTextBright,
            Text = "",
        };
        Grid.SetRow(_transformCaption, 0);
        Grid.SetColumn(_transformCaption, 0);
        Grid.SetColumnSpan(_transformCaption, 2);
        body.Children.Add(_transformCaption);

        for (int i = 0; i < 3; i++)
        {
            int index = i;
            var label = new TextBlock
            {
                Name = "TransformLabel" + i.ToString(CultureInfo.InvariantCulture),
                FontSize = 11,
                Foreground = EditorTheme.BandTextBright,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                Text = "",
            };
            // The overlay scheme does not restyle a TextBox, so the launcher's input colours are set on
            // the field itself; a local value also survives the Fluent hover / focus states, which is
            // what keeps the invalid red border visible while the field is focused.
            //
            // The numbers are right-aligned by the TEXT LAYOUT (TextAlignment), not by right-aligning
            // the text presenter inside the box (HorizontalContentAlignment): the presenter kept the
            // width it was measured with for a narrower text, so a wider one set later ("0.00" →
            // "44.80" on a Move → Scale switch) started at the old left edge and was clipped by the
            // box's right border (seen live on 2026-09-24). Stretched to the box, the presenter has
            // nothing to clip.
            var field = new TextBox
            {
                Name = "TransformField" + i.ToString(CultureInfo.InvariantCulture),
                Width = TransformFieldWidth,
                FontSize = 12,
                MinHeight = 26,
                Padding = new Thickness(6, 2),
                TextAlignment = TextAlignment.Right,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = EditorTheme.Input,
                Foreground = EditorTheme.Text,
                BorderBrush = EditorTheme.InputBorder,
                BorderThickness = new Thickness(1),
                Text = "",
            };
            // The Inspector's numeric pattern: commit on Enter and on focus loss.
            field.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitTransformField(index); };
            field.LostFocus += (_, _) => CommitTransformField(index);

            _transformLabels[i] = label;
            _transformFields[i] = field;
            Grid.SetRow(label, i + 1);
            Grid.SetColumn(label, 0);
            Grid.SetRow(field, i + 1);
            Grid.SetColumn(field, 1);
            body.Children.Add(label);
            body.Children.Add(field);
        }

        _transformPanel = new Border
        {
            Name = "TransformPanel",
            Padding = new Thickness(8),
            Margin = new Thickness(TransformPanelGap, TransformPanelTop, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = false,
            Child = body,
        };
        OverlayTheme.Apply(_transformPanel);
        _transformPanel.CornerRadius = new CornerRadius(4);
        // "Transparant background": the overlay card's own colour at half its alpha, so the view reads
        // through the panel (UI-R20 Design 6).
        _transformPanel.Background = EditorTheme.OverlayCardTranslucent;

        // The panel sits right of the Cut column, so it follows that card's arranged width (a Bounds
        // change is raised inside the arrange pass) and the view's own size, as PlaceEditDock does.
        _viewStrip.PropertyChanged += OnViewStripBoundsChanged;
        Host.SizeChanged += (_, _) => PlaceTransformPanel();
        PlaceTransformPanel();
        return _transformPanel;
    }

    void OnViewStripBoundsChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.BoundsProperty) PlaceTransformPanel();
    }

    /// <summary>Keeps the panel 12 px right of the Cut column, whatever width that card takes.</summary>
    void PlaceTransformPanel()
    {
        if (_transformPanel == null || _viewStrip == null) return;
        double left = _viewStrip.Bounds.Right + TransformPanelGap;
        if (Math.Abs(_transformPanel.Margin.Left - left) > 0.5)
            _transformPanel.Margin = new Thickness(left, TransformPanelTop, 0, 0);
    }

    /// <summary>The instance whose orientation the Rotation fields report: the model itself, or the
    /// selected node's mesh (UI-R20 Design 7). Null before a model is loaded.</summary>
    object? OrientationKey(GizmoTarget target)
    {
        if (_modelEdit is not { } edit) return null;
        if (target.MeshIndex is int index && index >= 0 && index < edit.Current.Meshes.Count)
            return edit.Current.Meshes[index];
        return edit.Current;
    }

    /// <summary>
    /// Re-reads the panel from the gizmo's target: visible exactly while there is one in Mesh mode,
    /// Origin / Size / Rotation per tool. A field the user is typing in keeps its text — a preview or
    /// another panel's refresh must not swallow a half-typed number — unless it is the one
    /// <paramref name="force"/> names, which is how a committed field reformats itself.
    /// <para>
    /// Every triple here is in the SHOWN order of <see cref="ToShown"/>: X across, Y depth, Z up last.
    /// </para>
    /// </summary>
    void RefreshTransformPanel(int? force = null)
    {
        if (_transformPanel == null) return;
        var target = _workspaceMode == WorkspaceMode.Mesh ? _toolState?.GizmoTarget : null;
        _transformPanel.IsVisible = target != null && _modelEdit != null;
        if (target == null || _modelEdit == null) return;

        var bounds = TransformTargetBounds(target);
        switch (_activeTool)
        {
            case TransformTool.Scale:
                // The card's naming, kept here: Length is the Z extent, Width X, Height Y.
                ShowTransformRow("Size", ["Length", "Width", "Height"],
                    bounds.Extent.Z, bounds.Extent.X, bounds.Extent.Y, TransformMetreFormat, force);
                break;
            case TransformTool.Rotate:
            {
                // Absolute: how far the target stands from the orientation of the file on disk, as the
                // shown Euler triple (about file X, then file Z, then the vertical file Y last).
                //
                // A YawOnly target — the whole model — may only turn in the floor plane (UI-R22, the
                // user's request of 2026-09-24 — "Let's allow rotating the entire mesh only on the floor
                // plane"), so it shows the vertical row ALONE: Z°, the third. Its X° and Y° are 0.0 by
                // construction, since a vertical turn is the only one the UI can apply to it, and they
                // are still written into _transformShown behind the hidden rows. A node keeps all three.
                var euler = ModelOrientation.ToEuler(ModelOrientation.Of(OrientationKey(target)));
                ShowTransformRow("Rotation", ["X°", "Y°", "Z°"],
                    euler.X, euler.Y, euler.Z, TransformDegreeFormat, force, lastRowOnly: target.YawOnly);
                break;
            }
            default:
            {
                // The target's ORIGIN — its bottom centre, not its centre — so 0 / 0 / 0 reads
                // "centred on the world origin, standing on the floor" (UI-R21).
                var origin = ToShown(OriginOf(bounds));
                ShowTransformRow("Origin", ["X", "Y", "Z"],
                    origin.X, origin.Y, origin.Z, TransformMetreFormat, force);
                break;
            }
        }
    }

    /// <summary>
    /// Writes one mode into the panel: its caption, its three labels and its three values in the format
    /// that mode parses back. <paramref name="lastRowOnly"/> shows the THIRD row alone and hides the
    /// label AND the field of the other two — the Rotation row of a target that may only turn in the
    /// floor plane (UI-R22, see <see cref="GizmoTarget.YawOnly"/>). Every other call leaves it false,
    /// which is what puts the two rows back, so Move ("Origin") and Scale ("Size") always show all
    /// three. All three <c>_transformShown</c> entries are written either way, hidden or not, so
    /// <see cref="CommitTransformField"/> always reads a consistent triple.
    /// </summary>
    void ShowTransformRow(string caption, string[] labels, float first, float second, float third,
        string format, int? force, bool lastRowOnly = false)
    {
        _transformCaption.Text = caption;
        _transformFormat = format;
        // A collapsed row still counts for the grid's RowSpacing, which left the lone Z° row 8 px
        // lower under its caption than a first row sits (seen live on 2026-09-24). So the grid has
        // only the caption row and one more while a single row shows, and that row's controls move
        // up into it; the hidden rows' controls land on the last row, where they measure nothing.
        int rows = lastRowOnly ? 2 : 4;
        if (_transformBody.RowDefinitions.Count != rows)
            _transformBody.RowDefinitions = new RowDefinitions(lastRowOnly ? TransformRowsLastOnly : TransformRowsAll);
        Grid.SetRow(_transformLabels[2], rows - 1);
        Grid.SetRow(_transformFields[2], rows - 1);
        var values = new[] { first, second, third };
        for (int i = 0; i < 3; i++)
        {
            bool visible = !lastRowOnly || i == 2;
            _transformLabels[i].Text = labels[i];
            _transformLabels[i].IsVisible = visible;
            _transformShown[i] = values[i];
            var field = _transformFields[i];
            field.IsVisible = visible;
            if (force != i && (field.IsFocused || field.IsKeyboardFocusWithin)) continue;
            field.Text = FormatTransform(values[i], format);
            field.BorderBrush = EditorTheme.InputBorder;
        }
    }

    /// <summary>A field's text: the invariant fixed-point form, with a rounded-away "-0.0" shown as
    /// "0.0" — a minus sign in front of nothing reads as a turn that is not there.</summary>
    static string FormatTransform(float value, string format)
    {
        string text = value.ToString(format, CultureInfo.InvariantCulture);
        if (text.Length > 1 && text[0] == '-' && text.Skip(1).All(c => c is '0' or '.')) text = text[1..];
        return text;
    }

    /// <summary>The box the panel reports: the whole model's, or the selected node's.</summary>
    Bounds3 TransformTargetBounds(GizmoTarget target)
    {
        if (_modelEdit is not { } edit) return Bounds3.Empty;
        if (target.MeshIndex is int index && index >= 0 && index < edit.Current.Meshes.Count)
            return edit.Current.Meshes[index].Bounds;
        return edit.Current.Bounds;
    }

    /// <summary>
    /// One typed field, committed on Enter or on focus loss (UI-R20 Design 6): unparsable, not finite,
    /// a size at or below zero, a size ratio outside [0.01, 100] and an Origin Z below the floor
    /// (UI-R21 Design 5) all turn the field's border red and
    /// change nothing; a value equal to the one on show changes nothing either. Otherwise the field
    /// builds the same matrix the matching gizmo drag would and goes through
    /// <see cref="CommitTransform"/>, so it is one undo entry that carries the model and the
    /// <c>building.ini</c> objects together. Typed values are never snapped.
    /// </summary>
    void CommitTransformField(int index)
    {
        if (_transformPanel is not { IsVisible: true }) return;
        if (_modelEdit == null || _toolState?.GizmoTarget is not { } target) return;
        var field = _transformFields[index];

        if (!float.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float typed)
            || !float.IsFinite(typed))
        {
            field.BorderBrush = EditorTheme.DangerText;
            return;
        }

        float shown = _transformShown[index];
        var matrix = Matrix4x4.Identity;
        var turn = Quaternion.Identity;
        Quaternion? exact = null;
        switch (_activeTool)
        {
            case TransformTool.Scale:
            {
                // Length scales Z, Width X, Height Y — about the gizmo's own pivot, which since
                // UI-R21 is the target's bottom centre, so a typed Height keeps the building on the
                // floor and a typed Length keeps its footprint centred.
                if (typed <= 0f || MathF.Abs(shown) <= 1e-6f)
                {
                    field.BorderBrush = EditorTheme.DangerText;
                    return;
                }
                float ratio = typed / shown;
                if (!float.IsFinite(ratio) || ratio < GizmoMath.MinScaleRatio || ratio > GizmoMath.MaxScaleRatio)
                {
                    field.BorderBrush = EditorTheme.DangerText;
                    return;
                }
                if (MathF.Abs(typed - shown) <= TransformMetreEpsilon) break;
                var scale = index switch
                {
                    0 => new Vector3(1f, 1f, ratio),
                    1 => new Vector3(ratio, 1f, 1f),
                    _ => new Vector3(1f, ratio, 1f),
                };
                matrix = GizmoMath.ScaleMatrix(target.Pivot, scale);
                break;
            }
            case TransformTool.Rotate:
            {
                // The whole model turns in the floor plane only (UI-R22), so its X° and Y° rows are
                // hidden; this refuses a stale Enter on one of them before anything else happens.
                if (target.YawOnly && index != 2) return;
                // The fields are the target's absolute orientation, so a typed value replaces one
                // component of its SHOWN Euler triple and the turn applied is the difference between
                // the two orientations (UI-R20 Design 7, UI-R21 Design 3). Field 0 turns about file X,
                // field 1 about file Z (depth) and field 2 about the vertical file Y —
                // ModelOrientation.FromEuler reads the triple in exactly that order.
                if (MathF.Abs(typed - shown) <= TransformDegreeEpsilon) break;
                var current = ModelOrientation.Of(OrientationKey(target));
                var asked = ModelOrientation.FromEuler(WithComponent(
                    new Vector3(_transformShown[0], _transformShown[1], _transformShown[2]), index, typed));
                turn = ModelOrientation.Delta(current, asked);
                matrix = ModelOrientation.MatrixAbout(target.Pivot, turn);
                exact = asked;
                break;
            }
            default:
            {
                // The origin: the typed number is one component of the SHOWN triple, so the slide it
                // asks for is built in shown axes and turned back into file axes (UI-R21). A typed X
                // moves along file X, a typed Y along file Z (depth) and a typed Z along file Y (up),
                // which is what lifts a building onto the floor at Z = 0.
                //
                // The floor rule (UI-R21 Design 5): the third field IS the target's min Y, so a value
                // below the floor — 0, or the target's own bottom when the file already has it
                // underground — would put the mesh underground and is refused like any other invalid
                // one. The epsilon lets an already-sunken target be retyped at its own value.
                if (index == 2 && typed < FloorOf(TransformTargetBounds(target)) - TransformMetreEpsilon)
                {
                    field.BorderBrush = EditorTheme.DangerText;
                    return;
                }
                if (MathF.Abs(typed - shown) <= TransformMetreEpsilon) break;
                matrix = Matrix4x4.CreateTranslation(
                    ToFile(WithComponent(Vector3.Zero, index, typed - shown)));
                break;
            }
        }

        if (matrix.IsIdentity)
        {
            // Nothing to apply: put the canonical text back and clear any red border.
            field.BorderBrush = EditorTheme.InputBorder;
            field.Text = FormatTransform(shown, _transformFormat);
            return;
        }

        field.BorderBrush = EditorTheme.InputBorder;
        CommitTransform(matrix, target.MeshIndex, _activeTool,
            TransformLabel(_activeTool, target.MeshIndex), null, turn);
        // The concatenation above is within a rounding of the asked-for orientation; store the exact
        // one instead, so repeated field edits cannot drift. OrientationKey reads the model the commit
        // has just installed, so this lands on the new instance.
        if (exact is { } wanted && OrientationKey(target) is { } key) ModelOrientation.Set(key, wanted);
        RefreshTransformPanel(force: index);
    }

    static Vector3 WithComponent(Vector3 value, int index, float component) => index switch
    {
        0 => new Vector3(component, value.Y, value.Z),
        1 => new Vector3(value.X, component, value.Z),
        _ => new Vector3(value.X, value.Y, component),
    };
}
