using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Viewport;

public sealed partial class BuildingViewport
{
    LegacyGraphSnapshot? legacyRoutingGraph;
    LegacyRoutingOverlay? legacyRoutingOverlay;
    bool showLegacyRouting;
    RoutingLayers legacyLayers;
    string? selectedLegacyKind;
    int selectedLegacyIndex = -1;
    HashSet<int> selectedLegacyBays = [];
    (string? Kind, int Index) lastLegacyPick = (null, -1);
    internal IReadOnlySet<int> SelectedLegacyBayIndices => selectedLegacyBays;
    internal event Action<string?, int>? LegacyRoutingRecordPicked;

    internal void SetLegacyRoutingGraph(LegacyGraphSnapshot? graph, bool visible = true, RoutingLayers layers = RoutingLayers.All)
    {
        if (graph != null && routingGraph != null) SetRoutingGraph(null);
        bool changed = !ReferenceEquals(graph, legacyRoutingGraph);
        if (graph == null || !visible) CancelLegacyPositionPick();
        if (!changed && visible == showLegacyRouting && layers == legacyLayers) return;
        if (legacyRoutingGraph != null && (changed || !visible || !layers.HasFlag(RoutingLayers.Bays))) CancelBayGesture();
        if (changed)
        {
            if (graph != null && legacyRoutingGraph == null) CancelTerrainStroke();
            legacyRoutingGraph = graph;
            selectedLegacyBays.RemoveWhere(index => graph == null || index >= graph.Bays.Count);
            if (graph == null) { selectedLegacyKind = null; selectedLegacyIndex = -1; lastLegacyPick = (null, -1); }
        }
        if (changed || layers != legacyLayers)
        {
            legacyLayers = layers;
            RefreshLegacyOverlay();
        }
        showLegacyRouting = visible;
        RequestNextFrameRendering();
    }

    internal void SetLegacyRoutingSelection(string? kind, int index = -1)
    {
        if (kind == "bays" || (selectedLegacyKind == kind && selectedLegacyIndex == index)) return;
        selectedLegacyBays = kind == "bay" && index >= 0 ? [index] : [];
        selectedLegacyKind = kind;
        selectedLegacyIndex = index;
        lastLegacyPick = (kind, index);
        if (legacyRoutingGraph == null) return;
        RefreshLegacyOverlay();
        RequestNextFrameRendering();
    }

    void RefreshLegacyOverlay() => legacyRoutingOverlay = legacyRoutingGraph == null ? null :
        new LegacyRoutingOverlay(legacyRoutingGraph, legacyLayers, selectedLegacyKind, selectedLegacyIndex, selectedLegacyBays);

    void PickLegacyRoutingRecord(Point position)
    {
        FinishLegacyBayGesture(position, false, false, false);
    }

    void FinishLegacyBayGesture(Point end, bool dragged, bool toggle, bool add)
    {
        if (legacyRoutingOverlay == null) return;
        HashSet<int> next;
        if (dragged)
        {
            next = legacyRoutingOverlay.BaysIn(new Rect(_pressPointer, end).Normalize(), DisplayProjection, Bounds.Size);
            lastLegacyPick = (null, -1);
        }
        else
        {
            var label = UsesGameRenderer ? LegacyLabels(DisplayProjection).LastOrDefault(item => item.Bounds.Contains(end)) : null;
            if (label is { PointIndex: null }) return; // the current selection caption
            (string? Kind, int Index) pick = label?.PointIndex is int pointIndex ? ("point", pointIndex) :
                legacyRoutingOverlay.Pick(new Vector2((float)end.X, (float)end.Y), ToScreen,
                    lastLegacyPick, toggle, add, selectedLegacyBays);
            if (pick.Kind == null && (toggle || add)) return;
            lastLegacyPick = pick;
            if (pick.Kind != "bay")
            {
                SetLegacyRoutingSelection(pick.Kind, pick.Index);
                LegacyRoutingRecordPicked?.Invoke(pick.Kind, pick.Index);
                return;
            }
            next = [pick.Index];
        }
        if (toggle) next.SymmetricExceptWith(selectedLegacyBays);
        else if (add) next.UnionWith(selectedLegacyBays);
        selectedLegacyBays = next;
        selectedLegacyKind = next.Count switch { 0 => null, 1 => "bay", _ => "bays" };
        selectedLegacyIndex = next.Count == 1 ? next.First() : -1;
        RefreshLegacyOverlay();
        RequestNextFrameRendering();
        LegacyRoutingRecordPicked?.Invoke(selectedLegacyKind, selectedLegacyIndex);
    }

    sealed record LegacyLabel(FormattedText Text, Rect Bounds, Point Origin, int? PointIndex);

    IEnumerable<LegacyLabel> LegacyLabels(Matrix4x4 projection)
    {
        if (!showLegacyRouting || legacyRoutingOverlay == null) yield break;
        foreach (var waypoint in legacyRoutingOverlay.OrderLabels)
        {
            if (Project.ToScreen(waypoint.Position, projection, (float)Bounds.Width, (float)Bounds.Height, true) is not { } pixel) continue;
            double left = pixel.X + 6;
            foreach (int index in waypoint.PointIndices)
            {
                var number = new FormattedText((index + 1).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.White);
                var badge = new Rect(left, pixel.Y - number.Height * .5, number.Width + 6, number.Height);
                yield return new(number, badge, new Point(left + 3, badge.Top), index);
                left = badge.Right + 2;
            }
        }
        if (legacyRoutingOverlay.SelectionLabel is not { } label) yield break;
        if (Project.ToScreen(label.Position, projection, (float)Bounds.Width, (float)Bounds.Height, true) is not { } p) yield break;
        var text = new FormattedText(label.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 12, Brushes.White);
        var origin = new Point(p.X + 8, p.Y - text.Height - 7);
        yield return new(text, new Rect(origin.X - 4, origin.Y - 2, text.Width + 8, text.Height + 4), origin, null);
    }

    void DrawLegacySelectionLabel(DrawingContext drawing, Matrix4x4 projection)
    {
        foreach (var label in LegacyLabels(projection))
        {
            drawing.DrawRectangle(Brushes.Black, null, label.Bounds, 3, 3);
            drawing.DrawText(label.Text, label.Origin);
        }
    }
}
