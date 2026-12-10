using System.Globalization;
using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class CatalogueModelInfo
{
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
