using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// All writes, including nested catalogue saves, belong to a fresh private runtime.
// The supplied installation contributes read-only assets and catalogue rows only.
internal static class LanePropSelectorTests
{
    private static readonly Dictionary<string, byte[]> sourceHashes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions json = new() { WriteIndented = true };

    internal static void Run(string sourceRuntime, string output)
    {
        output = Path.GetFullPath(output);
        if (Path.Exists(output)) throw new IOException("Use a fresh lane-prop test output folder.");
        string runtime = Path.Combine(output, "fixture", "WorldOverhaul");
        sourceHashes.Clear();
        CreateFixture(Path.GetFullPath(sourceRuntime), runtime);
        var catalogue = new RoadCatalogue(runtime, "mid");
        DraftChecks(runtime, catalogue);
        FurnitureCatalogueChecks(runtime);
        LibraryChecks(runtime);
        LaneLightCopyTests.Run(Path.Combine(output, "light-copy-regression"), sourceRuntime);
        SelfTests.SuppressRemoteFeeds = SelfTests.SuppressSteamRefresh = true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        UiAudience.SetCurrentMode(LauncherMode.ContentCreator);
        Directory.CreateDirectory(Path.Combine(output, "captures"));
        var owner = new Window { Width = 1200, Height = 900 }; owner.Show(); Pump();
        try
        {
            DialogChecks(runtime, LanePropKind.Barrier, owner, output);
            DialogChecks(runtime, LanePropKind.Furniture, owner, output);
            RoadPreviewOverrideTests.Run();
        }
        finally
        {
            foreach (var window in owner.OwnedWindows.ToArray()) window.Close();
            owner.Close(); Pump();
        }
        foreach (var source in sourceHashes)
            Check(SHA256.HashData(File.ReadAllBytes(source.Key)).SequenceEqual(source.Value), "read-only source changed: " + source.Key);
        File.WriteAllText(Path.Combine(output, "passed.txt"),
            "Lane barrier and furniture draft, library, headless dialog and production preview-ordering checks passed.\n" +
            sourceHashes.Count + " source files verified unchanged.\n");
        Console.WriteLine("PASS lane props: isolated drafts, None, Apply/Cancel/Escape/close, placement/rotation/spacing, flat/era previews, nested editor handoff, copy/create/shared saves, source/catalogue conflicts and stale-preview ordering.");
    }

    private static void CreateFixture(string sourceRuntime, string runtime)
    {
        string sourceContent = Path.Combine(sourceRuntime, "vfx/infrastructure/content");
        string targetContent = Path.Combine(runtime, "vfx/infrastructure/content");
        CopyCatalogue("barriers"); CopyCatalogue("props");
        CopyCatalogue("surfaces", entries => [entries[0]!]);
        CopyCatalogue("markings", entries => entries.Where(n => n?["internal_name"]?.GetValue<string>() == "direction_arrow").ToArray());
        foreach (var group in new[] { ("overlays", "overlays"), ("lights", "lights"), ("poles", "tram_poles"), ("poles", "trolley_poles") })
            Write(Path.Combine(targetContent, group.Item1, group.Item2 + ".json"), new JsonObject { ["eraSupported"] = 0, [group.Item2] = new JsonArray() }.ToJsonString());
        Write(Path.Combine(runtime, "config/core/settings.ini"), "eraOn=1\nold=BEFORE_1945\nmid=1945_1999\nlate=FROM_2000\n");

        // Use actual authored furniture assets while exercising Native copy behavior.
        // This metadata change exists only in the private test catalogue.
        string propsPath = Path.Combine(targetContent, "props/props.json");
        var props = JsonNode.Parse(File.ReadAllText(propsPath))!.AsObject();
        props["props"]![0]!["source"] = "Native";
        File.WriteAllText(propsPath, props.ToJsonString(json));

        // Materials may refer explicitly to native media instead of local DDS files.
        foreach (string material in Directory.EnumerateFiles(targetContent, "*.mtl", SearchOption.AllDirectories))
            foreach (Match match in Regex.Matches(File.ReadAllText(material), @"(?m)^\s*\$(TEXTURE(?:_MTL)?(?:_NOMIP)?|TEXTURE_NOMIP_MTL)\s+\d+\s+([^\r\n]+)"))
                if (!match.Groups[1].Value.Contains("MTL", StringComparison.Ordinal))
                {
                    string relative = match.Groups[2].Value.Trim();
                    CopyFile(Configuration.Within(Path.Combine(Path.GetDirectoryName(sourceRuntime)!, "media_soviet"), relative),
                        Configuration.Within(Path.Combine(Path.GetDirectoryName(runtime)!, "media_soviet"), relative));
                }

        void CopyCatalogue(string group, Func<JsonArray, JsonNode?[]>? select = null)
        {
            string path = Path.Combine(sourceContent, group, group + ".json");
            byte[] bytes = ReadSource(path);
            var document = JsonNode.Parse(bytes)!.AsObject();
            var entries = document[group]!.AsArray();
            var chosen = (select?.Invoke(entries) ?? entries.ToArray()).Select(n => (JsonObject)n!.DeepClone()).ToArray();
            Check(chosen.Length > 0, "fixture source catalogue is empty: " + group);
            document[group] = new JsonArray(chosen.Select(n => (JsonNode)n).ToArray());
            Write(Path.Combine(targetContent, group, group + ".json"), document.ToJsonString(json));
            foreach (var entry in chosen)
            {
                string relative = entry["asset_directory"]!.GetValue<string>();
                string folder = Configuration.Within(Path.Combine(sourceContent, group), relative);
                foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    CopyFile(file, Configuration.Within(Path.Combine(targetContent, group, relative), Path.GetRelativePath(folder, file)));
            }
        }
    }

