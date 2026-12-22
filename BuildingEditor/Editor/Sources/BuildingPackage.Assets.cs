using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.BuildingEditor.Sources;

internal static partial class BuildingPackage
{
    sealed partial class Assets
    {
        readonly Dictionary<string, string> stored = new(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        readonly HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        const string Subscribed = "workshop_subscribed/";
        const string Wip = "workshop_wip/";
        const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;

        static bool IsWorkshopPath(string name) =>
            name.StartsWith(Subscribed, IgnoreCase) || name.StartsWith(Wip, IgnoreCase);

        static bool Inside(string root, string file)
        {
            string relative = Path.GetRelativePath(root, file);
            return !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }

        bool IsStock(string path)
        {
            if (!Inside(media, path)) return false;
            string relative = Path.GetRelativePath(media, path).Replace('\\', '/');
            return !IsWorkshopPath(relative) && !relative.StartsWith("buildingeditor/", IgnoreCase)
                && (native || !Inside(folder, path));
        }

        string Resolve(string reference, string root)
        {
            string name = reference.Replace('\\', '/');
            if (Path.IsPathRooted(name) || name.Contains(':'))
                throw new InvalidDataException("Expected a relative building asset path: " + reference);
            if (name.StartsWith(Subscribed, IgnoreCase))
            {
                string item = name[Subscribed.Length..];
                string? expected = null;
                foreach (var library in new[] { subscribed, source.WorkshopRoot, Path.Combine(media, "workshop_subscribed") })
                {
                    if (library == null) continue;
                    string candidate = PathGuard.Within(library, item);
                    if (File.Exists(candidate)) return candidate;
                    expected ??= candidate;
                }
                return expected!;
            }
            if (name.StartsWith(Wip, IgnoreCase))
                return PathGuard.Within(Path.Combine(media, "workshop_wip"), name[Wip.Length..]);

            // A Workshop material may reference a sibling object, even one in a
            // different subscription. Check the resolved file against the library
            // root instead of treating the material folder as a security boundary.
            string path = Path.GetFullPath(name, root);
            foreach (string? library in new[] { folder, subscribed, source.WorkshopRoot, media })
            {
                if (library == null || !Inside(library, path)) continue;
                string guarded = PathGuard.Within(library, Path.GetRelativePath(library, path));
                if (File.Exists(guarded) || name.StartsWith("../", StringComparison.Ordinal)) return guarded;
                // Some definitions use a media-relative path in a local slot or the reverse.
                string other = root == media ? folder : media;
                string fallback = PathGuard.Within(other, name);
                return File.Exists(fallback) ? fallback : guarded;
            }
            throw new InvalidDataException("Building asset escapes the selected libraries: " + reference);
        }

        // All packaged materials sit beside their textures. No path relies on a
        // temporary editor folder or on traversing upward after a rename. Reserve
        // missing filenames too so a different asset can never fill an empty slot.
        string Store(string path)
        {
            if (stored.TryGetValue(path, out string? previous)) return previous;
            string extension = Path.GetExtension(path);
            string stem = ModelConverter.SafeFileStem(Path.GetFileNameWithoutExtension(path));
            string name = stem + extension;
            for (int n = 2; !names.Add(name) || File.Exists(Path.Combine(destination, name)); n++)
                name = $"{stem}_{n}{extension}";
            stored.Add(path, name);
            if (!File.Exists(path))
            {
                FirstMissingFile ??= Path.GetFileName(path);
                EditorLog.Write("Missing building asset: " + path);
                return name;
            }
            if (extension.Equals(".mtl", IgnoreCase))
            {
                var text = Read(path);
                string directory = Path.GetDirectoryName(path)!;
                var lines = text.Lines.Select(line => line with { Text = Texture(line.Text, directory) }).ToArray();
                if (!inspectOnly) Write(destination, name, text.WithLines(lines));
            }
            else if (!inspectOnly)
            {
                using var input = File.OpenRead(path);
                if (input.Length > BuildingStore.MaxModelFileBytes)
                    throw new InvalidDataException("Building asset exceeds 256 MiB: " + path);
                using var output = new FileStream(PathGuard.Within(destination, name), FileMode.CreateNew, FileAccess.Write);
                input.CopyTo(output);
            }
            return name;
        }

        // MtlMaterials reads only the diffuse slot for the inspector. Preserve all
        // slots here, including specular, bump and no-mipmap aliases, in every block.
        static readonly Regex TextureLine = new(
            """^(?<indent>\s*)(?:(?<token>\$TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL|CUBE)?)(?<slot>\s+\d+\s+)|(?<map>(?:map_\w+|bump|disp|decal)\s+))(?<file>"[^"]+"|[^#;"]+?)(?<tail>\s*(?:(?:[;#]|//).*)?)$""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        string Texture(string line, string materialFolder)
        {
            var match = TextureLine.Match(line);
            if (!match.Success) return line;
            string token = match.Groups["token"].Value.ToUpperInvariant();
            bool wavefront = match.Groups["map"].Success;
            bool local = wavefront || token.Contains("_MTL", StringComparison.Ordinal);
            string file = match.Groups["file"].Value.Trim('"');
            string path = Resolve(file, local ? materialFolder : media);
            if (Path.GetExtension(path).ToLowerInvariant() is not (".dds" or ".png" or ".jpg" or ".jpeg" or ".tga" or ".bmp" or ".tif" or ".tiff"))
                return line;

            if (!local && IsStock(path))
            {
                string relative = Path.GetRelativePath(media, path).Replace('\\', '/');
                string stem = Path.GetFileNameWithoutExtension(path);
                if (token == "$TEXTURECUBE" || stem.StartsWith("blank", IgnoreCase) ||
                    relative.Split('/').Any(part => part.Equals("common", IgnoreCase) || part.Equals("shared", IgnoreCase)))
                    return line;
            }
            string name = Store(path);
            string prefix = wavefront ? match.Groups["map"].Value :
                (token == "$TEXTURECUBE" ? token : token.Contains("NOMIP", StringComparison.Ordinal)
                    ? "$TEXTURE_NOMIP_MTL" : "$TEXTURE_MTL") + match.Groups["slot"].Value;
            return match.Groups["indent"].Value + prefix + name + match.Groups["tail"].Value;
        }
    }
}
