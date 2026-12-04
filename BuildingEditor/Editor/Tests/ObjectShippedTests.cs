using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>
/// The shipped-fidelity check: every spatial layer of every shipped building parses without
/// exception, and writing each marker's points, connection's coordinates and assembly's values
/// back unchanged leaves the file byte-identical.
/// </summary>
internal static class ObjectShippedTests
{
    static BuildingSchema Schema => BuildingSchema.Load();

    public static void Shipped()
    {
        var files = new List<string>();
        string typesDir = Path.Combine(Fixtures.MediaRoot, "buildings_types");
        if (Directory.Exists(typesDir)) files.AddRange(Directory.GetFiles(typesDir, "*.ini"));
        string userDir = Path.Combine(Fixtures.MediaRoot, "buildingeditor", "userbuildings");
        if (Directory.Exists(userDir))
            foreach (var folder in Directory.GetDirectories(userDir))
            {
                var ini = Path.Combine(folder, "building.ini");
                if (File.Exists(ini)) files.Add(ini);
            }
        files.Add(Path.Combine(Fixtures.Building, "building.ini"));

        int markers = 0, connections = 0, assemblies = 0;
        foreach (var path in files)
        {
            var bytes = File.ReadAllBytes(path);
            var doc = BuildingDocument.Parse(BuildingText.Decode(bytes), Schema);
            var lines = doc.Text.Texts;

            var fileMarkers = MarkerModel.MarkersFrom(doc, null, null);
            var fileConnections = ConnectionModel.Parse(lines);
            var fileAssemblies = AssemblyModel.Parse(lines);
            markers += fileMarkers.Count;
            connections += fileConnections.Count;
            assemblies += fileAssemblies.Count;

            // Writing every spatial value back unchanged must not touch a byte.
            var rewritten = doc;
            foreach (var marker in fileMarkers)
                rewritten = MarkerModel.ApplyPoints(rewritten, marker, marker.Points);
            foreach (var connection in fileConnections)
                rewritten = ConnectionModel.WriteCoordinates(rewritten, connection, connection.Front, connection.Back);
            foreach (var assembly in fileAssemblies)
                rewritten = AssemblyModel.Write(rewritten, assembly, assembly.A, assembly.B, assembly.Height);
            Check.Require(bytes.SequenceEqual(rewritten.Text.Encode()), $"byte-identical spatial rewrite of {path}");
        }
        Console.WriteLine($"NOTE objects.shipped: {files.Count} files, {markers} markers, {connections} connections, {assemblies} assemblies");
    }
}
