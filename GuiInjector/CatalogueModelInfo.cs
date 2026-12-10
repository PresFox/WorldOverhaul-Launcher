using System.Globalization;
using System.Numerics;
using System.Collections.Concurrent;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class CatalogueModelInfo
{
    internal const float PreviewGroundElevation = 10f;
    static readonly ConcurrentDictionary<(string Path, long Size, long Stamp), float?> previewBase = new();

    // Isolated catalogue parts can be authored relative to the deck or ground above them.
    // Only the viewer instance moves. The NMF keeps its placement origin.
    internal static float? GroundedPreviewY(string path)
    {
        var file = new FileInfo(path);
        return previewBase.GetOrAdd((file.FullName, file.Length, file.LastWriteTimeUtc.Ticks), key =>
        {
            var bounds = NmfReader.Read(key.Path).Bounds;
            if (bounds.IsEmpty) return null;
            if (!float.IsFinite(bounds.Min.Y)) throw new IOException("Model has no finite preview bounds: " + key.Path);
            return PreviewGroundElevation - bounds.Min.Y;
        });
    }

    internal static string Dimensions(Vector3 extent) =>
        $"{extent.X:0.###} × {extent.Y:0.###} × {extent.Z:0.###} m";

    internal static (string Dimensions, string Triangles) Read(string? modelPath)
    {
        if (!File.Exists(modelPath)) return ("—", "—");
        try
        {
            var model = NmfReader.Read(modelPath);
            long triangles = model.Meshes.Sum(mesh => (long)mesh.TriangleCount);
            return (model.Bounds.IsEmpty ? "—" : Dimensions(model.Bounds.Extent),
                triangles.ToString(CultureInfo.CurrentCulture));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // The preview reports the load error. Keep the row selectable so its model can be replaced.
            return ("—", "—");
        }
    }
}
