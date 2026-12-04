using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The model cards' formats and the polygon threshold the user asked for ("A simple information
/// panel for the length / width / height of the mesh in meters, and the amount of polygons. Red when
/// above 15000", UI-R15). It sits outside the window so the threshold can be checked on its own.
/// </summary>
internal static class ModelInfoFormat
{
    /// <summary>The highest polygon count that still reads as normal; above it the readout turns red.</summary>
    public const int HeavyPolygons = 15_000;

    /// <summary>True once the model is above the threshold: 15 000 is not heavy, 15 001 is.</summary>
    public static bool IsHeavy(int polygons) => polygons > HeavyPolygons;

    /// <summary>"360 polygons", "1 polygon", "15,001 polygons".</summary>
    public static string Polygons(int polygons) =>
        Count(polygons) + (polygons == 1 ? " polygon" : " polygons");

    /// <summary>"4 nodes", "1 node".</summary>
    public static string Nodes(int nodes) => nodes == 1 ? "1 node" : Count(nodes) + " nodes";

    /// <summary>A size in metres with two decimals: "44.80 m".</summary>
    public static string Size(float metres) => metres.ToString("0.00", CultureInfo.InvariantCulture) + " m";

    /// <summary>A grouped count: "360", "15,001".</summary>
    public static string Count(int value) => value.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>The smaller line under the two cards (UI-R16-D).</summary>
    public static string Total(int polygons) => "Total polygons: " + Count(polygons);
}

/// <summary>
/// What one model card reports: its node count, the three extents in metres (Length = Z, Width = X,
/// Height = Y, the game's axes) and its triangle count. The main card reads them off the model the
/// viewport shows; the underground card off the declared NMF (UI-R16-C).
/// </summary>
internal readonly record struct ModelStats(int Nodes, float Length, float Width, float Height, int Polygons)
{
    public static ModelStats From(SceneModel model)
    {
        var size = model.Bounds.Extent;
        int polygons = 0;
        foreach (var mesh in model.Meshes) polygons += mesh.TriangleCount;
        return new ModelStats(model.Meshes.Count, size.Z, size.X, size.Y, polygons);
    }
}

public sealed partial class EditorWindow
{
    ModelEdit? _modelEdit;
    int? _selectedMesh;
    bool _nodeEditing;
    bool _modelEditing;
    string _modelFileName = "";

    /// <summary>The transform tool the edit dock's three toggles choose, Move by default.</summary>
    TransformTool _activeTool = TransformTool.Move;

    /// <summary>The model a gizmo drag started from: every preview and the commit transform this one,
    /// so the drag's matrix is always the whole transform and never accumulates rounding.</summary>
    SceneModel? _gizmoBase;

    /// <summary>The document a whole-model gizmo drag started from (UI-R20 Design 1), captured at the
    /// first Preview BEFORE any <see cref="EditorSession.Preview"/> call, so it is always the real
    /// document and never a preview of itself. Null outside a whole-model drag.</summary>
    BuildingDocument? _gizmoDocBase;

    /// <summary>The tool state whose <see cref="ToolState.GizmoChanged"/> is already subscribed (a
    /// reload builds a new one).</summary>
    ToolState? _gizmoHooked;

    /// <summary>The main model's numbers, or null while no model is loaded (drives the total line).</summary>
    ModelStats? _mainStats;

    TextBlock _mainModelName = null!;
    TextBlock _mainModelNodes = null!;
    TextBlock _mainModelLength = null!;
    TextBlock _mainModelWidth = null!;
    TextBlock _mainModelHeight = null!;
    TextBlock _mainModelPolygons = null!;
    Button _mainModelAction = null!;
    ToggleButton _editModel = null!;
    Control _mainSizeRow = null!;
    Control _undergroundSizeRow = null!;
    ToggleButton _editNodes = null!;
    TextBlock _undergroundModelName = null!;
    TextBlock _undergroundModelNodes = null!;
    TextBlock _undergroundModelLength = null!;
    TextBlock _undergroundModelWidth = null!;
    TextBlock _undergroundModelHeight = null!;
    TextBlock _undergroundModelPolygons = null!;
    Button _undergroundModelAction = null!;
    TextBlock _totalPolygons = null!;

    /// <summary>The selected node's index into the model's mesh list, or null.</summary>
    public int? SelectedMesh => _selectedMesh;