    private static RoadLayoutDraft Open(string runtime, RoadCatalogue catalogue, string? text = null)
    {
        string root = Path.Combine(runtime, "config/infrastructure");
        var library = new RoadContentLibrary(runtime);
        string barrier = library.Load(RoadContentKind.Barriers).First(e => LaneLightDialog.IsNative(e)).Id;
        string furniture = library.Load(RoadContentKind.Props).First(e => LaneLightDialog.IsNative(e)).Id;
        string lane(string content) => "$LANE_SPECIAL_DIVIDER\n# keep lane comment\n$WIDTH 3\n$SURFACE " + catalogue.Surfaces.First(surface => surface.Phases.Count > 0).Id +
            "\n$DIRECTION NONE\n$SUPPORTS NONE\n$CROSSING NONE\n$FUTURE_LANE keep\n" + content + "$LANE_ADD\n";
        if (text == null) {
            text = "$INTERNAL_NAME lane_prop_fixture\n$NAME_STR \"Lane prop fixture\"\n$FUTURE_TOP keep\n$ROAD_LAYOUT_START\n" +
                lane(Mesh("BARRIER_MODEL", barrier, "RIGHT", ".35", "17.25", "12", "target_barrier") +
                     Mesh("PROP_MODEL", furniture, "LEFT", ".45", "21.5", "35", "target_furniture") +
                     "$TREE\n$TREE_TYPE preserve_tree\n$FUTURE_TREE keep\n$TREE_ADD\n") +
                lane(Mesh("BARRIER_MODEL", barrier, "RIGHT", ".7", "19", "20", "other_barrier") +
                     Mesh("PROP_MODEL", furniture, "LEFT", ".8", "23", "40", "other_furniture")) +
                "$ROAD_LAYOUT_END\n$MESH\n$MODEL unrelated.nmf\n$MATERIAL unrelated.mtl\n$DISTANCE 33\n$FUTURE_GLOBAL keep\n$MESH_ADD\n" +
                "$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$COST_RESOURCE steel 100 # manual base\n" +
                "$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$COST_RESOURCE steel 23 # repeated phase\n";
        }
        var source = new InfrastructureDefinition(Path.Combine(root, "roads/custom/lane_prop_fixture/road.ini"), "Fixture", "", "", false, text);
        var draft = new DefinitionDraft(root, "roads", source);
        var result = new RoadLayoutDraft(draft, catalogue); draft.Layout = result; return result;
    }

    private static string Mesh(string token, string id, string position, string offset, string distance, string rotation, string tag) =>
        "$MESH\n$" + token + " " + id + "\n$POSITION " + position + " # anchor\n$OFFSET " + offset +
        " # offset\n$DISTANCE " + distance + " # spacing\n$ROTATION " + rotation + " # facing\n$FUTURE_MESH " + tag + "\n$MESH_ADD\n";

    private static void DraftChecks(string runtime, RoadCatalogue catalogue)
    {
        foreach (var kind in new[] { LanePropKind.Barrier, LanePropKind.Furniture })
        {
            var layout = Open(runtime, catalogue); var lane = layout.Lanes[0]; string original = layout.Draft.Text;
            var existing = layout.ReadLaneProp(lane, kind) ?? throw new IOException("Fixture placement missing.");
            var otherKind = kind == LanePropKind.Barrier ? LanePropKind.Furniture : LanePropKind.Barrier;
            string other = layout.ReadLaneProp(lane, otherKind)!.State();
            string secondLane = Regex.Matches(original, @"(?ms)^\$LANE_SPECIAL_DIVIDER\n.*?^\$LANE_ADD\n")[1].Value;
            layout.Draft.LayoutAssets["pending.dds"] = [1, 7, 9];
            Check(layout.PreviewLaneProp(lane, kind, existing.Copy()) == original, "unchanged placement is byte-preserving: " + kind);
            var candidate = layout.CreateLaneProp(lane, kind, existing.CatalogueId, existing);
            candidate.Position = "RIGHT"; candidate.Offset = .75; candidate.Spacing = 15.5; candidate.Rotation = 123;
            string preview = layout.PreviewLaneProp(lane, kind, candidate);
            Check(layout.Draft.Text == original && layout.Draft.LayoutAssets["pending.dds"].SequenceEqual(new byte[] { 1, 7, 9 }), "preview changed draft or pending assets: " + kind);
            Check(preview.Contains(secondLane) && preview.Contains("$FUTURE_GLOBAL keep") && preview.Contains("$FUTURE_TREE keep"), "unrelated blocks changed: " + kind);
            Check(preview.Contains("$OFFSET 0.75 # offset") && preview.Contains("$DISTANCE 15.5 # spacing") && preview.Contains("$ROTATION 123 # facing"), "placement comments or values lost: " + kind);
            Check(!preview.Contains("$COST_RESOURCE steel 100", StringComparison.Ordinal) &&
                !preview.Contains("$COST_RESOURCE steel 23", StringComparison.Ordinal) &&
                preview.Contains("# manual base", StringComparison.Ordinal) && preview.Contains("# repeated phase", StringComparison.Ordinal),
                "The preview must replace authored amounts with catalogue prices and retain their notes: " + kind);
            layout.ReplaceLaneProp(lane, kind, candidate); Check(layout.Draft.Text == preview, "commit differs from preview: " + kind);
            layout.Apply(); Check(layout.Draft.Text == preview, "ordinary Apply rewrote surgical commit: " + kind);
            var reopened = Open(runtime, catalogue, preview); var placed = reopened.ReadLaneProp(reopened.Lanes[0], kind)!;
            Check(placed.Position == "RIGHT" && Near(placed.Offset, .75) && placed.Spacing == 15.5 && Near(placed.Rotation, 123), "placement failed roundtrip: " + kind);
            Check(reopened.ReadLaneProp(reopened.Lanes[0], otherKind)!.State() == other, "other placement type changed: " + kind);
            if (kind == LanePropKind.Barrier)
            {
                // Force the normal layout serializer after the surgical picker edit.
                reopened.Lanes[0].Width += .5; reopened.Apply();
                var widened = Open(runtime, catalogue, reopened.Draft.Text);
                var afterWidth = widened.ReadLaneProp(widened.Lanes[0], kind)!;
                Check(afterWidth.State() == placed.State() && CountToken(widened.Draft.Text, "BARRIER_MODEL") == 2,
                    "width edit duplicated or resurrected the committed barrier");
                widened.ReplaceLaneProp(widened.Lanes[0], kind, null); widened.Lanes[0].Width += .5; widened.Apply();
                var removed = Open(runtime, catalogue, widened.Draft.Text);
                Check(removed.ReadLaneProp(removed.Lanes[0], kind) == null && CountToken(removed.Draft.Text, "BARRIER_MODEL") == 1,
                    "width edit resurrected a removed barrier");
            }
            layout.ReplaceLaneProp(lane, kind, null);
            Check(layout.ReadLaneProp(lane, kind) == null && layout.ReadLaneProp(lane, otherKind) != null && layout.Draft.Text.Contains(secondLane), "None removed other placements: " + kind);
            string empty = layout.Draft.Text; layout.ReplaceLaneProp(lane, kind, null); layout.Apply();
            Check(layout.Draft.Text == empty, "None repeated Apply is not stable: " + kind);
            var invalid = candidate.Copy(); invalid.Spacing = 0; Reject(() => layout.PreviewLaneProp(lane, kind, invalid), "zero spacing: " + kind);
            invalid = candidate.Copy(); invalid.Rotation = double.NaN; Reject(() => layout.PreviewLaneProp(lane, kind, invalid), "nonfinite rotation: " + kind);
            Reject(() => layout.ReplaceLaneProp(new RoadLane(), kind, candidate), "foreign lane: " + kind);
            string token = kind == LanePropKind.Barrier ? "BARRIER_MODEL" : "PROP_MODEL";
            string duplicate = Mesh(token, existing.CatalogueId, "CENTER", "0", "12", "0", "duplicate");
            var ambiguous = Open(runtime, catalogue, original.Insert(original.IndexOf("$LANE_ADD", StringComparison.Ordinal), duplicate));
            Reject(() => ambiguous.ReadLaneProp(ambiguous.Lanes[0], kind), "ambiguous multiple placements: " + kind);
        }
        var restricted = Open(runtime, catalogue); var restrictedLane = restricted.Lanes[0];
        string propId = restricted.ReadLaneProp(restrictedLane, LanePropKind.Furniture)!.CatalogueId;
        restrictedLane.Vehicles = true;
        Reject(() => restricted.CreateLaneProp(restrictedLane, LanePropKind.Furniture, propId), "furniture on vehicle lane");
        restrictedLane.Vehicles = false; restrictedLane.Width = .9;
        Reject(() => restricted.CreateLaneProp(restrictedLane, LanePropKind.Furniture, propId), "furniture on narrow lane");
        LegacyBarrierChecks(runtime, catalogue);
        DividerTransitionChecks(runtime, catalogue);
        Console.WriteLine("PASS lane prop draft isolation, comments/extensions, roundtrip, None, repeated Apply and eligibility.");
    }

