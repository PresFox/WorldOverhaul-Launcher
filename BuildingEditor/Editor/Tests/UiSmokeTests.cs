using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Roads;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>
/// The six UI checks behind <c>--ui-smoke-test &lt;dir&gt;</c>. Each prints one <c>PASS ui.*</c> /
/// <c>FAIL ui.*</c> line; the caller prints the tally. The session is headless but uses real Skia
/// drawing (<c>UseHeadlessDrawing = false</c>), so the screenshots are a real rendering of the window.
/// </summary>
internal static partial class UiSmokeTests
{
    const string BuildingRelative = @"workshop_wip\9000000042\two_floor_test";
    const int TotalChecks = 44;

    static readonly string[] NamedControls =
    {
        "ToolBar", "StatusBar", "WireToggle", "GridToggle", "LabelsToggle", "EffectsToggle",
        "CutSlider", "CutValue", "SidePanel", "StatusPath", "StatusPick", "StatusGl", "ViewportHost",
        "AppTitle", "ModeDock", "MenuButton", "ModeBar", "ModeBuilding", "ModeMesh", "ModeConnections",
        "ModeAssembly", "ModeRouting", "ModeConstruction", "ModeStorage", "ModeEffects", "ModeEditIni", "StatusMode",
        "PanelHost", "BuildingPanel", "ModeCardHost", "MeshesPanel", "TextPanel", "RoadsPanel", "ProblemsDock",
    };

    static readonly Regex FourDecimals = new(@"^-?\d+\.\d{4}$", RegexOptions.Compiled);

    public static int Run(string outputDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputDirectory);
        int passed = 0, failed = 0;
        void Report(string name, Action body)
        {
            try
            {
                body();
                Console.WriteLine($"PASS {name}");
                passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL {name}: {ex.Message}");
                failed++;
            }
        }

