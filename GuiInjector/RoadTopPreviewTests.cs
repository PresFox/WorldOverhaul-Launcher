using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal static class RoadTopPreviewTests
{
    private static readonly string[] PreviewNames = ["preview_top.png", "preview_top_old.png", "preview_top_late.png"];

    internal static int Run(string runtime, string output)
    {
        runtime = Path.GetFullPath(runtime);
        output = Path.GetFullPath(output);
        if (Path.Exists(output) || output.StartsWith(runtime + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a new isolated top-preview output folder outside the installed runtime.");

        Directory.CreateDirectory(output);
        string game = Path.Combine(output, "fixture");
        string fixtureRuntime = Path.Combine(game, "WorldOverhaul");
        string root = Path.Combine(fixtureRuntime, "config/infrastructure");
        string installedRoot = Path.Combine(runtime, "config/infrastructure");
        var originals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Copy(string source, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
            originals[source] = Hash(source);
        }
        void CopyTree(string source, string target)
        {
            if (!Directory.Exists(source)) return;
            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                Copy(file, Configuration.Within(target, Path.GetRelativePath(source, file)));
        }

        CopyTree(Path.Combine(runtime, "vfx/infrastructure"), Path.Combine(fixtureRuntime, "vfx/infrastructure"));
        CopyTree(Path.Combine(runtime, "vfx/core/trees"), Path.Combine(fixtureRuntime, "vfx/core/trees"));
        foreach (string family in Directory.EnumerateDirectories(installedRoot))
        {
            string name = Path.GetFileName(family);
            string relative = name is "_profiles" or "connections" ? name : Path.Combine(name, "profiles");
            CopyTree(Path.Combine(installedRoot, relative), Path.Combine(root, relative));
        }
        string constants = Path.Combine(installedRoot, "builder_constants.ini");
        if (File.Exists(constants)) Copy(constants, Path.Combine(root, "builder_constants.ini"));
        var installedRoad = InfrastructureDefinitions.Read(installedRoot, "roads")
            .Single(road => RoadText.Get(road.Original, "INTERNAL_NAME") == "road_asphalt");
        string definitionPath = Path.Combine(root, Path.GetRelativePath(installedRoot, installedRoad.Path));
        CopyTree(Path.GetDirectoryName(installedRoad.Path)!, Path.GetDirectoryName(definitionPath)!);

        var installedTrees = new TreeContentLibrary(runtime).Load(includeBushes: true);
        string installedGame = Path.GetDirectoryName(runtime)!;
        foreach (var tree in installedTrees)
            foreach (string source in new[] { tree.ModelPath, tree.MaterialPath })
                if (File.Exists(source)) Copy(source, Configuration.Within(game, Path.GetRelativePath(installedGame, source)));
        string installedMedia = Path.Combine(installedGame, "media_soviet");
        foreach (string material in Directory.EnumerateFiles(game, "*.mtl", SearchOption.AllDirectories).ToArray())
            foreach (Match match in Regex.Matches(File.ReadAllText(material), @"(?mi)^[ \t]*\$TEXTURE(?:_[A-Z]+)*[ \t]+\d+[ \t]+(?<asset>""[^""\r\n]+""|[^\s#;]+)"))
            {
                string relative = match.Groups["asset"].Value.Trim('"');
                if (Path.IsPathRooted(relative)) continue;
                string source;
                try { source = Configuration.Within(installedMedia, relative); }
                catch (InvalidDataException) { continue; }
                if (File.Exists(source)) Copy(source, Configuration.Within(Path.Combine(game, "media_soviet"), relative));
            }

        var catalogue = new RoadCatalogue(fixtureRuntime, "old");
        var content = new RoadContentLibrary(fixtureRuntime);
        var treeEntry = new TreeContentLibrary(fixtureRuntime).Load().First(tree => File.Exists(tree.TopPreviewPath));
        var hole = content.Load(RoadContentKind.TreeHoles).First();
        var light = catalogue.Lights.First(entry => entry.Id == "side_1");
        var pole = catalogue.Props.First(entry => entry.Type == "tram");
        var furniture = catalogue.Props.First(entry => entry.Type == "other");
        var barrier = catalogue.Props.First(entry => entry.Type == "barrier");
        var surface = catalogue.Surfaces.First(entry => entry.Id == "asphalt_lane_2");
        var footSurface = catalogue.Surfaces.First(entry => entry.Id != surface.Id);
        var markings = catalogue.Markings.Values.Take(3).ToArray();
        Check(markings.Length == 3, "Fixture needs three marking choices.");
        string Marking(int index) => markings[index].Token + "\n";
        string Tree() => "$TREE\n$POSITION LEFT\n$OFFSET 0.3\n$TREE_TYPE " + treeEntry.InternalName + "\n$TREE_HOLE_MODEL " + hole.Id + "\n$DISTANCE 12\n$SIZE 70\n$GROWTH 1\n$TREE_ADD\n";
        string Light() => "$LIGHTS\n$POSITION RIGHT\n$OFFSET 0.4\n$LIGHT_MODEL " + light.Id + "\n$DISTANCE 13\n$LIGHTS_ADD\n";
        string Mesh(string token, string id, string position, double offset, double rotation, double distance) =>
            "$MESH\n$" + token + " " + id + "\n$POSITION " + position + "\n$OFFSET " + RoadText.Number(offset) + "\n$ROTATION " + RoadText.Number(rotation) + "\n$DISTANCE " + RoadText.Number(distance) + "\n$MESH_ADD\n";
        string Lane(double width, string laneSurface, string access, string direction, string objects = "", string special = "LANE") =>
            "$" + special + "\n$WIDTH " + RoadText.Number(width) + "\n$SURFACE " + laneSurface + "\n$DIRECTION " + direction + "\n$SUPPORTS " + access + "\n$CROSSING ALL\n" + objects + "$LANE_ADD\n";
        string richLayout = "$ROAD_LAYOUT_START\n" + Marking(0)
            + Lane(3, footSurface.Id, "PEDESTRIANS", "BOTH", Tree() + Light()) + Marking(1)
            + Lane(4.6, surface.Id, "ROAD_VEHICLES PEDESTRIANS", "B_TO_A") + Marking(2)
            + Lane(Math.Max(2, barrier.Width), footSurface.Id, "NONE", "BOTH", Mesh("BARRIER_MODEL", barrier.Id, "CENTER", 0.2, 0, 7), "LANE_SPECIAL_DIVIDER") + Marking(0)
            + Lane(4.6, surface.Id, "ROAD_VEHICLES", "A_TO_B") + Marking(1)
            + Lane(4.6, surface.Id, "TRAMS", "B_TO_A", "$POLE_MODEL " + pole.Id + "\n$DISTANCE 14\n$POSITION RIGHT\n$ROTATION 25\n", "LANE_SPECIAL_TRAM") + Marking(2)
            + Lane(3, footSurface.Id, "PEDESTRIANS", "BOTH", Mesh("PROP_MODEL", furniture.Id, "CENTER", -0.2, 35, 8)) + Marking(0) + "$ROAD_LAYOUT_END";
        string rich = Regex.Replace(installedRoad.Original, @"(?ms)^\$ROAD_LAYOUT_START\b.*?^\$ROAD_LAYOUT_END[^\r\n]*", richLayout);
        DefinitionDraft Draft(string text)
        {
            var source = InfrastructureDefinitions.Parse(definitionPath, File.ReadAllText(definitionPath), "roads")!;
            var draft = new DefinitionDraft(root, "roads", source) { Text = text };
            draft.Layout = new RoadLayoutDraft(draft, catalogue);
            return draft;
        }
        Dictionary<string, byte[]> Render(string text) => RoadLayoutRenderer.ExportTopPreviews(Draft(text), text);
        var richDraft = Draft(rich);
        string beforeText = richDraft.Text;
        string beforeEra = catalogue.ViewingEra;
        bool beforeChanged = richDraft.Layout!.Changed;
        var previews = RoadLayoutRenderer.ExportTopPreviews(richDraft, rich);
        VerifyImages(previews);
        using (var image = SKBitmap.Decode(previews["preview_top.png"]))
            Check(image.Height < 1200, "A continuous barrier preview strip expanded into an oversized cross-road object.");
        Check(richDraft.Text == beforeText && catalogue.ViewingEra == beforeEra && richDraft.Layout.Changed == beforeChanged && richDraft.LayoutAssets.Count == 0 && richDraft.GeneratedLayoutIcon == null,
            "Export changed the active draft, asset staging or viewing state.");
        var repeated = Render(rich);
        Check(PreviewNames.All(name => previews[name].SequenceEqual(repeated[name])), "Repeated export was not deterministic.");
        Check(!previews["preview_top.png"].SequenceEqual(previews["preview_top_late.png"]), "Late-era catalogue artwork did not change the preview.");
        WriteImages(output, "feature-rich", previews);
        void Different(string text, string reason)
        {
            var changed = Render(text);
            Check(!previews["preview_top.png"].SequenceEqual(changed["preview_top.png"]), reason);
        }
        Different(new Regex(@"\$DIRECTION A_TO_B").Replace(rich, "$DIRECTION B_TO_A", 1), "Driving-direction edit was not rendered.");
        Different(new Regex(@"\$SUPPORTS ROAD_VEHICLES PEDESTRIANS").Replace(rich, "$SUPPORTS ROAD_VEHICLES", 1), "Access badges were not baked into the PNG.");
        Different(new Regex(Regex.Escape(Marking(0).Trim())).Replace(rich, Marking(2).Trim(), 1), "First boundary marking was collapsed into a later boundary.");
        Different(rich.Replace("$OFFSET 0.3", "$OFFSET 0.4"), "A tree offset edit was not rendered.");
        Different(rich.Replace("$DISTANCE 13", "$DISTANCE 7"), "Light spacing was ignored.");
        Different(rich.Replace("$ROTATION 35", "$ROTATION 90"), "Furniture rotation was ignored.");
        Different(rich.Replace(Mesh("PROP_MODEL", furniture.Id, "CENTER", -0.2, 35, 8),
            Mesh("PROP_MODEL", furniture.Id, "CENTER", -0.2, 35, 8).Replace("$ROTATION 35", "$ROTATION 35\n$TURNRATE 37")),
            "Per-instance furniture TURNRATE was ignored.");
        Different(rich.Replace(Tree(), ""), "Trees and their holes were absent from the preview.");
        Different(rich.Replace(Light(), ""), "Selected light artwork was absent from the preview.");
        Different(rich.Replace("$POLE_MODEL " + pole.Id, ""), "Selected pole artwork was absent from the preview.");
        Different(rich.Replace(Mesh("BARRIER_MODEL", barrier.Id, "CENTER", 0.2, 0, 7), ""), "Selected barrier artwork was absent from the preview.");
        Different(rich.Replace(Mesh("PROP_MODEL", furniture.Id, "CENTER", -0.2, 35, 8), ""), "Selected furniture artwork was absent from the preview.");

        TestScaleAndLaneOrder();
        TestDrivingDirections();
        var lightEntry = content.Load(RoadContentKind.Lights).Single(entry => entry.Id == light.Id);
        var optional = new[] { EraTop(lightEntry, "mid"), pole.PreviewTop, barrier.PreviewTop, furniture.PreviewTop, treeEntry.TopPreviewPath, EraTop(hole, "mid") }
            .Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Check(optional.Length >= 5, "Missing-artwork fixture did not cover the selected object families.");
        foreach (string file in optional)
        {
            string hidden = file + ".test-hidden";
            Check(Path.GetFullPath(file).StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "Optional-artwork test escaped the fixture.");
            File.Move(file, hidden);
            try { VerifyImages(Render(rich)); }
            finally { File.Move(hidden, file); }
        }

        string originalIcon = Hash(Path.Combine(richDraft.AssetFolder, richDraft.Get("ICON")!));
        DefinitionSave.Prepare(richDraft).Commit();
        DefinitionDraft Open() => Draft(File.ReadAllText(definitionPath));
        foreach (string name in PreviewNames)
            Check(File.ReadAllBytes(Path.Combine(richDraft.AssetFolder, name)).SequenceEqual(previews[name]), "Production save did not retain generated " + name + ".");
        Check(Hash(Path.Combine(richDraft.AssetFolder, richDraft.Get("ICON")!)) == originalIcon, "Keeping the existing icon changed its bytes.");
        var saved = FolderHashes(richDraft.AssetFolder);
        DefinitionSave.Prepare(Open()).Commit();
        Check(Equal(saved, FolderHashes(richDraft.AssetFolder)), "Unchanged save changed or removed a generated asset.");

        // Legacy definitions may place a bush through TREE_TYPE even though
        // the tree picker intentionally lists only the tree category.
        var treeLibrary = new TreeContentLibrary(fixtureRuntime);
        Check(treeLibrary.Load().All(entry => entry.Data["type"]!.GetValue<string>() == "tree"), "Export compatibility broadened the tree picker.");
        var bush = treeLibrary.Load(includeBushes: true).First(entry => entry.Data["type"]!.GetValue<string>() == "bush");
        var bushDraft = Open();
        string restoreText = bushDraft.Text;
        bushDraft.Text = bushDraft.Text.Replace("$TREE_TYPE " + treeEntry.InternalName, "$TREE_TYPE " + bush.InternalName);
        DefinitionSave.Prepare(bushDraft).Commit();
        VerifyImages(PreviewNames.ToDictionary(name => name, name => File.ReadAllBytes(Path.Combine(bushDraft.AssetFolder, name))));
        var restored = Open();restored.Text = restoreText;
        DefinitionSave.Prepare(restored).Commit();
        Check(Equal(saved, FolderHashes(restored.AssetFolder)), "Legacy bush save/reopen did not restore the original road previews.");

        var conflict = Open();
        var prepared = DefinitionSave.Prepare(conflict);
        string savedText = File.ReadAllText(definitionPath);
        File.AppendAllText(definitionPath, "\n# external edit\n");
        var conflictFiles = FolderHashes(richDraft.AssetFolder);
        Reject(() => prepared.Commit(), "external definition change");
        Check(Equal(conflictFiles, FolderHashes(richDraft.AssetFolder)), "Rejected external edit changed preview files.");
        File.WriteAllText(definitionPath, savedText);

        var locked = Open();
        locked.Text = locked.Text.Replace("$DIRECTION A_TO_B", "$DIRECTION B_TO_A");
        var rollbackBefore = FolderHashes(locked.AssetFolder);
        using (var hold = new FileStream(Path.Combine(locked.AssetFolder, "preview_top_late.png"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Reject(() => DefinitionSave.Prepare(locked).Commit(), "locked Late preview");
        Check(Equal(rollbackBefore, FolderHashes(locked.AssetFolder)), "Late-preview failure did not restore every definition-folder file.");
        var journals = Directory.EnumerateFiles(Path.Combine(fixtureRuntime, "backups/infrastructure"), "save.json", SearchOption.AllDirectories)
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!["state"]!.GetValue<string>()).ToArray();
        Check(journals.Contains("rolled back"), "Locked-preview save did not exercise transaction rollback.");

        var review = Open();
        review.Text = review.Text.Replace("$DIRECTION A_TO_B", "$DIRECTION B_TO_A");
        var livePreviews = PreviewNames.ToDictionary(name => name, name => Hash(Path.Combine(review.AssetFolder, name)));
        string reviewPath = review.SaveReview();
        Check(File.Exists(reviewPath) && livePreviews.All(item => Hash(Path.Combine(review.AssetFolder, item.Key)) == item.Value), "Detached review export replaced live top previews.");

        Check(originals.All(item => File.Exists(item.Key) && Hash(item.Key) == item.Value), "Installed fixture originals changed during testing.");
        File.WriteAllText(Path.Combine(output, "source-preservation.json"), JsonSerializer.Serialize(originals, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(output, "passed.txt"), "Top-preview rendering, era selection, physical scale, immutable state, missing artwork, native save/reopen, unchanged saves, conflicts, rollback and detached review passed.\n");
        Console.WriteLine($"PASS: road top-preview render/save regressions; {originals.Count} installed fixture originals unchanged.");
        return 0;

        void TestScaleAndLaneOrder()
        {
            byte[] first = File.ReadAllBytes(surface.Preview), second = File.ReadAllBytes(footSurface.Preview);
            try
            {
                File.WriteAllBytes(surface.Preview, Solid(SKColors.Fuchsia));
                File.WriteAllBytes(footSurface.Preview, Solid(SKColors.Cyan));
                string simple = "$ROAD_LAYOUT_START\n" + Lane(2, surface.Id, "PEDESTRIANS", "BOTH") + Lane(4, footSurface.Id, "PEDESTRIANS", "BOTH") + "$ROAD_LAYOUT_END";
                string text = Regex.Replace(rich, @"(?ms)^\$ROAD_LAYOUT_START\b.*?^\$ROAD_LAYOUT_END[^\r\n]*", simple);
                using var bitmap = SKBitmap.Decode(Render(text)["preview_top.png"]);
                var upper = Enumerable.Range(0, bitmap.Height).Where(y => bitmap.GetPixel(790, y) == SKColors.Fuchsia).ToArray();
                var lower = Enumerable.Range(0, bitmap.Height).Where(y => bitmap.GetPixel(790, y) == SKColors.Cyan).ToArray();
                Check(Math.Abs(upper.Length - 40) <= 1 && Math.Abs(lower.Length - 80) <= 1, "Lane width is not rendered at 20 pixels per metre.");
                Check(upper.Length > 0 && lower.Length > 0 && upper.Max() < lower.Min(), "Lane 1 was not at the top of the horizontal preview.");
                File.WriteAllBytes(Path.Combine(output, "scale-and-order.png"), Render(text)["preview_top.png"]);
            }
            finally
            {
                File.WriteAllBytes(surface.Preview, first);
                File.WriteAllBytes(footSurface.Preview, second);
            }
        }

        void TestDrivingDirections()
        {
            string arrowPath = catalogue.DirectionArrowPreview;
            byte[] arrow = File.ReadAllBytes(arrowPath), road = File.ReadAllBytes(surface.Preview);
            try
            {
                // A broad triangular head and narrow shaft make direction
                // measurable independently of the authored arrow PNG's colours.
                using (var bitmap = new SKBitmap(512, 512))
                {
                    using (var canvas = new SKCanvas(bitmap))
                    {
                        canvas.Clear(SKColors.Transparent);
                        using var paint = new SKPaint { Color = SKColors.Fuchsia };
                        using var head = new SKPath();
                        head.MoveTo(256, 40);head.LineTo(80, 300);head.LineTo(432, 300);head.Close();
                        canvas.DrawPath(head, paint);canvas.DrawRect(224, 300, 64, 180, paint);
                    }
                    using var image = SKImage.FromBitmap(bitmap);
                    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
                    File.WriteAllBytes(arrowPath, data.ToArray());
                }
                File.WriteAllBytes(surface.Preview, Solid(SKColors.Gray));
                foreach (string direction in new[] { "NONE", "A_TO_B", "B_TO_A" })
                {
                    string strip = "$ROAD_LAYOUT_START\n" + Lane(4.6, surface.Id, "ROAD_VEHICLES", direction)
                        .Replace("$LANE_ADD", "$NO_MARKINGS\n$LANE_ADD") + "$ROAD_LAYOUT_END";
                    string text = Regex.Replace(rich, @"(?ms)^\$ROAD_LAYOUT_START\b.*?^\$ROAD_LAYOUT_END[^\r\n]*", strip);
                    byte[] png = Render(text)["preview_top.png"];
                    using var bitmap = SKBitmap.Decode(png);
                    bool ArrowPixel(SKColor colour) => colour.Red > 220 && colour.Blue > 220 && colour.Green < 30;
                    int[] columns = Enumerable.Range(0, bitmap.Width)
                        .Select(x => Enumerable.Range(0, bitmap.Height).Count(y => ArrowPixel(bitmap.GetPixel(x, y)))).ToArray();
                    if (direction == "NONE")
                        Check(columns.All(count => count == 0), "Direction NONE still rendered a driving arrow.");
                    else
                    {
                        var components = new List<(int Start, int End)>();
                        int start = -1;
                        for (int x = 0; x <= columns.Length; x++)
                        {
                            bool present = x < columns.Length && columns[x] > 0;
                            if (present && start < 0) start = x;
                            if (!present && start >= 0) { components.Add((start, x));start = -1; }
                        }
                        var component = components.FirstOrDefault(item => item.Start > 100 && item.End < 700 && item.End - item.Start > 50);
                        Check(component.End > component.Start, "The diagnostic driving arrow was not rendered.");
                        int third = (component.End - component.Start) / 3;
                        int left = columns.Skip(component.Start).Take(third).Sum();
                        int right = columns.Skip(component.End - third).Take(third).Sum();
                        // Plan view with end A on the left: A_TO_B points right, B_TO_A left.
                        Check(direction == "A_TO_B" ? right > left : left > right,
                            direction + " points the wrong way in the plan view with end A on the left.");
                    }
                    File.WriteAllBytes(Path.Combine(output, "direction-" + direction.ToLowerInvariant() + ".png"), png);
                }
            }
            finally
            {
                File.WriteAllBytes(arrowPath, arrow);
                File.WriteAllBytes(surface.Preview, road);
            }
        }
    }

    private static string EraTop(RoadContentEntry entry, string era)
    {
        JsonObject appearance = entry.Data["era"] is JsonObject eras ? eras[era]!.AsObject() : entry.Data;
        return appearance["preview_top"] is JsonValue path ? Configuration.Within(entry.Folder, path.GetValue<string>()) : "";
    }

    private static void VerifyImages(IReadOnlyDictionary<string, byte[]> previews)
    {
        Check(previews.Count == 3 && PreviewNames.All(previews.ContainsKey), "Unexpected generated preview filenames.");
        int? height = null;
        foreach (string name in PreviewNames)
        {
            using var image = SKBitmap.Decode(previews[name]) ?? throw new IOException("Cannot decode " + name + ".");
            Check(image.Width == 800 && image.Height > 0, "Preview is not a horizontal 40-metre strip.");
            Check(height == null || height == image.Height, "Era preview extents differ.");
            height = image.Height;
            Check(image.Pixels.Distinct().Take(20).Count() >= 20, "Preview has no road/object detail.");
        }
    }

    private static void WriteImages(string output, string prefix, IReadOnlyDictionary<string, byte[]> images)
    {
        foreach (var image in images) File.WriteAllBytes(Path.Combine(output, prefix + "-" + image.Key), image.Value);
    }

    private static byte[] Solid(SKColor colour)
    {
        using var bitmap = new SKBitmap(64, 64);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(colour);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static Dictionary<string, string> FolderHashes(string folder) => Directory.EnumerateFiles(folder)
        .ToDictionary(file => Path.GetFileName(file), Hash, StringComparer.OrdinalIgnoreCase);
    private static bool Equal(Dictionary<string, string> first, Dictionary<string, string> second) => first.Count == second.Count && first.All(item => second.GetValueOrDefault(item.Key) == item.Value);
    private static void Check(bool condition, string message) { if (!condition) throw new IOException("Road top preview: " + message); }
    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (IOException) { return; }
        throw new IOException("Road top preview accepted " + message + ".");
    }
}
