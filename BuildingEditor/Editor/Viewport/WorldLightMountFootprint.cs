using System.Numerics;
using System.Runtime.CompilerServices;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Viewport;

internal static class WorldLightMountFootprint
{
    // Keep only the contact outline for the lifetime of the loaded catalogue.
    sealed record Contact(Vector3[] Hull, string Error);
    static readonly ConditionalWeakTable<WorldLightVariant, Contact> Cache = new();

    /// <summary>The shared, read-only outline winds around the outward normal in fixture space.</summary>
    internal static bool TryGet(WorldLightFixture fixture, WorldLightEra era,
        out Vector3[] hull, out Vector3 normal, out string error)
    {
        // The catalogue attachment plane passes through the mount origin.
        normal = fixture.Surface == WorldLightSurface.Wall ? Vector3.UnitZ : Vector3.UnitY;
        if (fixture.GetVariant(era) is not { Parts.Count: > 0 } variant)
        {
            hull = [];
            error = "No mounting part is available for this era.";
            return false;
        }

        if (!Cache.TryGetValue(variant, out var contact))
        {
            var axis = normal;
            contact = Cache.GetValue(variant, model => Read(model, axis));
        }
        hull = contact.Hull;
        error = contact.Error;
        return hull.Length >= 3;
    }

    static Contact Read(WorldLightVariant variant, Vector3 normal)
    {
        SceneModel model;
        try { model = NmfReader.Read(variant.ModelPath); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return new([], "Cannot read the fixture base. " + ex.Message);
        }

        // Only the root touches the building. NmfReader suffixes each draw group
        // of a multi-group node with #1, #2, etc. Ignore unreferenced vertices.
        string root = variant.Parts[0].Node;
        var points = new HashSet<Vector3>();
        foreach (var mesh in model.Meshes)
        {
            if (mesh.Name != root && !mesh.Name.StartsWith(root + "#", StringComparison.Ordinal)) continue;
            foreach (var index in mesh.Indices)
            {
                var vertex = mesh.Positions[index];
                float depth = Vector3.Dot(vertex, normal);
                if (MathF.Abs(depth) <= .0001f) points.Add(vertex - depth * normal);
            }
        }

        // Monotone chain on the contact plane, enclosing all feet of a split base.
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ThenBy(p => p.Z).ToArray();
        var hull = new List<Vector3>();
        AddHalf(sorted);
        AddHalf(sorted.Reverse());
        return hull.Count < 3
            ? new([], "The fixture has no flat base on its mounting plane.")
            : new(hull.ToArray(), "");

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
