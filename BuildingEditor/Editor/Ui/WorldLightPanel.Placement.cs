using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

internal sealed partial class WorldLightPanel
{
    const string PlacementHint = "Click a wall, roof or dry ground. Wheel turns 5° · R turns 90° · Shift + wheel zooms · Esc cancels.";
    // Hover and press use different drags. Keep the pending turn until placement or cancellation.
    float _placementTwist;

    sealed record MountDrag(int Index, WorldLightFixture Fixture, Point? Press, Point Offset)
    {
        public WorldLightLamp? Proposed { get; set; }
        public CancellationTokenSource? Query;
        public bool Hovering, Released, Previewing;
        public Point? Pointer;
        public Ray Ray;
        public float Cut;
        public float Twist;
    }
    MountDrag? _slide;

    void EnableFixtureDrag(Image preview, int i)
    {
        ToolTip.SetTip(preview, "Drag onto a wall, roof or dry ground. Wheel turns 5° · R turns 90° · Shift + wheel zooms.");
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
        preview.PointerWheelChanged += (_, e) =>
        {
            if (e.Pointer.Captured == preview && new Rect(_view.Bounds.Size).Contains(e.GetPosition(_view)))
                _view.HandleWheel(e);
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
        _groundTurn = null;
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
        if (_slide is not { Released: false, Pointer: { } at } slide) return;
        if (!CanPlace) { EndSlide(); return; }
        if (slide.Cut != _view.CutHeight || slide.Ray != _view.PickRay(at + slide.Offset))
            MovePlacement(at, false);
    }

    // Repeated quarter turns can arrive before the viewer confirms ground contact.
    sealed class GroundTurn(float degrees)
    {
        public float Degrees = degrees;
    }
    GroundTurn? _groundTurn;

    bool RotateMount(float degrees, bool placementOnly)
    {
        if (!CanPlace || !Writable || _selected.Count == 0) return false;
        // A selected lamp, or a marker press below the drag threshold, leaves the wheel to the camera.
        if (placementOnly && _placementIndex == null && _slide is not { Released: false, Pointer: not null })
            return false;
        if (_rotationTimer.IsEnabled) StopRotation();
        if (_slide is { Released: true } || Pending) return true;
        int i = _slide?.Index ?? _placementIndex ?? _selected[0];
        if (!Editable(i) || Fixture(i) is not { } fixture) return false;
        if (_placementIndex == i)
        {
            _placementTwist = MathF.IEEERemainder(_placementTwist + degrees, 360f);
            if (_slide?.Pointer is { } hover) MovePlacement(hover, false);
            return true;
        }
        // A held marker is still a click until it moves past the drag threshold.
        if (_slide is { Press: not null, Pointer: null }) EndSlide();
        if (_slide is { } slide)
        {
            slide.Twist = MathF.IEEERemainder(slide.Twist + degrees, 360f);
            if (slide.Pointer is { } at) MovePlacement(at, false);
            return true;
        }
        if (_groundTurn != null) _groundTurn.Degrees += degrees;
        else TurnPlaced(i, fixture, degrees);
        return true;
    }

    async void TurnPlaced(int i, WorldLightFixture fixture, float degrees)
    {
        if (_session == null || _source != _session.Document) return;
        var lamp = Lamp(i);
        if (!WorldLightMountFootprint.TryGet(fixture, Era, out var hull, out var normal, out var error))
        {
            Message(error);
            return;
        }
        var rotation = WorldLightMountPlacement.Spin(lamp.Rotation, normal, degrees);
        const string unsupported = "The base needs more flat space to turn here.";
        try
        {
            if (_view.Scene is not { } scene) return;
            if (!WorldLightMountPlacement.Fits(scene, hull, normal, lamp.Position, rotation, out error))
            {
                // A failed wall or roof turn must never fall through to terrain.
                if (WorldLightMountPlacement.Fits(scene, hull, normal, lamp.Position, lamp.Rotation))
                {
                    Message(error);
                    return;
                }
                var turn = _groundTurn = new GroundTurn(degrees);
                try
                {
                    bool supported = await WorldLightMountPlacement.OnGroundAsync(_view, lamp, hull, normal);
                    if (_groundTurn != turn || !CanPlace || !Writable || Pending || _selected.Count == 0 ||
                        _selected[0] != i || _source != _session.Document) return;
                    if (!supported) { Message(unsupported); return; }
                    rotation = WorldLightMountPlacement.Spin(lamp.Rotation, normal, turn.Degrees);
                }
                finally { if (_groundTurn == turn) _groundTurn = null; }
            }
            var next = WorldLightBlocks.Update(_source, _blocks[i], lamp with { Rotation = rotation });
            if (!ReferenceEquals(next, _source)) _session.Apply(next, "Rotate WorldLight fixture");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or TimeoutException)
        {
            Message(ex.Message);
        }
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
        if (_rotationTimer.IsEnabled) StopRotation();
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
        if (!slide.Previewing && slide.Press is { } press && at is { } cursor)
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
        float twist = _placementIndex == i ? _placementTwist : slide.Twist;
        var position = Vector3.Zero;
        var rotation = lamp.Rotation;
        string error = "";
        var target = WorldLightMountPlacement.Target.None;
        slide.Pointer = at;
        slide.Cut = _view.CutHeight;
        slide.Ray = _view.PickRay(point);
        bool supported = inside && WorldLightMountPlacement.TryPlace(_view, point, slide.Fixture, Era, lamp.Rotation,
            out position, out rotation, out error, out target, twist);
        bool hasPose = target == WorldLightMountPlacement.Target.Building;
        var variant = slide.Fixture.GetVariant(Era);

        void CursorAt(bool? valid, WorldLightLamp? ghost = null)
        {
            if (!inside) { _beams.PlacementCursor(null); return; }
            var picture = _placementIndex == i || !hasPose ? Picture(variant?.PreviewPath) : null;
            var outline = valid == false && ghost != null && variant != null
                ? WorldLightMountFootprint.ProjectOutline(_view, variant, ghost) : null;
            _beams.PlacementCursor(point, picture, valid, valid == false ? error : null, outline);
        }

        // A hit on an edge or a face too small for the base blocks the ray. Never
        // put the light on the ground behind the surface the user pointed at.
        if (target == WorldLightMountPlacement.Target.CheckGround)
        {
            CursorAt(null);
            using var query = new CancellationTokenSource();
            slide.Query = query;
            try
            {
                var mount = await WorldLightMountPlacement.GroundMountAsync(_view, slide.Ray, slide.Fixture,
                    Era, lamp.Rotation, query.Token, twist);
                if (query.IsCancellationRequested || !ReferenceEquals(slide, _slide)) return;
                if (mount is { } ground && CanPlace)
                {
                    (position, rotation, supported) = ground;
                    hasPose = true;
                    error = supported ? "" : slide.Fixture.Surface == WorldLightSurface.Ground ?
                        "A free-standing lamp needs dry land or a level yard at ground height." :
                        "The ground is uneven or wet under part of the base.";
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

        if (supported && finish)
        {
            var snapped = new Vector3(MathF.Round(position.X, 3), MathF.Round(position.Y, 3), MathF.Round(position.Z, 3));
            if (target == WorldLightMountPlacement.Target.CheckGround ||
                WorldLightMountPlacement.Fits(_view, slide.Fixture, Era, snapped, rotation, out _))
                position = snapped;
        }
        static float Zero(float value) => value == 0 ? 0 : value;
        static Vector3 Pose(Vector3 v) => new(Zero(v.X), Zero(v.Y), Zero(v.Z));
        var moved = lamp with { Position = Pose(position), Rotation = Pose(rotation) };
        if (supported && WorldLightBlocks.PlacementConflict(_blocks, moved,
            i < _blocks.Count ? _blocks[i].StartLine : null) is { } conflict)
        {
            supported = false;
            error = conflict;
        }

        // A rejected surface still supplies the preview pose. Only a valid
        // release writes to the document. An invalid click keeps the new lamp armed.
        if (inside && (!finish || (!supported && _placementIndex == i)))
        {
            if (finish) { slide.Hovering = true; slide.Released = false; }
            var ghost = hasPose ? moved : null;
            CursorAt(supported, ghost);
            _error.IsVisible = false;
            if (!slide.Previewing || slide.Proposed != ghost)
            {
                slide.Previewing = true;
                slide.Proposed = ghost;
                PreviewScene();
            }
            return;
        }
        if (supported)
        {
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
        else _beams.PlacementCursor(null);

        bool restore = slide.Previewing;
        slide.Previewing = false;
        slide.Proposed = null;
        if (finish) EndSlide();
        if (restore || finish) PreviewScene();
        if (error.Length > 0) Message(error);
        else if (_placementIndex != null) Message(PlacementHint, false);
        else _error.IsVisible = false;
    }

    WorldLightLamp? Displayed(int i)
    {
        if (_slide is { Previewing: true } && _slide.Index == i) return _slide.Proposed;
        if (_placementIndex == i || !_blocks[i].HasRequiredFields || !_blocks[i].CanEdit) return null;
        return Lamp(i);
    }

    void ClearGuides()
    {
        StopRotation(redraw: false);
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
            if (_placementIndex == i || _slide is { Previewing: true } drag && drag.Index == i ||
                Displayed(i) is not { } lamp) continue;
            bool selected = _selected.Contains(i);
            string stem = "lamp_" + Fixture(i)?.Shape.ToString().ToLowerInvariant();
            var image = _icons.Picture(stem + (selected ? "_selected" : "_normal")) ?? _icons.Picture("marker");
            markers.Add(new(i, lamp.Position, image, selected, selected && i == _selected[0]));
        }
        _markers.Set(markers);
        _view.RefreshBeams();
    }

    // The preview world contains this building alone. Assign slots in definition
    // order, including switched-off lamps, without changing the saved flags.
    IEnumerable<(int Index, WorldLightLamp Lamp, WorldLightVariant Variant)> PreviewLamps(bool committedOnly = false)
    {
        if (_catalogue.Error != null) yield break;
        int remaining = WorldLightPreview.FarLightSlots;
        int count = _blocks.Count + (!committedOnly && Adding ? 1 : 0);
        var included = new WorldLightBlocks.PlacementList();
        for (int i = 0; i < count; i++)
        {
            var lamp = committedOnly
                ? (_blocks[i] is { CanEdit: true, HasRequiredFields: true } block ? block.Lamp : null)
                : Displayed(i);
            if (lamp == null || _catalogue.Find(lamp.Fixture) is not { } fixture ||
                fixture.GetVariant(Era) is not { Emitter: not null } variant) continue;
            if (included.TryAdd(lamp, i) != null) continue;
            if (lamp.FarLight && remaining-- <= 0)
                lamp = _catalogue.Settings.WithFarLight(lamp, fixture.Size, Placed, false);
            yield return (i, lamp, variant);
        }
    }

    void PreviewScene(IReadOnlyDictionary<int, Vector2>? turns = null)
    {
        if (!PreviewActive) return;
        ShowMount();
        var lamps = new List<WorldLightLamp>();
        List<FixtureTurn>? joints = _rotationTimer.IsEnabled ? [] : null;
        var beams = new List<WorldLightBeam>();
        var uncolored = new HashSet<int>();
        var groups = _selected.Select(i => Lamp(i).Group).Where(name => name.Length > 0).ToHashSet();
        foreach (var (i, preview, variant) in PreviewLamps())
        {
            var lamp = preview;
            if (turns != null && turns.TryGetValue(i, out var turn)) lamp = lamp with { Turn = turn };
            // The serialised fixture remains at its authored aim. Only the displayed
            // guide and the matching live yaw joint get the temporary turn.
            lamps.Add(lamp);
            if (joints != null && _rotationDegrees.TryGetValue(i, out var degrees))
            {
                var axis = variant.Parts.First(p => p.Motion?.Axis == WorldLightTurnAxis.Yaw);
                float yaw = axis.Motion!.Limit.Hold(lamp.Turn.X + (float)degrees);
                joints.Add(new(WorldLightPreview.FixtureId(lamps.Count), axis.Node, yaw));
                lamp = lamp with { Turn = new(yaw, lamp.Turn.Y) };
            }
            if (_showBeams.IsChecked != true || !(_selected.Contains(i) || groups.Contains(lamp.Group))) continue;
            beams.AddRange(WorldLightBeam.CreateAll(i, lamp, _catalogue, Era, Placed));
            if ((i == _blocks.Count || !_blocks[i].HasColor) && lamp.Color == WorldLightColor.White) uncolored.Add(i);
        }
        _beams.Show(beams, uncolored, Writable && _placementIndex == null && joints == null, turns != null);
        PublishFixtures(lamps, joints);
    }

    BuildingSite? _fixtureSite;
    BuildingSite? SiteWithoutModel => _view.Scene is { Meshes.Count: 0 } ? _view.GameRenderer?.CurrentSite : null;

    void PublishFixtures(IReadOnlyCollection<WorldLightLamp>? lamps = null, IReadOnlyList<FixtureTurn>? joints = null)
    {
        if (!HasLightScene || _catalogue.Error != null)
        {
            _view.SetLampPreview(null);
            return;
        }
        // Other tabs show only committed lamps, never a drag or an unplaced fixture.
        lamps ??= PreviewLamps(committedOnly: true).Select(entry => entry.Lamp).ToArray();
        _fixtureSite = SiteWithoutModel;
        _view.SetLampPreview(lamps.Count == 0 ? null :
            WorldLightPreview.Serialize(_catalogue, lamps, Era, Placed, _fixtureSite), joints);
    }

    void Aim(IReadOnlyDictionary<int, Vector2> turns, bool commit)
    {
        if (!PreviewActive || !Writable || _session == null || _source != _session.Document || _placementIndex != null) return;
        _settings.FollowBeam(turns);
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
