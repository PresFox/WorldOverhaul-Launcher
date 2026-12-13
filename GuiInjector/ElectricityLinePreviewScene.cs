using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed class ElectricityLineAppearance
{
    readonly string folder, media;
    readonly JsonObject appearance;
    internal JsonObject Entry { get; }
    internal bool Underground => Entry["category"]?.GetValue<string>() == "underground" || Entry["models"]?["cable"] != null;

    internal ElectricityLineAppearance(string runtime, string reference, string era, string? variant)
    {
        var found = DefinitionPreviewAssets.Find(runtime, "electricity", reference)
            ?? throw new IOException("Missing electricity catalogue asset: " + reference);
        folder = found.Owner;
        media = Path.Combine(Directory.GetParent(runtime)!.FullName, "media_soviet");
        var root = JsonNode.Parse(found.Entry.GetRawText())!.AsObject();
        Entry = root["era"] is JsonObject eras
            ? (eras[era] ?? eras["default"])?.AsObject() ?? throw new IOException("No electricity appearance for " + era)
            : root;
        appearance = Entry;
        if (!string.IsNullOrEmpty(variant))
            appearance = (Entry["variants"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(v => v["id"]?.GetValue<string>() == variant)
                ?? throw new IOException("Unknown electricity appearance: " + variant);
    }

    internal (string Path, string Text, JsonObject? Tuning) Material(string role)
    {
        var binding = appearance["materials"]?[role] ?? Entry["materials"]?[role];
        string relative = (binding is JsonValue ? binding.GetValue<string>() : binding?["material"]?.GetValue<string>())
            ?? throw new IOException("Missing electricity material: " + role);
        string path = Configuration.Within(folder, relative);
        var tuning = CatalogueMaterialTuning.Records(appearance, role) ?? CatalogueMaterialTuning.Records(Entry, role);
        return (path, CatalogueMaterialBlocks.ApplyColours(File.ReadAllText(path), tuning), tuning);
    }

    internal NativeAssetModel Model(string role)
    {
        string mesh = Configuration.Within(folder, Entry["models"]?[role]?.GetValue<string>()
            ?? throw new IOException("Missing electricity model: " + role));
        var material = Material(role);
        return new(role, mesh, material.Path, material.Text,
            NormalMaps: CatalogueMaterialTuning.NormalMaps(material.Tuning, material.Text, material.Path, folder, media));
    }
}

internal static class ElectricityLinePreviewScene
{
    internal static NativeAssetScene Build(DefinitionDraft draft, string era)
    {
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        string reference = draft.Get("ELECTRICITY_MODEL") ?? throw new IOException("Choose an electricity model.");
        var appearance = new ElectricityLineAppearance(runtime, reference, era, draft.Get("ELECTRICITY_VARIANT"));
        var entry = appearance.Entry;
        var models = new List<NativeAssetModel>();
        float Number(string key, float fallback)
        {
            string? value = draft.Get(key);
            if (value == null) return fallback;
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !float.IsFinite(number))
                throw new IOException("Invalid " + DefinitionDraft.Label(key));
            return number;
        }
        if (appearance.Underground)
        {
            var undergroundConstantsPath = Path.Combine(runtime, "config", "infrastructure", "builder_constants.ini");
            string undergroundConstants = File.Exists(undergroundConstantsPath) ? File.ReadAllText(undergroundConstantsPath) : "";
            string? setbackText = InfrastructureEdit.Value(undergroundConstants, "ELECTRICITY_UNDERGROUND_END_SETBACK");
            float setback = .3f;
            if (setbackText != null && (!float.TryParse(setbackText, NumberStyles.Float, CultureInfo.InvariantCulture, out setback) ||
                !float.IsFinite(setback) || setback <= 0))
                throw new IOException("Invalid electricity underground end setback.");
            return BuildUnderground(appearance, groundY: 10, undergroundOffset: Number("UNDERGROUND_OFFSET", -.9f),
                sampleDistance: Number("SAMPLE_DISTANCE", 2.5f), portalThreshold: Number("PORTAL_TERRAIN_THRESHOLD", 1.5f),
                endSetback: setback);
        }

        var pylon = appearance.Model("pylon");
        float baseY = CatalogueModelInfo.GroundedPreviewY(pylon.Model) ?? throw new IOException("Pylon model has no geometry.");
        float spacing = Number(draft.Get("PILLAR_DISTANCE")!=null?"PILLAR_DISTANCE":"PILLAR_SPACING", 25);
        if (spacing <= 0) throw new IOException("Pillar distance must be positive.");
        for (int i = 0; i < 3; i++)
            models.Add(pylon with { Id = "pylon-" + i, Position = new(0, baseY, (i - 1) * spacing) });

        // Same constants and sinusoidal profile as infrastructure electricity_geometry::EmitSpan.
        var constantsPath = Path.Combine(runtime, "config", "infrastructure", "builder_constants.ini");
        string constants = File.Exists(constantsPath) ? File.ReadAllText(constantsPath) : "";
        float Constant(string key, float fallback)
        {
            string? value = InfrastructureEdit.Value(constants, key);
            if (value == null) return fallback;
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !float.IsFinite(number) || number <= 0)
                throw new IOException("Invalid wire constant: " + key);
            return number;
        }
        bool highVoltage = draft.Flag("CATEGORY_") == "CATEGORY_ELECTRICITY_HIGH_VOLTAGE";
        float radius = Constant(highVoltage ? "HV_WIRE_RADIUS" : "LV_WIRE_RADIUS", highVoltage ? .05f : .02f);
        float divisor = Constant("WIRE_SAG_DIVISOR", 24);
        int sections = (int)Constant("WIRE_SAG_SECTIONS", 6), faces = (int)Constant("WIRE_FACES", 4);
        if (sections < 1 || sections > 1024 || faces < 3 || faces > 128) throw new IOException("Wire geometry constants are out of range.");
        var vertices = new List<NativeViewerSurfaceVertex>();
        var indices = new List<uint>();
        var attachments = entry["wire_attachments"] as JsonArray ?? throw new IOException("Missing wire attachments.");
        if (2L * attachments.Count * sections * faces * 6 > 3_000_000)
            throw new IOException("Wire geometry exceeds the native viewer's scene limit.");
        // Ordinary spans retain attachment order; wire_endpoint_order is only for connections to buildings.
        foreach (var attachment in attachments)
        {
            var point = new Vector3(attachment!["x"]!.GetValue<float>(), attachment["y"]!.GetValue<float>(), attachment["z"]!.GetValue<float>());
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)) throw new IOException("Invalid wire attachment.");
            for (int span = 0; span < 2; span++)
            for (int section = 0; section < sections; section++)
            for (int face = 0; face < faces; face++)
            {
                uint first = (uint)vertices.Count;
                void Vertex(int step, int corner, float u, float v)
                {
                    float t = (float)step / sections, angle = 2 * MathF.PI * corner / faces;
                    float nx = MathF.Sin(angle), ny = MathF.Cos(angle);
                    float sag = step == 0 || step == sections ? 0 : MathF.Sin(t * MathF.PI) * spacing / divisor;
                    vertices.Add(new(point.X + nx * radius, baseY + point.Y - sag + ny * radius,
                        (span - 1 + t) * spacing + point.Z, u, v,
                        TangentX: ny, NormalX: nx, NormalY: ny, TangentY: -nx));
                }
                Vertex(section, face, 0, 0); Vertex(section + 1, face, 0, 1);
                Vertex(section + 1, (face + 1) % faces, 1, 1); Vertex(section, (face + 1) % faces, 1, 0);
                indices.AddRange([first, first + 1, first + 2, first, first + 3, first + 2]);
            }
        }
        if (vertices.Count == 0) throw new IOException("The selected pylon has no wire attachments.");
        var wires = appearance.Material("wires");
        return new(models, [new(new("electricity-wires", wires.Path, vertices, indices, NativeViewerSurfaceShaderProfile.Wire), wires.Text)], ElectricityLine: true);
    }

    // A representative course using electricity_rules_core's terrain-relative clamp and
    // utility_blocks_core's cable joins/portal transforms. Both roles come from one appearance.
    // Keep authored origins: grounding either mesh independently disconnects the portal from its cable.
    internal static NativeAssetScene BuildUnderground(ElectricityLineAppearance appearance, float groundY = 0,
        float undergroundOffset = -.9f, float sampleDistance = 2.5f, float portalThreshold = 1.5f,
        float endSetback = .3f, float length = 30, bool includeEndPortal = true)
    {
        if (!appearance.Underground) throw new IOException("Choose an underground electricity appearance.");
        if (!float.IsFinite(groundY) || !float.IsFinite(undergroundOffset) || undergroundOffset >= 0 ||
            !float.IsFinite(sampleDistance) || sampleDistance <= 0 || !float.IsFinite(portalThreshold) || portalThreshold < 0 ||
            !float.IsFinite(endSetback) || endSetback <= 0 || !float.IsFinite(length) || length <= 2 * endSetback)
            throw new IOException("Invalid underground electricity specimen dimensions.");
        var cable = appearance.Model("cable");
        var bounds = NmfReader.Read(cable.Model).Bounds;
        if (bounds.IsEmpty || !float.IsFinite(bounds.Extent.Z) || bounds.Extent.Z <= 0)
            throw new IOException("Cable model has no longitudinal extent.");
        // A deeper definition still needs a visible surface connection in this specimen.
        // Keep ordinary native-depth courses flat; otherwise descend at a gentle 1:4 grade,
        // extending the specimen when needed to retain a substantial run at the authored depth.
        float endpointOffset = -undergroundOffset <= portalThreshold
            ? undergroundOffset : -MathF.Min(.9f, portalThreshold);
        float ramp = 4 * (endpointOffset - undergroundOffset);
        int rampCount = includeEndPortal ? 2 : 1;
        if (ramp > 0) length = MathF.Max(length, rampCount * ramp + 2 * endSetback + 10);
        float firstStation = endSetback;
        float lastStation = length - (includeEndPortal ? endSetback : 0);
        float countValue = MathF.Ceiling(length / sampleDistance);
        if (!float.IsFinite(countValue) || countValue > 1024)
            throw new IOException("Underground electricity specimen has too many samples.");
        int count = Math.Max(1, (int)countValue);
        float step = length / count;
        // Clip the course to its end setbacks. Small samples before the portal are dropped,
        // rather than producing reversed cable intervals or rejecting a valid sample distance.
        var stations = new SortedSet<float> { firstStation, lastStation };
        for (int i = 1; i < count; i++)
        {
            float station = i * step;
            if (station > firstStation && station < lastStation) stations.Add(station);
        }
        if (ramp > 0)
        {
            stations.Add(firstStation + ramp);
            if (includeEndPortal) stations.Add(lastStation - ramp);
        }
        float Height(float station)
        {
            if (ramp <= 0) return groundY + undergroundOffset;
            float descent = MathF.Min(1, (station - firstStation) / ramp);
            if (includeEndPortal) descent = MathF.Min(descent, (lastStation - station) / ramp);
            return groundY + endpointOffset + (undergroundOffset - endpointOffset) * descent;
        }
        var points = stations.ToArray();
        var models = new List<NativeAssetModel>();
        for (int i = 0; i + 1 < points.Length; i++)
        {
            float start = points[i], end = points[i + 1];
            float startY = Height(start), endY = Height(end);
            float dz = end - start, dy = endY - startY;
            if (dz <= 0) continue;
            // Native cable pieces are centred on each interval and stretched only along local Z.
            float spanLength = MathF.Sqrt(dz * dz + dy * dy);
            models.Add(cable with { Id = "cable-" + i,
                Position = new(0, (startY + endY) / 2, (start + end - length) / 2),
                Rotation = new(-MathF.Atan2(dy, dz), 0, 0),
                AxisScale = new(1, 1, spanLength / bounds.Extent.Z) });
        }
        var portal = appearance.Model("portal");
        models.Add(portal with { Id = "portal-start",
            Position = new(0, groundY + endpointOffset, firstStation - length / 2) });
        if (includeEndPortal)
            models.Add(portal with { Id = "portal-end",
                Position = new(0, groundY + endpointOffset, lastStation - length / 2),
                Rotation = new(0, MathF.PI, 0) });
        return new(models, ElectricityLine: true, UndergroundElectricityLine: true);
    }

}