    /// <summary>True while the Edit nodes toggle is on: node names show in the view and a click on
    /// the model picks the node under the pointer (UI-R15, the user's correction of 2026-09-24 —
    /// "when edit nodes is pressed, the labels turn on, and the nodes can be individually selected").</summary>
    public bool NodeEditing => _nodeEditing;

    /// <summary>True while the Edit model toggle is on: the edit dock shows and the transform gizmo
    /// works on the whole model about its own origin — its bottom centre since UI-R21. Exclusive with
    /// Edit nodes since UI-R19 — switching one on switches the other off.</summary>
    public bool ModelEditing => _modelEditing;

    /// <summary>The transform the edit dock's three toggles choose. Move whenever Edit model or Edit
    /// nodes is switched on (the user's request of 2026-09-24 — "Always select move as default").</summary>
    public TransformTool ActiveTool => _activeTool;

    /// <summary>True once a transform has moved the model away from what was loaded (Mesh mode).</summary>
    public bool IsModelDirty => _modelEdit?.IsDirty == true;

    /// <summary>Turns node editing on or off through its toggle (tests and the mode switch).</summary>
    public void SetNodeEditing(bool on) => _editNodes.IsChecked = on;

    /// <summary>Turns model editing on or off through its toggle (tests and the mode switch).</summary>
    public void SetModelEditing(bool on) => _editModel.IsChecked = on;

    /// <summary>Selects the node at <paramref name="index"/> (or clears the selection), mirroring it
    /// into the viewport highlight, the transform gizmo and the Main model card.</summary>
    public void SelectMesh(int? index)
    {
        if (_selectedMesh == index) return;
        _selectedMesh = index;
        RefreshMeshCard();
        UpdateMeshHighlight();
        RefreshGizmo();
    }

    /// <summary>Chooses the transform tool: its dock toggle goes on, the other two off, and the gizmo
    /// is rebuilt with it. Idempotent — choosing the checked tool keeps it checked, like the mode
    /// dock.</summary>
    public void SetTransformTool(TransformTool tool)
    {
        _activeTool = tool;
        if (_toolMove != null) _toolMove.IsChecked = tool == TransformTool.Move;
        if (_toolRotate != null) _toolRotate.IsChecked = tool == TransformTool.Rotate;
        if (_toolScale != null) _toolScale.IsChecked = tool == TransformTool.Scale;
        RefreshGizmo();
    }

    /// <summary>
    /// Points the gizmo at what is being edited (UI-R19 Design 2): the whole model while Edit model is
    /// on, the selected node while Edit nodes is on, nothing otherwise. Either way the pivot is that
    /// target's <b>origin</b> — <see cref="OriginOf"/>, the bottom centre of its box (UI-R21, the user's
    /// request of 2026-09-24 — "Set the origin on bottom, so 0,0,0 means the building is both centered
    /// and on the floor"). So the gizmo sits on the floor under the middle of the building, Rotate turns
    /// about that point and Scale scales about it. The pivot follows the model after every commit,
    /// because <see cref="ApplyModel"/> comes back here.
    /// <para>
    /// The target also carries <see cref="GizmoTarget.MaxDown"/> = <see cref="MaxDownOf"/> of the same
    /// box, which is what stops a Move drag at the floor (UI-R21 Design 5). It is recomputed here on
    /// every refresh, so after a move the remaining headroom is the moved target's.
    /// </para>
    /// <para>
    /// The whole-model target is also <see cref="GizmoTarget.YawOnly"/> (UI-R22, the user's request of
    /// 2026-09-24 — "Let's allow rotating the entire mesh only on the floor plane"): the building turns
    /// about the vertical through its origin and nothing else, so its Rotate gizmo is the one horizontal
    /// ring and its Rotation row is the vertical field alone. A node's target is left at the default, so
    /// a single node keeps its full rotation.
    /// </para>
    /// </summary>
    void RefreshGizmo()
    {
        HookGizmo();
        if (_toolState is not { } tool) return;
        GizmoTarget? target = null;
        if (_modelEdit is { } edit)
        {
            if (_modelEditing)
                target = new GizmoTarget(null, OriginOf(edit.Current.Bounds), MaxDownOf(edit.Current.Bounds),
                    YawOnly: true);
            else if (_nodeEditing && SelectedMesh is int index && index >= 0 && index < edit.Current.Meshes.Count)
            {
                var node = edit.Current.Meshes[index].Bounds;
                target = new GizmoTarget(index, OriginOf(node), MaxDownOf(node));
            }
        }
        tool.SetGizmo(_activeTool, target);
        RefreshTransformPanel();
    }

