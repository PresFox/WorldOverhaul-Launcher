using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class BuildingGraphSidecarTests
{
    internal static void Discovery()
    {
        string root = Directory.CreateTempSubdirectory("wo-enhanced-graph-").FullName;
        try
        {
            string package = Directory.CreateDirectory(Path.Combine(root, "garage")).FullName;
            string ini = Path.Combine(package, "building.ini");
            string declared = Path.Combine(package, "custom garage.xml");
            string enhancedFallback = Path.Combine(package, "garage.enhanced.xml");
            string graphFallback = Path.Combine(package, "graph.xml");
            File.WriteAllText(declared, "<buildingGraph/>");
            File.WriteAllText(enhancedFallback, "<buildingGraph/>");
            File.WriteAllText(graphFallback, "<buildingGraph/>");

            const string token = BuildingGraphSidecar.EnhancedGraphDirective;
            void SetIni(string text) => File.WriteAllText(ini, text + "\r\nend\r\n");
            SetIni("\ufeff\t$infrastructure.enhanced_graph\tcustom garage.xml  ");
            Check.Equal(declared, BuildingGraphSidecar.FindEnhanced(ini), "The declared file takes precedence, with BOM, case, and spaces");

            SetIni($"\r\n  # {token} absent.xml\r\n{token}_OTHER absent.xml\r\n" +
                $"$CORE.TYPE\r\n{token} inside-core.xml\r\n$CORE.TYPE_ADD\r\n" +
                $"$INFRASTRUCTURE.CONNECTIONS\r\n{token} inside-locker.xml\r\n$INFRASTRUCTURE.CONNECTIONS_ADD");
            Check.Equal(enhancedFallback, BuildingGraphSidecar.FindEnhanced(ini), "Only the exact top-level token selects an explicit file");
            File.Delete(enhancedFallback);
            Check.Equal(graphFallback, BuildingGraphSidecar.FindEnhanced(ini), "Fall back to the older graph filename with no declaration");

            foreach (var (operand, diagnostic) in new[]
            {
                ("", "names no file"),
                ("sub/file.xml", "no path"),
                (@"..\file.xml", "no path"),
                (@"C:\file.xml", "no path"),
                ("graph.xml:stream", "no path"),
                ("..", "no path"),
                ("\"custom garage.xml\"", "no path"),
                ("custom garage.xml # note", "missing"),
                ("missing.xml", "missing")
            })
            {
                SetIni($"{token} {operand}");
                Check.Reject(() => BuildingGraphSidecar.FindEnhanced(ini), $"Explicit operand [{operand}] with a fallback present", diagnostic);
            }
            SetIni($"{token} custom garage.xml\r\n{token} graph.xml");
            Check.Reject(() => BuildingGraphSidecar.FindEnhanced(ini), "A repeated declaration", "line 2");

            string shared = Directory.CreateDirectory(Path.Combine(root, "shared")).FullName;
            string sharedIni = Path.Combine(shared, "first.ini");
            string sibling = Path.Combine(shared, "second.enhanced.xml");
            File.WriteAllText(sharedIni, "end\n");
            File.WriteAllText(sibling, "<buildingGraph/>");
            Check.Equal<string?>(null, BuildingGraphSidecar.FindEnhanced(sharedIni), "Guessing cannot attach a different stock building's graph");
            File.WriteAllText(sharedIni, $"{token} second.enhanced.xml\nend\n");
            Check.Equal(sibling, BuildingGraphSidecar.FindEnhanced(sharedIni), "An explicit name can select a sibling in a shared directory");

            string linkedGraph = Path.Combine(package, "linked.enhanced.xml");
            if (TryCreateLink(() => File.CreateSymbolicLink(linkedGraph, sibling)))
            {
                SetIni($"{token} linked.enhanced.xml");
                Check.Reject(() => BuildingGraphSidecar.FindEnhanced(ini), "An explicit graph linked outside the package", "Linked files");
                SetIni("");
                Check.Reject(() => BuildingGraphSidecar.FindEnhanced(ini), "A fallback graph linked outside the package", "Linked files");
            }

            string linkedPackage = Path.Combine(root, "linked-package");
            if (TryCreateLink(() => Directory.CreateSymbolicLink(linkedPackage, package)))
                Check.Reject(() => BuildingGraphSidecar.FindEnhanced(Path.Combine(linkedPackage, "building.ini")),
                    "A building directory linked to another directory", "Linked directories");
        }
        finally { Directory.Delete(root, true); }
    }

    static bool TryCreateLink(Action create)
    {
        try { create(); return true; }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xFFFF) == 1314)
        {
            // Windows without developer mode or SeCreateSymbolicLinkPrivilege.
            return false;
        }
    }
}
