using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal static partial class FootpathEditorTests
{
    internal static int CaptureNativePhotos(string executable, string runtime, string output, string? game, string? definition, string? draft)
    {
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        Directory.CreateDirectory(output);
        runtime = Path.GetFullPath(runtime);
        Task.Run(async () =>
        {
            var options = new NativeViewerOptions(Path.GetFullPath(executable), game ?? Directory.GetParent(runtime)!.FullName,
                Width: 960, Height: 540, ContentRoot: runtime, Hidden: true, CameraMode: NativeViewerCameraMode.Off);
            await using var viewer = await NativeViewerClient.StartAsync(options);
            var paths = definition == null ? new[] { "pedestrianway_brick", "pedestrianway_brick_lamps" }
                .Select(id => Path.Combine(runtime, "config/infrastructure/footpaths/native", id, id + ".ini")) : [definition];
            foreach (string source in paths)
            {
                string id = Path.GetFileNameWithoutExtension(source);
                await viewer.LoadRoadAsync(draft ?? source, "mid", sourceDefinition: source);
                await viewer.SetCameraModeAsync(NativeViewerCameraMode.FirstPersonEditor);
                await viewer.SetSeasonAsync(NativeViewerSeason.Winter);
                await viewer.SetTimeOfDayAsync(22);
                var before = await viewer.GetStateAsync();
                byte[] frame = await viewer.CaptureFootpathIconAsync(before.GetProperty("roadSceneRevision").GetInt64());
                byte[] icon = DefinitionIcon.FromFootpathFrame(frame, File.ReadAllText(draft ?? source), runtime);
                var after = await viewer.GetStateAsync();
                foreach (string key in new[] { "camera", "cameraMode", "season", "timeOfDay", "environment", "roadSceneRevision" })
                    Check(before.GetProperty(key).GetRawText() == after.GetProperty(key).GetRawText(), "Capture changed " + key);
                File.WriteAllBytes(Path.Combine(output, id + "-frame.png"), frame);
                File.WriteAllBytes(Path.Combine(output, id + "-icon.png"), icon);
                if (definition != null)
                    File.WriteAllText(Path.Combine(output, id + "-state.json"), before.GetRawText());
            }
        }).GetAwaiter().GetResult();
        Console.WriteLine("PASS: captured native footpath photos, prepared the icons, and restored the viewer state.");
        return 0;
    }

    // The runtime argument is a fixture copy. MainWindow uses its normal local settings and log.
    internal static int Run(string runtime, string output, string? decoratedDefinition = null)
    {
        SelfTests.SuppressSteamRefresh = true;
        SelfTests.SuppressRemoteFeeds = true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        Directory.CreateDirectory(output);
        if (decoratedDefinition != null) return CheckDecoratedSave(Path.GetFullPath(runtime), Path.GetFullPath(decoratedDefinition));
        var game = Directory.GetParent(Path.GetFullPath(runtime))!.FullName;
        var root = Path.Combine(runtime, "config/infrastructure");
        var source = InfrastructureDefinitions.Read(root, "footpaths").First(d => !d.Disabled && d.Original.Contains("$LIGHTS"));
        byte[] original = File.ReadAllBytes(source.Path);
        string sourceIcon = Path.Combine(Path.GetDirectoryName(source.Path)!, RoadText.Get(source.Original, "ICON")!);
        byte[] originalIcon = File.ReadAllBytes(sourceIcon);
        byte[] firstPhoto = CheckFrame(SKEncodedImageFormat.Png, SKColors.Red, runtime);
        byte[] secondPhoto = CheckFrame(SKEncodedImageFormat.Jpeg, SKColors.Blue, runtime);
        InjectorConfiguration.LoadOrCreate(runtime).SaveUiMode(LauncherMode.ContentCreator);
        var owner = new MainWindow(game, launcherOnly: true) { ReviewDefinitionExports = true, Width = 1280, Height = 900 };
        owner.Show();
        try
        {
            owner.Navigate("infra_edit_roads_footpaths");
            Named<ToggleButton>(owner, "CatalogueType_road").IsChecked = false;
            Named<TextBox>(owner, "InfrastructureSearch").Text = source.Name;
            Dispatcher.UIThread.RunJobs();
            Click(Named<Button>(owner, "CatalogueEdit"));
            VerifyEditor(false);
            Check(File.ReadAllBytes(source.Path).SequenceEqual(original), "Editing a footpath changed the catalogue definition before Save");
            Check(File.ReadAllBytes(sourceIcon).SequenceEqual(originalIcon), "Capturing or cancelling replaced the existing icon on disk");

            Click(Named<Button>(owner, "CatalogueCreateCard"));
            var chooser = Child<NewContentDialog>(owner);
            if (chooser.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => c.Name == "NewPropType") is {} family)
                family.SelectedItem = "Footpath";
            Click(Named<Button>(chooser, "NewContentBlank"));
            VerifyEditor(true);
            Console.WriteLine("PASS: footpath layout, fixed permissions, native photo staging, capture failure and cancellation, and parser-checked Save/reopen with the captured icon.");
            return 0;
        }
        finally { owner.Close(); Dispatcher.UIThread.RunJobs(); }

        void VerifyEditor(bool blank)
        {
            var editor = Child<Window>(owner, "FootpathDefinitionEditor");
            var tab = Named<TabControl>(editor, "RoadEditorTabs");
            var lane = Named<Border>(editor, "LaneCard0");
            var name = Named<TextBox>(editor, "DefinitionName");
            var page = Named<ScrollViewer>(editor, "RoadDefinitionScroll");
            var laneEditor = editor.GetVisualDescendants().OfType<RoadLayoutEditor>().Single();
            var layout = laneEditor.Model;
            Check(layout.Draft.Family == "footpaths" && layout.Draft.IsNew == blank && layout.Lanes.Count == 1, "Wrong draft or lane count");
            Check(blank || layout.Draft.Text == source.Original, "Opening the path modified the original draft");
            Check(tab.Items.Count == 2 && tab.SelectedIndex == 0 && lane.GetVisualAncestors().Contains(page)
                && name.GetVisualAncestors().Contains(page) && name.IsEffectivelyVisible, "Basic settings and single lane must share the initial page");
            Check(!editor.GetVisualDescendants().OfType<Button>().Any(b => Equals(b.Content, "Add lane") || b.Name is "AddLane" or "RemoveLane0" or "MoveLaneUp0" or "MoveLaneDown0"), "Footpath exposes a lane management action");
            Check(Named<TextBlock>(lane, "LaneType0").Text == "General" && Named<TextBlock>(lane, "LaneDirection0").Text == "Both", "Unexpected lane type or direction");
            var access = Named<StackPanel>(lane, "LaneAccessCrossing0");
            foreach (var id in new[] { "LanePedestrians0", "LaneServiceVehicles0" })
            {
                var icon = Named<Border>(access, id);
                Check(icon.IsEffectivelyVisible && icon.IsEffectivelyEnabled && !icon.Focusable
                    && !icon.GetVisualDescendants().OfType<Button>().Any(), "Missing or interactive fixed permission: " + id);
            }
            var width = Named<NumericUpDown>(lane, "LaneWidth0");
            decimal editedWidth = width.Value!.Value + .5m;
            width.Value = editedWidth;
            const string editedName = "Station footpath";
            name.Text = editedName;
            var driving = Named<TextBox>(page, "MAX_DRIVING_SPEED");
            var walking = Named<TextBox>(page, "MAX_WALKING_SPEED");
            Check(driving.IsEffectivelyVisible && walking.IsEffectivelyVisible, "Speed fields must be visible with the lane");
            driving.Text = "28";
            walking.Text = "95";
            Dispatcher.UIThread.RunJobs();
            Check(layout.Lanes[0].Width == (double)editedWidth && InfrastructureEdit.Value(layout.Draft.Text, "NAME_STR") == editedName, "The width or name edit did not reach the draft");
            Check(layout.Draft.Get("MAX_DRIVING_SPEED") == "28" && layout.Draft.Get("MAX_WALKING_SPEED") == "95", "The speed edits did not reach the draft");
            var generate = Named<Button>(editor, "GenerateFootpathIcon");
            if (!blank) CheckInterruptedCapture(laneEditor, generate, firstPhoto);
            int captures = 0;
            laneEditor.CaptureFootpathIcon = () => Task.FromResult(++captures == 1 ? firstPhoto : secondPhoto);
            Click(generate);
            Check(captures == 1 && layout.Draft.GeneratedLayoutIcon?.SequenceEqual(firstPhoto) == true, "Generate icon did not stage the supplied photo");
            Click(Named<Button>(lane, "LaneSurface0"));
            var picker = Child<RoadLaneSurfaceDialog>(editor);
            var surface = picker.GetVisualDescendants().OfType<Button>().First(b => b.Name?.StartsWith("LaneSurfacePreview_") == true
                && b.Name != "LaneSurfacePreview_" + layout.Lanes[0].Surface);
            Click(surface);
            Click(Named<Button>(picker, "ApplyLaneSurface"));
            Dispatcher.UIThread.RunJobs();
            Check(surface.Name == "LaneSurfacePreview_" + layout.Lanes[0].Surface, "Selected surface was not applied");
            Check(captures == 2 && layout.Draft.GeneratedLayoutIcon?.SequenceEqual(secondPhoto) == true, "Changing surface did not capture the updated footpath");
            Check(File.ReadAllBytes(sourceIcon).SequenceEqual(originalIcon) && (!blank || !Directory.Exists(layout.Draft.AssetFolder)), "Photo capture wrote to a definition before Save");
            var layoutError = Named<TextBlock>(editor, "RoadLayoutError");
            Check(!layoutError.IsEffectivelyVisible || string.IsNullOrWhiteSpace(layoutError.Text), "Lane edit failed: " + layoutError.Text);
            Check(RoadText.Get(layout.Draft.Text, "WIDTH") is string writtenWidth && RoadText.Numeric(writtenWidth) == (double)editedWidth
                && RoadText.Get(layout.Draft.Text, "SURFACE") == layout.Lanes[0].Surface, "The serialized lane differs from the controls");
            foreach (string token in new[] { "SUPPORTS", "CROSSING" })
            {
                string[] values = (RoadText.Get(layout.Draft.Text, token) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                Check(values.Length == 2 && values.Contains("PEDESTRIANS") && values.Contains("SERVICE_VEHICLES"), "Fixed permissions changed on " + token);
            }
            RoadEditorWindowTests.SelectTab(editor, 1);
            Check(!page.IsEffectivelyVisible && Named<Control>(editor, "CostModifier").IsEffectivelyVisible, "Construction tab failed to replace layout");
            RoadEditorWindowTests.SelectTab(editor, 0);
            Check(name.IsEffectivelyVisible && name.Text == editedName && Named<NumericUpDown>(editor, "LaneWidth0").Value == editedWidth, "Returning to layout lost edits");
            using var capture = new RenderTargetBitmap(new PixelSize(1280, 900), new Vector(96, 96));
            capture.Render(editor);
            capture.Save(Path.Combine(output, blank ? "new-footpath.png" : "existing-footpath.png"));
            var hedge = CheckBarrierPicker(editor, layout);
            if (!blank)
            {
                Click(Named<Button>(editor, "CancelRoadDefinition"));
                Check(!editor.IsVisible, "Cancel left the footpath editor open");
                return;
            }
            // The test opened a headless viewport. Exercise the production Save button and
            // parser on the new definition inside the caller's isolated fixture.
            var save = Named<Button>(editor, "SaveRoadDefinition");
            Wait(() => save.IsEffectivelyEnabled, () => "Save disabled: " + AutomationProperties.GetHelpText(save));
            owner.ReviewDefinitionExports = false;
            Click(save);
            Wait(() => !editor.IsVisible, () => "Save failed: " + Named<TextBlock>(editor, "DefinitionEditorError").Text);
            owner.ReviewDefinitionExports = true;
            var saved = InfrastructureDefinitions.Read(root, "footpaths").Single(d => d.Path == layout.Draft.Source.Path);
            Check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(saved.Path)!, "icon.png")).SequenceEqual(secondPhoto), "Save replaced the captured photo");
            var reopen = owner.EditInfrastructure(root, "footpaths", saved);
            var reopened = Child<Window>(owner, "FootpathDefinitionEditor");
            var reloadedLayout = reopened.GetVisualDescendants().OfType<RoadLayoutEditor>().Single().Model;
            Check(Named<TextBox>(reopened, "DefinitionName").Text == editedName && Named<NumericUpDown>(reopened, "LaneWidth0").Value == editedWidth
                && reloadedLayout.Lanes.Single().Surface == layout.Lanes[0].Surface && reloadedLayout.Draft.Get("MAX_DRIVING_SPEED") == "28"
                && reloadedLayout.Draft.Get("MAX_WALKING_SPEED") == "95", "Saved definition did not reopen with the edited settings");
            CheckBarrierPlacement(reloadedLayout, hedge);
            ChooseBarrier(reopened, hedge.Id, rightEdge: true);
            CheckBarrierPlacement(reloadedLayout, hedge, rightEdge: true);
            Named<NumericUpDown>(reopened, "LaneWidth0").Value = editedWidth + 1;
            CheckBarrierPlacement(reloadedLayout, hedge, rightEdge: true);
            ChooseBarrier(reopened, "none");
            CheckBarrierPlacement(reloadedLayout, null);
            Click(Named<Button>(reopened, "CancelRoadDefinition"));
            Check(reopen.IsCompleted && File.ReadAllBytes(source.Path).SequenceEqual(original), "Copying the new path back into the editor touched the original path");
            Check(File.ReadAllBytes(sourceIcon).SequenceEqual(originalIcon), "Saving a path with a barrier changed the original icon.");
            Console.WriteLine("PASS: applied, removed and saved a hedge on a General footpath with service access and reopened its placement. " + saved.Path);
        }
    }

    private static int CheckDecoratedSave(string runtime, string file)
    {
        string root = Path.Combine(runtime, "config/infrastructure");
        var original = InfrastructureDefinitions.Read(root, "footpaths").Single(d => Path.GetFullPath(d.Path) == file);
        string id = "test_path_" + Guid.NewGuid().ToString("N")[..8];
        string folder = Directory.CreateDirectory(Path.Combine(root, "footpaths/custom", id)).FullName;
        string path = Path.Combine(folder, id + ".ini");
        string initial = InfrastructureEdit.Set(original.Original, "INTERNAL_NAME", id);
        string[] Placements(string text) => Regex.Matches(text, @"(?ms)^[ \t]*\$(?<kind>LIGHTS|TREE|MESH)[ \t]*\r?\n.*?^[ \t]*\$\k<kind>_ADD\b[^\r\n]*")
            .Select(match => match.Value).ToArray();
        string[] expected = Placements(initial);
        Check(expected.Length == 5, "The decorated fixture needs one light, one tree and three pieces of furniture.");
        var catalogue = new RoadCatalogue(runtime, footpath: true);
        DefinitionDraft Open(string text)
        {
            var draft = new DefinitionDraft(root, "footpaths", original with { Path = path, Original = text });
            draft.Layout = new RoadLayoutDraft(draft, catalogue);
            return draft;
        }
        void CheckPlacements(string text)
        {
            Check(RoadText.Get(text, "SUPPORTS") == "PEDESTRIANS" && RoadText.Get(text, "CROSSING") == RoadLayoutDraft.FootpathAccess,
                "The preview or save changed the decorated footpath's travel or crossing permissions.");
            Check(Placements(text).SequenceEqual(expected), "The preview or save changed the authored placement blocks.");
        }
        try
        {
            foreach (string asset in Directory.GetFiles(Path.GetDirectoryName(file)!).Where(p => !p.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)))
                File.Copy(asset, Path.Combine(folder, Path.GetFileName(asset)));
            File.WriteAllText(path, initial);
            var draft = Open(initial);
            var layout = draft.Layout!;
            var lane = layout.Lanes.Single();
            using (var editor = new RoadLayoutEditor(layout, () => { }, () => { }, (_, _) => Task.FromResult<string?>(null), externalPreview: true))
            {
                var permissions = Named<StackPanel>(editor, "LaneAccessCrossing0");
                var service = Named<Border>(permissions, "LaneServiceVehicles0");
                Check(AutomationProperties.GetName(service) == "Service vehicles can cross this footpath." &&
                    permissions.Children.OfType<TextBlock>().Any(t => t.Text == "Crossing only"), "The service badge implies travel along a decorated footpath.");
            }
            CheckPlacements(draft.PreviewText());
            CheckDecoratedBarrier(layout);
            CheckPlacements(draft.PreviewText());
            double width = lane.Width + 0.5;
            string surface = catalogue.Surfaces.First(s => s.InternalName == "gravel_lane").Id;
            Check(surface != lane.Surface, "Expected an asphalt footpath for the gravel surface edit.");
            layout.SetLaneWidth(lane, width);
            layout.ReplaceFootpathSurface(lane, surface);
            draft.GeneratedLayoutIcon = CheckFrame(SKEncodedImageFormat.Png, SKColors.Blue, runtime, draft.PreviewText());
            CheckPlacements(draft.PreviewText());
            DefinitionSave.ProjectCostsAsync(draft, "mid").GetAwaiter().GetResult();
            DefinitionSave.Prepare(draft).Commit();
            var reopened = Open(File.ReadAllText(path));
            CheckPlacements(reopened.PreviewText());
            var savedLane = reopened.Layout!.Lanes.Single();
            Check(savedLane.Width == width && savedLane.Surface == surface, "Reopening lost the edited width or surface.");
            Check(File.ReadAllBytes(Path.Combine(folder, "icon.png")).SequenceEqual(draft.GeneratedLayoutIcon), "Reopening lost the captured icon.");
            // Prove that the real parser still enforces its tree/furniture access rule.
            var invalid = Open(InfrastructureEdit.Set(reopened.Text, "SUPPORTS", RoadLayoutDraft.FootpathAccess));
            try { DefinitionSave.ProjectCostsAsync(invalid, "mid").GetAwaiter().GetResult(); }
            catch (IOException e) when (e.Message.Contains("$MESH and $TREE are not allowed on vehicle lanes", StringComparison.Ordinal))
            {
                Console.WriteLine("PASS: decorated footpath preview, width/surface/icon Save, all five placements on reopen, and native rejection of invalid service access.");
                return 0;
            }
            throw new IOException("The parser unexpectedly accepted service vehicle travel on a decorated footpath.");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void CheckInterruptedCapture(RoadLayoutEditor laneEditor, Button generate, byte[] latePhoto)
    {
        var draft = laneEditor.Model.Draft;
        laneEditor.CaptureFootpathIcon = () => Task.FromException<byte[]>(new IOException("Capture fixture unavailable"));
        Click(generate);
        Check(draft.BareIcon == null && draft.GeneratedLayoutIcon == null, "Failed capture generated fallback artwork");

        var pending = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        laneEditor.CaptureFootpathIcon = () => pending.Task;
        Task capture = laneEditor.GenerateIconAsync();
        Check(laneEditor.IconCapturePending && !capture.IsCompleted, "Capture finished before a frame arrived");
        byte[] imported = DefinitionIcon.Prepare(draft.LoadBare());
        laneEditor.ImportFootpathIconAsync(() => Task.FromResult<byte[]?>(imported)).GetAwaiter().GetResult();
        pending.SetResult(latePhoto);
        Wait(() => capture.IsCompleted, () => "Obsolete photo request did not finish");
        capture.GetAwaiter().GetResult();
        Check(draft.GeneratedLayoutIcon == null && ReferenceEquals(draft.BareIcon, imported), "Late photo replaced a manually selected icon");
    }

    private static byte[] CheckFrame(SKEncodedImageFormat inputFormat, SKColor left, string runtime, string definition = "")
    {
        using var frame = new SKBitmap(512, 512);
        using (var canvas = new SKCanvas(frame))
        using (var paint = new SKPaint { Color = SKColors.Lime })
        {
            canvas.Clear(left);
            canvas.DrawRect(256, 0, 256, 512, paint);
        }
        using var image = SKImage.FromBitmap(frame);
        using var encoded = image.Encode(inputFormat, 94);
        byte[] pixels = encoded.ToArray();
        byte[] png = DefinitionIcon.FromFootpathFrame(pixels, definition, runtime);
        using var data = SKData.CreateCopy(png);
        using var codec = SKCodec.Create(data);
        Check(codec.EncodedFormat == SKEncodedImageFormat.Png && codec.Info.Width == 96 && codec.Info.Height == 96, "Incorrect footpath icon format or dimensions");
        using var icon = SKBitmap.Decode(png);
        for (int y = 0; y < icon.Height; y++)
        for (int x = 0; x < icon.Width; x++)
            if (x < 8 || x >= 88 || y < 8 || y >= 88) Check(icon.GetPixel(x, y).Alpha == 0, "Icon extends past the native transparent margin");
        Check(icon.GetPixel(8, 48).Alpha > 0 && icon.GetPixel(87, 48).Alpha > 0
            && icon.GetPixel(48, 8).Alpha > 0 && icon.GetPixel(48, 87).Alpha > 0, "Frame lost the native footprint");
        var sample = icon.GetPixel(32, 48);
        Check(Math.Abs(sample.Red - left.Red) < 15 && Math.Abs(sample.Blue - left.Blue) < 15
            && sample.Green < 15 && icon.GetPixel(64, 48).Green > 240, "Resizing lost the source photograph or reversed its orientation");
        // The decorated fixture contains real tree blocks. Comments and tree-hole
        // references alone must produce the same image as an undecorated path.
        using var plain = SKBitmap.Decode(DefinitionIcon.FromFootpathFrame(pixels, "# $TREE\n$TREE_HOLE_MODEL surround", runtime));
        int differences = 0;
        for (int y = 0; y < icon.Height; y++)
        for (int x = 0; x < icon.Width; x++)
        {
            if (plain.GetPixel(x, y) == icon.GetPixel(x, y)) continue;
            Check(x >= 64 && x < 84 && y >= 64 && y < 84, "Tree badge extends outside its corner");
            differences++;
        }
        Check(definition.Length == 0 ? differences == 0 : differences > 30, "Unexpected tree badge on the footpath photo");
        return png;
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static T Child<T>(Window owner, string? name = null) where T : Window
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        do
        {
            Dispatcher.UIThread.RunJobs();
            if (owner.OwnedWindows.OfType<T>().FirstOrDefault(w => name == null || w.Name == name) is {} child)
            {
                child.UpdateLayout();
                return child;
            }
            Thread.Sleep(10);
        } while (DateTime.UtcNow < deadline);
        throw new IOException("Missing window: " + (name ?? typeof(T).Name));
    }

    private static void Click(Button button)
    {
        Check(button.IsEffectivelyEnabled, "Disabled button: " + button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new IOException(message);
    }

    private static void Wait(Func<bool> ready, Func<string> failure)
    {
        var deadline = DateTime.UtcNow.AddSeconds(50);
        while (!ready() && DateTime.UtcNow < deadline) { Thread.Sleep(20); Dispatcher.UIThread.RunJobs(); }
        if (!ready()) throw new IOException(failure());
    }
}
