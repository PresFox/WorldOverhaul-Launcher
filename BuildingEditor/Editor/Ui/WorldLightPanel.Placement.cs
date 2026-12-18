using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    readonly BuildingViewport _view;
    sealed record MountDrag(WorldLightFixture Fixture, Vector3 Position, Vector3 Rotation, Point? Press, Point Offset)
    {
        public bool Moved { get; set; }
    }
    MountDrag? _slide;

    void EnableFixtureDrag()
    {
        _preview.Name = "LampPreviewImage";
        ToolTip.SetTip(_preview, "Drag the fixture onto the building. Drag its mounting marker to move it.");
        _preview.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_preview).Properties.IsLeftButtonPressed || !StartSlide(null, default)) return;
            _view.Focus();
            e.Pointer.Capture(_preview);
            e.Handled = true;
        };
        _preview.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured == _preview) MovePlacement(e.GetPosition(_view), false);
        };
        _preview.PointerReleased += (_, e) =>
        {
            if (e.Pointer.Captured != _preview) return;
            MovePlacement(e.GetPosition(_view), true);
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        _preview.PointerCaptureLost += (_, _) => MovePlacement(null, true);
        _view.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || (_slide == null && !_picking)) return;
            MovePlacement(null, true);
            Picking(false);
            e.Handled = true;
        };
    }

    bool BeginPlacement(Point at)
    {
        if (_picking)
        {
            if (StartSlide(null, default)) MovePlacement(at, false);
            return true;
        }
        if (!Writable || Block == null && !Pending) return false;
        if (!TryNumber(_position[0], out float x) || !TryNumber(_position[1], out float y) ||
            !TryNumber(_position[2], out float z) || _view.ToScreen(new(x, y, z)) is not { } mount) return false;
        var offset = new Point(mount.X, mount.Y) - at;
        if (offset.X * offset.X + offset.Y * offset.Y > 14 * 14) return false;
        return StartSlide(at, offset);
    }

    bool StartSlide(Point? press, Point offset)
    {
        if (!Writable || Fixture == null || _view.ShowUnderground || _view.Wireframe || _view.ViewingRoutingGraph) return false;
        try
        {
            var lamp = ReadForm();
            WorldLightBlocks.Validate(lamp);
            _slide = new(Fixture, lamp.Position, lamp.Rotation, press, offset);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            ReportError(ex);
            return false;
        }
    }

    void DisplayMount(Vector3 position, Vector3 angles)
    {
        _binding = true;
        SetVector(_position, position);
        SetVector(_rotation, angles);
        _binding = false;
    }

    // The form is a live preview during capture. Only a supported release can change history.
    void MovePlacement(Point? at, bool finish)
    {
        if (_slide is not { } slide) return;
        if (!slide.Moved && slide.Press is { } press && at is { } cursor)
        {
            var delta = cursor - press;
            if (delta.X * delta.X + delta.Y * delta.Y <= 16)
            {
                if (finish) _slide = null;
                return;
            }
        }
        string error = "";
        var point = at.GetValueOrDefault() + slide.Offset;
        bool inside = at != null && new Rect(_view.Bounds.Size).Contains(point);
        if (inside && WorldLightMountPlacement.TryPlace(_view, point, slide.Fixture, Era, slide.Rotation,
            out var position, out var rotation, out error))
        {
            slide.Moved = true;
            _error.IsVisible = false;
            // Round only when the rounded pose still lies on the same supported plane.
            if (finish)
            {
                var snapped = new Vector3(MathF.Round(position.X, 3), MathF.Round(position.Y, 3), MathF.Round(position.Z, 3));
                if (WorldLightMountPlacement.Fits(_view, slide.Fixture, Era, snapped, rotation, out _)) position = snapped;
            }
            DisplayMount(position, rotation);
            if (!finish) { ShowMount(); PreviewScene(); return; }
            _slide = null;
            _picking = false;
            _pick.Content = "Pick on model";
            if (Pending || Block == null) { Edit(); return; }
            try
            {
                if (_session != null && _source == _session.Document && Block is { } block)
                {
                    var moved = block.Lamp with { Position = position, Rotation = rotation };
                    var next = WorldLightBlocks.Update(_source, block, moved);
                    if (!ReferenceEquals(next, _source)) { _session.Apply(next, "Move WorldLight fixture"); return; }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { error = ex.Message; }
        }
        if (finish)
        {
            _slide = null;
            DisplayMount(slide.Position, slide.Rotation);
            Picking(false);
            ShowMount();
        }
        if (error.Length > 0)
        {
            _error.Foreground = EditorTheme.ErrorText;
            _error.Text = error;
            _error.IsVisible = true;
        }
    }
}
