using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft
{
    const float CrossingRoadHalfWidth = 3.5f;
    const float CrossingHalfLength = 12f;
    const float CrossingPostStation = 3.2f;

    internal NativeAssetScene? RailCrossingScene(string era, bool closed, bool warningLights, int? flashPhase = null)
    {
        var view = Appearance(EffectiveEra(era));
        var parts = Catalogue.Parts(view);
        var pole = parts.FirstOrDefault(part => part.ModelKey == "pole_model");
        var barrier = parts.FirstOrDefault(part => part.ModelKey == "barrier_model");
        if (pole == null || barrier == null || !Exists(pole.Model) || !Exists(pole.Material) ||
            !Exists(barrier.Model) || !Exists(barrier.Material) || view["barrier"] is not JsonObject motion)
            return null;

        bool mirror = (bool?)view["mesh_load"]?["mirror_x"] ?? (bool?)view["mirror_x"] ?? false;
        var poleModel = CrossingModel(pole, "crossing_pole_near");
        var armModel = CrossingModel(barrier, "crossing_barrier_near");
        var poleBounds = NmfReader.Read(poleModel.Model).Bounds;
        var armBounds = NmfReader.Read(armModel.Model).Bounds;
        // The game measures the mirrored meshes before adding the authored bounds-centre offsets.
        var poleCenter = MirroredCenter(poleBounds.Center);
        var pivot = MirroredCenter(armBounds.Center) + CrossingVector(motion["pivot"], "barrier.pivot");
        var axis = CrossingVector(motion["axis"], "barrier.axis");
        float reach = armBounds.Max.Y - pivot.Y;
        float axisLength = axis.Length();
        if (!float.IsFinite(reach) || reach <= 0 || !float.IsFinite(axisLength) || axisLength == 0)
            throw new InvalidDataException("The barrier needs a valid axis and a hinge below the end of the arm.");

        float angle = CrossingNumber(motion[closed ? "closed_angle" : "open_angle"], "barrier angle");
        float inset = Math.Max(0, mirror ? poleBounds.Max.X : -poleBounds.Min.X);
        float postX = CrossingRoadHalfWidth + inset + .15f;
        float armScale = Math.Max(1f, postX / reach);
        if (armScale > 50)
            throw new InvalidDataException("The arm is too short to fit the crossing specimen.");

        var armRotation = Matrix4x4.CreateFromAxisAngle(axis / axisLength, angle);
        var scale = new Vector3(1, armScale, 1);
        var armPosition = pivot - Vector3.Transform(pivot * scale, armRotation);
        var models = new List<NativeAssetModel>();
        var lights = new List<NativeViewerBillboard>();
        float glow = CrossingNumber(view["glow"], "signal glow");
        for (int side = 0; side < 2; side++)
        {
            string end = side == 0 ? "near" : "far";
            float sign = side == 0 ? 1 : -1;
            var origin = new Vector3(sign * postX, CatalogueModelInfo.PreviewGroundElevation, -sign * CrossingPostStation);
            float yaw = side == 0 ? 0 : MathF.PI;
            var fixture = Matrix4x4.CreateRotationY(yaw);
            models.Add(poleModel with { Id = "crossing_pole_" + end, Position = ToViewer(origin), Rotation = new(0, yaw, 0) });
            models.Add(armModel with {
                Id = "crossing_barrier_" + end, Position = ToViewer(origin + Vector3.Transform(armPosition, fixture)),
                Rotation = CrossingEuler(armRotation * fixture), AxisScale = ToViewer(scale)
            });
            if (!closed || !warningLights || glow <= 0 || view["lights"] is not JsonArray lamps) continue;
            for (int index = 0; index < lamps.Count; index++)
            {
                if (lamps[index] is not JsonObject lamp ||
                    (string?)lamp["emissive"] is not {} texture || !Exists(texture)) continue;
                float phase = CrossingNumber(lamp["flash_phase"], "flash phase");
                if (phase != 0 && phase != 1 || flashPhase.HasValue && phase != flashPhase.Value) continue;
                var location = origin + Vector3.Transform(poleCenter + CrossingVector(lamp["offset"], "lamp offset"), fixture);
                if (lamp["world_offset_m"] != null) location += CrossingVector(lamp["world_offset_m"], "lamp world offset");
                float facing = yaw + CrossingNumber(lamp["yaw"], "lamp yaw");
                var direction = new NativeViewerVector(MathF.Sin(facing), 0, MathF.Cos(facing));
                lights.Add(new($"crossing_warning_{end}_{index}", Resolve(texture), ToViewer(location),
                    glow, glow, new(1, 1, 1), Pickable: false,
                    Style: NativeViewerBillboardStyle.SignalGlow, Facing: direction,
                    FlashPhase: flashPhase.HasValue ? null : (int)phase));
            }
        }

        AddCrossingSleepers(models);
        return new(models, Surfaces: CrossingSurfaces(), Lights: lights,
            FramingModels: ["crossing_pole_near", "crossing_pole_far", "crossing_barrier_near", "crossing_barrier_far"]);

        Vector3 MirroredCenter(Vector3 value) => mirror ? value with { X = -value.X } : value;

        NativeAssetModel CrossingModel(AssemblyPart part, string id)
        {
            string model = Resolve(part.Model!), material = Resolve(part.Material);
            string materialText = RoadText.BoundedText(material);
            var tuning = CatalogueMaterialTuning.Records(view, part.Role(view));
            return new(id, model, material, CatalogueMaterialBlocks.ApplyColours(materialText, tuning),
                NormalMaps: CatalogueMaterialTuning.NormalMaps(tuning, materialText, material, Folder, Media),
                MirrorX: mirror);
        }
    }

    string CrossingMedia(string file) => Path.Combine(Media, "paths", file);

    void AddCrossingSleepers(List<NativeAssetModel> models)
    {
        string model = CrossingMedia("podval_concrete_1.nmf");
        string material = CrossingMedia("railroad_podvaly_concrete.mtl");
        for (int station = -19; station <= 19; station++)
        {
            float x = station * .6f;
            if (Math.Abs(x) < CrossingRoadHalfWidth) continue;
            models.Add(new($"crossing_sleeper_{station}", model, material,
                Position: new(x, CatalogueModelInfo.PreviewGroundElevation + .06f, 0), Rotation: new(0, MathF.PI / 2, 0),
                Shader: NativeViewerModelShaderProfile.Sleeper));
        }
    }

    IReadOnlyList<NativeAssetSurface> CrossingSurfaces()
    {
        const float roadwayHeight = .16f;
        const float groundHeight = .018f;
        const float railHeight = .20f;
        const float railOffset = .75f;
        const float railHalfWidth = .039f;
        var result = new List<NativeAssetSurface>();
        string road = CrossingMedia("road1_lines.mtl");
        float w = CrossingRoadHalfWidth;
        float end = CrossingHalfLength;
        Deck("crossing_approach_near", road, -end, -2f, groundHeight, roadwayHeight);
        Deck("crossing_approach_far", road, 2f, end, roadwayHeight, groundHeight);
        // Keep a separate flangeway on each side of the inset crossing panels.
        string deck = CrossingMedia("road1_nolines.mtl");
        Panel("crossing_deck_near", deck, -2f, -railOffset - .075f);
        Panel("crossing_deck_center", deck, -railOffset + .075f, railOffset - .075f);
        Panel("crossing_deck_far", deck, railOffset + .075f, 2f);

        string ballast = CrossingMedia("railroad_gravel.mtl");
        Quad("crossing_ballast_left", ballast, new(-end, .035f, -1.65f), new(-w, .035f, -1.65f),
            new(-w, .035f, 1.65f), new(-end, .035f, 1.65f), Vector3.UnitY, NativeViewerSurfaceShaderProfile.RailBallast);
        Quad("crossing_ballast_right", ballast, new(w, .035f, -1.65f), new(end, .035f, -1.65f),
            new(end, .035f, 1.65f), new(w, .035f, 1.65f), Vector3.UnitY, NativeViewerSurfaceShaderProfile.RailBallast);

        string rail = CrossingMedia("railroad_rails.mtl");
        foreach (int side in new[] { -1, 1 })
        {
            float near = side * railOffset - railHalfWidth, far = side * railOffset + railHalfWidth;
            Quad($"crossing_rail_top_{side}", rail, new(-end, railHeight, near), new(end, railHeight, near),
                new(end, railHeight, far), new(-end, railHeight, far), Vector3.UnitY, NativeViewerSurfaceShaderProfile.RailTrack);
            Profile("near", near, side, -Vector3.UnitZ);
            Profile("far", far, side, Vector3.UnitZ);
        }
        return result;

        void Deck(string id, string material, float z0, float z1, float y0, float y1) =>
            Quad(id, material, new(-w, y0, z0), new(w, y0, z0), new(w, y1, z1), new(-w, y1, z1),
                Vector3.Normalize(new(0, z1 - z0, y0 - y1)), NativeViewerSurfaceShaderProfile.Road);

        void Panel(string id, string material, float z0, float z1) => Deck(id, material, z0, z1, roadwayHeight, roadwayHeight);

        void Profile(string face, float z, int side, Vector3 normal)
        {
            Vector3 a = new(-end, .08f, z), b = new(end, .08f, z);
            Vector3 c = new(end, railHeight, z), d = new(-end, railHeight, z);
            if (normal.Z > 0) (a, b, c, d) = (d, c, b, a);
            Quad($"crossing_rail_{face}_{side}", rail, a, b, c, d, normal, NativeViewerSurfaceShaderProfile.RailTrack);
        }

        void Quad(string id, string material, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal,
            NativeViewerSurfaceShaderProfile shader)
        {
            NativeViewerSurfaceVertex Vertex(Vector3 p, float u, float v) =>
                new(p.X, p.Y + CatalogueModelInfo.PreviewGroundElevation, p.Z, u, v,
                    NormalX: normal.X, NormalY: normal.Y, NormalZ: normal.Z);
            float repeat = shader == NativeViewerSurfaceShaderProfile.Road
                ? Vector3.Distance(b, c) / (2 * CrossingRoadHalfWidth) : Vector3.Distance(a, b) / 2;
            var vertices = shader == NativeViewerSurfaceShaderProfile.Road
                ? new[] { Vertex(a, 0, 0), Vertex(b, 1, 0), Vertex(c, 1, repeat), Vertex(d, 0, repeat) }
                : new[] { Vertex(a, 0, 0), Vertex(b, 0, repeat), Vertex(c, 1, repeat), Vertex(d, 1, 0) };
            result.Add(new(new(id, material, vertices, [0, 2, 1, 0, 3, 2], shader)));
        }
    }

    static Vector3 CrossingVector(JsonNode? node, string field)
    {
        if (node is not JsonArray { Count: 3 } components)
            throw new InvalidDataException($"{field} needs three coordinates.");
        return new(CrossingNumber(components[0], field), CrossingNumber(components[1], field), CrossingNumber(components[2], field));
    }

    static float CrossingNumber(JsonNode? node, string field)
    {
        if (node?.GetValueKind() == System.Text.Json.JsonValueKind.Number &&
            float.TryParse(node.ToJsonString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number) && float.IsFinite(number))
            return number;
        throw new InvalidDataException($"{field} needs a finite number.");
    }

    static NativeViewerVector ToViewer(Vector3 value) => new(value.X, value.Y, value.Z);

    // Viewer instance rotations apply X, Y, Z in that order. Convert the
    // authored arbitrary hinge axis after composing the opposing fixture yaw.
    static NativeViewerVector CrossingEuler(Matrix4x4 rotation)
    {
        float y = MathF.Asin(Math.Clamp(-rotation.M13, -1, 1));
        return Math.Abs(MathF.Cos(y)) > .0001f
            ? new(MathF.Atan2(rotation.M23, rotation.M33), y, MathF.Atan2(rotation.M12, rotation.M11))
            : new(0, y, MathF.Atan2(-rotation.M21, rotation.M22));
    }
}