    private static void DividerTransitionChecks(string runtime, RoadCatalogue catalogue)
    {
        foreach (bool vehicles in new[] { true, false })
        {
            var layout = Open(runtime, catalogue); var lane = layout.Lanes[0];
            string furniture = layout.ReadLaneProp(lane, LanePropKind.Furniture)!.State();
            string neighbour = layout.ReadLaneProp(layout.Lanes[1], LanePropKind.Barrier)!.State();
            if (vehicles) layout.SetVehicles(lane, true); else layout.SetPedestrians(lane, true);
            layout.Apply();
            var reopened = Open(runtime, catalogue, layout.Draft.Text);
            Check(reopened.ReadLaneProp(reopened.Lanes[0], LanePropKind.Barrier) == null && CountToken(reopened.Draft.Text, "BARRIER_MODEL") == 1,
                "leaving divider mode retained its barrier: " + (vehicles ? "vehicles" : "pedestrians"));
            Check(reopened.ReadLaneProp(reopened.Lanes[1], LanePropKind.Barrier)!.State() == neighbour &&
                reopened.ReadLaneProp(reopened.Lanes[0], LanePropKind.Furniture)!.State() == furniture &&
                reopened.Draft.Text.Contains("$FUTURE_MESH target_furniture") && reopened.Draft.Text.Contains("$FUTURE_MESH other_barrier"),
                "divider transition removed neighbour content or lost furniture extensions");
            if (vehicles) reopened.SetVehicles(reopened.Lanes[0], false); else reopened.SetPedestrians(reopened.Lanes[0], false);
            reopened.Apply();
            var dividerAgain = Open(runtime, catalogue, reopened.Draft.Text);
            Check(dividerAgain.ReadLaneProp(dividerAgain.Lanes[0], LanePropKind.Barrier) == null && CountToken(dividerAgain.Draft.Text, "BARRIER_MODEL") == 1,
                "returning to divider mode resurrected the removed barrier");
        }
    }

    private static int CountToken(string text, string token) => Regex.Matches(text, @"(?m)^[ \t]*\$" + token + @"\b").Count;

