using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    sealed record MountDrag(int Index, WorldLightFixture Fixture, Point? Press, Point Offset)
    {
        public WorldLightLamp? Proposed { get; set; }
    }
    MountDrag? _slide;

    void EnableFixtureDrag(Image preview, int i)
    {
        ToolTip.SetTip(preview, "Drag onto the building. Drag the numbered marker to move the light.");
        preview.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed || !StartSlide(i, null, default)) return;
            _view.Focus();
            e.Pointer.Capture(preview);
            e.Handled = true;
        };
        preview.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured == preview) MovePlacement(e.GetPosition(_view), false);
        };
        preview.PointerReleased += (_, e) =>
        {
            if (e.Pointer.Captured != preview) return;
            MovePlacement(e.GetPosition(_view), true);
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        preview.PointerCaptureLost += (_, _) => MovePlacement(null, true);
    }

    bool BeginPlacement(Point at)
    {
        if (!PreviewActive) return false;
        if (_unplaced)
        {
            if (StartSlide(_blocks.Count, null, default)) MovePlacement(at, false);
            return true;
        }
        foreach (int i in _selected)
        {
            if (_view.ToScreen(Lamp(i).Position) is not { } mount) continue;
            var offset = new Point(mount.X, mount.Y) - at;
            if (offset.X * offset.X + offset.Y * offset.Y <= 14 * 14) return StartSlide(i, at, offset);
        }
        return false;
    }

    bool StartSlide(int i, Point? press, Point offset)
    {
        if (!PreviewActive || !Editable(i) || Fixture(i) is not { } fixture || _view.ShowUnderground ||
            _view.Wireframe || _view.ViewingRoutingGraph) return false;
        _slide = new(i, fixture, press, offset);
        return true;
    }

    // Only a supported release can change history. Invalid drops leave all prior drafts intact.
    void MovePlacement(Point? at, bool finish)
    {
        if (!PreviewActive || _slide is not { } slide) return;
        if (slide.Proposed == null && slide.Press is { } press && at is { } cursor)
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
        int i = slide.Index;
        var lamp = Lamp(i);
        if (inside && WorldLightMountPlacement.TryPlace(_view, point, slide.Fixture, Era, lamp.Rotation,
            out var position, out var rotation, out error))
        {
            _error.IsVisible = false;
            if (finish)
            {
                var snapped = new Vector3(MathF.Round(position.X, 3), MathF.Round(position.Y, 3), MathF.Round(position.Z, 3));
                if (WorldLightMountPlacement.Fits(_view, slide.Fixture, Era, snapped, rotation, out _)) position = snapped;
            }
            // Match the INI writer's canonical zero, including on faces rounded to ground level.
            static float Zero(float value) => value == 0 ? 0 : value;
            static Vector3 Pose(Vector3 v) => new(Zero(v.X), Zero(v.Y), Zero(v.Z));
            var moved = lamp with { Position = Pose(position), Rotation = Pose(rotation) };
            if (!finish) { slide.Proposed = moved; PreviewScene(); return; }
            _slide = null;
            _unplaced = false;
            if (Pending)
            {
                _drafts[i] = moved;
                Actions();
                PreviewScene();
                return;
            }
            try
            {
                if (_session != null && _source == _session.Document)
                {
                    var next = WorldLightBlocks.Update(_source, _blocks[i], moved);
                    if (!ReferenceEquals(next, _source)) { _session.Apply(next, "Move WorldLight fixture"); return; }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { error = ex.Message; }
        }
        if (finish)
        {
            _slide = null;
            _error.IsVisible = false;
            if (_unplaced) Message("Click the building or drag the preview onto it.", false);
            PreviewScene();
        }
        if (error.Length > 0) Message(error);
    }

    WorldLightLamp? Displayed(int i)
    {
        if (_slide is { Proposed: { } proposal } && _slide.Index == i) return proposal;
        if (i == _blocks.Count ? _unplaced : !_blocks[i].HasRequiredFields || !_blocks[i].CanEdit) return null;
        return Lamp(i);
    }

    void ClearPreview()
    {
        _slide = null;
        _beams.Cancel();
        _beams.Show([], new HashSet<int>(), false, false);
        _mount([]);
        _view.SetLampPreview(null);
    }

    // The editor calls this immediately after changing workspace visibility.
    public void ShowMount()
    {
        if (!PreviewActive) { ClearPreview(); return; }
        var markers = new List<(int, Vector3)>();
        foreach (int i in _selected)
            if (Displayed(i) is { } lamp) markers.Add((i + 1, lamp.Position));
        _mount(markers);
    }

    void PreviewScene(IReadOnlyDictionary<int, Vector2>? turns = null)
    {
        if (!PreviewActive) return;
        ShowMount();
        var lamps = new List<WorldLightLamp>();
        var beams = new List<WorldLightBeam>();
        var uncolored = new HashSet<int>();
        int count = _catalogue.Error != null ? 0 : _blocks.Count + (Adding ? 1 : 0);
        string group = _selected.Count == 0 ? "" : Lamp(_selected[0]).Group;
        for (int i = 0; i < count && lamps.Count < WorldLightBlocks.MaximumLamps; ++i)
        {
            if (Displayed(i) is not { } lamp) continue;
            if (turns != null && turns.TryGetValue(i, out var turn)) lamp = lamp with { Turn = turn };
            lamps.Add(lamp);
            if (_showBeams.IsChecked != true || !(_selected.Contains(i) || group.Length > 0 && lamp.Group == group)) continue;
            if (WorldLightBeam.Create(i, lamp, _catalogue, Era, Placed) is not { } beam) continue;
            beams.Add(beam);
            if ((i == _blocks.Count || !_blocks[i].HasColor) && lamp.Color == WorldLightColor.White) uncolored.Add(i);
        }
        _beams.Show(beams, uncolored, Writable && !_unplaced, turns != null);
        _view.SetLampPreview(lamps.Count == 0 ? null : WorldLightPreview.Serialize(_catalogue, lamps, Era, Placed));
    }

    void Aim(IReadOnlyDictionary<int, Vector2> turns, bool commit)
    {
        if (!PreviewActive || !Writable || _session == null || _source != _session.Document || _unplaced) return;
        if (!commit) { PreviewScene(turns); return; }
        if (Pending)
        {
            foreach (var (index, turn) in turns) _drafts[index] = Lamp(index) with { Turn = turn };
        }
        else if (turns.Count > 0)
        {
            try
            {
                var next = WorldLightBlocks.UpdateTurns(_source, turns);
                if (!ReferenceEquals(next, _source)) { _session.Apply(next, "Aim WorldLight beams"); return; }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { Message(ex.Message); }
        }
        PreviewScene();
    }
}
