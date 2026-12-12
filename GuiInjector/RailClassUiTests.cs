using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class RailClassUiTests
{
    private static void Check(bool value,string message){if(!value)throw new Exception(message);}
    private static void PumpUntil(Func<bool> ready)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && timer.Elapsed.TotalSeconds < 30)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Check(ready(), "Timed out waiting for rail-class UI.");
        Dispatcher.UIThread.RunJobs();
    }

    internal static int Run(string[] args)
    {
        try {
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new ArgumentException("--output required"));
            string runtime=Path.GetFullPath(Program.Argument(args,"--runtime-root")??throw new ArgumentException("--runtime-root required"));
            Directory.CreateDirectory(output);
            string game=Path.Combine(output,"fixture-"+Guid.NewGuid().ToString("N")),root=Path.Combine(game,"WorldOverhaul");
            foreach(string file in new[]{"config/core/vehicle_skills.ini","config/core/construction_phases.ini","config/core/construction_routines.ini","config/core/native_vehicle_skills.ini","config/core/native_construction_phases.ini","config/infrastructure/rails/profiles/rail_classes.ini","config/infrastructure/settings.ini","config/launcher/settings.ini","configuration.ini",ExperimentalPackages.FileName}){
                if(!File.Exists(Path.Combine(runtime,file)))continue;
                string target=Path.Combine(root,file);Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(Path.Combine(runtime,file),target);
            }
            foreach(string group in new[]{"rails","poles","rail_signals"}) {
                string sourceFolder=Path.Combine(runtime,"vfx/infrastructure/content",group);
                foreach(string sourceFile in Directory.EnumerateFiles(sourceFolder,"*",SearchOption.AllDirectories)) {
                    string target=Path.Combine(root,"vfx/infrastructure/content",group,Path.GetRelativePath(sourceFolder,sourceFile));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(sourceFile,target);
                }
            }
            var library=new RailClassLibrary(root);var entries=library.Load();Check(entries.Count>0,"No fixture rail classes.");
            string path=Path.Combine(root,"config/infrastructure/rails/profiles/rail_classes.ini"),original=File.ReadAllText(path);
            foreach(var texture in Directory.EnumerateFiles(Path.Combine(runtime,"config/infrastructure/rails/profiles"),"*.dds"))
                File.Copy(texture,Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileName(texture)));
            SelfTests.SuppressRemoteFeeds=true;SelfTests.SuppressSteamRefresh=true;
            InjectorConfiguration.LoadOrCreate(root).SaveUiMode(LauncherMode.ContentCreator);
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            var window=new MainWindow(game);window.Show();Dispatcher.UIThread.RunJobs();
            void Capture(string name, Window? dialog = null)
            {
                Dispatcher.UIThread.RunJobs();
                var size = dialog == null ? new PixelSize(1200, 900) :
                    new PixelSize((int)Math.Ceiling(dialog.Bounds.Width), (int)Math.Ceiling(dialog.Bounds.Height));
                using var image = new RenderTargetBitmap(size, new Vector(96, 96));
                image.Render(dialog ?? window);
                image.Save(Path.Combine(output, name));
            }
            IEnumerable<T> Controls<T>() where T:Control=>window.GetVisualDescendants().OfType<T>();
            window.Navigate("create_content");Dispatcher.UIThread.RunJobs();
            var railTile=Controls<Button>().Single(b=>b.Name=="OpenAssetEditor_infra_asset_rail_classes");
            Check(railTile.IsEnabled, "Create content must open the rail class catalogue.");
            railTile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var edit = Controls<Button>().Single(b => b.Name == "EditRailClass_" + entries[0].Id);
            edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => Controls<BasicRailClassEditor>().Any());
            Check(!Controls<ComboBox>().Any(c => c.Name == "RailClassSection") &&
                Controls<RailClassAssetPreview>().Single().IsEffectivelyVisible, "A settings-only class must show the live preview.");
            var speed = Controls<NumericUpDown>().Single(input => input.Name == "RailClass_MaxTrackSpeed");
            var save = Controls<Button>().Single(button => button.Name == "SaveRailClass");
            Check(!string.IsNullOrWhiteSpace(Controls<TextBlock>().Single(input => input.Name == "RailClassName").Text) &&
                !Controls<TextBox>().Any(input => input.Name == "RailClassName") &&
                !Controls<Control>().Any(c => c.Name is "RailClass_Gauge" or "RailClass_TrackWidth" or
                    "RailClassTabs" or "RailClass_BuildingClearance" or "RailClass_CONSTRUCTION_WITHOUT_TRACK_BUILDER"),
                "Protected fields must stay out of basic editing.");
            var split = Controls<CheckBox>().Single(c => c.Name == "RailClass_ALLOW_SPLIT_AND_MERGE");
            Check(split.IsEffectivelyVisible && !split.IsEnabled &&
                split.IsChecked == (entries[0].Settings.GetValueOrDefault("ALLOW_SPLIT_AND_MERGE") == "1"),
                "Split and merge must show the class value without allowing edits.");
            var crossing = Controls<CheckBox>().Single(c => c.Name == "RailClass_BRIDGE_CAN_CROSS_BUILDINGS");
            Check(crossing.IsEffectivelyEnabled && crossing.IsEffectivelyVisible, "Building crossings must stay editable.");
            bool? initialCrossing = crossing.IsChecked;
            crossing.IsChecked = !initialCrossing;
            Check(save.IsEnabled && File.ReadAllText(path) == original, "Building crossing changes must stay in the draft.");
            var settingsTabs = Controls<TabControl>().Single(t => t.Name == "RailClassSettingsTabs");
            var sharedPreview = Controls<RailClassAssetPreview>().Single();
            Check(settingsTabs.SelectedIndex == 0 && settingsTabs.Items.Count == 2, "Open on Basic.");
            var initial = Controls<NumericUpDown>().Single(n => n.Name == "RailClass_InitialCurveRadius");
            var maximum = Controls<NumericUpDown>().Single(n => n.Name == "RailClass_MaximumSelectableRadius");
            Check(initial.IsEffectivelyVisible && maximum.IsEffectivelyVisible, "Both radii belong on Basic.");
            var components = Controls<ScrollViewer>().Single(s => s.Name == "RailClassAppearanceTable");
            Check(components.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Railway wires") &&
                Controls<Button>().Single(b => b.Name == "RailClassEdit_WIRE_MATERIAL") is { IsEffectivelyVisible: true } wire &&
                wire.GetVisualAncestors().Contains(components), "Railway wires must be editable in the component table.");
            decimal? originalMaximum = maximum.Value;
            maximum.Value = initial.Value - 1;
            Check(!save.IsEnabled, "An initial curve radius above the maximum was accepted.");
            maximum.Value = originalMaximum;
            Check(save.IsEnabled, "Restoring a valid maximum did not clear the error.");
            settingsTabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            var advanced = Controls<ScrollViewer>().Single(s => s.Name == "RailClassAdvancedSettings");
            var readout = advanced.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.Name?.StartsWith("RailClassAdvanced_") == true).ToDictionary(t => t.Name!, t => t.Text);
            Check(advanced.IsEffectivelyVisible && !speed.IsEffectivelyVisible &&
                !advanced.GetVisualDescendants().Any(c => c is TextBox or NumericUpDown or CheckBox or ComboBox) &&
                readout.Count == 34 && !new[] { "INITIAL_CURVE_RADIUS", "MAXIMUM_SELECTABLE_RADIUS", "WIRE_MATERIAL",
                    "BADGE", "TUTORIAL_NAME", "CONSTRUCTION_WITHOUT_TRACK_BUILDER" }.Any(k => readout.ContainsKey("RailClassAdvanced_" + k)) &&
                readout["RailClassAdvanced_GAUGE"] == SettingsTokens.Read(entries[0].Block, "GAUGE") &&
                readout["RailClassAdvanced_REQUIRED_PHASE"] == string.Join(Environment.NewLine, entries[0].RequiredPhases) &&
                readout["RailClassAdvanced_ADHESION"] == (SettingsTokens.Read(entries[0].Block, "ADHESION") ?? "—"),
                "Advanced must show the authored values without editing them.");
            Check(sharedPreview.IsEffectivelyVisible && save.IsEnabled, "Advanced lost the preview or pending changes.");
            Capture("rail-class-advanced.png");
            settingsTabs.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Check(!advanced.IsEffectivelyVisible && speed.IsEffectivelyVisible && crossing.IsChecked != initialCrossing &&
                ReferenceEquals(Controls<RailClassAssetPreview>().Single(), sharedPreview) && File.ReadAllText(path) == original,
                "Switching tabs changed the preview, draft or file.");
            crossing.IsChecked = initialCrossing;
            Check(!save.IsEnabled, "Restoring the original crossing setting must leave the profile unchanged.");
            var tables = Controls<RailClassPreviewTables>().Single();
            Check(Controls<ScrollViewer>().Count(s => s.IsEffectivelyVisible &&
                s.Name is "RailClassAppearanceTable" or "RailClassPacksTable") == 2, "Both asset panels must be visible.");
            Check(tables.GetVisualDescendants().OfType<Button>().Count(b => b.Name?.StartsWith("RailClassEdit_")==true &&
                b.IsEnabled) == 8, "Each appearance and equipment row needs a working Edit button.");
            Check(Controls<NumericUpDown>().Count(n => n.Name is "RailClass_CatenaryOffset" or "RailClass_SignalPostLateral" &&
                n.GetVisualAncestors().Contains(tables)) == 2, "Both lateral offsets belong with the pack selectors.");
            byte[] profileBytes = File.ReadAllBytes(path);
            DateTime profileWriteTime = File.GetLastWriteTimeUtc(path);
            foreach (string key in new[] { "SLEEPER_MODEL", "RAIL_MATERIAL", "BALLAST_MATERIAL", "RAIL_TEXTURE",
                "SLEEPER_MATERIAL", "WIRE_MATERIAL", "CATANARY_SET", "SIGNAL_MODEL" })
            {
                Check(!Controls<ComboBox>().Any(c => c.Name == "RailClass_" + key), key + " must not use a dropdown.");
                var source = Controls<TextBlock>().Single(c => c.Name == "RailClass_" + key);
                var button = Controls<Button>().Single(b => b.Name == "RailClassEdit_" + key);
                string originalReference = entries[0].Settings.GetValueOrDefault(key, "");
                string? originalName = source.Text;
                RailClassAssetOption Choose(string currentReference, string? nextReference, bool confirm)
                {
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    PumpUntil(() => window.OwnedWindows.Any(w => w.Name == "RailClassComponentPicker"));
                    var picker = window.OwnedWindows.Single(w => w.Name == "RailClassComponentPicker");
                    var choices = picker.GetVisualDescendants().OfType<WrapPanel>()
                        .Single(panel => panel.Name == "RailClassComponentChoices");
                    var tiles = choices.GetVisualDescendants().OfType<Button>().ToArray();
                    Check(tiles.Length >= 2 && tiles[0] is { Name: "RailClassCreateNew", IsEnabled: false },
                        key + " must list a disabled Create new tile before its existing choices.");
                    TextBlock? Label(Button control, string text) => control.GetVisualDescendants().OfType<TextBlock>()
                        .FirstOrDefault(label => label.IsEffectivelyVisible &&
                            string.Equals(label.Text, text, StringComparison.OrdinalIgnoreCase));
                    Check(Label(tiles[0], "Create new") != null && Label(tiles[0], "(coming soon)") != null,
                        key + " must show Create new as coming soon.");
                    var editModel = picker.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RailClassEditModel");
                    var select = picker.GetVisualDescendants().OfType<Button>().Single(b => b.IsDefault);
                    var cancel = picker.GetVisualDescendants().OfType<Button>().Single(b => b.IsCancel);
                    Check(!editModel.IsEnabled && editModel.TranslatePoint(default, picker) is { } editPosition &&
                        select.TranslatePoint(default, picker) is { } selectPosition &&
                        choices.TranslatePoint(default, picker) is { } choicesPosition &&
                        editPosition.X < selectPosition.X && editPosition.Y > choicesPosition.Y &&
                        Label(editModel, "Edit model")?.TranslatePoint(default, editModel) is { } titlePosition &&
                        Label(editModel, "(coming soon)")?.TranslatePoint(default, editModel) is { } subtitlePosition &&
                        subtitlePosition.Y > titlePosition.Y, key + " must show the disabled Edit model action in the lower left.");
                    var options = tiles.Skip(1).ToArray();
                    Check(options.Select((tile, index) => tile.Name == "RailClassOption_" + index &&
                            tile.Tag is RailClassAssetOption && tile.IsEnabled).All(matches => matches),
                        key + " must show enabled, indexed catalogue tiles.");
                    RailClassAssetOption Option(Button tile) => (RailClassAssetOption)tile.Tag!;
                    var current = options.Single(tile => StringComparer.OrdinalIgnoreCase.Equals(Option(tile).Reference, currentReference));
                    Check(tiles.Where(tile => tile.Classes.Contains("selected")).SequenceEqual(new[] { current }) &&
                        Option(current).Name == source.Text, key + " did not highlight the current reference.");
                    if (!confirm) Capture("rail-class-picker-" + key.ToLowerInvariant().Replace('_', '-') + ".png", picker);
                    var next = nextReference == null
                        ? options.FirstOrDefault(tile => tile != current) ?? current
                        : options.Single(tile => StringComparer.OrdinalIgnoreCase.Equals(Option(tile).Reference, nextReference));
                    bool wasSaveEnabled = save.IsEnabled;
                    string? previousName = source.Text;
                    next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    Check(window.OwnedWindows.Contains(picker) &&
                        tiles.Where(tile => tile.Classes.Contains("selected")).SequenceEqual(new[] { next }) &&
                        source.Text == previousName && save.IsEnabled == wasSaveEnabled,
                        key + " must only highlight the tile before confirmation.");
                    Check(select.IsEnabled && cancel.IsEnabled, key + " must offer Select and Cancel.");
                    var selected = Option(next);
                    string? expected = confirm ? selected.Name : previousName;
                    (confirm ? select : cancel).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    PumpUntil(() => !window.OwnedWindows.Contains(picker) && source.Text == expected);
                    Check(File.ReadAllBytes(path).SequenceEqual(profileBytes) && File.GetLastWriteTimeUtc(path) == profileWriteTime,
                        key + " wrote the profile before Save.");
                    return selected;
                }
                var alternate = Choose(originalReference, nextReference: null, confirm: false);
                Check(!save.IsEnabled && source.Text == originalName, key + " changed on Cancel.");
                Choose(originalReference, alternate.Reference, confirm: true);
                if (alternate.Reference == originalReference)
                {
                    Check(!save.IsEnabled && source.Text == originalName, key + " dirtied an unchanged selection.");
                    continue;
                }
                Check(save.IsEnabled && source.Text == alternate.Name, key + " did not stage a reference change.");
                Choose(alternate.Reference, originalReference, confirm: true);
                Check(!save.IsEnabled && source.Text == originalName, key + " did not restore the original selection.");
            }
            speed.Value = 0;
            Check(!save.IsEnabled, "Zero speed was accepted.");
            speed.Value = 87;
            Check(save.IsEnabled && File.ReadAllText(path) == original, "Editing a valid limit must be draft-only.");
            Capture("rail-class-basic.png");
            Controls<Button>().Single(b=>b.Name=="CancelRailClass").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var discard = window.OwnedWindows.Single(w=>w.Title=="Unsaved changes");
            discard.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Discard changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => !Controls<BasicRailClassEditor>().Any());
            Check(File.ReadAllText(path)==original, "Cancelling changed the selected profile.");

            var editDraft = library.Edit(entries[0]);
            var editorTask = window.OpenRailClassEditor(library, editDraft, headless: true);
            PumpUntil(() => Controls<RailClassEditorLayout>().Any() || editorTask.IsCompleted);
            if (editorTask.IsCompleted) editorTask.GetAwaiter().GetResult();
            var preview = Controls<RailClassAssetPreview>().Single();
            var element = Controls<ComboBox>().Single(c => c.Name == "RailClassSection");
            var choicesByKey = element.Items.OfType<ComboBoxItem>().ToDictionary(c => (string)c.Tag!);
            Check(choicesByKey.Keys.ToHashSet().SetEquals(new[]
            {
                "ballast", "rail", "sleeper_model", "sleeper_material", "wire", "catenary", "signals", "tram"
            }), "Rail class element list is incomplete.");
            var settingBySection = new Dictionary<string, string>
            {
                ["ballast"] = "BALLAST_MATERIAL", ["rail"] = "RAIL_MATERIAL",
                ["sleeper_model"] = "SLEEPER_MODEL", ["sleeper_material"] = "SLEEPER_MATERIAL",
                ["wire"] = "WIRE_MATERIAL", ["catenary"] = "CATANARY_SET",
                ["signals"] = "SIGNAL_MODEL", ["tram"] = "TRAM_POLES"
            };
            foreach (var (key, setting) in settingBySection)
            {
                element.SelectedItem = choicesByKey[key];
                Dispatcher.UIThread.RunJobs();
                Check(Controls<ComboBox>().Any(c => c.Name == "RailClass_" + setting && c.IsEffectivelyVisible),
                    "Missing controls for " + key + ".");
                Check(ReferenceEquals(preview, Controls<RailClassAssetPreview>().Single()),
                    "Changing element detached the assembled preview.");
            }
            Controls<Button>().Single(b => b.Name == "RailClassPreviewOverview").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            element.SelectedItem = choicesByKey["rail"];
            Dispatcher.UIThread.RunJobs();
            Controls<ComboBox>().Single(c => c.Name == "RailClassPreviewEra").SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Check(preview.ViewingEra == "old" && element.SelectedItem == choicesByKey["rail"],
                "Preview era changed the active element.");
            var railHeight = Controls<NumericUpDown>().Single(n => n.Name == "RailClass_RAIL_PROFILE_HEIGHT");
            railHeight.Value = 0.175m;
            Dispatcher.UIThread.RunJobs();
            Check(editDraft.Settings.GetValueOrDefault("RAIL_PROFILE_HEIGHT") == "0.175",
                "Rail element geometry edit failed to reach the draft.");
            Capture("rail-class-editor.png");

            element.SelectedItem = choicesByKey["signals"];
            Dispatcher.UIThread.RunJobs();
            var lampPosition = Controls<NumericUpDown>().Single(n => n.Name == "RailClassSignalPosition0X");
            lampPosition.Value = 0.2m;
            element.SelectedItem = choicesByKey["rail"];
            Dispatcher.UIThread.RunJobs();
            string signal = editDraft.Settings["SIGNAL_MODEL"];
            var lamp = editDraft.Assets.Targets("SIGNAL_MODEL", signal, preview.ViewingEra)[0].Metadata["lights"]?[0];
            Check(lamp?["offset"]?[0]?.GetValue<decimal>() == 0.2m,
                "Switching elements lost the pending signal edit.");

            var tabs = Controls<TabControl>().Single(c => c.Name == "RailClassTabs");
            tabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Check(ReferenceEquals(preview, Controls<RailClassAssetPreview>().Single()) && preview.IsEffectivelyVisible,
                "Details must keep the assembled preview visible.");
            Check(Controls<TextBox>().Single(c => c.Name == "RailClassName").Text == entries[0].Name,
                "Authored name missing in Details.");
            Check(Controls<NumericUpDown>().Any(c => c.Name == "RailClass_MIN_BRIDGE_HEIGHT") &&
                Controls<TextBox>().Any(c => c.Name == "RailClass_COMPATIBLE_CONNECTION") &&
                Controls<ComboBox>().Single(c => c.Name == "RailClass_PlacementMode").ItemCount == 2,
                "General class controls missing from Details.");
            Capture("rail-class-details.png");
            Controls<NumericUpDown>().Single(n => n.Name == "RailClass_Gauge").Value = 0.9m;
            Controls<TextBox>().Single(n => n.Name == "RailClassName").Text = "Edited class";
            Dispatcher.UIThread.RunJobs();
            Check(File.ReadAllText(path)==original,"Editing wrote to the live fixture before Save.");
            Controls<Button>().Single(b=>b.Name=="CancelRailClass").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            var confirm=window.OwnedWindows.Single(w=>w.Title=="Unsaved changes");
            confirm.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string=="Discard changes").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
            PumpUntil(() => editorTask.IsCompleted);
            editorTask.GetAwaiter().GetResult();
            Check(File.ReadAllText(path)==original&&Controls<Button>().Any(b=>b.Name?.StartsWith("EditRailClass_")==true),"Cancel did not preserve the catalogue and return to overview.");
            Check(Controls<Button>().Count(b=>b.Name?.StartsWith("EditRailClass_")==true)==entries.Count,"The standalone rail class overview must show the catalogue.");
            foreach(var entry in entries)Check(Controls<Control>().Any(c=>Equals(ToolTip.GetTip(c),entry.Id)),"Shared labels must retain visible profile identity: "+entry.Id);
            Capture("rail-classes.png");
            window.Close();Console.WriteLine("PASS: rail-class navigation, catalogue cards, combined section changes, persistent assembled preview, class Details, draft-only edits, cancel/discard preservation, basic operating limits, eight component pickers and editor renders. No live files or Steam/game calls.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
