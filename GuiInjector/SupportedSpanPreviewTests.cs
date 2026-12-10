using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class SupportedSpanPreviewTests
{
    const string Mid = "mid";

    internal static void Run(string runtime)
    {
        string media = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(runtime))!, "media_soviet");
        using var files = new NativeAssetPreviewFiles(media);
        foreach (string family in new[] { "conveyors", "heating", "industrial_pipes" })
        {
            var catalogue = new AssemblyCatalogue(runtime, family);
            foreach (var row in catalogue.Entries)
            {
                using var draft = catalogue.Edit(row);
                string id = catalogue.Id(row);
                if ((string?)row["category"] == "underground")
                {
                    Check(draft.SupportedSpanScene(Mid) == null, id + " must keep its individual underground parts");
                    CheckIndividualParts(draft);
                    continue;
                }
                string[] eras = family == "conveyors" ? ["default", "old", Mid, "late"] : [Mid];
                foreach (string era in eras)
                {
                    var appearance = draft.Appearance(era);
                    // This is advisory catalogue metadata. The preview must use the active NMF.
                    appearance["model_dimensions"] = new JsonObject
                    {
                        ["primary"] = new JsonObject { ["length_m"] = 900 },
                        ["secondary"] = new JsonObject { ["length_m"] = 800 },
                        ["pillar"] = new JsonObject { ["height_m"] = 700 }
                    };
                    CheckAssembly(draft, era, files, id != "aboveground_big_pipe_3");
                }
                if (id == "bulk_conveyor_2")
                    CheckOffsetPillar(catalogue, row, files);
                if (id is "bulk_conveyor_2" or "aboveground_big_pipe_3")
                    CheckReplacement(draft, files);
            }
        }

        foreach (string family in new[] { "factory_connections", "fences", "plumbing" })
        {
            var catalogue = new AssemblyCatalogue(runtime, family);
            foreach (var row in catalogue.Entries)
            {
                using var draft = catalogue.Edit(row);
                Check(draft.SupportedSpanScene(Mid) == null, family + " acquired an elevated service span");
                if (family != "factory_connections") CheckIndividualParts(draft);
            }
        }
    }

    static void CheckIndividualParts(AssemblyDraft draft)
    {
        foreach (var part in draft.Parts(Mid))
        {
            var scene = draft.Scene(Mid, part);
            Check(part.ModelKey == null ? scene?.RoadSurface != null && scene.Models.Count == 0 :
                scene?.Models is [{ Id: "part" } model] && model.Model == draft.Resolve(part.Model!),
                draft.Catalogue.Family + " must keep the selected part's existing preview.");
        }
    }

    static void CheckAssembly(AssemblyDraft draft, string era, NativeAssetPreviewFiles files, bool hasShort)
    {
        string family = draft.Catalogue.Family;
        string context = family + "/" + draft.Catalogue.Id(draft.Data) + "/" + era;
        void Expect(bool value, string reason) => Check(value, context + ": " + reason);

        var scene = draft.SupportedSpanScene(era) ?? throw new InvalidDataException(context + " has no assembled preview");
        var models = scene.Models.ToDictionary(model => model.Id);
        var parts = draft.Parts(era).ToDictionary(part => part.ModelKey!);
        foreach (var part in parts.Values)
        {
            var selected = draft.Scene(era, part);
            Expect(selected != null && selected.Models.SequenceEqual(scene.Models),
                "selecting " + part.ModelKey + " changed the supported assembly");
        }
        var primary = models["span-primary"];
        var longBounds = NmfReader.Read(draft.Resolve(parts["primary"].Model!)).Bounds;
        var pillarBounds = NmfReader.Read(draft.Resolve(parts["pillar"].Model!)).Bounds;
        float start = primary.Position.Z + longBounds.Min.Z;
        float seam = primary.Position.Z + longBounds.Max.Z;
        float end = seam;
        if (hasShort)
        {
            var secondary = models["span-secondary"];
            var shortBounds = NmfReader.Read(draft.Resolve(parts["secondary"].Model!)).Bounds;
            end = secondary.Position.Z + shortBounds.Max.Z;
            Expect(Close(seam, secondary.Position.Z + shortBounds.Min.Z) &&
                Close(primary.Position.X, secondary.Position.X) && Close(primary.Position.Y, secondary.Position.Y),
                "mesh ends must meet along a single elevated run");
        }
        Expect(models.Count == (hasShort ? 5 : 3) && models.ContainsKey("span-secondary") == hasShort,
            "unexpected number of course pieces or pillars");
        bool aggregate = family == "conveyors" && (string?)draft.Data["category"] == "normal";
        float[] stations = hasShort ? [start, seam, end] : [start, end];
        if (aggregate)
        {
            stations[0] += .25f * Math.Min(pillarBounds.Extent.Z, seam - start);
            stations[^1] -= .25f * Math.Min(pillarBounds.Extent.Z, end - seam);
        }
        float pillarAnchorZ = pillarBounds.Min.Z > 0f || pillarBounds.Max.Z < 0f ? pillarBounds.Center.Z : 0f;
        for (int i = 0; i < stations.Length; i++)
        {
            var pillar = models["span-pillar-" + i];
            float scaleY = pillar.AxisScale?.Y ?? 1;
            Expect(Close(pillar.Position.Z + pillarAnchorZ, stations[i]) &&
                Close(pillar.Position.Y + pillarBounds.Min.Y * scaleY, CatalogueModelInfo.PreviewGroundElevation) &&
                Close(pillar.Position.Y, primary.Position.Y - (family == "conveyors" ? .5f : 0f)),
                "a pillar missed its station, ground, or native attachment datum");
            Expect((pillar.AxisScale != null) == aggregate,
                "vertical scaling must be restricted to the aggregate conveyor pillar");
        }

        var staged = files.Stage(scene).Models.ToDictionary(model => model.Id);
        foreach (var model in models.Values)
        {
            bool support = model.Id.StartsWith("span-pillar-", StringComparison.Ordinal);
            var part = parts[support ? "pillar" : model.Id["span-".Length..]];
            Expect(model.Model == draft.Resolve(part.Model!) && model.Material == draft.Resolve(part.Material),
                "incorrect model or MTL bound for " + model.Id);
            Expect(model.Scale == 1 && model.Rotation == default &&
                (model.AxisScale is not {} axis || axis.X == 1 && axis.Z == 1 && (support || axis.Y == 1)),
                "the scene changed an authored course cross-section or length");
            var native = staged[model.Id];
            Expect(native.Position == model.Position && native.AxisScale == model.AxisScale &&
                File.ReadAllBytes(native.Model).AsSpan().SequenceEqual(File.ReadAllBytes(model.Model)),
                "native staging changed the placement or source mesh for " + model.Id);
            var expectedBlocks = CatalogueMaterialBlocks.Read(model.MaterialText ?? File.ReadAllText(model.Material));
            var stagedBlocks = CatalogueMaterialBlocks.Read(File.ReadAllText(native.Material));
            Expect(expectedBlocks.Keys.SequenceEqual(stagedBlocks.Keys) && expectedBlocks.All(pair =>
                CatalogueMaterialBlocks.ReadColour(pair.Value, "DIFFUSE").SequenceEqual(
                    CatalogueMaterialBlocks.ReadColour(stagedBlocks[pair.Key], "DIFFUSE"))),
                "native staging lost the bound material or draft colour for " + model.Id);
        }
    }

    static void CheckOffsetPillar(AssemblyCatalogue catalogue, JsonObject row, NativeAssetPreviewFiles files)
    {
        using var draft = catalogue.Edit(row);
        var pillar = draft.Parts(Mid).Single(part => part.ModelKey == "pillar");
        string original = draft.Resolve(pillar.Model!);
        string shifted = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".nmf");
        try
        {
            File.WriteAllBytes(shifted, NmfReader.TranslateStatic(File.ReadAllBytes(original), new(0, 0, 12), original));
            draft.ImportModel(Mid, pillar, shifted);
            CheckAssembly(draft, Mid, files, hasShort: true);
        }
        finally { File.Delete(shifted); }
    }

    static void CheckReplacement(AssemblyDraft draft, NativeAssetPreviewFiles files)
    {
        var parts = draft.Parts(Mid);
        var secondary = parts.Single(part => part.ModelKey == "secondary");
        var primary = parts.Single(part => part.ModelKey == "primary");
        string original = draft.Resolve(secondary.Model!);
        byte[] source = File.ReadAllBytes(original);
        var previous = draft.SupportedSpanScene(Mid)!;
        draft.ImportModel(Mid, secondary, draft.Resolve(primary.Model!));
        var selection = draft.Selection(Mid, secondary)!;
        string submaterial = CatalogueMaterialBlocks.Read(selection.Material).First().Key;
        CatalogueMaterialTuning.Edit(selection.Appearance, selection.Role, submaterial)["diffuse"] =
            new JsonObject { ["strength"] = .375, ["tint"] = new JsonArray(1.0, .125, .25, 1.0) };
        var changed = draft.SupportedSpanScene(Mid)!;
        var edited = changed.Models.Single(model => model.Id == "span-secondary");
        Check(edited.Model != original && edited.MaterialText != selection.Material &&
            source.AsSpan().SequenceEqual(File.ReadAllBytes(original)) &&
            previous.Models.Single(model => model.Id == "span-pillar-1").Position.Z !=
            changed.Models.Single(model => model.Id == "span-pillar-1").Position.Z,
            "The draft replacement must reflow the specimen before Save and preserve the installed NMF.");
        if (draft.Catalogue.Family == "conveyors")
            Check(changed.Models.Single(model => model.Id == "span-primary").MaterialText ==
                previous.Models.Single(model => model.Id == "span-primary").MaterialText,
                "The per-role conveyor edit changed the primary material.");
        CheckAssembly(draft, Mid, files, hasShort: true);

        var required = parts.Single(part => part.ModelKey == "pillar");
        required.ModelOwner![required.ModelKey!] = "";
        Check(draft.SupportedSpanScene(Mid) == null &&
            draft.Scene(Mid, primary)?.Models is [{ Id: "part" }],
            "An unfinished draft must still preview an available part.");
        required.ModelOwner![required.ModelKey!] = "missing-assembly-pillar.nmf";
        Check(draft.SupportedSpanScene(Mid) == null &&
            draft.Scene(Mid, primary)?.Models is [{ Id: "part" }],
            "An absent pillar must still allow the available part to preview.");
    }

    static bool Close(float a, float b) => Math.Abs(a - b) < .001f;

    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidDataException(message);
    }
}
