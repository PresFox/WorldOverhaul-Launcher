using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal static class ElectricityLinePreviewScene
{
    internal static NativeAssetScene Build(DefinitionDraft draft, string era)
    {
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        string reference = draft.Get("ELECTRICITY_MODEL") ?? throw new IOException("Choose an electricity model.");
        var found = DefinitionPreviewAssets.Find(runtime, "electricity", reference)
            ?? throw new IOException("Missing electricity catalogue asset: " + reference);
        var entry = JsonNode.Parse(found.Entry.GetRawText())!.AsObject();
        if (entry["era"] is JsonObject eras)
            entry = (eras[era] ?? eras["default"])?.AsObject() ?? throw new IOException("No electricity appearance for " + era);
        var appearance = entry;
        if (draft.Get("ELECTRICITY_VARIANT") is { Length: > 0 } variant)
            appearance = (entry["variants"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(v => v["id"]?.GetValue<string>() == variant)
                ?? throw new IOException("Unknown electricity appearance: " + variant);
        var models = new List<NativeAssetModel>();
        (string Path, string Text, JsonObject? Tuning) Material(string role)
        {
            var binding = appearance["materials"]?[role] ?? entry["materials"]?[role];
            string relative = (binding is JsonValue ? binding.GetValue<string>() : binding?["material"]?.GetValue<string>())
                ?? throw new IOException("Missing electricity material: " + role);
            string path = Configuration.Within(found.Owner, relative);
            var tuning = CatalogueMaterialTuning.Records(appearance, role) ?? CatalogueMaterialTuning.Records(entry, role);
            return (path, CatalogueMaterialBlocks.ApplyColours(File.ReadAllText(path), tuning), tuning);
        }
        NativeAssetModel Model(string role)
        {
            string mesh = Configuration.Within(found.Owner, entry["models"]?[role]?.GetValue<string>()
                ?? throw new IOException("Missing electricity model: " + role));
            var material = Material(role);
            return new(role, mesh, material.Path, material.Text,
                NormalMaps: CatalogueMaterialTuning.NormalMaps(material.Tuning, material.Text, material.Path,
                    found.Owner, Path.Combine(Directory.GetParent(runtime)!.FullName, "media_soviet")));
        }
        float Number(string key, float fallback)
        {
            string? value = draft.Get(key);
            if (value == null) return fallback;
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !float.IsFinite(number))
                throw new IOException("Invalid " + DefinitionDraft.Label(key));
            return number;
        }
        if (entry["category"]?.GetValue<string>() == "underground" || entry["models"]?["cable"] != null)
        {
            // An exposed specimen keeps buried cable and portal roles visible above the viewer ground.
            var cable = Model("cable");
            var bounds = NmfReader.Read(cable.Model).Bounds;
            if (bounds.IsEmpty || bounds.Extent.Z <= 0) throw new IOException("Cable model has no longitudinal extent.");
            float length = bounds.Extent.Z;
            const int count = 6;
            float y = CatalogueModelInfo.GroundedPreviewY(cable.Model)!.Value;
            for (int i = 0; i < count; i++)
                models.Add(cable with { Id = "cable-" + i, Position = new(0, y, (i - count / 2f) * length - bounds.Min.Z) });
            foreach (var role in entry["models"]!.AsObject().Select(p => p.Key).Where(r => r != "cable"))
            {
                var part = Model(role);
                if (CatalogueModelInfo.GroundedPreviewY(part.Model) is not { } ground) continue;
                models.Add(part with { Id = role + "-start", Position = new(0, ground, -count * length / 2) });
                models.Add(part with { Id = role + "-end", Position = new(0, ground, count * length / 2), Rotation = new(0, MathF.PI, 0) });
            }
            return new(models, ElectricityLine: true);
        }

        var pylon = Model("pylon");
        float baseY = CatalogueModelInfo.GroundedPreviewY(pylon.Model) ?? throw new IOException("Pylon model has no geometry.");
        float spacing = Number("PILLAR_DISTANCE", 25);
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
        var wires = Material("wires");
        return new(models, [new(new("electricity-wires", wires.Path, vertices, indices, NativeViewerSurfaceShaderProfile.Wire), wires.Text)], ElectricityLine: true);
    }
}