    /// <summary>Subscribes to the current tool state's gizmo events (a reload builds a new one).</summary>
    void HookGizmo()
    {
        if (_toolState is not { } tool || ReferenceEquals(tool, _gizmoHooked)) return;
        if (_gizmoHooked != null) _gizmoHooked.GizmoChanged -= OnGizmoChanged;
        tool.GizmoChanged += OnGizmoChanged;
        _gizmoHooked = tool;
    }

    /// <summary>
    /// The gizmo's edits (UI-R19 Design 3, extended by UI-R20 Design 1 / 2). A preview and the commit
    /// both transform the model the drag started from — never the previewed one — and never re-frame
    /// the camera, so the view cannot jump mid-drag; a cancel puts that model back, which also clears
    /// the dirty flag when the drag started clean. Afterwards the gizmo is pointed at the target again,
    /// so the pivot follows the target's new origin.
    /// <para>
    /// A whole-model drag carries the <c>building.ini</c> objects with it: every preview shows a
    /// transient <see cref="EditorSession.Preview"/> of the document the drag started from, and the
    /// commit pushes ONE history entry holding both the transformed document and the two models, so a
    /// single Ctrl+Z takes the model and the objects back together. A node drag changes no document but
    /// still pushes one entry, so every committed transform is one step of the one undo stack.
    /// </para>
    /// </summary>
    void OnGizmoChanged(GizmoEdit edit)
    {
        if (_modelEdit is not { } model) return;
        if (edit.Phase == GizmoPhase.Cancel)
        {
            _session?.EndPreview();
            if (_gizmoBase is { } restored)
            {
                model.SetCurrent(restored);
                ApplyModel(restored, fit: false);
            }
            _gizmoBase = null;
            _gizmoDocBase = null;
            RefreshGizmo();
            return;
        }

        // Captured before the first Preview(...) call below, so it is the real document.
        if (edit.MeshIndex == null && _gizmoDocBase == null && _session is { } opening)
            _gizmoDocBase = opening.Document;

        if (edit.Phase == GizmoPhase.Preview)
        {
            _gizmoBase ??= model.Current;
            var previewed = SceneTransform.Transform(_gizmoBase, edit.Matrix, edit.MeshIndex);
            model.SetCurrent(previewed);
            ApplyModel(previewed, fit: false);
            if (_gizmoDocBase is { } docBase && _session is { } session)
                session.Preview(SpatialTransform.Apply(docBase, edit.Matrix, KindOf(_activeTool)));
            return;
        }

        _session?.EndPreview();
        var before = _gizmoBase ?? model.Current;
        CommitTransform(edit.Matrix, edit.MeshIndex, _activeTool,
            TransformLabel(_activeTool, edit.MeshIndex), before, RotationOf(edit));
        _gizmoBase = null;
        _gizmoDocBase = null;
        RefreshGizmo();
    }

    /// <summary>The drag's own turn as a quaternion, so the transform panel can keep the target's
    /// orientation relative to the file (UI-R20 Design 7). A Move and a Scale carry no axis, and the
    /// white ring's axis — the view direction — counts like any other.</summary>
    static Quaternion RotationOf(GizmoEdit edit)
    {
        float length = edit.Axis.Length();
        if (length <= 1e-6f || edit.Angle == 0f || !float.IsFinite(edit.Angle)) return Quaternion.Identity;
        return Quaternion.CreateFromAxisAngle(edit.Axis / length, edit.Angle);
    }

    /// <summary>
    /// The one path every committed transform takes (UI-R20 Design 5), whether it came from a gizmo
    /// drag or from a transform-panel field: transform <paramref name="before"/> (the drag's base, or
    /// the model currently shown), show it, and push ONE history entry that carries the transformed
    /// <c>building.ini</c> for a whole-model transform — <see cref="SpatialTransform"/> decides which
    /// objects follow which kind — plus the model before and after, so Undo and Redo restore the model
    /// as well as the document. A node transform pushes the current document unchanged.
    /// <paramref name="rotation"/> is the transform's own turn (the identity for a move or a scale),
    /// which the new instances carry on as their orientation relative to the file on disk.
    /// </summary>
    void CommitTransform(Matrix4x4 matrix, int? meshIndex, TransformTool tool, string label,
        SceneModel? before = null, Quaternion? rotation = null)
    {
        if (_modelEdit is not { } model) return;
        var from = before ?? model.Current;
        var transformed = SceneTransform.Transform(from, matrix, meshIndex);
        ModelOrientation.Carry(from, transformed, meshIndex, rotation ?? Quaternion.Identity);
        model.SetCurrent(transformed);
        ApplyModel(transformed, fit: false);
        if (_session is not { } session) return;
        var next = meshIndex == null
            ? SpatialTransform.Apply(_gizmoDocBase ?? session.Document, matrix, KindOf(tool))
            : session.Document;
        session.Apply(next, label, null, modelBefore: from, modelAfter: transformed);
    }

