using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class AssemblyCatalogueTests
{
    private static readonly string[] Families = [
        "conveyors", "factory_connections", "fences", "foot_bridges", "heating", "industrial_pipes",
        "junctions", "plumbing", "rail_crossings", "road_bridges"
    ];

    internal static void Run(string runtimeRoot, string output, string? validator)
    {
        var fixture = Path.Combine(Path.GetFullPath(output), "assembly-" + Guid.NewGuid().ToString("N"), "WorldOverhaul");
        var relative = Path.GetRelativePath(Path.GetFullPath(runtimeRoot), fixture);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Choose a test output outside the installed WorldOverhaul folder.");

        int entries = 0, appearances = 0;
        foreach (var family in Families)
        {
            var catalogue = new AssemblyCatalogue(runtimeRoot, family);
            var rows = catalogue.Entries.ToArray();
            var stem = family == "road_bridges" ? "bridges" : family;
            var file = Path.Combine(catalogue.Root, stem + ".json");
            var raw = Read(file)[stem]!.AsArray();
            Check(rows.Length > 0 && rows.Length == raw.Count, family + " lost installed rows");
            Check(rows.Select(catalogue.Id).Distinct().Count() == rows.Length, family + " has duplicate editor identities");
            if (family == "heating")
            {
                var underground = rows.First(row => (string?)row["category"] == "underground").DeepClone().AsObject();
                underground["author_notes"] = "Source-specific placement notes";
                underground["tags"] = new JsonArray("authored tag");
                using var fresh = catalogue.Blank(underground);
                Check((string?)fresh.Data["category"] == "underground"
                    && fresh.Parts("mid").Select(part => part.ModelKey).ToHashSet().SetEquals(["primary", "portal"])
                    && fresh.Parts("mid").All(part => part.Model == "" && part.Material == "")
                    && !fresh.Data.ContainsKey("author_notes") && fresh.Data["tags"]!.AsArray().Count == 0,
                    "A blank underground pipe must retain its part roles without inheriting the example's assets or metadata.");
            }
            if (family == "road_bridges")
            {
                Reject(() => catalogue.Copy(rows[0]).Dispose(), "Copied a bridge type without a definition template");
                Reject(() => catalogue.Blank(rows[0]).Dispose(), "Created a blank bridge type without a definition template");
                BridgeCataloguePreviewTests.Run(catalogue, rows);
            }
            if (family == "junctions")
            {
                using var blank = catalogue.Blank(rows[0]);
                blank.Appearance("old")["glow"] = .375;
                Check(blank.IsNew && blank.IsBlank && (double?)blank.Appearance("mid")["glow"] != .375 &&
                    blank.Parts("old").All(part => part.Model == "" && part.Material == ""), "Blank junction reused the source or shared its era drafts");
            }
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                Check(JsonNode.DeepEquals(raw[i], row), family + " changed a row on load");
                var views = row["era"] is JsonObject eras
                    ? eras.Select(pair => pair.Value!.AsObject()).ToArray()
                    : [row];
                foreach (var view in views)
                {
                    CheckParts(catalogue, row, view);
                    appearances++;
                }
            }
            entries += rows.Length;
        }
        SupportedSpanPreviewTests.Run(runtimeRoot);
        FactoryConnectionPreviewTests.Run(runtimeRoot, fixture);
        AssemblyFootbridgePreviewTests.Run(runtimeRoot);
        CheckEmptyCatalogues(runtimeRoot, fixture);
        CheckRoundTrip(runtimeRoot, fixture);
        CheckRailCrossingRoundTrip(runtimeRoot, fixture);
        CheckBridgeAlignment(runtimeRoot, fixture);
        CheckBridgeOffsets(fixture);
        CheckLegacyEraDrafts(runtimeRoot, fixture);
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        RailCrossingControlsTests.Run();
        CatalogueEditorWindowTests.Run();
        CatalogueNotificationTests.Run();
        AssemblyRequiredFieldsTests.CheckBridgeThumbnail(fixture);
        CheckJunctionThumbnails(runtimeRoot, fixture);
        CheckMaterialOnlyEdit(runtimeRoot, fixture);
        CheckCompactRecipes(runtimeRoot, Path.Combine(Path.GetDirectoryName(fixture)!,"compact-recipes","WorldOverhaul"));
        AssemblyRequiredFieldsTests.Run(runtimeRoot, output);
        CheckMaterialSliders(runtimeRoot, fixture);
        JunctionSignalsEditorTests.Run(runtimeRoot, fixture);
        JunctionMarkingTests.Run(runtimeRoot, fixture);
        if (validator != null) CheckNative(runtimeRoot, fixture, validator);
        Console.WriteLine($"PASS: {Families.Length} assembly catalogues, {entries} installed entries, {appearances} appearances, explicit Use Mid, part completeness, draft saves, stale writers and material sliders.");
    }

    private static void CheckJunctionThumbnails(string runtimeRoot, string fixture)
    {
        const string family = "junctions";
        var source = new AssemblyCatalogue(runtimeRoot, family);
        var row = source.Entries.First().DeepClone().AsObject();
        row["era"]!.AsObject().Remove("old");
        string runtime = Path.Combine(Path.GetDirectoryName(fixture)!, "junction-thumbnails", "WorldOverhaul");
        string folder = Path.Combine(runtime, "vfx", "infrastructure", "content", family);
        CopyAssets(source.Folder(row), Path.Combine(folder, Path.GetFileName(source.Folder(row))));
        File.WriteAllText(Path.Combine(folder, family + ".json"),
            new JsonObject { ["eraSupported"] = 1, [family] = new JsonArray(row) }.ToJsonString());

        var catalogue = new AssemblyCatalogue(runtime, family);
        using var draft = catalogue.Edit(catalogue.Entries.Single());
        var owner = new Window { Width = 1100, Height = 750 };
        owner.Show();
        try
        {
            using var bitmap = new SkiaSharp.SKBitmap(16, 16);
            bitmap.Erase(new SkiaSharp.SKColor(80, 120, 70));
            using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            byte[] png = data.ToArray();
            var captures = new List<string>();
            var editor = new AssemblyEditorDialog(draft)
            {
                CaptureJunctionThumbnail = scene =>
                {
                    var junction = scene.Junction ?? throw new IOException("A junction thumbnail must use the native junction scene.");
                    Check(scene.Models.Count == draft.Parts(junction.Era).Count && scene.Models.Count >= 6,
                        "A junction thumbnail lost parts from the complete assembly.");
                    captures.Add(junction.Era);
                    return Task.FromResult(png);
                }
            };
            _ = editor.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();
            draft.Appearance("late")["glow"] = .375;
            CatalogueTabTests.Details(editor);
            Check(!editor.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "GenerateAssemblyPreview"),
                "The junction editor must offer automatic thumbnail capture on Save.");
            var save = editor.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "SaveAssembly");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var confirm = editor.OwnedWindows.Single().GetVisualDescendants().OfType<Button>()
                .Single(button => button.Content?.ToString() == "Save changes");
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 1000 && editor.IsVisible; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            Check(!editor.IsVisible && captures.SequenceEqual(["mid", "late"]),
                "Save must capture the active and changed junction eras and skip untouched fallbacks.");

            var reopened = new AssemblyCatalogue(runtime, family);
            var saved = reopened.Entries.Single();
            Check(saved["era"]?["old"] == null, "Capturing a junction thumbnail must preserve the untouched Old fallback.");
            foreach (string key in captures)
            {
                string path = Configuration.Within(reopened.Folder(saved), (string)saved["era"]![key]!["preview"]!);
                Check(File.ReadAllBytes(path).SequenceEqual(png), "The saved junction must reopen with the captured " + key + " preview.");
            }
        }
        finally { owner.Close(); Dispatcher.UIThread.RunJobs(); }
    }

    private static void CheckMaterialOnlyEdit(string runtimeRoot, string fixture)
    {
        const string family = "junctions";
        const string headLabel = "Traffic light head";
        var source = new AssemblyCatalogue(runtimeRoot, family);
        var row = source.Entries.First().DeepClone().AsObject();
        var mid = row["era"]!["mid"]!.AsObject();
        mid["light_model_center"] = new JsonArray(.375, 4.123456789012345, -.625);
        mid["priority_main"]!["offset"] = new JsonArray(.123456789012345, 1.75, -.25);
        var authoredHead = AssemblySpecialParts.Read(family, mid).Single(part => part.Label == headLabel);
        string runtime = Path.Combine(Path.GetDirectoryName(fixture)!, "assembly-textures", "WorldOverhaul");
        string catalogueFolder = Path.Combine(runtime, "vfx/infrastructure/content", family);
        string sourceAssets = source.Folder(row);
        string assetFolder = Path.Combine(catalogueFolder, Path.GetFileName(sourceAssets));
        CopyAssets(sourceAssets, assetFolder);
        string originalMaterial = Path.Combine(assetFolder, authoredHead.Material);
        string originalText = File.ReadAllText(originalMaterial);
        string submaterial = CatalogueMaterialBlocks.Read(originalText).Keys.First();
        var tuning = CatalogueMaterialTuning.Edit(mid, authoredHead.Role(mid), submaterial);
        tuning["specular"] = new JsonObject { ["strength"] = .32, ["tint"] = new JsonArray(1.0, 1.0, 1.0, 1.0) };
        string cataloguePath = Path.Combine(catalogueFolder, family + ".json");
        File.WriteAllText(cataloguePath, new JsonObject { ["eraSupported"] = 1, [family] = new JsonArray(row) }.ToJsonString());

        string ddsSource = (string)mid["lights"]![0]!["emissive"]!;
        byte[] replacement = File.ReadAllBytes(Path.Combine(assetFolder, ddsSource));
        string input = Path.Combine(Path.GetDirectoryName(runtime)!, "replacement.dds");
        File.WriteAllBytes(input, replacement);

        var catalogue = new AssemblyCatalogue(runtime, family);
        using var edit = catalogue.Edit(catalogue.Entries.Single());
        var head = edit.Parts("mid").Single(part => part.Label == headLabel);
        string model = head.Model!, originalBinding = head.Material;
        byte[] geometry = File.ReadAllBytes(edit.Resolve(model));
        byte[] manifest = File.ReadAllBytes(cataloguePath);
        var files = SurfaceLibrary.Snapshot(assetFolder);
        var untouched = edit.Appearance("mid").DeepClone().AsObject();
        untouched.Remove(head.MaterialKey);
        untouched.Remove("textures");

        var owner = new Window { Width = 1100, Height = 750 };
        owner.Show();
        try
        {
            var editor = new AssemblyEditorDialog(edit);
            _ = editor.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();
            Find<CatalogueModelTable>(editor, "AssemblyModels").Select(headLabel);
            Dispatcher.UIThread.RunJobs();
            Click(editor, "EditCatalogueTexture");
            PumpUntil(() => editor.OwnedWindows.OfType<CatalogueModelImportDialog>().Any(), "Edit texture did not open its modal");
            var modal = editor.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
            PumpUntil(() => Find<Button>(modal, "ImportDiffuseFile").IsEffectivelyEnabled, "The texture modal did not preload its material");
            Check(modal.Title == "Edit texture" && Find<TextBlock>(modal, "ImportModelName").Text == Path.GetFileName(model) &&
                Find<TextBlock>(modal, "ImportMaterialName").Text == Path.GetFileName(originalBinding) &&
                Equals(Find<ComboBox>(modal, "ImportSubmaterial").SelectedItem, submaterial) &&
                !modal.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "ImportModelFile" && button.IsEffectivelyVisible),
                "Edit texture must preload the selected model, material and submaterial without allowing model replacement");

            modal.PickFile = _ => Task.FromResult<string?>(input);
            Click(modal, "ImportDiffuseFile");
            PumpUntil(() => Find<TextBlock>(modal, "ImportDiffuseMap").Text == "replacement.dds" &&
                Find<Button>(modal, "SaveModelImport").IsEffectivelyEnabled, "The modal did not stage the selected DDS");
            Check(head.Material == originalBinding, "Selecting a DDS in the modal changed the parent draft before Apply");
            Click(modal, "SaveModelImport");
            PumpUntil(() => head.Material != originalBinding, "Applying the new diffuse DDS did not update the parent draft");
            CheckMaterial(edit, head);
            var duringEdit = SurfaceLibrary.Snapshot(assetFolder);
            Check(manifest.SequenceEqual(File.ReadAllBytes(cataloguePath)) && files.Count == duringEdit.Count &&
                files.All(file => duringEdit.TryGetValue(file.Key, out var bytes) && file.Value.SequenceEqual(bytes)),
                "Editing a texture changed the published catalogue or its assets before Save");
            edit.Save();
            editor.Close(false);
            Dispatcher.UIThread.RunJobs();
            var confirm = editor.OwnedWindows.SingleOrDefault();
            confirm?.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Discard changes"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }
        finally { owner.Close(); Dispatcher.UIThread.RunJobs(); }

        var reopened = new AssemblyCatalogue(runtime, family);
        using var read = reopened.Edit(reopened.Entries.Single());
        CheckMaterial(read, read.Parts("mid").Single(part => part.Label == headLabel));
        Check(JsonNode.DeepEquals(read.Data["era"]!["old"], row["era"]!["old"]) &&
            JsonNode.DeepEquals(read.Data["era"]!["late"], row["era"]!["late"]),
            "Publishing the Mid texture changed an unrelated authored era");

        static T Find<T>(Control owner, string id) where T : Control =>
            owner.GetVisualDescendants().OfType<T>().Single(control => control.Name == id);
        static void Click(Control owner, string id) =>
            Find<Button>(owner, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void PumpUntil(Func<bool> ready, string message)
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < TimeSpan.FromSeconds(10))
            {
                Dispatcher.UIThread.RunJobs();
                if (ready()) return;
                Thread.Sleep(10);
            }
            throw new InvalidOperationException(message);
        }

        void CheckMaterial(AssemblyDraft draft, AssemblyPart part)
        {
            var appearance = draft.Appearance("mid").DeepClone().AsObject();
            appearance.Remove(part.MaterialKey);
            appearance.Remove("textures");
            Check(part.Model == model && geometry.SequenceEqual(File.ReadAllBytes(draft.Resolve(model))) && JsonNode.DeepEquals(appearance, untouched),
                "A texture change modified geometry, placement, lamp settings, sibling bindings, or material tuning");
            string material = draft.Resolve(part.Material);
            var diffuse = CatalogueMaterialTuning.TextureLine.Matches(File.ReadAllText(material)).First(line => line.Groups["slot"].Value == "0");
            string texture = CatalogueMaterialTuning.TexturePath(diffuse, material, Path.Combine(runtime, "media_soviet"));
            Check(replacement.SequenceEqual(File.ReadAllBytes(texture)), "The edited material did not resolve to the selected DDS");
        }
    }

    private static void CheckCompactRecipes(string runtimeRoot, string fixture)
    {
        foreach (string family in new[] { "road_bridges", "foot_bridges", "fences" })
        {
            var source = new AssemblyCatalogue(runtimeRoot, family);
            var row = source.Entries.First(r => r["construction_phases"]?[0]?["cost"] is JsonObject { Count: >= 2 });
            string key = family == "road_bridges" ? "bridges" : family;
            string target = Path.Combine(fixture,"vfx/infrastructure/content",family);
            CopyAssets(source.Folder(row),Path.Combine(target,Path.GetFileName(source.Folder(row))));
            File.WriteAllText(Path.Combine(target,key+".json"),new JsonObject { [key] = new JsonArray(row.DeepClone()) }.ToJsonString());
            var catalogue = new AssemblyCatalogue(fixture,family);
            using var draft = catalogue.Edit(catalogue.Entries.Single());
            var owner = new Window { Width = 1100, Height = 750 };
            owner.Show();
            var editor = new AssemblyEditorDialog(draft);
            _ = editor.ShowDialog<bool>(owner);
            CatalogueTabTests.Details(editor);
            editor.UpdateLayout();
            var rows = editor.GetVisualDescendants().OfType<StackPanel>()
                .Where(panel => panel.Name == "CataloguePhaseResources").ToArray();
            var phases = row["construction_phases"]!.AsArray();
            Check(rows.Length == phases.Count, family+" should have one resource row per phase");
            ScrollViewer Scroller(StackPanel panel) => panel.GetVisualAncestors().OfType<ScrollViewer>().First();
            void CheckSingleRows()
            {
                for (int i = 0; i < rows.Length; i++)
                {
                    var resources = rows[i].Children;
                    Check(resources.Count == phases[i]!["cost"]!.AsObject().Count,
                        family+" phase lost a resource editor");
                    for (int j = 1; j < resources.Count; j++)
                        Check(resources[j].Bounds.Top == resources[0].Bounds.Top &&
                            resources[j].Bounds.Left > resources[j - 1].Bounds.Right,
                            family+" phase resources should share one row");
                }
            }
            CheckSingleRows();
            Check(rows.Select(Scroller).All(scroll => scroll.Viewport.Width > 0 && scroll.Extent.Width <= scroll.Viewport.Width + 1),
                family+" installed recipes should fit at normal width");
            var scroller = Scroller(rows[0]);
            scroller.MaxWidth = 180;
            editor.UpdateLayout();
            CheckSingleRows();
            double overflow = scroller.Extent.Width - scroller.Viewport.Width;
            scroller.Offset = new Vector(overflow, 0);
            Check(overflow > 0 && Math.Abs(scroller.Offset.X - overflow) < 1,
                family+" resources beyond the narrow viewport should be reachable by scrolling");
            var amount = rows[0].GetVisualDescendants().OfType<NumericUpDown>().First();
            decimal updated = amount.Value!.Value + .125m;
            string id = amount.Name!["ContentCost_".Length..];
            amount.Value = updated;
            draft.Save();
            var expected = row["construction_phases"]!.DeepClone();
            expected[0]!["cost"]![id] = (double)updated;
            Check(JsonNode.DeepEquals(new AssemblyCatalogue(fixture,family).Entries.Single()["construction_phases"],expected),
                family+" amount edit changed another quantity or basis on disk");
            var reset = editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ResetCatalogueConstruction");
            reset.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Check(JsonNode.DeepEquals(draft.Data["construction_phases"],row["construction_phases"]),family+" reset lost the original recipe");
            editor.Close(); owner.Close(); Dispatcher.UIThread.RunJobs();
        }
    }

    private static void CheckEmptyCatalogues(string runtimeRoot, string fixture)
    {
        string runtime = Path.Combine(Directory.GetParent(fixture)!.FullName, "empty", "WorldOverhaul");
        foreach (var family in Families)
        {
            string key = family == "road_bridges" ? "bridges" : family;
            string relative = Path.Combine("vfx", "infrastructure", "content", family, key + ".json");
            string file = Path.Combine(runtime, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var schema = Read(Path.Combine(runtimeRoot, relative));
            schema[key] = new JsonArray();
            File.WriteAllText(file, schema.ToJsonString());
            var catalogue = new AssemblyCatalogue(runtime, family);
            if (family == "road_bridges")
            {
                Reject(() => catalogue.EmptyTemplate(), "An empty bridge catalogue created a template");
                continue;
            }
            using var draft = catalogue.Blank(catalogue.EmptyTemplate());
            int expected = family switch {
                "fences" => 2, "heating" or "industrial_pipes" or "conveyors" => 3,
                "factory_connections" => 10, "junctions" => 6, "rail_crossings" => 2, _ => 1
            };
            foreach (string era in new[] { "old", "mid", "late" })
            {
                var parts = draft.Parts(era);
                Check(parts.Count == expected && parts.All(p => string.IsNullOrEmpty(p.Model) && p.Material == ""),
                    family + " has missing roles or inherited assets in its first " + era + " item");
            }
            Check(draft.IsNew && draft.IsBlank && !catalogue.Entries.Any() && JsonNode.DeepEquals(Read(file), schema),
                family + " published the new item before Save");
        }
    }

    private static void CheckRailCrossingRoundTrip(string runtimeRoot, string fixture)
    {
        const string family = "rail_crossings";
        var source = new AssemblyCatalogue(runtimeRoot, family);
        var sourceRow = source.Entries.First();
        string root = Path.Combine(fixture, "vfx", "infrastructure", "content", family);
        string originalFolder = Path.Combine(root, Path.GetFileName(source.Folder(sourceRow)));
        CopyAssets(source.Folder(sourceRow), originalFolder);
        var row = sourceRow.DeepClone().AsObject();
        row["era"]!["default"]!["author_notes"] = "Default uses an independent setup.";
        row["era"]!["mid"]!["barrier"]!["author_notes"] = "Retain the arm calibration.";
        row["era"]!["mid"]!["lights"]![0]!["world_offset_m"] = new JsonArray(1, 2, 3);
        string file = Path.Combine(root, family + ".json");
        var document = new JsonObject { ["eraSupported"] = 1, [family] = new JsonArray(row) };
        File.WriteAllText(file, document.ToJsonString());

        var catalogue = new AssemblyCatalogue(fixture, family);
        using var edit = catalogue.Edit(catalogue.Entries.Single());
        var pole = edit.Parts("mid").Single(part => part.Label == "Signal pole");
        var arm = edit.Parts("mid").Single(part => part.Label == "Barrier arm");
        string model = edit.Resolve(arm.Model!);
        string material = edit.Resolve(arm.Material);
        edit.ImportReplacement("mid", arm, model, material);
        edit.ImportMaterial("mid", arm, material, preserveTuning: true);
        Check(JsonNode.DeepEquals(Read(file), document) && !File.Exists(Path.Combine(originalFolder, arm.Model!)),
            "The railway crossing model or material was written before Save.");
        Check(edit.Selection("mid", arm)?.Path == edit.Resolve(arm.Material) &&
            arm.Material == Path.ChangeExtension(arm.Model, ".mtl") && pole.Material != arm.Material,
            "Editing the railway crossing arm material broke its staged pair or changed the pole material.");

        var expected = edit.Data.DeepClone();
        edit.Save();
        var reopened = new AssemblyCatalogue(fixture, family);
        Check(JsonNode.DeepEquals(reopened.Entries.Single(), expected),
            "Railway crossing Save changed an untouched era, motion, lights or unknown fields.");
        using (var read = reopened.Edit(reopened.Entries.Single()))
        {
            var savedArm = read.Parts("mid").Single(part => part.ModelKey == "barrier_model");
            Check(savedArm.Model == arm.Model && savedArm.Material == arm.Material &&
                File.Exists(read.Resolve(savedArm.Model!)) && File.Exists(read.Resolve(savedArm.Material)),
                "The railway crossing arm assets could not be reopened.");
        }

        using var blank = reopened.Blank(reopened.EmptyTemplate());
        blank.Data["name"] = "New crossing";
        blank.SetUseMid("old", true);
        blank.SetUseMid("late", true);
        Reject(blank.Save, "A new crossing was published without its models and materials.");
        foreach (var part in blank.Parts("mid"))
            blank.ImportReplacement("mid", part, part.ModelKey == "pole_model" ? edit.Resolve(pole.Model!) : model, material);
        blank.Save();
        var complete = new AssemblyCatalogue(fixture, family);
        var created = complete.Entries.Single(entry => complete.Id(entry) == blank.SavedId);
        using var createdDraft = complete.Edit(created);
        Check(createdDraft.EraIssue("mid") == null &&
            new[] { "old", "late", "default" }.All(era => JsonNode.DeepEquals(created["era"]![era], created["era"]!["mid"])),
            "The new railway crossing did not publish complete mirrored era appearances.");
    }

    private static void CheckRoundTrip(string runtimeRoot, string fixture)
    {
        const string family = "conveyors";
        var source = new AssemblyCatalogue(runtimeRoot, family);
        var document = Read(Path.Combine(source.Root, "conveyors.json"));
        var row = document[family]![0]!.AsObject();
        var target = Path.Combine(fixture, "vfx", "infrastructure", "content", family);
        var folder = Path.Combine(target, (string)row["asset_directory"]!);
        var file = Path.Combine(target, "conveyors.json");
        var assets = source.Folder(row);
        CopyAssets(assets, folder);
        document["test_unknown_root"] = new JsonArray(4, "keep");
        row["test_unknown_row"] = new JsonObject { ["annotation"] = "keep" };
        row["era"]!["old"]!["materials"]!["secondary"]!["test_unknown_role"] = 42;
        // Earlier manifests could have a separately authored Default. Saving must
        // bring it back in sync with Mid, which the game uses when eras are disabled.
        row["era"]!["default"]!["test_old_default"] = true;
        File.WriteAllText(file, document.ToJsonString());

        var catalogue = new AssemblyCatalogue(fixture, family);
        var entry = catalogue.Entries.First();
        var id = catalogue.Id(entry);
        using var edit = catalogue.Edit(entry);
        using var stale = catalogue.Edit(entry);
        Check(ReferenceEquals(edit.Appearance("default"), edit.Appearance("mid")), "Default must edit Mid");
        edit.Data["name"] = "Edited conveyor";
        var role = edit.Parts("old").Single(part => part.ModelKey == "secondary");
        var primary = edit.Parts("old").Single(part => part.ModelKey == "primary");
        var unchanged=edit.Data.DeepClone();
        Reject(()=>edit.ImportReplacement("old",role,edit.Resolve(primary.Model!),Path.Combine(fixture,"missing.mtl")),
            "A broken replacement was accepted");
        Check(JsonNode.DeepEquals(unchanged,edit.Data),"An invalid material changed the assembly model");
        edit.ImportReplacement("old",role,edit.Resolve(primary.Model!),edit.Resolve(primary.Material));
        string previousModel=role.Model!,previousMaterial=role.Material;
        edit.ImportReplacement("old",role,edit.Resolve(primary.Model!),edit.Resolve(primary.Material));
        Check(Path.ChangeExtension(role.Model,".mtl")==role.Material,"Replacement NMF and MTL basenames differ");
        string pairedModel = role.Model!;
        edit.ImportMaterial("old", role, edit.Resolve(primary.Material), preserveTuning: true);
        Check(role.Model == pairedModel && role.Material == Path.ChangeExtension(pairedModel, ".mtl"),
            "Editing textures on a newly imported model broke its NMF/MTL pair");
        Check(role.Model != primary.Model && File.Exists(edit.Resolve(role.Model!)), "Model import was not staged");
        Check(JsonNode.DeepEquals(Read(file), document) && JsonNode.DeepEquals(entry, row) &&
            !File.Exists(Path.Combine(folder, role.Model!)), "Editing changed the source before Save");
        var expected = document.DeepClone().AsObject();
        var edited = edit.Data.DeepClone().AsObject();
        edited["era"]!["default"] = edited["era"]!["mid"]!.DeepClone();
        expected[family]!.AsArray()[0] = edited;
        edit.Save();
        Check(!File.Exists(Path.Combine(folder,previousModel)) && !File.Exists(Path.Combine(folder,previousMaterial)),
            "A superseded assembly model or material was published");
        Check(JsonNode.DeepEquals(Read(file), expected), "Save changed a sibling, an untouched era, or unknown metadata");
        var reopened = new AssemblyCatalogue(fixture, family);
        using (var read = reopened.Edit(reopened.Entries.Single(item => reopened.Id(item) == id)))
        {
            var savedRole = read.Parts("old").Single(part => part.ModelKey == "secondary");
            Check(savedRole.Model == role.Model && File.ReadAllBytes(read.Resolve(savedRole.Model!)).SequenceEqual(File.ReadAllBytes(Path.Combine(assets, primary.Model!))),
                "The old secondary model or its bytes were lost on reload");
        }
        var good = File.ReadAllBytes(file);
        stale.Data["name"] = "Stale edit";
        Reject(stale.Save, "A stale catalogue edit overwrote another writer");
        Check(File.ReadAllBytes(file).SequenceEqual(good), "A stale save changed the catalogue");

        using var conflicting = reopened.Edit(reopened.Entries.First());
        var external = Path.Combine(folder, "external-note.txt");
        File.WriteAllText(external, "external edit");
        conflicting.Data["description"] = "another change";
        Reject(conflicting.Save, "A stale asset folder overwrote another writer");
        Check(File.ReadAllBytes(file).SequenceEqual(good) && File.ReadAllText(external) == "external edit",
            "A failed save published data or removed the other writer's file");

        using var copy = reopened.Copy(reopened.Entries.First());
        copy.Data["name"] = "Copied conveyor";
        Check(!copy.UsesMid("old") && !copy.UsesMid("late"), "Copy silently replaced an authored appearance with Mid");
        var latePart = copy.Parts("late").Single(p => p.ModelKey == "pillar");
        latePart.MaterialOwner[latePart.MaterialKey] = "";
        Check(copy.PartIssue("late", latePart) != null && copy.EraIssue("late") != null && copy.EraIssue("mid") == null,
            "One missing material must flag its own part and era");
        copy.SetUseMid("late", true);
        copy.SetUseMid("late", false);
        Check(!copy.UsesMid("late") && copy.EraIssue("late") != null, "Turning Use Mid off discarded the incomplete custom appearance");
        Reject(copy.Save, "A partially configured Late appearance was published");
        Check(File.ReadAllBytes(file).SequenceEqual(good), "An incomplete copy changed the catalogue");
        copy.SetUseMid("late", true);
        var midPart = copy.Parts("mid").Single(p => p.ModelKey == "primary");
        string midModel = midPart.Model!;
        midPart.ModelOwner![midPart.ModelKey!] = "";
        Check(copy.EraIssue("late") != null && copy.EraIssue("mid") != null, "Inherited Late reported ready with an incomplete Mid");
        Reject(copy.Save, "A new item inherited an incomplete Mid");
        midPart.ModelOwner[midPart.ModelKey!] = midModel;
        Check(copy.UsesMid("late") && copy.EraIssue("late") == null, "Inherited Late did not become ready when Mid was complete");
        var midAppearance = copy.Appearance("mid");
        var name = CatalogueMaterialBlocks.Read(File.ReadAllText(copy.Resolve(midPart.Material))).First().Key;
        CatalogueMaterialTuning.Edit(midAppearance, midPart.Role(midAppearance), name)["specular"] =
            new JsonObject { ["strength"] = 1.15, ["tint"] = new JsonArray(1.0, 1.0, 1.0, 1.0) };
        copy.Save();
        var copied = new AssemblyCatalogue(fixture, family);
        var newRow = copied.Entries.Single(item => (string?)item["name"] == "Copied conveyor");
        Check(copied.Id(newRow) != id && Directory.Exists(copied.Folder(newRow)) &&
            JsonNode.DeepEquals(copied.Entries.Single(item => copied.Id(item) == id), edited), "Copy did not preserve the source identity and fields");
        using (var read = copied.Edit(newRow))
        {
            Check(JsonNode.DeepEquals(read.Data["era"]!["late"], read.Data["era"]!["mid"]) &&
                JsonNode.DeepEquals(read.Data["era"]!["default"], read.Data["era"]!["mid"]) &&
                JsonNode.DeepEquals(read.Data["era"]!["old"], edited["era"]!["old"]) && !read.UsesMid("late"),
                "Use Mid must publish complete independent appearance data and preserve the authored Old era");
            var baked = read.Parts("late").Single(p => p.ModelKey == "primary");
            Check(baked.Material != midPart.Material && File.Exists(read.Resolve(baked.Material)),
                "The inherited Late appearance refers to the source material instead of packaged Mid");
        }
        using var blank = copied.Blank(newRow);
        Check(blank.IsNew && blank.IsBlank && blank.Parts("mid").All(part => part.Model == "" && part.Material == "") &&
            (string?)blank.Data["name"] == "", "Blank template retained the copied name or model assets");
    }

    private static void CheckLegacyEraDrafts(string runtimeRoot, string fixture)
    {
        const string family = "conveyors";
        var source = new AssemblyCatalogue(runtimeRoot, family);
        var row = source.Entries.First().DeepClone().AsObject();
        var authoredLate = row["era"]!["late"]!.DeepClone();
        var fallback = row["era"]!["default"]!.DeepClone();
        row["era"] = new JsonObject { ["default"] = fallback.DeepClone() };
        string runtime = Path.Combine(Directory.GetParent(fixture)!.FullName, "legacy-eras", "WorldOverhaul");
        string folder = Path.Combine(runtime, "vfx", "infrastructure", "content", family);
        CopyAssets(source.Folder(row), Path.Combine(folder, (string)row["asset_directory"]!));
        string file = Path.Combine(folder, family + ".json");
        var manifest = new JsonObject { ["eraSupported"] = 1, [family] = new JsonArray(row) };
        File.WriteAllText(file, manifest.ToJsonString());

        var catalogue = new AssemblyCatalogue(runtime, family);
        using (var copy = catalogue.Copy(catalogue.Entries.First()))
        {
            Check(JsonNode.DeepEquals(copy.Appearance("mid"), fallback) && copy.EraIssue("mid") == null,
                "A legacy Default appearance must supply the copy's Mid assets and recipe");
            Check(copy.EraIssue("old") != null && copy.EraIssue("late") != null,
                "A copy must require an explicit choice for each missing era");
            Reject(copy.Save, "A default-only copy was published with undecided Old and Late appearances");
            copy.SetUseMid("old", true); copy.SetUseMid("late", true); copy.Save();
            var saved = new AssemblyCatalogue(runtime, family).Entries.Last()["era"]!;
            foreach (string key in new[] { "old", "mid", "late", "default" })
                Check(JsonNode.DeepEquals(saved[key], fallback), "Explicit legacy copy lost the original " + key + " appearance");
        }

        catalogue = new AssemblyCatalogue(runtime, family);
        using (var edit = catalogue.Edit(catalogue.Entries.First()))
        {
            Check(JsonNode.DeepEquals(edit.Appearance("old"), fallback) && JsonNode.DeepEquals(edit.Appearance("late"), fallback),
                "Existing default-only item must display its fallback in Old and Late");
            edit.Appearance("old")["author_note"] = "Independent Old";
            Check(edit.Appearance("mid")["author_note"] == null, "Editing a missing era modified Mid");
            edit.Save();
            var saved = new AssemblyCatalogue(runtime, family).Entries.First()["era"]!;
            Check((string?)saved["old"]?["author_note"] == "Independent Old" && saved["late"] == null &&
                JsonNode.DeepEquals(saved["mid"], fallback) && JsonNode.DeepEquals(saved["default"], fallback),
                "Saving an existing legacy item lost its authored edit or materialized an untouched Late row");
        }

        row["era"] = new JsonObject { ["mid"] = fallback.DeepClone(), ["late"] = authoredLate.DeepClone() };
        File.WriteAllText(file, manifest.ToJsonString());
        catalogue = new AssemblyCatalogue(runtime, family);
        using var partial = catalogue.Copy(catalogue.Entries.First());
        Check(partial.EraIssue("old") != null && partial.EraIssue("mid") == null && partial.EraIssue("late") == null &&
            JsonNode.DeepEquals(partial.Appearance("late"), authoredLate), "Copying a partial catalogue lost an independent authored era");
        partial.SetUseMid("old", true);
        // The earlier legacy copy already took this name; prove that a new writer uses its own identity.
        partial.Data["name"] = "Missing only Old";
        partial.Save();
        var result = new AssemblyCatalogue(runtime, family).Entries.Last()["era"]!;
        Check(JsonNode.DeepEquals(result["late"], authoredLate) && JsonNode.DeepEquals(result["old"], fallback),
            "Saving a partial copy overwrote Late or discarded the explicit Old fallback");
    }

    private static void CheckBridgeAlignment(string runtime, string fixture)
    {
        var library = new AssemblyCatalogue(runtime, "road_bridges");
        string destination = Path.Combine(fixture, "vfx", "infrastructure", "content", "road_bridges");
        CopyAssets(library.Root, destination);
        string file = Path.Combine(destination, "bridges.json");
        var manifest = Read(file);
        var bridge = manifest["bridges"]!.AsArray().OfType<JsonObject>().First(row => (string?)row["bridge_type"] == "straight");
        string id = (string)bridge["directory"]!;
        // Emulate an older preset that inherits the actual flag from its blank INI.
        string template = Path.Combine(destination, id, (string)bridge["definition_template"]!);
        string inherited = BridgeStructure.Remove(File.ReadAllText(template), "CURVED_ALIGNMENT") + "\n$CURVED_ALIGNMENT\n";
        File.WriteAllText(template, inherited);
        bridge["bridge_type"] = "curved";
        var tokens = bridge["requiredToken"]!.AsObject();
        tokens.Remove("CURVED_ALIGNMENT");
        tokens.Remove("$CURVED_ALIGNMENT");
        File.WriteAllText(file, manifest.ToJsonString());

        foreach (bool curved in new[] { false, true })
        {
            var source = new AssemblyCatalogue(fixture, "road_bridges");
            using var draft = source.Edit(source.Entries.Single(row => source.Id(row) == id));
            draft.SetBridgeAlignment(curved);
            draft.Save();
            var loaded = BridgePresetCatalogue.Read(fixture).Single(p => p.Id == id);
            string[] flags = RoadText.Tokens(loaded.DefinitionText).Where(t => t.Key == "CURVED_ALIGNMENT").Select(t => t.Value).ToArray();
            Check(loaded.BridgeType == (curved ? "curved" : "straight") &&
                loaded.Geometry.ContainsKey("CURVED_ALIGNMENT") == curved && flags.SequenceEqual(curved ? new[] { "" } : Array.Empty<string>()),
                "The saved catalogue card and generated bridge definition must agree on alignment");
            Check(File.ReadAllText(template) == inherited, "Changing alignment must preserve the authored blank template");
        }
    }

    private static void CheckBridgeOffsets(string fixture)
    {
        AssemblyCatalogue Open() => new(fixture, "road_bridges");
        var source = Open();
        AssemblyDraft Edit(string id)
        {
            var current = Open();
            return current.Edit(current.Entries.Single(row => current.Id(row) == id));
        }
        string file = Path.Combine(source.Root, "bridges.json");
        var manifest = Read(file);
        var wood = manifest["bridges"]!.AsArray().OfType<JsonObject>().Single(row => (string?)row["directory"] == "road_bridge_wood");
        wood["requiredToken"]!.AsObject().Remove("$SURFACE_VERTICAL_OFFSET");
        File.WriteAllText(file, manifest.ToJsonString());
        string before = File.ReadAllText(file);
        using (var stone = Edit("road_bridge_stone"))
            Check(stone.BridgeVerticalOffset("DECK_VERTICAL_OFFSET") == 8.3 && stone.BridgeRailingOffsets() == null,
                "The stone bridge must show its authored support depth and has no separate railings");
        using (var cancelled = Edit("road_bridge_wood"))
        {
            Check(cancelled.BridgeVerticalOffset("SURFACE_VERTICAL_OFFSET") == .1, "The wooden deck must inherit its road clearance from its INI");
            cancelled.SetBridgeVerticalOffset("SURFACE_VERTICAL_OFFSET", -.125);
        }
        Check(File.ReadAllText(file) == before, "Discarding offset edits must preserve the catalogue");
        using (var edit = Edit("road_bridge_concrete"))
        {
            string rendering = Path.Combine(fixture, "config", "infrastructure", "rendering.ini");
            byte[]? originalRendering = File.Exists(rendering) ? File.ReadAllBytes(rendering) : null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(rendering)!);
                File.WriteAllText(rendering, "[bridges]\nsmooth_curves=0\n");
                Check(edit.BridgeScene("mid").Bridge is { SmoothCurves: false },
                    "Bridge specimen must honor the local smooth-curves opt out");
                File.WriteAllText(rendering, "[bridges]\n# smooth_curves=1\n");
                Check(edit.BridgeScene("mid").Bridge is { SmoothCurves: true },
                    "Bridge specimen must use the runtime smoothing default when the setting is absent");
            }
            finally
            {
                if (originalRendering is {} bytes) File.WriteAllBytes(rendering, bytes);
                else File.Delete(rendering);
            }
            var inferred = edit.BridgeRailingOffsets()!.Value;
            var initial = edit.Data.DeepClone();
            edit.SetBridgeRailingOffsets(inferred.Left - 1, inferred.Right + 1);
            edit.SetBridgeRailingOffsets(inferred.Left, inferred.Right);
            Check(JsonNode.DeepEquals(initial, edit.Data), "Restoring the inferred railing offsets added an override");
            Reject(() => edit.SetBridgeRailingOffsets(1, 0), "Accepted a left railing on the right of centre");
            Reject(() => edit.SetBridgeVerticalOffset("DECK_VERTICAL_OFFSET", double.PositiveInfinity), "Accepted infinite support depth");
            edit.SetBridgeVerticalOffset("DECK_VERTICAL_OFFSET", -.25);
            edit.SetBridgeVerticalOffset("SURFACE_VERTICAL_OFFSET", -.125);
            edit.SetBridgeRailingOffsets(-4.75, 0);
            edit.Save();
        }
        var preset = BridgePresetCatalogue.Read(fixture).Single(p => p.Id == "road_bridge_concrete");
        Check(preset.Geometry["DECK_VERTICAL_OFFSET"] == "-0.25" && preset.Geometry["SURFACE_VERTICAL_OFFSET"] == "-0.125"
            && preset.Geometry["SIDE_OFFSETS"] == "-4.75 0", "Saved signed deck and railing offsets must reach the preset chooser");
        using (var edit = Edit("road_bridge_wood"))
        {
            edit.SetBridgeVerticalOffset("SURFACE_VERTICAL_OFFSET", 0);
            edit.Save();
        }
        Check(BridgePresetCatalogue.Read(fixture).Single(p => p.Id == "road_bridge_wood").Geometry["SURFACE_VERTICAL_OFFSET"] == "0",
            "An explicit zero must override the blank INI's surface clearance");
    }

    private static void CopyAssets(string assets, string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var src in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(folder, Path.GetRelativePath(assets, src));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(src, dest);
        }
    }

    private static void CheckMaterialSliders(string runtimeRoot, string fixture)
    {
        var source = new AssemblyCatalogue(runtimeRoot, "heating");
        var heating = source.Entries.First(r => r["models"]?["secondary"] != null);
        var target = Path.Combine(fixture, "vfx", "infrastructure", "content", "heating");
        CopyAssets(source.Folder(heating), Path.Combine(target, (string)heating["asset_directory"]!));
        File.WriteAllText(Path.Combine(target, "heating.json"), new JsonObject {
            ["eraSupported"] = 0, ["heating"] = new JsonArray(heating.DeepClone())
        }.ToJsonString());

        foreach (string family in new[] { "heating", "conveyors" })
        {
            bool shared = family == "heating";
            string era = shared ? "mid" : "old";
            var library = new AssemblyCatalogue(fixture, family);
            var original = library.Entries.First();
            using var draft = library.Edit(original);
            var part = draft.Parts(era).Single(p => p.ModelKey == "secondary");
            string oldMaterial = part.Material;
            var oldPath = draft.Resolve(oldMaterial);
            var oldBytes = File.ReadAllBytes(oldPath);
            var blocks = CatalogueMaterialBlocks.Read(File.ReadAllText(oldPath));
            var (submaterial, body) = blocks.First();
            const double strength = 1.37;
            int updates = 0;
            using var controls = new CatalogueModelMaterialControls(() => draft.Selection(era, part), () => updates++);
            var window = new Window { Content = controls };
            window.Show();
            try
            {
                controls.RefreshSelection();
                Dispatcher.UIThread.RunJobs();
                controls.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "CatalogueSpecularStrength").Value = strength;
                controls.FlushPending();
                Check(updates == 1, family + " adjustment failed to update the draft preview");
            }
            finally { window.Close(); }
            draft.Save();
            var reloaded = new AssemblyCatalogue(fixture, family);
            using var after = reloaded.Edit(reloaded.Entries.First(r => reloaded.Id(r) == library.Id(original)));
            var chosen = after.Parts(era).Single(p => p.ModelKey == "secondary");
            Check(chosen.Material != oldMaterial && File.ReadAllBytes(oldPath).SequenceEqual(oldBytes), family + " overwrote the authored MTL");
            var baked = CatalogueMaterialBlocks.Read(File.ReadAllText(after.Resolve(chosen.Material)));
            var tint = CatalogueMaterialBlocks.Tint(CatalogueMaterialBlocks.ReadColour(body, "SPECULAR"));
            var result = CatalogueMaterialBlocks.ReadColour(baked[submaterial], "SPECULAR");
            for (int i = 0; i < 4; i++)
                Check(Math.Abs(result[i] - (i == 3 ? tint[i] : tint[i] * strength)) < .000001, family + " saved an incorrect specular colour");
            var settings = CatalogueMaterialTuning.Records(after.Appearance(era), chosen.Role(after.Appearance(era)));
            Check((double?)settings?[submaterial]?["specular"]?["strength"] == strength, family + " lost the slider value on reload");
            if (shared)
            {
                Check(after.Parts(era).All(p => p.Material == chosen.Material), "Heating roles did not share the adjusted MTL");
                var roles = after.Parts(era);
                var before = File.ReadAllBytes(Path.Combine(target, "heating.json"));
                string mtl = chosen.Material;
                chosen.MaterialOwner[chosen.MaterialKey] = "absent-heating-material.mtl";
                Check(roles.All(p => after.PartIssue(era, p) != null) && after.EraIssue(era) != null, "Missing shared heating material did not flag every role");
                Reject(after.Save, "Heating with a missing shared material was saved");
                chosen.MaterialOwner[chosen.MaterialKey] = mtl;
                chosen.ModelOwner![chosen.ModelKey!] = "";
                Check(roles.All(p => (after.PartIssue(era, p) != null) == (p.ModelKey == chosen.ModelKey)) && after.EraIssue(era) != null,
                    "One missing heating mesh should flag just that part");
                Reject(after.Save, "A valid shared MTL concealed a missing heating mesh");
                Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(target, "heating.json"))), "Incomplete heating changed the saved catalogue");
            }
            else
            {
                Check(after.Parts(era).Single(p => p.ModelKey == "primary").Material == draft.Parts(era).Single(p => p.ModelKey == "primary").Material, "Secondary conveyor edit changed the primary role");
                foreach (string other in new[] { "mid", "late", "default" })
                    Check(JsonNode.DeepEquals(original["era"]![other], after.Data["era"]![other]), "Old conveyor adjustment changed the " + other + " era");
            }
        }
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
        throw new InvalidDataException(message);
    }

    private static void CheckNative(string runtime, string fixture, string validator)
    {
        var staging = Path.Combine(fixture, "vfx", "infrastructure", "content");
        var installed = Path.Combine(runtime, "vfx", "infrastructure", "content");
        // Strict inventory validation also needs the other signal sets, plus any
        // original conveyor siblings which the isolated editing checks never open.
        foreach (var family in new[] { "junctions", "rail_signals" })
            CopyAssets(Path.Combine(installed, family), Path.Combine(staging, family));
        var source = new AssemblyCatalogue(runtime, "conveyors");
        foreach (var row in source.Entries)
        {
            var folder = Path.Combine(staging, "conveyors", (string)row["asset_directory"]!);
            if (!Directory.Exists(folder)) CopyAssets(source.Folder(row), folder);
        }
        var conveyors = new AssemblyCatalogue(fixture, "conveyors");
        var copyId = conveyors.Id(conveyors.Entries.Single(row => (string?)row["name"] == "Copied conveyor"));
        var heats = new AssemblyCatalogue(fixture, "heating");
        var heatingId = heats.Id(heats.Entries.Single());
        var output = Directory.GetParent(fixture)!.FullName;
        var media = Path.Combine(Directory.GetParent(Path.GetFullPath(runtime))!.FullName, "media_soviet");
        foreach (string era in new[] { "old", "mid", "late", "default" })
        {
            var report = Path.Combine(output, "native-" + era + ".txt");
            var start = new ProcessStartInfo(Path.GetFullPath(validator)) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in new[] { "--catalogues", Path.Combine(fixture, "config", "infrastructure"),
                Path.Combine(fixture, "vfx", "infrastructure"), media, era, report }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Unable to start the catalogue validator.");
            if (!process.WaitForExit(60000)) { process.Kill(); throw new TimeoutException("Catalogue validation timed out for " + era); }
            Check(process.ExitCode == 0, "Native catalogue validation failed for " + era);
            var records = File.ReadAllLines(report);
            Check(records.Contains("record=conveyors/" + copyId) && records.Contains("record=heating/" + heatingId) &&
                records.Contains("record=rail_crossings/native_1"),
                "The native " + era + " registry omitted an edited or created assembly.");
        }
    }

    private static void CheckParts(AssemblyCatalogue catalogue, JsonObject row, JsonObject appearance)
    {
        // Paths distinguish separate role fields even when they name the same file.
        // A shared material is expected once, regardless of how many models use it.
        var expected = new HashSet<string>();
        void FindFiles(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (_, value) in obj) FindFiles(value);
                    break;
                case JsonArray array:
                    foreach (var value in array) FindFiles(value);
                    break;
                case JsonValue value when value.TryGetValue<string>(out string? path) &&
                    (path.EndsWith(".nmf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase)):
                    expected.Add(value.GetPath());
                    break;
            }
        }
        FindFiles(appearance);
        var actual = new HashSet<string>();
        var parts = catalogue.Parts(appearance);
        var context = catalogue.Family + "/" + catalogue.Id(row) + " " + appearance.GetPath();
        Check(parts.Count > 0 && parts.Select(p => p.Label).Distinct().Count() == parts.Count, context + " has missing or ambiguous part choices");
        foreach (var part in parts)
        {
            if (part.ModelKey is {} key)
            {
                actual.Add(part.ModelOwner![key]!.GetPath());
                Check(!string.IsNullOrEmpty(part.Model) && File.Exists(Path.Combine(catalogue.Folder(row), part.Model)), context + " lost model " + part.Label);
            }
            else Check(catalogue.Family == "factory_connections" && part.Model == null, context + " has an unexpected material-only role");
            actual.Add(part.MaterialOwner[part.MaterialKey]!.GetPath());
            Check(File.Exists(Path.Combine(catalogue.Folder(row), part.Material)), context + " lost material " + part.Label);
            if (appearance["models"] is JsonObject && part.ModelKey is {} role)
            {
                var authoredMaterial = appearance["materials"]?[role]?["material"] ?? appearance["material"];
                Check(ReferenceEquals(authoredMaterial, part.MaterialOwner[part.MaterialKey]), context + " paired the wrong material with " + role);
            }
            else if (catalogue.Family == "junctions")
                Check(ReferenceEquals(part.ModelOwner, part.MaterialOwner) && part.MaterialKey == part.ModelKey!.Replace("model", "material"), context + " mixed junction roles");
            else if (catalogue.Family == "road_bridges")
                Check(part.MaterialKey == part.ModelKey!.Replace("MODEL", "MATERIAL"), context + " mixed bridge roles");
        }
        Check(actual.SetEquals(expected), context + " omitted or added model/material fields: " + string.Join(", ", expected.Except(actual).Concat(actual.Except(expected))));
    }

    private static JsonObject Read(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidDataException(message);
    }
}
