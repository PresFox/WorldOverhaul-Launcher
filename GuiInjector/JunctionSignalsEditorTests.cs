using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class JunctionSignalsEditorTests
{
    // Called after headless Avalonia initialization. Publication uses a private fixture.
    internal static void Run(string runtimeRoot, string fixture)
    {
        var junctions = new AssemblyCatalogue(runtimeRoot, "junctions");
        var row = junctions.Entries.First();
        bool AssetExists(string relative) => File.Exists(Configuration.Within(junctions.Folder(row), relative));
        foreach (var (_, appearance) in row["era"]!.AsObject())
            JunctionSignalsEditor.Validate(appearance!.AsObject(), AssetExists);

        var mid = row["era"]!["mid"]!.DeepClone().AsObject();
        var copy = mid.DeepClone();
        var light = mid["lights"]!.AsArray()[0]!.AsObject();
        string emissive = light["emissive"]!.GetValue<string>();
        var blank = JunctionSignalsEditor.Blank();
        Check(AssemblySpecialParts.Read("junctions", blank).Count() == 6 && !blank.ContainsKey("pedestrian_crossing"),
            "a blank junction should start with its traffic signals and priority signs");
        Reject(() => JunctionSignalsEditor.Validate(blank, AssetExists), "a blank junction accepted missing emissives");
        foreach (var item in blank["lights"]!.AsArray()) item!["emissive"] = emissive;
        JunctionSignalsEditor.Validate(blank, AssetExists);
        blank["lights"]![0]!["rotation"] = new JsonArray(0, "invalid", 0);
        Reject(() => JunctionSignalsEditor.Validate(blank, AssetExists), "invalid rotation accepted");
        light["emissive"] = "../mask.dds";
        Reject(() => JunctionSignalsEditor.Validate(mid, _ => true), "nonlocal emissive accepted");
        light["emissive"] = emissive;
        var crossing = mid["pedestrian_crossing"]!.AsObject();
        var points = crossing["lights"]!.AsArray();
        points.Add(points[0]!.DeepClone());
        Reject(() => JunctionSignalsEditor.Validate(mid, AssetExists), "duplicate crossing lamp accepted");
        points.RemoveAt(points.Count - 1);
        Check(JsonNode.DeepEquals(mid, copy), "validation modified authored signal data");

        var bridges = new AssemblyCatalogue(runtimeRoot, "road_bridges");
        foreach (var bridge in bridges.Entries)
        {
            string folder = bridges.Folder(bridge);
            // Only the template bytes are read by this check. Model and image contents are irrelevant to path validation.
            var files = Directory.EnumerateFiles(folder).ToDictionary(path => Path.GetFileName(path),
                path => Path.GetExtension(path).Equals(".ini", StringComparison.OrdinalIgnoreCase) ? File.ReadAllBytes(path) : Array.Empty<byte>(),
                StringComparer.OrdinalIgnoreCase);
            AssemblySpecialParts.ValidateBridge(bridge, folder, files);
            string primary = AssemblySpecialParts.Read("road_bridges", bridge).First(part => part.Label == "Primary deck").Model!;
            files.Remove(primary);
            Reject(() => AssemblySpecialParts.ValidateBridge(bridge, folder, files), "missing bridge deck accepted");
        }

        TestPhaseControls(mid, AssetExists);
        BlankRoundTrip(junctions, row, fixture);
        Console.WriteLine("PASS junction signal controls, blank junction publication and reopen, native signal validation and installed road bridge roles.");
    }

    static void TestPhaseControls(JsonObject mid, Func<string, bool> assetExists)
    {
        var legacy = mid.DeepClone().AsObject();
        legacy.Remove("pedestrian_crossing");
        JunctionSignalsEditor.Validate(legacy, assetExists);
        var active = mid["lights"]!.AsArray();
        IEnumerable<JsonObject> Lamps(JsonObject head, string phase, bool pedestrian = false) => head["lights"]!.AsArray().OfType<JsonObject>()
            .Where(lamp => (string?)lamp["light"] == phase && (((string?)lamp["group"])?.StartsWith("ped_", StringComparison.Ordinal) == true) == pedestrian);
        var waits = Lamps(mid, "wait").ToArray();
        var light = waits[0];
        light["rotation"] = new JsonArray(4.0, 27.0, 8.0);
        waits[1]["emissive"] = "mid/custom_wait_mask.dds";
        var original = mid.DeepClone().AsObject();
        int updates = 0, imports = 0;
        var previews = new List<(string Family, string Phase)>();
        const string replacement = "phase.dds", selectedFile = "selected_mask.dds";
        var window = new Window { Width = 620, Height = 720 };
        try
        {
            void ShowHead(JsonObject view, JsonObject head) =>
                window.Content = new JunctionSignalsEditor(window, view,
                    AssemblySpecialParts.Read("junctions", view).Single(part => part.ModelKey == "light_model" && ReferenceEquals(part.ModelOwner, head)),
                    path =>
                    {
                        Check(path == selectedFile, "the phase imported a different DDS from the one selected");
                        imports++;
                        return replacement;
                    }, () => updates++, previewPhase: (family, phase) => previews.Add((family, phase)))
                {
                    PickEmissiveFile = () => Task.FromResult<string?>(selectedFile)
                };
            static void Pump() => Dispatcher.UIThread.RunJobs();
            T[] Controls<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>()
                .Where(control => control.Name == name && control.IsEffectivelyVisible).ToArray();
            T Find<T>(string name) where T : Control => Controls<T>(name).Single();
            void Click(Button button)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Pump();
            }
            void SelectPhase(string phase, bool pedestrian = false)
            {
                string prefix = pedestrian ? "JunctionPedestrianPhase" : "JunctionPhase";
                Find<RadioButton>(prefix + phase).IsChecked = true;
                Pump();
            }
            void CheckRows(JsonObject head, string phase, bool pedestrian = false)
            {
                var ids = Controls<TextBox>("JunctionLampId");
                Check(ids.Select(box => box.Text).SequenceEqual(Lamps(head, phase, pedestrian).Select(lamp => (string?)lamp["id"])),
                    "the selected signal family and phase must show only its authored lamps");
                Check(Controls<Button>("ChooseJunctionEmissive").Length == 1, "the phase must share one DDS picker");
                if (ids.Length == 0) return;
                var table = Find<Grid>("JunctionPhaseLampTable");
                Control[][] columns = [ids, Controls<ComboBox>("JunctionFace"), Controls<TextBox>("Junction_offsetX"),
                    Controls<TextBox>("Junction_offsetY"), Controls<TextBox>("Junction_offsetZ"), Controls<Button>("RemoveJunctionLamp")];
                foreach (var column in columns)
                {
                    Check(column.Length == ids.Length && column.Select((field, i) => field.Parent == table && Grid.GetRow(field) == i + 1).All(aligned => aligned),
                        "one lamp's controls must share a compact table row");
                }
            }

            ShowHead(mid, mid);
            window.Show();
            Pump();
            Check(Find<RadioButton>("JunctionPhaseWait").IsChecked == true &&
                Find<RadioButton>("JunctionPhaseWait").Parent == Find<RadioButton>("JunctionPhaseGo").Parent &&
                Equals(Find<RadioButton>("JunctionPhasePause").Content, "Pause (optional)") &&
                Equals(Find<RadioButton>("JunctionPhaseGo").Content, "Go") &&
                Controls<RadioButton>("JunctionPedestrianPhaseWait").Length == 0,
                "ordinary traffic lights should start at Wait and offer only car phases");
            CheckRows(mid, "wait");
            SelectPhase("Pause"); CheckRows(mid, "pause");
            SelectPhase("Go"); CheckRows(mid, "go");
            SelectPhase("Wait"); CheckRows(mid, "wait");
            Check(Find<TextBlock>("JunctionPhaseTexture").Text == "Multiple textures", "a mixed phase DDS needs a clear readout");
            Check(previews.SequenceEqual([("vehicle", "wait"), ("vehicle", "pause"), ("vehicle", "go"), ("vehicle", "wait")]) &&
                updates == 0 && JsonNode.DeepEquals(mid, original),
                "car phase selections must update the preview without editing authored DDS paths or rotations");

            Controls<TextBox>("JunctionLampId")[0].Text = "edited_lamp";
            Controls<TextBox>("Junction_offsetX")[0].Text = "3";
            Find<Slider>("Junction_glow").Value = 2;
            Pump();
            Check((string?)light["id"] == "edited_lamp" && (double?)light["offset"]?[0] == 3 &&
                (double?)light["rotation"]?[1] == 27 && (double?)mid["glow"] == 2,
                "lamp ID, offset or signal glow did not update independently of the authored rotation");
            var face = Controls<ComboBox>("JunctionFace")[0];
            face.SelectedItem = face.Items.OfType<string>().Single(item => item == "Right");
            Pump();
            Check((string?)light["face"] == "right" && JsonNode.DeepEquals(light["rotation"], new JsonArray(4.0, 90.0, 8.0)),
                "an explicit face change must update yaw while preserving pitch and roll");

            var expected = mid.DeepClone().AsObject();
            foreach (var lamp in Lamps(expected, "wait")) lamp["emissive"] = replacement;
            Click(Find<Button>("ChooseJunctionEmissive"));
            Check(imports == 1 && JsonNode.DeepEquals(mid, expected),
                "the phase DDS picker must update only the lamps on that signal and phase");

            SelectPhase("Go");
            int count = active.Count;
            Click(Find<Button>("AddJunctionLamp"));
            Check(active.Count == count + 1 && (string?)active[^1]!["light"] == "go",
                "new lamp should be added to the selected phase");
            Click(Controls<Button>("RemoveJunctionLamp")[^1]);
            Check(JsonNode.DeepEquals(mid, expected) && updates >= 7, "remove must target its row and notify the preview");

            var crossing = JunctionSignalsEditor.BlankCrossing();
            foreach (var lamp in crossing["lights"]!.AsArray().OfType<JsonObject>())
            {
                double yaw = (string?)lamp["face"] switch { "right" => 90, "back" => 180, "left" => 270, _ => 0 };
                Check((double?)lamp["rotation"]?[1] == yaw, "blank crossing lamp yaw must match its face");
            }
            mid["pedestrian_crossing"] = crossing;
            var beforeCrossing = mid.DeepClone();
            previews.Clear();
            ShowHead(mid, crossing);
            Pump();
            Check(Find<RadioButton>("JunctionPhaseWait").IsChecked == true &&
                Controls<RadioButton>("JunctionPedestrianPhasePause").Length == 0 &&
                Find<RadioButton>("JunctionPedestrianPhaseWait").Parent == Find<RadioButton>("JunctionPedestrianPhaseGo").Parent &&
                Find<RadioButton>("JunctionPedestrianPhaseWait").Parent != Find<RadioButton>("JunctionPhaseWait").Parent,
                "crossing heads must show a separate Wait/Go pedestrian selector without Pause");
            CheckRows(crossing, "wait");
            SelectPhase("Wait", pedestrian: true); CheckRows(crossing, "wait", pedestrian: true);
            SelectPhase("Go", pedestrian: true); CheckRows(crossing, "go", pedestrian: true);
            SelectPhase("Pause"); CheckRows(crossing, "pause");
            Check(previews.SequenceEqual([("vehicle", "wait"), ("pedestrian", "wait"), ("pedestrian", "go"), ("vehicle", "pause")]) &&
                JsonNode.DeepEquals(mid, beforeCrossing), "crossing phase selections must preview the chosen family without editing the draft");

            Find<Slider>("Junction_glow").Value = 3;
            Pump();
            Check((double?)crossing["glow"] == 3 && (double?)mid["glow"] == 2, "crossing glow did not edit the pedestrian head independently");
            Click(Find<Button>("AddJunctionLamp"));
            var group = Find<ComboBox>("JunctionGroup");
            group.SelectedItem = group.Items.OfType<string>().Single(item => item == "Road Back");
            Pump();
            Check((string?)Lamps(crossing, "pause").Single()["group"] == "road_back",
                "a crossing lamp should support an explicit group edit");
            Click(Find<Button>("AddJunctionLamp"));
            Check(Lamps(crossing, "pause").Select(lamp => (string?)lamp["group"]).ToHashSet().SetEquals(new[] { "road_front", "road_back" }) &&
                !Find<Button>("AddJunctionLamp").IsEnabled, "optional Pause lamps belong only to the two crossing road groups");
            Click(Controls<Button>("RemoveJunctionLamp")[^1]);
            Click(Find<Button>("RemoveJunctionLamp"));
            CheckRows(crossing, "pause");
            Click(Find<Button>("ChooseJunctionEmissive"));
            Check(imports == 2 && (string?)Lamps(crossing, "pause").Single()["emissive"] == replacement,
                "selecting a DDS on empty Pause must seed its first lamp");
            Click(Find<Button>("RemoveJunctionLamp"));

            SelectPhase("Wait", pedestrian: true);
            var expectedCrossing = mid.DeepClone().AsObject();
            foreach (var lamp in Lamps(expectedCrossing["pedestrian_crossing"]!.AsObject(), "wait", pedestrian: true))
                lamp["emissive"] = replacement;
            Click(Find<Button>("ChooseJunctionEmissive"));
            Check(imports == 3 && JsonNode.DeepEquals(mid, expectedCrossing),
                "pedestrian DDS changes must leave the road lamps in the same phase unchanged");
            var pedestrianLamp = Lamps(crossing, "wait", pedestrian: true).Last();
            string pedestrianGroup = (string)pedestrianLamp["group"]!;
            JsonArray OtherLamps(JsonObject lamp) => new(crossing["lights"]!.AsArray().Where(row => !ReferenceEquals(row, lamp))
                .Select(row => row!.DeepClone()).ToArray());
            var untouched = OtherLamps(pedestrianLamp);
            Click(Controls<Button>("RemoveJunctionLamp")[^1]);
            Check(Lamps(crossing, "wait", pedestrian: true).Count() == 1, "remove must delete only its pedestrian lamp");
            Click(Find<Button>("AddJunctionLamp"));
            var restored = Lamps(crossing, "wait", pedestrian: true).Last();
            Check((string?)restored["group"] == pedestrianGroup && (string?)restored["emissive"] == replacement &&
                JsonNode.DeepEquals(OtherLamps(restored), untouched),
                "adding a pedestrian lamp must fill only its family and phase and inherit the phase DDS");

            ShowHead(legacy, legacy);
            Pump();
            Check(!legacy.ContainsKey("pedestrian_crossing"), "opening a legacy junction added a pedestrian crossing");
        }
        finally { window.Close(); }
    }

    static void BlankRoundTrip(AssemblyCatalogue installed, JsonObject example, string fixture)
    {
        string runtime = Path.Combine(Directory.GetParent(fixture)!.FullName, "junction-test", "WorldOverhaul");
        string catalogueFolder = Path.Combine(runtime, "vfx/infrastructure/content/junctions");
        Directory.CreateDirectory(catalogueFolder);
        // A blank can start without the source entry's asset folder. Every required
        // model, material and lamp texture must be imported into the new entry.
        File.Copy(Path.Combine(installed.Root, "junctions.json"), Path.Combine(catalogueFolder, "junctions.json"));
        var library = new AssemblyCatalogue(runtime, "junctions");
        using var draft = library.Blank(library.Entries.First());
        draft.Data["name"] = "Signal test junction";
        string source = installed.Folder(example);
        var authored = example["era"]!["mid"]!.AsObject();
        var appearance = draft.Appearance("mid");
        var crossing = JunctionSignalsEditor.BlankCrossing();
        appearance["pedestrian_crossing"] = crossing;
        var partsWithCrossing = draft.Parts("mid");
        Check(partsWithCrossing.Count == 8 && partsWithCrossing.Count(part => ReferenceEquals(part.ModelOwner, crossing)) == 2 &&
            !draft.Appearance("old").ContainsKey("pedestrian_crossing") && !draft.Appearance("late").ContainsKey("pedestrian_crossing"),
            "adding the pedestrian pole and signal parts to Mid edited another appearance");
        var authoredParts = AssemblySpecialParts.Read("junctions", authored).ToDictionary(part => part.Label);
        foreach (var target in partsWithCrossing)
        {
            var from = authoredParts[target.Label];
            draft.ImportModel("mid", target, Path.Combine(source, from.Model!));
            draft.ImportMaterial("mid", target, Path.Combine(source, from.Material));
        }
        foreach (string? group in new string?[] { null, "pedestrian_crossing" })
        {
            var from = group == null ? authored : authored[group]!.AsObject();
            var target = group == null ? appearance : appearance[group]!.AsObject();
            foreach (var lamp in target["lights"]!.AsArray().OfType<JsonObject>())
            {
                var matching = from["lights"]!.AsArray().OfType<JsonObject>().First(l =>
                    (string?)l["light"] == (string?)lamp["light"] && (string?)l["face"] == (string?)lamp["face"]);
                lamp["emissive"] = draft.ImportTexture(Path.Combine(source, (string)matching["emissive"]!));
            }
        }
        Check(appearance["preview"] == null && appearance["construction_phases"] is JsonArray { Count: 0 } &&
            draft.EraIssue("mid") == null, "Mid must be complete without an optional preview or construction recipe");
        Check(draft.EraIssue("old") != null && draft.EraIssue("late") != null &&
            !draft.UsesMid("old") && !draft.UsesMid("late"), "blank Old and Late must require an explicit choice");
        var oldCatalogue = File.ReadAllBytes(Path.Combine(catalogueFolder, "junctions.json"));
        draft.SetUseMid("old", true);
        CheckPreviewStaging(draft, oldCatalogue, Path.Combine(catalogueFolder, "junctions.json"));
        bool missingLateRefused = false;
        try { draft.Save(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { missingLateRefused = true; }
        Check(missingLateRefused && oldCatalogue.SequenceEqual(File.ReadAllBytes(Path.Combine(catalogueFolder, "junctions.json"))),
            "a blank Late without Use Mid was published");
        draft.SetUseMid("late", true);
        draft.Save();
        var reloaded = new AssemblyCatalogue(runtime, "junctions");
        var saved = reloaded.Entries.Single(entry => (string?)entry["name"] == "Signal test junction");
        string folder = reloaded.Folder(saved);
        Check(reloaded.Id(saved) != library.Id(library.Entries.First()), "new junction reused a template identity");
        foreach (var (_, node) in saved["era"]!.AsObject())
        {
            var view = node!.AsObject();
            JunctionSignalsEditor.Validate(view, relative => File.Exists(Configuration.Within(folder, relative)));
            var parts = AssemblySpecialParts.Read("junctions", view).ToArray();
            Check(parts.Length == 8 && parts.All(p => File.Exists(Configuration.Within(folder, p.Model!)) && File.Exists(Configuration.Within(folder, p.Material))),
                "reopened blank junction did not own all eight signal, pole, and sign assets");
            Check(JsonNode.DeepEquals(view, saved["era"]!["mid"]), "an explicitly inherited era did not receive the populated Mid appearance");
        }
        JunctionModelPlacementTests.Run(reloaded, saved);
    }

    static void CheckPreviewStaging(AssemblyDraft draft, byte[] original, string sourceCatalogue)
    {
        Check(draft.JunctionScene("late") == null, "an incomplete junction produced a full preview");
        var mid = draft.Appearance("mid");
        double glow = mid["glow"]!.GetValue<double>();
        var pole = draft.Parts("mid")[0];
        string role = pole.Role(mid);
        string submaterial = CatalogueMaterialBlocks.Read(File.ReadAllText(draft.Resolve(pole.Material))).Keys.First();
        var tuning = CatalogueMaterialTuning.Edit(mid, role, submaterial);
        tuning["diffuse"] = new JsonObject { ["tint"] = new JsonArray(.5, 1.0, .25, 1.0), ["strength"] = .5 };
        tuning["normal_strength"] = 0.0;
        var first = draft.JunctionScene("old") ?? throw new InvalidOperationException("the inherited Mid draft has no preview");
        Check(first.Models.Count == 8 && first.Models[0].NormalMaps is { Count: > 0 }, "draft preview missed parts or normal-map tuning");

        // The outstanding request must retain its old metadata while edits proceed.
        mid["glow"] = 2.5;
        string game = Path.Combine(draft.Catalogue.GameRoot, new string('x', 100));
        string media = Path.Combine(game, "media_soviet");
        using var files = new NativeAssetPreviewFiles(media);
        var staged = files.Stage(first);
        string path = staged.JunctionCatalogue!;
        string folder = Path.Combine(Path.GetDirectoryName(path)!, "native_1");
        string cache = Path.Combine(game, "WorldOverhaul", "cache", "ap");
        string engineModel = Path.GetRelativePath(media, staged.Models[0].Model);
        Check(path.StartsWith(cache + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            path.Length > 120 && !Path.IsPathRooted(engineModel) && engineModel.Length < 120,
            "junction catalogue must stage on the game volume with short media-relative paths");
        var entry = JsonNode.Parse(File.ReadAllText(path))!["junctions"]![0]!;
        var old = entry["era"]!["old"]!.AsObject();
        Check((string?)entry["asset_directory"] == "native_1" && JsonNode.DeepEquals(old, entry["era"]!["default"]) &&
            (double?)old["glow"] == glow, "private catalogue did not preserve the inherited preview snapshot");
        foreach (var part in AssemblySpecialParts.Read("junctions", old))
        {
            Check(File.Exists(Path.Combine(folder, part.Model!)) && File.Exists(Path.Combine(folder, part.Material)),
                "private preview did not own a model and material pair");
        }
        foreach (var head in new[] { old, old["pedestrian_crossing"]!.AsObject() })
        {
            foreach (var (lamp, index) in head["lights"]!.AsArray().Select((lamp, index) => (lamp!, index)))
            {
                string stagedEmissive = Path.Combine(folder, (string)lamp["emissive"]!);
                var authored = ReferenceEquals(head, old) ? mid : mid["pedestrian_crossing"]!.AsObject();
                string draftEmissive = draft.Resolve((string)authored["lights"]![index]!["emissive"]!);
                Check(File.ReadAllBytes(stagedEmissive).SequenceEqual(File.ReadAllBytes(draftEmissive)), "unsaved emissive was not copied");
            }
        }
        string material = File.ReadAllText(staged.Models[0].Material);
        Check(material.Contains("$DIFFUSECOLOR 0.25 0.5 0.125 1", StringComparison.Ordinal), "staged junction lost its unsaved diffuse adjustment");
        var normal = CatalogueMaterialTuning.TextureLine.Matches(material).First(match => match.Groups["slot"].Value == "2");
        string normalPath = Path.Combine(folder, normal.Groups["file"].Value);
        Check(File.Exists(normalPath) && !File.ReadAllBytes(normalPath).SequenceEqual(File.ReadAllBytes(first.Models[0].NormalMaps!.Values.First().Source)),
            "staged junction did not bake its unsaved normal adjustment");

        var revised = files.Stage(draft.JunctionScene("old")!);
        Check(revised.JunctionCatalogue != path && (double?)JsonNode.Parse(File.ReadAllText(revised.JunctionCatalogue!))!["junctions"]![0]!["era"]!["old"]!["glow"] == 2.5,
            "lamp edit did not get a new private revision");
        Check(original.SequenceEqual(File.ReadAllBytes(sourceCatalogue)), "preview staging rewrote the source catalogue");
        files.Dispose();
        Check(!File.Exists(path) && !File.Exists(revised.JunctionCatalogue), "junction staging survived its owner");
        mid["glow"] = glow;
        CatalogueMaterialTuning.Clear(mid, role);
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
    static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException(message);
    }
}
