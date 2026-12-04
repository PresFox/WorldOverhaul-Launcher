using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal sealed partial class RoadLayoutRenderer
{
    internal const int TopPreviewPixelsPerMetre = 20;
    internal static readonly string[] TopPreviewFiles = ["preview_top.png"];
    private static readonly Regex TopPreviewLaneBlock = new(@"(?ms)^[ \t]*\$LANE(?:_SPECIAL_[A-Z_]+)?[ \t]*\r?\n.*?^[ \t]*\$LANE_ADD[^\r\n]*(?:\r?\n|$)");
    private static readonly Regex TopPreviewObjectBlock = new(@"(?ms)^[ \t]*\$(?<kind>MESH|TREE)[ \t]*\r?\n.*?^[ \t]*\$\k<kind>_ADD[^\r\n]*(?:\r?\n|$)");

    private sealed record TopPreviewRow(LaneTopPreview? Image, Bounds3 Bounds, float Across,
        float Rotation, double Spacing, int Layer, float TurnRate = 0, double StartSpacingMeters = 0);
    private sealed record TopPreviewScene(RoadLayoutDraft Layout, List<TopPreviewRow> Rows,
        List<(float Across, RoadMarking Marking)> Markings);

    internal static byte[] BridgeIcon(DefinitionDraft draft,string finalText,string? stamp)
        =>ExportBridgePreviews(draft,finalText,stamp)["icon.png"];

    internal static Dictionary<string,byte[]> ExportBridgePreviews(DefinitionDraft draft,string finalText,string? stamp)
    {
        // Use the exact Mid-era road export, then alpha-composite the authored
        // bridge stamp over its full canvas without trimming or badge placement.
        var artwork=ExportTopPreviews(draft,finalText,includeIcon:true);
        if(stamp==null)return artwork;
        using var renderer=new RoadLayoutRenderer();
        using var bitmap=SKBitmap.Decode(artwork["icon.png"]);
        using(var canvas=new SKCanvas(bitmap))renderer.Badge(canvas,stamp,new SKRect(0,0,96,96));
        artwork["icon.png"]=Encode(bitmap);
        return artwork;
    }

    internal static Dictionary<string, byte[]> ExportTopPreviews(DefinitionDraft draft, string finalText, bool includeIcon = false)
    {
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        using var renderer = new RoadLayoutRenderer();
        // Saved artwork always uses Mid. Parsing a detached final-text snapshot
        // never applies recipes or changes the live draft's viewing era.
        var snapshot = new DefinitionDraft(draft.Root, "roads", draft.Source with { Original = finalText });
        snapshot.LayoutAssets = new Dictionary<string, byte[]>(draft.LayoutAssets, StringComparer.OrdinalIgnoreCase);
        var layout = new RoadLayoutDraft(snapshot, new RoadCatalogue(runtime, "mid", requireTopPreviews: false));
        var scene = renderer.TopScene(layout, finalText);

        float minimum = -(float)layout.TotalWidth / 2;
        float maximum = -minimum;
        foreach (var row in scene.Rows)
        {
            var bounds = TopRowBounds(row, row.Rotation);
            if (row.TurnRate != 0) {
                // Reserve the full rotating canopy envelope before choosing the
                // visible road length, so later repetitions cannot be clipped.
                var local = TopRowBounds(row, 0);
                float x = Math.Max(Math.Abs(local.Left), Math.Abs(local.Right));
                float y = Math.Max(Math.Abs(local.Top), Math.Abs(local.Bottom));
                float radius = MathF.Sqrt(x * x + y * y);
                bounds = new(-radius, -radius, radius, radius);
            }
            minimum = Math.Min(minimum, row.Across + bounds.Top / TopPreviewPixelsPerMetre);
            maximum = Math.Max(maximum, row.Across + bounds.Bottom / TopPreviewPixelsPerMetre);
        }
        // Keep authored image extents and lane placements on an integer-pixel origin.
        float top = MathF.Floor(minimum * TopPreviewPixelsPerMetre) - TopPreviewPixelsPerMetre;
        int height = checked((int)(MathF.Ceiling(maximum * TopPreviewPixelsPerMetre) - top + TopPreviewPixelsPerMetre));
        if (height <= 0 || height > 8192) throw new IOException("The road top preview is too wide to render safely.");
        int width = height * 2;
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        result.Add("preview_top.png", renderer.RenderTopScene(scene, top, width, height));
        if (includeIcon) result.Add("icon.png", renderer.Icon(layout));
        return result;
    }

    private TopPreviewScene TopScene(RoadLayoutDraft layout, string text, int? onlyLaneIndex = null, string? excludedKind = null)
    {
        var rows = new List<TopPreviewRow>();
        var laneBlocks = TopPreviewLaneBlock.Matches(text).Cast<Match>().ToArray();
        // Saved road artwork is a clear layout overview. Object-placement strips
        // still need every neighbouring item so their placement stays useful.
        bool Include(int index, string kind) => (onlyLaneIndex.HasValue ? onlyLaneIndex.Value == index : kind == "tree") && excludedKind != kind;
        Bounds3 Bounds(string path)
        {
            try { return TopModelBounds(layout.Draft, path); }
            catch when (onlyLaneIndex.HasValue) { return default; }
        }
        LaneTopPreview? Preview(string path)
        {
            try { return PlacementImage(path); }
            catch when (onlyLaneIndex.HasValue) { return null; }
        }
        foreach (var light in layout.Lights)
        {
            int owner=layout.Lanes.FindIndex(lane=>ReferenceEquals(lane,light.Lane));
            if(owner<0)owner=layout.Lanes.FindIndex(lane=>Math.Abs(layout.LightCenter(light)-layout.LaneCenter(lane))<=lane.Width/2+1e-8);
            if (!Include(owner, "light")) continue;
            try
            {
                var preset = layout.Catalogue.Lights.FirstOrDefault(item => item.Id == light.CatalogueId);
                string model = preset?.Model ?? light.Model;
                var bounds = Bounds(model);
                var effective=layout.EffectiveLightPlacement(light);
                rows.Add(new(Preview(preset?.PreviewTop ?? ""), bounds, (float)layout.LightCenter(effective),
                    90 - LightTopRotation(effective, bounds), layout.LightSpacing(effective), 1,
                    (float)TopNumber(string.Join('\n', effective.Extra), "TURNRATE", 0), effective.StartSpacingMeters));
            }
            catch when (onlyLaneIndex.HasValue) { }
        }
        for (int i = 0; i < layout.Lanes.Count; i++)
        {
            if (!Include(i, "pole")) continue;
            try
            {
                var lane = layout.Lanes[i];
                if (layout.PoleFor(lane) is not { } pole) continue;
                string laneText = Regex.Replace(laneBlocks[i].Value,
                    @"(?ms)^[ \t]*\$(?<kind>LIGHTS|MESH|TREE)[ \t]*\r?\n.*?^[ \t]*\$\k<kind>_ADD[^\r\n]*(?:\r?\n|$)", "");
                float across = (float)(layout.LaneCenter(lane) + (lane.PolePosition == "RIGHT" ? lane.Width / 2 : -lane.Width / 2));
                double spacing = TopNumber(laneText, "DISTANCE", 20);
                rows.Add(new(Preview(pole.PreviewTop), Bounds(pole.Model), across,
                    90 - (float)lane.PoleRotation, spacing, 1, StartSpacingMeters: lane.PoleStartSpacingMeters));
            }
            catch when (onlyLaneIndex.HasValue) { }
        }

        IReadOnlyList<TreeContentEntry>? trees = null;
        IReadOnlyList<RoadContentEntry>? holes = null;
        foreach (Match block in TopPreviewObjectBlock.Matches(text))
        {
            int index = Array.FindIndex(laneBlocks, lane => block.Index >= lane.Index && block.Index + block.Length <= lane.Index + lane.Length);
            string kind = block.Groups["kind"].Value == "TREE" ? "tree" : RoadText.Get(block.Value, "BARRIER_MODEL") != null ? "barrier" : "furniture";
            if (!Include(index, kind)) continue;
            try
            {
                RoadLane? lane = index >= 0 ? layout.Lanes[index] : null;
                string position = RoadText.Get(block.Value, "POSITION") ?? "CENTER";
                float across = (float)TopAcross(layout, lane, position, TopNumber(block.Value, "OFFSET", 0));
                float rotation = 90 - (float)TopNumber(block.Value, "ROTATION", 0);
                float turnRate = (float)TopNumber(block.Value, "TURNRATE", 0);
                double startSpacing = TopNumber(block.Value, "START_SPACING", 0);
                if (block.Groups["kind"].Value == "TREE")
            {
                    trees ??= new TreeContentLibrary(layout.Catalogue.Runtime).Load(includeBushes: true);
                    string reference = RoadText.Get(block.Value, "TREE_TYPE") ?? "";
                    var tree = trees.FirstOrDefault(item => item.InternalName == reference || item.Reference == reference)
                        ?? throw new IOException("Unknown tree catalogue reference: " + reference);
                    double spacing = TopNumber(block.Value, "DISTANCE", 30);
                    rows.Add(new(Preview(tree.TopPreviewPath), Bounds(tree.ModelPath), across, rotation, spacing, 2, turnRate, startSpacing));
                    holes ??= new RoadContentLibrary(layout.Catalogue.Runtime).Load(RoadContentKind.TreeHoles);
                    string holeId = RoadText.Get(block.Value, "TREE_HOLE_MODEL") ?? LaneTreePlacement.ImplicitHoleId;
                    var hole = holes.FirstOrDefault(item => item.Id == holeId)
                        ?? throw new IOException("Unknown tree hole catalogue reference: " + holeId);
                    var appearance = hole.Data["era"] is JsonObject eras ? eras[layout.Catalogue.ViewingEra]!.AsObject() : hole.Data;
                    string model = Configuration.Within(hole.Folder, appearance["model"]!.GetValue<string>());
                    string preview = appearance["preview_top"] is JsonValue top ? Configuration.Within(hole.Folder, top.GetValue<string>()) : "";
                    rows.Add(new(Preview(preview), Bounds(model), across, rotation, spacing, 0, turnRate, startSpacing));
            }
                else
            {
                    string reference = RoadText.Get(block.Value, "BARRIER_MODEL") ?? RoadText.Get(block.Value, "PROP_MODEL") ?? "";
                    var prop = layout.Catalogue.Props.FirstOrDefault(item => item.Id == reference);
                    string model = prop?.Model ?? RoadText.Asset(layout.Draft.AssetFolder, RoadText.Get(block.Value, "MODEL") ?? "");
                    var bounds = Bounds(model);
                    double spacing = TopNumber(block.Value, "DISTANCE", prop?.Type == "barrier" ? prop.Length : 10);
                    var image = Preview(prop?.PreviewTop ?? "");
                    rows.Add(OrientBarrierRow(prop,new(image, bounds, across, rotation, spacing, 1, turnRate, startSpacing)));
            }
            }
            catch when (onlyLaneIndex.HasValue) { }
        }

        var markings = new List<(float Across, RoadMarking Marking)>();
        if (onlyLaneIndex.HasValue)
        {
            // Without model bounds only marker-anchored artwork has a trustworthy scale.
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Bounds == default && rows[i].Image?.Base == null)
                    rows[i] = rows[i] with { Image = null };
            rows.RemoveAll(row => !double.IsFinite(row.Spacing) || row.Spacing <= 0 || !double.IsFinite(row.StartSpacingMeters) || row.StartSpacingMeters < 0 || !float.IsFinite(row.Across) || !float.IsFinite(row.Rotation) || !float.IsFinite(row.TurnRate));
            return new(layout, rows, markings);
        }
        int completed = 0;
        string layoutText = Regex.Match(text, @"(?ms)^[ \t]*\$ROAD_LAYOUT_START\b.*?^[ \t]*\$ROAD_LAYOUT_END\b").Value;
        foreach (var token in RoadText.Tokens(layoutText))
        {
            if (token.Key == "LANE_ADD") completed++;
            if (token.Key != "ADD_LINES" || layout.NoMarkings) continue;
            var marking = layout.Catalogue.Markings.Values.FirstOrDefault(item => item.Id == token.Value || item.Token == "$ADD_LINES " + token.Value)
                ?? throw new IOException("Unknown road marking catalogue reference: " + token.Value);
            float across = (float)(-layout.TotalWidth / 2 + layout.Lanes.Take(completed).Sum(lane => lane.Width));
            markings.Add((across, marking));
        }
        return new(layout, rows, markings);
    }

    private Bounds3 TopModelBounds(DefinitionDraft draft, string path)
    {
        if (poleBounds.TryGetValue(path, out var bounds)) return bounds;
        string relative = Path.GetRelativePath(draft.AssetFolder, path);
        bounds = draft.LayoutAssets.TryGetValue(relative, out var bytes)
            ? NmfReader.Read(bytes, path).Bounds : NmfReader.Read(path).Bounds;
        poleBounds[path] = bounds;
        return bounds;
    }

    private static double TopNumber(string text, string key, double fallback) =>
        RoadText.Get(text, key) is string value ? RoadText.Numeric(value) : fallback;

    private static double TopAcross(RoadLayoutDraft layout, RoadLane? lane, string position, double offset)
    {
        double center = lane == null ? 0 : layout.LaneCenter(lane);
        double width = lane?.Width ?? layout.TotalWidth;
        return center + (position switch { "LEFT" => -width / 2 + offset, "RIGHT" => width / 2 - offset, _ => offset });
    }

    private static SKRect TopRowBounds(TopPreviewRow row, float rotation)
    {
        SKRect local;
        if(row.Image == null) local = new(-5, -5, 5, 5);
        else if (row.Image.Base is { } anchor)
            local = new(-anchor.X, -anchor.Y, row.Image.Bitmap.Width - anchor.X, row.Image.Bitmap.Height - anchor.Y);
        else
            local = new(row.Bounds.Min.X * TopPreviewPixelsPerMetre, row.Bounds.Min.Z * TopPreviewPixelsPerMetre,
                row.Bounds.Max.X * TopPreviewPixelsPerMetre, row.Bounds.Max.Z * TopPreviewPixelsPerMetre);
        return SKMatrix.CreateRotationDegrees(rotation).MapRect(local);
    }

    private byte[] RenderTopScene(TopPreviewScene scene, float top, int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(111, 128, 78));
        var layout = scene.Layout;
        // The saved picture is a plan view as the game draws the road: end A on
        // the left, B on the right, the first lane written (the left of A-to-B
        // travel: lanes are written left to right, seen from end A) at the top,
        // so A_TO_B arrows point right. The scene below is drawn in the
        // placement strip's coordinate system (+X across the road goes down, +Z
        // along the road goes left, end A at the right edge) and mirrored left
        // to right as a whole (2026-11-16: the unmirrored picture showed a
        // left-hand road as right-hand). The access badges stay unmirrored.
        canvas.Save();canvas.Translate(width, 0);canvas.Scale(-1, 1);
        canvas.Save();canvas.Translate(width, -top);canvas.RotateDegrees(90);
        float across = -(float)layout.TotalWidth / 2 * TopPreviewPixelsPerMetre;
        foreach (var lane in layout.Lanes)
        {
            float laneWidth = (float)lane.Width * TopPreviewPixelsPerMetre;
            DrawLane(canvas, layout, lane, new SKRect(across, 0, across + laneWidth, width), false);
            across += laneWidth;
        }
        foreach (var boundary in scene.Markings)
        {
            var image = Image(boundary.Marking.Preview) ?? throw new IOException("Cannot read road marking preview: " + boundary.Marking.Preview);
            float markingWidth = image.Width * (4.6f / 512) * TopPreviewPixelsPerMetre;
            float x = boundary.Across * TopPreviewPixelsPerMetre;
            using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
            MarkingStrip(canvas, image, new SKRect(x - markingWidth / 2, 0, x + markingWidth / 2, width), paint);
        }
        across = -(float)layout.TotalWidth / 2 * TopPreviewPixelsPerMetre;
        using (var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High })
        foreach (var lane in layout.Lanes)
        {
            float laneWidth = (float)lane.Width * TopPreviewPixelsPerMetre;
            var rect = new SKRect(across, 0, across + laneWidth, width);
            canvas.Save();canvas.ClipRect(rect);
            if (lane.VehicleLane)
            {
                if (lane.Direction == "BOTH")
                {
                    Arrow(canvas, layout, new SKRect(rect.Left, rect.Top, rect.MidX, rect.Bottom), true, paint, count: 2);
                    Arrow(canvas, layout, new SKRect(rect.MidX, rect.Top, rect.Right, rect.Bottom), false, paint, count: 2);
                }
                else if(lane.Direction is "A_TO_B" or "B_TO_A")Arrow(canvas, layout, rect, lane.Direction == "B_TO_A", paint, count: 2);
            }
            canvas.Restore();across += laneWidth;
        }
        canvas.Restore();
        foreach (var row in scene.Rows.OrderBy(item => item.Layer)) DrawTopRow(canvas, row, top, width);
        canvas.Restore();
        foreach (var lane in layout.Lanes)
        {
            string[] allowed = RoadAccessIcons.Allowed(lane).ToArray();
            float size = Math.Min(48, (float)lane.Width * TopPreviewPixelsPerMetre - 4);
            if (size < 10) continue;
            float y = (float)layout.LaneCenter(lane) * TopPreviewPixelsPerMetre - top - size / 2;
            for (int i = 0; i < allowed.Length; i++)
                RoadAccessIcons.Draw(canvas, allowed[i], new SKRect(12 + i * (size + 4), y, 12 + i * (size + 4) + size, y + size));
        }
        return Encode(bitmap);
    }

    private static IEnumerable<(double Index, float Along)> TopRepeats(TopPreviewRow row, int width)
    {
        double length = (double)width / TopPreviewPixelsPerMetre;
        if (!double.IsFinite(row.Spacing) || row.Spacing <= 0) throw new IOException("Invalid object spacing in road top preview.");
        if (!double.IsFinite(row.StartSpacingMeters) || row.StartSpacingMeters < 0) throw new IOException("Invalid object start distance in road top preview.");
        if (length / row.Spacing > 100000) throw new IOException("Object spacing is too small to render the road top preview safely.");
        float reach = row.Image == null ? 7 : PlacementReach(row.Image, row.Bounds, TopPreviewPixelsPerMetre);
        return PlacementRepeats(width, row.Spacing,
            TopPreviewPixelsPerMetre, reach, roadLength: length, startDistance: row.StartSpacingMeters);
    }

    private static void DrawTopRow(SKCanvas canvas, TopPreviewRow row, float top, int width)
    {
        foreach (var repeat in TopRepeats(row, width))
        {
            var point = new SKPoint(repeat.Along,
                row.Across * TopPreviewPixelsPerMetre - top);
            if (row.Image != null) row.Image.Draw(canvas, point, row.Rotation - (float)repeat.Index * row.TurnRate, TopPreviewPixelsPerMetre, row.Bounds);
            else
            {
                // Optional artwork follows the placement strips' legacy base-dot fallback.
                using var outer = new SKPaint { Color = SKColors.White, IsAntialias = true };
                using var inner = new SKPaint { Color = new SKColor(0, 130, 181), IsAntialias = true };
                canvas.DrawCircle(point, 5, outer);canvas.DrawCircle(point, 3, inner);
            }
        }
    }
}