    private static void LegacyBarrierChecks(string runtime, RoadCatalogue catalogue)
    {
        var basis = Open(runtime, catalogue);
        string id = basis.ReadLaneProp(basis.Lanes[0], LanePropKind.Barrier)!.CatalogueId;
        string road = Regex.Replace(basis.Draft.Text, @"(?ms)^\$MESH\n.*?^\$MESH_ADD\n", m => m.Value.Contains("$FUTURE_MESH target_barrier") ? "" : m.Value);
        string legacy = "$MESH\n$BARRIER_MODEL " + id + "\n$POSITION CENTER\n$OFFSET " + RoadText.Number(basis.LaneCenter(basis.Lanes[0])) +
            "\n$DISTANCE 17.25\n$ROTATION 0\n$MESH_ADD\n";
        road += legacy;
        var layout = Open(runtime, catalogue, road); var lane = layout.Lanes[0];
        var selected = layout.ReadLaneProp(lane, LanePropKind.Barrier) ?? throw new IOException("Legacy barrier owner was not resolved.");
        Check(selected.CatalogueId == id && selected.Position == "CENTER" && Near(selected.Offset, 0), "legacy road centre was not translated into lane coordinates");
        Check(layout.PreviewLaneProp(lane, LanePropKind.Barrier, selected.Copy()) == road, "unchanged legacy barrier rewrote the definition");
        string neighbour = Regex.Matches(road, @"(?ms)^\$LANE_SPECIAL_DIVIDER\n.*?^\$LANE_ADD\n")[1].Value;
        var changed = selected.Copy(); changed.Offset = .2; changed.Rotation = 45;
        layout.ReplaceLaneProp(lane, LanePropKind.Barrier, changed);
        string local = Regex.Matches(layout.Draft.Text, @"(?ms)^\$LANE_SPECIAL_DIVIDER\n.*?^\$LANE_ADD\n")[0].Value;
        Check(local.Contains("$BARRIER_MODEL " + id) && local.Contains("$OFFSET 0.2") && local.Contains("$ROTATION 45") &&
            !layout.Draft.Text.Contains(legacy) && layout.Draft.Text.Contains(neighbour) && CountToken(layout.Draft.Text, "BARRIER_MODEL") == 2,
            "legacy barrier conversion changed another owner or retained a duplicate global placement");
        lane.Width += .5; layout.Apply();
        var reopened = Open(runtime, catalogue, layout.Draft.Text);
        var placed = reopened.ReadLaneProp(reopened.Lanes[0], LanePropKind.Barrier)!;
        Check(placed.Position == "CENTER" && Near(placed.Offset, .2) && Near(placed.Rotation, 45) && CountToken(reopened.Draft.Text, "BARRIER_MODEL") == 2,
            "legacy barrier conversion failed after ordinary width serialization");
    }

    private static void FurnitureCatalogueChecks(string runtime)
    {
        var library = new RoadContentLibrary(runtime);
        var entries = library.Load(RoadContentKind.Props).ToArray();
        Check(entries.Length == 5 && entries.Count(e => e.Data["seasonal"]?.GetValue<bool>() == true) == 2,
            "expected the five authored furniture entries including both planters");
        foreach (var original in entries)
        {
            var originalFiles = Snapshot(original.Folder);
            foreach (string era in RoadContentDraft.EraNames) CheckTopPreview(original, era, requireMarker: true);

            var edit = library.Edit(original);
            Check(edit.Eras.Count == 4, "furniture editor did not open all eras: " + original.Name);
            foreach (string era in RoadContentDraft.EraNames)
            {
                edit.SelectedEra = era;
                var authored = original.Data["era"]![era]!;
                string expectedMaterial = authored["material"]?.GetValue<string>() ?? authored["material_variants"]!["grow"]!.GetValue<string>();
                Check(edit.MaterialPath == Configuration.Within(original.Folder, expectedMaterial), "editor did not resolve the authored Grow/default material: " + original.Name + "/" + era);
            }
            edit.Data["selector_test_metadata"] = "shared edit retains all authored asset bytes";
            var edited = library.Save(edit);
            Check(edited.Id == original.Id && Same(originalFiles, Snapshot(original.Folder)), "metadata edit altered furniture assets or identity: " + original.Name);
            CheckFurnitureMetadata(original, edited);

            var copy = library.CopyDraft(edited); copy.Data["name"] = original.Name + " catalogue copy";
            var saved = library.Save(copy);
            Check(saved.Id != original.Id && saved.Folder != original.Folder && Same(originalFiles, Snapshot(saved.Folder)),
                "furniture copy changed or omitted authored files: " + original.Name);
            CheckFurnitureMetadata(original, saved);
            foreach (string era in RoadContentDraft.EraNames)
            {
                string relative = original.Data["era"]![era]!["preview_top"]!.GetValue<string>();
                Check(SHA256.HashData(File.ReadAllBytes(Configuration.Within(original.Folder, relative))).SequenceEqual(
                    SHA256.HashData(File.ReadAllBytes(Configuration.Within(saved.Folder, relative)))), "copy changed full top-preview bytes: " + original.Name + "/" + era);
                CheckTopPreview(saved, era, requireMarker: true);
            }
            if (original.Data["seasonal"]?.GetValue<bool>() == true)
            {
                // Exercise editing the selected Grow appearance while retaining the
                // other seasonal materials and every authored texture in every era.
                var materialEdit = library.Edit(saved);
                foreach (string era in RoadContentDraft.EraNames)
                {
                    materialEdit.SelectedEra = era;
                    string authoredMaterial = materialEdit.MaterialPath;
                    string staging = Path.Combine(runtime, "cache/lane-prop-test-materials", saved.Id, era);
                    Directory.CreateDirectory(staging);
                    foreach (string texture in Directory.EnumerateFiles(Path.GetDirectoryName(authoredMaterial)!, "*.dds"))
                        File.Copy(texture, Path.Combine(staging, Path.GetFileName(texture)), true);
                    string imported = Path.Combine(staging, Path.GetFileName(authoredMaterial));
                    File.WriteAllText(imported, File.ReadAllText(authoredMaterial) + "\n# Edited Grow appearance: " + era + "\n");
                    materialEdit.MaterialPath = imported; materialEdit.Active.MaterialImported = true;
                }
                materialEdit.SelectedEra = "default";
                var materialSaved = library.Save(materialEdit);
                CheckFurnitureMetadata(saved, materialSaved, allowEditedGrowTarget: true);
                foreach (string era in RoadContentDraft.EraNames)
                {
                    var variants = original.Data["era"]![era]!["material_variants"]!.AsObject();
                    foreach (string season in new[] { "harvest", "winter" })
                    {
                        string relative = variants[season]!.GetValue<string>();
                        Check(originalFiles[relative].SequenceEqual(SHA256.HashData(File.ReadAllBytes(Configuration.Within(materialSaved.Folder, relative)))),
                            "Grow edit changed unselected material: " + original.Name + "/" + era + "/" + season);
                    }
                    foreach (var texture in original.Data["era"]![era]!["textures"]!.AsArray())
                    {
                        string relative = texture!.GetValue<string>();
                        Check(originalFiles[relative].SequenceEqual(SHA256.HashData(File.ReadAllBytes(Configuration.Within(materialSaved.Folder, relative)))),
                            "Grow edit changed an authored texture: " + original.Name + "/" + relative);
                    }
                    string grow = materialSaved.Data["era"]![era]!["material_variants"]!["grow"]!.GetValue<string>();
                    Check(File.ReadAllText(Configuration.Within(materialSaved.Folder, grow)).Contains("# Edited Grow appearance: " + era),
                        "edited Grow material was not saved: " + original.Name + "/" + era);
                    string originalGrow = variants["grow"]!.GetValue<string>();
                    if (grow != originalGrow)
                        Check(originalFiles[originalGrow].SequenceEqual(SHA256.HashData(File.ReadAllBytes(Configuration.Within(materialSaved.Folder, originalGrow)))),
                            "independent era edit overwrote the original shared Grow material: " + original.Name + "/" + era);
                }
                Check(Same(originalFiles, Snapshot(original.Folder)), "editing a seasonal copy touched its source: " + original.Name);
            }
        }
        Console.WriteLine("PASS all five furniture entries: shared edits, independent copies, all four eras, exact top-preview bytes and both planters' seasonal material preservation.");
    }