    /// <summary>Which <see cref="SpatialTransform"/> rule a transform follows: the three tools map
    /// one to one onto the three kinds.</summary>
    static SpatialTransformKind KindOf(TransformTool tool) => tool switch
    {
        TransformTool.Rotate => SpatialTransformKind.Rotate,
        TransformTool.Scale => SpatialTransformKind.Scale,
        _ => SpatialTransformKind.Move,
    };

    /// <summary>The undo label of one committed transform: "Move model" … "Scale node".</summary>
    static string TransformLabel(TransformTool tool, int? meshIndex) =>
        (tool switch
        {
            TransformTool.Rotate => "Rotate ",
            TransformTool.Scale => "Scale ",
            _ => "Move ",
        }) + (meshIndex == null ? "model" : "node");

    /// <summary>Rotates the whole model about the <b>world</b> origin by <paramref name="degrees"/>
    /// around <paramref name="axis"/> (see <see cref="SceneTransform.Rotate"/>). No control binds it —
    /// the dock's Rotate toggle drives the gizmo instead (UI-R19) — but the tests use it and the save
    /// path below writes the transformed model back either way. It keeps the world origin on purpose:
    /// UI-R21 moved the <i>gizmo's</i> pivot to the model's bottom centre, not this API's, which is
    /// still the plain "turn the file's coordinates" call the self-test drives.</summary>
    public void RotateModel(SceneTransform.Axis axis, double degrees)
    {
        if (_modelEdit == null) return;
        ApplyModelTransform(SceneTransform.Rotate(_modelEdit.Current, axis, degrees));
    }

    /// <summary>Scales the whole model uniformly about the <b>world</b> origin (see
    /// <see cref="SceneTransform.Scale"/>), like <see cref="RotateModel"/> and for the same reason.</summary>
    public void ScaleModel(double factor)
    {
        if (_modelEdit == null) return;
        ApplyModelTransform(SceneTransform.Scale(_modelEdit.Current, factor));
    }

    /// <summary>Restores the loaded model, discarding every gizmo drag, rotation and scale since it was
    /// loaded. No control binds it, and it stays outside the undo history — it does not push an entry
    /// and it leaves the <c>building.ini</c> objects where the transforms put them, unlike the undo of a
    /// single transform (UI-R20 Design 3), which takes the model and the document back together.</summary>
    public void ResetModel()
    {
        if (_modelEdit is not { IsDirty: true }) return;
        _modelEdit.Reset();
        _gizmoBase = null;
        _gizmoDocBase = null;
        ApplyModel(_modelEdit.Current);
        UpdateChrome();
    }

    /// <summary>
    /// Shows the model an Undo or a Redo stepped to (UI-R20 Design 3): the session hands back the model
    /// that goes with the restored document, or null for an entry that carries none. The camera is left
    /// alone and the gizmo's pivot follows through <see cref="ApplyModel"/>; the title's star clears by
    /// itself once the restored instance is the loaded one, since <see cref="ModelEdit.IsDirty"/> is by
    /// reference. The panel's rotation fields need no resetting: they read the restored instance's own
    /// orientation out of <see cref="ModelOrientation"/>.
    /// </summary>
    void RestoreModel(SceneModel? model)
    {
        if (model != null && _modelEdit is { } edit)
        {
            edit.SetCurrent(model);
            ApplyModel(model, fit: false);
        }
        RefreshTransformPanel();
        UpdateChrome();
    }

