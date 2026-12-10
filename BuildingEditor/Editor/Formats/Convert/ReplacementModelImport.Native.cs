using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

public static partial class ReplacementModelImport
{
    // Match the native aliases without losing texture slots, no-mipmap flags or comments.
    static readonly Regex NativeTexture = new(
        """^(?<head>\s*\$(?<kind>TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL)?)\s+(?<slot>\d+)\s+)(?<file>"[^"]+"|[^#;"]+?)(?<tail>\s*(?:(?:[;#]|//).*)?)$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex NativeHeading = new(
        """^\s*\$SUBMATERIAL\s+(?:"(?<name>[^"]+)"|(?<name>[^;#"]+?))\s*(?:(?:[;#]|//).*)?$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static ModelImportFiles StageNative(string path, string? materialPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        byte[] mesh = ReadNativeFile(path, NmfReader.MaxFileBytes);
        var model = NmfReader.Read(mesh, path);
        var names = model.MaterialNames;
        if (model.Meshes.Count == 0 || model.Bounds.IsEmpty || model.Meshes.All(m => m.TriangleCount == 0))
            throw new InvalidDataException("This NMF has no drawable model.");
        if (names.Count == 0 || names.Any(n => string.IsNullOrWhiteSpace(n) || n.Any(char.IsControl) || n.IndexOfAny(['#',';','"']) >= 0)
            || model.Meshes.SelectMany(m => m.Ranges).Any(r => r.MaterialIndex >= names.Count))
            throw new InvalidDataException("The NMF does not contain usable material slot names for its geometry.");

        string stem = ModelImportSession.FileStem(Path.GetFileNameWithoutExtension(path));
        string modelName = stem + ".nmf", mtlName = stem + ".mtl";
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [modelName] = mesh };
        var missing = new List<int>();
        var warnings = new List<string>();
        string text;
        if (string.IsNullOrWhiteSpace(materialPath))
        {
            text = MtlWriter.Write(names.Distinct(StringComparer.Ordinal).Select(n => (n, "blankdiffuse.dds")).ToArray());
            missing.AddRange(Enumerable.Range(0, names.Count));
        }
        else
        {
            if (!Path.GetExtension(materialPath).Equals(".mtl", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a game MTL for this NMF.");
            text = NativeMaterialText(materialPath, names, files, missing, warnings, token);
        }
        files[mtlName] = Encoding.UTF8.GetBytes(text);
        return ModelImportFiles.Stage(modelName, mtlName, files, [], warnings, token, missing, wasConverted: false);
    }

    static byte[] ReadNativeFile(string path, long limit)
    {
        using var input = File.OpenRead(path);
        if (input.Length > limit) throw new InvalidDataException($"{Path.GetFileName(path)} exceeds the {limit / (1024 * 1024)} MiB limit.");
        var bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        return bytes;
    }

    static string NativeMaterialText(string path, IReadOnlyList<string> names, Dictionary<string, byte[]> files,
        List<int> missing, List<string> warnings, CancellationToken token)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var blocks = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string>? current = null, first = null;
        var prefix = new List<string>();
        using var reader = new StreamReader(new MemoryStream(ReadNativeFile(path, 2 * 1024 * 1024)), Encoding.UTF8, true);
        while (reader.ReadLine() is {} line)
        {
            var trimmed = line.TrimStart();
            var keyword = trimmed.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.Equals(keyword, "$SUBMATERIAL", StringComparison.OrdinalIgnoreCase))
            {
                var heading = NativeHeading.Match(line);
                if (!heading.Success) throw new InvalidDataException("A game MTL submaterial needs a name.");
                current = [];
                first ??= current;
                blocks.TryAdd(heading.Groups["name"].Value, current); // C3D selects the first matching block.
            }
            else if (string.Equals(keyword, "$END", StringComparison.OrdinalIgnoreCase)) break;
            else if (current != null) current.Add(line);
            else if (first == null) prefix.Add(line);
        }
        if (first == null) throw new InvalidDataException("The selected game MTL has no $SUBMATERIAL block.");
        var paths = new Dictionary<string, string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var staged = new Dictionary<List<string>, (string Text, bool HasDiffuse)>();
        long total = 0;
        string Local(string reference)
        {
            string source = PathGuard.Within(folder, reference.Replace('\\','/'));
            if (paths.TryGetValue(source, out string? previous)) return previous;
            byte[] dds = ReadNativeFile(source, 64L * 1024 * 1024);
            // Staging is byte-preserving, including formats such as BC7 which
            // the GPU can sample but the editor's CPU thumbnail cannot decode.
            if (dds.Length <= DdsImage.HeaderBytes || !dds.AsSpan(0,4).SequenceEqual("DDS "u8) ||
                BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(4)) != 124 ||
                BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(76)) != 32 ||
                BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(12)) == 0 ||
                BinaryPrimitives.ReadUInt32LittleEndian(dds.AsSpan(16)) == 0 ||
                dds.AsSpan(84,4).SequenceEqual("DX10"u8) && dds.Length <= DdsImage.HeaderBytes + 20)
                throw new InvalidDataException($"Invalid DDS texture: {reference}");
            ModelTextureAspect.Validate(BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16)),
                BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12)));
            string output = NativeTextureName(source, dds, files);
            if (!files.ContainsKey(output))
            {
                total += dds.Length;
                if (total > 256L * 1024 * 1024) throw new InvalidDataException("The imported material exceeds the 256 MiB texture budget.");
                files.Add(output, dds);
            }
            paths.Add(source, output);
            return output;
        }

        (string Text, bool HasDiffuse) StageBlock(List<string> lines, string name)
        {
            bool foundDiffuse = false, hasDiffuseColour = false;
            var body = new StringBuilder();
            var slots = new HashSet<int>();
            foreach (string line in lines)
            {
                token.ThrowIfCancellationRequested();
                if (!line.TrimStart().StartsWith("$TEXTURE", StringComparison.OrdinalIgnoreCase))
                {
                    if (line.TrimStart().StartsWith("$DIFFUSECOLOR", StringComparison.OrdinalIgnoreCase))
                    {
                        var colour = MtlMaterials.Parse("$SUBMATERIAL colour\n" + line + "\n$END").Single().DiffuseColor;
                        if (colour is {} c && float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(c.Z) && float.IsFinite(c.W))
                            hasDiffuseColour = true;
                        else throw new InvalidDataException($"Invalid diffuse colour in submaterial {name}.");
                    }
                    body.AppendLine(line);
                    continue;
                }
                var match = NativeTexture.Match(line);
                if (!match.Success || !int.TryParse(match.Groups["slot"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int slot) || !slots.Add(slot))
                    throw new InvalidDataException($"Invalid or repeated texture slot in submaterial {name}: {line.Trim()}");
                string reference = match.Groups["file"].Value.Trim().Trim('"');
                string kind = match.Groups["kind"].Value;
                string result = match.Groups["head"].Value + match.Groups["file"].Value;
                // Native material consumers do not all parse trailing comments.
                // Keep them on their own line so none becomes part of a DDS path.
                string comment = match.Groups["tail"].Value.Trim();
                if (comment.Length > 0) body.AppendLine("# " + comment.TrimStart(';', '#', '/').TrimStart());
                try
                {
                    if (!Path.GetExtension(reference).Equals(".dds", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Game MTL texture paths must refer to DDS images.");
                    if (kind.Contains("MTL", StringComparison.OrdinalIgnoreCase))
                        result = match.Groups["head"].Value + Local(reference);
                    else if (Path.IsPathRooted(reference) || reference.Replace('\\','/').Split('/').Contains("..") || reference.Contains(':'))
                        throw new InvalidDataException("A native media texture must have a relative media path.");
                    if (slot == 0) foundDiffuse = true;
                }
                catch (Exception ex) when (slot == 0 && ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    warnings.Add($"{name}: choose a replacement diffuse texture for {reference}. {ex.Message}");
                    result = "$TEXTURE 0 blankdiffuse.dds";
                }
                body.AppendLine(result);
            }
            if (!slots.Contains(0))
            {
                body.AppendLine("$TEXTURE 0 blankdiffuse.dds");
                foundDiffuse = hasDiffuseColour;
            }
            return (body.ToString(), foundDiffuse);
        }

        var output = new StringBuilder();
        foreach (var line in prefix) output.AppendLine(line);
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < names.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            string name = names[i];
            var source = blocks.GetValueOrDefault(name) ?? first;
            if (!staged.TryGetValue(source, out var block)) staged.Add(source, block = StageBlock(source, name));
            if (!block.HasDiffuse) missing.Add(i);
            if (!emitted.Add(name)) continue;
            if ((long)output.Length + block.Text.Length + name.Length + 32 > 2 * 1024 * 1024)
                throw new InvalidDataException("The resolved native material exceeds the 2 MiB limit.");
            output.Append("$SUBMATERIAL ").AppendLine(name).Append(block.Text);
        }
        return output.AppendLine("$END").ToString();
    }

    static string NativeTextureName(string path, byte[] bytes, IReadOnlyDictionary<string, byte[]> files)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        if (stem.Length is 0 or > 230 || stem.StartsWith('.') || stem.EndsWith('.') ||
            stem.Any(c => !char.IsLetterOrDigit(c) && c is not ('.' or '_' or '-')))
            stem = ModelImportSession.FileStem(stem);
        if (Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            stem = "_" + stem;
        string candidate = stem + extension;
        string? digest = null;
        for (int suffix = 1; files.TryGetValue(candidate, out var existing); suffix++)
        {
            if (existing.AsSpan().SequenceEqual(bytes))
                return files.Keys.First(k => string.Equals(k, candidate, StringComparison.OrdinalIgnoreCase));
            digest ??= System.Convert.ToHexString(SHA256.HashData(bytes))[..10].ToLowerInvariant();
            candidate = suffix == 1 ? $"{stem}_{digest}{extension}" : $"{stem}_{digest}_{suffix}{extension}";
        }
        return candidate;
    }
}
