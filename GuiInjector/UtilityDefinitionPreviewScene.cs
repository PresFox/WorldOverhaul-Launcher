using System.Globalization;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

// A level, unobstructed specimen: placement constraints and hydraulic/cargo rates do not
// change its geometry. All files remain catalogue-owned; no generated assets are saved.
internal static class UtilityDefinitionPreviewScene
{
    static readonly string[] Fields = ["MAINTYPE", "NETWORK_KIND", "TRANSPORT_FAMILY", "FENCE_STYLE",
        "HEATING_MODEL", "INDUSTRIAL_PIPE_MODEL", "CONVEYOR_MODEL", "FENCE_MODEL", "PRIMARY_MODEL",
        "SECONDARY_MODEL", "ALTERNATE_MODEL", "PILLAR_MODEL", "PORTAL_MODEL", "CHANNEL_MODEL",
        "HEATING_VARIANT", "INDUSTRIAL_PIPE_VARIANT", "CONVEYOR_VARIANT", "FENCE_VARIANT",
        "SAMPLE_DISTANCE", "CENTERLINE_SAMPLE_SPACING", "VERTICAL_OFFSET", "UNDERGROUND_OFFSET",
        "PORTAL_TERRAIN_THRESHOLD", "PORTAL_MAX_DEPTH", "PILLAR_DISTANCE", "PILLAR_INTERVAL_COUNT",
        "PILLAR_STACK_LIMIT", "PILLAR_VERTICAL_OFFSET", "PILLAR_END_CLEARANCE"];
    internal static string PreviewKey(DefinitionDraft draft, string era) =>
        string.Join("\n", new[] { draft.Family, era, draft.Flag("SUBCATEGORY_") }
            .Concat(Fields.Select(key => key + "=" + draft.Get(key))));

    internal static NativeAssetScene Build(DefinitionDraft draft, string era) => new Builder(draft, era).Build();

