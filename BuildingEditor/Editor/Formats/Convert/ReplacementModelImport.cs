namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>Prepares a catalogue model and its materials in a private folder.
/// The receiving editor owns the returned files until Save or Cancel.</summary>
public static partial class ReplacementModelImport
{
    public static ModelImportFiles Stage(string modelPath, string? materialPath = null,
        Func<string, RgbaImage?>? decodeImage = null, Func<byte[], RgbaImage?>? decodeBytes = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string path = Path.GetFullPath(modelPath);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".nmf" or ".obj" or ".glb"))
            throw new InvalidDataException("Choose an NMF, OBJ or GLB model.");
        if (materialPath != null && !Path.GetExtension(materialPath).Equals(".mtl", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose an MTL material file.");
        if (extension == ".nmf") return StageNative(path, materialPath, token);
        if (extension == ".glb" && materialPath != null)
            throw new InvalidDataException("A GLB uses the material stored in the model.");
        if (decodeImage == null && decodeBytes == null)
            decodeBytes = bytes => PngImage.Decode(bytes,"imported texture");
        var session = ModelImportSession.OpenReplacement(path, decodeImage, decodeBytes, materialPath, token);
        return session.Export([], cancellationToken: token);
    }

    // Native material names are 47 bytes plus a terminator. Keep the MTL
    // directives and NMF names identical even after shortening or sanitizing.
    internal static IReadOnlyList<string> SlotNames(IReadOnlyList<string> source, List<string> warnings)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>(source.Count);
        foreach (string original in source)
        {
            string stem = new(original.Trim().Select(c =>
                char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_').ToArray());
            if (stem.Length == 0) stem = "Material" + (names.Count + 1);
            if (stem.Length > 47) stem = stem[..47];
            string name = stem;
            for (int n = 2; !used.Add(name); n++)
            {
                string suffix = "_" + n;
                name = stem[..Math.Min(stem.Length,47 - suffix.Length)] + suffix;
            }
            if (name != original) warnings.Add($"Material '{original}' is stored as '{name}' in the NMF and MTL.");
            names.Add(name);
        }
        return names;
    }
}
