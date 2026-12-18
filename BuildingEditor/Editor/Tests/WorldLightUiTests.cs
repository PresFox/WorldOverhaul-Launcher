using System.Numerics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Ui;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static partial class UiSmokeTests
{
    static void CheckWorldLight(EditorWindow original, string realRoot, string source, string gameRoot, string output)
    {
        Check.Require(!original.GetVisualDescendants().OfType<ToggleButton>().Any(b => b.Name == "ModeWorldLight"),
            "WorldLight must be absent without its component");
        var catalogue = WorldLightCatalogue.Load(realRoot);
        if (!catalogue.Installed) return;
        Check.Require(catalogue.Error == null, catalogue.Error ?? "");
        Console.WriteLine($"WorldLight: {catalogue.Fixtures.Count} fixtures, {catalogue.Fixtures.Sum(f => f.Variants.Count)} variants, {catalogue.Warnings.Count} warnings");
        string folder = Path.Combine(GameRoot.MediaRoot(gameRoot), "buildingeditor", "worldlight_test");
        CopyFixture(source, folder, includeXml: false);
        File.WriteAllText(Path.Combine(folder, "building.ini"), "$NAME_STR \"Lamp test\"\n$TYPE_DISTRIBUTION_OFFICE\nend\n");
        var window = new EditorWindow(new EditorEnvironment(gameRoot), BuildingStore.LocationOf(folder, gameRoot),
            startGameRenderer: false, lights: catalogue) { Width = 1500, Height = 950 };
        void Click(string name)
        {
            ForceLayout(window);
            var button = Find<Button>(window, name);
            Check.Require(button.IsEffectivelyEnabled && button.IsEffectivelyVisible, name + " is not available");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        try
        {
            window.Show();
            WaitUntil(() => window.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "opening the light fixture building");
            var session = window.Session ?? throw new Exception("No open building");
            var button = Find<ToggleButton>(window, "ModeWorldLight");
            window.SetEditorMode(EditorMode.Native);
            Check.Require(!button.IsVisible, "native mode hides WorldLight");
            window.SetEditorMode(EditorMode.WorldOverhaul);
            Click("ModeWorldLight");
            ForceLayout(window);
            Check.Equal(WorkspaceMode.WorldLight, window.Mode, "dock opens the lamp panel");
            var panel = Find<WorldLightPanel>(window, "WorldLightPanel");
            var era = Find<ComboBox>(window, "LampEra");
            era.SelectedIndex = (int)WorldLightEra.Old;
            Check.Require(!panel.Pending, "changing era alone must not author a lamp");
            var lighting = (Flyout)Find<DropDownButton>(window, "PreviewLighting").Flyout!;
            using (var ok = JsonDocument.Parse("""{"worldLights":{"rejectedShaders":[],"missingBindings":1}}"""))
                window.Host.CheckShaders(ok.RootElement);
            Check.Require(!window.Host.Children.Any(c => c.Name == "ShaderWarning"), "unrelated errors must not warn about shaders");
            using (var bad = JsonDocument.Parse("""{"worldLights":{"rejectedShaders":["default_water.ini"]}}"""))
            {
                window.Host.CheckShaders(bad.RootElement);
                ForceLayout(window);
                var warning = Find<Border>(window, "ShaderWarning");
                Check.Require(warning.IsEffectivelyVisible && warning.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text?.Contains("Run the game once") == true), "one rejected shader shows the recovery instructions");
                Click("DismissShaderWarning");
                window.Host.CheckShaders(bad.RootElement);
                Check.Require(!warning.IsVisible, "repeated frames respect dismissal");
            }
            var time = Find<Slider>((Control)lighting.Content!, "TimeOfDaySlider");
            Click("LampNight");
            Check.Equal(22d, time.Value, "night preview");
            Click("LampDay");
            Check.Equal(12d, time.Value, "day preview");
            Check.Require(!panel.Pending && window.Host.Viewport.LampPreview == null, "preview controls do not add a lamp");
            var fixture = catalogue.Find("flood_yard_large") ?? catalogue.Fixtures.First();
            void Pick(string button, string model)
            {
                Click(button);
                var picker = window.OwnedWindows.OfType<WorldLightModelPicker>().Single();
                ForceLayout(picker);
                Find<ToggleButton>(picker, "LampModel_" + model).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Find<Button>(picker, "LampModelSelect").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            Pick("LampNew", fixture.Id);
            ForceLayout(window);
            Check.Require(panel.Pending && !Find<Button>(window, "LampApply").IsEnabled, "add requires a supported placement");
            if (catalogue.Find("spot_service_large") is { } alternative && alternative != fixture)
            {
                Pick("LampChangeModel0", alternative.Id);
                ForceLayout(window);
                Check.Require(Find<Slider>(window, "LampSpot").IsEffectivelyVisible &&
                    Find<Slider>(window, "LampRpm").IsEffectivelyVisible, "spotlights offer a cone angle and automatic rotation");
                Pick("LampChangeModel0", fixture.Id);
                ForceLayout(window);
            }
            var view = window.Host.Viewport;
            var local = new Point(Math.Floor(view.Bounds.Width / 2), Math.Floor(view.Bounds.Height / 2));
            Check.Require(view.TryPick(local, out var hit), "the test building has a surface at the centre");
            var mount = new Vector3(MathF.Round(hit.Point.X, 3), MathF.Round(hit.Point.Y, 3), MathF.Round(hit.Point.Z, 3));
            var at = view.TranslatePoint(local, window) ?? throw new Exception("No viewport");
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check.Equal<Vector3?>(mount, window.Host.Overlay.LampMount, "the mount follows the selected point");
            ForceLayout(window);
            Find<Slider>(window, "LampStrength").Value = 25;
            float authored = catalogue.Settings.MaximumStrength(fixture.Size, WorldLightEra.Old) * .25f;
            if (fixture.Shape == WorldLightShape.Flood)
            {
                Find<Slider>(window, "LampHorizontal").Value = 95;
                Find<Slider>(window, "LampVertical").Value = 55;
            }
            var draft = view.LampPreview ?? throw new Exception("Missing fixture preview before Apply");
            using (var json = JsonDocument.Parse(draft))
            {
                var placed = json.RootElement.GetProperty("fixtures")[0];
                Check.Equal(fixture.GetVariant(WorldLightEra.Old)!.ModelPath, placed.GetProperty("model").GetString(), "draft model");
                Check.Equal(mount.Y, placed.GetProperty("position").GetProperty("y").GetSingle(), "draft mount height");
                Check.Equal(0, WorldLightBlocks.Read(session.Document).Count, "preview leaves the document alone");
            }
            Click("LampApply");
            Check.Equal(draft, view.LampPreview, "Apply keeps the preview in place");
            var mounted = session.Document;
            var initialRotation = WorldLightBlocks.Read(mounted).Single().Lamp.Rotation;
            var slide = new[] { new Point(18, 0), new Point(-18, 0), new Point(0, 18), new Point(0, -18) }
                .First(delta => WorldLightMountPlacement.TryPlace(view, local + delta, fixture, WorldLightEra.Old,
                    initialRotation, out _, out _, out _));
            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(at + slide);
            Check.Require(view.LampPreview != draft && session.Document == mounted, "sliding previews without writing");
            window.MouseUp(new Point(-30, -30), MouseButton.Left);
            Check.Require(view.LampPreview == draft && session.Document == mounted, "a missed drop restores the lamp");
            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(at + slide);
            window.MouseUp(at + slide, MouseButton.Left);
            Check.Require(WorldLightBlocks.Read(session.Document).Single().Lamp.Position != mount, "dragging the marker moves the lamp");
            window.UndoEdit();
            Check.Equal(draft, view.LampPreview, "one undo restores the mount");
            era.SelectedIndex = (int)WorldLightEra.Late;
            Check.Require(!panel.Pending && view.LampPreview != draft, "changing era replaces the rendered model only");
            var placedEra = Find<ComboBox>(window, "LampPlacementEra");
            placedEra.SelectedIndex = (int)WorldLightEra.Old;
            using (var json = JsonDocument.Parse(view.LampPreview!))
                Check.Equal(catalogue.Settings.EffectiveStrength(authored, fixture.Size, WorldLightEra.Late, WorldLightEra.Old),
                    json.RootElement.GetProperty("fixtures")[0].GetProperty("lights")[0].GetProperty("strength").GetSingle(),
                    "the selected placement era controls the preview percentage");
            Check.Require(!panel.Pending, "placement and preview eras do not change authored values");
            placedEra.SelectedIndex = 0;
            era.SelectedIndex = (int)WorldLightEra.Old;
            var lamp = WorldLightBlocks.Read(session.Document).Single().Lamp;
            Check.Equal(fixture.Id, lamp.Fixture, "selected fixture");
            Check.Equal(mount, lamp.Position, "picked model position");
            Check.Near(authored, lamp.Strength, .001f, "the INI stores authored strength, regardless of preview era");
            Check.Near(25, (float)Find<Slider>(window, "LampStrength").Value, .01f, "the slider restores the placement percentage");
            if (fixture.Shape == WorldLightShape.Flood)
                Check.Equal<WorldLightAngle?>(new WorldLightAngle(95, 55), lamp.Angle, "the flood beam stores both angles");
            Directory.CreateDirectory(output);
            Capture(window, Path.Combine(output, "worldlight.png"), "WorldLight");
            window.Width = 1100;
            window.Height = 700;
            ForceLayout(window);
            Capture(window, Path.Combine(output, "worldlight-small.png"), "WorldLight at minimum size");
            window.UndoEdit();
            Check.Equal(0, WorldLightBlocks.Read(session.Document).Count, "undo add lamp");
            Check.Require(view.LampPreview == null, "undo clears the preview");
            window.RedoEdit();
            Check.Equal(draft, view.LampPreview, "redo restores the preview");
            Check.Equal(lamp, WorldLightBlocks.Read(session.Document).Single().Lamp, "redo add lamp");
            ForceLayout(window);
            Check.Equal(0d, Find<Slider>(window, "LampSaturation").Value, "white starts without saturation");
            Find<Slider>(window, "LampHue").Value = 0;
            var saturation = Find<Slider>(window, "LampSaturation");
            saturation.Value = saturation.Maximum;
            string recoloured = view.LampPreview ?? throw new Exception("Missing recoloured preview");
            Check.Require(recoloured != draft && panel.Pending, "colour updates before Save");
            window.SaveBuilding();
            Check.Require(!session.IsDirty && !panel.Pending, "Save flushes the panel");
            var reopen = new EditorSession(BuildingStore.Load(folder, gameRoot), session.Schema, gameRoot);
            Check.Equal(lamp with { Color = new WorldLightColor(255, 0, 0) },
                WorldLightBlocks.Read(reopen.Document).Single().Lamp, "lamp after reopening");
            Click("LampRemove");
            Check.Equal(0, WorldLightBlocks.Read(session.Document).Count, "remove lamp");
            Check.Require(view.LampPreview == null, "remove clears the preview");
            window.UndoEdit();
            window.SetMode(WorkspaceMode.Building);
            Check.Require(window.Host.Overlay.LampMount == null, "other workspaces hide the pin");
            Check.Equal(recoloured, view.LampPreview, "other workspaces still render fixtures");
            window.SetEditorMode(EditorMode.Native);
            Check.Require(view.LampPreview == null, "native mode hides fixtures");
            window.SetEditorMode(EditorMode.WorldOverhaul);
            Check.Equal(recoloured, view.LampPreview, "WorldOverhaul restores fixtures");
            Capture(window, Path.Combine(output, "worldlight-dock.png"), "WorldLight dock");
            if (catalogue.Find("spot_service_large") == null) return;

            window.Width = 1500;
            window.Height = 950;
            window.SetMode(WorkspaceMode.WorldLight);
            era.SelectedIndex = (int)WorldLightEra.Late;
            foreach (float x in new[] { -5f, 5f })
                session.Apply(WorldLightBlocks.Add(session.Document, new("spot_service_large", new(x, 10, 0), 4000)
                    { Turn = new(0, 40), Angle = new(20) }), "Place test spotlight");
            if (fixture.Shape == WorldLightShape.Flood)
            {
                Click("LampAll");
                ForceLayout(window);
                Find<Slider>(window, "LampSpot").Value = 15;
                Find<Slider>(window, "LampHorizontal").Value = 50;
                Click("LampModeAlways");
                Click("LampApply");
                var mixed = WorldLightBlocks.Read(session.Document);
                Check.Require(mixed.All(b => b.Lamp.Mode == WorldLightMode.Always) &&
                    mixed[0].Lamp.Angle is { Horizontal: 50, Vertical: 55 } &&
                    mixed.Skip(1).All(b => b.Lamp.Angle is { Horizontal: 15, Vertical: null }),
                    "mixed selections change the appropriate beam shapes and retain the other axis");
                window.UndoEdit();
                Click("LampAll");
                Click("LampMember0");
            }
            Click("LampMember0");
            Click("LampMember1");
            Click("LampMember2");
            Click("LampNewGroup");
            ForceLayout(window);
            Find<TextBox>(window, "LampGroupName").Text = "pair";
            Dispatcher.UIThread.RunJobs();
            Click("LampAssignGroup");
            var pair = WorldLightBlocks.Read(session.Document);
            Check.Require(pair[0].Lamp.Group == "" && pair.Skip(1).All(b => b.Lamp.Group == "PAIR"),
                "grouping affects only checked lamps");
            Click("LampMember0");
            Check.Equal(1, view.BeamTool!.Beams.Count, "ungrouped lamps aim alone");
            Click("LampMember1");
            Click("LampGroup_PAIR");
            ForceLayout(window);
            Check.Equal(2, view.BeamTool.Beams.Count, "selecting the group shows both beams");
            Check.Require(Find<Image>(window, "LampPreviewImage1").IsEffectivelyVisible &&
                Find<Image>(window, "LampPreviewImage2").IsEffectivelyVisible, "each selected member has a model preview");
            var pairDocument = session.Document;
            Find<Slider>(window, "LampStrength").Value = 25;
            Find<Slider>(window, "LampSpot").Value = 18;
            Find<Slider>(window, "LampRpm").Value = -12.5;
            Find<CheckBox>(window, "LampNoShadows").IsChecked = true;
            Check.Require(panel.Pending && session.Document == pairDocument, "group slider changes remain a single draft");
            Click("LampApply");
            var edited = WorldLightBlocks.Read(session.Document);
            float quarter = catalogue.Settings.MaximumStrength(catalogue.Find("spot_service_large")!.Size, WorldLightEra.Late) * .25f;
            Check.Require(edited[0].Lamp == pair[0].Lamp && edited.Skip(1).All(b =>
                b.Lamp is { TurnsPerMinute: -12.5f, NoShadows: true, Angle.Horizontal: 18 } &&
                Math.Abs(b.Lamp.Strength - quarter) < .001f), "the selected group shares strength, angle, rotation and shadows");
            window.UndoEdit();
            Check.Equal(pairDocument, session.Document, "one undo restores every grouped setting");
            view.Camera.Target = new(0, 5, 6);
            view.Camera.Distance = 42;
            view.Camera.Yaw = .4f;
            view.Camera.Pitch = .55f;
            view.RequestNextFrameRendering();
            ForceLayout(window);
            Point Screen(Vector3 target)
            {
                var p = view.ToScreen(target) ?? throw new Exception("Test handle behind camera");
                return view.TranslatePoint(new Point(p.X, p.Y), window) ?? throw new Exception("Missing viewport");
            }
            var originalBeam = view.BeamTool.Beams.First();
            var from = Screen(originalBeam.Aim!.Value);
            var to = Screen(originalBeam.Aim.Value + new Vector3(3, 0, 4));
            var before = session.Document;
            var beforeScene = view.LampPreview;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Point(2, 1));
            Check.Equal(beforeScene, view.LampPreview, "ignore a slight wobble");
            window.MouseMove(to);
            Check.Require(view.LampPreview != beforeScene && session.Document == before, "live beam drag leaves history untouched");
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var changed = WorldLightBlocks.Read(session.Document);
            Check.Require(changed[1].Lamp.Turn.X > 0 && changed[1].Lamp.Turn.Y < 40 &&
                Math.Abs(changed[1].Lamp.Turn.X + changed[2].Lamp.Turn.X - 360) < .01f &&
                changed[1].Lamp.Turn.Y == changed[2].Lamp.Turn.Y, "paired beams aim in opposite directions");
            Check.Require(changed.Zip(pair).All(p => p.First.Lamp with { Turn = p.Second.Lamp.Turn } == p.Second.Lamp),
                "aiming leaves the mounts and other fields alone");
            window.UndoEdit();
            Check.Equal(beforeScene, view.LampPreview, "one undo restores the entire group");
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.MouseUp(to, MouseButton.Left);
            Check.Equal(beforeScene, view.LampPreview, "escape cancels the gesture");
            var tilt = Screen(originalBeam.Tilt!.Value);
            var tiltTarget = Screen(originalBeam.Light + Vector3.Normalize(new Vector3(0, -.3f, 1)) *
                Vector3.Distance(originalBeam.Light, originalBeam.Tilt.Value));
            window.MouseDown(tilt, MouseButton.Left);
            window.MouseMove(tiltTarget);
            window.MouseUp(tiltTarget, MouseButton.Left);
            var tilted = WorldLightBlocks.Read(session.Document);
            Check.Require(tilted.Skip(1).All(b => b.Lamp.Turn.X == 0 && b.Lamp.Turn.Y < 40),
                "the middle handle tilts both spots without changing swivel");
            window.UndoEdit();
            Check.Equal(beforeScene, view.LampPreview, "undo paired tilt");
            Capture(window, Path.Combine(output, "worldlight-groups.png"), "WorldLight group selection");
            Find<Slider>(window, "LampStrength").Value = 35;
            var draftScene = view.LampPreview;
            var beforeDraft = session.Document;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to);
            window.MouseUp(to, MouseButton.Left);
            Check.Require(panel.Pending && session.Document == beforeDraft && view.LampPreview != draftScene,
                "dragging a group draft updates the preview until Apply");
            panel.Revert();
            Check.Equal(beforeScene, view.LampPreview, "cancel restores the group preview");
            Find<ToggleButton>(window, "LampShowBeams").IsChecked = false;
            Check.Require(view.BeamTool.Beams.Count == 0 && view.LampPreview == beforeScene, "hiding guides preserves lighting");
            Click("LampUngroup1");
            Check.Equal("", WorldLightBlocks.Read(session.Document)[1].Lamp.Group, "remove a lamp from the group");
            window.UndoEdit();
            Check.Equal(beforeScene, view.LampPreview, "one undo restores group membership");
            Click("LampMember1");
            Click("LampGroup_PAIR");
            Click("LampRemove");
            Check.Equal(pair[0].Lamp, WorldLightBlocks.Read(session.Document).Single().Lamp, "group removal keeps the other lamp");
            window.UndoEdit();
            Check.Equal(beforeScene, view.LampPreview, "one undo restores all removed members");
        }
        finally
        {
            window.ConfirmDiscard = () => Task.FromResult(true);
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
