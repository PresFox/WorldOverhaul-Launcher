using System.Text;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>The files a conversion produced: the model, its material file and any textures written.</summary>
public sealed record ConversionResult(string NmfPath, string MtlPath, IReadOnlyList<string> TexturePaths, IReadOnlyList<string> Warnings)
{
    public IReadOnlyList<string> AnimationPaths { get; init; } = [];
}

/// <summary>Compatibility facade over the shared model importer and building-specific installation.</summary>
public static class ModelConverter
{
    public static bool IsConvertible(string path) =>
        path != null && Path.GetExtension(path).ToLowerInvariant() is ".obj" or ".gltf" or ".glb";

    /// <summary>The single convertible model (<c>.obj</c>, <c>.gltf</c> or <c>.glb</c>) in
    /// <paramref name="folder"/>, or null when there is not exactly one. Used to detect a folder that
    /// "converts on open".</summary>
    public static string? SingleConvertibleModel(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!Directory.Exists(folder)) return null;
        var models = Directory.GetFiles(folder).Where(IsConvertible).ToArray();
        return models.Length == 1 ? models[0] : null;
    }

    /// <summary>Noninteractive entry to the same import pipeline. Unsupported animation requires
    /// the shared dialog so the user can explicitly choose what to omit.</summary>
    public static ConversionResult Convert(string modelPath, string buildingFolder, string mediaRoot,
        Func<string, bool>? confirmReplace = null, Func<string, RgbaImage?>? decodeImage = null,
        Func<byte[], RgbaImage?>? decodeBytes = null)
    {
        var session = ModelImportSession.Open(modelPath, decodeImage, decodeBytes);
        var unsupported = session.Animations.Where(clip => !clip.IsSupported).ToArray();
        if (unsupported.Length > 0)
            throw new InvalidDataException("This model has unsupported animations. Use Import model to review them before conversion: " +
                string.Join("; ", unsupported.Select(clip => clip.Name + ": " + string.Join(", ", clip.UnsupportedReasons))));
        using var imported = session.Export(session.Animations.Select(clip => clip.Index).ToArray());
        return InstallBuilding(imported, buildingFolder, mediaRoot, confirmReplace);
    }

    public static ConversionResult ConvertObj(string objPath, string buildingFolder, string mediaRoot,
        Func<string, bool>? confirmReplace = null, Func<string, RgbaImage?>? decodeImage = null) =>
        Convert(objPath, buildingFolder, mediaRoot, confirmReplace, decodeImage);

    public static ConversionResult ConvertGltf(string gltfPath, string buildingFolder, string mediaRoot,
        Func<string, bool>? confirmReplace = null, Func<string, RgbaImage?>? decodeImage = null,
        Func<byte[], RgbaImage?>? decodeBytes = null) =>
        Convert(gltfPath, buildingFolder, mediaRoot, confirmReplace, decodeImage, decodeBytes);

    /// <summary>Building-specific installation is separate from reusable model conversion.</summary>
    public static ConversionResult InstallBuilding(ModelImportFiles imported, string buildingFolder,
        string mediaRoot, Func<string, bool>? confirmReplace = null)
    {
        string folder = Path.GetFullPath(buildingFolder);
        RefuseNativeFolder(folder, mediaRoot);
        string modelName = Path.GetFileName(imported.ModelPath);
        if (File.Exists(Path.Combine(folder, modelName)) && confirmReplace?.Invoke(modelName) == false)
            throw new InvalidOperationException("cancelled");
        var result = imported.CopyTo(folder, overwrite: true);
        SetBuildingModel(folder, result.NmfPath, result.MtlPath);
        return result;
    }

    internal static void SetBuildingModel(string folder, string model, string material)
    {
        string modelName = Path.GetFileName(model);
        string renderconfigPath = Path.Combine(folder, "renderconfig.ini");
        string renderconfig = File.Exists(renderconfigPath) ? File.ReadAllText(renderconfigPath)
            : RenderConfigTemplate(Path.GetFileNameWithoutExtension(modelName));
        renderconfig = RewriteRenderConfig(renderconfig, modelName, Path.GetFileName(material));
        AtomicFile.Save(renderconfigPath, Encoding.UTF8.GetBytes(renderconfig), null);
    }

    /// <summary>A material name as a DDS file stem: anything Windows refuses in a file name, and
    /// whitespace (the MTL's <c>$TEXTURE</c> line is split on it), becomes an underscore.</summary>
    internal static string SafeFileStem(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        string stem = new string(chars).Trim('_', '.');
        return stem.Length > 0 ? stem : "material";
    }

    /// <summary>The Wavefront MTL's <c>map_Kd</c> as exporters write it: relative to the OBJ's folder
    /// or absolute (Blender's default); a path that does not resolve is retried by its file name
    /// beside the OBJ. Reads only; the write side stays guarded by <see cref="PathGuard"/>.</summary>
    internal static string? FindTexture(string reference, string objFolder)
    {
        string candidate;
        try { candidate = Path.GetFullPath(Path.IsPathRooted(reference) ? reference : Path.Combine(objFolder, reference)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { candidate = ""; }
        if (candidate.Length > 0 && File.Exists(candidate)) return candidate;
        string beside = Path.Combine(objFolder, Path.GetFileName(reference.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
        return File.Exists(beside) ? beside : null;
    }

    internal static (string Texture, bool BesideMtl) TextureReference(string destination, string mediaRoot)
    {
        string root = Path.GetFullPath(mediaRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(destination);
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? (Path.GetRelativePath(root, full).Replace('\\', '/'), false)
            : (Path.GetFileName(full), true);
    }

    static void RefuseNativeFolder(string folder, string mediaRoot)
    {
        string buildingsRoot = Path.GetFullPath(Path.Combine(mediaRoot, "buildings"));
        if (folder.Equals(buildingsRoot, StringComparison.OrdinalIgnoreCase)
            || folder.StartsWith(buildingsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("native buildings cannot be converted: " + folder);
    }

    /// <summary>The game material file a conversion writes beside <c>&lt;stem&gt;.nmf</c>.</summary>
    public static string GameMaterialName(string stem) => stem + ".nmf.mtl";

    internal static string RenderConfigTemplate(string stem) => string.Join("\r\n", new[]
    {
        "$TYPE_WORKSHOP",
        $"MODEL {stem}.nmf",
        $"MATERIAL {GameMaterialName(stem)}",
        "LIFE 3800.0",
        "EXPLOSION_GROUP 0",
        "DERBIS_FALLING_FX buildingfall1 1.000000",
        "DERBIS_FALLED_FX buildingfall2 1.400000",
        "DERBIS_FALLED_SFX collapse",
        "DERBIS_NUM 0",
        "DERBIS_FALLING_FX_MAXTIME 3.000000",
        "DERBIS_SCALE 1.400000",
        "DERBIS_MESH buildings/buildingwreck1.nmf buildings/buildingwreck.mtl",
        "DERBIS_MESH buildings/buildingwreck2.nmf buildings/buildingwreck.mtl",
        "DERBIS_MESH buildings/buildingwreck3.nmf buildings/buildingwreck.mtl",
        "END",
    }) + "\r\n";

    /// <summary>Rewrites only MODEL and MATERIAL, keeping every other line byte for byte; a missing
    /// key is inserted after the first line. The existing line endings are preserved.</summary>
    internal static string RewriteRenderConfig(string text, string model, string material)
    {
        bool crlf = text.Contains("\r\n");
        string eol = crlf ? "\r\n" : "\n";
        var raw = text.Split('\n');
        bool trailing = raw.Length > 0 && raw[^1].Length == 0;
        int count = trailing ? raw.Length - 1 : raw.Length;

        bool sawModel = false, sawMaterial = false;
        var result = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            string line = raw[i].TrimEnd('\r');
            var fields = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 2)
            {
                if (fields[0].Equals("MODEL", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add("MODEL " + model);
                    sawModel = true;
                    continue;
                }
                if (fields[0].Equals("MATERIAL", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add("MATERIAL " + material);
                    sawMaterial = true;
                    continue;
                }
            }
            result.Add(line);
        }

        if (!sawModel || !sawMaterial)
        {
            var inserted = new List<string>();
            if (!sawModel) inserted.Add("MODEL " + model);
            if (!sawMaterial) inserted.Add("MATERIAL " + material);
            result.InsertRange(1, inserted);
        }
        return string.Join(eol, result) + (trailing ? eol : "");
    }
}
