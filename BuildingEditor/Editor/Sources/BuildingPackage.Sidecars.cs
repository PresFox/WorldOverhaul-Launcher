using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Sources;

internal static partial class BuildingPackage
{
    private static void CopySidecars(BuildingLocation source, string destination)
    {
        bool native = source.Source == BuildingSource.Native;
        string iniFolder = Path.GetDirectoryName(Path.GetFullPath(source.IniPath))!;
        string ini = PathGuard.Within(iniFolder, Path.GetFileName(source.IniPath));

        // Stock INIs share a directory. Only the graph reader can establish which
        // building owns a fixed-name legacy file by reading its XML header.
        _ = PathGuard.Within(iniFolder, BuildingGraphSidecar.LegacyFileName);
        string? legacy = BuildingGraphSidecar.FindLegacy(ini);
        string? legacyName = null;
        if (legacy != null)
        {
            legacyName = native ? BuildingGraphSidecar.LegacyFileName : Path.GetFileName(legacy);
            CopyFile(iniFolder, Path.GetFileName(legacy), legacyName);
        }

        string? enhanced;
        try { enhanced = BuildingGraphSidecar.FindEnhanced(ini); }
        catch (FileNotFoundException)
        {
            // Preserve a missing declaration for the routing panel to report.
            // Substituting a fallback graph could attach the wrong routes.
            enhanced = null;
        }
        if (enhanced != null)
        {
            string name = Path.GetFileName(enhanced);
            string target = name;
            // A declared reference must survive byte-for-byte, even if it happens
            // to use the normal stock naming convention. Rename only implicit files.
            if (native && !File.ReadLines(ini).Any(line => line.TrimStart().StartsWith(
                    BuildingGraphSidecar.EnhancedGraphDirective, StringComparison.OrdinalIgnoreCase)))
                target = name.EndsWith(".enhanced.xml", StringComparison.OrdinalIgnoreCase)
                    ? "building.enhanced.xml" : "building.graph.xml";
            if (enhanced != legacy || target != legacyName)
                CopyFile(iniFolder, name, target);
        }

        // Mirror the browser's image names. Never enumerate a shared stock directory.
        string[] stems = native ? [Path.Combine("editor", "tool_" + source.Name)]
                                : ["imagegui", "imgpreview", "preview", "previewimage", "workshopimage"];
        foreach (string stem in stems)
        foreach (string extension in new[] { ".png", ".dds", ".jpg", ".jpeg", ".bmp" })
            CopyFile(source.Folder, stem + extension, (native ? "imagegui" : stem) + extension);

        void CopyFile(string folder, string relative, string name)
        {
            string path = PathGuard.Within(folder, relative);
            if (!File.Exists(path)) return;
            // Keep the new project editable even if the installed file is read-only.
            using var input = File.OpenRead(path);
            using var output = new FileStream(PathGuard.Within(destination, name), FileMode.CreateNew, FileAccess.Write);
            input.CopyTo(output);
        }
    }
}
