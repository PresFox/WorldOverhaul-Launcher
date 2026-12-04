using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Security.Cryptography;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class RoadEditorWindowTests
{
    internal static IEnumerable<Window> OwnedWindows(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray())
        {
            yield return child;
            foreach (var descendant in OwnedWindows(child)) yield return descendant;
        }
    }

    internal static Window EditorHost(Window owner) => OwnedWindows(owner)
        .FirstOrDefault(w => w.Name is "RoadDefinitionEditor" or "RoadBridgeDefinitionEditor" or "FootpathDefinitionEditor") ?? owner;

    // Caller supplies the isolated game fixture used by CurrentEditorOpenTests.
    // Review exports may be created in it; no installation data is touched.
    internal static int Run(string runtime, string output)
    {
        Directory.CreateDirectory(output);
        SelfTests.SuppressSteamRefresh = true;
        SelfTests.SuppressRemoteFeeds = true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        RoadLayoutTests.RunLaneWidthTests(output);
        RoadLayoutTests.RunCrossingSettingTests(output);
        string root = Path.Combine(runtime, "config/infrastructure");
        var source = InfrastructureDefinitions.Read(root, "roads").First(d => InfrastructureDefinitions.Directives(d.Original).Any(t => t.Key == "$PHASE"));
        string original = File.ReadAllText(source.Path);
        var owner = new MainWindow(Directory.GetParent(runtime)!.FullName) { ReviewDefinitionExports = true, Width = 1280, Height = 900 };
        var passed = new List<string>();
        owner.Show(); Pump(); owner.Position = new PixelPoint(80, 50); Pump();
        try
        {
            (Window Editor, DefinitionDraft Draft, Task<bool> Completion) Open()
            {
                var draft = new DefinitionDraft(root, "roads", source);
                var completion = owner.EditInfrastructure(root, "roads", source, draft);
                Pump();
                var editor = OwnedWindows(owner).Single(w => w.Name == "RoadDefinitionEditor");
                Check(!completion.IsCompleted && editor.IsVisible, "Editor did not open as a separate modal window");
                Check(owner.OwnedWindows.Contains(editor), "Launcher does not own the editor window");
                Check(Math.Abs(editor.Width - owner.Width) < .01 && Math.Abs(editor.Height - owner.Height) < .01,
                    "Editor does not match the launcher size");
                Check(editor.Position == owner.Position, "Editor does not occupy the launcher position");
                Check(!editor.GetVisualDescendants().OfType<Control>().Any(c => c.Name is "SidebarLogo" or "PreparationFooter"),
                    "Editor includes the launcher navigation or Play footer");
                Check(editor.GetVisualDescendants().OfType<RoadLayoutEditor>().Count() == 1, "Road layout controls are missing");
                Check(editor.GetVisualDescendants().OfType<Control>().Count(c => c.Name == "RoadNativePreview") == 1, "Native road preview container is missing");
                Check(!editor.GetVisualDescendants().OfType<Button>().Any(button => button.Content?.ToString() == "Cancel"), "Road editor still includes a Cancel button");
                CheckDefaultTabs(editor);
                Check(!draft.Dirty && draft.Text == original, "Opening changed the definition");
                return (editor, draft, completion);
            }

            var clean = Open();
            CheckPersistentTabs(clean.Editor, clean.Draft);
            passed.Add("Direct tabs and Previous/Next navigation preserve controls, draft, scroll offsets and preview attachment; navigation boundaries disable correctly; Save and preview stay fixed");
            foreach (var capture in new[] { (0, "road-editor-window.png"), (1, "road-editor-settings.png"), (2, "road-editor-construction.png") })
            {
                SelectTab(clean.Editor, capture.Item1);
                using var image = new RenderTargetBitmap(new PixelSize(1280, 900), new Vector(96, 96));
                image.Render(clean.Editor); image.Save(Path.Combine(output, capture.Item2));
            }
            SelectTab(clean.Editor, 2);
            Named<Button>(clean.Editor, "AddPhaseResource0").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var picker = clean.Editor.OwnedWindows.Single(w => w.Name == "ConstructionResourcePicker");
            Check(!owner.OwnedWindows.Contains(picker), "Construction picker belongs to launcher instead of road editor");
            Click(picker, "Cancel");
            Check(!clean.Draft.Dirty && clean.Editor.IsVisible, "Cancelling resource picker modified or closed the road editor");
            clean.Editor.Close(); Pump();
            Wait(() => clean.Completion.IsCompleted, "Clean title-bar Close did not complete");
            Check(!clean.Completion.Result && !OwnedWindows(owner).Any(), "Clean title-bar Close left a window open or saved");
            passed.Add("Separate full-launcher-size window with native preview container and no Cancel; nested resource picker; clean title-bar Close; source unchanged");

            // The Settings image must come from the current draft, including for
            // an existing road that has never had its generated previews saved.
            // This runtime is the caller's isolated fixture, not an installation.
            var hiddenPreviews = new Dictionary<string, string>();
            try
            {
                foreach (string name in RoadLayoutRenderer.TopPreviewFiles)
                {
                    string path = Path.Combine(Path.GetDirectoryName(source.Path)!, name);
                    if (!File.Exists(path)) continue;
                    string hidden = path + ".window-test-" + Guid.NewGuid().ToString("N");
                    File.Move(path, hidden); hiddenPreviews.Add(path, hidden);
                }
                var topPreview = Open();
                CheckTopPreviewSettings(topPreview.Editor, topPreview.Draft, output);
                topPreview.Editor.Close(); Pump();
                Click(topPreview.Editor.OwnedWindows.Single(w => w.Title == "Unsaved changes"), "Discard changes");
                Wait(() => topPreview.Completion.IsCompleted, "Top-preview fixture discard did not finish");
                Check(!topPreview.Completion.Result && File.ReadAllText(source.Path) == original,
                    "Top-preview display saved its draft or changed the source definition");
                passed.Add("Settings generates its top preview without saved PNGs; newest lane edits and local Old/Mid/Late choice select the correct pixels; uniform scaling, draft and source preservation; rendered Settings capture");
            }
            finally
            {
                foreach (var pair in hiddenPreviews) File.Move(pair.Value, pair.Key);
            }

            var compact = Open();
            CheckCompactLanes(compact.Editor, compact.Draft, output);
            compact.Editor.Close(); Pump();
            Click(compact.Editor.OwnedWindows.Single(w => w.Title == "Unsaved changes"), "Discard changes");
            Wait(() => compact.Completion.IsCompleted, "Compact layout discard did not finish");
            Check(!compact.Completion.Result, "Compact layout checks saved their fixture changes");
            passed.Add("Aligned compact lane table fits at 1280 and scrolls horizontally at 900; five accessible lane-content buttons follow Surface with width/access and tram/trolley restrictions; access icons lock widths and preserve tram-only and trolley rules; pedestrian arrows stay selected, blue and disabled; type changes cancel safely and preserve unknown data; reorder and direction retain definition order; preview selection preserves uniform lane-row appearance and draft data");

            var dirty = Open();
            SelectTab(dirty.Editor, 1);
            Named<TextBox>(dirty.Editor, "DefinitionName").Text = source.Name + " window edit"; Pump();
            Check(dirty.Draft.Dirty, "Name control did not update the draft");
            CheckPersistentTabs(dirty.Editor, dirty.Draft);
            SelectTab(dirty.Editor, 1);
            Check(Named<TextBox>(dirty.Editor, "DefinitionName").Text == source.Name + " window edit", "Tab navigation lost the name edit");
            dirty.Editor.Close(); Pump();
            var confirmation = dirty.Editor.OwnedWindows.Single(w => w.Title == "Unsaved changes");
            Check(!dirty.Completion.IsCompleted && dirty.Editor.IsVisible, "Dirty title-bar Close discarded changes without confirmation");
            Click(confirmation, "Keep editing");
            Check(dirty.Editor.IsVisible && !dirty.Completion.IsCompleted && dirty.Draft.Dirty, "Keep editing lost the draft");
            dirty.Editor.Close(); Pump();
            Click(dirty.Editor.OwnedWindows.Single(w => w.Title == "Unsaved changes"), "Discard changes");
            Wait(() => dirty.Completion.IsCompleted, "Confirmed discard did not finish");
            Check(!dirty.Completion.Result, "Discard reported a save");
            passed.Add("Dirty title-bar Close prompts in editor; Keep editing and Discard");

            var invalid = Open();
            SelectTab(invalid.Editor, 1);
            Named<TextBox>(invalid.Editor, "DefinitionName").Text = ""; Pump();
            SelectTab(invalid.Editor, 0);
            Click(invalid.Editor, "Save");
            Check(!invalid.Completion.IsCompleted && invalid.Editor.IsVisible && !string.IsNullOrEmpty(Named<TextBlock>(invalid.Editor, "DefinitionEditorError").Text),
                "Invalid Save did not remain in the editor with an error");
            invalid.Editor.Close(); Pump();
            Check(!invalid.Completion.IsCompleted, "Invalid input was silently closed");
            Click(invalid.Editor.OwnedWindows.Single(w => w.Title == "Unsaved changes"), "Discard changes");
            Wait(() => invalid.Completion.IsCompleted, "Invalid input discard did not finish");
            passed.Add("Invalid input requires discard confirmation");

            var saved = Open();
            string newName = source.Name + " window review";
            SelectTab(saved.Editor, 1);
            Named<TextBox>(saved.Editor, "DefinitionName").Text = newName; Pump();
            SelectTab(saved.Editor, 2);
            Click(saved.Editor, "Save");
            Wait(() => saved.Completion.IsCompleted, "Save did not finish: " + Named<TextBlock>(saved.Editor, "DefinitionEditorError").Text);
            Check(saved.Completion.Result && !OwnedWindows(owner).Any(), "Successful Save did not close the editor");
            string review = Path.Combine(Path.GetDirectoryName(source.Path)!, Path.GetFileNameWithoutExtension(source.Path) + "_injector.bak");
            Check(File.Exists(review) && InfrastructureEdit.Value(File.ReadAllText(review), "NAME_STR") == newName, "Save handler lost review changes");
            var reopened = Open(); reopened.Editor.Close(); Pump();
            Wait(() => reopened.Completion.IsCompleted, "Reopened editor did not close");
            passed.Add("Save through controls closes modal; next editor opens cleanly");
            Check(File.ReadAllText(source.Path) == original, "Window lifecycle or review export changed source definition");
            File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { passed, sourcePreserved = true }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("PASS: road editor separate window sizing/position, compact lane cards, lane ordering/directions/selection, persistent tabs and preview attachment, global Save, no Cancel button, clean and dirty Close, invalid-field protection, review Save/reopen and rendered evidence.");
            return 0;
        }
        finally
        {
            // Do not leave a failed test's dirty modal blocking fixture cleanup.
            foreach (var dialog in OwnedWindows(owner).Reverse().ToArray())
            {
                var discard = dialog.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content?.ToString() == "Discard changes");
                if (discard != null) { discard.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
            }
            owner.Close(); Pump();
        }
    }

    internal static void SelectTab(Window window, int index)
    {
        Named<TabControl>(window, "RoadEditorTabs").SelectedIndex = index;
        Pump(); window.UpdateLayout(); Pump();
    }

    internal static void CheckDefaultTabs(Window window)
    {
        var tabs = Named<TabControl>(window, "RoadEditorTabs");
        Check(tabs.SelectedIndex == 0 && tabs.Items.OfType<TabItem>().Select(tab => tab.Header?.ToString()).SequenceEqual(new[] { "Road layout", "Settings", "Construction costs" }),
            "Road layout is not the default of the three expected tabs");
        CheckNavigationButtons(window, 0);
        var layout = Named<ScrollViewer>(window, "RoadDefinitionScroll");
        var settings = Named<ScrollViewer>(window, "RoadSettingsScroll");
        var construction = Named<ScrollViewer>(window, "RoadConstructionScroll");
        Check(layout.IsEffectivelyVisible && !settings.IsEffectivelyVisible && !construction.IsEffectivelyVisible, "Initial tab visibility is incorrect");
        Check(Named<Control>(window, "LaneControls").GetVisualAncestors().Contains(layout), "Lane controls are outside Road layout");
        // Hidden ScrollViewer templates materialize their visual children on first use.
        SelectTab(window, 1);
        foreach (string name in new[] { "DefinitionName", "GenerateRoadIcon", "RainSensitive", "NoMarkings", "RoadTopPreviewSettings" })
            Check(Named<Control>(window, name).GetVisualAncestors().Contains(settings), name + " is outside Settings");
        var layoutEditor = window.GetVisualDescendants().OfType<RoadLayoutEditor>().Single();
        Check(!window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "PedestrianCrossings"),
            "Compact editor retains a duplicate global crossing control");
        var pedestrianCrossings = window.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Name?.StartsWith("LaneCanCross", StringComparison.Ordinal) == true).ToArray();
        Check(pedestrianCrossings.Length == (layoutEditor.Model.CanEditPedestrianCrossings ? layoutEditor.Model.Lanes.Count : 0),
            "Crossing icons do not appear on every applicable lane");
        foreach (var crossing in pedestrianCrossings)
            Check(crossing.GetVisualAncestors().Contains(layout) && crossing.IsChecked == layoutEditor.Model.EffectivePedestrianCrossings &&
                crossing.IsEnabled == layoutEditor.Model.CanEditPedestrianCrossings,
                "Crossing icon is outside Road layout or differs from its shared setting");
        SelectTab(window, 2);
        Check(Named<Slider>(window, "CostModifier").GetVisualAncestors().Contains(construction), "Construction controls are outside Construction costs");
        SelectTab(window, 0);
    }

    private static void CheckTopPreviewSettings(Window window, DefinitionDraft draft, string output)
    {
        var panel = Named<RoadTopPreviewPanel>(window, "RoadTopPreviewSettings");
        var image = Named<Image>(window, "RoadTopPreviewImage");
        var era = Named<ComboBox>(window, "RoadTopPreviewEra");
        var status = Named<TextBlock>(window, "RoadTopPreviewStatus");
        var layoutEditor = window.GetVisualDescendants().OfType<RoadLayoutEditor>().Single();
        var layout = layoutEditor.Model;
        string original = File.ReadAllText(draft.Source.Path);

        void Flush()
        {
            var pending = panel.FlushAsync();
            Wait(() => pending.IsCompleted, "Settings top-preview generation did not finish: " + status.Text);
            pending.GetAwaiter().GetResult();
            Pump(); window.UpdateLayout(); Pump();
            Check(image.Source is Bitmap, "Settings did not generate a bitmap: " + status.Text);
        }
        void NoSave()
        {
            Check(File.ReadAllText(draft.Source.Path) == original, "Displaying the top preview saved the definition");
            foreach (string name in RoadLayoutRenderer.TopPreviewFiles)
                Check(!File.Exists(Path.Combine(draft.AssetFolder, name)), "Displaying the top preview wrote " + name);
        }
        string DraftState() => JsonSerializer.Serialize(new {
            draft.Text, draft.Dirty, layout.Changed, layout.Catalogue.ViewingEra,
            BareIcon = draft.BareIcon == null ? null : Convert.ToHexString(SHA256.HashData(draft.BareIcon)),
            GeneratedIcon = draft.GeneratedLayoutIcon == null ? null : Convert.ToHexString(SHA256.HashData(draft.GeneratedLayoutIcon)),
            Assets = draft.LayoutAssets.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, Hash = Convert.ToHexString(SHA256.HashData(pair.Value)) }),
            Materials = draft.MaterialOriginals.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, Hash = Convert.ToHexString(SHA256.HashData(pair.Value)) }),
            Models = draft.BridgeModels.OrderBy(pair => pair.Key).Select(pair => new { pair.Key, Hash = Convert.ToHexString(SHA256.HashData(pair.Value)) })
        });
        static string PngPixels(byte[] png)
        {
            using var bitmap = SKBitmap.Decode(png) ?? throw new IOException("Could not decode top-preview test bitmap");
            return bitmap.Width + "x" + bitmap.Height + ":" + Convert.ToHexString(SHA256.HashData(bitmap.Bytes));
        }
        string DisplayedPixels()
        {
            Check(image.Source is Bitmap, "Settings top-preview image is empty");
            using var buffer = new MemoryStream();
            ((Bitmap)image.Source!).Save(buffer);
            return PngPixels(buffer.ToArray());
        }

        string before = DraftState();
        Check(era.Items.Cast<object>().Select(item => item.ToString()).SequenceEqual(new[] { "Old", "Mid", "Late" }) && era.SelectedIndex == 1,
            "Settings top preview does not initially offer Old, Mid and Late with Mid selected");
        SelectTab(window, 1); Flush();
        var expected = RoadLayoutRenderer.ExportTopPreviews(draft, draft.Text);
        Check(DisplayedPixels() == PngPixels(expected["preview_top.png"]), "Initial Settings image is not generated from the current Mid draft");
        Check(DraftState() == before, "Generating the Settings top preview changed the draft or viewing era");
        Check(image.Stretch == Stretch.Uniform && image.IsEffectivelyVisible,
            "Settings top preview is hidden or stretches its lane proportions");
        NoSave();

        // Exercise the actual lane-width callback. A road with only locked
        // vehicle lanes gets one private pedestrian lane for this edit test.
        int laneIndex = layout.Lanes.FindIndex(lane => !lane.VehicleLane);
        if (laneIndex < 0)
        {
            laneIndex = layout.Lanes.Count;
            layout.Lanes.Add(new RoadLane { Width = 1, Pedestrians = true, Direction = "BOTH", Surface = layout.Lanes[0].Surface });
            layout.Apply(); layoutEditor.ViewEra(layout.Catalogue.ViewingEra); Pump();
        }
        SelectTab(window, 0);
        var width = Named<NumericUpDown>(window, "LaneWidth" + laneIndex);
        Check(width.IsEnabled, "Top-preview refresh fixture has no editable lane width");
        decimal initialWidth = width.Value!.Value;
        width.Value = initialWidth + 1m;
        SelectTab(window, 1);
        var superseded = panel.FlushAsync();
        // Leave the first render in flight, then change the draft again. Its
        // delayed completion must not replace the newest image or era choice.
        SelectTab(window, 0);
        Named<NumericUpDown>(window, "LaneWidth" + laneIndex).Value = initialWidth + 2m;
        era.SelectedIndex = 2;
        string latestState = DraftState();
        SelectTab(window, 1); Flush();
        Wait(() => superseded.IsCompleted, "Superseded Settings preview did not drain");
        superseded.GetAwaiter().GetResult(); Pump();
        expected = RoadLayoutRenderer.ExportTopPreviews(draft, draft.Text);
        Check(DisplayedPixels() == PngPixels(expected["preview_top_late.png"]), "A stale lane render replaced the latest draft or Late era image");
        Check(DraftState() == latestState && draft.Dirty, "Preview refresh changed the edited draft or cleared its dirty state");

        foreach (var selection in new[] { (0, "preview_top_old.png"), (1, "preview_top.png"), (2, "preview_top_late.png") })
        {
            era.SelectedIndex = selection.Item1; Pump(); Flush();
            Check(DisplayedPixels() == PngPixels(expected[selection.Item2]), "Settings era choice displayed the wrong top preview: " + selection.Item2);
            Check(DraftState() == latestState, "Local Settings era choice changed the road draft, staged assets or catalogue viewing era");
        }
        era.SelectedIndex = 1; Pump(); Flush(); NoSave();
        panel.BringIntoView(); Pump(); window.UpdateLayout(); Pump();
        var position = image.TranslatePoint(default, window);
        Check(position is { } point && image.Bounds.Width > 0 && image.Bounds.Height > 0 &&
            point.Y < Named<Control>(window, "RoadNativePreview").TranslatePoint(default, window)!.Value.Y,
            "Generated image is not visible in the Settings area above the native viewport");
        using (var capture = new RenderTargetBitmap(new PixelSize(1280, 900), new Vector(96, 96)))
        {
            capture.Render(window); capture.Save(Path.Combine(output, "road-editor-settings-top-preview.png"));
        }
        ((Bitmap)image.Source!).Save(Path.Combine(output, "road-editor-settings-top-preview-image.png"));
    }

    private static void CheckCompactLanes(Window window, DefinitionDraft draft, string output)
    {
        var editor = window.GetVisualDescendants().OfType<RoadLayoutEditor>().Single();
        var model = editor.Model;
        string surface = model.Catalogue.Surfaces.First().Id;
        // Use asymmetric widths and both travel directions without changing the fixture on disk.
        model.Lanes.Clear();
        model.Lanes.AddRange(new RoadLane[] {
            new() { Width = 1.8, Pedestrians = true, Direction = "BOTH", Surface = surface },
            new() { Width = 4.6, Vehicles = true, Direction = "A_TO_B", Surface = surface },
            new() { Width = 4.6, Vehicles = true, Direction = "B_TO_A", Surface = surface },
            new() { Width = 1, Pedestrians = true, Direction = "BOTH", Surface = surface }
        });
        model.Lights.Clear();
        model.Outside = model.LaneLines = "none";
        model.Apply();
        editor.ViewEra("mid");
        SelectTab(window, 0);
        var preview = Named<Control>(window, "RoadNativePreview");
        var previewParent = preview.Parent;
        var pane = Named<ScrollViewer>(window, "RoadDefinitionScroll");
        var originalLanes = model.Lanes.ToArray();
        var originalOrder = LaneOrder(originalLanes);
        var laneBorder = ((ISolidColorBrush)Named<Border>(window, "LaneCard0").BorderBrush!).Color;
        var laneBackground = ((ISolidColorBrush)Named<Border>(window, "LaneCard0").Background!).Color;

        void UniformLaneRows()
        {
            for (int i = 0; i < model.Lanes.Count; i++)
            {
                var card = Named<Border>(window, "LaneCard" + i);
                Check(((ISolidColorBrush)card.BorderBrush!).Color == laneBorder && ((ISolidColorBrush)card.Background!).Color == laneBackground,
                    "Lane row appearance changed with selection or reordering: " + i);
            }
        }
        void RetainedPreview()
        {
            Check(ReferenceEquals(preview, Named<Control>(window, "RoadNativePreview")) && ReferenceEquals(previewParent, preview.Parent), "Lane edits replaced or reparented the native preview");
            Check(preview.IsEffectivelyVisible && preview.Bounds.Width > 0 && preview.Bounds.Height >= 180, "Compact lanes lost the visible preview area");
            var position = preview.TranslatePoint(default, window);
            Check(position is { } point && point.Y >= 0 && point.Y + preview.Bounds.Height <= window.Bounds.Height + 1, "Compact lanes push the native preview outside the window");
        }
        void Press(string name)
        {
            // Changes rebuild lane rows, so look up each control after the previous click.
            Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(); window.UpdateLayout(); Pump();
            Check(model.ValidationError == null, "Lane control failed to apply: " + model.ValidationError);
            RetainedPreview();
            UniformLaneRows();
        }
        void SerializedOrder((double Width, string Direction, bool Vehicles, bool Pedestrians)[] expected)
        {
            var serialized = new DefinitionDraft(draft.Root, draft.Family, draft.Source) { Text = draft.Text };
            var parsed = new RoadLayoutDraft(serialized, model.Catalogue);
            Check(LaneOrder(parsed.Lanes).SequenceEqual(expected), "Serialized lane order differs from the editor model");
        }
        void Capture(string name)
        {
            using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
            image.Render(window); image.Save(Path.Combine(output, name));
        }
        void AlignedColumns()
        {
            var header = Named<Grid>(window, "LaneTableHeader");
            int crossingColumns = model.CanEditPedestrianCrossings ? 1 : 0;
            Check(header.ColumnDefinitions.Count == 8 + crossingColumns, "Lane table has an incorrect number of shared columns");
            var headings = header.Children.OfType<TextBlock>().OrderBy(Grid.GetColumn).Select(label => label.Text).ToArray();
            string[] expectedHeadings = model.CanEditPedestrianCrossings
                ? ["#", "Type", "Access", "Width (m)", "Direction", "Can cross", "Surface", "Content", "Actions"]
                : ["#", "Type", "Access", "Width (m)", "Direction", "Surface", "Content", "Actions"];
            Check(headings.SequenceEqual(expectedHeadings), "Lane table headers do not retain the compact order and shared Can cross section");
            var origin = header.TranslatePoint(default, window);
            Check(origin != null, "Lane table header is detached");
            for (int i = 0; i < model.Lanes.Count; i++)
            {
                var row = Named<Grid>(window, "LaneTableRow" + i);
                var position = row.TranslatePoint(default, window);
                Check(position != null && Math.Abs(position.Value.X - origin!.Value.X) < 1,
                    "Lane row does not start at the shared header: " + i);
                Check(row.ColumnDefinitions.Count == header.ColumnDefinitions.Count, "Lane row has a different column count: " + i);
                for (int column = 0; column < header.ColumnDefinitions.Count; column++)
                    Check(Math.Abs(row.ColumnDefinitions[column].ActualWidth - header.ColumnDefinitions[column].ActualWidth) < 1,
                        $"Lane {i + 1}, column {column + 1} is not aligned with the shared header");
                var surfaceControl = Named<ComboBox>(window, "LaneSurface" + i);
                Check(surfaceControl.Bounds.Width >= 100 && surfaceControl.Bounds.Width <= 180.5, "Surface control is clipped or no longer compact at window width " + window.Width);
                // Avalonia's ActualWidth includes the following column gap.
                Check(row.ColumnDefinitions[2].ActualWidth-row.ColumnSpacing <= 108.5, "Access column does not use the compact icon width");
                Check(Grid.GetColumn(Named<NumericUpDown>(window, "LaneWidth" + i)) == 3 && Grid.GetColumn(surfaceControl) == 5 + crossingColumns,
                    "Lane Width or Surface is in the wrong column");
                var direction = window.GetVisualDescendants().OfType<Grid>().FirstOrDefault(control => control.Name == "LaneDirection" + i);
                if (direction != null) Check(Grid.GetColumn(direction) == 4, "Direction is not immediately after Width");
                var content = Named<Panel>(window, "LaneContent" + i);
                Check(Grid.GetColumn(content) == 6 + crossingColumns, "Lane content buttons are not immediately after Surface");
                string[] names = { "LaneBarriers", "LaneStreetFurniture", "LaneLights", "LaneTrees", "LanePoles" };
                Check(content.Children.OfType<Button>().Select(button => button.Name).SequenceEqual(names.Select(name => name + i)),
                    "Lane content buttons are missing or not ordered Barriers, Street furniture, Lights, Trees, Poles");
                Check(Named<Button>(window, "LanePoles" + i).IsEnabled == (model.Lanes[i].Special is "tram" or "trolley"),
                    "Poles are enabled on a lane without tram/trolley support, or disabled on a supported lane");
                foreach (var button in content.Children.OfType<Button>())
                {
                    Check(button.IsEffectivelyVisible && button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(shape => shape.IsEffectivelyVisible), "Lane content button is missing its visible icon: " + button.Name);
                    Check(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)) && !string.IsNullOrWhiteSpace(ToolTip.GetTip(button)?.ToString()),
                        "Lane content icon is missing its accessible name or tooltip: " + button.Name);
                    Check(ToolTip.GetShowOnDisabled(button), "A disabled lane content button cannot show its tooltip: " + button.Name);
                    Check(Named<Control>(window, button.Name + "DisabledBadge").IsVisible == !button.IsEnabled,
                        "Lane content button has an incorrect disabled badge: " + button.Name);
                }
                var contentPosition = content.TranslatePoint(default, window);
                var surfacePosition = surfaceControl.TranslatePoint(default, window);
                var actions = row.Children.Single(control => Grid.GetColumn(control) == 7 + crossingColumns);
                var actionsPosition = actions.TranslatePoint(default, window);
                Check(contentPosition != null && surfacePosition != null && actionsPosition != null &&
                    contentPosition.Value.X >= surfacePosition.Value.X + surfaceControl.Bounds.Width &&
                    contentPosition.Value.X + content.Bounds.Width <= actionsPosition.Value.X &&
                    actionsPosition.Value.X + actions.Bounds.Width <= position!.Value.X + row.Bounds.Width + 1,
                    "Lane content buttons overlap Surface/Actions or push actions beyond the table");
            }
        }
        void ContentAvailability(string name, bool enabled, string? reason = null)
        {
            var button = Named<Button>(window, name);
            Check(button.IsEnabled == enabled, "Incorrect lane content availability: " + name);
            Check(ToolTip.GetShowOnDisabled(button), "Disabled lane content cannot expose its explanation: " + name);
            string tip = ToolTip.GetTip(button)?.ToString() ?? "";
            Check(AutomationProperties.GetHelpText(button) == tip, "Lane content accessibility explanation differs from its tooltip: " + name);
            if (enabled)
            {
                Check(!tip.Contains("unavailable", StringComparison.OrdinalIgnoreCase) && !tip.Contains("require", StringComparison.OrdinalIgnoreCase),
                    "Enabled lane content retains a stale restriction: " + name);
            }
            else
            {
                Check(reason != null && tip.Contains(reason, StringComparison.OrdinalIgnoreCase), "Disabled lane content does not explain its applicable restriction: " + name + ": " + tip);
                Check(!Named<Control>(window, name + "PresentBadge").IsVisible, "Disabled lane content still displays an active selection badge: " + name);
            }
            Check(Named<Control>(window, name + "DisabledBadge").IsVisible == !enabled, "Lane content lock badge did not follow availability: " + name);
        }
        void AccessIcon(string name, string label)
        {
            var toggle = Named<CheckBox>(window, name);
            Check(toggle.Bounds.Width == 32 && toggle.Bounds.Height == 32 && toggle.GetVisualDescendants().OfType<PathIcon>().Count() == 1,
                "Access control is not a compact single icon: " + name);
            Check(AutomationProperties.GetName(toggle) == label && !string.IsNullOrWhiteSpace(ToolTip.GetTip(toggle)?.ToString()),
                "Access icon is missing its accessible name or tooltip: " + name);
            Check(!toggle.GetVisualDescendants().OfType<TextBlock>().Any(text => !string.IsNullOrWhiteSpace(text.Text)),
                "Access icon still displays a text caption: " + name);
        }
        void PedestrianDirections(int lane)
        {
            var direction = Named<Grid>(window, "LaneDirection" + lane);
            var arrows = direction.Children.OfType<ToggleButton>().ToArray();
            Check(direction.IsEffectivelyVisible && arrows.Length == 2, "Pedestrian lane does not show both direction arrows");
            foreach (var arrow in arrows)
            {
                Check(arrow.IsChecked == true && !arrow.IsEnabled, "Pedestrian direction arrow is not selected and disabled");
                Check(ToolTip.GetTip(arrow)?.ToString() == "Pedestrians can walk both directions", "Pedestrian arrow tooltip does not explain bidirectional travel");
                Check(arrow.GetVisualDescendants().OfType<Border>().Any(border => border.Background is ISolidColorBrush brush && brush.Color == Color.Parse("#0078D4")),
                    "Disabled pedestrian arrow does not retain its blue selected appearance");
            }
        }
        bool Visible(string name) => window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);
        void Access(string name, bool enabled)
        {
            Named<CheckBox>(window, name).IsChecked = enabled;
            Pump(); window.UpdateLayout(); Pump();
            Check(model.ValidationError == null, "Access change failed to apply: " + model.ValidationError);
            AlignedColumns(); RetainedPreview();
        }
        void Type(int lane, int type)
        {
            Named<ComboBox>(window, "LaneType" + lane).SelectedIndex = type;
            Pump(); window.UpdateLayout(); Pump();
        }
        void ApplyPole(string type)
        {
            var picker = window.OwnedWindows.OfType<RoadPoleDialog>().Single();
            string id = model.Catalogue.Props.First(p => p.Type == type).Id;
            Named<Button>(picker, "PolePreset_" + id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Named<Button>(picker, "PoleRight").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Named<Button>(picker, "ApplyPolePicker").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(); window.UpdateLayout(); Pump();
            Check(model.ValidationError == null, "Pole selection failed to apply: " + model.ValidationError);
            AlignedColumns(); RetainedPreview();
        }
        static (double Width, string Direction, bool Vehicles, bool Pedestrians)[] LaneOrder(IEnumerable<RoadLane> lanes) =>
            lanes.Select(lane => (lane.Width, lane.Direction, lane.Vehicles, lane.Pedestrians)).ToArray();

        Check(Math.Abs(window.Width - 1280) < .01, "Compact lane fixture is not at the usual 1280 width");
        Check(pane.Viewport.Height > 0 && pane.Extent.Height <= pane.Viewport.Height + 1, "Four ordinary lanes do not fit above the preview without scrolling");
        var normalHeights = Enumerable.Range(0, 4).Select(i => Named<Border>(window, "LaneCard" + i).Bounds.Height).ToArray();
        Check(normalHeights.All(height => height > 0 && height <= 60), "Ordinary lane cards exceed 60 DIP at 1280 width: " + string.Join(", ", normalHeights));
        AlignedColumns();
        UniformLaneRows();
        var tableScroll = Named<ScrollViewer>(window, "LaneTableScroll");
        Check(tableScroll.Extent.Width <= tableScroll.Viewport.Width + 1, "Lane table scrolls horizontally at the usual 1280 window width");
        ContentAvailability("LaneStreetFurniture0", true);
        ContentAvailability("LaneTrees0", false, "at least 2 m");
        ContentAvailability("LaneStreetFurniture3", true);
        ContentAvailability("LaneTrees3", false, "at least 2 m");
        ContentAvailability("LaneStreetFurniture1", false, "vehicle lanes");
        ContentAvailability("LaneTrees1", false, "vehicle, tram or trolley lanes");
        AccessIcon("LaneVehicles0", "Road vehicles");
        AccessIcon("LanePedestrians0", "Pedestrians");
        void CrossingIcons(bool enabled)
        {
            Check(model.PedestrianCrossings == enabled, "Shared crossing draft did not change");
            for (int lane = 0; lane < model.Lanes.Count; lane++)
            {
                var crossing = Named<CheckBox>(window, "LaneCanCross" + lane);
                Check(crossing.IsChecked == enabled && crossing.Bounds.Width == 32 && crossing.Bounds.Height == 32,
                    "Can cross icons are not synchronized or compact: " + lane);
                Check(Grid.GetColumn(Named<StackPanel>(window, "LaneCrossingControls" + lane)) == 5 && crossing.GetVisualDescendants().OfType<PathIcon>().Count() == 1,
                    "Can cross is not a pedestrian icon in its own column");
                Check(ToolTip.GetTip(crossing)?.ToString()?.Contains("Vehicles stop for crossing citizens", StringComparison.Ordinal) == true &&
                    AutomationProperties.GetHelpText(crossing)?.Contains("whole road", StringComparison.Ordinal) == true,
                    "Can cross does not explain its effect and road-wide scope");
            }
            var reopened = new RoadLayoutDraft(new DefinitionDraft(draft.Root, draft.Family, draft.Source) { Text = draft.Text }, model.Catalogue);
            Check(reopened.PedestrianCrossings == enabled, "Shared crossing option does not survive a serialized reopen");
        }
        Access("LaneCanCross0", true); CrossingIcons(true);
        Access("LaneCanCross2", false); CrossingIcons(false);
        Capture("road-editor-crossings-off.png");
        Access("LanePedestrians1", true); Access("LanePedestrians2", true);
        Check(!model.CanEditPedestrianCrossings && model.EffectivePedestrianCrossings && !model.PedestrianCrossings,
            "Shared access did not make crossing inherent while retaining the user's off preference");
        Check(!window.GetVisualDescendants().OfType<Control>().Any(control => control.Name?.StartsWith("LaneCanCross", StringComparison.Ordinal) == true),
            "Inherent crossing should remove its redundant buttons");
        AlignedColumns();
        Check(!Named<Grid>(window, "LaneTableHeader").Children.OfType<TextBlock>().Any(label => label.Text == "Can cross"),
            "Inherent crossing left an empty Can cross column");
        Capture("road-editor-crossings-inherent.png");
        Access("LanePedestrians1", false); Access("LanePedestrians2", false); CrossingIcons(false);
        Access("LaneCanCross3", true); CrossingIcons(true);
        Check(!Visible("LaneTramsOnly0") && !Visible("LaneTramsOnly1"), "Tram-only icon appears on a General lane");
        PedestrianDirections(0); PedestrianDirections(3);
        RetainedPreview();
        Capture("road-editor-compact.png");
        Check(!Named<Button>(window, "MoveLaneUp0").IsEnabled && !Named<Button>(window, "MoveLaneDown3").IsEnabled, "Lane reordering allows moving beyond the definition boundaries");
        Press("MoveLaneDown0");
        Check(model.Lanes.SequenceEqual(new[] { originalLanes[1], originalLanes[0], originalLanes[2], originalLanes[3] }), "Move down did not swap the first two model lanes");
        SerializedOrder(LaneOrder(model.Lanes));
        Press("MoveLaneUp1");
        Check(model.Lanes.SequenceEqual(originalLanes), "Move up did not restore the original model order");
        SerializedOrder(originalOrder);

        foreach (int lane in new[] { 1, 2 })
        {
            Check(Named<Button>(window, $"LaneDirection{lane}Option0").Content?.ToString() == "→", "A_TO_B direction does not point right along the horizontal preview");
            Check(Named<Button>(window, $"LaneDirection{lane}Option1").Content?.ToString() == "←", "B_TO_A direction does not point left along the horizontal preview");
        }
        Press("LaneDirection1Option1");
        Check(model.Lanes[1].Direction == "B_TO_A", "Left arrow did not select B_TO_A");
        SerializedOrder(LaneOrder(model.Lanes));
        Press("LaneDirection1Option0");
        Check(model.Lanes[1].Direction == "A_TO_B", "Right arrow did not restore A_TO_B");
        SerializedOrder(originalOrder);

        void Select(double across)
        {
            string beforeSelection = draft.Text;
            editor.SelectLaneAt((float)across);
            UniformLaneRows();
            Check(draft.Text == beforeSelection && model.Lanes.SequenceEqual(originalLanes), "Preview selection changed the draft or lane order: " + across);
        }
        double edge = -model.TotalWidth / 2;
        for (int i = 0; i < model.Lanes.Count; i++)
        {
            Select(edge + model.Lanes[i].Width / 2);
            edge += model.Lanes[i].Width;
            if (i + 1 < model.Lanes.Count) { Select(edge - .01); Select(edge + .01); }
        }
        Select(model.TotalWidth / 2 + .1);
        Select(-model.TotalWidth / 2 - .1);

        window.Width = 900; Pump(); window.UpdateLayout(); Pump();
        var narrowHeights = Enumerable.Range(0, 4).Select(i => Named<Border>(window, "LaneCard" + i).Bounds.Height).ToArray();
        Check(narrowHeights.All(height => height > 0 && height <= 60), "Ordinary lane cards exceed 60 DIP at 900 width: " + string.Join(", ", narrowHeights));
        AlignedColumns();
        tableScroll = Named<ScrollViewer>(window, "LaneTableScroll");
        Check(tableScroll.Extent.Width > tableScroll.Viewport.Width + 1, "Narrow lane table does not expose horizontal scrolling for its preserved control sizes");
        PedestrianDirections(0); PedestrianDirections(3);
        RetainedPreview();
        Capture("road-editor-compact-narrow.png");
        window.Width = 1280; Pump(); window.UpdateLayout(); Pump();

        PedestrianDirections(0);
        Check(Named<NumericUpDown>(window, "LaneWidth0").IsEnabled, "Pedestrian lane has a locked width");
        Access("LaneVehicles0", true);
        var lockedWidth = Named<NumericUpDown>(window, "LaneWidth0");
        Check(model.Lanes[0].Width == 4.6 && lockedWidth.Value == 4.6m && !lockedWidth.IsEnabled && !lockedWidth.ShowButtonSpinner,
            "Enabling Vehicles did not set and lock the 4.6 m width without spinner buttons");
        Check(Visible("LaneDirection0") && model.Lanes[0].Pedestrians, "Enabling Vehicles lost pedestrian access or did not expose direction");
        ContentAvailability("LaneStreetFurniture0", false, "vehicle lanes");
        ContentAvailability("LaneTrees0", false, "vehicle, tram or trolley lanes");
        Access("LaneVehicles0", false);
        Check(Named<NumericUpDown>(window, "LaneWidth0").IsEnabled && Named<NumericUpDown>(window, "LaneWidth0").ShowButtonSpinner,
            "Removing vehicle access did not restore editable width");
        PedestrianDirections(0);
        ContentAvailability("LaneStreetFurniture0", true);
        ContentAvailability("LaneTrees0", true);
        Named<NumericUpDown>(window, "LaneWidth0").Value = 1.8m; Pump(); window.UpdateLayout(); Pump();
        ContentAvailability("LaneTrees0", false, "at least 2 m");
        SerializedOrder(originalOrder);

        Named<NumericUpDown>(window, "LaneWidth3").Value = 1m; Pump(); window.UpdateLayout(); Pump();
        ContentAvailability("LaneStreetFurniture3", true);
        ContentAvailability("LaneTrees3", false, "at least 2 m");
        Named<NumericUpDown>(window, "LaneWidth3").Value = 2m; Pump(); window.UpdateLayout(); Pump();
        ContentAvailability("LaneStreetFurniture3", true);
        ContentAvailability("LaneTrees3", true);
        string beforeContentClick = draft.Text;
        bool dirtyBeforeContentClick = draft.Dirty;
        Press("LaneStreetFurniture3");
        var furniturePicker = window.OwnedWindows.OfType<LanePropDialog>().Single();
        Check(furniturePicker.IsVisible && furniturePicker.Title == "Street furniture", "Street furniture button did not open its selector");
        Check(draft.Text == beforeContentClick && draft.Dirty == dirtyBeforeContentClick, "Opening street furniture changed the definition");
        Click(furniturePicker, "Cancel");
        Check(draft.Text == beforeContentClick && draft.Dirty == dirtyBeforeContentClick && !window.OwnedWindows.Any(),
            "Cancelling street furniture left changes or an open picker");
        Press("LaneTrees3");
        var treePicker = window.OwnedWindows.OfType<LaneTreeDialog>().Single();
        Check(treePicker.IsVisible && treePicker.Title == "Trees", "Lane tree button did not open its selector");
        Check(draft.Text == beforeContentClick, "Opening the tree selector changed the definition");
        Click(treePicker, "Cancel");
        Check(draft.Text == beforeContentClick && !window.OwnedWindows.Any(), "Cancelling the tree selector left changes or an open picker");
        string beforeLightPicker = draft.Text;
        bool dirtyBeforeLightPicker = draft.Dirty;
        Press("LaneLights3");
        var lightPicker = window.OwnedWindows.OfType<LaneLightDialog>().Single();
        Check(lightPicker.IsVisible && lightPicker.Title == "Lights", "Lane light button did not open its selector");
        Check(draft.Text == beforeLightPicker && draft.Dirty == dirtyBeforeLightPicker, "Opening the lane light selector changed the definition");
        Click(lightPicker, "Cancel");
        Check(!lightPicker.IsVisible && !window.OwnedWindows.Any() && window.IsVisible,
            "Cancelling the lane light selector left a picker open or closed the road editor");
        Check(draft.Text == beforeLightPicker && draft.Dirty == dirtyBeforeLightPicker, "Cancelling the lane light selector changed the definition");
        Named<NumericUpDown>(window, "LaneWidth3").Value = 1m; Pump(); window.UpdateLayout(); Pump();
        SerializedOrder(originalOrder);

        Type(0, 3);
        Check(!model.Lanes[0].VehicleLane && !model.Lanes[0].Pedestrians && model.Lanes[0].Direction == "NONE", "Divider type retained lane access");
        Check(!Visible("LaneVehicles0") && !Visible("LanePedestrians0") && !Visible("LaneDirection0"),
            "Divider retained inapplicable access/direction options");
        ContentAvailability("LaneBarriers0", true);
        string beforeBarrierPicker = draft.Text;
        bool dirtyBeforeBarrierPicker = draft.Dirty;
        Press("LaneBarriers0");
        var barrierPicker = window.OwnedWindows.OfType<LanePropDialog>().Single();
        Check(barrierPicker.IsVisible && barrierPicker.Title == "Barriers", "Barrier button did not open its selector");
        Check(draft.Text == beforeBarrierPicker && draft.Dirty == dirtyBeforeBarrierPicker, "Opening barriers changed the definition");
        Click(barrierPicker, "Cancel");
        Check(draft.Text == beforeBarrierPicker && draft.Dirty == dirtyBeforeBarrierPicker && !window.OwnedWindows.Any(),
            "Cancelling barriers left changes or an open picker");
        var otherJunctionPermissions = model.Lanes.Skip(1).Select(lane => lane.Junctions).ToArray();
        void DividerCrossingState(bool vehicles, bool pedestrians, string token)
        {
            CrossingIcons(pedestrians);
            var car = Named<CheckBox>(window, "DividerJunctions0");
            var pedestrian = Named<CheckBox>(window, "LaneCanCross0");
            Check(car.IsChecked == vehicles && car.Width == 32 && car.Height == 32 && car.GetVisualDescendants().OfType<PathIcon>().Count() == 1,
                "Divider vehicle crossing is not a compact car icon");
            Check(ReferenceEquals(car.Parent, pedestrian.Parent) && Grid.GetColumn((Control)car.Parent!) == 5,
                "Divider crossing icons do not share the Can cross column");
            Check(AutomationProperties.GetHelpText(car)?.Contains("only to this divider", StringComparison.Ordinal) == true,
                "Divider vehicle crossing does not explain its lane-local scope");
            Check(model.Lanes.Skip(1).Select(lane => lane.Junctions).SequenceEqual(otherJunctionPermissions),
                "Divider crossing changed another lane's vehicle permission");
            var reopened = new RoadLayoutDraft(new DefinitionDraft(draft.Root, draft.Family, draft.Source) { Text = draft.Text }, model.Catalogue);
            Check(reopened.Lanes[0].Junctions == vehicles && reopened.Crossing(reopened.Lanes[0]) == token,
                "Divider vehicle/pedestrian crossing did not round-trip: " + token);
            AlignedColumns();
        }
        Access("DividerJunctions0", false); DividerCrossingState(false, true, "PEDESTRIANS");
        Access("DividerJunctions0", true); DividerCrossingState(true, true, "ALL");
        Capture("road-editor-divider-crossings.png");
        Access("LaneCanCross0", false); DividerCrossingState(true, false, "ROAD_VEHICLES");
        Access("DividerJunctions0", false); DividerCrossingState(false, false, "NONE");
        Access("LaneCanCross0", true); DividerCrossingState(false, true, "PEDESTRIANS");
        AlignedColumns(); RetainedPreview();
        Named<NumericUpDown>(window, "LaneWidth0").Value = .8m; Pump(); window.UpdateLayout(); Pump();
        ContentAvailability("LaneStreetFurniture0", false, "at least 1 m");
        ContentAvailability("LaneTrees0", false, "at least 2 m");
        Named<NumericUpDown>(window, "LaneWidth0").Value = 1.8m; Pump(); window.UpdateLayout(); Pump();
        ContentAvailability("LaneStreetFurniture0", true);
        ContentAvailability("LaneTrees0", false, "at least 2 m");
        Type(0, 0);
        Check(model.Lanes[0].Pedestrians && !model.Lanes[0].Vehicles && model.Lanes[0].Direction == "BOTH",
            "General type did not restore pedestrian access from a divider");
        ContentAvailability("LaneBarriers0", false, "divider lanes");
        SerializedOrder(originalOrder);

        string beforeCancelledType = draft.Text;
        Type(0, 1);
        var cancelled = window.OwnedWindows.OfType<RoadPoleDialog>().Single();
        Named<Button>(cancelled, "PoleRight").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Named<Button>(cancelled, "CancelPolePicker").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(); window.UpdateLayout(); Pump();
        Check(draft.Text == beforeCancelledType && model.Lanes[0].Special == "none" && model.Lanes[0].Width == 1.8 && Named<ComboBox>(window, "LaneType0").SelectedIndex == 0,
            "Cancelling a type's pole picker modified the lane or left the pending type selected");

        Type(1, 1); ApplyPole("tram");
        string tramPole = model.Lanes[1].Pole;
        Check(model.Lanes[1].Special == "tram" && model.Lanes[1].PolePosition == "RIGHT" && model.Lanes[1].PoleRotation == 180, "Tram type did not apply pole placement");
        ContentAvailability("LanePoles1", true);
        string beforePoleCancel = draft.Text;
        Named<Button>(window, "LanePoles1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        var existingPolePicker = window.OwnedWindows.OfType<RoadPoleDialog>().Single();
        Check(existingPolePicker.Title == "Tram poles" && Named<ToggleButton>(existingPolePicker, "PoleRight").IsChecked == true,
            "Poles content button did not open the matching catalogue with the existing placement");
        Named<Button>(existingPolePicker, "CancelPolePicker").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Check(draft.Text == beforePoleCancel && model.Lanes[1].Pole == tramPole,
            "Cancelling the Poles content picker changed the draft");
        AccessIcon("LaneTramsOnly1", "Trams only");
        Access("LanePedestrians1", true);
        Access("LaneTramsOnly1", true);
        Check(model.Lanes[1].TramsOnly && model.Lanes[1].Pole == tramPole && model.Lanes[1].Direction == "A_TO_B" && Visible("LaneDirection1"),
            "Tram-only icon did not clear other access or retain its type, pole and travel direction");
        Check(Named<CheckBox>(window, "LaneVehicles1").IsChecked == false && Named<CheckBox>(window, "LanePedestrians1").IsChecked == false,
            "Tram-only icon left road vehicle or pedestrian access selected");
        ContentAvailability("LaneStreetFurniture1", false, "vehicle lanes");
        ContentAvailability("LaneTrees1", false, "vehicle, tram or trolley lanes");
        var tramReopened = new RoadLayoutDraft(new DefinitionDraft(draft.Root, draft.Family, draft.Source) { Text = draft.Text }, model.Catalogue);
        Check(tramReopened.Lanes[1].TramsOnly, "Tram-only access did not survive serialization");
        Access("LaneVehicles1", true);
        Check(!model.Lanes[1].TramsOnly && model.Lanes[1].Special == "tram" && model.Lanes[1].Pole == tramPole && Named<CheckBox>(window, "LaneTramsOnly1").IsChecked == false,
            "Vehicle icon did not restore ordinary road access while retaining tram support");
        Access("LaneVehicles1", false);
        Check(model.Lanes[1].TramsOnly && model.Lanes[1].Pole == tramPole && model.Lanes[1].Direction == "A_TO_B", "Removing cars from a tram lane lost its type, pole or direction");
        Access("LaneTramsOnly1", false);
        Check(model.Lanes[1].Vehicles && !model.Lanes[1].TramsOnly && model.Lanes[1].Width == 4.6, "Turning off tram-only did not restore vehicle access and fixed width");
        Type(1, 2); ApplyPole("trolley");
        Check(model.Lanes[1].Special == "trolley" && model.Lanes[1].Vehicles && model.Lanes[1].Width == 4.6 && !Named<CheckBox>(window, "LaneVehicles1").IsEnabled,
            "Trolley type did not require and lock vehicle access");
        Check(!Visible("LaneTramsOnly1"), "Trolley lane retained the tram-only icon");
        ContentAvailability("LaneStreetFurniture1", false, "vehicle lanes");
        ContentAvailability("LaneTrees1", false, "vehicle, tram or trolley lanes");
        ContentAvailability("LanePoles1", true);
        Named<Button>(window, "LanePoles1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Check(window.OwnedWindows.OfType<RoadPoleDialog>().Single().Title == "Trolley poles", "Trolley Poles button opened the wrong catalogue");
        ApplyPole("trolley");
        Type(1, 0);
        Check(model.Lanes[1].Special == "none" && model.Lanes[1].Pole == "" && model.Lanes[1].Vehicles,
            "General type retained trolley poles or lost vehicle access");
        ContentAvailability("LanePoles1", false, "only on tram or trolley lanes");
        SerializedOrder(originalOrder);

        // Existing authored widths remain visible even when a newer edit minimum
        // would reject them; displaying the control must not silently clamp data.
        model.Lanes[0].Width = .8;
        string beforeLegacyDisplay = draft.Text;
        editor.ViewEra("old"); Pump(); window.UpdateLayout(); Pump();
        var legacyWidth = Named<NumericUpDown>(window, "LaneWidth0");
        Check(model.Lanes[0].Width == .8 && legacyWidth.Value == .8m &&
            decimal.TryParse(legacyWidth.Text, out decimal displayedLegacyWidth) && displayedLegacyWidth == .8m && draft.Text == beforeLegacyDisplay,
            "Displaying an authored pedestrian width below 1 m silently clamped the value or rewrote the definition");
        model.Lanes[0].Width = 1.8;
        editor.ViewEra("mid"); Pump(); window.UpdateLayout(); Pump();

        var extensionLane = model.Lanes[3];
        extensionLane.ExtensionLaneToken = "LANE_SPECIAL_FUTURE";
        extensionLane.Extra.Add("$FUTURE_LANE_SETTING 7");
        string beforeDisplay = draft.Text;
        editor.ViewEra("old"); Pump(); window.UpdateLayout(); Pump();
        Check(draft.Text == beforeDisplay && extensionLane.ExtensionLaneToken == "LANE_SPECIAL_FUTURE" && extensionLane.Extra.Contains("$FUTURE_LANE_SETTING 7"),
            "Displaying an unknown lane type rewrote the draft or removed unknown lane data");
        extensionLane.ExtensionLaneToken = null;
        extensionLane.Extra.Remove("$FUTURE_LANE_SETTING 7");
        editor.ViewEra("mid"); Pump(); window.UpdateLayout(); Pump();
        AlignedColumns(); RetainedPreview();

        string futureText = new System.Text.RegularExpressions.Regex(@"(?m)^\$LANE(?=\r?$)").Replace(draft.Text, "$LANE_SPECIAL_FUTURE", 1);
        var futureDraft = new DefinitionDraft(draft.Root, draft.Family, draft.Source) { Text = futureText };
        var futureLayout = new RoadLayoutDraft(futureDraft, model.Catalogue);
        Check(futureLayout.Lanes[0].ExtensionLaneToken == "LANE_SPECIAL_FUTURE" && !futureLayout.Changed, "Unknown lane token did not load as an unchanged baseline");
        futureLayout.Lanes[0].ExtensionLaneToken = null;
        Check(futureLayout.Changed, "Changing only the extension lane token did not mark the layout changed");
        futureLayout.Apply();
        Check(!futureDraft.Text.Contains("$LANE_SPECIAL_FUTURE", StringComparison.Ordinal) && LaneOrder(futureLayout.Lanes).SequenceEqual(originalOrder),
            "Converting an unknown lane type did not save the recognized type or changed access, width or direction");
    }

    private static void CheckPersistentTabs(Window window, DefinitionDraft draft)
    {
        var panes = new[] { "RoadDefinitionScroll", "RoadSettingsScroll", "RoadConstructionScroll" }.Select(name => Named<ScrollViewer>(window, name)).ToArray();
        var offsets = new Vector[panes.Length];
        var controls = new[] { "DefinitionName", "LaneControls", "CostModifier", "RoadNativePreview", "RoadEditorPrevious", "RoadEditorNext" }.ToDictionary(name => name, name => Named<Control>(window, name));
        var preview = controls["RoadNativePreview"];
        var previewParent = preview.Parent;
        var save = window.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == "Save");
        var saveParent = save.Parent;
        var savePosition = save.TranslatePoint(default, window);
        var previewPosition = preview.TranslatePoint(default, window);
        var saveSize = save.Bounds.Size;
        var previewSize = preview.Bounds.Size;
        Check(savePosition is { } savePoint && savePoint.X > window.Bounds.Width / 2 && savePoint.Y < 80, "Save is not in the top-right header");
        string text = draft.Text;
        bool dirty = draft.Dirty;
        int attached = 0, detached = 0;
        void Attached(object? _, VisualTreeAttachmentEventArgs __) => attached++;
        void Detached(object? _, VisualTreeAttachmentEventArgs __) => detached++;
        preview.AttachedToVisualTree += Attached;
        preview.DetachedFromVisualTree += Detached;
        try
        {
            for (int i = 0; i < panes.Length; i++)
            {
                SelectTab(window, i);
                panes[i].Offset = new Vector(0, Math.Min(40, Math.Max(0, panes[i].Extent.Height - panes[i].Viewport.Height)));
                Pump(); window.UpdateLayout(); Pump();
                offsets[i] = panes[i].Offset; // Record the actual clamped offset, including zero for a short pane.
            }
            foreach (var step in new (int Index, string? Button)[] { (0, null), (1, "RoadEditorNext"), (2, "RoadEditorNext"), (1, "RoadEditorPrevious"), (0, "RoadEditorPrevious"), (2, null), (1, null), (0, null) })
            {
                int selected = step.Index;
                if (step.Button == null) SelectTab(window, selected);
                else
                {
                    var navigation = Named<Button>(window, step.Button);
                    Check(navigation.IsEnabled, step.Button + " is disabled before a valid navigation step");
                    navigation.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump(); window.UpdateLayout(); Pump();
                }
                CheckNavigationButtons(window, selected);
                for (int i = 0; i < panes.Length; i++)
                {
                    Check(ReferenceEquals(panes[i], Named<ScrollViewer>(window, panes[i].Name!)), "Tab switch recreated a scroll pane");
                    Check(panes[i].IsEffectivelyVisible == (i == selected), "Tab switch exposed the wrong pane");
                }
                Check(panes[selected].Offset == offsets[selected], "Tab switch reset a scroll position");
                foreach (var control in controls) Check(ReferenceEquals(control.Value, Named<Control>(window, control.Key)), "Tab switch recreated " + control.Key);
                Check(save.IsEffectivelyVisible && preview.IsEffectivelyVisible, "Save or live preview disappeared with a tab");
                Check(ReferenceEquals(previewParent, preview.Parent) && ReferenceEquals(saveParent, save.Parent), "Tab switch reparented Save or live preview");
                Check(save.TranslatePoint(default, window) == savePosition && save.Bounds.Size == saveSize, "Save moved when switching tabs");
                Check(preview.TranslatePoint(default, window) == previewPosition && preview.Bounds.Size == previewSize, "Preview moved when switching tabs");
                Check(draft.Text == text && draft.Dirty == dirty, "Tab navigation modified or reset the draft");
            }
            Check(attached == 0 && detached == 0, "Tab navigation detached or reattached the native preview container");
        }
        finally
        {
            preview.AttachedToVisualTree -= Attached;
            preview.DetachedFromVisualTree -= Detached;
        }
    }

    private static void CheckNavigationButtons(Window window, int selected)
    {
        var previous = Named<Button>(window, "RoadEditorPrevious");
        var next = Named<Button>(window, "RoadEditorNext");
        Check(Named<TabControl>(window, "RoadEditorTabs").SelectedIndex == selected, "Navigation selected the wrong tab");
        Check(previous.IsEffectivelyVisible && next.IsEffectivelyVisible, "Previous/Next controls disappeared");
        Check(previous.IsEnabled == (selected > 0), "Previous has the wrong disabled state");
        Check(next.IsEnabled == (selected < 2), "Next has the wrong disabled state");
    }

    private static T Named<T>(Window window, string name) where T : Control
    {
        var matches = window.GetVisualDescendants().OfType<T>().Where(c => c.Name == name).ToArray();
        Check(matches.Length == 1, $"Expected one {typeof(T).Name} named '{name}' in '{window.Name ?? window.Title}', found {matches.Length}");
        return matches[0];
    }
    private static void Click(Window window, string label)
    {
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Wait(Func<bool> condition, string failure)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline) { Thread.Sleep(10); Pump(); }
        Check(condition(), failure);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new IOException("Road editor window: " + message); }
}