        // The smoke test must never write into the real game: build a throwaway game root in temp
        // with a copy of the fixture, open the window on that copy and delete it when done. Every
        // check below reads and writes only this temp copy.
        string tempRoot = Path.Combine(Path.GetTempPath(), "building-editor-ui", Guid.NewGuid().ToString("N"));
        string gameRoot = tempRoot;
        string building = Path.Combine(GameRoot.MediaRoot(tempRoot), BuildingRelative);
        // The D2 fixture for the screenshot lives beside the output directory, never under the game.
        string fixtureDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputDirectory))!, "road-fixture");
        string realBuilding = "";
        string realRoot = "";
        EditorWindow window;
        try
        {
            realRoot = GameRoot.Discover();
            realBuilding = Path.Combine(GameRoot.MediaRoot(realRoot), BuildingRelative);
            CopyFixture(realBuilding, building);
            var builder = (BuildingEditorTests.HeadlessAppBuilder
                ?? throw new InvalidOperationException(
                    "BuildingEditorTests.HeadlessAppBuilder is not set; run --ui-smoke-test through the App host so Skia and the Fluent theme are available."))();
            builder.UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            window = new EditorWindow(new EditorEnvironment(gameRoot), BuildingStore.LocationOf(building, gameRoot),
                startGameRenderer: false);
            window.Show();
            Dispatcher.UIThread.RunJobs();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL ui.open: could not start the headless editor: {ex.GetType().Name}: {ex.Message}");
            Console.WriteLine("FAIL ui.islands.border: editor unavailable");
            Console.WriteLine("FAIL ui.routing.sidecar: editor unavailable");
            Console.WriteLine("FAIL ui.routing.bay-inspection: editor unavailable");
            Console.WriteLine("FAIL ui.routing.legacy-edit: editor unavailable");
            Console.WriteLine("FAIL ui.worldlight: editor unavailable");
            foreach (var name in new[] { "ui.toggles", "ui.fit", "ui.layout", "ui.theme", "ui.modes", "ui.menu", "ui.mesh.select", "ui.mesh.transform", "ui.mesh.panel", "ui.screenshot", "ui.open.dialog", "ui.open.native", "ui.open.workshop", "ui.open.dirty", "ui.spatial.fixture", "ui.spatial.place", "ui.spatial.connection", "ui.spatial.assembly", "ui.spatial.save", "ui.spatial.underground", "ui.keys", "ui.edit.name", "ui.edit.add", "ui.edit.text", "ui.edit.problems", "ui.edit.save", "ui.edit.close", "ui.roads.tools", "ui.roads.draw", "ui.roads.curve", "ui.roads.snap", "ui.roads.edit", "ui.roads.panel", "ui.roads.remove", "ui.roads.save", "ui.import.obj", "ui.close" })
                Console.WriteLine($"FAIL {name}: the editor never opened");
            Console.WriteLine($"0/{TotalChecks} checks, {TotalChecks} failed, 0 skipped");
            TryDeleteTempRoot(tempRoot);
            return 1;
        }

        try
        {
            Report("ui.open", () => CheckOpen(window, building, gameRoot));
            Report("ui.toggles", () => CheckToggles(window));
            Report("ui.fit", () => CheckFit(window));
            Report("ui.viewport.input", () => CheckViewportInput(window));
            Report("ui.layout", () => CheckLayout(window));
            Report("ui.theme", () => CheckTheme(window, realRoot));
            Report("ui.modes", () => CheckModes(window));
            Report("ui.menu", () => CheckMenu(window));
            Report("ui.islands.border", () => CheckBorderIsland(gameRoot));
            Report("ui.mesh.select", () => CheckMeshSelect(window));
            Report("ui.mesh.transform", () => CheckMeshTransform(window));
            Report("ui.mesh.panel", () => CheckTransformPanel(window, realBuilding, building));
            Report("ui.screenshot", () => CheckScreenshot(window, outputDirectory));
            Report("ui.open.dialog", () => CheckOpenDialog(realRoot));
            Report("ui.open.native", () => CheckOpenNative(realRoot));
            Report("ui.open.workshop", () => CheckOpenWorkshop(realRoot));
            Report("ui.open.dirty", () => CheckOpenDirty(window, building, gameRoot));
            Report("ui.spatial.fixture", () => CheckSpatialFixture(window));
            Report("ui.spatial.place", () => CheckSpatialPlace(window, outputDirectory));
            Report("ui.spatial.connection", () => CheckSpatialConnection(window));
            Report("ui.spatial.assembly", () => CheckSpatialAssembly(window));
            Report("ui.spatial.save", () => CheckSpatialSave(window, gameRoot));
            Report("ui.spatial.underground", () => CheckSpatialUnderground(window));
            Report("ui.keys", () => CheckKeys(window));
            Report("ui.edit.name", () => CheckEditName(window));
            Report("ui.edit.add", () => CheckEditAdd(window));
            Report("ui.edit.text", () => CheckEditText(window));
            Report("ui.edit.problems", () => CheckEditProblems(window));
            Report("ui.edit.save", () => CheckEditSave(window, gameRoot));
            Report("ui.edit.close", () => CheckEditClose(window));
            Report("ui.roads.tools", () => CheckRoadsTools(window));
            Report("ui.roads.draw", () => CheckRoadsDraw(window));
            Report("ui.roads.curve", () => CheckRoadsCurve(window));
            Report("ui.roads.snap", () => CheckRoadsSnap(window));
            Report("ui.roads.edit", () => CheckRoadsEdit(window));
            Report("ui.roads.panel", () => CheckRoadsPanel(window));
            Report("ui.roads.remove", () => CheckRoadsRemove(window));
            Report("ui.roads.save", () => CheckRoadsSave(window, realBuilding, fixtureDirectory));
            Report("ui.import.obj", () => CheckImportObj(window, building));
            Report("ui.close", () => CheckClose(realBuilding, gameRoot));
            // These checks use their own top-level windows. Give them fresh fixtures after
            // finishing the main window's pointer checks so they cannot steal input focus.
            Report("ui.routing.sidecar", () =>
            {
                string source = Path.Combine(GameRoot.MediaRoot(gameRoot), "workshop_wip", "9000000043", "sidecar_source");
                CopyFixture(realBuilding, source, includeXml: false);
                CheckGraphSidecar(source, gameRoot);
                if (File.Exists(BuildingGraphNative.LibraryPath(realRoot)))
                    CheckInfrastructurePreview(source, gameRoot, realRoot);
            });
            Report("ui.routing.bay-inspection", () =>
            {
                string routingFixture = Path.Combine(gameRoot, "bay-inspection", "source");
                CopyFixture(realBuilding, routingFixture);
                CheckBayInspection(routingFixture, gameRoot, outputDirectory);
            });
            Report("ui.routing.legacy-edit", () => CheckLegacyGraphEditing(realBuilding, gameRoot));
            Report("ui.worldlight", () => CheckWorldLight(window, realRoot, realBuilding, gameRoot, outputDirectory));
        }
        finally
        {
            window.ConfirmDiscard = () => Task.FromResult(true);
            try { window.Close(); } catch { }
            Dispatcher.UIThread.RunJobs();
            TryDeleteTempRoot(tempRoot);
        }

        Console.WriteLine($"{passed}/{TotalChecks} checks, {failed} failed, 0 skipped");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Copies the fixture folder (building.ini, renderconfig.ini, the NMF, the MTL and the
    /// DDS plus its other side files) into a temp game root so the smoke test can edit and save
    /// without touching the real game.</summary>
    static void CopyFixture(string sourceFolder, string destFolder, bool includeXml = true)
    {
        Directory.CreateDirectory(destFolder);
        foreach (string file in Directory.GetFiles(sourceFolder))
            if (includeXml || !Path.GetExtension(file).Equals(".xml", StringComparison.OrdinalIgnoreCase))
                File.Copy(file, Path.Combine(destFolder, Path.GetFileName(file)), overwrite: true);
    }

    static void TryDeleteTempRoot(string tempRoot)
    {
        try { Directory.Delete(tempRoot, recursive: true); }
        catch (Exception ex) { Console.WriteLine($"NOTE: could not delete temp smoke-test root {tempRoot}: {ex.Message}"); }
    }

    static void CheckOpen(EditorWindow window, string building, string gameRoot)
    {
        WaitUntil(() => window.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "the building did not load within 20 s");
        // Headless has no OpenGL: the viewport must report no GL, and the host's 2 s watchdog that
        // raises the "no 3D preview" banner must be armed. (The banner text itself appears only once
        // that DispatcherTimer fires, and DispatcherTimers never fire in a raw SetupWithoutStarting
        // headless session — so the armed state plus "no GL" is what the smoke test can observe here.)
        Check.Require(!window.Host.Viewport.IsGlReady, "the viewport must report no OpenGL in headless mode");
        Check.Require(window.Host.IsWatchdogActive, "the no-OpenGL watchdog must be armed so the banner can appear");

        // Labels are off by default since UI-R18-C (the user's request of 2026-09-24 — "Also, set
        // labels off by default"): the toggle is unchecked and the overlay draws no node label.
        Check.Require(Find<ToggleButton>(window, "LabelsToggle").IsChecked != true, "the Labels toggle must start off");
        Check.Require(!window.Host.Overlay.ShowLabels, "the node labels must start hidden");

        var loaded = BuildingStore.Load(building, gameRoot);
        int expectedLines = System.IO.File.ReadAllLines(loaded.IniPath).Length;
        Check.Require(LineCount(loaded.IniText) == expectedLines, "the fixture line count could not be read consistently");

        window.SetMode(WorkspaceMode.Mesh);
        Dispatcher.UIThread.RunJobs();
        // The Meshes panel is two titled model cards over the total line since UI-R16 (no mesh list).
        Check.Equal(Path.GetFileName(loaded.ModelPath), Find<TextBlock>(window, "MainModelName").Text,
            "the Main model card names the building's model file");
        Check.Equal("4 nodes", Find<TextBlock>(window, "MainModelNodes").Text, "the Main model card counts the fixture's nodes");
        Check.Equal("no model", Find<TextBlock>(window, "UndergroundModelName").Text, "the fixture declares no underground model");

        window.SetMode(WorkspaceMode.EditIni);
        Dispatcher.UIThread.RunJobs();
        var textBox = Find<TextBox>(window, "TextBox");
        Check.Equal(expectedLines, LineCount(textBox.Text), "Text panel holds the fixture's line count");
    }

    sealed class KeyProbe : IViewportInputHandler
    {
        internal int Calls { get; private set; }
        public bool OnKeyDown(Key key, KeyModifiers modifiers) { Calls++; return true; }
        public bool OnPointerPressed(ViewportPointerEvent e) => false;
        public bool OnPointerMoved(ViewportPointerEvent e) => false;
        public bool OnPointerReleased(ViewportPointerEvent e) => false;
        public bool OnWheel(ViewportPointerEvent e, float delta) => false;
    }

    static void WithGraphFixture(string building, string gameRoot, Action<EditorWindow, BuildingLocation, string> check)
    {
        var fixture = Path.Combine(Path.GetDirectoryName(building)!, "graph_smoke");
        CopyFixture(building, fixture);
        const string xml = """
            <buildingGraph format="1" building="graph_smoke" source="authored">
              <levels><level id="ground" height="0"/></levels>
              <doors><door index="0" use="both" x="0" y="0" z="-10" dirX="0" dirZ="-1"/></doors>
              <places>
                <place id="garage.0" node="left" arrival="noflip" departure="flip" facingX="0" facingZ="1">
                  <stop x="-5" y="0" z="5"/><turn x="-5" y="0" z="2"/>
                </place>
                <place id="service.0" node="right" arrival="flip" departure="noflip" facingX="1" facingZ="0">
                  <stop x="5" y="0" z="5"/><turn x="2" y="0" z="5"/>
                </place>
              </places>
              <nodes>
                <node id="in" role="door-in" door="0" x="1" y="0" z="-10"/>
                <node id="out" role="door-out" door="0" x="-1" y="0" z="-10"/>
                <node id="aisle" role="split" x="1" y="0" z="-1"/>
                <node id="left" role="place" place="garage.0" x="-5" y="0" z="5"/>
                <node id="right" role="place" place="service.0" x="5" y="0" z="5"/>
              </nodes>
              <lanes>
                <lane id="shared" from="in" to="aisle"/>
                <lane id="left-in" from="aisle" to="left"/><lane id="right-in" from="aisle" to="right"/>
                <lane id="left-out" from="left" to="out"><point x="-8" y="0" z="-3"/></lane>
                <lane id="right-out" from="right" to="out"/>
              </lanes>
            </buildingGraph>
            """;
        string graphFile = Path.Combine(fixture, "graph_smoke.graph.xml");
        File.WriteAllText(graphFile, xml);
        var initial = BuildingStore.LocationOf(fixture, gameRoot);
        var iniBeforeOpen = File.ReadAllBytes(initial.IniPath);
        var graphBeforeOpen = File.ReadAllBytes(graphFile);
        var editor = new EditorWindow(new EditorEnvironment(gameRoot), initial, startGameRenderer: false);
        editor.Show();
        try
        {
            WaitUntil(() => editor.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "opening graph fixture");
            Check.Require(File.ReadAllBytes(initial.IniPath).SequenceEqual(iniBeforeOpen) &&
                File.ReadAllBytes(graphFile).SequenceEqual(graphBeforeOpen), "Opening the graph must preserve both source files");
            check(editor, initial, graphFile);
        }
        finally
        {
            editor.Close();
            Dispatcher.UIThread.RunJobs();
            TryDeleteTempRoot(fixture);
        }
    }

    static void CheckInfrastructurePreview(string building, string gameRoot, string installedRoot)
    {
        string library = BuildingGraphNative.LibraryPath(gameRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        File.Copy(BuildingGraphNative.LibraryPath(installedRoot), library);
        string fixture = Path.Combine(Path.GetDirectoryName(building)!, "fixture_garage");
        CopyFixture(building, fixture, includeXml: false);
        var location = BuildingStore.LocationOf(fixture, gameRoot);
        string xml = Path.Combine(fixture, "wo_enhanced_graph.xml");
        File.WriteAllText(xml, InfrastructureGraphTests.Authored);
        var ini = File.ReadAllText(location.IniPath);
        File.WriteAllText(location.IniPath, "$INFRASTRUCTURE.ENHANCED_GRAPH wo_enhanced_graph.xml\n" + ini);
        var editor = new EditorWindow(new EditorEnvironment(gameRoot), location, startGameRenderer: false);
        editor.Show();
        try
        {
            WaitUntil(() => editor.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "opening Infrastructure graph");
            var formats = Find<ComboBox>(editor, "RoutingFormat");
            var view = editor.Host.Viewport;
            var status = Find<TextBlock>(editor, "VehicleGraphStatus");
            ClickRoutingButton(editor);
            Check.Require(formats.SelectedItem as string == "Enhanced graph" &&
                view.DisplayedOverlay?.Quads.Count > 10 && !view.HasUnassignedRoutingLanes,
                $"Infrastructure lanes and ramp are visible. {status.Text}");
            Find<ComboBox>(editor, "RoutingVehicleBay").SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Check.Require(view.DisplayedOverlay?.Quads.Count > 10 && File.ReadAllText(xml) == InfrastructureGraphTests.Authored &&
                !File.Exists(BuildingGraphSidecar.CanonicalLegacyPath(location.IniPath)),
                "Bay selection retains native lanes and inspection leaves authored files alone");

            var other = BuildingStore.LocationOf(building, gameRoot);
            File.WriteAllText(other.IniPath, "$TYPE_PARKING\n" + System.Text.Encoding.UTF8.GetString(InfrastructureGraphTests.Definition));
            Check.Require(editor.OpenLocationAsync(other).GetAwaiter().GetResult(), "Open the INI-only building");
            WaitUntil(() => editor.Session?.Building.Location == other, TimeSpan.FromSeconds(20), "opening INI preview");
            editor.SetMode(WorkspaceMode.Routing);
            formats.SelectedItem = "Infrastructure preview";
            Dispatcher.UIThread.RunJobs();
            Check.Require(view.ViewingRoutingGraph && view.DisplayedOverlay?.Handles.Count > 0 &&
                status.Text?.Contains("1 vehicle bay") == true && editor.Session?.IsDirty == false,
                $"Infrastructure preview converts a draft without editing it. {status.Text}");
        }
        finally
        {
            editor.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void CheckGraphSidecar(string building, string gameRoot)
    {
        WithGraphFixture(building, gameRoot, (editor, initial, graphFile) =>
        {
            var view = editor.Host.Viewport;
            var iniBytes = File.ReadAllBytes(initial.IniPath);
            var graphBytes = File.ReadAllBytes(graphFile);
            var status = Find<TextBlock>(editor, "VehicleGraphStatus");
            Check.Require(view.ViewingRoutingGraph && editor.Mode == WorkspaceMode.Routing, $"Graph did not open: {status.Text}");
            var guides = view.DisplayedOverlay;
            Check.Require(guides?.Quads.Count > 0, "Graph ribbons are available after opening");
            var legacy = Find<Control>(editor, "LegacyRoadsPanel");
            var show = Find<CheckBox>(editor, "ShowVehicleGraph");
            var probe = new KeyProbe();
            view.InputHandler = probe;
            void KeyPress() => view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F8, Source = view });
            KeyPress();
            show.IsChecked = false;
            KeyPress();
            Check.Require(view.ViewingRoutingGraph && view.DisplayedOverlay == null && !legacy.IsVisible && probe.Calls == 0,
                "Hiding the read-only graph also hides legacy guides and keeps legacy inputs inactive");
            show.IsChecked = true;
            Check.Require(ReferenceEquals(guides, view.DisplayedOverlay), "Toggling visibility restores the same geometry");
            view.Camera.Target = new Vector3(57, 14, -51);
            Find<Button>(editor, "FitVehicleGraph").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check.Near(view.RoutingBounds.Center, view.Camera.Target, .001f, "Fit frames graph extents");
            editor.SetMode(WorkspaceMode.Building);
            KeyPress();
            Check.Require(!view.ViewingRoutingGraph && probe.Calls == 1, "Leaving Routing restores the input handler");
            editor.SetMode(WorkspaceMode.Routing);
            Check.Require(view.ViewingRoutingGraph && view.DisplayedOverlay?.Quads.Count > 0, "Re-entering Routing restores the graph");
            Check.Require(editor.Session?.IsDirty == false && !editor.IsModelDirty, "Inspecting a graph leaves the building clean");
            Check.Require(File.ReadAllBytes(graphFile).SequenceEqual(graphBytes) && File.ReadAllBytes(initial.IniPath).SequenceEqual(iniBytes),
                "Viewing the graph preserves the XML and INI bytes");

            var formats = Find<ComboBox>(editor, "RoutingFormat");
            Check.Equal("Enhanced graph", formats.SelectedItem?.ToString(), "Enhanced-only buildings initially show their authored lanes");
            ClickRoutingButton(editor);
            Check.Require(File.Exists(Path.Combine(initial.Folder, "wo_legacy_graph.xml")) &&
                formats.SelectedItem?.ToString() == "Legacy routing" && view.DisplayedOverlay?.Handles.Count > 0,
                "The explicit Routing click creates and selects the legacy graph even when an enhanced graph was open");
            formats.SelectedItem = "Enhanced graph";
            Dispatcher.UIThread.RunJobs();
            Check.Require(view.DisplayedOverlay?.Quads.Count > 0 && File.ReadAllBytes(graphFile).SequenceEqual(graphBytes),
                "Selecting enhanced routing restores its original road ribbons and leaves its XML untouched");

            void Open(BuildingLocation location)
            {
                var previous = editor.Session;
                Check.Require(editor.OpenLocationAsync(location).GetAwaiter().GetResult(), "Building switch accepted");
                WaitUntil(() => editor.Session != previous && editor.Session?.Building.Location == location,
                    TimeSpan.FromSeconds(20), "switching graph sidecar fixtures");
                editor.SetMode(WorkspaceMode.Routing);
            }
            Open(BuildingStore.LocationOf(building, gameRoot));
            var iniRouting = Find<Control>(editor, "LegacyRoutingPanel");
            Check.Require(view.ViewingRoutingGraph && iniRouting.IsVisible && !legacy.IsVisible &&
                view.DisplayedOverlay?.Handles.Count > 0, "Opening an INI-only building displays its legacy door markers");
            Open(initial);
            Check.Require(iniRouting.IsVisible && formats.SelectedItem?.ToString() == "Legacy routing", "Reopening with both files selects legacy routing");
            formats.SelectedItem = "Enhanced graph";
            ClickRoutingButton(editor);
            Check.Require(formats.SelectedItem?.ToString() == "Enhanced graph" && view.DisplayedOverlay?.Quads.Count > 0,
                "Opening Routing again respects the user's explicit enhanced selection when both files already exist");
            Open(BuildingStore.LocationOf(building, gameRoot));
            File.WriteAllText(graphFile, "<buildingGraph format=\"bogus\"/>");
            Open(initial);
            Check.Require(iniRouting.IsVisible && !legacy.IsVisible && view.DisplayedOverlay?.Quads.Count == 0 &&
                status.Text?.Contains(Path.GetFileName(graphFile), StringComparison.OrdinalIgnoreCase) == true,
                "Invalid enhanced XML reports the filename and leaves the INI's legacy markers available");
        });
    }

    static void CheckLegacyGraphEditing(string source, string gameRoot)
    {
        CheckRoutingClickOnReadOnlyBuilding(source, gameRoot);
        string folder = Path.Combine(GameRoot.MediaRoot(gameRoot), "workshop_wip", "legacy_routing");
        CopyFixture(source, folder, includeXml: false);
        var location = BuildingStore.LocationOf(folder, gameRoot);
        var fixture = BuildingDocument.Parse(BuildingText.Decode(File.ReadAllBytes(location.IniPath)), BuildingSchema.Load());
        fixture = fixture.InsertLines(GraphModel.AppendIndex(fixture),
            ["$VEHICLE_PARKING -8 0 2 -8 0 5", "$VEHICLE_PARKING_PERSONAL 8 0 2 8 0 5"]);
        File.WriteAllBytes(location.IniPath, fixture.Text.Encode());
        var xml = Path.Combine(folder, "legacy_routing.legacy.xml");
        var snapshot = LegacyGraphCodec.FromIni(location.IniPath);
        File.WriteAllBytes(xml, LegacyGraphCodec.Write(snapshot));
        const string authoredSource = "CONNECTION_ROAD authored door";
        const double authoredX = -18.9999997; // INI x = -19, equal within native serialization precision.
        var authored = XDocument.Load(xml);
        var xmlDoor = authored.Root!.Element("doors")!.Elements("door").Single();
        xmlDoor.SetAttributeValue("src", authoredSource);
        xmlDoor.SetAttributeValue("x", authoredX);
        authored.Save(xml);
        var originalTime = new DateTime(2020, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(xml, originalTime);
        var editor = new EditorWindow(new EditorEnvironment(gameRoot), location, startGameRenderer: false);
        editor.Show();
        try
        {
            WaitUntil(() => editor.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "opening the legacy routing fixture");
            var session = editor.Session ?? throw new Exception("No editing session for the legacy building");
            bool ShowsAuthoredDoor() => session.LegacyGraph?.Doors.Single() is { } door &&
                door.Source == authoredSource && Math.Abs(door.Center.X - authoredX) < 1e-10;
            Check.Require(!session.LegacyGraphConflict && ShowsAuthoredDoor(), "Agreeing XML supplies the door's exact coordinates and authored source");
            session.Apply(session.Document.InsertLines(0, ["// Temporary text change"]), "Unrelated text");
            Check.Require(ShowsAuthoredDoor(), "An unrelated INI edit preserves the XML source and precision");
            session.Undo();
            Check.Require(!session.IsDirty && ShowsAuthoredDoor(), "Undo restores a clean document with the same XML source");
            Check.Require(editor.Mode == WorkspaceMode.Routing && editor.Host.Viewport.DisplayedOverlay?.Handles.Count > 0,
                "A package with legacy XML opens the records and displays its door on the building");
            ClickRoutingButton(editor);
            Check.Require(File.GetLastWriteTimeUtc(xml) == originalTime && !File.Exists(Path.Combine(folder, "wo_legacy_graph.xml")) &&
                BuildingGraphSidecar.FindLegacy(location.IniPath) == xml,
                "The Routing button uses the earlier named sidecar without rewriting it or creating a duplicate");
            ForceLayout(editor);
            var view = editor.Host.Viewport;
            string Pick(GraphPoint p, RawInputModifiers keys = RawInputModifiers.None, float lift = .04f)
            {
                var projected = view.ToScreen(new Vector3((float)p.X, (float)p.Y + lift, (float)p.Z))
                    ?? throw new Exception("The fitted legacy record is outside the camera");
                var target = view.TranslatePoint(new Point(projected.X, projected.Y), editor)
                    ?? throw new Exception("Legacy viewport is detached");
                editor.MouseMove(target, keys);
                Dispatcher.UIThread.RunJobs();
                var hit = editor.InputHitTest(target) as Visual;
                string path = hit == null ? "nothing" : string.Join(" > ", hit.GetSelfAndVisualAncestors()
                    .OfType<Control>().Select(c => c.Name ?? c.GetType().Name));
                editor.MouseDown(target, MouseButton.Left, keys);
                editor.MouseUp(target, MouseButton.Left, keys);
                Dispatcher.UIThread.RunJobs();
                return $"At {p} / {target} hit {path}. " +
                    $"Feedback: {Find<TextBlock>(editor, "LegacyFeedback").Text}. " +
                    $"Placement: {Find<TextBlock>(editor, "LegacyPlacementHint").Text}.";
            }
            Pick(snapshot.Doors.Single().Center);
            Check.Require(Find<ComboBox>(editor, "LegacyRecordType").SelectedIndex == 0 &&
                Find<ComboBox>(editor, "LegacyRecord").SelectedIndex == 0 && !session.IsDirty,
                "Clicking the door marker selects its record without modifying either definition");
            Pick(snapshot.Bays[0].Stop);
            Pick(snapshot.Bays[1].Stop, RawInputModifiers.Shift);
            Check.Require(view.SelectedLegacyBayIndices.SetEquals([0, 1]) &&
                Find<ComboBox>(editor, "LegacyRecord").PlaceholderText == "2 bays selected",
                "Shift-clicking another bay includes both parking records in the viewport selection");
            void ClickButton(string name)
            {
                var button = Find<Button>(editor, name);
                Check.Require(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, $"{name} must be accessible: " +
                    string.Join("; ", session.Problems.Where(p => p.Level == ProblemLevel.Error).Select(p => $"{p.Token} {p.Message}")));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            void AddPoint(string x)
            {
                ClickButton("LegacyAddRecord");
                Find<TextBox>(editor, "LegacyPositionX").Text = x;
                ClickButton("LegacyApplyRecord");
            }
            int beforeRemoval = session.History.Labels.Count;
            ClickButton("LegacyDeleteSelectedBays");
            Check.Require(session.LegacyGraph!.Bays.Count == 0 && session.History.Labels.Count == beforeRemoval + 1,
                "The remove-selection button deletes both selected bays in one undoable edit");
            ClickButton("UndoButton");
            Check.Require(session.LegacyGraph!.Bays.SequenceEqual(snapshot.Bays) && !session.IsDirty,
                "Undoing the group removal restores both authored bays");
            var categories = Find<ComboBox>(editor, "LegacyRecordType");
            categories.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            AddPoint("2.25");
            AddPoint("4.75");
            Check.Require(session.LegacyGraph!.Points.Select(p => p.Position.X).SequenceEqual([2.25, 4.75]),
                "Both points can be created through the routing controls");
            ClickButton("LegacyMoveEarlier");
            Check.Require(session.LegacyGraph!.Points.Select(p => p.Position.X).SequenceEqual([4.75, 2.25]),
                "Moving the selected point earlier changes the traversal order");
            Find<TextBox>(editor, "LegacyPositionX").Text = "5.5";
            ClickButton("LegacyApplyRecord");
            ClickButton("LegacyDeleteRecord");
            Check.Equal(2.25, session.LegacyGraph!.Points.Single().Position.X, "Remove deletes the selected point");
            session.Undo();
            Find<CheckBox>(editor, "LegacyNotFlip").IsChecked = true;
            Check.Require(ShowsAuthoredDoor(), "Editing a routing field retains the other XML records' authored source and precision");
            ClickButton("SaveButton");
            WaitUntil(() => !session.IsDirty, TimeSpan.FromSeconds(5), "saving the edited legacy records");
            var stored = LegacyGraphCodec.Load(xml);
            Check.Require(stored.NotFlip && stored.Points.Select(p => p.Position.X).SequenceEqual([5.5, 2.25]) &&
                stored.Doors.Single().Source == authoredSource && stored.RoutingEquals(LegacyGraphCodec.FromIni(location.IniPath)),
                "The editor saves the selected rule and the edited point order to both files");
            CheckViewportPlacement(editor, session, ClickButton, p => Pick(p, lift: 0), xml);
        }
        finally
        {
            editor.ConfirmDiscard = () => Task.FromResult(true);
            editor.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void CheckViewportPlacement(EditorWindow editor, EditorSession session, Action<string> click,
        Func<GraphPoint, string> place, string xml)
    {
        LegacyGraphSnapshot Graph() => session.LegacyGraph ?? throw new Exception("Missing editable legacy routing");
        static void At(GraphPoint expected, GraphPoint actual, string label) =>
            Check.Near(new Vector3((float)expected.X, (float)expected.Y, (float)expected.Z),
                new Vector3((float)actual.X, (float)actual.Y, (float)actual.Z), .18f, label);
        var baseline = Graph();
        int history = session.History.Labels.Count;
        var stop = new GraphPoint(-4, 2, 7);
        var turn = new GraphPoint(-3, 3, 10);
        click("LegacyPlaceBay");
        place(stop);
        Check.Require(baseline.RoutingEquals(Graph()) && session.History.Labels.Count == history,
            "The first bay click previews the stop with no half-finished record in history");
        HeadlessWindowExtensions.KeyPressQwerty(editor, PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        place(turn);
        Check.Require(baseline.RoutingEquals(Graph()) && !session.IsDirty, "Escape cancels the draft bay and releases the viewport");

        click("LegacyPlaceBay");
        Find<TextBox>(editor, "LegacyPositionY").Text = "2";
        Find<TextBox>(editor, "LegacySecondY").Text = "3";
        Dispatcher.UIThread.RunJobs();
        place(stop);
        place(turn);
        Check.Equal(baseline.Bays.Count + 1, Graph().Bays.Count, "Two viewport clicks add one bay");
        At(stop, Graph().Bays[^1].Stop, "First pick is the bay's stopping point");
        At(turn, Graph().Bays[^1].Turn, "Second pick is the bay's turning point");
        Check.Equal(history + 1, session.History.Labels.Count, "The complete bay is one undo step");
        var newTurn = new GraphPoint(-5, 3, 11);
        click("LegacyPickSecond");
        place(newTurn);
        At(stop, Graph().Bays[^1].Stop, "Moving the turn retains the bay stop");
        At(newTurn, Graph().Bays[^1].Turn, "The turn moves to the picked position");
        click("UndoButton");
        At(turn, Graph().Bays[^1].Turn, "Undo brings the previous bay endpoint back");
        click("RedoButton");
        At(newTurn, Graph().Bays[^1].Turn, "Redo restores the moved endpoint");

        var doorCenter = new GraphPoint(4, 0, 9);
        var doorInner = new GraphPoint(4, 0, 6);
        click("LegacyPlaceDoor");
        place(doorCenter);
        place(doorInner);
        Check.Equal(baseline.Doors.Count + 1, Graph().Doors.Count, "Two viewport clicks add one road door");
        At(doorCenter, Graph().Doors[^1].Center, "Door center in building coordinates");
        At(doorInner, Graph().Doors[^1].Inner, "Door inward endpoint in building coordinates");

        var point = new GraphPoint(-2, 0, 5);
        click("LegacyPlacePoint");
        string pointPick = place(point);
        Check.Equal(baseline.Points.Count + 1, Graph().Points.Count, $"One click creates a route point. {pointPick}");
        At(point, Graph().Points[^1].Position, "Route point in building coordinates");
        var beforeRemoval = Graph();
        editor.Host.Viewport.Focus();
        HeadlessWindowExtensions.KeyPressQwerty(editor, PhysicalKey.Delete, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Equal(baseline.Points.Count, Graph().Points.Count, "Delete removes the route point selected in the viewport");
        click("UndoButton");
        Check.Require(beforeRemoval.RoutingEquals(Graph()), "Undo restores the removed point and the rest of the graph");
        click("SaveButton");
        WaitUntil(() => !session.IsDirty, TimeSpan.FromSeconds(5), "saving the graphical routing edits");
        Check.Require(beforeRemoval.RoutingEquals(LegacyGraphCodec.Load(xml)) &&
            beforeRemoval.RoutingEquals(LegacyGraphCodec.FromIni(session.Building.IniPath)),
            "The clicked positions, moved endpoint and restored route point round trip in both files");
    }

    static void ClickRoutingButton(EditorWindow editor)
    {
        var button = Find<ToggleButton>(editor, "ModeRouting");
        Check.Require(button.IsEffectivelyEnabled && button.IsEffectivelyVisible, "The Routing button must be accessible");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static void CheckRoutingClickOnReadOnlyBuilding(string source, string gameRoot)
    {
        string folder = Path.Combine(GameRoot.MediaRoot(gameRoot), "cwc", "buildings", "read_only_routing");
        CopyFixture(source, folder, includeXml: false);
        var location = BuildingStore.LocationOf(folder, gameRoot);
        var iniBytes = File.ReadAllBytes(location.IniPath);
        var path = Path.Combine(folder, "wo_legacy_graph.xml");
        var editor = new EditorWindow(new EditorEnvironment(gameRoot), location, startGameRenderer: false);
        editor.Show();
        try
        {
            WaitUntil(() => editor.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "opening the read-only package");
            var session = editor.Session ?? throw new Exception("Missing read-only editor session");
            Check.Require(!session.IsWritable && !session.IsDirty, "The installed building opens read-only");
            editor.SetMode(WorkspaceMode.Routing);
            Dispatcher.UIThread.RunJobs();
            Check.Require(!File.Exists(path) && BuildingGraphSidecar.FindLegacy(location.IniPath) == null,
                "Opening the window or programmatically restoring its Routing mode leaves the package untouched");
            ClickRoutingButton(editor);
            WaitUntil(() => File.Exists(path), TimeSpan.FromSeconds(5), "the Routing click did not create its XML");
            Check.Require(session.HasLegacySidecar && !session.IsDirty && !session.IsWritable &&
                LegacyGraphCodec.FromIni(location.IniPath).RoutingEquals(LegacyGraphCodec.Load(path)) &&
                iniBytes.SequenceEqual(File.ReadAllBytes(location.IniPath)),
                "An explicit Routing click writes the installed building's companion while its INI remains read-only");
            foreach (string action in new[] { "LegacyPlaceDoor", "LegacyPlaceBay", "LegacyPlacePoint" })
                Check.Require(!Find<Button>(editor, action).IsEffectivelyEnabled, $"Read-only buildings disable {action}");
            var written = File.ReadAllBytes(path);
            var stamp = new DateTime(2020, 4, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, stamp);
            ClickRoutingButton(editor);
            Check.Require(File.GetLastWriteTimeUtc(path) == stamp && written.SequenceEqual(File.ReadAllBytes(path)) &&
                Directory.GetFiles(folder, "*.xml").Length == 1, "Repeated clicks reuse the existing companion");
        }
        finally
        {
            editor.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void CheckBayInspection(string building, string gameRoot, string outputDirectory)
    {
        WithGraphFixture(building, gameRoot, (editor, initial, graphFile) =>
        {
            var view = editor.Host.Viewport;
            var bays = Find<ComboBox>(editor, "RoutingVehicleBay");
            var arriving = Find<RadioButton>(editor, "RoutingBayArriving");
            var leaving = Find<RadioButton>(editor, "RoutingBayLeaving");
            var master = Find<CheckBox>(editor, "ShowVehicleGraph");
            var lanes = Find<CheckBox>(editor, "RoutingShowLanes");
            var routes = Find<CheckBox>(editor, "RoutingShowRoutes");
            var spots = Find<CheckBox>(editor, "RoutingShowBays");
            var doors = Find<CheckBox>(editor, "RoutingShowDoors");
            CheckBox[] layers = [lanes, routes, spots, doors];
            var iniBytes = File.ReadAllBytes(initial.IniPath);
            var graphBytes = File.ReadAllBytes(graphFile);
            var initialSession = editor.Session ?? throw new Exception("Missing fixture editing session");

            Check.Equal(3, bays.ItemCount, "The chooser lists the garage bay, service bay and overview");
            Check.Require(bays.Items.Select(bay => bay?.ToString()).SequenceEqual(
                new[] { "All vehicle bays", "Garage 1 · garage.0", "Service 1 · service.0" }),
                "The dropdown identifies each type of bay and its XML identity");
            Check.Require(bays.SelectedIndex == 0 && view.FocusedRoutingBay == null &&
                !arriving.IsEffectivelyEnabled && !leaving.IsEffectivelyEnabled,
                "The overview has no active bay or direction control");

            // Read endpoints of the visible ribbon sections. The two bays share an entrance
            // aisle; only the left-hand exit route passes (-8, 0, -3).
            bool RibbonTouches(float x, float z)
            {
                var sections = view.DisplayedOverlay ?? throw new Exception("No routing guides displayed");
                bool At(Vector3 p) => MathF.Abs(x - p.X) < .001f && MathF.Abs(z - p.Z) < .001f;
                // A section end lies on the centre of a full ribbon or the inner
                // edge of a half-ribbon used to distinguish coincident traffic.
                return sections.Quads.Any(q => At((q.Corners[0] + q.Corners[3]) / 2) ||
                    At((q.Corners[1] + q.Corners[2]) / 2) || q.Corners.Any(At));
            }
            Check.Require(RibbonTouches(1, -1) && !RibbonTouches(-5, 5) && !RibbonTouches(5, 5),
                "Overview draws a shared aisle with individual bay approaches shown as lines");
            // Read the visible guides rather than inferring the drawing from a checkbox state.
            (bool Lanes, bool Routes, bool Spots, bool Doors) VisibleOverviewLayers()
            {
                var overlay = view.DisplayedOverlay;
                if (overlay == null) return default;
                bool HasLines(Vector4 color) => overlay.Lines.Any(line => line.Color == color);
                return (overlay.Quads.Count > 0 || HasLines(RoutingColors.Guide(RoutingColors.CentreMark, .9f)),
                    HasLines(RoutingColors.Guide(RoutingColors.Approach)),
                    overlay.Gizmo.Count > 0, overlay.Handles.Count > 0 ||
                    HasLines(RoutingColors.Guide(RoutingColors.Entrance)) || HasLines(RoutingColors.Guide(RoutingColors.Exit)));
            }
            void Show(CheckBox layer, bool visible)
            {
                layer.IsChecked = visible;
                Dispatcher.UIThread.RunJobs();
            }
            var fullBounds = view.RoutingBounds;
            Check.Require(layers.All(box => box.IsChecked == true) && VisibleOverviewLayers() == (true, true, true, true),
                "A new editor displays all four graph layers");
            Show(routes, false);
            Check.Require(VisibleOverviewLayers() == (true, false, true, true), "Hiding routes removes the bay approaches only");
            Show(master, false);
            Check.Require(view.DisplayedOverlay == null && layers.All(box => !box.IsEffectivelyEnabled),
                "The master switch hides the entire graph and disables the layer controls");
            Show(master, true);
            Check.Require(layers.All(box => box.IsEffectivelyEnabled) && routes.IsChecked == false &&
                VisibleOverviewLayers() == (true, false, true, true), "Showing the graph restores the chosen layers");
            Show(routes, true);
            Show(lanes, false);
            Check.Require(VisibleOverviewLayers() == (false, true, true, true), "Hiding lanes leaves the bay approaches visible");
            Show(doors, false);
            Check.Require(VisibleOverviewLayers() == (false, true, true, false), "Hiding doors removes their arrows and handles");
            Show(spots, false);
            Check.Require(VisibleOverviewLayers() == (false, true, false, false) && bays.IsEffectivelyEnabled,
                "Route inspection remains available with the vehicle markers hidden");
            Show(routes, false);
            Check.Require(VisibleOverviewLayers() == (false, false, false, false) && view.RoutingBounds == fullBounds,
                "Hiding every layer preserves the authored graph extents");
            view.Camera.Target = new Vector3(57, 14, -51);
            Find<Button>(editor, "FitVehicleGraph").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check.Near(fullBounds.Center, view.Camera.Target, .001f, "Fit still frames the full graph with every layer hidden");
            Show(routes, true);
            bays.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Check.Require(view.FocusedRoutingBay == "garage.0" && arriving.IsChecked == true &&
                leaving.IsEffectivelyEnabled && !view.ShowingDepartures, "Selecting a bay shows its arriving route");
            var trace = view.DisplayedOverlay ?? throw new Exception("Missing arriving route");
            Check.Require(trace.Quads.Count == 0 &&
                trace.Lines.Any(line => line.A.X == 1 && line.A.Z == -10 && line.B.X == 1 && line.B.Z == -1) &&
                trace.Lines.Any(line => line.B.X == -5 && line.B.Z == 5),
                "With only routes visible, the arriving trace follows the shared aisle all the way to its bay");
            Show(lanes, true);
            Check.Require(RibbonTouches(-5, 5) && !RibbonTouches(5, 5) && !RibbonTouches(-8, -3),
                "Arriving uses the left approach and omits the return path and the other bay");
            leaving.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Check.Require(view.ShowingDepartures && RibbonTouches(-8, -3) && !RibbonTouches(5, 5),
                "Leaving follows the selected bay's exit via its authored bend");

            Show(routes, false);
            Check.Require(view.FocusedRoutingBay == "garage.0" && leaving.IsChecked == true && !leaving.IsEffectivelyEnabled &&
                !RibbonTouches(-8, -3) && RibbonTouches(1, -1), "Hiding the selected route keeps its bay, direction and shared road");
            Show(routes, true);
            Check.Require(view.ShowingDepartures && leaving.IsEffectivelyEnabled && RibbonTouches(-8, -3),
                "Restoring routes redraws the previously selected departure");
            Show(doors, true);
            view.FitRoutingGraph();
            ForceLayout(editor);
            var spot = view.ToScreen(new Vector3(5, .06f, 5)) ?? throw new Exception("Second bay is outside the camera");
            var target = view.TranslatePoint(new Point(spot.X, spot.Y), editor) ?? throw new Exception("Viewport is detached");
            editor.MouseDown(target, MouseButton.Left);
            editor.MouseUp(target, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check.Require(bays.SelectedIndex == 1 && view.FocusedRoutingBay == "garage.0",
                "A hidden vehicle marker cannot intercept a viewport click");
            Show(spots, true);
            editor.MouseDown(target, MouseButton.Left);
            editor.MouseUp(target, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check.Require(bays.SelectedIndex == 2 && view.FocusedRoutingBay == "service.0" &&
                leaving.IsChecked == true && view.ShowingDepartures, "Clicking another bay changes selection and keeps Leaving");
            Check.Require(RibbonTouches(5, 5) && !RibbonTouches(-8, -3),
                "Picking a bay replaces the previous departure route");
            Directory.CreateDirectory(outputDirectory);
            Capture(editor, Path.Combine(outputDirectory, "routing-bay-inspection.png"), "routing-bay-inspection");

            var firstSpot = view.ToScreen(new Vector3(-5, .06f, 5)) ?? throw new Exception("Garage bay is outside the camera");
            var garage = view.TranslatePoint(new Point(firstSpot.X, firstSpot.Y), editor) ?? throw new Exception("Viewport is detached");
            var service = target;
            var between = new Point((garage.X + service.X) / 2, (garage.Y + service.Y) / 2);
            var cameraBefore = (view.Camera.Target, view.Camera.Yaw, view.Camera.Pitch, view.Camera.Distance);
            void Click(Point p, RawInputModifiers keys = RawInputModifiers.None)
            {
                editor.MouseDown(p, MouseButton.Left, keys);
                editor.MouseUp(p, MouseButton.Left, keys);
                Dispatcher.UIThread.RunJobs();
            }
            void Drag(Point start, Point end, RawInputModifiers keys = RawInputModifiers.None)
            {
                var previous = view.SelectedRoutingBays.ToArray();
                editor.MouseDown(start, MouseButton.Left, keys);
                editor.MouseMove(end, keys | RawInputModifiers.LeftMouseButton);
                Dispatcher.UIThread.RunJobs();
                if (keys.HasFlag(RawInputModifiers.Control))
                    Check.Require(view.SelectedRoutingBays.SetEquals(previous), "A Ctrl rectangle toggles only when released");
                editor.MouseUp(end, MouseButton.Left, keys);
                Dispatcher.UIThread.RunJobs();
            }
            void Selection(params string[] ids) =>
                Check.Require(view.SelectedRoutingBays.SetEquals(ids),
                    $"Expected [{string.Join(", ", ids)}], selected [{string.Join(", ", view.SelectedRoutingBays)}]");

            Click(garage);
            Selection("garage.0");
            Click(service, RawInputModifiers.Shift);
            Selection("garage.0", "service.0");
            Check.Require(bays.SelectedIndex == -1 && bays.PlaceholderText == "2 bays selected" &&
                RibbonTouches(-8, -3) && RibbonTouches(5, 5), "Mixed selection shows both departure routes and the bay count");
            Click(garage, RawInputModifiers.Control);
            Selection("service.0");
            Click(garage, RawInputModifiers.Control);
            Selection("garage.0", "service.0");
            Click(between, RawInputModifiers.Shift);
            Selection("garage.0", "service.0");
            Drag(between, between + new Point(9, 7), RawInputModifiers.Control);
            Selection("garage.0", "service.0");

            var padding = new Point(12, 12);
            Drag(garage - padding, garage + padding);
            Selection("garage.0");
            Drag(service + padding, service - padding, RawInputModifiers.Shift);
            Selection("garage.0", "service.0");
            var lo = new Point(Math.Min(garage.X, service.X), Math.Min(garage.Y, service.Y)) - padding;
            var hi = new Point(Math.Max(garage.X, service.X), Math.Max(garage.Y, service.Y)) + padding;
            Drag(hi, lo, RawInputModifiers.Control);
            Selection();
            Drag(lo, hi);
            Selection("garage.0", "service.0");
            Check.Equal(cameraBefore, (view.Camera.Target, view.Camera.Yaw, view.Camera.Pitch, view.Camera.Distance),
                "Marquee selection leaves the camera in place");
            Drag(between, between + new Point(26, 13), RawInputModifiers.Alt);
            Selection("garage.0", "service.0");
            Check.Require(view.Camera.Yaw != cameraBefore.Yaw, "Alt and left drag still orbit with a routing selection");
            Find<Button>(editor, "RoutingClearBaySelection").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Selection();
            bays.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Check.Require(view.FocusedRoutingBay == null && !leaving.IsEffectivelyEnabled && !RibbonTouches(5, 5),
                "All vehicle bays restores the overview");
            Check.Require(!initialSession.IsDirty && !initialSession.History.CanUndo && !editor.IsModelDirty &&
                File.ReadAllBytes(initial.IniPath).SequenceEqual(iniBytes) &&
                File.ReadAllBytes(graphFile).SequenceEqual(graphBytes),
                "Viewport inspection preserves the INI, graph, model and edit history");
        });
    }

    static void CheckToggles(EditorWindow window)
    {
        var viewport = window.Host.Viewport;
        var wire = Find<ToggleButton>(window, "WireToggle");
        var grid = Find<ToggleButton>(window, "GridToggle");
        var labels = Find<ToggleButton>(window, "LabelsToggle");
        var cut = Find<Slider>(window, "CutSlider");
        var cutValue = Find<TextBlock>(window, "CutValue");

        // The view controls (user feedback of 2026-09-23): a vertical Cut slider and the small
        // toggles float over the top-left corner of the 3D view on a translucent black card.
        Check.Equal(Avalonia.Layout.Orientation.Vertical, cut.Orientation, "the Cut slider stands vertical in the view controls");
        var strip = Find<Border>(window, "ViewStrip");
        var host = Find<Control>(window, "ViewportHost");
        var stripAt = strip.TranslatePoint(new Point(0, 0), window) ?? throw new Exception("the view controls have no window position");
        var hostAt = host.TranslatePoint(new Point(0, 0), window) ?? throw new Exception("the viewport host has no window position");
        Check.Require(strip.Bounds.Height > 0 && stripAt.X >= hostAt.X && stripAt.X <= hostAt.X + 40
            && stripAt.Y >= hostAt.Y && stripAt.Y + strip.Bounds.Height <= hostAt.Y + host.Bounds.Height + 0.5,
            $"the view controls must float inside the viewport's top-left corner (controls at {stripAt.X:0.#},{stripAt.Y:0.#} h {strip.Bounds.Height:0.#}; viewport at {hostAt.X:0.#},{hostAt.Y:0.#} h {host.Bounds.Height:0.#})");
        CheckOverlayCard(strip, "ViewStrip");
        Check.Require(strip.Bounds.Height >= 150, $"the view controls card ({strip.Bounds.Height:0.#} px) must be at least 150 px tall");
        Check.Require(strip.Bounds.Height <= host.Bounds.Height * 0.35 + 1,
            $"the view controls card ({strip.Bounds.Height:0.#} px) must stay within about a third of the viewport (h {host.Bounds.Height:0.#})");

        // The top row (user feedback of 2026-09-23): Snap checkbox + step dropdown, Underground and
        // Wireframe, floating along the top edge of the view; the checkbox and dropdown drive the step.
        var row = Find<Border>(window, "ViewTopRow");
        var rowAt = row.TranslatePoint(new Point(0, 0), window) ?? throw new Exception("the top row has no window position");
        Check.Require(row.Bounds.Width > 0 && rowAt.Y >= hostAt.Y && rowAt.Y <= hostAt.Y + 40
            && rowAt.X >= hostAt.X && rowAt.X + row.Bounds.Width <= hostAt.X + host.Bounds.Width + 0.5,
            $"the top row must float along the top edge of the viewport (row at {rowAt.X:0.#},{rowAt.Y:0.#} w {row.Bounds.Width:0.#}; viewport at {hostAt.X:0.#},{hostAt.Y:0.#} w {host.Bounds.Width:0.#})");
        CheckOverlayCard(row, "ViewTopRow");
        CheckSnapCheckbox(window);
        Check.Equal("Wireframe", wire.Content as string, "the wireframe toggle is labelled Wireframe");
        var snapEnabled = Find<CheckBox>(window, "SnapEnabled");
        var snapBox = Find<ComboBox>(window, "SnapBox");
        var tool = window.ToolState ?? throw new Exception("the window has no tool state");
        Check.Equal(0f, tool.SnapStep, "snapping starts off");
        snapBox.SelectedIndex = 2; // 1 m
        snapEnabled.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Check.Equal(1f, tool.SnapStep, "Snap on with 1 m chosen must set the tool's step to 1 m");
        snapBox.SelectedIndex = 0; // 0.25 m
        Dispatcher.UIThread.RunJobs();
        Check.Equal(0.25f, tool.SnapStep, "changing the dropdown while Snap is on must change the step");
        snapEnabled.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Check.Equal(0f, tool.SnapStep, "Snap off must clear the step");
        snapBox.SelectedIndex = 1; // back to the default 0.5 m

        wire.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Check.Require(viewport.Wireframe, "toggling Wire must enable wireframe");
        wire.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Check.Require(!viewport.Wireframe, "toggling Wire again must disable wireframe");

        grid.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Check.Require(!viewport.ShowGrid, "toggling Grid must hide the grid");
        grid.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Check.Require(viewport.ShowGrid, "toggling Grid again must show the grid");

        // Labels start off (UI-R18-C): the toggle is unchecked and the overlay is empty until it is
        // pressed, which then shows the node labels.
        Check.Require(labels.IsChecked != true, "the Labels toggle must start off");
        Check.Require(!window.Host.Overlay.ShowLabels, "the node labels must start hidden");
        labels.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.Host.Overlay.ShowLabels, "toggling Labels must show the labels");
        Check.Require(OverlayLabels(window.Host.Overlay).Any(t => t.IsVisible),
            "clicking Labels on must show at least one mesh label");

        // The Labels toggle hides the overlay labels synchronously (the UI-R9-B fix): no frame event
        // is needed for the labels to disappear, so this must hold before any RunJobs.
        labels.IsChecked = false;
        Check.Require(!window.Host.Overlay.ShowLabels, "toggling Labels must hide the labels");
        Check.Require(OverlayLabels(window.Host.Overlay).All(t => !t.IsVisible),
            "clicking Labels off must hide every overlay label immediately (no frame event)");

        // The world labels share the overlay's ShowLabels switch, so the Effects block below needs
        // the labels back on.
        labels.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.Host.Overlay.ShowLabels, "toggling Labels again must show the labels");
        Check.Require(OverlayLabels(window.Host.Overlay).Any(t => t.IsVisible),
            "clicking Labels on again must show at least one mesh label");

        cut.Value = cut.Minimum;
        Dispatcher.UIThread.RunJobs();
        Check.Equal(0f, viewport.CutHeight, "the cut slider at its minimum must set CutHeight 0");
        Check.Require(cutValue.Text != "∞", "the cut value text must leave ∞ at the minimum");

        cut.Value = cut.Maximum;
        Dispatcher.UIThread.RunJobs();
        Check.Require(float.IsPositiveInfinity(viewport.CutHeight), "the cut slider at its maximum must set CutHeight +infinity");
        Check.Equal("∞", cutValue.Text, "the cut value text at the maximum");

        // Effects (UI-R9-B2): the toggle starts on, and ShowEffects hides particle markers from the
        // world labels. A freshly added $PARTICLE directive puts a particle label on the overlay.
        var effects = Find<ToggleButton>(window, "EffectsToggle");
        Check.Require(effects.IsChecked == true, "EffectsToggle must be checked at start");
        Check.Require(window.ToolState!.ShowEffects, "ShowEffects must start true");

        int baseline = UndoBaseline(window);
        window.AddDirective("$PARTICLE");
        Dispatcher.UIThread.RunJobs();
        var particle = window.ToolState.Markers.Single(m => m.UpperName == "$PARTICLE");
        Check.Require(string.Equals(particle.Style, "particle", StringComparison.OrdinalIgnoreCase), "the added marker must be a particle");
        window.Host.Overlay.Update(window.Host.Viewport);
        Dispatcher.UIThread.RunJobs();
        Check.Require(OverlayLabels(window.Host.Overlay).Any(t => t.IsVisible && t.Text == particle.Label),
            "with Effects on the particle marker's world label must be visible");

        effects.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        window.Host.Overlay.Update(window.Host.Viewport);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.ToolState.ShowEffects, "clicking Effects off must clear ShowEffects");
        Check.Require(!OverlayLabels(window.Host.Overlay).Any(t => t.IsVisible && t.Text == particle.Label),
            "with Effects off the particle marker's world label must disappear");

        effects.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        window.Host.Overlay.Update(window.Host.Viewport);
        Dispatcher.UIThread.RunJobs();
        Check.Require(OverlayLabels(window.Host.Overlay).Any(t => t.IsVisible && t.Text == particle.Label),
            "clicking Effects on must bring the particle marker's world label back");

        UndoToBaseline(window, baseline);
    }

    /// <summary>The Snap checkbox's 20 px box (the Fluent theme's <c>NormalRectangle</c> border)
    /// must sit whole inside the checkbox's own bounds and its label centred on the box, without the
    /// card growing past 38 px.</summary>
    static void CheckSnapCheckbox(EditorWindow window)
    {
        ForceLayout(window);
        var snapEnabled = Find<CheckBox>(window, "SnapEnabled");
        var row = Find<Border>(window, "ViewTopRow");
        var box = snapEnabled.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(b => b.Name == "NormalRectangle")
            ?? throw new Exception("the Snap checkbox has no NormalRectangle box");
        var label = snapEnabled.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(t => t.Text == "Snap")
            ?? throw new Exception("the Snap checkbox has no Snap label");
        var boxTopLeft = box.TranslatePoint(default, snapEnabled)
            ?? throw new Exception("the Snap box has no position in the checkbox");
        var labelTopLeft = label.TranslatePoint(default, snapEnabled)
            ?? throw new Exception("the Snap label has no position in the checkbox");
        double boxTop = boxTopLeft.Y;
        double boxBottom = boxTopLeft.Y + box.Bounds.Height;
        double boxCentre = boxTopLeft.Y + box.Bounds.Height / 2;
        double labelCentre = labelTopLeft.Y + label.Bounds.Height / 2;
        Check.Require(boxTop >= -0.5, $"the Snap box's top ({boxTop:0.#}) is cut off");
        Check.Require(boxBottom <= snapEnabled.Bounds.Height + 0.5,
            $"the Snap box's bottom ({boxBottom:0.#}) is cut off by the checkbox ({snapEnabled.Bounds.Height:0.#})");
        Check.Require(Math.Abs(labelCentre - boxCentre) <= 2,
            $"the Snap label centre ({labelCentre:0.#}) is not within 2 px of the box centre ({boxCentre:0.#})");

        // The box must sit on the same line as the SnapBox dropdown (the UI-R9-A alignment fix):
        // both centres agree within 1 px in the shared row.
        var snapBox = Find<ComboBox>(window, "SnapBox");
        var boxInRow = box.TranslatePoint(default, row) ?? throw new Exception("the Snap box has no position in the row");
        var boxRowCentre = boxInRow.Y + box.Bounds.Height / 2;
        var comboInRow = snapBox.TranslatePoint(default, row) ?? throw new Exception("the SnapBox has no position in the row");
        var comboCentre = comboInRow.Y + snapBox.Bounds.Height / 2;
        Check.Require(Math.Abs(boxRowCentre - comboCentre) <= 1,
            $"the Snap box centre ({boxRowCentre:0.#}) must be within 1 px of the SnapBox centre ({comboCentre:0.#})");
        Check.Require(row.Bounds.Height <= 38, $"the top row card ({row.Bounds.Height:0.#} px) is taller than 38 px");
    }

    static void CheckFit(EditorWindow window)
    {
        var viewport = window.Host.Viewport;
        var scene = viewport.Scene ?? throw new Exception("the scene was not loaded");
        var centre = scene.Bounds.Center;
        viewport.Camera.Target = centre + new Vector3(50, 0, 50);

        // The Fit button is gone: F reaches the camera through the window's input pipeline, which
        // only works once the viewport has keyboard focus.
        var at = viewport.TranslatePoint(new Point(viewport.Bounds.Width / 2, viewport.Bounds.Height / 2), window)
            ?? throw new Exception("the viewport has no position in the window");
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Check.Require(viewport.IsFocused, "a click on the viewport must give it keyboard focus for the F key");

        HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Near(centre, viewport.Camera.Target, 0.001f, "F must return the camera target to the scene centre");
    }

    /// <summary>The camera gestures through the window's real input pipeline, hit-testing included,
    /// rather than events raised on the control: an <c>OpenGlControlBase</c> draws nothing of its own,
    /// so without the viewport's transparent fill no press, wheel or key ever reached the camera.</summary>
    static void CheckViewportInput(EditorWindow window)
    {
        var viewport = window.Host.Viewport;
        var camera = viewport.Camera;
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        var centre = viewport.TranslatePoint(new Point(viewport.Bounds.Width / 2, viewport.Bounds.Height / 2), window)
            ?? throw new Exception("the viewport has no position in the window");

        // Wheel: one step in.
        float distance = camera.Distance;
        window.MouseWheel(centre, new Avalonia.Vector(0, 1));
        Dispatcher.UIThread.RunJobs();
        Check.Require(camera.Distance < distance, "a wheel step over the viewport must zoom the camera in");

        // Right drag: orbit.
        float yaw = camera.Yaw;
        window.MouseDown(centre, MouseButton.Right);
        window.MouseMove(centre + new Point(40, 0), RawInputModifiers.RightMouseButton);
        window.MouseUp(centre + new Point(40, 0), MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Check.Require(MathF.Abs(camera.Yaw - yaw) > 0.01f, "a right-button drag over the viewport must orbit the camera");

        // Middle drag: pan (the target moves, the view direction stays).
        var target = camera.Target;
        var forward = camera.Forward;
        window.MouseDown(centre, MouseButton.Middle);
        window.MouseMove(centre + new Point(40, 0), RawInputModifiers.MiddleMouseButton);
        window.MouseUp(centre + new Point(40, 0), MouseButton.Middle);
        Dispatcher.UIThread.RunJobs();
        Check.Require((camera.Target - target).Length() > 0.01f, "a middle-button drag over the viewport must pan the camera");
        Check.Near(forward, camera.Forward, 0.001f, "panning must not turn the camera");

        // A click gives the viewport keyboard focus, which is what W/A/S/D/Q/E need.
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Check.Require(viewport.IsFocused, "a click on the viewport must give it keyboard focus for the movement keys");

        viewport.Fit();
        Dispatcher.UIThread.RunJobs();
    }

    static void CheckLayout(EditorWindow window)
    {
        void AtSize(double width, double height)
        {
            window.Width = width;
            window.Height = height;
            ForceLayout(window);

            // The tool bar is the charcoal band (a Border, not the old bare Grid) since UI-R13a-A.
            var toolbar = Find<Border>(window, "ToolBar");
            Check.Require(toolbar.DesiredSize.Width <= window.Bounds.Width + 1,
                $"the tool bar DesiredSize ({toolbar.DesiredSize.Width}) exceeds the window width ({window.Bounds.Width})");

            CheckNamedBounds(window, NamedControls);
            CheckNoClippedTextOrButton(toolbar, "ToolBar");

            // The tool bar and dock controls sit inside the window without clipping (NamedControls
            // already covers most of them; Undo/Redo are added explicitly as they are not in it).
            CheckNamedBounds(window, new[] { "AppTitle", "MenuButton", "ModeBar", "UndoButton", "RedoButton" });
            CheckNamedBounds(window, new[] { "ViewStrip", "ViewTopRow" });
            CheckNoClippedTextOrButton(Find<Border>(window, "ViewStrip"), "ViewStrip");
            CheckNoClippedTextOrButton(Find<Border>(window, "ViewTopRow"), "ViewTopRow");

            // Nothing sits between the tool bar and the 3D view since UI-R17 (the palette strip is
            // gone): the dock and card geometry below is measured in Building mode, the start mode.
            window.SetMode(WorkspaceMode.Building);
            ForceLayout(window);

            // The Menu button and the nine mode toggles float on a card over the bottom centre of
            // the 3D view (UI-R9b-A/B): inside the host with at least 8 px to each side, centred on
            // it, its bottom edge 12 px above the host's, and clear of the two top cards.
            var dockHost = Find<Control>(window, "ViewportHost");
            var dock = Find<Border>(window, "ModeDock");
            var hostRect = RectInWindow(window, dockHost);
            var dockRect = RectInWindow(window, dock);
            Check.Require(dockRect.Width > 0 && dockRect.Height > 0, $"the mode dock has no size at {width:F0}x{height:F0}");
            Check.Require(dockRect.Left >= hostRect.Left + 8 && dockRect.Right <= hostRect.Right - 8,
                $"the mode dock ({dockRect}) must keep 8 px to each side of the viewport host ({hostRect}) at {width:F0}x{height:F0}");
            Check.Require(dockRect.Top >= hostRect.Top - 0.5 && dockRect.Bottom <= hostRect.Bottom + 0.5,
                $"the mode dock ({dockRect}) must lie inside the viewport host ({hostRect}) at {width:F0}x{height:F0}");
            Check.Require(Math.Abs(dockRect.Center.X - hostRect.Center.X) <= 2,
                $"the mode dock's centre x ({dockRect.Center.X:0.#}) must be within 2 px of the viewport host's ({hostRect.Center.X:0.#}) at {width:F0}x{height:F0}");
            Check.Require(Math.Abs(hostRect.Bottom - dockRect.Bottom - 12) <= 2,
                $"the mode dock's bottom ({dockRect.Bottom:0.#}) must sit 12 px above the viewport host's ({hostRect.Bottom:0.#}) at {width:F0}x{height:F0}");
            CheckNamedBounds(window, new[] { "ModeDock", "MenuButton", "ModeBar" });
            CheckNoClippedTextOrButton(dock, "ModeDock");
            CheckOverlayCard(dock, "ModeDock");
            var stripRect = RectInWindow(window, Find<Border>(window, "ViewStrip"));
            var topRowRect = RectInWindow(window, Find<Border>(window, "ViewTopRow"));
            Check.Require(!dockRect.Intersects(stripRect),
                $"the mode dock ({dockRect}) must not overlap the view strip ({stripRect}) at {width:F0}x{height:F0}");
            Check.Require(!dockRect.Intersects(topRowRect),
                $"the mode dock ({dockRect}) must not overlap the view top row ({topRowRect}) at {width:F0}x{height:F0}");

            // The ten dock buttons (UI-R9c — "please make all buttons have the same amount of
            // padding") are uniform 60 x 50 boxes with one 4 px gap between every pair.
            CheckDockButtonsUniform(window, dock, width, height);

            // Undo / Redo right-align to the 3D view's right edge; Save keeps the window's right end
            // over the side panel (UI-R9b-H).
            var redoRect = RectInWindow(window, Find<Button>(window, "RedoButton"));
            Check.Require(Math.Abs(redoRect.Right - hostRect.Right) <= 2,
                $"RedoButton's right edge ({redoRect.Right:0.#}) must line up with the viewport host's ({hostRect.Right:0.#}) at {width:F0}x{height:F0}");
            var undoRect = RectInWindow(window, Find<Button>(window, "UndoButton"));
            Check.Require(undoRect.Right < redoRect.Left + 0.5,
                $"UndoButton ({undoRect}) must sit left of RedoButton ({redoRect})");
            var saveRect = RectInWindow(window, Find<Button>(window, "SaveButton"));
            Check.Require(saveRect.Left >= hostRect.Right,
                $"SaveButton ({saveRect}) must stay right of the 3D view (host right {hostRect.Right:0.#})");
            Check.Require(window.Bounds.Width - saveRect.Right <= 12,
                $"SaveButton's right edge ({saveRect.Right:0.#}) must stay at the window's right end (width {window.Bounds.Width:0.#})");

            if (height <= 700)
            {
                // The viewport floor is about the default layout: the view owns its whole column
                // (nothing above it since UI-R17), so it is at its tallest here and the 1100x700
                // capture records it.
                var host = Find<Control>(window, "ViewportHost");
                Check.Require(host.Bounds.Width >= 350 && host.Bounds.Height >= 350,
                    $"the viewport host ({host.Bounds.Width:F0}x{host.Bounds.Height:F0}) must be at least 350x350 at {width:F0}x{height:F0}");
            }

            window.SetMode(WorkspaceMode.EditIni);
            ForceLayout(window);
            CheckNamedBounds(window, new[] { "TextBox" });

            window.SetMode(WorkspaceMode.Mesh);
            ForceLayout(window);
            CheckNamedBounds(window, new[] { "MainModelRow", "UndergroundModelRow", "TotalPolygons" });

            // The edit dock (UI-R18): while Edit model (or Edit nodes) is pressed it floats centred
            // over the top of the 3D view, 12 px below its top edge. At the 1100 px minimum window the
            // view is too narrow for the 200 px dock and the 345 px Snap / Underground / Wireframe card
            // side by side, so the dock drops below that card; the two never overlap at either size.
            window.SetModelEditing(true);
            ForceLayout(window);
            ForceLayout(window); // the dock's top margin follows its own arranged bounds; settle it
            CheckNamedBounds(window, new[] { "EditDock" });
            var editDock = Find<Border>(window, "EditDock");
            var editDockRect = RectInWindow(window, editDock);
            var viewTopRect = RectInWindow(window, Find<Border>(window, "ViewTopRow"));
            var viewRect = RectInWindow(window, Find<Control>(window, "ViewportHost"));
            Check.Require(editDockRect.Width > 0 && editDockRect.Height > 0,
                $"the edit dock has no size at {width:F0}x{height:F0}");
            Check.Require(!editDockRect.Intersects(viewTopRect),
                $"the edit dock ({editDockRect}) must not overlap the view top row ({viewTopRect}) at {width:F0}x{height:F0}");
            Check.Require(Math.Abs(editDockRect.Center.X - viewRect.Center.X) <= 2,
                $"the edit dock's centre x ({editDockRect.Center.X:0.#}) must be within 2 px of the viewport host's ({viewRect.Center.X:0.#}) at {width:F0}x{height:F0}");
            double fromTop = editDockRect.Top - viewRect.Top;
            Check.Require(fromTop >= 11.5, $"the edit dock ({fromTop:0.#} px below the view's top edge) must keep its 12 px gap at {width:F0}x{height:F0}");
            if (width >= 1500)
                Check.Require(fromTop <= 14,
                    $"at {width:F0}x{height:F0} the edit dock's top edge must sit 12..14 px below the view's, not {fromTop:0.#}");
            else
                Check.Require(editDockRect.Top >= viewTopRect.Bottom + 7.5,
                    $"at {width:F0}x{height:F0} the edit dock ({editDockRect}) must drop below the view top row ({viewTopRect})");
            CheckNoClippedTextOrButton(editDock, "EditDock");

            // The transform panel (UI-R20): right of the Cut column at the view's top left, clear of
            // the Cut column itself, of the edit dock and of the top-right card, and inside the view.
            CheckNamedBounds(window, new[] { "TransformPanel" });
            var panel = Find<Border>(window, "TransformPanel");
            Check.Require(panel.IsVisible, $"Edit model must show the transform panel at {width:F0}x{height:F0}");
            var panelRect = RectInWindow(window, panel);
            var stripCard = RectInWindow(window, Find<Border>(window, "ViewStrip"));
            Check.Require(panelRect.Width > 0 && panelRect.Height > 0,
                $"the transform panel has no size at {width:F0}x{height:F0}");
            Check.Require(!panelRect.Intersects(stripCard),
                $"the transform panel ({panelRect}) must not overlap the view strip ({stripCard}) at {width:F0}x{height:F0}");
            Check.Require(!panelRect.Intersects(editDockRect),
                $"the transform panel ({panelRect}) must not overlap the edit dock ({editDockRect}) at {width:F0}x{height:F0}");
            Check.Require(!panelRect.Intersects(viewTopRect),
                $"the transform panel ({panelRect}) must not overlap the view top row ({viewTopRect}) at {width:F0}x{height:F0}");
            Check.Require(panelRect.Left >= stripCard.Right - 0.5 && panelRect.Right <= viewRect.Right + 0.5,
                $"the transform panel ({panelRect}) must sit right of the Cut column and inside the view ({viewRect}) at {width:F0}x{height:F0}");
            CheckNoClippedTextOrButton(panel, "TransformPanel");

            window.SetModelEditing(false);
            ForceLayout(window);
            Check.Require(!editDock.IsVisible, $"the edit dock must hide again at {width:F0}x{height:F0}");
            Check.Require(!panel.IsVisible, $"the transform panel must hide again at {width:F0}x{height:F0}");
        }

        AtSize(1500, 950);
        AtSize(1100, 700);
    }

    /// <summary>The ten dock buttons — <c>MenuButton</c> then the nine mode toggles in their fixed
    /// order, Building before Mesh since UI-R21 — are uniform boxes: equal widths, equal heights and
    /// nine equal gaps between consecutive buttons (bounds translated to the window), all within
    /// 0.5 px (UI-R9c).</summary>
    static void CheckDockButtonsUniform(Window window, Border dock, double atWidth, double atHeight)
    {
        var order = new[]
        {
            "MenuButton", "ModeBuilding", "ModeMesh", "ModeConnections", "ModeAssembly",
            "ModeConstruction", "ModeStorage", "ModeEffects", "ModeEditIni", "ModeRouting",
        };
        var rects = order.Select(name => RectInWindow(window, Find<Control>(dock, name))).ToArray();

        double refWidth = rects[0].Width;
        double refHeight = rects[0].Height;
        for (int i = 1; i < rects.Length; i++)
        {
            Check.Require(Math.Abs(rects[i].Width - refWidth) <= 0.5,
                $"{order[i]}'s width ({rects[i].Width:0.#}) must match {order[0]}'s ({refWidth:0.#}) at {atWidth:F0}x{atHeight:F0}");
            Check.Require(Math.Abs(rects[i].Height - refHeight) <= 0.5,
                $"{order[i]}'s height ({rects[i].Height:0.#}) must match {order[0]}'s ({refHeight:0.#}) at {atWidth:F0}x{atHeight:F0}");
        }

        double refGap = rects[1].Left - rects[0].Right;
        for (int i = 1; i < rects.Length - 1; i++)
        {
            double gap = rects[i + 1].Left - rects[i].Right;
            Check.Require(Math.Abs(gap - refGap) <= 0.5,
                $"the gap between {order[i]} and {order[i + 1]} ({gap:0.#}) must match the gap between "
                + $"{order[0]} and {order[1]} ({refGap:0.#}) at {atWidth:F0}x{atHeight:F0}");
        }
    }

    /// <summary>The launcher's look on the editor's shell (UI-R13a-L): the window's own shell values,
    /// the charcoal tool-bar band, the cream footer, the cream side panel and the accent Save, the two
    /// other editor windows on the same shell background, and — read back off a real headless frame —
    /// the band and the Problems card actually painted in those colours.</summary>
    static void CheckTheme(EditorWindow window, string realRoot)
    {
        window.Width = 1500;
        window.Height = 950;
        window.SetMode(WorkspaceMode.Building);
        ForceLayout(window);

        CheckBrush(window.Background, EditorTheme.WindowBackground, "the editor window's background");
        Check.Equal("Segoe UI", window.FontFamily.Name, "the editor window's font family");
        Check.Equal(14d, window.FontSize, "the editor window's font size");
        Check.Require(window.Icon != null, "the editor window must carry the WorldOverhaul icon");

        var toolbar = Find<Border>(window, "ToolBar");
        CheckBrush(toolbar.Background, EditorTheme.Band, "the ToolBar band");
        CheckBrush(Find<Border>(window, "StatusBar").Background, EditorTheme.Panel, "the StatusBar band");
        CheckBrush(Find<Grid>(window, "SidePanel").Background, EditorTheme.WindowBackground, "the SidePanel background");

        var save = Find<Button>(window, "SaveButton");
        CheckBrush(save.Background, EditorTheme.Accent, "SaveButton's background");
        CheckBrush(save.Foreground, EditorTheme.AccentText, "SaveButton's foreground");

        // The Menu window and the Open dialog carry the same shell, standalone or in the launcher.
        var menu = window.ShowMenu();
        Dispatcher.UIThread.RunJobs();
        try { CheckBrush(menu.Background, EditorTheme.WindowBackground, "the Menu window's background"); }
        finally
        {
            menu.Close();
            Dispatcher.UIThread.RunJobs();
        }
        CheckBrush(new OpenBuildingDialog(realRoot).Background, EditorTheme.WindowBackground, "the Open dialog's background");

        // A resource key the control template never reads changes nothing, so the two surfaces the
        // band and the cards are made of are confirmed against the rendered pixels. The band is
        // sampled at its centre (clear of the brand block and of Undo/Redo) and the Problems card
        // 12 px inside its top-right corner (clear of the "Problems (n)" header text).
        var bandProbe = RectInWindow(window, toolbar).Center;
        var cardRect = RectInWindow(window, Find<Border>(window, "ProblemsCard"));
        var cardProbe = new Point(cardRect.Right - 12, cardRect.Top + 12);

        // The Outline's selection must actually be visible: select a directive, then read the band
        // behind its row (8 px inside the row's right edge, clear of the label text).
        var session = window.Session ?? throw new Exception("no editing session");
        session.Selected = session.Document.Directives.Single(d => d.Name == "$NAME_STR");
        ForceLayout(window);
        var outline = Find<ListBox>(window, "OutlineList");
        var selectedRow = outline.GetRealizedContainers().OfType<ListBoxItem>().FirstOrDefault(c => c.IsSelected)
            ?? throw new Exception("the Outline has no selected row to read");
        var rowRect = RectInWindow(window, selectedRow);
        var rowProbe = new Point(rowRect.Right - 8, rowRect.Center.Y);

        using var frame = window.CaptureRenderedFrame()
            ?? throw new Exception("ui.theme: CaptureRenderedFrame returned null");
        CheckPixel(frame, window, bandProbe, EditorTheme.Band, "the tool bar band");
        CheckPixel(frame, window, cardProbe, EditorTheme.Panel, "the Problems card");
        CheckPixel(frame, window, rowProbe, EditorTheme.TabSelected, "the selected Outline row");

        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A control's brush is exactly the expected design token.</summary>
    static void CheckBrush(IBrush? actual, IBrush expected, string what)
    {
        var want = ((ISolidColorBrush)expected).Color;
        var got = (actual as ISolidColorBrush)?.Color;
        Check.Require(got == want, $"{what} must be {want}, got {(got?.ToString() ?? "no solid-colour brush")}");
    }

    /// <summary>One pixel of a rendered frame, within 3 per channel of the expected token. The point
    /// is given in the window's own logical coordinates and scaled to the frame's pixels. The channel
    /// order comes from the frame's own <see cref="Avalonia.Platform.PixelFormat"/> — the headless
    /// Skia surface hands back RGBA, not the BGRA a desktop surface would.</summary>
    static void CheckPixel(WriteableBitmap frame, Window window, Point at, IBrush expected, string what)
    {
        var want = ((ISolidColorBrush)expected).Color;
        using var locked = frame.Lock();
        double scaleX = window.Bounds.Width > 0 ? locked.Size.Width / window.Bounds.Width : 1;
        double scaleY = window.Bounds.Height > 0 ? locked.Size.Height / window.Bounds.Height : 1;
        int x = Math.Clamp((int)Math.Round(at.X * scaleX), 0, locked.Size.Width - 1);
        int y = Math.Clamp((int)Math.Round(at.Y * scaleY), 0, locked.Size.Height - 1);
        var pixel = new byte[4];
        Marshal.Copy(locked.Address + y * locked.RowBytes + x * 4, pixel, 0, 4);
        bool redFirst = locked.Format == Avalonia.Platform.PixelFormats.Rgba8888
            || locked.Format == Avalonia.Platform.PixelFormats.Rgb24;
        byte red = redFirst ? pixel[0] : pixel[2];
        byte green = pixel[1];
        byte blue = redFirst ? pixel[2] : pixel[0];
        Check.Require(Math.Abs(red - want.R) <= 3 && Math.Abs(green - want.G) <= 3 && Math.Abs(blue - want.B) <= 3,
            $"{what} pixel at ({x},{y}) is #{red:X2}{green:X2}{blue:X2} ({locked.Format}), expected #{want.R:X2}{want.G:X2}{want.B:X2}");
    }

    static void CheckModes(EditorWindow window)
    {
        // The default mode is Building: the shared Building panel is visible.
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        Check.Equal(WorkspaceMode.Building, window.Mode, "the default mode must be Building");
        Check.Require(Find<Control>(window, "BuildingPanel").IsVisible, "Building mode must show the Building panel");
        CheckOnlyModeToggle(window, WorkspaceMode.Building);

        // Each mode shows exactly its side panel and leaves one toggle checked.
        void AssertMode(WorkspaceMode mode, string panelName)
        {
            window.SetMode(mode);
            Dispatcher.UIThread.RunJobs();
            Check.Equal(mode, window.Mode, $"{mode} mode must become active");
            foreach (var name in new[] { "BuildingPanel", "MeshesPanel", "TextPanel", "RoadsPanel" })
            {
                bool expected = name == panelName;
                Check.Require(Find<Control>(window, name).IsVisible == expected,
                    $"{mode} mode must {(expected ? "show" : "hide")} {name}");
            }
            // The visible panel must fill — not overflow — the host it lives in.
            var visiblePanel = Find<Control>(window, panelName);
            var host = Find<Control>(window, "PanelHost");
            Check.Require(visiblePanel.Bounds.Height <= host.Bounds.Height + 0.5 && visiblePanel.Bounds.Width <= host.Bounds.Width + 0.5,
                $"{mode} mode's {panelName} must fit inside PanelHost (panel {visiblePanel.Bounds.Size}, host {host.Bounds.Size})");
            CheckOnlyModeToggle(window, mode);
        }

        AssertMode(WorkspaceMode.Mesh, "MeshesPanel");
        AssertMode(WorkspaceMode.Building, "BuildingPanel");
        AssertMode(WorkspaceMode.Connections, "BuildingPanel");
        // UI-R17 removed the palette strip: no mode builds one any more, in Connections least of all
        // (it used to own the connection palette), so the control must not exist in the window.
        Check.Require(!window.GetVisualDescendants().Any(c => c.Name == "PaletteRow"),
            "the palette strip is gone: no control named PaletteRow may exist in Connections mode");
        AssertMode(WorkspaceMode.Assembly, "BuildingPanel");
        AssertMode(WorkspaceMode.Construction, "BuildingPanel");
        AssertMode(WorkspaceMode.Storage, "BuildingPanel");
        AssertMode(WorkspaceMode.Effects, "BuildingPanel");
        AssertMode(WorkspaceMode.Routing, "RoadsPanel");
        AssertMode(WorkspaceMode.EditIni, "TextPanel");

        // The dock over the bottom centre of the view lists the Menu button and then the nine
        // toggles left to right in the fixed order Building, Mesh, Connections, Assembly,
        // Construction, Storage, Effects, EditIni, Routing (UI-R21, the user's request of 2026-09-24 —
        // "Swap building and mesh buttons from place").
        window.SetMode(WorkspaceMode.Building);
        ForceLayout(window);
        var dock = Find<Border>(window, "ModeDock");
        var order = new[] { "ModeBuilding", "ModeMesh", "ModeConnections", "ModeAssembly", "ModeConstruction", "ModeStorage", "ModeEffects", "ModeEditIni", "ModeRouting" };
        double previousLeft = Find<Button>(dock, "MenuButton").TranslatePoint(default, dock)?.X ?? -1;
        Check.Require(previousLeft >= 0, "the Menu button must sit in the mode dock");
        foreach (var name in order)
        {
            var toggle = Find<ToggleButton>(dock, name);
            double left = toggle.TranslatePoint(default, dock)?.X ?? -1;
            Check.Require(left > previousLeft, $"the mode dock must list {name} to the right of the previous button");
            previousLeft = left;
        }

        // Storage mode behaves exactly like Construction: it lands the storage category at the TOP
        // of the Outline (or scrolls the list to its end when too few rows follow).
        window.SetMode(WorkspaceMode.Storage);
        ForceLayout(window);
        CheckOutlineCategoryAtTop(window, "storage");

        // Effects mode lands the visualization category at the TOP of the Outline so the particle
        // rows below it are reachable (or scrolls the list to its end when too few rows follow).
        window.SetMode(WorkspaceMode.Effects);
        ForceLayout(window);
        CheckOutlineCategoryAtTop(window, "visualization");

        // A Click raised on ModeConnections switches the mode; clicking the checked toggle again
        // keeps it checked (SetMode drives IsChecked, so a re-click never toggles it off).
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        var connections = Find<ToggleButton>(window, "ModeConnections");
        connections.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.Equal(WorkspaceMode.Connections, window.Mode, "clicking ModeConnections must switch to Connections mode");
        Check.Require(connections.IsChecked == true, "the clicked toggle must be checked");
        connections.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.Equal(WorkspaceMode.Connections, window.Mode, "clicking the checked toggle must keep Connections mode");
        Check.Require(connections.IsChecked == true, "clicking the checked toggle must keep it checked");

        // A mode switch cancels an armed tool but keeps the selected directive, so a user who
        // selects $NAME_STR in the Outline and presses "Edit ini" keeps the caret on it.
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        var session = window.Session ?? throw new Exception("no editing session");
        session.Selected = session.Document.Directives.Single(d => d.Name == "$NAME_STR");
        window.SetMode(WorkspaceMode.EditIni);
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Selected is { Name: "$NAME_STR" }, "switching to EditIni must keep the selected directive");
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Selected is { Name: "$NAME_STR" }, "switching back to Building must keep the selected directive");

        // Leave the window in the default Building mode for the menu check that follows.
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Asserts exactly one mode toggle is checked — the one for <paramref name="expected"/>.</summary>
    static void CheckOnlyModeToggle(EditorWindow window, WorkspaceMode expected)
    {
        foreach (var (mode, name) in new[]
        {
            (WorkspaceMode.Building, "ModeBuilding"),
            (WorkspaceMode.Mesh, "ModeMesh"),
            (WorkspaceMode.Connections, "ModeConnections"),
            (WorkspaceMode.Assembly, "ModeAssembly"),
            (WorkspaceMode.Construction, "ModeConstruction"),
            (WorkspaceMode.Storage, "ModeStorage"),
            (WorkspaceMode.Effects, "ModeEffects"),
            (WorkspaceMode.EditIni, "ModeEditIni"),
            (WorkspaceMode.Routing, "ModeRouting"),
        })
        {
            var toggle = Find<ToggleButton>(window, name);
            Check.Require(toggle.IsChecked == (mode == expected),
                $"{name} must be {(mode == expected ? "checked" : "unchecked")} in {expected} mode");
        }
    }

    static void CheckBorderIsland(string gameRoot)
    {
        var original = BuildingStore.NewLocation(gameRoot);
        var editor = new EditorWindow(new EditorEnvironment(gameRoot), original, startGameRenderer: false);
        editor.Show();
        try
        {
            ForceLayout(editor);
            var terrain = Find<ComboBox>(editor, "PreviewTerrain");
            NativeViewerTerrainPreset[] presets = [NativeViewerTerrainPreset.BuildingPlain,
                NativeViewerTerrainPreset.BuildingCoast, NativeViewerTerrainPreset.BuildingMountains, NativeViewerTerrainPreset.BuildingBorder];
            Check.Equal(0, terrain.SelectedIndex, "the grassy plain must remain the default");
            Check.Require(terrain.Items.Cast<ComboBoxItem>().Select(item => (NativeViewerTerrainPreset)item.Tag!).SequenceEqual(presets),
                "the toolbar must list the original three islands followed by the border");

            editor.StartNewBuilding();
            var chooser = editor.OwnedWindows.OfType<StartBuildingWindow>().Single();
            ForceLayout(chooser);
            foreach (var suffix in new[] { "Plain", "Coast", "Mountains", "Border" })
            {
                var card = Find<Button>(chooser, "StartBuilding" + suffix);
                Check.Require(card.GetVisualDescendants().OfType<Image>().Single().Source is Bitmap { PixelSize.Width: > 0, PixelSize.Height: > 0 },
                    $"{card.Name} must display its embedded island image");
                Check.Require(!string.IsNullOrWhiteSpace(AutomationProperties.GetName(card)) &&
                    !string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(card)), $"{card.Name} needs an accessible name and description");
            }
            Check.Require(Find<Button>(chooser, "StartBuildingBorder").Focus(NavigationMethod.Tab), "the border tile must accept keyboard focus");
            HeadlessWindowExtensions.KeyPressQwerty(chooser, PhysicalKey.Enter, RawInputModifiers.None);
            WaitUntil(() => editor.Location != original, TimeSpan.FromSeconds(5), "Enter on the border must open a new draft");
            Check.Require(editor.Location.IsNew && terrain.SelectedItem is ComboBoxItem { Tag: NativeViewerTerrainPreset.BuildingBorder },
                "the new draft must open on the border island");
        }
        finally
        {
            editor.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void CheckMenu(EditorWindow window)
    {
        // The Menu flyout is gone: the Menu button now opens a small Menu window (2026-09-23) with
        // the usual controls in three cards. Each ShowMenu builds a fresh window, so the check
        // opens it a few times and always closes it again.
        window.SetEditorMode(EditorMode.WorldOverhaul);
        Dispatcher.UIThread.RunJobs();

        var menu = window.ShowMenu();
        Dispatcher.UIThread.RunJobs();
        ForceLayout(menu);
        Check.Require(menu.IsVisible, "ShowMenu must show the Menu window");
        try
        {
            // The twelve controls appear top to bottom: Building, Save, then Editor cards. The window
            // sizes itself to those three cards (UI-R9b-C), so every one of them — "Quit" last of all
            // — must lie inside the window's bounds, whatever the desktop scaling.
            var order = new[] { "MenuNew", "MenuOpenSaved", "MenuOpenNative", "MenuOpenWorkshop", "MenuSave", "MenuSaveAs", "MenuUpload", "MenuWorld", "MenuNative", "MenuReload", "MenuFit", "MenuQuit" };
            double previousY = double.MinValue;
            foreach (var name in order)
            {
                var control = Find<Control>(menu, name);
                var rect = RectInWindow(menu, control);
                Check.Require(rect.Y > previousY, $"the Menu must list {name} below the previous control");
                previousY = rect.Y;
                Check.Require(rect.X >= -0.5 && rect.Y >= -0.5
                    && rect.Right <= menu.Bounds.Width + 0.5 && rect.Bottom <= menu.Bounds.Height + 0.5,
                    $"{name} ({rect}) must lie inside the Menu window ({menu.Bounds.Size})");
            }
            double quitBottom = RectInWindow(menu, Find<Button>(menu, "MenuQuit")).Bottom;
            Check.Require(quitBottom <= menu.ClientSize.Height + 0.5,
                $"MenuQuit's bottom edge ({quitBottom:0.#}) must stay above the Menu window's client height ({menu.ClientSize.Height:0.#})");

            Check.Require(Find<Button>(menu, "MenuNew").IsEnabled, "MenuNew opens the island chooser");
            Check.Require(!Find<Button>(menu, "MenuSaveAs").IsEnabled, "MenuSaveAs must be disabled until Save-as exists");
            Check.Require(!Find<Button>(menu, "MenuUpload").IsEnabled, "MenuUpload must be disabled until upload exists");
            Check.Require(!Find<Button>(menu, "MenuSave").IsEnabled, "MenuSave must be disabled while the model is clean");

            // The mode radios mirror the editor mode, which starts at WorldOverhaul.
            var world = Find<RadioButton>(menu, "MenuWorld");
            var native = Find<RadioButton>(menu, "MenuNative");
            Check.Require(world.IsChecked == true, "MenuWorld must be checked at start");
            Check.Require(native.IsChecked == false, "MenuNative must be unchecked at start");
            Check.Equal("WorldOverhaul", Find<TextBlock>(window, "StatusMode").Text, "StatusMode must read WorldOverhaul at start");

            // Native buildings retain access to their INI-compatible routing records.
            native.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Check.Require(native.IsChecked == true && world.IsChecked == false, "checking MenuNative must check Native and uncheck World");
            Check.Equal("Native", Find<TextBlock>(window, "StatusMode").Text, "checking MenuNative must write Native to StatusMode");
            Check.Require(Find<ToggleButton>(window, "ModeRouting").IsEnabled, "Native mode provides the legacy routing workspace");

            window.SetMode(WorkspaceMode.Routing);
            Dispatcher.UIThread.RunJobs();
            Check.Equal(WorkspaceMode.Routing, window.Mode, "Routing opens in Native mode");
            Check.Require(Find<Control>(window, "LegacyRoutingPanel").IsVisible &&
                !Find<Control>(window, "LegacyRoadsPanel").IsVisible, "Native mode shows the INI-compatible editor");

            // Checking MenuWorld restores WorldOverhaul and re-enables Routing.
            world.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            Check.Require(world.IsChecked == true && native.IsChecked == false, "checking MenuWorld must check World and uncheck Native");
            Check.Equal("WorldOverhaul", Find<TextBlock>(window, "StatusMode").Text, "checking MenuWorld must write WorldOverhaul to StatusMode");
            Check.Require(Find<ToggleButton>(window, "ModeRouting").IsEnabled, "checking MenuWorld must re-enable ModeRouting");
        }
        finally
        {
            menu.Close();
            Dispatcher.UIThread.RunJobs();
        }

        // A dirty model re-opens the Menu with Save enabled; undo the probe edit afterwards so the
        // checks that follow still start clean.
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        int baseline = UndoBaseline(window);
        window.AddDirective("$PARTICLE");
        Dispatcher.UIThread.RunJobs();
        var dirtyMenu = window.ShowMenu();
        Dispatcher.UIThread.RunJobs();
        ForceLayout(dirtyMenu);
        try
        {
            Check.Require(Find<Button>(dirtyMenu, "MenuSave").IsEnabled, "MenuSave must be enabled once the model is dirty");
        }
        finally
        {
            dirtyMenu.Close();
            Dispatcher.UIThread.RunJobs();
        }
        UndoToBaseline(window, baseline);

        // Escape closes the Menu; the editor stays in WorldOverhaul mode.
        var escapeMenu = window.ShowMenu();
        Dispatcher.UIThread.RunJobs();
        ForceLayout(escapeMenu);
        escapeMenu.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = escapeMenu });
        Dispatcher.UIThread.RunJobs();
        Check.Require(!escapeMenu.IsVisible, "Escape must close the Menu window");
        Check.Equal("WorldOverhaul", Find<TextBlock>(window, "StatusMode").Text, "the editor must stay in WorldOverhaul after the Menu closes");

        // Leave the editor in WorldOverhaul / Building for the checks that follow.
        window.SetEditorMode(EditorMode.WorldOverhaul);
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
    }

    static void CheckMeshSelect(EditorWindow window)
    {
        ResetToClean(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        var session = window.Session ?? throw new Exception("no editing session");
        var model = session.Building.Model;

        window.SetMode(WorkspaceMode.Mesh);
        ForceLayout(window);
        Check.Require(tool.MeshMode, "Mesh mode must set the tool's MeshMode flag");
        Check.Require(Find<Control>(window, "MeshesPanel").IsVisible, "Mesh mode must show the Meshes panel");

        // The two model cards (UI-R16): the main model's file name and node count with a Replace
        // action, the underground card empty with an Import action.
        Check.Equal(Path.GetFileName(session.Building.ModelPath), Find<TextBlock>(window, "MainModelName").Text,
            "the Main model card names the model file");
        Check.Equal("4 nodes", Find<TextBlock>(window, "MainModelNodes").Text, "the Main model card counts four nodes");
        var action = Find<Button>(window, "MainModelAction");
        Check.Equal("Replace model…", action.Content as string, "a building that has a model offers Replace model…");
        Check.Require(action.IsEnabled, "the writable fixture's Replace model… must be enabled");
        Check.Equal("no model", Find<TextBlock>(window, "UndergroundModelName").Text, "the fixture has no underground model");
        Check.Equal("", Find<TextBlock>(window, "UndergroundModelNodes").Text, "an empty underground card shows no node count");
        Check.Equal("Import model…", Find<Button>(window, "UndergroundModelAction").Content as string,
            "an empty underground card offers Import model…");

        // The Main model card's sizes (UI-R16-C): Length is the Z extent, Width the X extent, Height
        // the Y extent, and the polygon count keeps the normal brush under 15 000.
        var extent = model.Bounds.Extent;
        var length = Find<TextBlock>(window, "MainModelLength");
        var width = Find<TextBlock>(window, "MainModelWidth");
        var height = Find<TextBlock>(window, "MainModelHeight");
        Check.Equal(Metres(extent.Z), length.Text, "MainModelLength is the model's Z extent");
        Check.Equal(Metres(extent.X), width.Text, "MainModelWidth is the model's X extent");
        Check.Equal(Metres(extent.Y), height.Text, "MainModelHeight is the model's Y extent");
        Check.Equal("44.80 m", length.Text, "the fixture is 44.80 m long");
        Check.Equal("36.00 m", width.Text, "the fixture is 36.00 m wide");
        Check.Equal("5.00 m", height.Text, "the fixture is 5.00 m high");
        var polygons = Find<TextBlock>(window, "MainModelPolygons");
        Check.Equal("360 polygons", polygons.Text, "MainModelPolygons sums the model's triangles");
        CheckBrush(polygons.Foreground, EditorTheme.Text, "the polygon count under 15 000");
        Check.Require(!ModelInfoFormat.IsHeavy(15000), "15 000 polygons must not count as heavy");
        Check.Require(ModelInfoFormat.IsHeavy(15001), "15 001 polygons must count as heavy");

        // The smaller total line under both cards (UI-R16-D): the fixture declares no underground
        // model, so the total is the main model's own count.
        var total = Find<TextBlock>(window, "TotalPolygons");
        Check.Equal("Total polygons: 360", total.Text, "TotalPolygons adds the two cards' polygon counts");
        CheckBrush(total.Foreground, EditorTheme.TextMuted, "the total polygon line under 15 000");

        // Edit nodes (the user's correction of 2026-09-24 — "when edit nodes is pressed, the labels
        // turn on, and the nodes can be individually selected"): off at first, and a click on the
        // model then selects nothing.
        var editNodes = Find<ToggleButton>(window, "EditNodes");
        Check.Require(editNodes.IsVisible, "a model with more than one node must offer Edit nodes");
        Check.Equal("Edit nodes", editNodes.Content as string, "the node toggle is labelled Edit nodes");
        Check.Require(!window.NodeEditing, "node editing must start off");
        Check.Require(window.SelectedMesh == null, "no node is selected before Edit nodes is pressed");

        viewport.Fit();
        Dispatcher.UIThread.RunJobs();
        var mesh0 = model.Meshes[0];
        var centre = viewport.ToScreen(mesh0.Bounds.Center) ?? throw new Exception("node 0's centre is behind the camera");
        var clickWindow = viewport.TranslatePoint(new Point(centre.X, centre.Y), window) ?? throw new Exception("node 0's centre is off the window");
        window.MouseDown(clickWindow, MouseButton.Left);
        window.MouseUp(clickWindow, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.SelectedMesh == null, "with node editing off a click on the model must select nothing");

        // Edit model (UI-R16, the user's correction of 2026-09-24 — "NO. Replace model — Edit model —
        // Edit nodes. 3 different buttons"): the middle of the three, offered for any loaded model and
        // sharing one button row with the other two. A toggle since UI-R18, off at first.
        var editModel = Find<ToggleButton>(window, "EditModel");
        Check.Require(editModel.IsVisible, "a loaded model must offer Edit model");
        Check.Equal("Edit model", editModel.Content as string, "the middle button is labelled Edit model");
        Check.Require(editModel.IsChecked != true, "Edit model must start unpressed");
        Check.Require(!window.ModelEditing, "model editing must start off");
        Check.Require(editModel.Parent is StackPanel, "the Main model card's buttons sit in a StackPanel row");
        Check.Require(ReferenceEquals(editModel.Parent, action.Parent) && ReferenceEquals(editModel.Parent, editNodes.Parent),
            "Replace model…, Edit model and Edit nodes must share one button row");

        // The edit dock (UI-R18, the user's request of 2026-09-24 — "Generate buttons for move, scale
        // and rotate. Make them appear at the center top of the viewer when edit nodes or edit model is
        // clicked"): hidden until one of the two toggles is pressed.
        var dock = Find<Border>(window, "EditDock");
        Check.Require(!dock.IsVisible, "the edit dock must be hidden before either edit toggle is pressed");

        editModel.IsChecked = true;
        ForceLayout(window);
        Check.Require(window.ModelEditing, "pressing Edit model must turn model editing on");
        Check.Require(dock.IsVisible, "pressing Edit model must show the edit dock");
        CheckOverlayCard(dock, "EditDock");
        // The three are exclusive toggles since UI-R19, with Move checked by default.
        foreach (var (name, tooltip) in new[] { ("ToolMove", "Move"), ("ToolScale", "Scale"), ("ToolRotate", "Rotate") })
        {
            var toolButton = Find<ToggleButton>(window, name);
            Check.Require(toolButton.IsVisible, $"{name} must be visible in the edit dock");
            Check.Equal(tooltip, ToolTip.GetTip(toolButton) as string, $"{name}'s tooltip");
            Check.Require(toolButton.IsChecked == (name == "ToolMove"), $"{name} must be checked only for Move");
        }
        Check.Equal(TransformTool.Move, window.ActiveTool, "Move is the default transform tool");

        // Its only effect is that dock: no node editing, no selection (UI-R18 Design 3).
        Check.Require(!window.NodeEditing, "Edit model must not turn node editing on");
        Check.Require(window.SelectedMesh == null, "Edit model must not select anything");

        // Choosing a tool only chooses a gizmo: no selection changes and the model stays as it is
        // (the transforms themselves are checked in ui.mesh.transform, through the gizmo).
        string titleBefore = window.Title ?? "";
        Find<ToggleButton>(window, "ToolMove").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.SelectedMesh == null, "clicking Move must not select anything");
        Check.Require(!window.IsModelDirty, "clicking Move must not transform the model");
        Check.Equal(titleBefore, window.Title ?? "", "clicking Move must not make the window dirty");
        Check.Require(Find<ToggleButton>(window, "ToolMove").IsChecked == true, "clicking the checked Move keeps it checked");

        editModel.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.ModelEditing, "unpressing Edit model must turn model editing off");
        Check.Require(!dock.IsVisible, "unpressing Edit model must hide the edit dock");

        // Pressing Edit nodes switches the view's Labels on and arms the click-to-select path.
        var labels = Find<ToggleButton>(window, "LabelsToggle");
        labels.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        editNodes.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.NodeEditing, "pressing Edit nodes must turn node editing on");
        Check.Require(labels.IsChecked == true, "Edit nodes must switch the Labels toggle on");
        Check.Require(window.Host.Overlay.ShowLabels, "Edit nodes must show the overlay labels");
        Check.Require(dock.IsVisible, "Edit nodes must show the edit dock too");

        window.MouseDown(clickWindow, MouseButton.Left);
        window.MouseUp(clickWindow, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.SelectedMesh != null, "with node editing on a left click selects the node under the pointer");
        Check.Require(tool.MeshHighlight is { } picked && picked.Labels.Length == 3,
            "the selected node is highlighted with three axis-size labels");

        // The same selection driven from code, with the highlight following it.
        window.SelectMesh(2);
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.SelectedMesh == 2, "SelectMesh(2) selects node 2");
        Check.Equal(SizeLabel('X', model.Meshes[2].Bounds.Extent.X), tool.MeshHighlight?.Labels[0],
            "the highlight's first label is the selected node's X size");

        // A left click at a point projecting to empty ground deselects.
        Point? empty = null;
        int vw = Math.Max(1, (int)viewport.Bounds.Width);
        int vh = Math.Max(1, (int)viewport.Bounds.Height);
        foreach (var (px, py) in new[] { (vw - 3, vh - 3), (2, vh - 3), (vw - 3, vh / 2), (2, vh / 2), (vw / 2, vh - 3) })
        {
            if (px <= 0 || py <= 0 || px >= vw || py >= vh) continue;
            if (!viewport.TryPick(new Point(px, py), out _)) { empty = new Point(px, py); break; }
        }
        if (empty is { } emptyLocal)
        {
            var emptyWindow = viewport.TranslatePoint(emptyLocal, window) ?? throw new Exception("the empty point is off the window");
            window.MouseDown(emptyWindow, MouseButton.Left);
            window.MouseUp(emptyWindow, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check.Require(window.SelectedMesh == null, "a left click on empty ground deselects the node");
        }

        // Turning Edit nodes off clears the selection, and leaving Mesh mode turns it off.
        window.SelectMesh(1);
        Dispatcher.UIThread.RunJobs();
        editNodes.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.NodeEditing, "unpressing Edit nodes must turn node editing off");
        Check.Require(window.SelectedMesh == null, "turning Edit nodes off must clear the selection");
        Check.Require(!dock.IsVisible, "with both edit toggles off the edit dock must be hidden again");

        window.SetNodeEditing(true);
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.NodeEditing && editNodes.IsChecked == true, "SetNodeEditing(true) must check the toggle");
        window.SelectMesh(3);
        window.SetModelEditing(true);
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.ModelEditing && editModel.IsChecked == true, "SetModelEditing(true) must check the toggle");
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.NodeEditing, "leaving Mesh mode must turn node editing off");
        Check.Require(!window.ModelEditing, "leaving Mesh mode must turn model editing off");
        Check.Require(!dock.IsVisible, "leaving Mesh mode must hide the edit dock");
        Check.Require(window.SelectedMesh == null, "leaving Mesh mode clears the node selection");
        Check.Require(!tool.MeshMode, "leaving Mesh mode clears the MeshMode flag");
    }

    /// <summary>A model card's size readout: "44.80 m".</summary>
    static string Metres(float metres) =>
        metres.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m";

    /// <summary>The size readout the viewport highlight shows: "X 12.50 m".</summary>
    static string SizeLabel(char axis, float metres) => axis + " " + Metres(metres);

    /// <summary>
    /// The transform gizmo (UI-R19-E), driven through the window's own input pipeline: the three tool
    /// toggles with Move as the default, the exclusive Edit model / Edit nodes, the target rule — whose
    /// pivot is the target's bottom centre since UI-R21, for the whole model and for a node alike — an
    /// axis move free and snapped, Escape, the floor rule on a downward drag (UI-R21 Design 5, for the
    /// whole model and for a node), a snapped ring rotation — on the whole model's one horizontal ring,
    /// which since UI-R22 is the only Rotate handle it offers, while a node keeps all four — a uniform
    /// scale off the white ring that grows upward only (UI-R21 Design 6)
    /// and the same gizmo on one node. Since UI-R20 it also checks that the <c>building.ini</c> objects
    /// follow a whole-model transform by the rule of <see cref="SpatialTransform"/>, that a drag
    /// previews the document while it runs, and that every committed transform is one undo entry which
    /// restores the model as well. Headless has no GL, so the drawing is checked only by the triangles
    /// the gizmo puts into <c>OverlayBatch.Gizmo</c>.
    /// </summary>
    static void CheckMeshTransform(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;

        // The gizmo is grabbed with real presses, so the view gets its full size: every handle then
        // projects well inside it and clear of the floating cards.
        window.Width = 1500;
        window.Height = 950;
        window.SetMode(WorkspaceMode.Mesh);
        ForceLayout(window);
        SetSnap(window, false);

        var loaded = session.Building.Model.Bounds.Extent;
        Check.Require(!window.IsModelDirty, "the model starts clean");

        // Edit model: Move is selected ("Always select move as default"), Edit nodes goes off (the two
        // are exclusive since UI-R19) and the gizmo takes the whole model about its own origin.
        window.SetModelEditing(true);
        Dispatcher.UIThread.RunJobs();
        Check.Equal(TransformTool.Move, window.ActiveTool, "switching Edit model on selects the Move tool");
        Check.Require(Find<ToggleButton>(window, "ToolMove").IsChecked == true, "Move is the checked tool toggle");
        Check.Require(Find<ToggleButton>(window, "ToolRotate").IsChecked != true, "Rotate is unchecked while Move is on");
        Check.Require(Find<ToggleButton>(window, "ToolScale").IsChecked != true, "Scale is unchecked while Move is on");
        Check.Require(Find<ToggleButton>(window, "EditNodes").IsChecked != true, "Edit model must switch Edit nodes off");
        Check.Require(!window.NodeEditing, "Edit model and Edit nodes are exclusive");
        var target = tool.GizmoTarget ?? throw new Exception("Edit model must point the gizmo at the whole model");
        Check.Require(target.MeshIndex == null, "the whole model is the gizmo's target, not a node");
        // UI-R21: the pivot is the model's ORIGIN — the bottom centre of its box, not the world origin
        // (the user's request of 2026-09-24 — "Set the origin on bottom, so 0,0,0 means the building is
        // both centered and on the floor").
        var loadedBox = session.Building.Model.Bounds;
        Check.Near(BottomCentre(loadedBox), target.Pivot, 1e-4f, "the whole model turns about its bottom centre");
        Check.Require(MathF.Abs(target.Pivot.Y - loadedBox.Center.Y) > 1e-3f,
            "the fixture's bottom is not its mid-height, so the pivot is provably not the box centre");

        AimAt(window, GizmoWorld(window));
        foreach (string handle in new[] { "X", "Y", "Z", "XY", "XZ", "YZ", "View" })
            Check.Require(tool.GizmoHandles.Any(h => h.Handle == handle),
                $"the Move gizmo must offer the {handle} handle (it offers {string.Join(", ", tool.GizmoHandles.Select(h => h.Handle))})");
        int moveTriangles = viewport.Overlay?.Gizmo.Count ?? 0;
        Check.Require(moveTriangles > 0, "the Move gizmo must put triangles into the overlay's gizmo layer");

        // An axis move: press the X arrow and push the pointer 60 px further along its own projected
        // direction. Only X changes, and the window turns dirty.
        var cleanConnection = RoadConnection(session);
        var cleanSquare = SquareBounds(session);
        var cleanCaption = CaptionPoints(session);
        int labelsBefore = session.History.Labels.Count;
        var pivotScreen = GizmoPivot(window);
        var xHandle = GizmoHandle(window, "X");
        DragGizmo(window, xHandle, [Outward(pivotScreen, xHandle, 60f)], whileDragging: () =>
        {
            // While the drag runs the session shows a transient document with the objects already
            // moved, and no history entry has been pushed for it (UI-R20 Design 1).
            Check.Require(session.IsPreviewing, "a whole-model drag must preview the moved building.ini");
            Check.Require(MathF.Abs(SquareBounds(session).Min.X - cleanSquare.Min.X) > 0.05f,
                "the previewed document's dead square must already have moved along X");
            Check.Equal(labelsBefore, session.History.Labels.Count, "a preview must push no history entry");
        });
        Check.Require(window.IsModelDirty, "a committed gizmo drag marks the model dirty");
        Check.Require(window.Title?.EndsWith(" *", StringComparison.Ordinal) == true, "the title shows the dirty star after a drag");
        Check.Require(Find<Button>(window, "SaveButton").IsEnabled, "the save button enables once the model is dirty");
        var moved = viewport.Scene?.Bounds ?? default;
        float shift = moved.Min.X - session.Building.Model.Bounds.Min.X;
        Check.Require(shift > 0.05f, $"an X drag outwards must move the model along +X, not by {shift:0.###} m");
        Check.Near(loaded.X, moved.Extent.X, 1e-3f, "a move must not change the model's width");
        Check.Near(loaded.Y, moved.Extent.Y, 1e-3f, "a move must not change the model's height");
        Check.Near(loaded.Z, moved.Extent.Z, 1e-3f, "a move must not change the model's length");
        Check.Near(session.Building.Model.Bounds.Min.Y, moved.Min.Y, 1e-4f, "an X drag must leave the Y bounds alone");
        Check.Near(session.Building.Model.Bounds.Min.Z, moved.Min.Z, 1e-4f, "an X drag must leave the Z bounds alone");
        Check.Equal(Metres(moved.Extent.Z), Find<TextBlock>(window, "MainModelLength").Text, "the card's Length follows the moved model");

        // The building.ini objects moved with it (UI-R20: a Move carries every spatial object), the
        // preview is gone and the whole drag is ONE undo entry.
        Check.Require(!session.IsPreviewing, "the commit must drop the preview");
        Check.Require(session.IsDirty, "a committed whole-model move edits the document too");
        Check.Equal(labelsBefore + 1, session.History.Labels.Count, "a committed drag is exactly one undo entry");
        Check.Equal("Move model", session.History.Labels[0], "the entry is labelled Move model");
        var movedConnection = RoadConnection(session);
        Check.Near(cleanConnection.Front.X + shift, movedConnection.Front.X, 1e-3f, "the connection's front follows the model along X");
        Check.Near(cleanConnection.Back.X + shift, movedConnection.Back.X, 1e-3f, "the connection's back follows the model along X");
        Check.Near(cleanConnection.Front.Z, movedConnection.Front.Z, 1e-3f, "an X move must leave the connection's Z alone");
        var movedSquare = SquareBounds(session);
        Check.Near(cleanSquare.Min.X + shift, movedSquare.Min.X, 1e-3f, "the dead square's near corner follows the model");
        Check.Near(cleanSquare.Max.X + shift, movedSquare.Max.X, 1e-3f, "the dead square's far corner follows the model");
        Check.Near(cleanSquare.Min.Y, movedSquare.Min.Y, 1e-3f, "an X move must leave the dead square's z alone");
        var movedCaption = CaptionPoints(session);
        Check.Equal(cleanCaption.Count, movedCaption.Count, "the caption keeps its two points");
        for (int i = 0; i < movedCaption.Count; i++)
            Check.Near(cleanCaption[i] + new Vector3(shift, 0f, 0f), movedCaption[i], 1e-3f,
                $"caption point {i} follows the model along X");

        // One Ctrl+Z takes the model and the objects back together (UI-R20 Design 3), and Ctrl+Y
        // brings both forward again.
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty, "Undo must put the loaded model back");
        Check.Near(session.Building.Model.Bounds.Min, viewport.Scene?.Bounds.Min ?? default, 1e-4f,
            "Undo must restore the model's bounds");
        Check.Near(cleanConnection.Front, RoadConnection(session).Front, 1e-3f,
            "Undo must put the connection back at its loaded position");
        Check.Require(!session.IsDirty, "Undo must leave the session clean again");
        Check.Require(window.Title?.EndsWith(" *", StringComparison.Ordinal) == false, "the dirty star goes with the Undo");
        window.RedoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.IsModelDirty, "Redo must bring the transformed model back");
        Check.Near(moved.Min.X, viewport.Scene?.Bounds.Min.X ?? 0f, 1e-4f, "Redo must restore the moved bounds");
        Check.Near(movedConnection.Front.X, RoadConnection(session).Front.X, 1e-3f, "Redo must move the connection forward again");
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty && !session.IsDirty, "the second Undo leaves model and document clean");

        // Escape throws a drag away: the model is back where it was before the press, and so is the
        // document — no preview left and no history entry.
        string[] beforeEscapeText = session.Document.Text.Texts.ToArray();
        int labelsBeforeEscape = session.History.Labels.Count;
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();
        AimAt(window, GizmoWorld(window));
        var beforeEscape = viewport.Scene?.Bounds ?? default;
        pivotScreen = GizmoPivot(window);
        xHandle = GizmoHandle(window, "X");
        DragGizmo(window, xHandle, [Outward(pivotScreen, xHandle, 60f)], escape: true);
        Check.Near(beforeEscape.Min, viewport.Scene?.Bounds.Min ?? default, 1e-4f, "Escape must put the model back where the drag started");
        Check.Near(beforeEscape.Max, viewport.Scene?.Bounds.Max ?? default, 1e-4f, "Escape must restore the far corner too");
        Check.Require(!window.IsModelDirty, "a cancelled drag over a clean model leaves it clean");
        Check.Require(!session.IsPreviewing, "Escape must drop the document preview too");
        Check.Equal(labelsBeforeEscape, session.History.Labels.Count, "a cancelled drag pushes no history entry");
        Check.Require(beforeEscapeText.SequenceEqual(session.Document.Text.Texts),
            "a cancelled drag must leave the document exactly as it was");

        // The floor rule (UI-R21 Design 5, the user's request of 2026-09-24 — "when moving, make sure
        // that a building mesh cannot be moved underground"): a Move never takes the target below
        // min(0, its own min Y). The fixture's bottom is already at -0.40, so it cannot go down at all.
        float loadedFloor = viewport.Scene?.Bounds.Min.Y ?? 0f;
        Check.Require(loadedFloor < -0.05f,
            $"the fixture must start partly underground for this check to mean anything (min Y {loadedFloor:0.###})");
        var floorTarget = tool.GizmoTarget ?? throw new Exception("Edit model must point the gizmo at the model");
        Check.Near(0f, floorTarget.MaxDown, 1e-4f, "a target already underground may not be moved down at all");
        int labelsBeforeFloor = session.History.Labels.Count;
        pivotScreen = GizmoPivot(window);
        var yArrow = GizmoHandle(window, "Y");
        // Back along the arrow's own projected direction, through the pivot and well beyond it.
        DragGizmo(window, yArrow, [Outward(pivotScreen, yArrow, -220f)]);
        Check.Near(loadedFloor, viewport.Scene?.Bounds.Min.Y ?? 0f, 1e-3f,
            "dragging the Y arrow down must not push the fixture further underground");
        Check.Require(!window.IsModelDirty, "a fully clamped downward drag leaves the model clean");
        Check.Equal(labelsBeforeFloor, session.History.Labels.Count,
            "a fully clamped downward drag pushes no history entry");

        // The same drag the other way is free: up is never clamped.
        pivotScreen = GizmoPivot(window);
        yArrow = GizmoHandle(window, "Y");
        DragGizmo(window, yArrow, [Outward(pivotScreen, yArrow, 60f)]);
        Check.Require((viewport.Scene?.Bounds.Min.Y ?? 0f) > loadedFloor + 0.05f,
            $"the same Y arrow drag upwards must raise the fixture (min Y {viewport.Scene?.Bounds.Min.Y:0.###} "
            + $"vs {loadedFloor:0.###})");
        ResetToClean(window);
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();

        // Lifted half a metre clear of the floor, the model comes down and STOPS on it: the clamp eats
        // the rest of the drag, so its bottom lands on exactly 0.
        var originFields = new[]
        {
            Find<TextBox>(window, "TransformField0"),
            Find<TextBox>(window, "TransformField1"),
            Find<TextBox>(window, "TransformField2"),
        };
        SetPanelField(originFields[2], "0.50");
        Check.Near(0.50f, viewport.Scene?.Bounds.Min.Y ?? 0f, 1e-3f, "typing Origin Z lifts the fixture clear of the floor");
        Check.Near(0.50f, tool.GizmoTarget?.MaxDown ?? -1f, 1e-3f, "a target half a metre up may move half a metre down");
        AimAt(window, GizmoWorld(window));
        pivotScreen = GizmoPivot(window);
        yArrow = GizmoHandle(window, "Y");
        DragGizmo(window, yArrow, [Outward(pivotScreen, yArrow, -220f)]);
        Check.Near(0f, viewport.Scene?.Bounds.Min.Y ?? 0f, 1e-3f,
            "a downward drag from above the floor must stop exactly on it");
        Check.Near(0f, tool.GizmoTarget?.MaxDown ?? -1f, 1e-3f, "a target standing on the floor has no headroom left");
        ResetToClean(window);
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!session.IsDirty && !window.IsModelDirty, "the floor checks leave the fixture clean");

        // Snapping: with the Snap card on at 0.5 m the shift is a multiple of the step.
        SetSnap(window, true);
        AimAt(window, GizmoWorld(window));
        pivotScreen = GizmoPivot(window);
        xHandle = GizmoHandle(window, "X");
        DragGizmo(window, xHandle, [Outward(pivotScreen, xHandle, 60f)]);
        float snapped = (viewport.Scene?.Bounds.Min.X ?? 0f) - session.Building.Model.Bounds.Min.X;
        Check.Require(MathF.Abs(snapped) > 1e-4f, "the snapped drag must still move the model");
        Check.Near(0f, MathF.Abs(snapped / 0.5f - MathF.Round(snapped / 0.5f)), 1e-3f,
            $"with Snap on at 0.5 m the X shift ({snapped:0.####} m) must be a multiple of 0.5");
        window.ResetModel();
        // ResetModel is outside the history and leaves the document where the drag put it, so its own
        // entry is undone as well before the rotation below measures the ini again.
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!session.IsDirty && !window.IsModelDirty, "the snapped drag is undone, model and document");

        // Rotate: the tool toggles are exclusive and the handles change with the tool.
        window.SetTransformTool(TransformTool.Rotate);
        Dispatcher.UIThread.RunJobs();
        AimAt(window, GizmoWorld(window));
        Check.Equal(TransformTool.Rotate, window.ActiveTool, "SetTransformTool(Rotate) selects Rotate");
        Check.Equal(TransformTool.Rotate, tool.GizmoTool, "the gizmo takes the Rotate tool");
        Check.Require(Find<ToggleButton>(window, "ToolRotate").IsChecked == true, "the Rotate toggle is checked");
        Check.Require(Find<ToggleButton>(window, "ToolMove").IsChecked != true, "choosing Rotate unchecks Move");
        // UI-R22 (the user's request of 2026-09-24 — "Let's allow rotating the entire mesh only on the
        // floor plane"): the WHOLE MODEL offers exactly one Rotate handle, the horizontal "Y" ring.
        // Neither the X nor the Z ring is drawn — they would tilt the building — and nor is the white
        // "View" ring, whose turn is about the view direction.
        var rotateHandles = tool.GizmoHandles.Select(h => h.Handle).ToList();
        Check.Require(rotateHandles.Count == 1 && rotateHandles[0] == "Y",
            $"the whole model's Rotate gizmo must offer exactly the Y ring (it offers {string.Join(", ", rotateHandles)})");
        foreach (string handle in new[] { "X", "Z", "View" })
            Check.Require(!rotateHandles.Contains(handle),
                $"the whole model may only turn in the floor plane, so its Rotate gizmo must not offer the {handle} handle");
        Check.Require(!rotateHandles.Contains("XY") && !rotateHandles.Contains("XZ") && !rotateHandles.Contains("YZ"),
            "the Rotate gizmo has no plane squares");
        Check.Require((viewport.Overlay?.Gizmo.Count ?? 0) != moveTriangles, "the gizmo's geometry changes with the tool");

        // A counter-clockwise quarter arc on the Y ring, snapped to 5°, is a quarter turn about Y: the
        // card's Length and Width swap (44.80 / 36.00 becomes 36.00 / 44.80, either way round).
        var beforeTurnConnection = RoadConnection(session);
        var beforeTurnSquare = SquareBounds(session);
        // Since UI-R21 the turn is about the model's bottom centre, so every distance the check below
        // measures is measured from that pivot in the ground plane, not from the world origin.
        var turnOrigin = GizmoWorld(window);
        var turnPivot = new Vector2(turnOrigin.X, turnOrigin.Z);
        pivotScreen = GizmoPivot(window);
        var yRing = GizmoHandle(window, "Y");
        DragGizmo(window, yRing, [TurnedCcw(pivotScreen, yRing, MathF.PI / 4f), TurnedCcw(pivotScreen, yRing, MathF.PI / 2f)]);
        var turned = viewport.Scene?.Bounds.Extent ?? default;
        Check.Near(loaded.Z, turned.X, 0.01f, "a quarter turn about Y maps the X extent onto the old Z extent");
        Check.Near(loaded.X, turned.Z, 0.01f, "a quarter turn about Y maps the Z extent onto the old X extent");
        Check.Near(loaded.Y, turned.Y, 0.01f, "a turn about Y leaves the height alone");
        Check.Equal(Metres(turned.Z), Find<TextBlock>(window, "MainModelLength").Text, "the card's Length follows the turned model");
        Check.Equal(Metres(turned.X), Find<TextBlock>(window, "MainModelWidth").Text, "the card's Width follows the turned model");

        // A Rotate carries the objects too (UI-R20): the connection front keeps its distance from the
        // pivot with its X and Z offsets swapped up to sign, and the dead square's bounds swap their
        // extents.
        Check.Equal("Rotate model", session.History.Labels[0], "a committed ring turn is labelled Rotate model");
        var turnedConnection = RoadConnection(session);
        var offsetBefore = new Vector2(beforeTurnConnection.Front.X, beforeTurnConnection.Front.Z) - turnPivot;
        var offsetAfter = new Vector2(turnedConnection.Front.X, turnedConnection.Front.Z) - turnPivot;
        Check.Near(offsetBefore.Length(), offsetAfter.Length(), 1e-2f,
            "a turn about the vertical keeps the connection's distance from the pivot");
        Check.Near(MathF.Abs(offsetBefore.Y), MathF.Abs(offsetAfter.X), 0.05f,
            "a quarter turn maps the connection's offset in Z onto its offset in X (up to sign)");
        Check.Near(MathF.Abs(offsetBefore.X), MathF.Abs(offsetAfter.Y), 0.05f,
            "a quarter turn maps the connection's offset in X onto its offset in Z (up to sign)");
        var turnedSquare = SquareBounds(session);
        var squareWas = beforeTurnSquare.Max - beforeTurnSquare.Min;
        var squareNow = turnedSquare.Max - turnedSquare.Min;
        Check.Near(squareWas.Y, squareNow.X, 0.05f,
            $"a quarter turn must swap the dead square's extents ({squareWas} -> {squareNow})");
        Check.Near(squareWas.X, squareNow.Y, 0.05f,
            $"a quarter turn must swap the dead square's extents ({squareWas} -> {squareNow})");

        // Scale: the white ring is the uniform scale. From its radius to twice it doubles the model.
        SetSnap(window, false);
        window.SetTransformTool(TransformTool.Scale);
        Dispatcher.UIThread.RunJobs();
        AimAt(window, GizmoWorld(window));
        Check.Require(Find<ToggleButton>(window, "ToolScale").IsChecked == true, "the Scale toggle is checked");
        Check.Require(Find<ToggleButton>(window, "ToolRotate").IsChecked != true, "choosing Scale unchecks Rotate");
        var beforeScaleBox = viewport.Scene?.Bounds ?? default;
        var beforeScale = beforeScaleBox.Extent;
        var beforeScaleSquare = SquareBounds(session);
        string[] beforeScaleText = session.Document.Text.Texts.ToArray();
        var (squareLineA, squareLineB) = SquareLines(session);
        var scalePivot = GizmoWorld(window);
        pivotScreen = GizmoPivot(window);
        var whiteRing = GizmoHandle(window, "View");
        DragGizmo(window, whiteRing, [pivotScreen + (whiteRing - pivotScreen) * 2f]);
        var doubledBox = viewport.Scene?.Bounds ?? default;
        var doubled = doubledBox.Extent;
        foreach (var (axis, was, now) in new[] { ('X', beforeScale.X, doubled.X), ('Y', beforeScale.Y, doubled.Y), ('Z', beforeScale.Z, doubled.Z) })
            Check.Require(MathF.Abs(now - was * 2f) <= was * 0.04f,
                $"dragging the white ring to twice its radius must double the {axis} extent ({was:0.###} -> {now:0.###})");
        // UI-R21: the scale is about the model's bottom centre, so however far it grows it stays on the
        // floor it was standing on.
        Check.Near(beforeScaleBox.Min.Y, doubledBox.Min.Y, 1e-3f,
            "a scale about the bottom centre must leave the model's floor where it was");

        // A Scale carries the STRUCTURAL objects only (the user's third sentence): the dead square
        // doubles with the model, and every other line — the connection's among them — is byte-identical.
        // "Doubles" is about the pivot since UI-R21, so a corner c goes to pivot + ratio · (c − pivot).
        Check.Equal("Scale model", session.History.Labels[0], "a committed white-ring drag is labelled Scale model");
        var doubledSquare = SquareBounds(session);
        float scaleRatio = beforeScale.X > 1e-4f ? doubled.X / beforeScale.X : 2f;
        var scalePivotXz = new Vector2(scalePivot.X, scalePivot.Z);
        var wantedSquareMin = scalePivotXz + (beforeScaleSquare.Min - scalePivotXz) * scaleRatio;
        var wantedSquareMax = scalePivotXz + (beforeScaleSquare.Max - scalePivotXz) * scaleRatio;
        Check.Near(wantedSquareMin, doubledSquare.Min, wantedSquareMin.Length() * 0.02f + 1e-2f,
            $"a ×{scaleRatio:0.##} scale about {scalePivotXz} must scale the dead square's near corner with it");
        Check.Near(wantedSquareMax, doubledSquare.Max, wantedSquareMax.Length() * 0.02f + 1e-2f,
            $"a ×{scaleRatio:0.##} scale about {scalePivotXz} must scale the dead square's far corner with it");
        string[] afterScaleText = session.Document.Text.Texts.ToArray();
        Check.Equal(beforeScaleText.Length, afterScaleText.Length, "a scale must not add or remove lines");
        var scaleChanged = Enumerable.Range(0, afterScaleText.Length)
            .Where(i => beforeScaleText[i] != afterScaleText[i]).ToList();
        Check.Require(scaleChanged.Count == 2 && scaleChanged.Contains(squareLineA) && scaleChanged.Contains(squareLineB),
            $"a scale must rewrite the dead square's two corner lines and nothing else (it rewrote {string.Join(", ", scaleChanged)})");

        // Reset puts the loaded model back, star and all. The document entries of the drags above are
        // unwound first, since the dirty star now follows the session as well as the model.
        ResetToClean(window);
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty, "Reset model clears the dirty flag");
        Check.Require(window.Title?.EndsWith(" *", StringComparison.Ordinal) == false, "the dirty star goes once the model is reset");
        Check.Near(loaded, viewport.Scene?.Bounds.Extent ?? default, 0.01f, "Reset model restores the original extents");
        Check.Equal(Metres(loaded.Z), Find<TextBlock>(window, "MainModelLength").Text, "the card's Length is restored with the model");

        // Edit nodes: Edit model goes off, the tool is Move again, and there is no gizmo until a node
        // is selected — then it sits on that node's centre and moves only that node.
        window.SetNodeEditing(true);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.ModelEditing, "Edit nodes must switch Edit model off");
        Check.Require(Find<ToggleButton>(window, "EditModel").IsChecked != true, "... and unpress its toggle");
        Check.Equal(TransformTool.Move, window.ActiveTool, "switching Edit nodes on selects Move again");
        Check.Require(tool.GizmoTarget == null, "with no node selected there is no gizmo");
        window.SelectMesh(2);
        Dispatcher.UIThread.RunJobs();
        var nodeTarget = tool.GizmoTarget ?? throw new Exception("a selected node must be the gizmo's target");
        Check.Equal(2, nodeTarget.MeshIndex, "the selected node is the gizmo's target");
        Check.Near(BottomCentre(NodeBounds(window, 2)), nodeTarget.Pivot, 1e-4f,
            "a node's gizmo sits on the bottom centre of its own bounds");
        var highlight = tool.MeshHighlight;
        Check.Require(highlight is { } shown && shown.Labels.Length == 3, "the selected node keeps its box and three size labels");

        AimAt(window, nodeTarget.Pivot);

        // A single node keeps its FULL rotation (UI-R22 — only "the entire mesh" is held to the floor
        // plane): its Rotate gizmo still offers the three axis rings and the white View ring.
        window.SetTransformTool(TransformTool.Rotate);
        Dispatcher.UIThread.RunJobs();
        var nodeRings = tool.GizmoHandles.Select(h => h.Handle).ToList();
        foreach (string handle in new[] { "X", "Y", "Z", "View" })
            Check.Require(nodeRings.Contains(handle),
                $"a node's Rotate gizmo must offer the {handle} ring (it offers {string.Join(", ", nodeRings)})");
        window.SetTransformTool(TransformTool.Move);
        Dispatcher.UIThread.RunJobs();

        var otherNode = NodeBounds(window, 0);
        var ownNode = NodeBounds(window, 2);
        string[] beforeNodeText = session.Document.Text.Texts.ToArray();
        int labelsBeforeNode = session.History.Labels.Count;
        pivotScreen = GizmoPivot(window);
        var zHandle = GizmoHandle(window, "Z");
        DragGizmo(window, zHandle, [Outward(pivotScreen, zHandle, 60f)]);
        Check.Require(window.SelectedMesh == 2, "a gizmo drag must not change the node selection");
        var nodeAfter = NodeBounds(window, 2);
        Check.Require(MathF.Abs(nodeAfter.Min.Z - ownNode.Min.Z) > 0.05f,
            $"a Z drag must move the selected node along Z, not by {nodeAfter.Min.Z - ownNode.Min.Z:0.###} m");
        Check.Near(ownNode.Min.X, nodeAfter.Min.X, 1e-4f, "a Z drag must leave the node's X bounds");
        Check.Near(ownNode.Min.Y, nodeAfter.Min.Y, 1e-4f, "a Z drag must leave the node's Y bounds");
        Check.Equal(otherNode, NodeBounds(window, 0), "moving one node must leave every other node where it was");
        Check.Near(BottomCentre(NodeBounds(window, 2)), tool.GizmoTarget?.Pivot ?? default, 1e-4f,
            "after the drag the gizmo follows the node's new bottom centre");

        // A node drag edits no building.ini object, but it is still one entry of the one undo stack,
        // and undoing it puts the node (and its highlight) back.
        Check.Require(beforeNodeText.SequenceEqual(session.Document.Text.Texts),
            "a node transform must leave the document alone");
        Check.Equal(labelsBeforeNode + 1, session.History.Labels.Count, "a node drag is one undo entry");
        Check.Equal("Move node", session.History.Labels[0], "the entry is labelled Move node");
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(ownNode, NodeBounds(window, 2), "Undo must put node 2 back where it was");
        Check.Require(!window.IsModelDirty, "Undo of the only node transform leaves the model clean");
        Check.Require(tool.MeshHighlight is { } kept && kept.Labels.Length == 3,
            "the node keeps its highlight and three size labels after the Undo");

        // A node obeys the same floor rule as the whole model (UI-R21 Design 5), measured against its
        // OWN bottom: its gizmo's headroom is max(0, its min Y). The node is first stood half a metre
        // clear of the floor through its own Origin field, so the drag below has a known 0.50 m to give
        // up whatever the fixture's node 2 happens to look like, and must then stop on exactly 0.
        int labelsBeforeNodeFloor = session.History.Labels.Count;
        Check.Near(MathF.Max(0f, NodeBounds(window, 2).Min.Y), tool.GizmoTarget?.MaxDown ?? -1f, 1e-4f,
            "a node's gizmo carries its own headroom above the floor, not the whole model's");
        SetPanelField(Find<TextBox>(window, "TransformField2"), "0.50");
        Check.Near(0.50f, NodeBounds(window, 2).Min.Y, 1e-3f, "typing a node's Origin Z lifts that node clear of the floor");
        Check.Near(0.50f, tool.GizmoTarget?.MaxDown ?? -1f, 1e-3f, "the lifted node may come half a metre back down");
        AimAt(window, GizmoWorld(window));
        pivotScreen = GizmoPivot(window);
        var nodeYArrow = GizmoHandle(window, "Y");
        DragGizmo(window, nodeYArrow, [Outward(pivotScreen, nodeYArrow, -220f)]);
        Check.Near(0f, NodeBounds(window, 2).Min.Y, 1e-3f,
            "a downward node drag must stop on the floor, not go through it");
        Check.Near(0f, tool.GizmoTarget?.MaxDown ?? -1f, 1e-3f, "a node standing on the floor has no headroom left");
        Check.Equal(otherNode, NodeBounds(window, 0), "the clamped node drag must leave every other node alone");
        while (session.History.Labels.Count > labelsBeforeNodeFloor)
        {
            window.UndoEdit();
            Dispatcher.UIThread.RunJobs();
        }

        window.ResetModel();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty, "Reset model clears a node transform too");

        // The transform API the gizmo is built on stays public and keeps working on its own.
        window.RotateModel(SceneTransform.Axis.Y, 90);
        Dispatcher.UIThread.RunJobs();
        var byApi = viewport.Scene?.Bounds.Extent ?? default;
        Check.Near(loaded.Z, byApi.X, 0.01f, "RotateModel(Y, 90) still swaps the X and Z extents");
        window.ResetModel();
        window.ScaleModel(2);
        Dispatcher.UIThread.RunJobs();
        Check.Near(loaded.Y * 2f, (viewport.Scene?.Bounds.Extent ?? default).Y, 0.01f, "ScaleModel(2) still doubles every extent");
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();

        // Leaving Mesh mode takes the gizmo with both toggles.
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        Check.Require(tool.GizmoTarget == null, "leaving Mesh mode clears the gizmo");
        Check.Require(!window.ModelEditing && !window.NodeEditing, "leaving Mesh mode unpresses both edit toggles");
        Check.Require((viewport.Overlay?.Gizmo.Count ?? 0) == 0, "no gizmo is drawn outside Mesh mode");

        // Every transform above now pushes a history entry, so the fixture is handed on clean.
        ResetToClean(window);
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!session.IsDirty && !window.IsModelDirty, "ui.mesh.transform must leave the fixture clean");
    }

    /// <summary>Turns the view's Snap card on at its 0.5 m step, or off. The checkbox is flipped through
    /// its other state first, so its handler always runs whatever the previous check left behind.</summary>
    static void SetSnap(EditorWindow window, bool on)
    {
        var snapEnabled = Find<CheckBox>(window, "SnapEnabled");
        Find<ComboBox>(window, "SnapBox").SelectedIndex = 1;   // 0.5 m
        snapEnabled.IsChecked = !on;
        Dispatcher.UIThread.RunJobs();
        snapEnabled.IsChecked = on;
        Dispatcher.UIThread.RunJobs();
        Check.Near(on ? 0.5f : 0f, window.ToolState?.SnapStep ?? -1f, 1e-6f,
            on ? "the Snap card must give the tool a 0.5 m step" : "the Snap card off must leave drags free");
    }

    /// <summary>
    /// Aims the camera so a gizmo pivot projects into a patch of the view where nothing can swallow a
    /// press: clear of the two top cards, of the transform panel, of the mode dock along the bottom and
    /// — this is why it is not simply the view's middle — of the headless "no 3D preview" banner, which
    /// appears two seconds after the window opens and takes every click over the centre of the view.
    /// The pivot is walked to <c>(0.35 w, 0.72 h)</c>, which leaves about 60 px of clearance above and
    /// below for the 100 px gizmo, by panning the camera in its own screen plane (the same rule as
    /// <c>ViewportCamera.Pan</c>); perspective makes that non-linear, so the correction iterates.
    /// </summary>
    static void AimAt(EditorWindow window, Vector3 pivot)
    {
        var viewport = window.Host.Viewport;
        var camera = viewport.Camera;
        camera.Target = pivot;
        Dispatcher.UIThread.RunJobs();

        float height = (float)viewport.Bounds.Height;
        var wanted = new Vector2((float)viewport.Bounds.Width * 0.35f, height * 0.72f);
        for (int pass = 0; pass < 8; pass++)
        {
            if (viewport.ToScreen(pivot) is not { } screen) return;
            var error = wanted - screen;
            if (error.Length() <= 1f) break;
            float unitsPerPx = GizmoMath.UnitsPerPixel(Vector3.Distance(camera.Eye, pivot), camera.FovY, height);
            if (unitsPerPx <= 0f) break;
            var right = camera.Right;
            var up = Vector3.Cross(right, camera.Forward);
            camera.Target += right * (-error.X * unitsPerPx) + up * (error.Y * unitsPerPx);
            Dispatcher.UIThread.RunJobs();
        }
        var landed = viewport.ToScreen(pivot) ?? Vector2.Zero;
        Check.Near(wanted, landed, 6f, $"the camera must put the gizmo pivot at {wanted} in the view");
    }

    /// <summary>One node's bounds in the model the viewport currently shows.</summary>
    static Bounds3 NodeBounds(EditorWindow window, int index)
    {
        var scene = window.Host.Viewport.Scene ?? throw new Exception("the scene was not loaded");
        return scene.Meshes[index].Mesh.Bounds;
    }

    /// <summary>A box's ORIGIN since UI-R21 — the centre of its footprint at its lowest point, which is
    /// where the gizmo sits and what the transform panel's first mode reports. The window's own
    /// <c>OriginOf</c> is private, so the rule is spelled out again here on purpose: the checks must
    /// fail if it ever stops being the bottom centre.</summary>
    static Vector3 BottomCentre(Bounds3 box) => new(box.Center.X, box.Min.Y, box.Center.Z);

    /// <summary>The gizmo target's pivot in world space. Every check that aims the camera or measures a
    /// turn goes through this rather than assuming the world origin, since UI-R21 put the pivot on the
    /// target's bottom centre.</summary>
    static Vector3 GizmoWorld(EditorWindow window) =>
        (window.ToolState?.GizmoTarget ?? throw new Exception("the gizmo has no target")).Pivot;

    /// <summary>The projected grab point of a gizmo handle, in the viewport's own pixels.</summary>
    static Vector2 GizmoHandle(EditorWindow window, string handle)
    {
        var tool = window.ToolState ?? throw new Exception("no tool state");
        foreach (var (name, screen) in tool.GizmoHandles)
            if (name == handle) return screen;
        throw new Exception($"the gizmo has no {handle} handle (it offers {string.Join(", ", tool.GizmoHandles.Select(h => h.Handle))})");
    }

    /// <summary>The gizmo pivot's own projection, which every drag measures from.</summary>
    static Vector2 GizmoPivot(EditorWindow window)
    {
        var target = window.ToolState?.GizmoTarget ?? throw new Exception("the gizmo has no target");
        return window.Host.Viewport.ToScreen(target.Pivot) ?? throw new Exception("the gizmo's pivot is behind the camera");
    }

    /// <summary>A point <paramref name="px"/> pixels further out along a handle's own projected
    /// direction: what pushes an axis drag along that axis.</summary>
    static Vector2 Outward(Vector2 pivot, Vector2 handle, float px)
    {
        var direction = handle - pivot;
        float length = direction.Length();
        return length < 1e-3f ? handle + new Vector2(px, 0f) : handle + direction / length * px;
    }

    /// <summary>A point turned counter-clockwise on screen about the pivot. Screen y grows downwards,
    /// so a quarter turn takes (dx, dy) to (dy, -dx).</summary>
    static Vector2 TurnedCcw(Vector2 pivot, Vector2 point, float radians)
    {
        var d = point - pivot;
        float cos = MathF.Cos(radians), sin = MathF.Sin(radians);
        return pivot + new Vector2(d.X * cos + d.Y * sin, -d.X * sin + d.Y * cos);
    }

    /// <summary>One gizmo drag through the window's real input pipeline: press on the handle, walk the
    /// pointer along <paramref name="path"/>, then release — or press Escape first, which must throw the
    /// drag away before the release. <paramref name="whileDragging"/> runs at the last pointer position
    /// with the drag still open, which is where the document preview can be observed (UI-R20).
    /// Positions are the viewport's own pixels.</summary>
    static void DragGizmo(EditorWindow window, Vector2 from, Vector2[] path, bool escape = false,
        Action? whileDragging = null)
    {
        var viewport = window.Host.Viewport;
        Point InWindow(Vector2 local) =>
            viewport.TranslatePoint(new Point(local.X, local.Y), window)
            ?? throw new Exception($"the gizmo point {local} has no position in the window");

        var at = InWindow(from);
        var under = window.InputHitTest(at) as Control;
        window.MouseDown(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.ToolState?.GizmoDragging == true,
            $"a press on the gizmo at {from} must start a drag (the handle under it was "
            + $"{window.ToolState?.GizmoHover ?? "none"}, the press landed on "
            + $"{under?.Name ?? under?.GetType().Name ?? "nothing"}, banner {window.Host.IsBannerVisible}, "
            + $"handles {string.Join(" ", (window.ToolState?.GizmoHandles ?? []).Select(h => h.Handle))})");
        var last = from;
        foreach (var step in path)
        {
            window.MouseMove(InWindow(step), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            last = step;
        }
        whileDragging?.Invoke();
        if (escape)
        {
            HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Check.Require(window.ToolState?.GizmoDragging != true, "Escape must end the gizmo drag");
        }
        window.MouseUp(InWindow(last), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Check.Require(window.ToolState?.GizmoDragging != true, "the release must end the gizmo drag");
    }

    /// <summary>
    /// The transform panel over the 3D view (UI-R20-D, the user's request of 2026-09-24 — "a
    /// transparant background little menu … center coordinates when moving, length, width and height
    /// when scaling and degrees per axis when rotating"): when it shows, what each tool puts in it,
    /// that a typed value goes through the same one-entry commit the gizmo uses, that the rotation
    /// fields are the target's ABSOLUTE orientation relative to the file (so an undo or a redo brings
    /// the right numbers back and a save zeroes them), that an invalid value only reddens the border,
    /// and that a field the user is typing in is never overwritten by a refresh.
    /// <para>
    /// UI-R21 changed what the three numbers mean (the user's request of 2026-09-24 — "Set the origin on
    /// bottom, so 0,0,0 means the building is both centered and on the floor. Make up the last of the
    /// three coordinates"): the first mode is the target's <b>Origin</b>, its bottom centre, and every
    /// triple is shown Blender-style with the vertical axis LAST — field 0 is file X, field 1 file Z
    /// (depth) and field 2 file Y (up). So typing Z = 0 stands the building on the floor, a typed Z below
    /// the floor is refused like any other invalid value (Design 5) and a typed Height grows the building
    /// upward from the floor it is standing on (Design 6).
    /// </para>
    /// <para>
    /// UI-R22 narrowed the whole model's Rotation row to the vertical field alone (the user's request of
    /// 2026-09-24 — "Let's allow rotating the entire mesh only on the floor plane"): for the model the
    /// first two rows are hidden, label and field, while their text stays "0.0" — the only turn it can be
    /// given leaves X° and Y° at zero — and Move and Scale put all three rows back. A node keeps all
    /// three, which is where the Euler round trip now runs.
    /// </para>
    /// </summary>
    static void CheckTransformPanel(EditorWindow window, string realBuilding, string building)
    {
        ResetToClean(window);
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();
        var session = window.Session ?? throw new Exception("no editing session");
        var viewport = window.Host.Viewport;

        window.Width = 1500;
        window.Height = 950;
        window.SetMode(WorkspaceMode.Mesh);
        ForceLayout(window);
        SetSnap(window, false);
        window.Activate();   // earlier checks opened and closed other windows
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty && !session.IsDirty, "the panel check starts on the loaded fixture");

        var panel = Find<Border>(window, "TransformPanel");
        var caption = Find<TextBlock>(window, "TransformCaption");
        var labels = new[]
        {
            Find<TextBlock>(window, "TransformLabel0"),
            Find<TextBlock>(window, "TransformLabel1"),
            Find<TextBlock>(window, "TransformLabel2"),
        };
        var fields = new[]
        {
            Find<TextBox>(window, "TransformField0"),
            Find<TextBox>(window, "TransformField1"),
            Find<TextBox>(window, "TransformField2"),
        };
        var cardLength = Find<TextBlock>(window, "MainModelLength");
        var cardWidth = Find<TextBlock>(window, "MainModelWidth");
        var loadedExtent = session.Building.Model.Bounds.Extent;

        Check.Require(!window.ModelEditing && !window.NodeEditing, "both edit toggles start off");
        Check.Require(!panel.IsVisible, "with no gizmo target there is no transform panel");

        // ---- Move: the target's ORIGIN, shown with the vertical axis last (UI-R21) ----------
        window.SetModelEditing(true);
        ForceLayout(window);
        Check.Require(panel.IsVisible, "Edit model must show the transform panel");
        CheckBrush(panel.Background, EditorTheme.OverlayCardTranslucent, "the transform panel's background");
        Check.Equal("Origin", caption.Text, "the Move tool's caption is Origin, not Center");
        foreach (var (index, text) in new[] { (0, "X"), (1, "Y"), (2, "Z") })
            Check.Equal(text, labels[index].Text, $"the Move tool's label {index}");
        var box = viewport.Scene?.Bounds ?? default;
        Check.Equal(PanelNumber(box.Center.X, "0.00"), fields[0].Text, "field 0 is the model's centre X");
        Check.Equal(PanelNumber(box.Center.Z, "0.00"), fields[1].Text, "field 1 is the model's centre Z, the depth axis");
        Check.Equal(PanelNumber(box.Min.Y, "0.00"), fields[2].Text, "field 2 is the model's MIN Y, the floor it stands on");
        Check.Require(MathF.Abs(box.Min.Y - box.Center.Y) > 1e-3f,
            $"the fixture's bottom ({box.Min.Y:0.00}) differs from its mid-height ({box.Center.Y:0.00}), "
            + "so field 2 is provably the bottom and not the centre");

        // Typing Z = 0 lifts the building onto the floor: only its height moves, and the connection
        // rises with it.
        int moveLabels = session.History.Labels.Count;
        var connectionBefore = RoadConnection(session);
        float liftBy = 0f - box.Min.Y;
        SetPanelField(fields[2], "0");
        var lifted = viewport.Scene?.Bounds ?? default;
        Check.Near(0f, lifted.Min.Y, 1e-3f, "typing Z = 0 stands the model on the floor");
        Check.Near(box.Min.X, lifted.Min.X, 1e-3f, "lifting the model leaves its X bounds alone");
        Check.Near(box.Min.Z, lifted.Min.Z, 1e-3f, "lifting the model leaves its Z bounds alone");
        Check.Near(connectionBefore.Front.Y + liftBy, RoadConnection(session).Front.Y, 1e-3f,
            "the connection front rises by the same amount as the model");
        Check.Equal(moveLabels + 1, session.History.Labels.Count, "a typed origin is one undo entry");
        Check.Equal("Move model", session.History.Labels[0], "the typed origin is labelled Move model");
        Check.Equal("0.00", fields[2].Text, "the committed field reformats to the value it applied");

        // The floor rule for a typed value (UI-R21 Design 5): standing on the floor, the model cannot be
        // typed below it — the field only reddens, exactly like an unparsable value.
        int sunkLabels = session.History.Labels.Count;
        var beforeSunk = viewport.Scene?.Bounds ?? default;
        SetPanelField(fields[2], "-1");
        CheckBrush(fields[2].BorderBrush, EditorTheme.DangerText, "an underground Origin Z's border");
        Check.Equal(sunkLabels, session.History.Labels.Count, "an underground Origin Z pushes no history entry");
        Check.Near(beforeSunk.Min, viewport.Scene?.Bounds.Min ?? default, 1e-4f,
            "an underground Origin Z changes nothing");
        SetPanelField(fields[2], "0");
        CheckBrush(fields[2].BorderBrush, EditorTheme.InputBorder, "retyping the floor clears the red border");
        Check.Equal(sunkLabels, session.History.Labels.Count, "retyping the value on show pushes no entry either");

        // Typing Y = 10 moves along FILE Z, the depth axis.
        var beforeDepth = viewport.Scene?.Bounds ?? default;
        var connectionDepth = RoadConnection(session);
        float depthDelta = 10f - beforeDepth.Center.Z;
        SetPanelField(fields[1], "10");
        var movedDepth = viewport.Scene?.Bounds ?? default;
        Check.Near(10f, movedDepth.Center.Z, 1e-3f, "typing Y puts the model's centre at 10 along file Z");
        Check.Near(beforeDepth.Center.X, movedDepth.Center.X, 1e-3f, "a typed Y leaves file X alone");
        Check.Near(beforeDepth.Min.Y, movedDepth.Min.Y, 1e-3f, "a typed Y leaves the model on its floor");
        Check.Near(connectionDepth.Front.Z + depthDelta, RoadConnection(session).Front.Z, 1e-3f,
            "the connection moves along file Z by the same delta");
        Check.Near(connectionDepth.Front.X, RoadConnection(session).Front.X, 1e-3f,
            "... with its X unchanged");

        // Typing X = 10 moves along file X, as it always did.
        var beforeAcross = viewport.Scene?.Bounds ?? default;
        var connectionAcross = RoadConnection(session);
        float acrossDelta = 10f - beforeAcross.Center.X;
        SetPanelField(fields[0], "10");
        var movedAcross = viewport.Scene?.Bounds ?? default;
        Check.Near(10f, movedAcross.Center.X, 1e-3f, "typing X puts the model's centre at 10 along file X");
        Check.Near(beforeAcross.Center.Z, movedAcross.Center.Z, 1e-3f, "a typed X leaves file Z alone");
        Check.Near(connectionAcross.Front.X + acrossDelta, RoadConnection(session).Front.X, 1e-3f,
            "the connection moves along file X by the same delta");
        Check.Equal("10.00", fields[0].Text, "the committed field reformats to the value it applied");

        window.UndoEdit();
        window.UndoEdit();
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty && !session.IsDirty, "Undo takes all three typed moves back");
        Check.Near(box.Min, viewport.Scene?.Bounds.Min ?? default, 1e-3f, "the loaded model is back where it was");

        // ---- Scale: the target's extents in the card's naming ------------------------------
        window.SetTransformTool(TransformTool.Scale);
        Dispatcher.UIThread.RunJobs();
        Check.Equal("Size", caption.Text, "the Scale tool's caption");
        foreach (var (index, text) in new[] { (0, "Length"), (1, "Width"), (2, "Height") })
            Check.Equal(text, labels[index].Text, $"the Scale tool's label {index}");
        Check.Equal("44.80", fields[0].Text, "the loaded fixture is 44.80 m long");
        Check.Equal("36.00", fields[1].Text, "the loaded fixture is 36.00 m wide");
        Check.Equal("5.00", fields[2].Text, "the loaded fixture is 5.00 m high");

        string[] beforeHeight = session.Document.Text.Texts.ToArray();
        float floorBeforeHeight = (viewport.Scene?.Bounds ?? default).Min.Y;
        SetPanelField(fields[2], "10");
        var scaledBox = viewport.Scene?.Bounds ?? default;
        var scaled = scaledBox.Extent;
        Check.Near(10f, scaled.Y, 1e-3f, "typing a Height scales the model's Y extent to it");
        Check.Near(loadedExtent.Z, scaled.Z, 1e-3f, "a Height scale leaves the Length alone");
        Check.Near(loadedExtent.X, scaled.X, 1e-3f, "a Height scale leaves the Width alone");
        // UI-R21: it scales about the bottom centre, so a taller building still stands on its floor.
        Check.Near(floorBeforeHeight, scaledBox.Min.Y, 1e-3f, "a typed Height keeps the model on the floor");
        var heightChanged = ChangedLines(beforeHeight, session.Document.Text.Texts);
        Check.Require(heightChanged.Count == 0,
            $"a Y scale must leave every building.ini line alone (it rewrote {string.Join(", ", heightChanged)})");

        var squareBeforeLength = SquareBounds(session);
        string[] connectionBeforeLength = ConnectionLines(session);
        float pivotZBeforeLength = (viewport.Scene?.Bounds ?? default).Center.Z;
        SetPanelField(fields[0], "89.60");
        var stretchedBox = viewport.Scene?.Bounds ?? default;
        var stretched = stretchedBox.Extent;
        Check.Near(loadedExtent.Z * 2f, stretched.Z, 1e-2f, "typing a Length of 89.60 doubles the model's Z extent");
        Check.Near(loadedExtent.X, stretched.X, 1e-3f, "a Length scale leaves the Width alone");
        Check.Near(10f, stretched.Y, 1e-3f, "a Length scale leaves the Height alone");
        // The footprint stays centred on the pivot, so the model's centre Z does not move.
        Check.Near(pivotZBeforeLength, stretchedBox.Center.Z, 1e-2f,
            "a typed Length keeps the footprint centred on the origin it scaled about");
        var squareAfterLength = SquareBounds(session);
        Check.Near(pivotZBeforeLength + (squareBeforeLength.Min.Y - pivotZBeforeLength) * 2f,
            squareAfterLength.Min.Y, 1e-2f, "the dead square's near z corner doubles about the same origin");
        Check.Near(pivotZBeforeLength + (squareBeforeLength.Max.Y - pivotZBeforeLength) * 2f,
            squareAfterLength.Max.Y, 1e-2f, "the dead square's far z corner doubles about the same origin");
        Check.Near(squareBeforeLength.Min.X, squareAfterLength.Min.X, 1e-3f, "a Length scale leaves the dead square's x alone");
        Check.Require(connectionBeforeLength.SequenceEqual(ConnectionLines(session)),
            "a scale must leave the connection's lines byte-identical");

        window.UndoEdit();
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty && !session.IsDirty, "both typed scales undo, model and document");
        Check.Near(loadedExtent, (viewport.Scene?.Bounds ?? default).Extent, 1e-3f, "the loaded extents are back");

        // ---- Rotate: the target's orientation relative to the file on disk -----------------
        window.SetTransformTool(TransformTool.Rotate);
        Dispatcher.UIThread.RunJobs();
        Check.Equal("Rotation", caption.Text, "the Rotate tool's caption");
        foreach (var (index, text) in new[] { (0, "X°"), (1, "Y°"), (2, "Z°") })
            Check.Equal(text, labels[index].Text, $"the Rotate tool's label {index}");
        foreach (var field in fields)
            Check.Equal("0.0", field.Text, "the loaded model stands exactly as the file has it");

        // UI-R22 (the user's request of 2026-09-24 — "Let's allow rotating the entire mesh only on the
        // floor plane"): the WHOLE MODEL shows the vertical row alone — Z°, the third — because that is
        // the only turn it can be given. Rows 0 and 1 keep their text and their _transformShown value
        // (both 0.0, asserted after every turn below) but are hidden, label and field alike.
        Check.Require(labels[2].IsVisible && fields[2].IsVisible,
            "the whole model's Rotation row must show its vertical field");
        Check.Equal("Z°", labels[2].Text, "the shown Rotation row is the vertical one, Z°");
        Check.Require(!labels[0].IsVisible && !fields[0].IsVisible,
            "the whole model's Rotation X° row must be hidden, label and field");
        Check.Require(!labels[1].IsVisible && !fields[1].IsVisible,
            "the whole model's Rotation Y° row must be hidden, label and field");

        // The VERTICAL axis is the third field since UI-R21, so the common quarter turn is typed there.
        string loadedLength = cardLength.Text ?? "";
        string loadedWidth = cardWidth.Text ?? "";
        int rotateLabels = session.History.Labels.Count;
        SetPanelField(fields[2], "90");
        Check.Equal(loadedWidth, cardLength.Text, "a quarter turn about the vertical puts the old Width into the card's Length");
        Check.Equal(loadedLength, cardWidth.Text, "... and the old Length into the card's Width");
        Check.Equal("90.0", fields[2].Text, "the vertical field reads the absolute 90 degrees");
        Check.Equal("0.0", fields[0].Text, "a pure vertical turn leaves the X field at zero");
        Check.Equal("0.0", fields[1].Text, "a pure vertical turn leaves the depth field at zero");
        Check.Equal(rotateLabels + 1, session.History.Labels.Count, "a typed rotation is one undo entry");
        Check.Equal("Rotate model", session.History.Labels[0], "the typed rotation is labelled Rotate model");

        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(loadedLength, cardLength.Text, "Undo restores the card's Length");
        foreach (var field in fields)
            Check.Equal("0.0", field.Text, "the model instance Undo restored carries no turn of its own");
        window.RedoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Equal("90.0", fields[2].Text, "Redo brings the turned instance — and its 90 degrees — back");
        Check.Equal(loadedWidth, cardLength.Text, "Redo turns the model again");

        // Typing the vertical field back to zero puts the building square with the file again.
        SetPanelField(fields[2], "0");
        Check.Equal(loadedLength, cardLength.Text, "typing the vertical back to 0 restores the card's Length");
        foreach (var field in fields)
            Check.Equal("0.0", field.Text, "a zeroed rotation reads 0.0 on every axis");
        Check.Near(loadedExtent, (viewport.Scene?.Bounds ?? default).Extent, 1e-2f,
            "zeroing the vertical field restores the loaded extents");

        // The Rotation row's hiding is undone by the other two tools: Origin and Size always show all
        // three rows, whatever the Rotate row left behind (UI-R22 Design 3).
        foreach (var other in new[] { TransformTool.Move, TransformTool.Scale })
        {
            window.SetTransformTool(other);
            Dispatcher.UIThread.RunJobs();
            Check.Require(labels[0].IsVisible && fields[0].IsVisible,
                $"switching the model to {other} must show the first row again");
            Check.Require(labels[1].IsVisible && fields[1].IsVisible,
                $"switching the model to {other} must show the second row again");
            Check.Require(labels[2].IsVisible && fields[2].IsVisible,
                $"switching the model to {other} must keep the third row");
        }
        window.SetTransformTool(TransformTool.Rotate);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!fields[0].IsVisible && !fields[1].IsVisible,
            "switching the model back to Rotate hides the two horizontal rows again");

        // ---- An invalid value only reddens the border -------------------------------------
        // On the vertical field, the model's only Rotation row since UI-R22.
        int invalidLabels = session.History.Labels.Count;
        var beforeInvalid = (viewport.Scene?.Bounds ?? default).Extent;
        SetPanelField(fields[2], "abc");
        CheckBrush(fields[2].BorderBrush, EditorTheme.DangerText, "an unparsable transform field's border");
        Check.Equal(invalidLabels, session.History.Labels.Count, "an invalid value pushes no history entry");
        Check.Near(beforeInvalid, (viewport.Scene?.Bounds ?? default).Extent, 1e-4f, "an invalid value changes nothing");
        SetPanelField(fields[2], "0");
        CheckBrush(fields[2].BorderBrush, EditorTheme.InputBorder, "a valid transform field's border");

        // ---- A field being typed in is never overwritten by a refresh ----------------------
        fields[2].Focus();
        Dispatcher.UIThread.RunJobs();
        Check.Require(fields[2].IsFocused || fields[2].IsKeyboardFocusWithin, "a transform field must take keyboard focus");
        fields[2].Text = "12";
        window.RotateModel(SceneTransform.Axis.Y, 90);   // any ApplyModel refreshes the panel
        Dispatcher.UIThread.RunJobs();
        Check.Equal("12", fields[2].Text, "a refresh must not overwrite the field the user is typing in");
        fields[2].Text = "0.0";   // restored first, so the blur below applies nothing
        int blurLabels = session.History.Labels.Count;
        Find<ToggleButton>(window, "EditModel").Focus();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(blurLabels, session.History.Labels.Count, "blurring an unchanged field applies nothing");
        window.ResetModel();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty, "the probe rotation is reset");

        // ---- One node ---------------------------------------------------------------------
        window.SetNodeEditing(true);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!panel.IsVisible, "Edit nodes with nothing selected hides the panel");
        window.SelectMesh(2);
        Dispatcher.UIThread.RunJobs();
        Check.Require(panel.IsVisible, "a selected node brings the panel back");
        Check.Equal("Origin", caption.Text, "Edit nodes starts on Move, so the panel shows the node's origin");
        var node2 = NodeBounds(window, 2);
        var node0 = NodeBounds(window, 0);
        Check.Equal(PanelNumber(node2.Center.X, "0.00"), fields[0].Text, "the panel shows the selected node's centre X");
        Check.Equal(PanelNumber(node2.Center.Z, "0.00"), fields[1].Text, "the panel shows the selected node's centre Z (depth)");
        Check.Equal(PanelNumber(node2.Min.Y, "0.00"), fields[2].Text, "the panel shows the selected node's own bottom");

        // The node's highlight labels carry the same shown order (UI-R21 Design 3): X is the file X
        // extent, Y the file Z extent and Z the file Y extent.
        var nodeHighlight = window.ToolState?.MeshHighlight
            ?? throw new Exception("the selected node must be highlighted");
        Check.Equal(SizeLabel('X', node2.Extent.X), nodeHighlight.Labels[0], "the highlight's X label is the node's file X extent");
        Check.Equal(SizeLabel('Y', node2.Extent.Z), nodeHighlight.Labels[1], "the highlight's Y label is the node's file Z extent");
        Check.Equal(SizeLabel('Z', node2.Extent.Y), nodeHighlight.Labels[2], "the highlight's Z label is the node's file Y extent");

        string[] nodeDocBefore = session.Document.Text.Texts.ToArray();
        int nodeLabels = session.History.Labels.Count;
        SetPanelField(fields[0], PanelNumber(node2.Center.X + 5f, "0.00"));
        Check.Near(node2.Center.X + 5f, NodeBounds(window, 2).Center.X, 1e-2f, "typing a centre X moves the selected node");
        Check.Equal(node0, NodeBounds(window, 0), "moving one node leaves every other node where it was");
        Check.Equal(nodeLabels + 1, session.History.Labels.Count, "a typed node move is one undo entry");
        Check.Equal("Move node", session.History.Labels[0], "the typed node move is labelled Move node");
        Check.Require(nodeDocBefore.SequenceEqual(session.Document.Text.Texts), "a node move leaves the document alone");
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(node2, NodeBounds(window, 2), "Undo puts node 2 back");

        window.SetTransformTool(TransformTool.Rotate);
        Dispatcher.UIThread.RunJobs();
        // A single node keeps its full rotation, so all three Rotation rows show for it (UI-R22 Design 3
        // — only "the entire mesh" is held to the floor plane).
        Check.Require(labels[0].IsVisible && fields[0].IsVisible, "a node's Rotation X° row must show");
        Check.Require(labels[1].IsVisible && fields[1].IsVisible, "a node's Rotation Y° row must show");
        Check.Require(labels[2].IsVisible && fields[2].IsVisible, "a node's Rotation Z° row must show");
        foreach (var field in fields)
            Check.Equal("0.0", field.Text, "an untouched node stands exactly as the file has it");

        // A depth roll and then a vertical turn on top of it: the fields still describe the stored
        // orientation exactly, which is where the gimbal rule lives (|sin| of the DEPTH turn is 1). Since
        // UI-R22 the round trip runs on a NODE — the whole model has no depth row to type into any more.
        int nodeEulerLabels = session.History.Labels.Count;
        SetPanelField(fields[1], "90");
        Check.Equal("90.0", fields[1].Text, "a 90 degree roll about the depth axis reads back on its own field");
        SetPanelField(fields[2], "90");
        var shownEuler = new Vector3(PanelValue(fields[0]), PanelValue(fields[1]), PanelValue(fields[2]));
        float gap = QuaternionGap(ModelOrientation.FromEuler(shownEuler),
            ModelOrientation.FromEuler(new Vector3(0f, 90f, 90f)));
        Check.Require(gap <= 1e-5f,
            $"the fields must round-trip the stored orientation (gap {gap:0.#######}, fields {shownEuler})");

        // Zeroing the three fields puts the node back as the file has it.
        SetPanelField(fields[2], "0");
        SetPanelField(fields[1], "0");
        SetPanelField(fields[0], "0");
        foreach (var field in fields)
            Check.Equal("0.0", field.Text, "zeroed rotation fields read 0.0");
        Check.Near(node2.Extent, NodeBounds(window, 2).Extent, 1e-2f,
            "zeroing the three fields restores the node's loaded extents");
        Check.Equal(node0, NodeBounds(window, 0), "the round trip turns node 2 only");
        // Its entries are unwound again, so the one turn below stays the single entry the Undo further
        // down takes back.
        while (session.History.Labels.Count > nodeEulerLabels)
        {
            window.UndoEdit();
            Dispatcher.UIThread.RunJobs();
        }
        foreach (var field in fields)
            Check.Equal("0.0", field.Text, "the node instance the undos restored carries no turn of its own");

        SetPanelField(fields[2], "90");
        Check.Equal("90.0", fields[2].Text, "the node's own orientation reads 90 degrees about the vertical");
        Check.Equal("Rotate node", session.History.Labels[0], "the typed node rotation is labelled Rotate node");
        Check.Equal(node0, NodeBounds(window, 0), "a node rotation turns that node only");

        window.SetNodeEditing(false);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!panel.IsVisible, "turning Edit nodes off hides the panel again");
        window.SetModelEditing(true);
        window.SetTransformTool(TransformTool.Rotate);
        Dispatcher.UIThread.RunJobs();
        foreach (var field in fields)
            Check.Equal("0.0", field.Text, "turning one node leaves the whole model's own orientation alone");
        window.UndoEdit();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!window.IsModelDirty, "Undo of the node turn leaves the model clean");

        // ---- A gizmo turn reads on the same fields, and a save makes it the new zero --------
        // The gizmo's ring names stay the FILE axes, so its "Y" ring is the vertical one — and that
        // reads on the THIRD field now (UI-R21). Since UI-R22 it is also the model's ONLY ring, and the
        // two zero readings below come off the hidden rows, which the panel still keeps up to date.
        SetSnap(window, true);
        AimAt(window, GizmoWorld(window));
        var pivotScreen = GizmoPivot(window);
        var yRing = GizmoHandle(window, "Y");
        DragGizmo(window, yRing, [TurnedCcw(pivotScreen, yRing, MathF.PI / 4f), TurnedCcw(pivotScreen, yRing, MathF.PI / 2f)]);
        SetSnap(window, false);
        Check.Require(fields[2].Text is "90.0" or "-90.0",
            $"a snapped quarter turn on the vertical ring must read ±90.0 on the third field, not {fields[2].Text}");
        Check.Equal("0.0", fields[0].Text, "a pure vertical ring turn leaves the X field at zero");
        Check.Equal("0.0", fields[1].Text, "a pure vertical ring turn leaves the depth field at zero");

        string iniPath = session.Building.IniPath;
        string modelPath = session.Building.ModelPath;
        byte[] iniBytes = File.ReadAllBytes(iniPath);
        byte[] modelBytes = File.ReadAllBytes(modelPath);
        try
        {
            var turnedExtent = (viewport.Scene?.Bounds ?? default).Extent;
            window.SaveBuilding();
            Dispatcher.UIThread.RunJobs();
            Check.Require(!window.IsModelDirty, "the model save clears the model's dirty flag");
            foreach (var field in fields)
                Check.Equal("0.0", field.Text, "a save makes the file's own orientation the new zero");
            Check.Near(turnedExtent, (viewport.Scene?.Bounds ?? default).Extent, 1e-3f,
                "a save keeps the turned model on screen");
        }
        finally
        {
            // The save wrote a turned ini and NMF into the temp copy: put the pristine fixture back
            // and reload, so every later check sees the building it expects.
            CopyFixture(realBuilding, building);
            File.WriteAllBytes(iniPath, iniBytes);
            File.WriteAllBytes(modelPath, modelBytes);
            window.BeginLoad();
            WaitUntil(() => window.Session != null && !ReferenceEquals(window.Session, session),
                TimeSpan.FromSeconds(20), "the fixture did not reload within 20 s");
            Dispatcher.UIThread.RunJobs();
        }

        var reloaded = window.Session ?? throw new Exception("no session after the reload");
        Check.Require(!reloaded.IsDirty && !window.IsModelDirty, "the reloaded fixture is clean again");
        Check.Near(loadedExtent, reloaded.Building.Model.Bounds.Extent, 1e-3f, "the reloaded fixture is the pristine model");
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!panel.IsVisible, "leaving Mesh mode hides the transform panel");
    }

    /// <summary>One transform-panel field, typed and committed with Enter (the Inspector pattern).</summary>
    static void SetPanelField(TextBox field, string text)
    {
        field.Text = text;
        field.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = field });
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A transform-panel field's number, for the round-trip check.</summary>
    static float PanelValue(TextBox field) =>
        float.Parse(field.Text ?? "0", System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The panel's own formatting: invariant fixed point, with a rounded-away minus dropped.</summary>
    static string PanelNumber(float value, string format)
    {
        string text = value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        if (text.Length > 1 && text[0] == '-' && text.Skip(1).All(c => c is '0' or '.')) text = text[1..];
        return text;
    }

    /// <summary>How far two orientations stand apart: 0 for the same rotation, 1 for a half turn
    /// between them (1 - |dot| of the unit quaternions, so the double cover is handled).</summary>
    static float QuaternionGap(Quaternion a, Quaternion b) =>
        1f - MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)));

    /// <summary>The fixture's one ROAD connection, read back from the current document.</summary>
    static (Vector3 Front, Vector3 Back) RoadConnection(EditorSession session)
    {
        var road = ConnectionModel.Parse(session.Document.Text.Texts).Single(c => c.Type == "ROAD");
        return (road.Front, road.Back);
    }

    /// <summary>The three raw lines of that connection's block, for a byte-identity comparison.</summary>
    static string[] ConnectionLines(EditorSession session)
    {
        var texts = session.Document.Text.Texts;
        var road = ConnectionModel.Parse(texts).Single(c => c.Type == "ROAD");
        return [texts[road.DirectiveLine], texts[road.FrontLine], texts[road.BackLine]];
    }

    /// <summary>The fixture's one dead square as the bounds of its two (x, z) corners.</summary>
    static (Vector2 Min, Vector2 Max) SquareBounds(EditorSession session)
    {
        var square = AssemblyModel.Parse(session.Document.Text.Texts).Single(a => a.Kind == AssemblyKind.Square);
        return (Vector2.Min(square.A, square.B), Vector2.Max(square.A, square.B));
    }

    /// <summary>That dead square's two coordinate lines.</summary>
    static (int A, int B) SquareLines(EditorSession session)
    {
        var square = AssemblyModel.Parse(session.Document.Text.Texts).Single(a => a.Kind == AssemblyKind.Square);
        return (square.LineA, square.LineB);
    }

    /// <summary>The fixture's $TEXT_CAPTION points, read through the same marker reader the tools use.</summary>
    static IReadOnlyList<Vector3> CaptionPoints(EditorSession session)
    {
        var document = session.Document;
        var connections = ConnectionModel.Parse(document.Text.Texts);
        var assemblies = AssemblyModel.Parse(document.Text.Texts);
        var markers = MarkerModel.MarkersFrom(document, null, AssemblyModel.BuiltInLines(connections, assemblies));
        return markers.Single(m => m.UpperName == "$TEXT_CAPTION").Points;
    }

    /// <summary>The indices at which two line lists differ (length changes count as a difference).</summary>
    static List<int> ChangedLines(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var changed = new List<int>();
        for (int i = 0; i < Math.Max(before.Count, after.Count); i++)
            if (i >= before.Count || i >= after.Count || before[i] != after[i]) changed.Add(i);
        return changed;
    }

    static void CheckScreenshot(EditorWindow window, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var session = window.Session ?? throw new Exception("no editing session");
        var name = session.Document.Directives.Single(d => d.Name == "$NAME_STR");
        session.Selected = name;

        window.Width = 1500;
        window.Height = 950;
        window.SetMode(WorkspaceMode.Building); // Outline + Inspector, with $NAME_STR selected
        Dispatcher.UIThread.RunJobs();
        Capture(window, Path.Combine(outputDirectory, "building-editor.png"), "building-editor.png");

        // The Meshes panel as UI-R16 left it: the two titled model cards and the total line, with node
        // editing on and node 0 selected (so the review sees the panel it is about) — which since
        // UI-R18 also puts the Move / Scale / Rotate dock over the top centre of the view.
        window.SetMode(WorkspaceMode.Mesh);
        window.SetNodeEditing(true);
        window.SelectMesh(0);
        Dispatcher.UIThread.RunJobs();
        Capture(window, Path.Combine(outputDirectory, "building-editor-mesh.png"), "building-editor-mesh.png");
        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();

        window.Width = 1100;
        window.Height = 700;
        window.SetMode(WorkspaceMode.Building); // still showing $NAME_STR in the Inspector
        Dispatcher.UIThread.RunJobs();
        Capture(window, Path.Combine(outputDirectory, "building-editor-1100x700.png"), "building-editor-1100x700.png");
    }

    static void CheckOpenDialog(string realRoot)
    {
        var dialog = new OpenBuildingDialog(realRoot);
        var page = dialog.LoadPageAsync(BuildingSource.Native, "", 0).GetAwaiter().GetResult();
        Check.Require(page.Total >= 1, "the dialog must list native buildings");
        Check.Require(page.Entries.Any(e => e.Name == "bus_endstation_big"), "the native list must hold bus_endstation_big");
        var search = dialog.LoadPageAsync(BuildingSource.Native, "bus_end", 0).GetAwaiter().GetResult();
        Check.Require(search.Entries.Any(e => e.Name == "bus_endstation_big"), "searching 'bus_end' must find bus_endstation_big");
        Check.Require(search.Total < page.Total, "searching must narrow the native list");
    }

    static void CheckOpenNative(string realRoot)
    {
        var sources = new BuildingSources(realRoot);
        var native = sources.All(BuildingSource.Native).Single(e => e.Name == "bus_endstation_big");
        var nativeWindow = new EditorWindow(new EditorEnvironment(realRoot), native, startGameRenderer: false);
        nativeWindow.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            WaitUntil(() => nativeWindow.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "the native building did not load within 20 s");
            Check.Require(nativeWindow.Title?.Contains("bus_endstation_big", StringComparison.Ordinal) == true, "the title must name the native building");
            Check.Require(nativeWindow.Title?.Contains("native", StringComparison.Ordinal) == true, "the title must mark the native source");
            var session = nativeWindow.Session ?? throw new Exception("the native building did not produce a session");
            Check.Require(!session.IsWritable, "the native session must be read-only");
            Check.Require(!Find<Button>(nativeWindow, "SaveButton").IsEnabled, "Save must be disabled for a native building");
            Check.Equal("read-only (native building)", Find<TextBlock>(nativeWindow, "StatusSave").Text, "the status must say read-only (native building)");
            nativeWindow.SetMode(WorkspaceMode.Mesh);
            Dispatcher.UIThread.RunJobs();
            Check.Require((Find<TextBlock>(nativeWindow, "MainModelName").Text ?? "").EndsWith(".nmf", StringComparison.OrdinalIgnoreCase),
                "the Main model card must name the native model file");
            var nativeAction = Find<Button>(nativeWindow, "MainModelAction");
            Check.Require(!nativeAction.IsEnabled, "Replace model… must be disabled for a read-only native building");
            Check.Equal("read-only building", ToolTip.GetTip(nativeAction) as string, "the disabled action must say why");
            Check.Require(!Find<Button>(nativeWindow, "UndergroundModelAction").IsEnabled,
                "the underground import must be disabled for a read-only native building");
        }
        finally
        {
            nativeWindow.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void CheckOpenWorkshop(string realRoot)
    {
        var sources = new BuildingSources(realRoot);
        Check.Require(sources.SourceHint(BuildingSource.Workshop).Contains("from the launcher's Steam list", StringComparison.Ordinal),
            "the workshop source must use the launcher's Steam cache");
        var page = new OpenBuildingDialog(realRoot).LoadPageAsync(BuildingSource.Workshop, "", 0).GetAwaiter().GetResult();
        Check.Require(page.Total >= 1, "the workshop source must list at least one building entry");
        Check.Require(page.Entries.All(e => Directory.Exists(e.Folder)), "every workshop entry's folder must exist");
    }

    static void CheckOpenDirty(EditorWindow window, string building, string gameRoot)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        var name = session.Document.Directives.Single(d => d.Name == "$NAME_STR");
        session.Apply(session.Document.Replace(name, new DirectiveEdit(name.Name, new[] { "\"Dirty Open\"" }, null, null)), "dirty for open");
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.IsDirty, "the edit must mark the session dirty");

        bool consulted = false;
        window.ConfirmDiscard = () => { consulted = true; return Task.FromResult(false); };
        var target = BuildingStore.LocationOf(building, gameRoot);
        bool opened = window.OpenLocationAsync(target).GetAwaiter().GetResult();
        Check.Require(consulted, "opening a new building over a dirty session must ask first");
        Check.Require(!opened, "answering keep must leave the current building open");
        Check.Require(ReferenceEquals(window.Session, session), "the session must be unchanged after a refused open");

        window.ConfirmDiscard = null;
        session.Undo();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The logical pointer position of a world point, failing the check when it is behind the camera.</summary>
    static Point ToScreenPoint(BuildingViewport viewport, Vector3 world)
    {
        var s = viewport.ToScreen(world) ?? throw new Exception($"world point {world} is behind the camera");
        return new Point(s.X, s.Y);
    }

    /// <summary>One synthetic left press + release at a logical pointer position (ClickCount 0, so a
    /// polyline marker never finishes on a double-click).</summary>
    static void Click(ToolState tool, Point position)
    {
        tool.OnPointerPressed(new ViewportPointerEvent(position, MouseButton.Left, KeyModifiers.None, 0));
        tool.OnPointerReleased(new ViewportPointerEvent(position, MouseButton.Left, KeyModifiers.None, 0));
    }

    static List<string> NonBlankLines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList();

    /// <summary>The file line of the construction section (the first $COST_ line); placement inserts before it.</summary>
    static int FirstCostLine(EditorSession session) =>
        ConnectionModel.ConstructionSectionIndex(session.Document.Text.Texts);

    static void CheckSpatialFixture(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;

        Check.Equal(1, tool.Markers.Count, "the fixture must have exactly one marker");
        var caption = tool.Markers[0];
        Check.Equal(SpatialKind.Polyline, caption.Kind, "the fixture marker must be a caption polyline");
        Check.Equal("caption", caption.Style, "the fixture marker must use the caption style");
        Check.Equal(2, caption.Points.Count, "the caption polyline must have two points");

        Check.Equal(1, tool.Connections.Count, "the fixture must have exactly one connection");
        var road = tool.Connections[0];
        Check.Equal("ROAD", road.Type, "the fixture connection must be a ROAD");
        Check.Require(road.Icon != null, "the ROAD connection must have an icon");

        Check.Equal(1, tool.Assemblies.Count, "the fixture must have exactly one assembly");
        Check.Equal(AssemblyKind.Square, tool.Assemblies[0].Kind, "the fixture assembly must be a square");

        Check.Require(!session.Problems.Any(p => p.Level == ProblemLevel.Error), "the fixture must load without errors");

        var overlay = viewport.Overlay ?? throw new Exception("no overlay batch");
        Check.Require(overlay.Ground.Count >= 1, "the overlay must hold the assembly ground quad");
        Check.Require(overlay.Quads.Count >= 1, "the overlay must hold the ROAD decal quad");
        Check.Require(overlay.Lines.Count >= 1, "the overlay must hold the caption polyline line");
    }

    static void CheckSpatialPlace(EditorWindow window, string outputDirectory)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;

        window.Width = 1500;
        window.Height = 950;
        window.SetMode(WorkspaceMode.Building); // Outline + Inspector
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity; // skip the mesh so placement lands on ground y = 0
        try
        {
            tool.ArmMarker("$VEHICLE_PARKING");
            Click(tool, ToScreenPoint(viewport, new Vector3(3f, 0f, 4f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(3f, 0f, 10f)));
        }
        finally
        {
            viewport.CutHeight = previousCut;
        }
        Dispatcher.UIThread.RunJobs();

        var marker = tool.Markers.Single(m => m.UpperName == "$VEHICLE_PARKING");
        Check.Equal(SpatialKind.Segment, marker.Kind, "the placed bay must be a segment");
        Check.Equal(2, marker.Points.Count, "the placed bay must have two points");
        // Screen→world round-trip (ToScreen → PickRay → PlanePoint) carries ~0.0015 m of float
        // error, so the placement anchors are checked to 2 cm; the four-decimal *format* below is
        // what the file must keep, not the exact world value.
        Check.Near(new Vector3(3f, 0f, 4f), marker.Points[0], 0.02f, "point A of the placed bay");
        Check.Near(new Vector3(3f, 0f, 10f), marker.Points[1], 0.02f, "point B of the placed bay");
        Check.Require(tool.Selection is MarkerSelection placed && placed.Marker.Line == marker.Line, "the placed bay must be selected");
        Check.Require(marker.Line < FirstCostLine(session), "the bay must be inserted before the construction section");
        Check.Equal(6, marker.Directive.Args.Count, "the segment must inline all six coordinate args");
        Check.Require(marker.Directive.Args.All(a => FourDecimals.IsMatch(a)), "every coordinate must have four decimals");
        Capture(window, Path.Combine(outputDirectory, "spatial-after-place.png"), "spatial-after-place.png");

        tool.DuplicateSelected(1);
        Dispatcher.UIThread.RunJobs();
        var copy = ((MarkerSelection)tool.Selection!).Marker;
        var sideways = MarkerModel.Sideways(marker)!.Value;
        Check.Near(marker.Points[0] + sideways * 2.5f, copy.Points[0], 0.001f, "the copy must sit 2.5 m sideways from the original");
        Check.Near(marker.Points[1] + sideways * 2.5f, copy.Points[1], 0.001f, "the copy's far point must sit 2.5 m sideways");
        Check.Require(copy.Line > marker.Line, "the copy must be inserted after the original");
        Capture(window, Path.Combine(outputDirectory, "spatial-after-copy.png"), "spatial-after-copy.png");

        // A synthetic drag of the copy's handle 1 (point B) by +2 m in z rewrites only its head line.
        string[] beforeDrag = session.Document.Text.Texts.ToArray();
        int undoBefore = session.History.Labels.Count;
        var press = ToScreenPoint(viewport, copy.Points[1]);
        var moveTo = ToScreenPoint(viewport, new Vector3(copy.Points[1].X, copy.Points[1].Y, copy.Points[1].Z + 2f));
        tool.OnPointerPressed(new ViewportPointerEvent(press, MouseButton.Left, KeyModifiers.None, 0));
        tool.OnPointerMoved(new ViewportPointerEvent(moveTo, MouseButton.Left, KeyModifiers.None, 0));
        tool.OnPointerReleased(new ViewportPointerEvent(moveTo, MouseButton.Left, KeyModifiers.None, 0));
        Dispatcher.UIThread.RunJobs();
        string[] afterDrag = session.Document.Text.Texts.ToArray();
        var dragChanged = Enumerable.Range(0, beforeDrag.Length).Where(i => beforeDrag[i] != afterDrag[i]).ToList();
        Check.Equal(1, dragChanged.Count, "dragging a handle must rewrite exactly one line");
        Check.Require(dragChanged[0] == copy.Line, "the drag must rewrite only the copy's head line");
        Check.Equal(undoBefore + 1, session.History.Labels.Count, "the drag must be a single undo step");

        tool.LiftSelected(1);
        Dispatcher.UIThread.RunJobs();
        var lifted = tool.Markers.Single(m => m.Line == copy.Line);
        Check.Near(0.25f, lifted.Points[0].Y, 0.001f, "Lift must raise point A to 0.25");
        Check.Near(0.25f, lifted.Points[1].Y, 0.001f, "Lift must raise point B to 0.25");

        tool.DeleteSelected();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(1, tool.Markers.Count(m => m.UpperName == "$VEHICLE_PARKING"), "Delete must remove the copy");

        session.Undo();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(2, tool.Markers.Count(m => m.UpperName == "$VEHICLE_PARKING"), "Undo must restore the copy");

        session.Undo();
        Dispatcher.UIThread.RunJobs();
        var restored = tool.Markers.Where(m => m.UpperName == "$VEHICLE_PARKING").OrderBy(m => m.Line).ToArray();
        Check.Equal(2, restored.Length, "two bays must remain after the second Undo");
        Check.Require(restored.All(m => m.Points.All(p => MathF.Abs(p.Y) < 0.001f)), "the second Undo must drop the copy's height back to 0");

        ResetToClean(window);
    }

    static void CheckSpatialConnection(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();
        var bounds = viewport.SceneBounds;

        tool.ArmConnection("ROAD");
        Click(tool, ToScreenPoint(viewport, new Vector3(bounds.Max.X - 0.5f, 0f, 0f)));
        Dispatcher.UIThread.RunJobs();

        Check.Equal(2, tool.Connections.Count, "placing must add one ROAD connection");
        var placed = tool.Connections.Single(c => MathF.Abs(c.Front.X - bounds.Max.X) < 0.01f);
        Check.Near(bounds.Max.X, placed.Front.X, 0.001f, "the placed ROAD must anchor on the +x edge");
        Check.Equal(8f, ConnectionModel.DecalSize(placed), "a ROAD decal must be 8 m wide");
        Check.Require(placed.DirectiveLine < FirstCostLine(session), "the ROAD must be inserted before the construction section");

        // A second ROAD 4 m away violates the 6 m spacing, which the analysis flags as an Error.
        session.Apply(ConnectionModel.InsertBlock(session.Document,
            ConnectionModel.Block("ROAD", new Vector3(bounds.Max.X, 0f, 4f), new Vector3(bounds.Max.X - 2f, 0f, 4f))),
            "Place second road");
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Problems.Any(p => p.Level == ProblemLevel.Error && p.Kind == "spacing"),
            "a too-close ROAD must become a spacing Error");
        Check.Require(!Find<Button>(window, "SaveButton").IsEnabled, "Save must be disabled by the spacing Error");

        var invalid = tool.Connections.Single(c => c.Type == "ROAD" && MathF.Abs(c.Front.Z - 4f) < 0.01f);
        Check.Require(tool.SelectByLine(invalid.DirectiveLine), "the invalid ROAD must be selectable by its line");
        tool.DeleteSelected();
        Dispatcher.UIThread.RunJobs();
        Check.Require(!session.Problems.Any(p => p.Level == ProblemLevel.Error), "deleting the invalid ROAD must clear the error");
        Check.Require(Find<Button>(window, "SaveButton").IsEnabled, "Save must be enabled again after the delete");

        ResetToClean(window);
    }

    static void CheckSpatialAssembly(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            tool.ArmAssembly("WATER_DEAD_SQUARE");
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 5f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(8f, 0f, 8f)));

            tool.ArmAssembly("PEDESTRIAN_DEAD");
            Click(tool, ToScreenPoint(viewport, new Vector3(10f, 0f, 10f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(14f, 0f, 10f)));
        }
        finally
        {
            viewport.CutHeight = previousCut;
        }
        Dispatcher.UIThread.RunJobs();

        var water = tool.Assemblies.Single(a => a.Type == "WATER_DEAD_SQUARE");
        var pedestrian = tool.Assemblies.Single(a => a.Type == "PEDESTRIAN_DEAD");
        Check.Require(water.HeightLine != null, "a water square must have a height line");
        Check.Equal("0.0000", session.Document.Text.Lines[water.HeightLine!.Value].Text.Trim(), "the water square height must be 0.0000");
        Check.Require(pedestrian.SecondDirectiveLine != null, "a pedestrian strip must have a second directive line");
        Check.Require(tool.SelectByLine(water.DirectiveLine), "the water square must be selectable by its directive line");
        Check.Require(tool.SelectByLine(pedestrian.DirectiveLine), "the pedestrian strip must be selectable by its first directive line");
        Check.Require(tool.SelectByLine(pedestrian.SecondDirectiveLine!.Value), "the pedestrian strip must be selectable by its second directive line");

        string[] before = session.Document.Text.Texts.ToArray();
        tool.SetAssembly(water, new Vector2(6f, 6f), new Vector2(9f, 9f), water.Height);
        Dispatcher.UIThread.RunJobs();
        string[] after = session.Document.Text.Texts.ToArray();
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        Check.Equal(2, changed.Count, "editing a square must change exactly two lines");
        Check.Require(changed.Contains(water.LineA) && changed.Contains(water.LineB), "editing a square must change only its A and B lines");

        ResetToClean(window);
    }

    static void CheckSpatialSave(EditorWindow window, string gameRoot)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        string iniPath = session.Building.IniPath;
        byte[] originalBytes = File.ReadAllBytes(iniPath);
        string originalText = BuildingStore.DecodeText(originalBytes, iniPath);
        try
        {
            var tool = window.ToolState ?? throw new Exception("no tool state");
            var viewport = window.Host.Viewport;
            viewport.Fit();
            Dispatcher.UIThread.RunJobs();

            float previousCut = viewport.CutHeight;
            viewport.CutHeight = float.NegativeInfinity;
            try
            {
                tool.ArmMarker("$VEHICLE_PARKING");
                Click(tool, ToScreenPoint(viewport, new Vector3(3f, 0f, 4f)));
                Click(tool, ToScreenPoint(viewport, new Vector3(3f, 0f, 10f)));
            }
            finally
            {
                viewport.CutHeight = previousCut;
            }
            Dispatcher.UIThread.RunJobs();

            var result = session.Save(gameRoot);
            Check.Require(result.Saved, "saving the placed bay must succeed: " + result.Message);
            Check.Require(!session.IsDirty, "the session must be clean after saving");

            string savedText = BuildingStore.DecodeText(File.ReadAllBytes(iniPath), iniPath);
            var beforeNonBlank = NonBlankLines(originalText);
            var afterNonBlank = NonBlankLines(savedText);
            Check.Equal(beforeNonBlank.Count + 1, afterNonBlank.Count, "saving the bay must add exactly one non-blank line");
            int parking = afterNonBlank.FindIndex(l => l.StartsWith("$VEHICLE_PARKING", StringComparison.OrdinalIgnoreCase));
            Check.Require(parking >= 0, "the saved file must hold the new bay");
            var without = afterNonBlank.Where((_, i) => i != parking).ToList();
            Check.Require(without.SequenceEqual(beforeNonBlank), "the saved file must equal the original plus the new bay");
        }
        finally
        {
            // Rewind the placement and re-save the fixture so the session's building snapshot and
            // clean point both agree with the original bytes again. Leaving the bay snapshot behind
            // here would make the later ui.edit.save see a false "changed on disk" conflict (its
            // expected bytes would still carry the bay while the disk holds the restored fixture).
            try
            {
                session.Undo();
                Dispatcher.UIThread.RunJobs();
                if (session.IsDirty)
                {
                    var restore = session.Save(gameRoot);
                    Check.Require(restore.Saved, "re-saving the restored fixture must succeed: " + restore.Message);
                }
            }
            finally
            {
                File.WriteAllBytes(iniPath, originalBytes);
                ResetToClean(window);
            }
        }
    }

    static void CheckSpatialUnderground(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        var toggle = Find<ToggleButton>(window, "UndergroundToggle");
        var status = Find<TextBlock>(window, "StatusUnderground");
        var viewport = window.Host.Viewport;
        var tool = window.ToolState ?? throw new Exception("no tool state");

        // The Underground model card (UI-R15 / UI-R16) mirrors the declaration.
        window.SetMode(WorkspaceMode.Mesh);
        ForceLayout(window);
        var rowName = Find<TextBlock>(window, "UndergroundModelName");
        var rowNodes = Find<TextBlock>(window, "UndergroundModelNodes");
        var rowAction = Find<Button>(window, "UndergroundModelAction");
        var rowLength = Find<TextBlock>(window, "UndergroundModelLength");
        var rowPolygons = Find<TextBlock>(window, "UndergroundModelPolygons");
        var total = Find<TextBlock>(window, "TotalPolygons");
        Check.Equal("no model", rowName.Text, "the Underground model card starts empty");
        Check.Equal("Import model…", rowAction.Content as string, "an empty underground card offers Import model…");

        Check.Require(toggle.IsEnabled, "the underground toggle must be enabled without a declaration");
        var tip = ToolTip.GetTip(toggle) as string ?? "";
        Check.Require(tip.Contains("no $UNDERGROUND_MESH_WORKSHOP", StringComparison.Ordinal),
            "the tooltip must explain the missing declaration");

        window.ShowUndergroundView(true);
        Dispatcher.UIThread.RunJobs();
        Check.Require(viewport.ShowUnderground, "ShowUndergroundView(true) must enable the underground view");
        Check.Require(tool.UndergroundView, "ShowUndergroundView(true) must set the tool's UndergroundView");
        window.ShowUndergroundView(false);
        Dispatcher.UIThread.RunJobs();
        Check.Require(!viewport.ShowUnderground, "ShowUndergroundView(false) must disable the underground view");
        Check.Require(!tool.UndergroundView, "ShowUndergroundView(false) must clear the tool's UndergroundView");

        session.Apply(UndergroundMesh.ApplyPaths(session.Document, "missing.nmf", "missing.mtl"), "add underground");
        Dispatcher.UIThread.RunJobs();
        Check.Require(toggle.IsEnabled, "the underground toggle must enable once a declaration exists");
        WaitUntil(() => status.Text?.Contains("Underground mesh file not found", StringComparison.Ordinal) == true,
            TimeSpan.FromSeconds(10), "the missing underground model must report an error");
        Check.Require(window.Session != null, "the window must keep working after a failed underground load");
        Check.Equal("missing.nmf", rowName.Text, "the card names the declared underground model");
        Check.Equal("Replace model…", rowAction.Content as string, "a declared underground model offers Replace model…");
        WaitUntil(() => rowNodes.Text == "not found", TimeSpan.FromSeconds(10),
            "the card must report a declared underground model it cannot read");
        Check.Equal("", rowLength.Text, "a model that cannot be read has no size to show");
        Check.Equal("", rowPolygons.Text, "a model that cannot be read has no polygon count to show");

        session.Undo();
        Dispatcher.UIThread.RunJobs();
        Check.Require(toggle.IsEnabled, "Undo must keep the underground toggle enabled");
        Check.Equal("no model", rowName.Text, "Undo must empty the Underground model card again");

        // Import model… on the underground card (UI-R15-D): a copy of the fixture's NMF and MTL
        // outside the building folder is copied in, declared, and measured in the card. The picker is
        // answered by the PickUndergroundFile hook — the model first, then the MTL beside it.
        string temp = Path.Combine(Path.GetTempPath(), "building-editor-underground", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string folder = session.Building.Folder;
            string nmf = Path.Combine(temp, "underground_smoke.nmf");
            string mtl = Path.Combine(temp, "underground_smoke.mtl");
            File.Copy(Path.Combine(folder, "two_floor_test.nmf"), nmf);
            File.Copy(Path.Combine(folder, "two_floor_test.mtl"), mtl);
            int picks = 0;
            window.PickUndergroundFile = () => Task.FromResult<string?>(picks++ == 0 ? nmf : mtl);
            rowAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            WaitUntil(() => rowNodes.Text == "4 nodes", TimeSpan.FromSeconds(20),
                "the imported underground model must report its four nodes");
            Check.Equal("underground_smoke.nmf", rowName.Text, "the card names the imported underground model");
            Check.Equal("Replace model…", rowAction.Content as string, "an imported underground model offers Replace model…");

            // The underground card carries its own sizes and polygon count, and the total line adds
            // both models together (UI-R16-C / UI-R16-D; the copy is the fixture's own model).
            Check.Equal("44.80 m", rowLength.Text, "the underground card's Length is the declared model's Z extent");
            Check.Equal("36.00 m", Find<TextBlock>(window, "UndergroundModelWidth").Text,
                "the underground card's Width is the declared model's X extent");
            Check.Equal("5.00 m", Find<TextBlock>(window, "UndergroundModelHeight").Text,
                "the underground card's Height is the declared model's Y extent");
            Check.Equal("360 polygons", rowPolygons.Text, "the underground card counts the declared model's triangles");
            Check.Equal("Total polygons: 720", total.Text, "TotalPolygons adds the main and underground models");
            Check.Require(File.Exists(Path.Combine(folder, "underground_smoke.nmf")), "the import must copy the NMF into the building folder");
            Check.Require(File.Exists(Path.Combine(folder, "underground_smoke.mtl")), "the import must copy the MTL into the building folder");
            Check.Equal("underground_smoke.nmf", UndergroundMesh.Declaration(session.Document.Text.Texts)?.NmfPath,
                "the import must declare the copied model");
        }
        finally
        {
            window.PickUndergroundFile = null;
            try { Directory.Delete(temp, recursive: true); } catch (Exception) { /* a temp folder left behind is not a failure */ }
        }

        window.SetMode(WorkspaceMode.Building);
        Dispatcher.UIThread.RunJobs();
        ResetToClean(window);
    }

    /// <summary>The three snap steps mirror <c>EditorWindow.SnapSteps</c>; the dropdown's
    /// <c>SelectedIndex</c> is its step.</summary>
    static float SnapStepOf(ComboBox box) => box.SelectedIndex switch
    {
        0 => 0.25f,
        1 => 0.5f,
        _ => 1f,
    };

    /// <summary>F1 cycles the grid + snapping (window-wide, even with a text box focused) and F3
    /// toggles the underground view, both through the window's real key pipeline.</summary>
    static void CheckKeys(EditorWindow window)
    {
        ResetToClean(window);
        var viewport = window.Host.Viewport;
        var grid = Find<ToggleButton>(window, "GridToggle");
        var snapEnabled = Find<CheckBox>(window, "SnapEnabled");
        var snapBox = Find<ComboBox>(window, "SnapBox");
        var underground = Find<ToggleButton>(window, "UndergroundToggle");
        var tool = window.ToolState ?? throw new Exception("no tool state");

        // Start from the defaults explicitly (and a known dropdown step): grid on, snapping off,
        // underground off, 1 m step.
        grid.IsChecked = true;
        snapEnabled.IsChecked = false;
        underground.IsChecked = false;
        snapBox.SelectedIndex = 2;
        Dispatcher.UIThread.RunJobs();

        // F1: grid on + snap off -> grid on + snap on.
        HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F1, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Require(grid.IsChecked == true, "F1 must keep the grid on when turning snapping on");
        Check.Require(snapEnabled.IsChecked == true, "F1 must turn snapping on from grid + snap off");
        Check.Equal(SnapStepOf(snapBox), tool.SnapStep, "F1 snapping must set the tool's step to the dropdown's step");

        // F1: grid on + snap on -> grid off + snap off.
        HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F1, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Require(grid.IsChecked == false, "F1 must turn the grid off from grid + snap on");
        Check.Require(snapEnabled.IsChecked == false, "F1 must turn snapping off from grid + snap on");
        Check.Equal(0f, tool.SnapStep, "F1 must clear the tool's step when snapping turns off");

        // F1: grid off -> grid on, snapping unchanged.
        HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F1, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Require(grid.IsChecked == true, "F1 must turn the grid on from grid off");
        Check.Require(snapEnabled.IsChecked == false, "F1 from grid off must leave snapping alone");

        // F1 still works while the Outline search box has focus, and types nothing into it.
        window.SetMode(WorkspaceMode.Building); // the Outline is part of the Building panel
        var search = Find<TextBox>(window, "OutlineSearch");
        search.Focus();
        Dispatcher.UIThread.RunJobs();
        string before = search.Text ?? "";
        HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F1, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Require(grid.IsChecked == true && snapEnabled.IsChecked == true,
            "F1 must cycle grid + snap on while the Outline search box has focus");
        Check.Equal(before, search.Text ?? "", "F1 must not type into the focused search box");

        // F3 toggles the underground view on, then off.
        HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F3, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Require(underground.IsChecked == true, "F3 must check the Underground toggle");
        Check.Require(viewport.ShowUnderground, "F3 must enable the underground view");
        HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.F3, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Check.Require(underground.IsChecked == false, "F3 must uncheck the Underground toggle");
        Check.Require(!viewport.ShowUnderground, "F3 must disable the underground view");

        // Restore the defaults: grid on, snapping off, underground off, 0.5 m step. (Before the undo
        // checks below, so a failure there cannot leave snapping on for the road checks.)
        grid.IsChecked = true;
        snapEnabled.IsChecked = false;
        underground.IsChecked = false;
        snapBox.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();

        CheckUndoRedoKeys(window);
    }

    /// <summary>Ctrl+Z undoes and Ctrl+Y redoes the session wherever the focus sits (UI-R9b-I): the
    /// viewport, a mode toggle in the dock — everywhere but the ini TextBox, which keeps the keys for
    /// its own text undo. The probe directive is always unwound again.</summary>
    static void CheckUndoRedoKeys(EditorWindow window)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        var viewport = window.Host.Viewport;
        int baseline = UndoBaseline(window);
        int clean = session.Document.Directives.Count;
        window.AddDirective("$WORKERS_NEEDED");
        Dispatcher.UIThread.RunJobs();
        int added = session.Document.Directives.Count;

        void UndoRedoFrom(string what)
        {
            HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.Z, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Check.Equal(clean, session.Document.Directives.Count, $"Ctrl+Z with {what} focused must undo the added directive");
            HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.Y, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Check.Equal(added, session.Document.Directives.Count, $"Ctrl+Y with {what} focused must redo it");
        }

        try
        {
            Check.Equal(clean + 1, added, "adding $WORKERS_NEEDED must add one directive");

            window.SetMode(WorkspaceMode.Building);
            ForceLayout(window);
            window.Activate(); // the run opened and closed other windows in between
            Dispatcher.UIThread.RunJobs();
            // A free patch of the view: clear of the two top cards, of the mode dock along the bottom
            // and of the headless "no 3D preview" banner in the middle.
            var free = new Point(viewport.Bounds.Width * 0.22, viewport.Bounds.Height * 0.62);
            var viewportAt = viewport.TranslatePoint(free, window)
                ?? throw new Exception("the viewport has no position in the window");
            window.MouseDown(viewportAt, MouseButton.Left);
            window.MouseUp(viewportAt, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var hit = window.InputHitTest(viewportAt) as Control;
            Check.Require(viewport.IsFocused,
                $"a click on the viewport must give it keyboard focus for Ctrl+Z (clicked {viewportAt}, hit "
                + $"{hit?.Name ?? hit?.GetType().Name ?? "nothing"}, banner {window.Host.IsBannerVisible})");
            UndoRedoFrom("the viewport");

            Find<ToggleButton>(window, "ModeBuilding").Focus();
            Dispatcher.UIThread.RunJobs();
            UndoRedoFrom("ModeBuilding");

            // Every text box keeps Ctrl+Z for its own undo stack — the Outline search box included.
            var search = Find<TextBox>(window, "OutlineSearch");
            search.Focus();
            Dispatcher.UIThread.RunJobs();
            Check.Require(search.IsFocused, "the Outline search box must take keyboard focus for its own undo");
            HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.Z, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Check.Equal(added, session.Document.Directives.Count,
                "Ctrl+Z inside the Outline search box must leave the session's directives alone");

            // The ini editor keeps Ctrl+Z for its own text undo: the document must not change there.
            window.SetMode(WorkspaceMode.EditIni);
            ForceLayout(window);
            var iniBox = Find<TextBox>(window, "TextBox");
            iniBox.Focus();
            Dispatcher.UIThread.RunJobs();
            Check.Require(iniBox.IsFocused, "the ini TextBox must take keyboard focus for its own undo");
            HeadlessWindowExtensions.KeyPressQwerty(window, PhysicalKey.Z, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Check.Equal(added, session.Document.Directives.Count,
                "Ctrl+Z inside the ini TextBox must leave the session's directives alone");
        }
        finally
        {
            window.SetMode(WorkspaceMode.Building);
            Dispatcher.UIThread.RunJobs();
            UndoToBaseline(window, baseline); // drop the probe directive again
        }
        Check.Equal(clean, session.Document.Directives.Count, "the probe directive must be undone");
    }

    static void CheckRoadsTools(EditorWindow window)
    {
        var tool = window.ToolState ?? throw new Exception("no tool state");

        Check.Equal(0, tool.Roads.Count, "the fixture must have no vehicle roads");
        Check.Equal(0, (tool.GeneratedGraph?.Nodes.Count ?? 0) + (tool.GeneratedGraph?.Edges.Count ?? 0), "the fixture must have an empty graph");

        window.SetMode(WorkspaceMode.Routing);
        ForceLayout(window);
        Find<ComboBox>(window, "RoutingFormat").SelectedItem = "WorldOverhaul road tools";
        ForceLayout(window);
        foreach (var name in new[] { "RoadToolSelect", "RoadToolRoad", "RoadToolCurve" })
            _ = Find<Button>(window, name);

        var roadButton = Find<Button>(window, "RoadToolRoad");
        roadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.Equal(RoadTool.Road, tool.RoadToolKind, "clicking the Road tool button must arm the Road tool");
        var curveButton = Find<Button>(window, "RoadToolCurve");
        curveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.Equal(RoadTool.Curve, tool.RoadToolKind, "clicking the Curve tool button must arm the Curve tool");
        Find<Button>(window, "RoadToolSelect").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Check.Equal(RoadTool.Select, tool.RoadToolKind, "clicking the Select tool button must arm the Select tool");

        // Native mode hides the feature entirely.
        window.SetEditorMode(EditorMode.Native);
        Dispatcher.UIThread.RunJobs();
        Check.Equal(0, tool.Roads.Count, "Native mode must clear the roads list");
        Check.Require(tool.GeneratedGraph == null, "Native mode must hide the generated graph");
        tool.ArmRoadTool(RoadTool.Road);
        Check.Equal(RoadTool.Select, tool.RoadToolKind, "arming a road tool in Native mode must be a no-op");
        window.SetEditorMode(EditorMode.WorldOverhaul);
        Find<ComboBox>(window, "RoutingFormat").SelectedItem = "WorldOverhaul road tools";
        Dispatcher.UIThread.RunJobs();
    }

    static void CheckRoadsDraw(EditorWindow window)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        int baseline = UndoBaseline(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity; // skip the mesh so placement lands on ground y = 0
        try
        {
            tool.ArmRoadTool(RoadTool.Road);
            Click(tool, ToScreenPoint(viewport, new Vector3(-19f, 0f, 14.5f))); // road connection front
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 0f)));       // free dead end
        }
        finally { viewport.CutHeight = previousCut; }
        Dispatcher.UIThread.RunJobs();

        Check.Equal(1, tool.Roads.Count, "drawing must add exactly one road");
        var road = tool.Roads[0];
        Check.Require(road.StartBind is { Kind: BindKind.Connection, Index: 0 }, "the road must start bound to road connection 0");
        Check.Require(tool.SelectedRoad?.Id == road.Id, "the drawn road must be selected");
        Check.Require(tool.GeneratedGraph is { } graph && graph.Nodes.Count > 0 && graph.Edges.Count > 0, "the drawn road must generate a graph");

        string text = string.Join("\n", session.Document.Text.Texts);
        Check.Require(text.Contains("$VEHICLE_ROAD", StringComparison.Ordinal), "the document must hold the road directive");
        Check.Require(text.Contains("$VEHICLE_GRAPH_NODE", StringComparison.Ordinal), "the document must hold graph nodes");
        Check.Require(text.Contains("$VEHICLE_GRAPH_EDGE", StringComparison.Ordinal), "the document must hold graph edges");

        int roadLine = text.IndexOf("$VEHICLE_ROAD", StringComparison.Ordinal);
        int nodeLine = text.IndexOf("$VEHICLE_GRAPH_NODE", StringComparison.Ordinal);
        Check.Require(roadLine >= 0 && nodeLine > roadLine, "the graph block must follow the road directive");

        UndoToBaseline(window, baseline);
    }

    static void CheckRoadsCurve(EditorWindow window)
    {
        int baseline = UndoBaseline(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            tool.ArmRoadTool(RoadTool.Curve);
            Click(tool, ToScreenPoint(viewport, new Vector3(0f, 0f, 0f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 5f)));   // corner
            Click(tool, ToScreenPoint(viewport, new Vector3(10f, 0f, 0f)));  // end
        }
        finally { viewport.CutHeight = previousCut; }
        Dispatcher.UIThread.RunJobs();

        Check.Equal(1, tool.Roads.Count, "the curve must draw exactly one road");
        Check.Require(tool.Roads[0].Control != null, "the curve road must have a corner control point");

        UndoToBaseline(window, baseline);
    }

    static void CheckRoadsSnap(EditorWindow window)
    {
        int baseline = UndoBaseline(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            var conn = tool.SnapAt(ToScreenPoint(viewport, new Vector3(-19f, 0f, 14.5f)));
            Check.Require(conn is { Kind: SnapKind.Connection }, "snapping at the road connection must yield a Connection snap");
            Check.Require(conn!.Bind is { Kind: BindKind.Connection, Index: 0 }, "the connection snap must carry connection 0");

            var free = tool.SnapAt(ToScreenPoint(viewport, new Vector3(5f, 0f, 0f)));
            Check.Require(free is { Kind: SnapKind.Free }, "snapping in empty space must yield a Free snap");

            tool.ArmRoadTool(RoadTool.Road);
            Click(tool, ToScreenPoint(viewport, new Vector3(-19f, 0f, 14.5f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 0f)));
            Dispatcher.UIThread.RunJobs();
            var road = tool.Roads[0];

            var junction = tool.SnapAt(ToScreenPoint(viewport, new Vector3(5f, 0f, 0f)));
            Check.Require(junction is { Kind: SnapKind.Junction }, "snapping at a dead end must yield a Junction snap");

            var split = tool.SnapAt(ToScreenPoint(viewport, new Vector3(-7f, 0f, 7.25f)));
            Check.Require(split is { Kind: SnapKind.Split } && split.Split?.RoadId == road.Id, "snapping on a road interior must yield a Split snap");
        }
        finally { viewport.CutHeight = previousCut; }

        UndoToBaseline(window, baseline);
    }

    static void CheckRoadsEdit(EditorWindow window)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        int baseline = UndoBaseline(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            tool.ArmRoadTool(RoadTool.Curve);
            Click(tool, ToScreenPoint(viewport, new Vector3(0f, 0f, 0f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 5f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(10f, 0f, 0f)));
        }
        finally { viewport.CutHeight = previousCut; }
        Dispatcher.UIThread.RunJobs();

        var road = tool.Roads.Single();
        Check.Require(road.Control != null, "the curve road must start with a corner");

        tool.CommitRoadRow(road.Id, new RoadRowEdit(OneWay: true, Width: 8, Speed: 40, Categories: new[] { "A", "B" }));
        Dispatcher.UIThread.RunJobs();
        var edited = tool.Roads.Single();
        Check.Require(edited.OneWay, "CommitRoadRow must set one-way");
        Check.Require(edited.Width == 8.0, "CommitRoadRow must set the width");
        Check.Require(edited.Speed == 40.0, "CommitRoadRow must set the speed");
        Check.Require(edited.Categories.SequenceEqual(new[] { "A", "B" }), "CommitRoadRow must set the categories");

        tool.StraightenSelectedRoad();
        Dispatcher.UIThread.RunJobs();
        Check.Require(tool.Roads.Single().Control == null, "StraightenSelectedRoad must drop the corner");

        var start = tool.Roads.Single().Start!.Value;
        var end = tool.Roads.Single().End!.Value;
        tool.FlipSelectedRoad();
        Dispatcher.UIThread.RunJobs();
        Check.Near(end, tool.Roads.Single().Start!.Value, 0.001f, "FlipSelectedRoad must move the old end to the start");
        Check.Near(start, tool.Roads.Single().End!.Value, 0.001f, "FlipSelectedRoad must move the old start to the end");

        // The Roads tab's Select tool is the ordinary pick/drag tool: a synthetic drag of the
        // selected road's end handle (drawn 0.1 m above the end) by +3 m in x moves that end, and the
        // release regenerates the graph block so the file is in sync again.
        tool.ArmRoadTool(RoadTool.Select);
        Dispatcher.UIThread.RunJobs();
        Check.Equal(ToolKind.Select, tool.Tool, "the Select road tool must leave the drawing tool");
        var flipped = tool.Roads.Single();
        Check.Require(tool.SelectedRoad?.Id == flipped.Id, "choosing the Select road tool must keep the road selected");
        var dragFrom = flipped.End!.Value;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            var press = ToScreenPoint(viewport, new Vector3(dragFrom.X, dragFrom.Y + 0.1f, dragFrom.Z));
            var moveTo = ToScreenPoint(viewport, new Vector3(dragFrom.X + 3f, dragFrom.Y + 0.1f, dragFrom.Z));
            tool.OnPointerPressed(new ViewportPointerEvent(press, MouseButton.Left, KeyModifiers.None, 0));
            Check.Require(tool.Selection is RoadSelection { Handle: "end" }, "pressing on the end handle must pick that handle");
            tool.OnPointerMoved(new ViewportPointerEvent(moveTo, MouseButton.Left, KeyModifiers.None, 0));
            tool.OnPointerReleased(new ViewportPointerEvent(moveTo, MouseButton.Left, KeyModifiers.None, 0));
        }
        finally { viewport.CutHeight = previousCut; }
        Dispatcher.UIThread.RunJobs();
        var dragged = tool.Roads.Single();
        Check.Near(new Vector3(dragFrom.X + 3f, dragFrom.Y, dragFrom.Z), dragged.End!.Value, 0.05f, "dragging the end handle must move the road's end by 3 m");
        Check.Near(flipped.Start!.Value, dragged.Start!.Value, 0.001f, "dragging the end handle must leave the start alone");
        Check.Require(tool.GeneratedGraph is { } regenerated && GraphModel.InSync(session.Document, regenerated),
            "releasing the drag must rewrite the graph block to match the moved road");

        UndoToBaseline(window, baseline);
    }

    static void CheckRoadsPanel(EditorWindow window)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        int baseline = UndoBaseline(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            tool.ArmRoadTool(RoadTool.Road);
            Click(tool, ToScreenPoint(viewport, new Vector3(-19f, 0f, 14.5f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 0f)));
        }
        finally { viewport.CutHeight = previousCut; }
        Dispatcher.UIThread.RunJobs();

        window.SetMode(WorkspaceMode.Routing);
        ForceLayout(window);

        Find<ComboBox>(window, "RoutingFormat").SelectedItem = "WorldOverhaul road tools";
        ForceLayout(window);
        Check.Require(Find<StackPanel>(window, "RoadsList").Children.Count >= 1, "the Roads panel must list the drawn road");
        var generated = Find<TextBlock>(window, "RoadsGenerated");
        Check.Require(generated.Text?.Contains("Generated graph", StringComparison.Ordinal) == true, "the generated note must describe the graph");
        _ = Find<Button>(window, "RoadsRewrite");
        var count = Find<TextBlock>(window, "RoadsCount");
        Check.Require(count.Text?.Contains("road", StringComparison.Ordinal) == true, "the count must mention the road");

        Check.Equal(0, tool.RoadProblems.Count, "a road from a road connection must be problem-free");

        // A road problem (a width of 0) must become a road Error that blocks Save and shows in Problems.
        var road = tool.Roads[0];
        session.Apply(RoadModel.UpdateRoad(session.Document, road with { Width = 0d }), "break the road");
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Problems.Any(p => p.Level == ProblemLevel.Error && p.Kind == "road"), "a bad width must become a road Error");
        Check.Require(!Find<Button>(window, "SaveButton").IsEnabled, "Save must be disabled by the road Error");

        // The Problems dock stays visible under the side panel, no mode switch needed.
        Check.Require(Find<ListBox>(window, "ProblemsList").Items.OfType<Problem>().Any(p => p.Level == ProblemLevel.Error && p.Kind == "road"),
            "the Problems dock must list the road Error");

        UndoToBaseline(window, baseline);
    }

    static void CheckRoadsRemove(EditorWindow window)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        int baseline = UndoBaseline(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            tool.ArmRoadTool(RoadTool.Road);
            Click(tool, ToScreenPoint(viewport, new Vector3(-19f, 0f, 14.5f)));
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 0f)));
        }
        finally { viewport.CutHeight = previousCut; }
        Dispatcher.UIThread.RunJobs();
        Check.Equal(1, tool.Roads.Count, "a road must exist before removal");

        tool.RemoveSelectedRoad();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(0, tool.Roads.Count, "RemoveSelectedRoad must remove the road");
        Check.Equal(0, (tool.GeneratedGraph?.Nodes.Count ?? 0) + (tool.GeneratedGraph?.Edges.Count ?? 0), "removing the road must clear the graph");
        string text = string.Join("\n", session.Document.Text.Texts);
        Check.Require(!text.Contains("$VEHICLE_ROAD", StringComparison.Ordinal), "the document must drop the road directive");
        Check.Require(!text.Contains("$VEHICLE_GRAPH_NODE", StringComparison.Ordinal), "the document must drop the graph block");

        session.Undo();
        Dispatcher.UIThread.RunJobs();
        Check.Equal(1, tool.Roads.Count, "Undo must restore the removed road");

        UndoToBaseline(window, baseline); // leave the session clean for the close check that follows
    }

    // Draws the D2 road, checks the session's document stays saveable, and writes the fixture copy
    // under artifacts\road-fixture so the screenshot command can open it. The fixture's closing
    // "end" is also $TEXT_CAPTION's terminator, so the road and its graph must land before the
    // caption (GraphModel.AppendIndex): a road between the caption's points and that end would
    // leave the caption unterminated, an Error that makes Save refuse.
    static void CheckRoadsSave(EditorWindow window, string realBuilding, string fixtureDirectory)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        int baseline = UndoBaseline(window);
        var tool = window.ToolState ?? throw new Exception("no tool state");
        var viewport = window.Host.Viewport;
        viewport.Fit();
        Dispatcher.UIThread.RunJobs();

        float previousCut = viewport.CutHeight;
        viewport.CutHeight = float.NegativeInfinity;
        try
        {
            tool.ArmRoadTool(RoadTool.Road);
            Click(tool, ToScreenPoint(viewport, new Vector3(-19f, 0f, 14.5f))); // road connection front
            Click(tool, ToScreenPoint(viewport, new Vector3(5f, 0f, 0f)));       // free dead end
        }
        finally { viewport.CutHeight = previousCut; }
        Dispatcher.UIThread.RunJobs();

        Check.Equal(1, tool.Roads.Count, "drawing must add exactly one road");
        Check.Equal(0, tool.RoadProblems.Count, "a road from a road connection must be problem-free");

        var texts = session.Document.Text.Texts.ToList();
        int roadLine = texts.FindIndex(l => l.TrimStart().StartsWith("$VEHICLE_ROAD", StringComparison.OrdinalIgnoreCase));
        int captionLine = texts.FindIndex(l => l.TrimStart().StartsWith("$TEXT_CAPTION", StringComparison.OrdinalIgnoreCase));
        int fileEnd = session.Document.FileEndLine;
        Check.Require(roadLine >= 0 && captionLine > roadLine && fileEnd > captionLine,
            "the road and its graph must land before the closing $TEXT_CAPTION so the file's end stays last");
        var caption = session.Document.Find("$TEXT_CAPTION").Single();
        Check.Require(caption.Block.Count == 3 && caption.Block[2].Text.Equals("end", StringComparison.OrdinalIgnoreCase),
            "the caption must keep the closing end as its terminator");
        Check.Require(!session.Problems.Any(p => p.Level == ProblemLevel.Error),
            "drawing a road must leave the document without errors: " + string.Join(" | ", session.Problems.Where(p => p.Level == ProblemLevel.Error).Select(p => p.Message)));
        Check.Require(Find<Button>(window, "SaveButton").IsEnabled, "Save must be enabled after drawing a road");

        // The D2 fixture: the pristine fixture files plus the drawn road, added through the same
        // roads layer (the session's copy carries the save checks' name edit, so it is not used).
        string pristineIni = Path.Combine(realBuilding, "building.ini");
        var pristine = BuildingDocument.Parse(BuildingText.FromString(BuildingStore.DecodeText(File.ReadAllBytes(pristineIni), pristineIni)), session.Schema);
        var fixture = RoadsAnalysis.Commit(RoadModel.AddRoad(pristine, tool.Roads[0]).Document).Document;
        Check.Require(RoadModel.RoadsFrom(fixture).Count == 1 && !Problems.Analyse(fixture, EditorMode.WorldOverhaul).Any(p => p.Level == ProblemLevel.Error),
            "the fixture copy must hold the road and be free of errors");
        CopyFixture(realBuilding, fixtureDirectory);
        File.WriteAllBytes(Path.Combine(fixtureDirectory, "building.ini"), fixture.Text.Encode());

        UndoToBaseline(window, baseline); // nothing was saved, so undo leaves the session clean
    }

    static void CheckImportObj(EditorWindow window, string building)
    {
        Check.Require(window.Session is { IsWritable: true }, "the import needs a writable building");

        // A synthetic OBJ (a quad, so the triangle count stays even) is converted into the open
        // building and reloaded, so the editor now shows the imported model.
        string obj = Path.Combine(building, "import_smoke.obj");
        File.WriteAllText(obj, "v 0 0 0\nv 1 0 0\nv 1 0 1\nv 0 0 1\nf 1 2 3 4\n");
        window.PickModelFile = () => Task.FromResult<string?>(obj);
        try
        {
            // The Main model card's action button drives the import since UI-R15.
            window.SetMode(WorkspaceMode.Mesh);
            ForceLayout(window);
            Find<Button>(window, "MainModelAction").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            WaitUntil(() => window.Session != null && window.Session.Building.ModelPath.EndsWith("import_smoke.nmf", StringComparison.Ordinal),
                TimeSpan.FromSeconds(20), "the imported OBJ did not reload within 20 s");
            Check.Require(File.Exists(Path.Combine(building, "import_smoke.nmf")), "the import must write the NMF");
            Check.Require(File.Exists(Path.Combine(building, "import_smoke.nmf.mtl")), "the import must write the game MTL as <stem>.nmf.mtl");
            var renderconfig = File.ReadAllText(Path.Combine(building, "renderconfig.ini"));
            Check.Require(renderconfig.Contains("MODEL import_smoke.nmf", StringComparison.Ordinal), "the import must point renderconfig at the new model");

            // The card follows the imported model: one node, so Edit model (a toggle since UI-R18) is
            // offered but Edit nodes is not (UI-R16-B — a single-node model has nothing to pick between).
            Check.Equal("import_smoke.nmf", Find<TextBlock>(window, "MainModelName").Text, "the Main model card names the imported model");
            Check.Equal("1 node", Find<TextBlock>(window, "MainModelNodes").Text, "the imported quad is one node");
            Check.Equal("2 polygons", Find<TextBlock>(window, "MainModelPolygons").Text, "the imported quad is two triangles");
            Check.Equal("Total polygons: 2", Find<TextBlock>(window, "TotalPolygons").Text,
                "the total follows the imported model with no underground model beside it");
            Check.Require(Find<ToggleButton>(window, "EditModel").IsVisible, "a single-node model must still offer Edit model");
            Check.Require(!Find<ToggleButton>(window, "EditNodes").IsVisible, "a single-node model must not offer Edit nodes");
        }
        finally
        {
            window.PickModelFile = null;
        }
    }

    static void CheckClose(string source, string gameRoot)
    {
        var folder = Path.Combine(GameRoot.MediaRoot(gameRoot), "workshop_wip", "close_smoke");
        CopyFixture(source, folder);
        var window = new EditorWindow(new EditorEnvironment(gameRoot), BuildingStore.LocationOf(folder, gameRoot),
            startGameRenderer: false);
        window.Show();
        try
        {
            WaitUntil(() => window.BuildingShown.IsCompleted, TimeSpan.FromSeconds(20), "loading the clean close fixture");
            Check.Require(window.Session?.IsDirty == false && !window.IsModelDirty, "The close fixture must start clean");
            var viewport = window.Host.Viewport;
            // Hold a move key by raising KeyDown directly (KeyPress would release it again).
            viewport.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.W, Source = viewport });
            Dispatcher.UIThread.RunJobs();
            Check.Require(viewport.IsMoveTimerActive, "a held move key must start the movement timer");

            window.Close();
            Dispatcher.UIThread.RunJobs();
            Check.Require(!window.IsVisible, "Closing a clean building must dismiss the window");
            Check.Require(!viewport.IsMoveTimerActive, "closing the window must stop the movement timer");
            Check.Require(!window.Host.IsWatchdogActive, "closing the window must stop the host watchdog");
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    static void CheckEditName(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        window.SetMode(WorkspaceMode.Building); // Outline + Inspector
        var name = session.Document.Directives.Single(d => d.Name == "$NAME_STR");
        session.Selected = name;
        Dispatcher.UIThread.RunJobs();

        var nameBox = Find<TextBox>(window, "Arg_name");
        Check.Equal("Two Floor Routing Test", nameBox.Text, "the Inspector must show the current building name");
        nameBox.Text = "Two Floor Routing Test Renamed";
        nameBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = nameBox });
        Dispatcher.UIThread.RunJobs();

        Check.Equal("\"Two Floor Routing Test Renamed\"", session.Document.Directives.Single(d => d.Name == "$NAME_STR").Args[0],
            "editing the name in the Inspector must update the document");
        Check.Require(session.IsDirty, "editing the name must mark the session dirty");

        session.Undo();
        Dispatcher.UIThread.RunJobs();
        Check.Equal("\"Two Floor Routing Test\"", session.Document.Directives.Single(d => d.Name == "$NAME_STR").Args[0],
            "Undo must restore the old head line");

        session.Redo();
        Dispatcher.UIThread.RunJobs();
        Check.Equal("\"Two Floor Routing Test Renamed\"", session.Document.Directives.Single(d => d.Name == "$NAME_STR").Args[0],
            "Redo must reapply the renamed head line");

        window.SetMode(WorkspaceMode.EditIni);
        Check.Require((Find<TextBox>(window, "TextBox").Text ?? "").Contains("Two Floor Routing Test Renamed", StringComparison.Ordinal),
            "the Text panel must show the edited name");
    }

    static void CheckEditAdd(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        Check.Require(window.AddableTokens().Any(t => t.Token == "$WORKERS_NEEDED"),
            "$WORKERS_NEEDED must be offered by the add picker");
        Check.Require(!session.Document.Directives.Any(d => d.UpperName == "$WORKERS_NEEDED"),
            "$WORKERS_NEEDED must be absent before adding");
        window.SetMode(WorkspaceMode.Building); // realize the Outline so its ListBox is in the visual tree
        var outline = Find<ListBox>(window, "OutlineList");
        int before = session.Document.Directives.Count;
        window.AddDirective("$WORKERS_NEEDED");
        Dispatcher.UIThread.RunJobs();
        Check.Equal(before + 1, session.Document.Directives.Count, "adding a directive must insert exactly one directive");
        Check.Require(session.Selected is { UpperName: "$WORKERS_NEEDED" }, "the added directive must become the selection");
        Check.Require(outline.Items.OfType<OutlineRow>().Any(r => r.Directive.UpperName == "$WORKERS_NEEDED"),
            "the Outline must show the added directive");
        window.SetMode(WorkspaceMode.EditIni);
        var textBox = Find<TextBox>(window, "TextBox");
        Check.Require((textBox.Text ?? "").Contains("$WORKERS_NEEDED", StringComparison.Ordinal),
            "the Text panel must show the added directive");

        // Remove takes the added directive out again; Outline and Text must agree.
        var added = session.Selected!;
        session.Apply(session.Document.Remove(added), "remove add-test");
        Dispatcher.UIThread.RunJobs();
        Check.Equal(before, session.Document.Directives.Count, "removing the added directive must restore the count");
        Check.Require(!outline.Items.OfType<OutlineRow>().Any(r => r.Directive.UpperName == "$WORKERS_NEEDED"),
            "the Outline must drop the removed directive");
        Check.Require(!(textBox.Text ?? "").Contains("$WORKERS_NEEDED", StringComparison.Ordinal),
            "the Text tab must drop the removed directive");
    }

    static void CheckEditText(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        window.SetMode(WorkspaceMode.EditIni);
        var textBox = Find<TextBox>(window, "TextBox");
        Check.Require(!textBox.IsReadOnly, "the Text panel must be editable for a writable building");
        textBox.Text = (textBox.Text ?? "").Replace("Two Floor Routing Test", "Edited From Text Tab");
        window.FlushTextDebounce();
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Document.Directives.Single(d => d.Name == "$NAME_STR").Args[0].Contains("Edited From Text Tab", StringComparison.Ordinal),
            "editing the Text tab must re-parse the document");
    }

    static void CheckEditProblems(EditorWindow window)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        Check.Require(!session.Problems.Any(p => p.Level == ProblemLevel.Error), "the fixture must load without errors");

        // Invalid argument -> Error (the original case).
        window.SetMode(WorkspaceMode.EditIni);
        var textBox = Find<TextBox>(window, "TextBox");
        textBox.Text = (textBox.Text ?? "").Replace("$WORKING_VEHICLES_NEEDED 6", "$WORKING_VEHICLES_NEEDED not_a_number");
        window.FlushTextDebounce();
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Problems.Any(p => p.Level == ProblemLevel.Error && string.Equals(p.Token, "$WORKING_VEHICLES_NEEDED", StringComparison.OrdinalIgnoreCase)),
            "an invalid argument must become an Error problem");
        // The Problems dock stays visible under the side panel, no mode switch needed.
        Check.Require(Find<ListBox>(window, "ProblemsList").Items.OfType<Problem>().Any(p => p.Level == ProblemLevel.Error),
            "the Problems dock must list the error");
        Check.Require(!Find<Button>(window, "SaveButton").IsEnabled, "Save must be disabled while an Error is present");

        // Removing a Required token -> Warning kind "required".
        ResetToClean(window);
        var needed = session.Document.Directives.Single(d => d.UpperName == "$WORKING_VEHICLES_NEEDED");
        session.Apply(session.Document.Remove(needed), "remove required");
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Problems.Any(p => p.Kind == "required" && p.Level == ProblemLevel.Warning
                && string.Equals(p.Token, "$WORKING_VEHICLES_NEEDED", StringComparison.OrdinalIgnoreCase)),
            "removing a Required token must yield a required Warning");

        // A duplicated $TYPE_ line typed into the Text panel -> Error kind "type", Save disabled.
        ResetToClean(window);
        window.SetMode(WorkspaceMode.EditIni);
        textBox = Find<TextBox>(window, "TextBox");
        textBox.Text = (textBox.Text ?? "").Replace("$TYPE_DISTRIBUTION_OFFICE", "$TYPE_DISTRIBUTION_OFFICE\n$TYPE_DISTRIBUTION_OFFICE");
        window.FlushTextDebounce();
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.Problems.Any(p => p.Kind == "type" && p.Level == ProblemLevel.Error),
            "a duplicated $TYPE_ line must yield a type Error");
        Check.Require(!Find<Button>(window, "SaveButton").IsEnabled, "Save must be disabled by the type Error");
    }

    static void CheckEditSave(EditorWindow window, string gameRoot)
    {
        ResetToClean(window);
        var session = window.Session ?? throw new Exception("no editing session");
        string iniPath = session.Building.IniPath;
        string folder = Path.GetDirectoryName(iniPath)!;
        byte[] originalBytes = File.ReadAllBytes(iniPath);
        string originalText = BuildingStore.DecodeText(originalBytes, iniPath);
        try
        {
            // 1. A name edit then Save changes exactly one line and leaves the -19.00 block alone.
            var name = session.Document.Directives.Single(d => d.Name == "$NAME_STR");
            session.Apply(session.Document.Replace(name, new DirectiveEdit(name.Name, new[] { "\"Save Smoke Test\"" }, null, null)), "save test");
            Dispatcher.UIThread.RunJobs();
            Check.Require(session.IsDirty, "the edit must mark the session dirty");
            var result = session.Save(gameRoot);
            Check.Require(result.Saved, "the save must succeed: " + result.Message);
            Check.Require(!session.IsDirty, "the session must be clean after saving");

            string savedText = BuildingStore.DecodeText(File.ReadAllBytes(iniPath), iniPath);
            var before = originalText.Replace("\r\n", "\n").Split('\n');
            var after = savedText.Replace("\r\n", "\n").Split('\n');
            Check.Equal(before.Length, after.Length, "saving must not change the line count");
            var changed = new List<int>();
            for (int i = 0; i < before.Length; i++) if (before[i] != after[i]) changed.Add(i);
            Check.Equal(1, changed.Count, "exactly one line must change on save");
            Check.Require(after[changed[0]].StartsWith("$NAME_STR", StringComparison.Ordinal), "the changed line must be the $NAME_STR line");
            Check.Require(savedText.Contains("-19.00 0.00 14.50", StringComparison.Ordinal),
                "the untouched $CONNECTION_ROAD line must keep its original \"-19.00\" formatting");

            // 2. F2: after Save the Text box matches the document, so a debounce flush is a no-op
            // that must not re-dirty the session or add an undo step (the one-shot timer fix).
            int undoCount = session.History.Labels.Count;
            window.FlushTextDebounce();
            Dispatcher.UIThread.RunJobs();
            Check.Require(!session.IsDirty, "a flush after save must not re-dirty the session");
            Check.Equal(undoCount, session.History.Labels.Count, "a flush after save must not add an undo step");

            // 3. A second save with no changes is refused as "nothing to save", leaving the file alone.
            byte[] savedBytes = File.ReadAllBytes(iniPath);
            var noop = session.Save(gameRoot);
            Check.Require(!noop.Saved, "a second save with no changes must not write");
            Check.Require(noop.Message.Contains("nothing to save", StringComparison.OrdinalIgnoreCase),
                "the no-op save must say nothing to save");
            Check.Require(File.ReadAllBytes(iniPath).SequenceEqual(savedBytes), "the no-op save must leave the file unchanged");

            // 4. Conflict: foreign bytes appear behind the window's back; an edit then Save fails,
            // the file still holds the foreign bytes, and no temp file is left beside it.
            File.WriteAllBytes(iniPath, originalBytes);
            session.Apply(session.Document.Replace(name, new DirectiveEdit(name.Name, new[] { "\"Conflict Edit\"" }, null, null)), "conflict test");
            Dispatcher.UIThread.RunJobs();
            var conflict = session.Save(gameRoot);
            Check.Require(!conflict.Saved, "a save over a changed file must fail");
            Check.Require(conflict.Message.Contains("changed on disk", StringComparison.OrdinalIgnoreCase),
                "the conflict must say the file changed on disk");
            Check.Require(File.ReadAllBytes(iniPath).SequenceEqual(originalBytes), "the conflict must leave the file holding the foreign bytes");
            Check.Equal(0, Directory.GetFiles(folder, "*.tmp").Length, "no temp file may remain beside the conflicted ini");

            // 5. Unwind the conflict edit so the session is clean for the close check that follows.
            session.Undo();
            Dispatcher.UIThread.RunJobs();
            Check.Require(!session.IsDirty, "unwinding the conflict edit must leave the session clean");
        }
        finally
        {
            File.WriteAllBytes(iniPath, originalBytes);
        }
    }

    static void CheckEditClose(EditorWindow window)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        var name = session.Document.Directives.Single(d => d.Name == "$NAME_STR");
        session.Apply(session.Document.Replace(name, new DirectiveEdit(name.Name, new[] { "\"Dirty Close\"" }, null, null)), "dirty for close");
        Dispatcher.UIThread.RunJobs();
        Check.Require(session.IsDirty, "the edit must mark the session dirty");

        bool consulted = false;
        window.ConfirmDiscard = () => { consulted = true; return Task.FromResult(false); };
        window.Close();
        Dispatcher.UIThread.RunJobs();
        Check.Require(consulted, "closing a dirty session must ask before discarding");
        Check.Require(!window.IsClosed, "answering \"keep editing\" must leave the window open");

        window.ConfirmDiscard = null;
        session.Undo(); // unwind the dirty edit so the closing check that follows sees a clean window
        Dispatcher.UIThread.RunJobs();
    }

    static void ResetToClean(EditorWindow window)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        while (session.History.CanUndo) session.Undo();
        Dispatcher.UIThread.RunJobs();
    }

    // The road checks run after ui.edit.save, so "clean" is the last saved document, not the
    // pristine fixture. ResetToClean would undo past that saved state (leaving IsDirty true), so
    // they snapshot the undo count and unwind only their own edits back to that baseline.
    static int UndoBaseline(EditorWindow window)
    {
        return (window.Session ?? throw new Exception("no editing session")).History.Labels.Count;
    }

    static void UndoToBaseline(EditorWindow window, int baseline)
    {
        var session = window.Session ?? throw new Exception("no editing session");
        while (session.History.Labels.Count > baseline) session.Undo();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The overlay's label TextBlocks, excluding the HUD (its first child).</summary>
    static IEnumerable<TextBlock> OverlayLabels(ViewportOverlay overlay)
    {
        var hud = overlay.Children.Count > 0 ? overlay.Children[0] : null;
        return overlay.Children.OfType<TextBlock>().Where(t => !ReferenceEquals(t, hud));
    }

    /// <summary>The Outline list's current vertical scroll offset (0 when it is not yet realised).</summary>
    static double OutlineScrollOffset(EditorWindow window)
    {
        var list = Find<ListBox>(window, "OutlineList");
        return list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.Offset.Y ?? 0;
    }

    /// <summary>The category header must sit at the top of the visible Outline — its top edge within
    /// one row height of the list's own top edge — or, when too few rows follow it, the list must be
    /// scrolled to its end (UI-R9b-D).</summary>
    static void CheckOutlineCategoryAtTop(EditorWindow window, string category)
    {
        var list = Find<ListBox>(window, "OutlineList");
        var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()
            ?? throw new Exception("the Outline list has no ScrollViewer");
        Check.Require(OutlineScrollOffset(window) > 0, $"the Outline must scroll to the {category} category");
        bool atEnd = scroll.Offset.Y >= scroll.Extent.Height - scroll.Viewport.Height - 1;

        var rows = list.GetRealizedContainers().ToList();
        double rowHeight = rows.Select(c => c.Bounds.Height).Where(h => h > 0).DefaultIfEmpty(20).Max();
        var header = rows.FirstOrDefault(c => c.DataContext is OutlineHeader h && h.Category == category);
        double top = header?.TranslatePoint(default, list)?.Y ?? double.NaN;
        bool atTop = !double.IsNaN(top) && Math.Abs(top) <= rowHeight + 1;
        Check.Require(atTop || atEnd,
            $"the {category} header must land at the top of the Outline (header top {top:0.#}, row height {rowHeight:0.#}, "
            + $"offset {scroll.Offset.Y:0.#} of {scroll.Extent.Height - scroll.Viewport.Height:0.#})");
    }

    /// <summary>A control's bounds translated into the window's own coordinates.</summary>
    static Rect RectInWindow(Window window, Control control)
    {
        var topLeft = control.TranslatePoint(default, window)
            ?? throw new Exception($"{control.Name ?? control.GetType().Name} has no position in the window");
        return new Rect(topLeft, control.Bounds.Size);
    }

    static void Capture(EditorWindow window, string path, string label)
    {
        Dispatcher.UIThread.RunJobs();
        // CaptureRenderedFrame returns the last compositor frame, which after a resize still holds
        // the previous layout; one throwaway capture settles the new layout so the kept frame
        // shows the whole window at its new size.
        ForceLayout(window);
        var bitmap = window.CaptureRenderedFrame()
            ?? throw new Exception($"{label}: CaptureRenderedFrame returned null");
        using (bitmap)
        {
            bitmap.Save(path);
            int colours = DistinctColours(bitmap, 32);
            Check.Require(colours >= 16, $"{label}: only {colours} distinct colours (need at least 16)");
        }
    }

    static int DistinctColours(WriteableBitmap bitmap, int grid)
    {
        using var locked = bitmap.Lock();
        int width = locked.Size.Width;
        int height = locked.Size.Height;
        int stride = locked.RowBytes;
        var pixels = new byte[stride * height];
        Marshal.Copy(locked.Address, pixels, 0, pixels.Length);
        var seen = new HashSet<int>();
        for (int gy = 0; gy < grid; gy++)
        {
            for (int gx = 0; gx < grid; gx++)
            {
                int x = Math.Min(width - 1, gx * width / grid);
                int y = Math.Min(height - 1, gy * height / grid);
                int at = y * stride + x * 4;
                seen.Add(pixels[at] | (pixels[at + 1] << 8) | (pixels[at + 2] << 16));
            }
        }
        return seen.Count;
    }

    /// <summary>The overlay card look: the launcher's dark band colour at a translucent alpha
    /// (<see cref="EditorTheme.OverlayCard"/>, UI-R13).</summary>
    static void CheckOverlayCard(Border card, string what)
    {
        var bg = card.Background as ISolidColorBrush
            ?? throw new Exception($"{what} has no solid-colour background");
        var expected = ((ISolidColorBrush)EditorTheme.OverlayCard).Color;
        Check.Require(bg.Color == expected,
            $"{what} background must be EditorTheme.OverlayCard ({expected}), got {bg.Color}");
        Check.Require(bg.Color.A >= 96 && bg.Color.A < 255,
            $"{what} background alpha ({bg.Color.A}) must be translucent (96..254)");
    }

    static void CheckNamedBounds(Control root, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var control = root.GetVisualDescendants().FirstOrDefault(c => c.Name == name);
            if (control == null || control.GetVisualParent() is not Visual parent) continue;
            // A hidden mode panel keeps its last arranged bounds, which can overflow the host after
            // the mode switches; only the visible panel is checked (UI-R9-F: "the visible panel").
            if (!control.IsVisible) continue;
            var position = control.TranslatePoint(default, parent);
            if (position is not { } topLeft) continue;
            bool fits = topLeft.X >= -0.5 && topLeft.Y >= -0.5
                && topLeft.X + control.Bounds.Width <= parent.Bounds.Width + 0.5
                && topLeft.Y + control.Bounds.Height <= parent.Bounds.Height + 0.5;
            Check.Require(fits, $"{name} is clipped (top-left {topLeft}, size {control.Bounds.Size}, parent {parent.Bounds.Size})");
        }
    }

    static void CheckNoClippedTextOrButton(Control container, string what)
    {
        foreach (var control in container.GetVisualDescendants().Where(c => c is TextBlock or Button or ToggleButton))
        {
            if (control.GetVisualParent() is not Visual parent) continue;
            var position = control.TranslatePoint(default, parent);
            if (position is not { } topLeft) continue;
            bool fits = topLeft.X >= -0.5 && topLeft.Y >= -0.5
                && topLeft.X + control.Bounds.Width <= parent.Bounds.Width + 0.5
                && topLeft.Y + control.Bounds.Height <= parent.Bounds.Height + 0.5;
            Check.Require(fits, $"a {control.GetType().Name} is clipped in {what}");
        }
    }

    static void WaitUntil(Func<bool> condition, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
        Check.Require(condition(), what);
    }

    /// <summary>
    /// Forces a fresh compositor frame, which runs the layout manager and settles any mid-layout
    /// state (a tab switch realises its content but the measure/arrange does not complete from
    /// <c>RunJobs</c> alone).
    /// </summary>
    static void ForceLayout(Window window)
    {
        using var frame = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    static T Find<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().SingleOrDefault(c => c.Name == name)
        ?? throw new Exception($"Could not find {typeof(T).Name} {name} in the window");

    static int LineCount(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        return text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Length;
    }
}