    sealed class Builder(DefinitionDraft draft, string era)
    {
        const float Ground = CatalogueModelInfo.PreviewGroundElevation;
        readonly string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        readonly List<NativeAssetModel> models = [];
        readonly List<NativeAssetSurface> surfaces = [];
        readonly Dictionary<string, Bounds3> bounds = new(StringComparer.OrdinalIgnoreCase);
        string? constants;
        float Number(string key, float fallback)
        {
            var value = draft.Get(key);
            return Parse(value, key, fallback);
        }
        static float Parse(string? value, string key, float fallback)
        {
            if (value == null) return fallback;
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !float.IsFinite(number))
                throw new IOException("Invalid " + DefinitionDraft.Label(key));
            return number;
        }
        float Constant(string key, float fallback)
        {
            if (constants == null)
            {
                string path = Path.Combine(runtime, "config", "infrastructure", "builder_constants.ini");
                constants = File.Exists(path) ? File.ReadAllText(path) : "";
            }
            return Parse(InfrastructureEdit.Value(constants, key), key, fallback);
        }
        static float Positive(float value, string label)
        {
            if (!float.IsFinite(value) || value <= 0) throw new IOException(label + " must be positive.");
            return value;
        }
        static int Count(float value, string label)
        {
            Positive(value, label);
            if (value > 1024) throw new IOException(label + " exceeds the preview limit.");
            return Math.Max(1, (int)MathF.Ceiling(value));
        }
        Bounds3 Bounds(NativeAssetModel model)
        {
            if (!bounds.TryGetValue(model.Model, out var value))
                bounds[model.Model] = value = NmfReader.Read(model.Model).Bounds;
            if (!value.IsEmpty && !float.IsFinite(value.Extent.Length())) throw new IOException("Invalid model bounds.");
            return value;
        }
        Appearance Select(string catalogue, string key, string? variant = null) =>
            new(runtime, catalogue, draft.Get(key) ?? throw new IOException("Choose " + DefinitionDraft.Label(key)), era, variant);
        void Span(NativeAssetModel model, string id, float start, float end, float y, bool stretch = true)
        {
            var b = Bounds(model);
            if (b.IsEmpty) return;
            float scale = stretch ? (end - start) / Positive(b.Extent.Z, "Model length") : 1;
            models.Add(model with { Id = id, Position = new(0, y, (start + end) / 2), AxisScale = new(1, 1, scale) });
        }
        internal NativeAssetScene Build()
        {
            bool buried = false;
            switch (draft.Family)
            {
                case "fences": Fence(); break;
                case "conveyors": Conveyor(); break;
                case "pipes": buried = true; Pipe(null); break;
                case "heating":
                case "industrial_pipes":
                    var key = draft.Family == "heating" ? "HEATING" : "INDUSTRIAL_PIPE";
                    var set = Select(draft.Family, key + "_MODEL", draft.Get(key + "_VARIANT"));
                    buried = set.Category == "underground";
                    if (buried) Pipe(set); else Overhead(set);
                    break;
                default: throw new IOException("No assembled utility preview for " + draft.Family);
            }
            if (models.Count + surfaces.Count == 0) throw new IOException("This utility has no visible geometry.");
            // The common line mode supplies level grass terrain and frames the complete assembly.
            return new(models, surfaces, ElectricityLine: true, UndergroundElectricityLine: buried);
        }
        void Fence()
        {
            var set = Select("fences", "FENCE_MODEL", draft.Get("FENCE_VARIANT"));
            var primary = set.Model("primary");
            var b = Bounds(primary);
            if (b.IsEmpty) throw new IOException("The fence model has no geometry.");
            float step = Positive(Number("CENTERLINE_SAMPLE_SPACING", 2), "Fence sample spacing");
            int count = Count(MathF.Max(6, MathF.Ceiling(16 / step)), "Fence samples");
            float start = -count * step / 2, y = Ground + Number("VERTICAL_OFFSET", -.05f);
            string style = draft.Get("FENCE_STYLE") ?? "PANEL";
            if (style is not ("PANEL" or "MESH")) throw new IOException("Unknown fence style.");
            for (int i = 0; i < count; i++) Span(primary, "fence-" + i, start + i * step, start + (i + 1) * step, y, style == "PANEL");
            if (style == "MESH")
            {
                // fence_geometry::WallRibbon: alternating U, model-height vertical strip,
                // with separate front/back normals and reversed winding.
                var vertices = new List<NativeViewerSurfaceVertex>();
                var indices = new List<uint>();
                for (int side = 0; side < 2; side++)
                for (int i = 0; i < count; i++)
                {
                    float z0 = start + i * step, z1 = z0 + step, u0 = i % 2, u1 = 1 - u0;
                    uint first = (uint)vertices.Count;
                    float nx = side == 0 ? 1 : -1;
                    vertices.Add(new(0, y, z0, u0, 1, TangentX: 0, NormalX: nx, NormalY: 0, TangentZ: 1));
                    vertices.Add(new(0, y + b.Extent.Y, z0, u0, 0, TangentX: 0, NormalX: nx, NormalY: 0, TangentZ: 1));
                    vertices.Add(new(0, y + b.Extent.Y, z1, u1, 0, TangentX: 0, NormalX: nx, NormalY: 0, TangentZ: 1));
                    vertices.Add(new(0, y, z1, u1, 1, TangentX: 0, NormalX: nx, NormalY: 0, TangentZ: 1));
                    if (side == 0) indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
                    else indices.AddRange([first, first + 2, first + 1, first, first + 3, first + 2]);
                }
                surfaces.Add(new(new("fence-ribbon", primary.Material, vertices, indices, NativeViewerSurfaceShaderProfile.Fence), primary.MaterialText));
            }
        }
        void Overhead(Appearance set)
        {
            var primary = set.Model("primary");
            var pillar = set.Model("pillar");
            var p = Bounds(pillar);
            float step = Positive(Number("SAMPLE_DISTANCE", 4), "Sample distance");
            int cadence = Count(draft.Family == "heating"
                ? MathF.Max(1, MathF.Floor(Number("PILLAR_DISTANCE", 16) / step))
                : Number("PILLAR_INTERVAL_COUNT", 4), "Pillar interval");
            int count = Count(MathF.Max(8, cadence * 3), "Pipe samples");
            // This specimen represents an elevated connection, not a free ground-level draw.
            // Native pipe pillars are authored downward from the centreline; expose at least
            // one full support height (or 3.5 m for short supports), then apply the definition's
            // height offset exactly as on an elevated connector. Stacks still descend by the
            // authored min Y and terminate in terrain, as pipe_geometry::BuildOverhead does.
            float supportHeight = Positive(-p.Min.Y, "Pillar downward extent");
            float specimenHeight = MathF.Max(3.5f, supportHeight);
            float length = count * step, y = Ground + specimenHeight + Number("VERTICAL_OFFSET", .38f);
            int stackLimit = Count(Number("PILLAR_STACK_LIMIT", 30), "Pillar stack limit");
            int counter = (int)Constant("PIPE_PILLAR_COUNTER_START", 0);
            void Stack(float z)
            {
                if (p.IsEmpty || y <= Ground) return;
                float height = Positive(-p.Min.Y, "Pillar downward extent");
                int pieces = Math.Min(stackLimit, Count((y - MathF.Max(Ground, Constant("PILLAR_FOOT_FLOOR", -1))) / height, "Pillar stack"));
                for (int j = 0; j < pieces; j++)
                    models.Add(pillar with { Id = "pillar-" + models.Count, Position = new(0, y - j * height, z) });
            }
            for (int i = 0; i < count; i++)
            {
                float start = -length / 2 + i * step;
                Span(primary, "pipe-" + i, start, start + step, y);
                if (counter < 1) { Stack(start); counter = cadence; }
                counter--;
            }
            if (y - Ground > Constant("STRUCTURE_FREE_ELEVATED_HEIGHT", 3)) Stack(length / 2);
        }
        void Pipe(Appearance? set)
        {
            bool plumbing = set == null;
            var primary = plumbing ? Select("plumbing", draft.Get("ALTERNATE_MODEL") != null ? "ALTERNATE_MODEL" : "PRIMARY_MODEL").Model("model") : set!.Model("primary");
            float step = Positive(Number("SAMPLE_DISTANCE", plumbing ? 2.8f : 4), "Sample distance");
            int count = Count(MathF.Max(12, MathF.Ceiling(32 / step)), "Pipe samples");
            float length = count * step, offset = Number("UNDERGROUND_OFFSET", -.9f), y = Ground + offset;
            for (int i = 0; i < count; i++) Span(primary, "buried-pipe-" + i, -length / 2 + i * step, -length / 2 + (i + 1) * step, y);
            bool portals = !plumbing || Constant("WATER_PORTALS", 0) != 0;
            float threshold = Number(draft.Family == "industrial_pipes" ? "PORTAL_MAX_DEPTH" : "PORTAL_TERRAIN_THRESHOLD", 1.5f);
            if (portals && -offset <= threshold)
            {
                var portal = plumbing ? Select("plumbing", "PORTAL_MODEL").Model("model") : set!.Model("portal");
                if (!Bounds(portal).IsEmpty)
                {
                    // Utility managers 7/14/16 have no electricity setback and face outward.
                    models.Add(portal with { Id = "portal-start", Position = new(0, y, -length / 2), Rotation = new(0, MathF.PI, 0) });
                    models.Add(portal with { Id = "portal-end", Position = new(0, y, length / 2) });
                }
            }
            if (plumbing && string.Equals(draft.Get("NETWORK_KIND"), "SEWAGE", StringComparison.OrdinalIgnoreCase))
            {
                var head = Select("plumbing", "SECONDARY_MODEL").Model("model");
                var pillar = Select("plumbing", "PILLAR_MODEL").Model("model");
                float height = Positive(Bounds(pillar).Extent.Y, "Sewage shaft height");
                int first = Math.Max(0, (int)Constant("SEWAGE_SHAFT_FIRST", 5));
                int interval = Count(Constant("SEWAGE_SHAFT_INTERVAL", 12), "Sewage shaft interval");
                // pipe_shafts: unobstructed terrain uses the head, not the road/footpath cap.
                for (int i = first; i < count; i += interval)
                {
                    float z = -length / 2 + (i + .5f) * step;
                    if (!Bounds(head).IsEmpty) models.Add(head with { Id = "shaft-head-" + i, Position = new(0, Ground, z) });
                    float q = MathF.Max(0, -offset / height), whole = MathF.Floor(q), rem = (q - whole) * height;
                    int pieces = Count(whole + 1, "Sewage shaft pieces");
                    float current = y + rem - height / 2;
                    for (int j = 0; j < pieces; j++, current += height)
                    {
                        if (j == 0 && rem <= 0) continue;
                        models.Add(pillar with { Id = "shaft-" + i + "-" + j,
                            Position = new(0, j == 0 ? current + height / 2 - rem / 2 : current, z),
                            AxisScale = new(1, j == 0 ? rem : 1, 1) });
                    }
                }
            }
        }
        void Conveyor()
        {
            var set = Select("conveyors", "CONVEYOR_MODEL", draft.Get("CONVEYOR_VARIANT"));
            var primary = set.Model("primary"); var secondary = set.Model("secondary"); var pillar = set.Model("pillar");
            var a = Bounds(primary); var b = Bounds(secondary); var p = Bounds(pillar);
            float repeat = Positive(a.Extent.Z, "Conveyor span length");
            bool bulk = string.Equals(draft.Get("TRANSPORT_FAMILY"), "BULK", StringComparison.OrdinalIgnoreCase);
            bool stretch = Constant(bulk ? "CONVEYOR_BULK_SINGLE_PILLAR" : "CONVEYOR_AGGREGATE_SINGLE_PILLAR", bulk ? 0 : 1) != 0;
            float endClearance = MathF.Max(0, Number("PILLAR_END_CLEARANCE", 10));
            float tip = MathF.Max(endClearance, b.IsEmpty ? 0 : b.Extent.Z);
            float length = 2 * repeat + 2 * tip;
            // Same authored support pivot and bulk/aggregate height handling as SupportedSpanScene.
            float attachment = p.Min.Y < 0 ? 0 : p.Max.Y;
            float supportHeight = Positive(attachment - p.Min.Y, "Conveyor pillar height");
            float scaleY = stretch ? Math.Clamp(repeat * .2f, 3, 6) / supportHeight : 1;
            float pillarY = Ground - p.Min.Y * scaleY;
            float y = pillarY + attachment * scaleY + Number("PILLAR_VERTICAL_OFFSET", .5f);
            if (tip > 0) Span(b.IsEmpty ? primary : secondary, "conveyor-start", -length / 2, -repeat, y);
            Span(primary, "conveyor-primary-0", -repeat, 0, y);
            Span(primary, "conveyor-primary-1", 0, repeat, y);
            if (tip > 0) Span(b.IsEmpty ? primary : secondary, "conveyor-end", repeat, length / 2, y);
            float anchorZ = p.Min.Z > 0 || p.Max.Z < 0 ? p.Center.Z : 0;
            for (int i = -1; i <= 1; i++)
                models.Add(pillar with { Id = "conveyor-pillar-" + (i + 1), Position = new(0, pillarY, i * repeat - anchorZ), AxisScale = new(1, scaleY, 1) });
        }
    }

    // Resolve through CatalogueFiles so Workshop/catalogue ownership, era fallbacks and
    // selected material variants are identical to the asset pickers.
    sealed class Appearance
    {
        readonly string folder, media;
        readonly JsonObject entry, appearance;
        internal string? Category => entry["category"]?.GetValue<string>();
        internal Appearance(string runtime, string catalogue, string reference, string era, string? variant)
        {
            var found = DefinitionPreviewAssets.Find(runtime, catalogue, reference) ?? throw new IOException("Missing catalogue asset: " + reference);
            folder = found.Owner;
            media = Path.Combine(Directory.GetParent(runtime)!.FullName, "media_soviet");
            var root = JsonNode.Parse(found.Entry.GetRawText())!.AsObject();
            entry = root["era"] is JsonObject eras ? (eras[era] ?? eras["default"] ?? eras["mid"])?.AsObject()
                ?? throw new IOException("No catalogue appearance for " + era) : root;
            appearance = string.IsNullOrEmpty(variant) ? entry : (entry["variants"] as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(v => v["id"]?.GetValue<string>() == variant) ?? throw new IOException("Unknown utility variant: " + variant);
        }
        internal NativeAssetModel Model(string role)
        {
            string mesh = (entry["models"]?[role] ?? entry["model"])?.GetValue<string>() ?? throw new IOException("Missing utility model: " + role);
            var binding = appearance["materials"]?[role] ?? entry["materials"]?[role] ?? appearance["material"] ?? entry["material"];
            string material = (binding is JsonValue ? binding.GetValue<string>() : binding?["material"]?.GetValue<string>())
                ?? throw new IOException("Missing utility material: " + role);
            string path = Configuration.Within(folder, material), text = File.ReadAllText(path);
            string tuningRole = entry["materials"]?[role] != null ? "materials." + role + "/material" : "/material";
            var tuning = CatalogueMaterialTuning.Records(appearance, tuningRole) ?? CatalogueMaterialTuning.Records(entry, tuningRole)
                ?? CatalogueMaterialTuning.Records(appearance, role) ?? CatalogueMaterialTuning.Records(entry, role);
            return new(role, Configuration.Within(folder, mesh), path, CatalogueMaterialBlocks.ApplyColours(text, tuning),
                NormalMaps: CatalogueMaterialTuning.NormalMaps(tuning, text, path, folder, media));
        }
    }
}
