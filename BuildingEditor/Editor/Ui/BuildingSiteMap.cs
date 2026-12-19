using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Project clicks against the displayed native frame while newer camera poses are rendering.</summary>
internal sealed class BuildingSiteMap(BuildingGameView renderer, BuildingSite? current, BuildingScene? scene,
    BuildingSiteRequirements? requirements, CancellationToken lifetime) : Control
{
    static readonly Pen Outline = new(Brush.Parse("#D019241F"), 3);
    static readonly Pen White = new(Brushes.White, 1.4);
    static readonly Pen Cell = new(Brush.Parse("#80FFFFFF"), 1);
    static readonly Pen Gold = new(Brush.Parse("#FFCE5D"), 2);
    readonly bool hasModel = scene is { Meshes.Count: > 0 };
    Point? lastPointer;
    Vector2? target;
    BuildingMapCamera? projection, lastCamera;
    bool started, sampling, acceptWhenReady;
    int revision;
    double zoom = 1, turnRemainder;
    int zoomRevision;
    bool zooming;
    (BuildingMapCamera Camera, Vector2 Offset) zoomTarget;

    public bool ClickToPlace => current == null && !hasModel && string.IsNullOrEmpty(requirements?.Hint);
    public bool Locked { get; private set; }
    public bool CanPlace => Locked && !acceptWhenReady && !Failed;
    public bool Failed { get; private set; }
    public bool HasLand { get; private set; }
    public BuildingSite? Sample { get; private set; }
    public float Metres { get; private set; } = current is { Size: > 0 } site ? site.Size : 100;
    public float Yaw { get; private set; } = current?.Yaw ?? 0;
    public float Offset { get; private set; } = current?.HeightOffset ?? 0;
    public event Action? Changed;
    public event Action<BuildingSite>? Placed;

    Rect MapRect
    {
        get
        {
            double side = Math.Min(Bounds.Width, Bounds.Height);
            return new Rect((Bounds.Width - side) / 2, (Bounds.Height - side) / 2, side, side);
        }
    }

    public void FrameReady()
    {
        if (renderer.DisplayedMap is not { } camera) { InvalidateVisual(); return; }
        if (!started)
        {
            started = true;
            if (current is { } original && target == null)
                target = new Vector2(original.Origin.X, original.Origin.Z);
            if (target == null && hasModel) target = Vector2.Zero;
            if (target != null) RequestSample();
        }
        else if (camera != lastCamera && !Locked && lastPointer is { } p)
        {
            // At a map edge the camera can reach its limit before the cursor.
            lastPointer = null;
            PointAt(p, false);
        }
        lastCamera = camera;
        InvalidateVisual();
    }

    public void Adjust(float size = 0, float turn = 0, float height = 0)
    {
        if (acceptWhenReady) return;
        Metres = Math.Clamp(Metres + size, 20, 1000);
        Yaw = (Yaw + turn + 360) % 360;
        Offset = Math.Clamp(MathF.Round((Offset + height) * 10) / 10, -100, 100);
        RequestSample();
    }

    public void UseCurrentLocation()
    {
        if (current is not { } site || acceptWhenReady) return;
        target = new Vector2(site.Origin.X, site.Origin.Z);
        projection = null;
        Locked = true;
        RequestSample();
    }

    public void FollowCursor()
    {
        if (acceptWhenReady) return;
        Locked = false;
        Changed?.Invoke();
        InvalidateVisual();
        Focus();
    }

    public void Place()
    {
        if (!CanPlace) return;
        if (Sample is { } site) Placed?.Invoke(site);
        else
        {
            // Enter immediately after a click must wait for that click's exact ground sample.
            acceptWhenReady = true;
            Changed?.Invoke();
        }
    }

    void RequestSample()
    {
        revision++;
        Sample = null;
        Failed = false;
        Changed?.Invoke();
        InvalidateVisual();
        if (started && target != null && !sampling) _ = SampleLatestAsync();
    }

    async Task SampleLatestAsync()
    {
        sampling = true;
        try
        {
            while (target is { } point && !lifetime.IsCancellationRequested)
            {
                int request = revision;
                BuildingSite site;
                bool hasLand;
                try
                {
                    (site, hasLand) = await renderer.PickSiteAsync(point, Metres, Yaw, Offset, lifetime, projection);
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
                catch (Exception error)
                {
                    if (lifetime.IsCancellationRequested) return;
                    if (request != revision) continue;
                    EditorLog.WriteException("Choosing a building site", error);
                    Failed = true;
                    acceptWhenReady = false;
                    Changed?.Invoke();
                    return;
                }
                if (lifetime.IsCancellationRequested) return;
                if (request != revision)
                {
                    // During continuous movement keep the model at the latest cursor, using
                    // the last available height only until its own sample comes back.
                    if (hasModel) renderer.PreviewSite(scene, Estimate(site.Origin.Y));
                    continue;
                }
                Sample = site;
                HasLand = hasLand;
                // Turning, raising and resizing should keep the sampled X/Z fixed.
                target = new Vector2(site.Origin.X, site.Origin.Z);
                projection = null;
                if (acceptWhenReady) Placed?.Invoke(site);
                else
                {
                    if (hasModel) renderer.PreviewSite(scene, site);
                    Changed?.Invoke();
                    InvalidateVisual();
                }
                return;
            }
        }
        finally { sampling = false; }
    }

    BuildingSite Estimate(float y)
    {
        var p = target.GetValueOrDefault();
        if (projection is { } camera) p = Vector2.Lerp(p, camera.Center, y / camera.Height);
        return new BuildingSite(new(p.X, y, p.Y), Metres, Yaw, Offset);
    }

    static Vector2 ScreenOffset(Rect rect, Point p) =>
        new((float)((p.X - rect.Center.X) / rect.Width), (float)((rect.Center.Y - p.Y) / rect.Height));

    bool PointAt(Point position, bool click)
    {
        var rect = MapRect;
        if (acceptWhenReady || renderer.DisplayedMap is not { } camera || rect.Width <= 0 || !rect.Contains(position)) return false;
        if (!click && (Locked || position == lastPointer)) return false;
        lastPointer = position;
        target = camera.At(ScreenOffset(rect, position));
        projection = camera;
        Locked = click;
        acceptWhenReady = click && ClickToPlace;
        RequestSample();
        return true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        PointAt(e.GetPosition(this), false);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var rect = MapRect;
        var p = e.GetPosition(this);
        if (!rect.Contains(p) || rect.Width <= 0 || renderer.DisplayedMap is not { } camera || acceptWhenReady) return;
        e.Handled = true;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            // Wheel notches and high-resolution touchpads use the same angular steps.
            turnRemainder += e.Delta.Y;
            int steps = (int)turnRemainder;
            turnRemainder -= steps;
            if (steps != 0) Adjust(turn: steps * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1 : 5));
            return;
        }
        double next = Math.Clamp(zoom * Math.Pow(1.3, e.Delta.Y), 1, 16);
        if (next == zoom) return;
        zoom = next;
        zoomTarget = (camera, ScreenOffset(rect, p));
        zoomRevision++;
        if (!zooming) _ = ZoomLatestAsync();
    }

    async Task ZoomLatestAsync()
    {
        zooming = true;
        try
        {
            while (!lifetime.IsCancellationRequested)
            {
                var (camera, offset) = zoomTarget;
                int request = zoomRevision;
                // A zero-size grid samples the point under the cursor. Use that
                // altitude to hold it still even when zooming into a hillside.
                var (hit, _) = await renderer.PickSiteAsync(camera.At(offset), 0, 0, 0, lifetime, camera);
                if (lifetime.IsCancellationRequested) return;
                if (request != zoomRevision) continue;
                float roof = hasModel ? scene!.Bounds.Max.Y : 0;
                renderer.SetMapCamera(camera.ZoomAt(offset, (float)(BuildingSite.MapWidth / zoom), hit.Origin.Y, roof));
                return;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (lifetime.IsCancellationRequested) return;
            EditorLog.WriteException("Zooming the building site map", error);
            zoom = BuildingSite.MapWidth / zoomTarget.Camera.Width;
        }
        finally { zooming = false; }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        if (!p.Properties.IsLeftButtonPressed || !PointAt(p.Position, true)) return;
        e.Handled = true;
        Focus();
    }

    public override void Render(DrawingContext context)
    {
        var rect = MapRect;
        if (renderer.MapBitmap is not { } image || renderer.DisplayedMap is not { } camera || rect.Width <= 0) return;
        using var clip = context.PushClip(rect);
        context.DrawImage(image, rect);
        if (target == null) return;
        var displayed = hasModel ? renderer.MapSite : null;
        var site = displayed ?? Sample ?? Estimate(current?.Origin.Y ?? 0);
        Point Project(BuildingSite at, Vector3 local)
        {
            var world = at.ToWorld(local);
            double s = rect.Width / camera.WidthAt(world.Y);
            return new(rect.Center.X + (world.X - camera.Center.X) * s,
                rect.Center.Y - (world.Z - camera.Center.Y) * s);
        }

        // Draw in local metres so the grid, water/terrain guides and model turn together.
        float half = site.Size / 2;
        Point Grid(float x, float z) => Project(site, new(x, 0, z));
        void Edge(Point a, Point b)
        {
            context.DrawLine(Outline, a, b);
            context.DrawLine(Locked ? Gold : White, a, b);
        }
        Edge(Grid(-half, -half), Grid(half, -half));
        Edge(Grid(half, -half), Grid(half, half));
        Edge(Grid(half, half), Grid(-half, half));
        Edge(Grid(-half, half), Grid(-half, -half));
        double cell = 10 * rect.Width / camera.WidthAt(site.Origin.Y);
        int step = cell < 3 ? 100 : cell < 7 ? 50 : 10;
        for (int i = 0; i < half; i += step)
        {
            Lines(i);
            if (i != 0) Lines(-i);
        }
        void Lines(int offset)
        {
            context.DrawLine(Cell, Grid(offset, -half), Grid(offset, half));
            context.DrawLine(Cell, Grid(-half, offset), Grid(half, offset));
        }
        requirements?.Draw(context, local => Project(site, local));
        context.DrawEllipse(Locked ? Gold.Brush : Brushes.White, Outline, Grid(0, 0), 2.5, 2.5);
    }
}
