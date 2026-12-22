using System.Numerics;
using System.Runtime.CompilerServices;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Viewport;

internal static class WorldLightMountFootprint
{
    // Keep the contact outline and unique points per part, without retaining the NMF.
    sealed record Contact(Vector3[] Hull, string Error, Dictionary<string, HashSet<Vector3>>? Parts = null);
    static readonly ConditionalWeakTable<WorldLightVariant, Contact> Cache = new();

    /// <summary>The shared, read-only outline winds around the outward normal in fixture space.</summary>
    internal static bool TryGet(WorldLightFixture fixture, WorldLightEra era,
        out Vector3[] hull, out Vector3 normal, out string error)
    {
        normal = Vector3.UnitY;
        if (fixture.Size == WorldLightSize.Bulb)
        {
            hull = [Vector3.Zero];
            error = "";
            return true;
        }
        if (fixture.GetVariant(era) is not { Parts.Count: > 0 } variant)
        {
            hull = [];
            error = "No mounting part is available for this era.";
            return false;
        }

        normal = variant.MountNormal;
        var contact = Cache.GetValue(variant, Read);
        hull = contact.Hull;
        error = contact.Error;
        return contact.Error.Length == 0;
    }

    static Contact Read(WorldLightVariant variant)
    {
        SceneModel model;
        try { model = NmfReader.Read(variant.ModelPath); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return new([], "Cannot read the fixture base. " + ex.Message);
        }

        // A plate may be on any stationary node. NmfReader suffixes each draw
        // group with #1, #2, etc. Ignore unreferenced vertices.
        var normal = variant.MountNormal;
        var points = new HashSet<Vector3>();
        var parts = variant.Parts.ToDictionary(p => p.Node, _ => new HashSet<Vector3>());
        foreach (var mesh in model.Meshes)
        {
            string node = mesh.Name.Split('#', 2)[0];
            if (!parts.TryGetValue(node, out var vertices)) continue;
            foreach (var index in mesh.Indices)
            {
                var vertex = mesh.Positions[index];
                if (!vertices.Add(vertex) || node != variant.MountingNode) continue;
                float depth = Vector3.Dot(vertex - variant.MountPoint, normal);
                if (MathF.Abs(depth) <= .0001f) points.Add(vertex - depth * normal);
            }
        }

        // Free-standing poles have no plate. Their foot still needs a ground contact.
        if (variant.MountingNode == null) return new([variant.MountPoint], "", parts);
        var hull = Outline(points, normal);
        return hull.Length < 3
            ? new([], "The fixture has no flat base on its mounting plane.")
            : new(hull, "", parts);
    }

    // Enclose the whole posed fixture in screen space, including its swivel and head.
    internal static Vector3[] ProjectOutline(BuildingViewport view, WorldLightVariant variant, WorldLightLamp lamp)
    {
        if (!Cache.TryGetValue(variant, out var contact) || contact.Parts is not { } parts) return [];
        var mount = WorldLightMountPlacement.MountRotation(lamp.Rotation) * Matrix4x4.CreateTranslation(lamp.Position);
        var turn = WorldLightBeam.HeldTurn(variant, lamp);
        var poses = new Dictionary<string, Matrix4x4>();
        var pixels = new List<Vector3>();
        var size = view.Bounds.Size;
        foreach (var part in variant.Parts)
        {
            var pose = part.Parent == null ? mount : poses[part.Parent];
            if (part.Motion is { } motion) pose = WorldLightBeam.PartRotation(motion, turn) * pose;
            poses[part.Node] = pose;
            var matrix = pose * view.DisplayProjection;
            foreach (var vertex in parts[part.Node])
                if (Project.ToScreen(vertex, matrix, (float)size.Width, (float)size.Height, view.UsesGameRenderer) is { } p)
                    pixels.Add(new(p, 0));
        }
        return Outline(pixels, Vector3.UnitZ);
    }

    // Monotone chain on either the contact plane or the screen.
    static Vector3[] Outline(IEnumerable<Vector3> points, Vector3 normal)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ThenBy(p => p.Z).ToArray();
        var hull = new List<Vector3>();
        AddHalf(sorted);
        AddHalf(sorted.Reverse());
        return hull.ToArray();

        void AddHalf(IEnumerable<Vector3> vertices)
        {
            int start = hull.Count;
            foreach (var p in vertices)
            {
                while (hull.Count >= start + 2 &&
                       Vector3.Dot(Vector3.Cross(hull[^1] - hull[^2], p - hull[^2]), normal) <= 0)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            if (hull.Count > start) hull.RemoveAt(hull.Count - 1); // The next half starts here.
        }
    }
}
