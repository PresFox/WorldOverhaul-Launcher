using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
namespace WorldOverhaul.Injector;
internal static class InfrastructureDefinitionTests
{
    private const string Sample = "# Keep this comment\r\n#$DISABLED\r\n$INTERNAL_NAME test_road\r\n$NAME_STR \"Test road\"\r\n$MAX_DRIVING_SPEED 80\r\n$ROAD_LAYOUT_START\r\n$LANE\r\n$WIDTH 3.5\r\n$SUPPORTS ROAD_VEHICLES\r\n$LANE_ADD\r\n$LANE\r\n$WIDTH 1.5\r\n$SUPPORTS PEDESTRIANS\r\n$LANE_ADD\r\n";
    private static void Check(bool pass,string message) {if(!pass)throw new Exception(message);}
    internal static void Run(string root)
    {
        string folder=Path.Combine(root,"definition-tests"),file=Path.Combine(folder,"roads","sample.ini");Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file,Sample,new System.Text.UTF8Encoding(true));
        var item=InfrastructureDefinitions.Read(folder,"roads").Single();
        Check(item.Name=="Test road" && item.Info.Contains("Vehicle lanes: 1") && item.Info.Contains("Width: 5 m"),"Road metadata incorrect");
        var facets=InfrastructureFilters.Values(item,"roads");
        Check(facets["Vehicle lanes"]=="1" && facets["Status"]=="Enabled","Filter lanes counted pedestrian lanes or commented disable flag");
        var road=InfrastructureDefinitions.Parse(file,Sample.Replace("$SUPPORTS ROAD_VEHICLES","$DIRECTION A_TO_B\n$SUPPORTS ROAD_VEHICLES")+"$LANE_SPECIAL_TRAM\n#$LANE_SPECIAL_TROLLEY\n","roads")!;
        facets=InfrastructureFilters.Values(road,"roads");Check(facets["Direction"]=="One-way" && facets["Tram"]=="Supported" && facets["Trolley"]=="Not supported","Road direction/support filters incorrect");
        var rail=InfrastructureDefinitions.Parse(file,"$INTERNAL_NAME x\n$RAIL_CLASS METRO\n$POWER_MODE INTEGRATED","rails")!;
        Check(InfrastructureFilters.Values(rail,"rails")["Electrified"]=="Yes","Integrated rail power not recognized");
        var utility=InfrastructureDefinitions.Parse(file,"$INTERNAL_NAME x\n$CATEGORY_ELECTRICITY_HIGH_VOLTAGE\n$SUBCATEGORY_UNDERGROUND","electricity")!;
        Check(InfrastructureFilters.Matches(utility,"electricity",new Dictionary<string,string>{{"Voltage","High voltage"},{"Placement","Underground"}}),"Combined utility filters failed");
        InfrastructureDefinitions.Save(folder,item,false);
        Check(File.ReadAllText(file)==Sample.Replace("#$DISABLED","$DISABLED"),"Disable changed unrelated text");
        Check(File.ReadAllBytes(file)[0]==239,"Lost BOM");
        item=InfrastructureDefinitions.Read(folder,"roads").Single();Check(item.Disabled,"Disable not discovered");InfrastructureDefinitions.Save(folder,item,true);
        Check(File.ReadAllText(file)==Sample,"Enable did not restore text");
        try {InfrastructureDefinitions.Save(folder,item,false);throw new Exception("Conflict accepted");}catch(IOException){}
        Check(InfrastructureDefinitions.Parse(file,"$CAPACITY 10","heating")==null,"Profile listed as definition");
        Check(InfrastructureDefinitions.SetEnabled("$INTERNAL_NAME x",false).EndsWith("\n$DISABLED\n"),"Missing flag not added");
        Check(InfrastructureDefinitions.SetEnabled("$DISABLED # note\n$DISABLED\n",true)=="#$DISABLED # note\n#$DISABLED\n","Duplicate disable flags not handled");
        Console.WriteLine("PASS: infrastructure metadata, vehicle lanes/width, toggles, BOM/CRLF/comments, external-write conflict and profile exclusion.");
    }
    internal static int RunFocusedUi(string[] args)
    {
        try
        {
            var output = Path.GetFullPath(Program.Argument(args, "--output") ?? throw new ArgumentException("--output required"));
            Directory.CreateDirectory(output);
            SelfTests.SuppressSteamRefresh = true;
            SelfTests.SuppressRemoteFeeds = true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            RunUi(output);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void RunUi(string output)
    {
        const string mixed = "Mill road", vehicles = "Zinc road", walking = "Arcade path";
        var game = Path.Combine(output, "infrastructure-fixture-" + Guid.NewGuid().ToString("N"));
        var runtime = Path.Combine(game, "WorldOverhaul");
        var settings = Path.Combine(runtime, InjectorConfiguration.SettingsRelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "language=en\nui_mode=asset_creator\nsteam_auto_refresh=0\n");
        ComponentConfigMenuUiTests.SeedCatalogue(runtime, stableExtra: ["test_component"]);
        var binaries = Directory.CreateDirectory(Path.Combine(runtime, "bin-exp"));
        string[] components = ["core", "infrastructure", "test_component"];
        foreach (string component in components)
            File.WriteAllText(Path.Combine(binaries.FullName, "wo_" + component + ".dll"), "Inventory fixture");
        File.WriteAllText(Path.Combine(binaries.FullName, "test_component.menu"), "$FILE \"settings.ini\"\nName\nname=[TEXTBOX]\n");
        File.WriteAllText(Path.Combine(runtime, ExperimentalPackages.FileName), string.Concat(components.Select(component =>
            $"[component.{component}]\nbinary=bin-exp/wo_{component}.dll\nenabled=1\n")));
        string WriteLane(string family, string source, string id, string label, string access, int day)
        {
            var directory = Path.Combine(runtime, "config", "infrastructure", family, source, id);
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, "definition.ini");
            var tile = family == "roads" ? "road" : "pedestrian";
            using (var embedded = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://WorldOverhaul.Injector/assets/infrastructure-content-tiles/{tile}.png")))
            using (var target = File.Create(Path.Combine(directory, "icon.png"))) embedded.CopyTo(target);
            File.Copy(Path.Combine(directory, "icon.png"), Path.Combine(directory, "preview_top.png"));
            File.WriteAllText(file, $"#$DISABLED\n$INTERNAL_NAME {id}\n$NAME_STR \"{label}\"\n$ICON icon.png\n" +
                $"$MAX_DRIVING_SPEED 60\n$MAX_WALKING_SPEED 100\n$LANE\n$WIDTH 3\n$DIRECTION BOTH\n$SUPPORTS {access}\n$LANE_ADD\n");
            File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, day, 12, 0, 0, DateTimeKind.Utc));
            return file;
        }
        WriteLane("roads", "native", "mill", mixed, "ROAD_VEHICLES PEDESTRIANS", 3);
        var vehicleFile = WriteLane("roads", "custom", "zinc", vehicles, "ROAD_VEHICLES", 1);
        WriteLane("footpaths", "native", "arcade", walking, "PEDESTRIANS SERVICE_VEHICLES", 2);
        var original = File.ReadAllText(vehicleFile);
        var window = new MainWindow(game, launcherOnly: true);
        window.Show();
        try
        {
            T Find<T>(string name) where T : Control =>
                window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
            void Click(string name)
            {
                Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            void CheckLaunchBar(string route, bool visible = false)
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var area = Find<Grid>("CreamContentArea");
                var scroll = Find<ScrollViewer>("PageScroll");
                var footer = Find<Border>("PreparationFooter");
                var play = footer.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("play"));
                Check(footer.IsEffectivelyVisible == visible && play.IsEffectivelyVisible == visible,
                    route + " has the wrong launch bar visibility");
                var start = scroll.TranslatePoint(default, area)!.Value.Y;
                var end = start + scroll.Bounds.Height;
                var expectedEnd = visible ? footer.TranslatePoint(default, area)!.Value.Y : area.Bounds.Height;
                Check(Math.Abs(start) < .5 && Math.Abs(end - expectedEnd) < .5 && (!visible || footer.Bounds.Height > 0),
                    route + " did not use all available page height");
            }
            Panel Grid() => Find<Panel>("CatalogueGrid");
            Border Card(string title) => Grid().Children.OfType<Border>().Single(card => AutomationProperties.GetName(card) == title);
            void ExpectCards(params string[] titles)
            {
                WaitFor(() =>
                {
                    var grid = window.GetVisualDescendants().OfType<Panel>().FirstOrDefault(panel => panel.Name == "CatalogueGrid");
                    return grid?.Children.FirstOrDefault()?.Name == "CatalogueCreateCard" &&
                        grid.Children.OfType<Border>().Where(card => card.Name == "CatalogueDefinitionCard")
                            .Select(card => AutomationProperties.GetName(card)).SequenceEqual(titles);
                }, "Expected Create new followed by [" + string.Join(", ", titles) + "]");
            }
            void ToggleType(string tile)
            {
                var button = Find<ToggleButton>("CatalogueType_" + tile);
                Check(Equals(button.Tag, tile), "Wrong settings tile on " + tile + " selector");
                button.IsChecked = button.IsChecked != true;
            }
            void Choose(string name, string value)
            {
                var menu = (MenuFlyout)Find<Button>(name).Flyout!;
                var choice = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, value));
                choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            void Remove(string facet, string value)
            {
                var chip = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == "Remove " + facet + " filter " + value);
                chip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            bool HasEdit(Border card) => card.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "CatalogueEdit");
            ToggleSwitch Enabled(Border card) => card.GetVisualDescendants().OfType<ToggleSwitch>().Single(toggle => toggle.Name == "CatalogueEnabled");

            CheckLaunchBar("Home", visible: true);
            var editLink = Find<Button>("Navigation_edit_definitions");
            var createLink = Find<Button>("Navigation_create_content");
            var content = Find<Border>("NavigationGroup_workshop").GetVisualDescendants().OfType<Button>().ToList();
            Check(editLink.Content as string == "Edit definitions" && content.IndexOf(editLink) + 1 == content.IndexOf(createLink),
                "Edit definitions must appear just above Create content");
            UiAudience.SetCurrentMode(LauncherMode.Player);
            Check(!editLink.IsEffectivelyVisible && !createLink.IsEffectivelyVisible, "Player saw content editing links");
            window.Navigate("edit_definitions");
            CheckLaunchBar("Player cannot enter Edit definitions", visible: true);
            UiAudience.SetCurrentMode(LauncherMode.ContentEditor);
            Check(editLink.IsEffectivelyVisible && !createLink.IsEffectivelyVisible, "Editor needs only Edit definitions");
            Click("Navigation_edit_definitions");
            Click("OpenContentEditors_roads_footpaths");
            Check(editLink.Classes.Contains("selected") && !Find<Button>("Navigation_infrastructure").Classes.Contains("selected"),
                "Opening definitions must keep the correct sidebar link selected");
            UiAudience.SetCurrentMode(LauncherMode.Player);
            CheckLaunchBar("Leaving an editor-only catalogue", visible: true);
            UiAudience.SetCurrentMode(LauncherMode.ContentCreator);
            Check(editLink.IsEffectivelyVisible && createLink.IsEffectivelyVisible, "Creator needs both content editing links");
            window.Navigate("diagnostics");
            CheckLaunchBar("Standalone Diagnostics");
            foreach (string route in new[] { "get_help", "bugreport", "core", "settings", "workshop", "other_components", "infrastructure" })
            {
                Click("Navigation_" + route);
                CheckLaunchBar(route);
                if (route == "other_components") {
                    Click("OpenOtherComponent_test_component");
                    CheckLaunchBar("mod_config_test_component");
                }
            }
            Check(!window.GetVisualDescendants().OfType<Grid>().Any(grid => grid.Name == "InfrastructureContentEditorsGrid"),
                "Definition cards are still on Infrastructure settings");
            Click("Navigation_edit_definitions");
            CheckLaunchBar("Edit definitions");
            Click("OpenContentEditors_roads_footpaths");
            ExpectCards(mixed, walking, vehicles);
            CheckLaunchBar("Roads & Footpaths");
            Click("CatalogueBack");
            Check(Find<Button>("OpenContentEditors_roads_footpaths").IsEffectivelyVisible, "Catalogue Back did not return to Edit definitions");
            CheckLaunchBar("Edit definitions after Back");
            Click("Navigation_home");
            CheckLaunchBar("Home after Back", visible: true);
            Click("Navigation_edit_definitions");
            Click("OpenContentEditors_roads_footpaths");
            ExpectCards(mixed, walking, vehicles);
            Check(Find<CheckBox>("CatalogueShowDisabled").IsChecked == true, "Show disabled must start checked");
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Name is "FilterSpeed" or "FilterWidth"), "Road filters include speed or width");
            foreach (var (title, tile) in new[] { (mixed, "road"), (vehicles, "road"), (walking, "pedestrian") })
            {
                var card = Card(title);
                Check(card.GetVisualDescendants().OfType<Image>().Any(icon => icon.Name == "CatalogueTypeIcon" &&
                    Equals(icon.Tag, tile) && icon.Source != null), "Missing settings icon for " + title);
                foreach (string artwork in new[] { "Icon", "Top view" })
                    Check(card.GetVisualDescendants().OfType<Border>().Any(frame => AutomationProperties.GetName(frame) == artwork &&
                        frame.Child is Image { Source: not null }), "Missing " + artwork + " for " + title);
            }
            ToggleType("road"); ExpectCards(walking);
            Check(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Name is "FilterLanes" or "FilterDirection"),
                "Footpath-only view kept road-only filters");
            ToggleType("pedestrian"); ExpectCards();
            ToggleType("road"); ExpectCards(mixed, vehicles);
            ToggleType("pedestrian"); ExpectCards(mixed, walking, vehicles);

            Choose("FilterAccess", "Allows road vehicles"); ExpectCards(mixed, vehicles);
            Choose("FilterSource", "Native"); ExpectCards(mixed);
            Choose("FilterSource", "Custom"); ExpectCards(mixed, vehicles);
            Remove("Source", "Custom"); ExpectCards(mixed);
            var search = Find<TextBox>("InfrastructureSearch");
            search.Text = "road";
            Remove("Source", "Native"); ExpectCards(mixed, vehicles);
            Remove("Access", "Allows road vehicles"); ExpectCards(mixed, vehicles);
            Check(search.Text == "road", "Removing a filter cleared the search");
            search.Text = "";
            Choose("FilterAccess", "Allows pedestrians"); ExpectCards(mixed, walking);
            Choose("FilterAccess", "Allows road vehicles"); ExpectCards(mixed);
            Choose("FilterAccess", "Allows road vehicles"); ExpectCards(mixed, walking);
            Remove("Access", "Allows pedestrians"); ExpectCards(mixed, walking, vehicles);
            Choose("FilterSource", "Workshop"); ExpectCards();
            Remove("Source", "Workshop"); ExpectCards(mixed, walking, vehicles);
            search.Text = "no matching definition"; ExpectCards();
            Find<Button>("CatalogueCreateCard").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitFor(() => window.OwnedWindows.OfType<NewContentDialog>().Any(), "Create new did not open the template chooser");
            var chooser = window.OwnedWindows.OfType<NewContentDialog>().Single();
            Check(chooser.GetVisualDescendants().OfType<Panel>().Single(panel => panel.Name == "NewContentTemplates")
                .Children.Count == 3, "Text search hid templates from Create new");
            chooser.Close();
            ExpectCards();
            search.Text = ""; ExpectCards(mixed, walking, vehicles);

            Choose("CatalogueSort", "Last edited"); ExpectCards(vehicles, walking, mixed);
            Choose("CatalogueSort", "Name"); ExpectCards(walking, mixed, vehicles);
            Choose("CatalogueSort", "Name"); ExpectCards(vehicles, mixed, walking);

            var cardToDisable = Card(vehicles);
            Check(HasEdit(cardToDisable), "Enabled card is missing Edit");
            Enabled(cardToDisable).IsChecked = false;
            WaitFor(() => !HasEdit(Card(vehicles)), "Disabled card kept its Edit button");
            var feedback = Find<TextBlock>("PageActionFeedback");
            Check(feedback.IsEffectivelyVisible && feedback.Text?.Contains(vehicles) == true,
                "Saving with the launch bar hidden lost the definition's status message");
            var disabled = Card(vehicles);
            Check(Enabled(disabled).IsEnabled && Enabled(disabled).IsChecked == false, "Disabled card cannot be re-enabled");
            Check(File.ReadAllText(vehicleFile) == original.Replace("#$DISABLED", "$DISABLED"), "Disable changed unexpected file content");
            Find<CheckBox>("CatalogueShowDisabled").IsChecked = false; ExpectCards(mixed, walking);
            window.Navigate("infrastructure");
            window.Navigate("infra_edit_roads_footpaths");
            ExpectCards(mixed, walking);
            Check(Find<CheckBox>("CatalogueShowDisabled").IsChecked == false, "Returning to the catalogue lost Show disabled and sort preferences");
            Find<CheckBox>("CatalogueShowDisabled").IsChecked = true; ExpectCards(vehicles, mixed, walking);
            using (var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1200, 900), new Vector(96, 96)))
            {
                bitmap.Render(window);
                bitmap.Save(Path.Combine(output, "infrastructure.png"));
            }
            Enabled(Card(vehicles)).IsChecked = true;
            WaitFor(() => HasEdit(Card(vehicles)), "Edit did not return when re-enabled");
            Check(File.ReadAllText(vehicleFile) == original, "Enable did not restore the original definition");
            var fenceRoot = Path.Combine(runtime, "config", "infrastructure", "fences", "custom");
            window.Navigate("infra_fences");
            ExpectCards();
            for (int n = 0; n <= InfrastructureDefinitions.PageSize; n++)
            {
                var dir = Path.Combine(fenceRoot, n.ToString());
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "definition.ini"), $"$INTERNAL_NAME fence_{n}\n$NAME_STR \"Fence {n:D2}\"\n");
            }
            window.Navigate("infra_fences");
            Choose("CatalogueSort", "Name");
            var firstPage = Enumerable.Range(0, InfrastructureDefinitions.PageSize).Select(n => $"Fence {n:D2}").ToArray();
            ExpectCards(firstPage);
            window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Next"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectCards($"Fence {InfrastructureDefinitions.PageSize:D2}");
            Find<TextBox>("InfrastructureSearch").Text = "Fence 02";
            ExpectCards("Fence 02");
            CheckLaunchBar("Fences");
            Console.WriteLine("PASS: Home-only launch bar, full-height support, component, settings, Workshop and catalogue pages, and Home restoration.");
            Console.WriteLine("PASS: combined road catalogue, artwork, type/access/source/search filters, sorting, create card, disabled visibility and persisted enable switch.");
        }
        finally { window.Close(); }
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(10))
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            Thread.Sleep(10);
        }
        throw new InvalidOperationException(message);
    }
}