    private static void CheckFurnitureMetadata(RoadContentEntry source, RoadContentEntry saved, bool allowEditedGrowTarget = false)
    {
        foreach (string era in RoadContentDraft.EraNames)
        {
            var before = source.Data["era"]![era]!.AsObject(); var after = saved.Data["era"]![era]!.AsObject();
            if (allowEditedGrowTarget && before["material_variants"] is JsonObject beforeVariants && after["material_variants"] is JsonObject afterVariants)
            {
                var retainedBefore = (JsonObject)beforeVariants.DeepClone(); var retainedAfter = (JsonObject)afterVariants.DeepClone();
                retainedBefore.Remove("grow"); retainedAfter.Remove("grow");
                Check(JsonNode.DeepEquals(retainedBefore, retainedAfter), "unselected material variant paths changed: " + source.Name + "/" + era);
            }
            else Check(JsonNode.DeepEquals(before["material_variants"], after["material_variants"]), "material variants changed: " + source.Name + "/" + era);
            if (before["material_variants"] != null) Check(after["material"] == null, "seasonal furniture acquired a synthetic material: " + source.Name + "/" + era);
            Check(before["preview_top"]?.GetValue<string>() == after["preview_top"]?.GetValue<string>(), "top-preview asset path changed: " + source.Name + "/" + era);
        }
    }

