using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace WorldOverhaul.BuildingEditor.Viewport;

public sealed partial class BuildingViewport
{
    HashSet<string> selectedRoutingBays = [];
    internal IReadOnlySet<string> SelectedRoutingBays => selectedRoutingBays;
    internal string? FocusedRoutingBay => selectedRoutingBays.Count == 1 ? selectedRoutingBays.First() : null;
    internal event Action? RoutingBaySelectionChanged;
    string? lastPickedBay;
    KeyModifiers? bayGesture;
    BayMarquee? bayMarquee;
    bool CanPickRoutingBays => legacyRoutingGraph != null
        ? showLegacyRouting && legacyLayers.HasFlag(RoutingLayers.Bays)
        : routingGraph != null && showRoutingGraph && routingLayers.HasFlag(RoutingLayers.Bays);

    // Keep the rubber band in screen space so dragging redraws only this control.
    sealed class BayMarquee : Control
    {
        static readonly IBrush Fill = new SolidColorBrush(Color.FromArgb(48, 255, 201, 88));
        static readonly Pen Outline = new(new SolidColorBrush(RoutingColors.Vehicle), 1.5);
        static readonly Pen Border = new(new SolidColorBrush(Color.FromArgb(200, 39, 32, 24)), 3.5);
        internal Rect Box;

        public override void Render(DrawingContext context)
        {
            context.DrawRectangle(Fill, Border, Box);
            context.DrawRectangle(null, Outline, Box);
        }
    }

    internal void SetRoutingBaySelection(IEnumerable<string> ids, bool departing)
    {
        if (routingGraph == null) return;
        var next = ids.ToHashSet(StringComparer.Ordinal);
        next.IntersectWith(routingGraph.Places.Select(place => place.Id));
        departing &= next.Count != 0;
        if (ShowingDepartures == departing && selectedRoutingBays.SetEquals(next)) return;
        selectedRoutingBays = next;
        if (next.Count == 0) lastPickedBay = null;
        ShowingDepartures = departing;
        UpdateRoutingOverlay();
        if (frameSurface != null) frameSurface.InvalidateVisual();
        else RequestNextFrameRendering();
    }

    void ShowBayMarquee(Point position)
    {
        if (bayMarquee == null)
        {
            bayMarquee = new BayMarquee { IsHitTestVisible = false };
            Children.Add(bayMarquee);
        }
        bayMarquee.Box = new Rect(_pressPointer, position).Normalize();
        bayMarquee.IsVisible = true;
        bayMarquee.InvalidateVisual();
    }

    void CancelBayGesture()
    {
        if (!bayGesture.HasValue) return;
        bayGesture = null;
        if (bayMarquee != null) bayMarquee.IsVisible = false;
        if (_leftDown) _suppressLeftRelease = true;
    }

    void FinishBayGesture(Point end, KeyModifiers modifiers)
    {
        bool toggle = modifiers.HasFlag(KeyModifiers.Control);
        bool add = modifiers.HasFlag(KeyModifiers.Shift);
        var delta = end - _pressPointer;
        bool dragged = _dragged || delta.X * delta.X + delta.Y * delta.Y > PickDragThreshold * PickDragThreshold;
        if (legacyRoutingGraph != null)
        {
            FinishLegacyBayGesture(end, dragged, toggle, add);
            return;
        }
        if (routingGraph == null) return;
        string[] hits;
        if (dragged)
        {
            var box = new Rect(_pressPointer, end).Normalize();
            var projection = DisplayProjection;
            var size = Bounds.Size;
            hits = routingGraph.Places.Where(place => RoutingBayMarkers.Intersects(place, box, projection, size))
                .Select(place => place.Id).ToArray();
            lastPickedBay = null;
        }
        else
        {
            var id = PickBayAt(end, toggle, add);
            hits = id == null ? [] : [id];
            lastPickedBay = id;
        }

        var next = hits.ToHashSet(StringComparer.Ordinal);
        if (toggle) next.SymmetricExceptWith(selectedRoutingBays);
        else if (add) next.UnionWith(selectedRoutingBays);
        if (selectedRoutingBays.SetEquals(next)) return;
        SetRoutingBaySelection(next, ShowingDepartures);
        RoutingBaySelectionChanged?.Invoke();
    }

    string? PickBayAt(Point position, bool toggle, bool add)
    {
        var pixel = new Vector2((float)position.X, (float)position.Y);
        var hits = routingGraph!.Places.Select(place => (place.Id, Distance: RoutingBayMarkers.HitDistance(place, pixel, ToScreen)))
            .Where(hit => hit.Distance.HasValue).OrderBy(hit => hit.Distance).ToArray();
        if (hits.Length == 0) return null;
        var tied = hits.TakeWhile(hit => hit.Distance <= hits[0].Distance + .1f).Select(hit => hit.Id).ToArray();
        // Several distinct service stations can occupy the same stop. Click cycles them;
        // Shift adds the next unselected station and Ctrl toggles the current one.
        var current = Array.IndexOf(tied, FocusedRoutingBay ?? lastPickedBay);
        if (toggle) return current >= 0 ? tied[current] : tied[0];
        if (add) return tied.FirstOrDefault(id => !selectedRoutingBays.Contains(id)) ?? tied[0];
        return tied[(current + 1) % tied.Length];
    }
}