    /// <summary>
    /// Builds the Meshes panel (UI-R16, the user's request of 2026-09-24 — "Make main model and
    /// underground model two much more distinct blocks. … Put the size per model, and add a smaller
    /// Total polygons counter under both panels"): two titled cards, each naming its model with its
    /// node count, its Length / Width / Height and its polygon count, over the total line.
    /// </summary>
    Control BuildMeshesTab()
    {
        _mainModelName = ModelNameText("MainModelName");
        _mainModelNodes = ModelNodesText("MainModelNodes");
        _mainModelLength = InfoValue("MainModelLength");
        _mainModelWidth = InfoValue("MainModelWidth");
        _mainModelHeight = InfoValue("MainModelHeight");
        _mainModelPolygons = PolygonsText("MainModelPolygons", 12, EditorTheme.Text);
        _mainModelAction = EditorControls.DarkButton("Import model…", () => ImportModel());
        _mainModelAction.Name = "MainModelAction";

        // The middle of the three buttons (the user's correction of 2026-09-24 — "NO. Replace model —
        // Edit model — Edit nodes. 3 different buttons"): offered as soon as a model is loaded. It is
        // a toggle since UI-R18 so it can be pressed and unpressed like Edit nodes, and its only
        // effect is the edit dock over the view — no selection, no highlight, no exclusivity.
        _editModel = EditorControls.ChoiceToggle("Edit model", false, ApplyModelEditing);
        _editModel.Name = "EditModel";
        _editModel.HorizontalAlignment = HorizontalAlignment.Left;
        _editModel.HorizontalContentAlignment = HorizontalAlignment.Center;
        _editModel.IsVisible = false;

        // Node editing is a state, not an action: the toggle turns the view's node labels on and
        // arms the click-to-select path, and turning it off clears the selection again.
        _editNodes = EditorControls.ChoiceToggle("Edit nodes", false, ApplyNodeEditing);
        _editNodes.Name = "EditNodes";
        _editNodes.HorizontalAlignment = HorizontalAlignment.Left;
        _editNodes.HorizontalContentAlignment = HorizontalAlignment.Center;
        _editNodes.IsVisible = false;
        ToolTip.SetTip(_editNodes, "Show the node names in the view and select a node by clicking it");

        _mainSizeRow = SizeRow(_mainModelLength, _mainModelWidth, _mainModelHeight);
        var mainCard = ModelCard("MainModelRow", "Main model", _mainModelName, _mainModelNodes,
            _mainSizeRow, _mainModelPolygons,
            EditorControls.Horizontal(_mainModelAction, _editModel, _editNodes));

        _undergroundModelName = ModelNameText("UndergroundModelName");
        _undergroundModelNodes = ModelNodesText("UndergroundModelNodes");
        _undergroundModelLength = InfoValue("UndergroundModelLength");
        _undergroundModelWidth = InfoValue("UndergroundModelWidth");
        _undergroundModelHeight = InfoValue("UndergroundModelHeight");
        _undergroundModelPolygons = PolygonsText("UndergroundModelPolygons", 12, EditorTheme.Text);
        _undergroundModelAction = EditorControls.DarkButton("Import model…", () => ImportUndergroundAsync());
        _undergroundModelAction.Name = "UndergroundModelAction";
        _undergroundSizeRow = SizeRow(_undergroundModelLength, _undergroundModelWidth, _undergroundModelHeight);
        var undergroundCard = ModelCard("UndergroundModelRow", "Underground model",
            _undergroundModelName, _undergroundModelNodes,
            _undergroundSizeRow, _undergroundModelPolygons, EditorControls.Horizontal(_undergroundModelAction));

        // The smaller line under both cards: what the game renders for this building altogether.
        _totalPolygons = PolygonsText("TotalPolygons", 11, EditorTheme.TextMuted);

        // The last row is an empty filler, so the two cards stay at the top of the panel.
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"),
            RowSpacing = EditorTheme.CardGap,
        };
        var rows = new Control[] { mainCard, undergroundCard, _totalPolygons };
        for (int i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            grid.Children.Add(rows[i]);
        }
        return grid;
    }

    /// <summary>One model card (UI-R16-A): the launcher's titled card — a dark title bar over a cream
    /// body — holding the model's file name, its node count, its three sizes, its polygon count and
    /// the card's buttons.</summary>
    static Border ModelCard(string name, string title, TextBlock modelName, TextBlock nodes,
        Control sizeRow, TextBlock polygons, Control buttons)
    {
        // The node line, the size row and the polygon line are hidden while there is nothing to
        // show, so an empty card is just "no model" over its Import button.
        var content = EditorControls.Vertical(modelName, nodes, sizeRow, polygons, buttons);
        var card = EditorControls.Card(content, title);
        card.Name = name;
        return card;
    }

    /// <summary>The card's size row: Length (the Z extent), Width (X) and Height (Y) in metres.</summary>
    static Control SizeRow(TextBlock length, TextBlock width, TextBlock height)
    {
        var values = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            ColumnSpacing = 8,
        };
        var cells = new Control[]
        {
            InfoCell("Length", length),
            InfoCell("Width", width),
            InfoCell("Height", height),
        };
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            values.Children.Add(cells[i]);
        }
        return values;
    }

    static StackPanel InfoCell(string caption, TextBlock value)
    {
        var cell = EditorControls.Vertical(EditorControls.Caption(caption), value);
        cell.Spacing = 1;
        return cell;
    }

    static TextBlock ModelNameText(string name) => new()
    {
        Name = name,
        FontSize = 13,
        FontWeight = FontWeight.SemiBold,
        Foreground = EditorTheme.TextStrong,
        TextWrapping = TextWrapping.Wrap,
    };

    static TextBlock ModelNodesText(string name) => new()
    {
        Name = name,
        FontSize = 12,
        Foreground = EditorTheme.TextMuted,
        Text = "",
        TextWrapping = TextWrapping.Wrap,
    };

    static TextBlock InfoValue(string name) => new()
    {
        Name = name,
        FontSize = 12,
        FontWeight = FontWeight.SemiBold,
        Foreground = EditorTheme.Text,
        Text = "",
        VerticalAlignment = VerticalAlignment.Center,
    };

    static TextBlock PolygonsText(string name, double fontSize, IBrush normal) => new()
    {
        Name = name,
        FontSize = fontSize,
        Foreground = normal,
        Text = "",
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    /// <summary>The load hook (<see cref="LoadSceneAsync"/>): remembers the model's file name for the
    /// Main model card, turns both edit toggles off (the new model has its own nodes) and refreshes the
    /// panel and the edit dock.</summary>
    void OnBuildingLoaded(LoadedBuilding building)
    {
        _modelFileName = Path.GetFileName(building.ModelPath);
        _gizmoBase = null;
        _gizmoDocBase = null;
        SetNodeEditing(false);
        SetModelEditing(false);
        SetTransformTool(TransformTool.Move);
        RefreshMeshCard();
        RefreshEditDock();
        RefreshGizmo();
    }

    /// <summary>Leaving Mesh mode (<see cref="SetMode"/>): both edit toggles go off, the edit dock
    /// goes with them and the selection is cleared, so a click on the model never picks a node outside
    /// Mesh mode.</summary>
    void LeaveMeshMode()
    {
        SetNodeEditing(false);
        SetModelEditing(false);
        SelectMesh(null);
        RefreshEditDock();
        RefreshGizmo();
    }

    /// <summary>The Edit nodes toggle: on turns the view's node labels on (the same effect as the
    /// Labels toggle over the view), arms the click-to-select path, switches Edit model off (they are
    /// exclusive since UI-R19) and resets the transform tool to Move; off clears the selection and
    /// leaves the Labels toggle as the user left it. Either toggle shows the edit dock.</summary>
    void ApplyNodeEditing(bool on)
    {
        _nodeEditing = on;
        if (on)
        {
            _labelsToggle.IsChecked = true;
            if (_modelEditing) SetModelEditing(false);
            SetTransformTool(TransformTool.Move);
        }
        else SelectMesh(null);
        RefreshEditDock();
        RefreshGizmo();
    }

    /// <summary>The Edit model toggle: it shows the edit dock and puts the transform gizmo on the whole
    /// model. On it switches Edit nodes off (they are exclusive since UI-R19) and resets the transform
    /// tool to Move; it still selects no node and shows no node highlight.</summary>
    void ApplyModelEditing(bool on)
    {
        _modelEditing = on;
        if (on)
        {
            if (_nodeEditing) SetNodeEditing(false);
            SetTransformTool(TransformTool.Move);
        }
        RefreshEditDock();
        RefreshGizmo();
    }

    /// <summary>The viewport's pick in Mesh mode: a node is selected only while node editing is on
    /// (the user's correction of 2026-09-24 — before Edit nodes is pressed a click selects nothing).</summary>
    void SelectPickedMesh(PickResult? pick)
    {
        if (!_nodeEditing) return;
        SelectMesh(pick is { } hit ? MeshIndexOf(hit) : null);
    }

    int? MeshIndexOf(PickResult hit)
    {
        var scene = Host.Viewport.Scene;
        if (scene == null) return null;
        for (int i = 0; i < scene.Meshes.Count; i++)
            if (ReferenceEquals(scene.Meshes[i], hit.Mesh)) return i;
        return null;
    }

    /// <summary>Re-reads the model into the Main model card: the file name, the node count, the
    /// Import / Replace state of the action (disabled for a read-only building), which of the two
    /// toggles the model offers, and the size and polygon readouts. Ends by refreshing the
    /// Underground model card and the total line.</summary>
    void RefreshMeshCard()
    {
        if (_mainModelName == null) return; // called before the side panel is built

        var model = _modelEdit?.Current;
        int nodes = model?.Meshes.Count ?? 0;
        bool hasModel = nodes > 0 && _modelFileName.Length > 0;
        _mainStats = hasModel && model != null ? ModelStats.From(model) : null;

        _mainModelName.Text = hasModel ? _modelFileName : "no model";
        _mainModelName.Foreground = hasModel ? EditorTheme.TextStrong : EditorTheme.TextMuted;
        _mainModelNodes.Text = hasModel ? ModelInfoFormat.Nodes(nodes) : "";
        _mainModelNodes.IsVisible = hasModel;
        _mainModelAction.Content = hasModel ? "Replace model…" : "Import model…";
        SetImportEnabled(_mainModelAction);

        // Edit model needs a model; a single-node model has nothing to pick between, so Edit nodes is
        // not offered — and node editing cannot stay on without its toggle.
        _editModel.IsVisible = hasModel;
        _editNodes.IsVisible = nodes > 1;
        if (nodes <= 1 && _nodeEditing) SetNodeEditing(false);

        ShowStats(_mainSizeRow, _mainModelLength, _mainModelWidth, _mainModelHeight, _mainModelPolygons, _mainStats);

        RefreshUndergroundRow();
    }

    /// <summary>The Underground model card: the declared NMF's file name (or "no model"), the numbers
    /// read from it ("not found" in red when the declared file cannot be read) and the Import /
    /// Replace action's state. Ends by refreshing the total line.</summary>
    void RefreshUndergroundRow()
    {
        if (_undergroundModelName == null) return; // called before the side panel is built

        bool declared = _undergroundDeclaredName is { Length: > 0 };
        _undergroundModelName.Text = declared ? _undergroundDeclaredName! : "no model";
        _undergroundModelName.Foreground = declared ? EditorTheme.TextStrong : EditorTheme.TextMuted;
        _undergroundModelAction.Content = declared ? "Replace model…" : "Import model…";
        SetImportEnabled(_undergroundModelAction);

        var stats = declared && !_undergroundReading ? _undergroundStats : null;
        ShowStats(_undergroundSizeRow, _undergroundModelLength, _undergroundModelWidth, _undergroundModelHeight,
            _undergroundModelPolygons, stats);

        if (!declared || _undergroundReading)
        {
            _undergroundModelNodes.Text = "";
            _undergroundModelNodes.Foreground = EditorTheme.TextMuted;
        }
        else if (stats is { } read)
        {
            _undergroundModelNodes.Text = ModelInfoFormat.Nodes(read.Nodes);
            _undergroundModelNodes.Foreground = EditorTheme.TextMuted;
        }
        else
        {
            _undergroundModelNodes.Text = "not found";
            _undergroundModelNodes.Foreground = EditorTheme.DangerText;
        }
        _undergroundModelNodes.IsVisible = _undergroundModelNodes.Text is { Length: > 0 };

        RefreshTotalPolygons();
    }

    /// <summary>The smaller line under both cards (UI-R16-D): the main model's polygons plus the
    /// underground model's where they are known, empty while no model is loaded at all, and red +
    /// semibold with the same warning as a card's own line once the total is heavy.</summary>
    void RefreshTotalPolygons()
    {
        if (_totalPolygons == null) return; // called before the side panel is built

        int? main = _mainStats?.Polygons;
        int? underground = _undergroundStats?.Polygons;
        if (main == null && underground == null)
        {
            ShowPolygons(_totalPolygons, "", heavy: false, EditorTheme.TextMuted);
            return;
        }
        int total = (main ?? 0) + (underground ?? 0);
        ShowPolygons(_totalPolygons, ModelInfoFormat.Total(total), ModelInfoFormat.IsHeavy(total),
            EditorTheme.TextMuted);
    }

    /// <summary>Writes one card's three sizes and its polygon line, or empties all four when the
    /// model's numbers are unknown.</summary>
    static void ShowStats(Control sizeRow, TextBlock length, TextBlock width, TextBlock height,
        TextBlock polygons, ModelStats? stats)
    {
        sizeRow.IsVisible = polygons.IsVisible = stats != null;
        if (stats is { } read)
        {
            length.Text = ModelInfoFormat.Size(read.Length);
            width.Text = ModelInfoFormat.Size(read.Width);
            height.Text = ModelInfoFormat.Size(read.Height);
            ShowPolygons(polygons, ModelInfoFormat.Polygons(read.Polygons),
                ModelInfoFormat.IsHeavy(read.Polygons), EditorTheme.Text);
        }
        else
        {
            length.Text = width.Text = height.Text = "";
            ShowPolygons(polygons, "", heavy: false, EditorTheme.Text);
        }
    }

    /// <summary>One polygon readout: <paramref name="normal"/> under the threshold, red and semibold
    /// with the warning tooltip above it.</summary>
    static void ShowPolygons(TextBlock line, string text, bool heavy, IBrush normal)
    {
        line.Text = text;
        line.Foreground = heavy ? EditorTheme.DangerText : normal;
        line.FontWeight = heavy ? FontWeight.SemiBold : FontWeight.Normal;
        ToolTip.SetTip(line, heavy
            ? $"above {ModelInfoFormat.HeavyPolygons:#,0} polygons: the game renders this building many times over"
            : null);
    }

    /// <summary>A read-only building (a native one) cannot take an imported model: its card's action is
    /// disabled and its tooltip says why.</summary>
    void SetImportEnabled(Button action)
    {
        bool readOnly = _session is { IsWritable: false };
        action.IsEnabled = !readOnly;
        ToolTip.SetTip(action, readOnly ? "read-only building" : null);
    }

    /// <summary>Pushes the selected node's box and its three axis-size labels into the tool state and
    /// re-renders the overlay (or clears the highlight when nothing is selected). The three sizes are
    /// named in the SHOWN order of <see cref="ToShown"/> since UI-R21 — X is the file X extent, Y the
    /// file Z extent (depth) and Z the file Y extent (the height, last).</summary>
    void UpdateMeshHighlight()
    {
        var tool = _toolState;
        if (tool == null) return;
        (Bounds3 Box, string[] Labels)? next = null;
        if (SelectedMesh is int index && _modelEdit is { } edit && index >= 0 && index < edit.Current.Meshes.Count)
        {
            var mesh = edit.Current.Meshes[index];
            var size = ToShown(mesh.Bounds.Extent);
            next = (mesh.Bounds, new[]
            {
                "X " + ModelInfoFormat.Size(size.X),
                "Y " + ModelInfoFormat.Size(size.Y),
                "Z " + ModelInfoFormat.Size(size.Z),
            });
        }
        tool.MeshHighlight = next;
        tool.RefreshMeshHighlight();
    }

    /// <summary>Records the transformed model and swaps the viewport scene onto it.</summary>
    void ApplyModelTransform(SceneModel model)
    {
        if (_modelEdit == null) return;
        _modelEdit.SetCurrent(model);
        ApplyModel(model);
    }

    /// <summary>Rebuilds the viewport scene from <paramref name="model"/> (re-using the loaded
    /// building and materials, no texture re-decode), then refreshes the panel, highlight, gizmo, cut
    /// slider and camera, and marks the window dirty. <paramref name="fit"/> is false for a gizmo
    /// drag, where re-framing the camera on every preview would make the view jump; the gizmo's pivot
    /// is also left alone while a drag runs, since the drag measures from where it started.</summary>
    void ApplyModel(SceneModel model, bool fit = true)
    {
        if (Host.Viewport.Scene is not { } scene) return;
        var updated = scene.WithModel(model);
        Host.Viewport.Scene = updated;
        _maxY = model.Bounds.Max.Y;
        ConfigureCutSlider();
        RefreshMeshCard();
        UpdateMeshHighlight();
        if (_toolState?.GizmoDragging != true) RefreshGizmo();
        RefreshTransformPanel();   // RefreshGizmo is skipped while a drag runs; the numbers still follow
        if (fit) Host.Viewport.Fit();
        UpdateChrome();
    }
}