    private static void CheckTopPreview(RoadContentEntry entry, string era, bool requireMarker)
    {
        string path = Configuration.Within(entry.Folder, entry.Data["era"]![era]!["preview_top"]!.GetValue<string>());
        using var decoded = LaneTopPreview.Load(path) ?? throw new IOException("Cannot decode authored top preview: " + path);
        using var codec = SKCodec.Create(new SKMemoryStream(File.ReadAllBytes(path)));
        Check(codec != null && decoded.Bitmap.Width == codec.Info.Width && decoded.Bitmap.Height == codec.Info.Height,
            "top-preview decoder cropped the authored image extent: " + entry.Name + "/" + era);
        using var straight = new SKBitmap(new SKImageInfo(codec!.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        Check(codec.GetPixels(straight.Info, straight.GetPixels()) == SKCodecResult.Success && straight.GetPixelSpan().SequenceEqual(decoded.Bitmap.GetPixelSpan()),
            "top-preview decoder changed original straight RGBA pixels: " + entry.Name + "/" + era);
        var points = new List<(int X, int Y)>();
        for (int y = 0; y < straight.Height; y++) for (int x = 0; x < straight.Width; x++)
        {
            var pixel = straight.GetPixel(x, y);
            if (pixel.Red == 0 && pixel.Green == 160 && pixel.Blue == 255 && pixel.Alpha == 254) points.Add((x, y));
        }
        Check(!requireMarker || points.Count > 0, "authored RGBA(0,160,255,254) anchor missing: " + entry.Name + "/" + era);
        if (points.Count > 0)
        {
            double x = (points.Min(p => p.X) + points.Max(p => p.X) + 1) / 2d;
            double y = (points.Min(p => p.Y) + points.Max(p => p.Y) + 1) / 2d;
            Check(decoded.Base is { } anchor && Near(anchor.X, x) && Near(anchor.Y, y), "top-preview base differs from the original blue anchor: " + entry.Name + "/" + era);
        }
    }

    private static void LibraryChecks(string runtime)
    {
        var library = new RoadContentLibrary(runtime);
        foreach (var kind in new[] { RoadContentKind.Barriers, RoadContentKind.Props })
        {
            var native = library.Load(kind).First(LaneLightDialog.IsNative);
            string cataloguePath = Path.Combine(runtime, "vfx/infrastructure/content", kind == RoadContentKind.Barriers ? "barriers/barriers.json" : "props/props.json");
            byte[] catalogueBytes = File.ReadAllBytes(cataloguePath); var before = Snapshot(native.Folder);
            var cancelled = library.CopyDraft(native);
            Check(cancelled.Existing == null && cancelled.Data["id"] == null && cancelled.Data["internal_name"] == null, "copy allocated identity early");
            Check(File.ReadAllBytes(cataloguePath).SequenceEqual(catalogueBytes) && Same(before, Snapshot(native.Folder)), "copy draft published writes");
            var copy = library.CopyDraft(native); copy.Data["name"] = "Test independent " + kind;
            var saved = library.Save(copy);
            Check(saved.Id != native.Id && saved.Folder != native.Folder && saved.Kind == kind && Same(before, Snapshot(native.Folder)), "copy changed source ownership");
            foreach (var file in before) Check(File.Exists(Path.Combine(saved.Folder, file.Key)), "copy lost owned asset: " + file.Key);
            var edit = library.Edit(saved); edit.Data["name"] = "Renamed " + kind; var renamed = library.Save(edit);
            Check(renamed.Id == saved.Id && renamed.Folder == saved.Folder, "shared edit changed identity");
            var fresh = library.NewDraft(kind, kind == RoadContentKind.Props ? "other" : "barrier");
            fresh.Data["name"] = "Created " + kind;
            var template = library.Edit(library.Load(kind).Single(e => e.Id == native.Id));
            foreach (string era in fresh.Eras.Count == 0 ? new[] { "default" } : RoadContentDraft.EraNames)
            {
                fresh.SelectedEra = template.SelectedEra = era;
                fresh.ModelPath = template.ModelPath; fresh.MaterialPath = template.MaterialPath;
                fresh.PreviewPath = template.PreviewPath; fresh.Active.PreviewTopPath = template.Active.PreviewTopPath;
            }
            fresh.SelectedEra = "default";
            var created = library.Save(fresh);
            Check(created.Id != saved.Id && created.Id != native.Id && created.Kind == kind && library.Load(kind).Any(e => e.Id == created.Id), "new draft did not save into its own catalogue");
            var stale = library.CopyDraft(library.Load(kind).Single(e => e.Id == native.Id));
            string extra = Path.Combine(native.Folder, "external-test.note"); File.WriteAllText(extra, "external change");
            byte[] conflictCatalogue = File.ReadAllBytes(cataloguePath);
            Reject(() => library.Save(stale), "external source change");
            Check(File.ReadAllBytes(cataloguePath).SequenceEqual(conflictCatalogue), "source conflict published catalogue");
            File.Delete(extra);
            stale = library.CopyDraft(library.Load(kind).Single(e => e.Id == native.Id));
            File.AppendAllText(cataloguePath, " "); Reject(() => library.Save(stale), "external catalogue change");
            File.WriteAllBytes(cataloguePath, conflictCatalogue);
        }
        Console.WriteLine("PASS lane prop catalogue copy/save identity and external-change protection.");
    }

    private static void DialogChecks(string runtime, LanePropKind kind, Window owner, string output)
    {
        var library = new RoadContentLibrary(runtime);
        var contentKind = kind == LanePropKind.Barrier ? RoadContentKind.Barriers : RoadContentKind.Props;
        string prefix = kind == LanePropKind.Barrier ? "LaneBarrier" : "LaneFurniture";
        var catalogue = new RoadCatalogue(runtime, "mid"); var layout = Open(runtime, catalogue); var lane = layout.Lanes[0];
        string baseline = layout.Draft.Text; var requests = new List<string?>(); int savedEvents = 0;
        (LanePropDialog Dialog, Task<LanePropDialogResult?> Result) OpenDialog()
        {
            var dialog = new LanePropDialog(layout, lane, runtime, kind, requests.Add, () => savedEvents++);
            var result = dialog.ShowDialog<LanePropDialogResult?>(owner); Pump(); return (dialog, result);
        }
        LanePropPlacement PreviewPlacement()
        {
            var temporary = Open(runtime, catalogue, requests.Last() ?? throw new IOException("No temporary preview request."));
            return temporary.ReadLaneProp(temporary.Lanes[0], kind) ?? throw new IOException("No temporary placement.");
        }
        var first = OpenDialog();
        Check(requests.Count == 0 && layout.Draft.Text == baseline, "opening changed draft or preview: " + kind);
        var buttons = Find<WrapPanel>(first.Dialog, prefix + "Choices").Children;
        Check(buttons[0].Name == prefix + "Choice_none" && buttons[^1].Name == "Create" + prefix + "Content", "None/Create order: " + kind);
        if (kind == LanePropKind.Barrier) Check(buttons.Select(c => c.Bounds.Y).Distinct().Count() > 1, "barrier model buttons do not wrap");
        var images = first.Dialog.GetVisualDescendants().OfType<Image>().Where(i => i.Name?.StartsWith(prefix + "Preview_") == true && i.Source != null).ToArray();
        Check(images.Length == (kind == LanePropKind.Barrier ? 1 : 3), "flat/era authored preview count: " + kind);
        Check(kind != LanePropKind.Barrier || !first.Dialog.GetVisualDescendants().OfType<Control>().Any(c => c.Name?.StartsWith(prefix + "YearBadge_") == true), "flat entry received invented eras");
        if (kind == LanePropKind.Furniture) Check(first.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Mid · 1945–1999"), "furniture badges do not read fixture settings");
        var strip = Find<LanePropPlacementStrip>(first.Dialog, prefix + "Strip");
        Check(strip.HasTopPreview, "authored top preview is missing: " + kind);
        Check(Near(strip.Height, RoadLayoutRenderer.LanePlacementHeight(layout, lane, 20) + 2), "placement strip does not use 20 DIP per metre: " + kind);
        double across = strip.MarkerAcross; Click(Find<Button>(first.Dialog, prefix + "MoveDown"));
        Check(Near(strip.MarkerAcross, across + .1), "nudge follows lane relative orientation: " + kind);
        Find<NumericUpDown>(first.Dialog, prefix + "Spacing").Value = 16.5m;
        Find<NumericUpDown>(first.Dialog, prefix + "Rotation").Value = 87.5m; Pump();
        var preview = PreviewPlacement(); Check(preview.Spacing == 16.5 && Near(preview.Rotation, 87.5) && layout.Draft.Text == baseline, "local numeric preview: " + kind);
        Render(first.Dialog, Path.Combine(output, "captures", kind == LanePropKind.Barrier ? "lane-barriers-flat.png" : "lane-furniture-eras.png"));
        Click(Find<Button>(first.Dialog, "Apply" + prefix));
        Check(first.Result.Result?.Placement is { } result && result.Spacing == 16.5 && Near(result.Rotation, 87.5), "Apply result incomplete: " + kind);
        Check(layout.Draft.Text == baseline && requests.Last() == null, "Apply changed draft before caller commit: " + kind);

        var none = OpenDialog(); Click(Find<Button>(none.Dialog, prefix + "Choice_none"));
        Check(!Find<Button>(none.Dialog, "Edit" + prefix).IsEnabled && !Find<Grid>(none.Dialog, prefix + "Placement").IsEnabled, "None controls remain enabled: " + kind);
        Click(Find<Button>(none.Dialog, "Apply" + prefix)); Check(none.Result.Result is { Placement: null }, "None is indistinguishable from Cancel: " + kind);
        foreach (string action in new[] { "cancel", "escape", "close" })
        {
            var cancel = OpenDialog(); Click(Find<Button>(cancel.Dialog, prefix + "MoveDown"));
            if (action == "cancel") Click(Find<Button>(cancel.Dialog, "Cancel" + prefix));
            else if (action == "escape") cancel.Dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            else cancel.Dialog.Close();
            Pump(); Check(cancel.Result.Result == null && requests.Last() == null && layout.Draft.Text == baseline, action + " did not discard lane draft: " + kind);
        }
        var invalid = OpenDialog(); Find<NumericUpDown>(invalid.Dialog, prefix + "Rotation").Text = "bad"; Pump();
        Check(!Find<Button>(invalid.Dialog, "Apply" + prefix).IsEnabled, "invalid raw rotation accepted"); invalid.Dialog.Close(); Pump();
        var external = OpenDialog();
        string externallyChanged = baseline + "# road changed outside this picker\n";
        layout.Draft.Text = externallyChanged;
        Click(Find<Button>(external.Dialog, prefix + "MoveDown"));
        Check(!Find<Button>(external.Dialog, "Apply" + prefix).IsEnabled && Find<TextBlock>(external.Dialog, prefix + "Error").IsVisible,
            "external road draft change did not disable Apply: " + kind);
        Click(Find<Button>(external.Dialog, "Apply" + prefix));
        Check(external.Dialog.IsVisible && layout.Draft.Text == externallyChanged, "external road draft was overwritten by stale Apply: " + kind);
        Click(Find<Button>(external.Dialog, "Cancel" + prefix));
        Check(external.Result.Result == null && requests.Last() == null && layout.Draft.Text == externallyChanged,
            "Cancel discarded an external road draft change: " + kind);
        layout.Draft.Text = baseline;

        int count = library.Load(contentKind).Count;
        var create = OpenDialog(); Click(Find<Button>(create.Dialog, "Create" + prefix + "Content"));
        var templates = create.Dialog.OwnedWindows.Single(w => w.Name == "NewContentDialog");
        var tiles = templates.GetVisualDescendants().OfType<Button>().Where(b => b.Name?.StartsWith("NewContentTemplate_") == true).ToArray();
        Check(tiles.Length == count, "Create new omitted a catalogue item: " + kind);
        foreach (var entry in library.Load(contentKind).Where(e => File.Exists(CatalogueItemDialogs.TopPreviewPath(e.Folder, e.Data)))) {
            var tile = tiles.Single(b => Equals(b.Tag, entry.Id));
            Check(tile.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null), "Authored top preview missing in Create new: " + entry.Name);
        }
        Click(Find<Button>(templates, "NewContentBlank"));
        var newEditor = create.Dialog.OwnedWindows.OfType<RoadContentEditorDialog>().Single();
        CatalogueTabTests.Details(newEditor);
        Check(!newEditor.RequiresSharedSaveConfirmation && Find<TextBox>(newEditor, "ContentName").Text == "", "Create new did not hand off an empty independent draft");
        CloseEditor(newEditor); Wait(() => Find<Button>(create.Dialog, "Apply" + prefix).IsEnabled); create.Dialog.Close(); Pump();
        Check(library.Load(contentKind).Count == count, "cancelled Create published an entry");

        var copy = OpenDialog(); Click(Find<Button>(copy.Dialog, "Edit" + prefix));
        Click(Find<Button>(copy.Dialog.OwnedWindows.Single(w => w.Name == "CatalogueEditChoice"), "CopyCatalogueItem"));
        var nested = copy.Dialog.OwnedWindows.OfType<RoadContentEditorDialog>().Single();
        CatalogueTabTests.Details(nested);
        Check(!nested.RequiresSharedSaveConfirmation && Find<TextBox>(nested, "ContentName").Text?.EndsWith(" - Copy") == true, "Native edit is not a copy draft");
        CloseEditor(nested); Wait(() => Find<Button>(copy.Dialog, "Apply" + prefix).IsEnabled); copy.Dialog.Close(); Pump();
        Check(library.Load(contentKind).Count == count, "cancelled Native editor published a copy");

        var saveCopy = OpenDialog(); Click(Find<Button>(saveCopy.Dialog, "Edit" + prefix));
        Click(Find<Button>(saveCopy.Dialog.OwnedWindows.Single(w => w.Name == "CatalogueEditChoice"), "CopyCatalogueItem"));
        var saveEditor = saveCopy.Dialog.OwnedWindows.OfType<RoadContentEditorDialog>().Single();
        CatalogueTabTests.Details(saveEditor);
        Find<TextBox>(saveEditor, "ContentName").Text = "Saved in picker " + kind;
        Click(Find<Button>(saveEditor, "SaveRoadContent"));
        Wait(() => !saveEditor.IsVisible || Find<Button>(saveEditor, "SaveRoadContent").IsEffectivelyEnabled);
        Check(!saveEditor.IsVisible && saveEditor.SavedEntry is { }, "nested copy Save failed: " + FindError(saveEditor));
        Wait(() => Find<Button>(saveCopy.Dialog, "Apply" + prefix).IsEnabled);
        string savedId = saveEditor.SavedEntry!.Id;
        Check(savedEvents == 1 && library.Load(contentKind).Count == count + 1 && PreviewPlacement().CatalogueId == savedId, "saved copy was not reselected and previewed");
        Click(Find<Button>(saveCopy.Dialog, "Cancel" + prefix));
        Check(layout.Draft.Text == baseline && library.Load(contentKind).Any(e => e.Id == savedId), "picker Cancel undid saved catalogue content");

        var shared = OpenDialog(); Click(Find<Button>(shared.Dialog, prefix + "Choice_" + savedId)); Click(Find<Button>(shared.Dialog, "Edit" + prefix));
        Click(Find<Button>(shared.Dialog.OwnedWindows.Single(w => w.Name == "CatalogueEditChoice"), "EditSharedItem"));
        var sharedEditor = shared.Dialog.OwnedWindows.OfType<RoadContentEditorDialog>().Single();
        CatalogueTabTests.Details(sharedEditor);
        Check(sharedEditor.RequiresSharedSaveConfirmation, "non-Native edit bypasses shared save confirmation");
        Find<TextBox>(sharedEditor, "ContentName").Text = "Shared save " + kind; Click(Find<Button>(sharedEditor, "SaveRoadContent"));
        var confirmation = sharedEditor.OwnedWindows.Single(w => w.Name == "RoadContentSaveConfirmation");
        Click(Find<Button>(confirmation, "CancelContentSave"));
        Wait(() => Find<Button>(sharedEditor, "SaveRoadContent").IsEffectivelyEnabled);
        Check(library.Load(contentKind).Single(e => e.Id == savedId).Name == "Saved in picker " + kind, "cancelled shared confirmation saved data");
        Click(Find<Button>(sharedEditor, "SaveRoadContent"));
        var confirmed = sharedEditor.OwnedWindows.Single(w => w.Name == "RoadContentSaveConfirmation");
        Click(Find<Button>(confirmed, "ConfirmContentSave"));
        Wait(() => !sharedEditor.IsVisible || Find<Button>(sharedEditor, "SaveRoadContent").IsEffectivelyEnabled);
        Check(!sharedEditor.IsVisible && sharedEditor.SavedEntry?.Id == savedId, "confirmed shared Save failed: " + FindError(sharedEditor));
        Wait(() => Find<Button>(shared.Dialog, "Apply" + prefix).IsEnabled);
        Check(savedEvents == 2 && library.Load(contentKind).Single(e => e.Id == savedId).Name == "Shared save " + kind && PreviewPlacement().CatalogueId == savedId,
            "shared Save changed identity or failed to reload the selected entry");
        shared.Dialog.Close(); Pump();
        Check(layout.Draft.Text == baseline && library.Load(contentKind).Single(e => e.Id == savedId).Name == "Shared save " + kind,
            "nested shared Save/Cancel changed the lane draft or reverted saved catalogue data");
        if (kind == LanePropKind.Furniture)
        {
            string settings = Path.Combine(runtime, "config/core/settings.ini");
            File.WriteAllText(settings, "old=BEFORE_1910\nmid=1910_1959\nlate=FROM_1960\n");
            var reread = OpenDialog();
            Check(reread.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Mid · 1910–1959"), "picker reopening did not reread selected installation year settings");
            reread.Dialog.Close(); Pump();
            File.WriteAllText(settings, "old=BEFORE_1910\n");
            var missing = OpenDialog();
            Check(missing.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Old · Years unavailable"), "missing era ranges invented fallback years");
            Render(missing.Dialog, Path.Combine(output, "captures", "lane-furniture-years-unavailable.png"));
            missing.Dialog.Close(); Pump();
        }
        Console.WriteLine("PASS " + kind + " selector UI and nested content editor handoff.");
    }

    private static string FindError(Window window) => window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "CatalogueNotificationMessage")?.Text ?? "unknown";
    private static void CloseEditor(Window editor)
    {
        Click(Find<Button>(editor, "CancelRoadContent"));
        if (editor.IsVisible && editor.OwnedWindows.FirstOrDefault() is { } confirm)
            Click(confirm.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Discard changes"));
        Wait(() => !editor.IsVisible);
    }
    private static T Find<T>(Window window, string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Check(bool value, string message) { if (!value) throw new IOException("Lane props: " + message); }
    private static void Reject(Action action, string message) { try { action(); } catch (IOException) { return; } throw new IOException("Lane props accepted " + message); }
    private static bool Near(double a, double b) => Math.Abs(a - b) < 1e-8;
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    private static void Wait(Func<bool> ready) { for (int i = 0; i < 1000; i++) { Pump(); if (ready()) return; Thread.Sleep(20); } throw new IOException("Lane props: modal operation did not complete."); }
    private static void Render(Window window, string path) { Pump(); using var image = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)); image.Render(window); image.Save(path); }
    private static byte[] ReadSource(string path) { byte[] bytes = File.ReadAllBytes(path); sourceHashes[path] = SHA256.HashData(bytes); return bytes; }
    private static void CopyFile(string source, string target) { Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.WriteAllBytes(target, ReadSource(source)); }
    private static void Write(string path, string value) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, value); }
    private static Dictionary<string, byte[]> Snapshot(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetRelativePath(folder, p).Replace('\\', '/'), p => SHA256.HashData(File.ReadAllBytes(p)), StringComparer.OrdinalIgnoreCase);
    private static bool Same(Dictionary<string, byte[]> left, Dictionary<string, byte[]> right) => left.Count == right.Count && left.All(p => right.TryGetValue(p.Key, out var value) && p.Value.SequenceEqual(value));
}
