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
            var time = Find<Slider>((Control)lighting.Content!, "TimeOfDaySlider");
            Click("LampNight");
            Check.Equal(22d, time.Value, "night preview");
            Click("LampDay");
            Check.Equal(12d, time.Value, "day preview");
            Check.Require(!panel.Pending && window.Host.Viewport.LampPreview == null, "preview controls do not add a lamp");
            var fixture = catalogue.Find("flood_yard_large") ?? catalogue.Fixtures.First();
            var chooser = Find<ComboBox>(window, "LampFixture");
            for (int i = 0; i < catalogue.Fixtures.Count; ++i)
            {
                chooser.SelectedIndex = i;
                var variant = catalogue.Fixtures[i].GetVariant(WorldLightEra.Old);
                Check.Equal(variant?.Yaw != null, Find<TextBox>(window, "LampSwivel").IsEffectivelyVisible, "swivel availability");
                Check.Equal(variant?.Pitch != null, Find<TextBox>(window, "LampTilt").IsEffectivelyVisible, "tilt availability");
                Check.Equal(variant?.HorizontalAngle != null, Find<TextBox>(window, "LampHorizontal").IsEffectivelyVisible, "beam availability");
                Check.Equal(variant?.VerticalAngle != null, Find<TextBox>(window, "LampVertical").IsEffectivelyVisible, "vertical beam availability");
            }
            chooser.SelectedIndex = catalogue.Fixtures.ToList().IndexOf(fixture);
            Find<TextBox>(window, "LampStrength").Text = "1150";
            Find<TextBox>(window, "LampGroup").Text = "YARD";
            if (fixture.Shape == WorldLightShape.Flood)
            {
                Find<TextBox>(window, "LampHorizontal").Text = "95";
                Find<TextBox>(window, "LampVertical").Text = "55";
                Find<TextBox>(window, "LampTilt").Text = "20";
            }
            Click("LampPick");
            var view = window.Host.Viewport;
            var local = new Point(Math.Floor(view.Bounds.Width / 2), Math.Floor(view.Bounds.Height / 2));
            Check.Require(view.TryPick(local, out var hit), "the test building has a surface at the centre");
            var mount = new Vector3(MathF.Round(hit.Point.X, 3), MathF.Round(hit.Point.Y, 3), MathF.Round(hit.Point.Z, 3));
            var at = view.TranslatePoint(local, window) ?? throw new Exception("No viewport");
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check.Equal<Vector3?>(mount, window.Host.Overlay.LampMount, "the mount follows the selected point");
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
            era.SelectedIndex = (int)WorldLightEra.Late;
            Check.Require(!panel.Pending && view.LampPreview != draft, "changing era replaces the rendered model only");
            era.SelectedIndex = (int)WorldLightEra.Old;
            var lamp = WorldLightBlocks.Read(session.Document).Single().Lamp;
            Check.Equal(fixture.Id, lamp.Fixture, "selected fixture");
            Check.Equal(mount, lamp.Position, "picked model position");
            Check.Equal(1150f, lamp.Strength, "the INI stores authored strength, regardless of preview era");
            string power = Find<TextBlock>(window, "LampEffectiveStrength").Text ?? "";
            Check.Require(power.Contains($"{catalogue.Settings.EffectiveStrength(1150, fixture.Size, WorldLightEra.Old):0.##}"),
                "the panel shows the era-adjusted strength");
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
            Find<TextBox>(window, "LampRed").Text = "256";
            Check.Equal(draft, view.LampPreview, "invalid draft keeps the last valid preview");
            window.SetMode(WorkspaceMode.Building);
            Check.Require(window.Mode == WorkspaceMode.WorldLight && Find<TextBlock>(window, "LampError").IsVisible,
                "an invalid colour keeps the draft open");
            Find<TextBox>(window, "LampRed").Text = "226";
            string recoloured = view.LampPreview ?? throw new Exception("Missing recoloured preview");
            Check.Require(recoloured != draft, "colour updates before Save");
            window.SaveBuilding();
            Check.Require(!session.IsDirty && !panel.Pending, "Save flushes the panel");
            var reopen = new EditorSession(BuildingStore.Load(folder, gameRoot), session.Schema, gameRoot);
            Check.Equal(lamp with { Color = new WorldLightColor(226, 255, 255) },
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
        }
        finally
        {
            window.ConfirmDiscard = () => Task.FromResult(true);
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
