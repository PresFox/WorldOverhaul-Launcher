using System.Xml;

namespace WorldOverhaul.BuildingEditor.Graphs;

public static class BuildingGraphSidecar
{
    public static string? Find(string iniPath) => FindSidecar(iniPath, ".graph.xml", "graph.xml");

    public static string? FindEnhanced(string iniPath) =>
        FindSidecar(iniPath, ".enhanced.xml") ?? Find(iniPath);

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
