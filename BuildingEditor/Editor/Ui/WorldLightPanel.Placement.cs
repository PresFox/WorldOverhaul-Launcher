using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    const string PlacementHint = "Click a building surface or dry ground to place. Esc puts the light away.";

    sealed record MountDrag(int Index, WorldLightFixture Fixture, Point? Press, Point Offset)
    {
        public WorldLightLamp? Proposed { get; set; }
        public CancellationTokenSource? Query;
        public bool Hovering, Released;
        public Point? Pointer;
        public Ray Ray;
        public float Cut;
    }
    MountDrag? _slide;

    void EnableFixtureDrag(Image preview, int i)
    {
        ToolTip.SetTip(preview, "Drag onto the building or ground. Drag the numbered marker to move the light.");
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
        preview.PointerCaptureLost += (_, _) =>
        {
            if (_slide is { Released: false, Hovering: false }) MovePlacement(null, true);
        };
    }

    bool CanPlace => PreviewActive && _view.PickModelOnly && !_view.ShowUnderground &&
        !_view.Wireframe && !_view.ViewingRoutingGraph;

    void EndSlide()
    {
        var previous = _slide;
        _slide = null;
        previous?.Query?.Cancel();
        _beams.PlacementCursor(null);
    }

    internal bool CancelPlacement()
    {
        if (_placementIndex != null) { Revert(); return true; }
        if (_slide == null) return false;
        EndSlide();
        PreviewScene();
        return true;
    }

    void HoverPlacement(Point? at)
    {
        if (_placementIndex is not int i || _slide is { Hovering: false }) return;
        if (at == null || !CanPlace)
        {
            if (_slide == null) return;
            EndSlide();
            Message(PlacementHint, false);
            PreviewScene();
            return;
        }
        if (_slide == null && !StartSlide(i, null, default)) return;
        _slide!.Hovering = true;
        MovePlacement(at, false);
    }

    void RefreshPlacement()
    {
        // On an empty site fixtures are placed in world coordinates. Re-anchor them
        // when the site moves, or when importing a model gives them a parent.
        if (_view.LampPreview != null && _fixtureSite != SiteWithoutModel)
        {
            if (PreviewActive) PreviewScene();
            else PublishFixtures();
        }
        // A wheel zoom or keyboard move can change the surface under a stationary mouse.
        // Ignore frames caused only by updating the lamp itself.
        if (_slide is not { Hovering: true, Pointer: { } at } slide) return;
        if (!CanPlace || slide.Cut != _view.CutHeight || slide.Ray != _view.PickRay(at))
            HoverPlacement(at);
    }

    bool BeginPlacement(Point at)
    {
        if (!PreviewActive) return false;
        if (_slide is { Released: true }) return true;
        if (_placementIndex is int index)
        {
            if (StartSlide(index, null, default)) MovePlacement(at, false);
            else Message("Switch to the solid above-ground view to place lights.");
            return true;
        }
        if (_markers.Pick(_view, at) is not int i || _view.ToScreen(Lamp(i).Position) is not { } mount) return false;
        ActivateBeam(i);
        // A click selects. Dragging uses the actual attachment point, even when
        // this icon has been displaced to keep nearby lights accessible.
        StartSlide(i, at, new Point(mount.X, mount.Y) - at);
        return true;
    }

    bool StartSlide(int i, Point? press, Point offset)
    {
        if (!CanPlace || !Editable(i) || Fixture(i) is not { } fixture) return false;
        EndSlide();
        _slide = new(i, fixture, press, offset);
        return true;
    }

    // Only a supported release can change history. Invalid drops leave all prior drafts intact.
    async void MovePlacement(Point? at, bool finish)
    {
        if (!PreviewActive || _slide is not { Released: false } slide) return;
        slide.Query?.Cancel();
        slide.Released = finish;
        if (slide.Proposed == null && slide.Press is { } press && at is { } cursor)
        {
            var delta = cursor - press;
            if (delta.X * delta.X + delta.Y * delta.Y <= 16)
            {
                if (finish) EndSlide();
                return;
            }
        }
        var point = at.GetValueOrDefault() + slide.Offset;
        bool inside = CanPlace && at != null && new Rect(_view.Bounds.Size).Contains(point);
        int i = slide.Index;
        var lamp = Lamp(i);
        var position = Vector3.Zero;
        var rotation = lamp.Rotation;
        string error = "";
        bool missedBuilding = false;
        slide.Pointer = at;
        slide.Cut = _view.CutHeight;
        slide.Ray = _view.PickRay(point);
        bool supported = inside && WorldLightMountPlacement.TryPlace(_view, point, slide.Fixture, Era, lamp.Rotation,
            out position, out rotation, out error, out missedBuilding);

        void CursorAt(bool? valid)
        {
            if (_placementIndex != i || !inside) _beams.PlacementCursor(null);
            else _beams.PlacementCursor(point, Picture(slide.Fixture.GetVariant(Era)?.PreviewPath), valid);
        }

        // A hit on an edge or a face too small for the base blocks the ray. Never
        // put the light on the ground behind the surface the user pointed at.
        if (missedBuilding)
        {
            CursorAt(null);
            using var query = new CancellationTokenSource();
            slide.Query = query;
            try
            {
                var mount = await WorldLightMountPlacement.GroundMountAsync(_view, slide.Ray, slide.Fixture,
                    Era, lamp.Rotation, query.Token);
                if (query.IsCancellationRequested || !ReferenceEquals(slide, _slide)) return;
                if (mount is { } ground && CanPlace)
                {
                    (position, rotation) = ground;
                    supported = true;
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
            {
                if (query.IsCancellationRequested || !ReferenceEquals(slide, _slide)) return;
                error = "Cannot check the ground. " + ex.Message;
            }
            finally { if (slide.Query == query) slide.Query = null; }
        }

        if (supported)
        {
            CursorAt(true);
            _error.IsVisible = false;
            if (finish)
            {
                var snapped = new Vector3(MathF.Round(position.X, 3), MathF.Round(position.Y, 3), MathF.Round(position.Z, 3));
                if (missedBuilding || WorldLightMountPlacement.Fits(_view, slide.Fixture, Era, snapped, rotation, out _))
                    position = snapped;
            }
            static float Zero(float value) => value == 0 ? 0 : value;
            static Vector3 Pose(Vector3 v) => new(Zero(v.X), Zero(v.Y), Zero(v.Z));
            var moved = lamp with { Position = Pose(position), Rotation = Pose(rotation) };
            if (!finish)
            {
                if (slide.Proposed != moved) { slide.Proposed = moved; PreviewScene(); }
                return;
            }
            EndSlide();
            try
            {
                if (_session != null && _source == _session.Document)
                {
                    bool add = i == _blocks.Count;
                    var next = add ? WorldLightBlocks.Add(_source, moved) : WorldLightBlocks.Update(_source, _blocks[i], moved);
                    if (!ReferenceEquals(next, _source))
                    {
                        _session.Apply(next, add ? "Add WorldLight lamp" : "Move WorldLight fixture");
                        return;
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { error = ex.Message; }
        }
        else CursorAt(false);

        bool restore = slide.Proposed != null;
        slide.Proposed = null;
        if (finish) EndSlide();
        if (restore || finish) PreviewScene();
        if (error.Length > 0) Message(error);
        else if (_placementIndex != null) Message(PlacementHint, false);
        else _error.IsVisible = false;
    }

    WorldLightLamp? Displayed(int i)
    {
        if (_slide is { Proposed: { } proposal } && _slide.Index == i) return proposal;
        if (_placementIndex == i || !_blocks[i].HasRequiredFields || !_blocks[i].CanEdit) return null;
        return Lamp(i);
    }

    void ClearGuides()
    {
        EndSlide();
        _beams.Cancel();
        _beams.Show([], new HashSet<int>(), false, false);
        _markers.Set([]);
    }

    // The editor calls this immediately after changing workspace visibility.
    public void ShowMount()
    {
        if (!PreviewActive)
        {
            ClearGuides();
            PublishFixtures();
            return;
        }
        var markers = new List<WorldLightMarkers.Mount>();
        for (int i = 0; i < _blocks.Count; ++i)
        {
            if (_placementIndex == i || Displayed(i) is not { } lamp) continue;
            bool selected = _selected.Contains(i);
            string stem = "lamp_" + Fixture(i)?.Shape.ToString().ToLowerInvariant();
            var image = _icons.Picture(stem + (selected ? "_selected" : "_normal")) ?? _icons.Picture("marker");
            markers.Add(new(i, lamp.Position, image, selected, selected && i == _selected[0]));
        }
        _markers.Set(markers);
        _view.RefreshBeams();
    }

    void PreviewScene(IReadOnlyDictionary<int, Vector2>? turns = null)
    {
        if (!PreviewActive) return;
        ShowMount();
        var lamps = new List<WorldLightLamp>();
        var beams = new List<WorldLightBeam>();
        var uncolored = new HashSet<int>();
        int count = _catalogue.Error != null ? 0 : _blocks.Count + (Adding ? 1 : 0);
        var groups = _selected.Select(i => Lamp(i).Group).Where(name => name.Length > 0).ToHashSet();
        for (int i = 0; i < count && lamps.Count < WorldLightBlocks.MaximumLamps; ++i)
        {
            if (Displayed(i) is not { } lamp) continue;
            if (turns != null && turns.TryGetValue(i, out var turn)) lamp = lamp with { Turn = turn };
            lamps.Add(lamp);
            if (_showBeams.IsChecked != true || !(_selected.Contains(i) || groups.Contains(lamp.Group))) continue;
            if (WorldLightBeam.Create(i, lamp, _catalogue, Era, Placed) is not { } beam) continue;
            beams.Add(beam);
            if ((i == _blocks.Count || !_blocks[i].HasColor) && lamp.Color == WorldLightColor.White) uncolored.Add(i);
        }
        _beams.Show(beams, uncolored, Writable && _placementIndex == null, turns != null);
        PublishFixtures(lamps);
    }

    BuildingSite? _fixtureSite;
    BuildingSite? SiteWithoutModel => _view.Scene is { Meshes.Count: 0 } ? _view.GameRenderer?.CurrentSite : null;

    void PublishFixtures(IReadOnlyCollection<WorldLightLamp>? lamps = null)
    {
        if (!HasLightScene || _catalogue.Error != null)
        {
            _view.SetLampPreview(null);
            return;
        }
        // Other tabs show only committed lamps, never a drag or an unplaced fixture.
        lamps ??= _blocks.Where(b => b.CanEdit && b.HasRequiredFields)
            .Take(WorldLightBlocks.MaximumLamps).Select(b => b.Lamp).ToArray();
        _fixtureSite = SiteWithoutModel;
        _view.SetLampPreview(lamps.Count == 0 ? null :
            WorldLightPreview.Serialize(_catalogue, lamps, Era, Placed, _fixtureSite));
    }

    void Aim(IReadOnlyDictionary<int, Vector2> turns, bool commit)
    {
        if (!PreviewActive || !Writable || _session == null || _source != _session.Document || _placementIndex != null) return;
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
