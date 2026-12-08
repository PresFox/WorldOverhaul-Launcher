using System.Security.Cryptography;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal sealed record CatalogueNormalAdjustment(string Source, double Strength);

internal static class CatalogueNormalMap
{
    const string SurfaceSettings = "editor_normal_map";

    internal static byte[] ReadSource(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is < 128 or > 64 * 1024 * 1024)
            throw new InvalidDataException("Missing or oversized normal map: " + file.Name);
        return File.ReadAllBytes(file.FullName);
    }

    internal static byte[] Bake(byte[] original, double strength)
    {
        if (!double.IsFinite(strength) || strength is < 0 or > 2)
            throw new InvalidDataException("Bump strength must be between 0 and 2.");
        if (strength == 1) return original;
        var image = DdsImage.Decode(original, "original normal DDS");
        return ImportMaterials.EncodeNormalStrength(image, (float)strength);
    }

    internal static string OriginalName(byte[] original) =>
        "_editor/normals/" + Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant() + ".dds";

    internal static string SourceFor(SurfaceDraft draft) =>
        draft.OriginalNormalSource.Length > 0 && draft.BumpPath == draft.OriginalAppearance?.BumpPath
            ? draft.OriginalNormalSource : draft.BumpPath;

    internal static void ReadSurface(SurfaceDraft draft, JsonObject row, string folder)
    {
        if (row[SurfaceSettings] is not JsonObject saved) return;
        draft.BumpStrength = saved["strength"]?.GetValue<double>() ?? 1;
        draft.OriginalNormalSource = Configuration.Within(folder,
            saved["source"]?.GetValue<string>() ?? throw new InvalidDataException("Missing original normal-map reference."));
    }

    internal static void WriteSurface(SurfaceDraft draft, JsonObject row, string publication, string target)
    {
        string source = SourceFor(draft);
        if (draft.BumpStrength == 1 && source == draft.BumpPath)
        {
            row.Remove(SurfaceSettings);
            return;
        }
        byte[] original = ReadSource(source);
        if (draft.BumpStrength == 1)
            row.Remove(SurfaceSettings);
        else
        {
            string relative = OriginalName(original);
            string path = Configuration.Within(publication, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, original);
            row[SurfaceSettings] = new JsonObject { ["strength"] = draft.BumpStrength, ["source"] = relative };
        }
        File.WriteAllBytes(Configuration.Within(publication, target), Bake(original, draft.BumpStrength));
    }
}
