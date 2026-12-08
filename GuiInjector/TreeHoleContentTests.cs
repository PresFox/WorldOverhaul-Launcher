using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class TreeHoleContentTests
{
    internal static void Run(string fixtureRuntime, string output)
    {
        if (Path.Exists(output)) throw new IOException("Use a fresh isolated tree-hole test directory.");
        string source = Path.Combine(Path.GetFullPath(fixtureRuntime), "vfx/infrastructure/content/tree_holes");
        string runtime = Path.Combine(Path.GetFullPath(output), "WorldOverhaul");
        string root = Path.Combine(runtime, "vfx/infrastructure/content/tree_holes");
        string catalogue = Path.Combine(root, "tree_holes.json");
        var fixtureBefore = Snapshot(source);
        CopyFolder(source, root);

        // Future fields, authored material text and unreferenced files must survive
        // an edit/copy, including data the current editor does not understand.
        var document = Parse(catalogue);
        document["future_catalogue"] = new JsonObject { ["value"] = 17 };
        var soilData = document["tree_holes"]!.AsArray().OfType<JsonObject>()
            .Single(n => CatalogueIdentity.Reference(n) == "tree_hole_default_8");
        soilData["future_entry"] = new JsonObject { ["enabled"] = true };
        string soilFolder = Path.Combine(root, soilData["asset_directory"]!.GetValue<string>());
        foreach (string era in RoadContentDraft.EraNames)
        {
            soilData["era"]![era]!["future_era"] = new JsonArray(era, 23);
            string material = Path.Combine(soilFolder, soilData["era"]![era]!["material"]!.GetValue<string>());
            File.AppendAllText(material, "\n# Tree-hole material preservation fixture: " + era + "\n");
            File.WriteAllText(Path.Combine(soilFolder, era, "authoring.notes"), "Keep " + era + " notes.");
        }
        File.WriteAllText(catalogue, document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        // Even explicit shared-save requests must leave infrastructure definitions alone.
        string definition = Path.Combine(runtime, "config/infrastructure/roads/custom_roads/tree_hole_probe/road.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(definition)!);
        File.WriteAllText(definition, "$INTERNAL_NAME tree_hole_probe\r\n$LANE_TREE_HOLE tree_hole_default_8\r\n# preserve exact definition bytes\r\n");
        var definitionsBefore = Snapshot(Path.Combine(runtime, "config"));

        var library = new RoadContentLibrary(runtime);
        var entries = library.Load(RoadContentKind.TreeHoles);
        Check(entries.Select(e => e.Id).OrderBy(x => x).SequenceEqual(new[]
        {
            "tree_hole_default_8", "tree_hole_native_5", "tree_hole_plain_6"
        }), "current fixture identities");
        Check(entries.All(e => e.IsCustom && !LaneLightDialog.IsNative(e)), "authored sources are shared entries, not source-Native copies");
        var originals = entries.ToDictionary(e => e.Id, e => e.Data.DeepClone());
        var assetBaselines = entries.ToDictionary(e => e.Id, e => Snapshot(e.Folder));

        var beforeDrafts = Snapshot(runtime);
        foreach (var entry in entries)
        {
            var edit = library.Edit(entry);
            Check(edit.EraSupported && edit.Eras.Count == 4, "four eras: " + entry.Id);
            foreach (string era in RoadContentDraft.EraNames)
            {
                edit.SelectedEra = era;
                Check(File.Exists(edit.ModelPath) && File.Exists(edit.MaterialPath) && File.Exists(edit.PreviewPath), "era assets: " + entry.Id + "/" + era);
            }
            Check(library.Validate(edit) == null, "valid shipped hole: " + entry.Id);
            edit.Data["name"] = "Cancelled edit";
            edit.ActiveData["future_cancelled"] = true;
            var copy = library.CopyDraft(entry);
            Check(copy.Existing == null && copy.CopySource?.Id == entry.Id && copy.OriginalFiles.Count == 0, "independent copy draft: " + entry.Id);
            Check(copy.Data["id"] == null && copy.Data["internal_name"] == null && copy.Data["asset_directory"] == null, "copy identity deferred to save");
            copy.Data["name"] = "Cancelled copy";
            copy.Eras["old"].Data["verticalOffset"] = .123;
            Check(JsonNode.DeepEquals(entry.Data, originals[entry.Id]), "draft mutation must not alias source data");
        }
        var cancelledNew = library.NewDraft(RoadContentKind.TreeHoles);
        cancelledNew.Data["name"] = "Cancelled new tree hole";
        Check(Same(beforeDrafts, Snapshot(runtime)), "opening, validating and cancelling drafts writes no files");

        // All three real assets include their own era metadata. A save must neither
        // invent barrier previews nor discard authored top previews, offsets or optional fields.
        foreach (var entry in entries)
        {
            var saved = library.Save(library.Edit(entry), updateDefinitions: true);
            var expected = originals[entry.Id].DeepClone();
            expected["era"]!["default"] = expected["era"]!["mid"]!.DeepClone();
            Check(JsonNode.DeepEquals(saved.Data, expected), "authored metadata preserved with Mid as default: " + entry.Id);
            Check(Same(assetBaselines[entry.Id], Snapshot(saved.Folder)), "unchanged native assets: " + entry.Id);
            CheckNoBarrierData(saved, assetBaselines[entry.Id]);
        }

        var soil = library.Load(RoadContentKind.TreeHoles).Single(e => e.Id == "tree_hole_default_8");
        var shared = library.Edit(soil);
        shared.Data["description"] = "Updated shared soil description";
        var sharedSaved = library.Save(shared, updateDefinitions: true);
        Check(sharedSaved.Id == soil.Id && sharedSaved.Folder == soil.Folder
            && sharedSaved.Data["source"]!.GetValue<string>() == "BlenderCodex"
            && sharedSaved.Data["description"]!.GetValue<string>() == "Updated shared soil description", "authored-source edit updates the shared entry in place");
        soil = sharedSaved;
        var soilOriginal = soil.Data.DeepClone();
        var soilAssets = Snapshot(soil.Folder);
        var draft = library.CopyDraft(soil);
        draft.Data["name"] = "Independent soil copy";
        draft.Eras["old"].Data["verticalOffset"] = -.125;
        var copied = library.Save(draft, updateDefinitions: true);
        Check(copied.IsCustom && copied.Id == "tree_hole_independent_soil_copy_9" && copied.Folder != soil.Folder, "fresh custom identity and destination");
        Check(copied.Data["source"]!.GetValue<string>() == "Custom", "copy source classification");
        Check(copied.Data["future_entry"]!["enabled"]!.GetValue<bool>(), "unknown entry field copied");
        Check(Same(soilAssets, Snapshot(copied.Folder)), "copy includes every source asset and unreferenced file byte-for-byte");
        foreach (string era in RoadContentDraft.EraNames)
        {
            var copiedEra = copied.Data["era"]![era]!;
            var expected = soilOriginal["era"]![era]!.DeepClone();
            if (era == "old") expected["verticalOffset"] = -.125;
            Check(JsonNode.DeepEquals(copiedEra, expected), "complete copied era metadata: " + era);
            foreach (string role in new[] { "model", "material", "preview" })
                Check(File.Exists(Path.Combine(copied.Folder, copiedEra[role]!.GetValue<string>())), "copied era " + role);
            foreach (var texture in copiedEra["textures"]!.AsArray())
                Check(File.Exists(Path.Combine(copied.Folder, texture!.GetValue<string>())), "copied era texture");
        }
        CheckNoBarrierData(copied, soilAssets);
        Check(JsonNode.DeepEquals(library.Load(RoadContentKind.TreeHoles).Single(e => e.Id == soil.Id).Data, soilOriginal)
            && Same(soilAssets, Snapshot(soil.Folder)), "copy preserves source entry and files");

        var rename = library.Edit(copied);
        rename.Data["name"] = "Renamed soil";
        rename.Eras["late"].Data["future_era"] = new JsonObject { ["preserved"] = 42 };
        var renamed = library.Save(rename, updateDefinitions: true);
        Check(renamed.Id == copied.Id && renamed.Folder == copied.Folder && renamed.IsCustom, "rename retains custom identity");
        Check(renamed.Data["era"]!["late"]!["future_era"]!["preserved"]!.GetValue<int>() == 42, "unknown era field edit saved");
        foreach (string era in new[] { "default", "old", "mid" })
            Check(JsonNode.DeepEquals(renamed.Data["era"]![era], copied.Data["era"]![era]), "edit preserves untouched era: " + era);

        // Replacing just one era must copy that era's dependencies while retaining
        // all other era paths and bytes, including names shared across era folders.
        var pit = library.Load(RoadContentKind.TreeHoles).Single(e => e.Id == "tree_hole_plain_6");
        var donor = library.Edit(pit);
        donor.SelectedEra = "old";
        var replace = library.Edit(renamed);
        replace.SelectedEra = "old";
        replace.ModelPath = donor.ModelPath;
        replace.MaterialPath = donor.MaterialPath;
        replace.Active.MaterialImported = true;
        replace.PreviewPath = donor.PreviewPath;
        var beforeImport = Snapshot(renamed.Folder);
        var imported = library.Save(replace, updateDefinitions: true);
        foreach (string era in new[] { "default", "mid", "late" })
        {
            Check(JsonNode.DeepEquals(imported.Data["era"]![era], renamed.Data["era"]![era]), "import preserves untouched era metadata: " + era);
            Check(Same(beforeImport.Where(p => p.Key.StartsWith(era + "/", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value),
                Snapshot(imported.Folder).Where(p => p.Key.StartsWith(era + "/", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value)), "import preserves untouched era files: " + era);
        }
        Check(File.ReadAllBytes(Path.Combine(imported.Folder, imported.Data["era"]!["old"]!["model"]!.GetValue<string>())).SequenceEqual(File.ReadAllBytes(donor.ModelPath)), "old-era model replaced");
        Check(library.Validate(library.Edit(imported)) == null, "imported dependencies reopen and validate");

        var blank = library.NewDraft(RoadContentKind.TreeHoles);
        blank.Data["name"] = "New soil hole";
        var template = library.Edit(soil);
        blank.ModelPath = template.ModelPath;
        blank.MaterialPath = template.MaterialPath;
        blank.PreviewPath = template.PreviewPath;
        blank.ActiveData["verticalOffset"] = -.02;
        blank.Eras["old"].UseMid=true;
        blank.Eras["late"].UseMid=true;
        var created = library.Save(blank);
        Check(created.IsCustom && created.Id == "tree_hole_new_soil_hole_10", "new hole numeric identity");
        foreach (string era in RoadContentDraft.EraNames)
        {
            var eraData = created.Data["era"]![era]!;
            Check(JsonNode.DeepEquals(eraData,created.Data["era"]!["mid"])&&eraData["verticalOffset"]!.GetValue<double>()==-.02,
                "selected Mid appearance supplies the hole model and offset for "+era);
            foreach (string role in new[] { "model", "material", "preview" })
                Check(File.Exists(Path.Combine(created.Folder,eraData[role]!.GetValue<string>())), "new hole owns "+role+" for "+era);
        }
        CheckNoBarrierData(created);
        Check(library.Validate(library.Edit(created)) == null, "new hole reopens with all era dependencies");

        var invalid = library.Edit(created);
        invalid.Eras["late"].Data["verticalOffset"] = 1001;
        var beforeInvalid = Snapshot(runtime);
        Check(library.Validate(invalid) != null, "out-of-range tree-hole offset rejected");
        Reject(() => library.Save(invalid), "invalid offset save");
        Check(Same(beforeInvalid, Snapshot(runtime)), "invalid save leaves catalogue and assets unchanged");

        var conflict = library.Edit(created);
        File.AppendAllText(catalogue, " ");
        var beforeConflict = Snapshot(runtime);
        Reject(() => library.Save(conflict), "external catalogue edit");
        Check(Same(beforeConflict, Snapshot(runtime)), "catalogue conflict performs no writes");
        var sourceConflict = library.CopyDraft(library.Load(RoadContentKind.TreeHoles).Single(e => e.Id == soil.Id));
        string notes = Path.Combine(soil.Folder, "old/authoring.notes");
        byte[] notesBefore = File.ReadAllBytes(notes);
        File.AppendAllText(notes, " External source edit.");
        beforeConflict = Snapshot(runtime);
        Reject(() => library.Save(sourceConflict), "external source asset edit");
        Check(Same(beforeConflict, Snapshot(runtime)), "source conflict performs no writes");
        File.WriteAllBytes(notes, notesBefore);

        // The UI contract is specifically source == Native, not !IsCustom:
        // author-labelled shipped content remains editable in place.
        var nativeLabel = library.Edit(library.Load(RoadContentKind.TreeHoles).Single(e => e.Id == soil.Id));
        nativeLabel.Data["source"] = "Native";
        var savedLabel = library.Save(nativeLabel);
        Check(JsonNode.DeepEquals(savedLabel.Data["source"], soil.Data["source"]), "editing cannot change the supplier of a shipped tree hole");
        var nativeFixture = Parse(catalogue);
        nativeFixture["tree_holes"]!.AsArray().OfType<JsonObject>().Single(row => CatalogueIdentity.Reference(row) == soil.Id)["source"] = "Native";
        File.WriteAllText(catalogue, nativeFixture.ToJsonString());
        var native = library.Load(RoadContentKind.TreeHoles).Single(e => e.Id == soil.Id);
        Check(LaneLightDialog.IsNative(native), "explicit Native source requests a copy");
        var nativeBefore = native.Data.DeepClone();
        var nativeCopy = library.CopyDraft(native);
        Check(nativeCopy.Existing == null && nativeCopy.CopySource?.Id == native.Id, "Native edit copy owns no existing destination");
        nativeCopy.Data["name"] = "Copied native soil";
        var nativeCopied = library.Save(nativeCopy);
        Check(nativeCopied.IsCustom && nativeCopied.Id != native.Id && nativeCopied.Folder != native.Folder, "Native copy saves as an independent custom entry");
        Check(JsonNode.DeepEquals(library.Load(RoadContentKind.TreeHoles).Single(e => e.Id == native.Id).Data, nativeBefore), "Native source catalogue entry retained after copy");

        Check(Parse(catalogue)["future_catalogue"]!["value"]!.GetValue<int>() == 17, "unknown catalogue metadata retained");
        Check(Same(definitionsBefore, Snapshot(Path.Combine(runtime, "config"))), "save(true) never propagates tree-hole assets into definitions");
        Check(entries.All(e => Same(assetBaselines[e.Id], Snapshot(e.Folder))), "all shipped assets preserved");
        Check(Same(fixtureBefore, Snapshot(source)), "input fixture unchanged");
        Console.WriteLine("PASS tree-hole content: three shipped groups/four eras, cancel without writes, independent complete copies, unknown metadata/assets, era import/new/save, protected sources, conflict rejection and no legacy definition propagation.");
    }

    private static void CheckNoBarrierData(RoadContentEntry entry, IReadOnlyDictionary<string, string>? originalAssets = null)
    {
        Check(entry.Data["model"] == null && entry.Data["material"] == null && entry.Data["preview_top"] == null && entry.Data["lamps"] == null, "no flat/barrier/lamp data on tree hole");
        var authoredTop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string era in RoadContentDraft.EraNames)
        {
            var data = entry.Data["era"]![era]!;
            Check(data["lamps"] == null, "no lamp data on tree-hole era");
            if (data["preview_top"] is JsonValue preview)
            {
                string path = Configuration.Within(entry.Folder, preview.GetValue<string>());
                Check(File.Exists(path), "authored tree-hole top preview retained");
                authoredTop.Add(path);
            }
        }
        foreach (string file in Directory.EnumerateFiles(entry.Folder, "*top*.png", SearchOption.AllDirectories))
        {
            if (authoredTop.Contains(file)) continue;
            // A historical Default preview remains in the folder after Default adopts Mid's path.
            string relative = Path.GetRelativePath(entry.Folder, file).Replace('\\', '/');
            Check(originalAssets != null && originalAssets.TryGetValue(relative, out string? hash)
                && hash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))),
                "unexpected unreferenced top preview: " + relative);
        }
    }

    private static void CopyFolder(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked fixtures are not supported.");
            string target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static Dictionary<string, string> Snapshot(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .ToDictionary(p => Path.GetRelativePath(folder, p).Replace('\\', '/'), p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))), StringComparer.OrdinalIgnoreCase);
    private static bool Same(Dictionary<string, string> left, Dictionary<string, string> right) => left.Count == right.Count && left.All(p => right.GetValueOrDefault(p.Key) == p.Value);
    private static JsonObject Parse(string path) => JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
    private static void Check(bool condition, string message) { if (!condition) throw new IOException("Tree-hole content test failed: " + message); }
    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (IOException) { return; }
        throw new IOException("Tree-hole content test expected rejection: " + message);
    }
}
