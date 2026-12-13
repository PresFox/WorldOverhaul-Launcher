using System.Xml;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Graphs;

public static class BuildingGraphSidecar
{
    internal const string EnhancedGraphDirective = "$INFRASTRUCTURE.ENHANCED_GRAPH";
    static readonly char[] DefinitionWhitespace = [' ', '\t', '\r', '\n', '\v', '\f'];
    static readonly char[] InvalidFilenameCharacters = ['/', '\\', ':', '"', '<', '>', '|', '?', '*'];

    public static string? Find(string iniPath) => FindSidecar(iniPath, ".graph.xml", "graph.xml");

    public static string? FindEnhanced(string iniPath)
    {
        string ini = Path.GetFullPath(iniPath);
        string directory = Path.GetDirectoryName(ini)!;
        PathGuard.Within(directory, Path.GetFileName(ini));
        if (File.Exists(ini) && ReadEnhancedFilename(ini) is { } declared)
        {
            string path = PathGuard.Within(directory, declared);
            if (!File.Exists(path))
                throw new FileNotFoundException($"{EnhancedGraphDirective} names \"{declared}\", which is missing beside the building INI.", path);
            return path;
        }

        string? fallback = FindSidecar(ini, ".enhanced.xml") ?? Find(ini);
        return fallback == null ? null : PathGuard.Within(directory, Path.GetFileName(fallback));
    }

    static string? ReadEnhancedFilename(string ini)
    {
        using var input = File.OpenRead(ini);
        long length = input.Length;
        if (length > BuildingStore.MaxIniBytes)
            throw new InvalidDataException($"{ini}: the building INI exceeds the {BuildingStore.MaxIniBytes / (1024 * 1024)} MiB limit.");
        var bytes = new byte[(int)length];
        input.ReadExactly(bytes);
        using var reader = new StringReader(BuildingStore.DecodeText(bytes, ini));
        string? filename = null;
        string? blockEnd = null;
        int lineNumber = 0;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            string text = line.Trim(DefinitionWhitespace);
            int separator = text.IndexOfAny(DefinitionWhitespace);
            string token = separator < 0 ? text : text[..separator];
            // Infrastructure's graph handler ignores rows marked as part of a block by Core.
            if (blockEnd != null)
            {
                if (token.Equals(blockEnd, StringComparison.OrdinalIgnoreCase)) blockEnd = null;
                continue;
            }
            if (token.ToUpperInvariant() is "$CORE.TYPE" or "$CORE.PURPOSE" or "$INFRASTRUCTURE.CONNECTIONS"
                or "$INFRASTRUCTURE.FREE_TRAINSETS" or "$INFRASTRUCTURE.UTILITY")
            {
                blockEnd = token + "_ADD";
                continue;
            }
            if (!token.Equals(EnhancedGraphDirective, StringComparison.OrdinalIgnoreCase)) continue;
            if (filename != null)
                throw new InvalidDataException($"{ini} line {lineNumber}: repeated {EnhancedGraphDirective}.");
            // Core passes the whole trimmed operand, including any interior spaces.
            filename = separator < 0 ? "" : text[(separator + 1)..].Trim(DefinitionWhitespace);
            if (filename.Length == 0)
                throw new InvalidDataException($"{ini} line {lineNumber}: {EnhancedGraphDirective} names no file.");
            if (filename.EndsWith('.') || filename.IndexOfAny(InvalidFilenameCharacters) >= 0 ||
                filename.Any(character => character < ' '))
                throw new InvalidDataException($"{ini} line {lineNumber}: {EnhancedGraphDirective} takes a file name beside the INI, with no path.");
        }
        return filename;
    }

    public const string LegacyFileName = "wo_legacy_graph.xml";

    public static string CanonicalLegacyPath(string iniPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(iniPath))!, LegacyFileName);

    public static string? FindLegacy(string iniPath)
    {
        string canonical = CanonicalLegacyPath(iniPath);
        if (File.Exists(canonical))
        {
            if (Path.GetFileName(iniPath).Equals("building.ini", StringComparison.OrdinalIgnoreCase))
                return canonical;

            // Stock definitions share a directory. Only use the fixed-name file for
            // the building identified in its XML header.
            try
            {
                using var input = File.OpenRead(canonical);
                using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                reader.MoveToContent();
                if (reader.Name == "buildingGraph" &&
                    string.Equals(reader.GetAttribute("building"), Path.GetFileNameWithoutExtension(iniPath), StringComparison.OrdinalIgnoreCase))
                    return canonical;
            }
            catch (XmlException)
            {
                // An unreadable header cannot establish ownership in a shared directory.
                // A matching named file can still be used. Creation never replaces the fixed file.
            }
        }
        return FindSidecar(iniPath, ".legacy.xml");
    }

    public static string LegacyPath(string iniPath) =>
        FindLegacy(iniPath) ?? CanonicalLegacyPath(iniPath);

    static string PreferredPath(string ini, string suffix)
    {
        string directory = Path.GetDirectoryName(ini)!;
        return Path.GetFileName(ini).Equals("building.ini", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(directory, Path.GetFileName(directory) + suffix)
            : Path.ChangeExtension(ini, suffix);
    }

    static string? FindSidecar(string iniPath, string suffix, string? genericName = null)
    {
        string ini = Path.GetFullPath(iniPath);
        string directory = Path.GetDirectoryName(ini)!;
        if (!Directory.Exists(directory)) return null;

        // Stock definitions share a directory. Only the matching INI stem identifies their graph.
        string named = Path.ChangeExtension(ini, suffix);
        if (!Path.GetFileName(ini).Equals("building.ini", StringComparison.OrdinalIgnoreCase))
            return File.Exists(named) ? named : null;

        string packageGraph = PreferredPath(ini, suffix);
        if (File.Exists(packageGraph)) return packageGraph;
        if (File.Exists(named)) return named;
        if (genericName != null && File.Exists(Path.Combine(directory, genericName)))
            return Path.Combine(directory, genericName);

        // An imported or renamed building folder can contain a graph with its original name.
        var candidates = Directory.EnumerateFiles(directory, "*" + suffix).Take(2).ToArray();
        return candidates.Length switch
        {
            0 => null,
            1 => candidates[0],
            _ => throw new InvalidDataException("Multiple vehicle graphs found. Name this building's graph " +
                Path.GetFileName(packageGraph) + " to select it.")
        };
    }
}
