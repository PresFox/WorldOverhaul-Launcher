using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Explicit maintenance command: refresh artwork without saving/reformatting a
// definition, generating icons, preparing Steam, or starting either viewer/game.
internal static class RoadPreviewBatch
{
    private sealed record Result(string Definition, string Name, string Status,
        string? Preview = null, string? Backup = null, string? Sha256 = null,
        int? Width = null, int? Height = null, string? Error = null);

    internal static int Run(string[] args)
    {
        try
        {
            string runtime = Path.GetFullPath(Program.Argument(args, "--runtime-root") ?? throw new ArgumentException("--runtime-root required"));
            string output = Path.GetFullPath(Program.Argument(args, "--output") ?? throw new ArgumentException("--output required"));
            string root = Configuration.Within(runtime, "config/infrastructure");
            string roads = Configuration.Within(root, "roads");
            if (!Directory.Exists(roads)) throw new DirectoryNotFoundException("The roads definition directory is missing: " + roads);
            if (output.Equals(roads, StringComparison.OrdinalIgnoreCase) || output.StartsWith(roads + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Batch output must be outside the road definitions directory.");
            string run = Configuration.Within(output, "run-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(run);
            var definitions = InfrastructureDefinitions.Read(root, "roads");
            var results = new List<Result>();
            var duplicates = definitions.GroupBy(d => Path.GetDirectoryName(d.Path)!, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in definitions)
            {
                string relative = Path.GetRelativePath(root, definition.Path).Replace('\\', '/');
                try
                {
                    if (definition.Error != null) throw new InvalidDataException(definition.Error);
                    string folder = Path.GetDirectoryName(definition.Path)!;
                    if (duplicates.Contains(folder)) throw new InvalidDataException("Multiple definitions share this folder and preview_top.png.");
                    string path = Configuration.Within(root, Path.GetRelativePath(root, definition.Path));
                    string preview = Configuration.Within(folder, "preview_top.png");
                    byte[]? existing = File.Exists(preview) ? File.ReadAllBytes(preview) : null;
                    var draft = new DefinitionDraft(root, "roads", definition);
                    byte[] png = RoadLayoutRenderer.ExportTopPreviews(draft, definition.Original)["preview_top.png"];
                    if (File.ReadAllText(path) != definition.Original)
                        throw new IOException("The road definition changed while its preview was being generated.");
                    byte[]? current = File.Exists(preview) ? File.ReadAllBytes(preview) : null;
                    if ((existing == null) != (current == null) || (existing != null && !existing.SequenceEqual(current!)))
                        throw new IOException("The existing preview changed while a replacement was being generated.");
                    string? backup = null;
                    if (existing != null)
                    {
                        backup = Configuration.Within(run, "backup/" + Path.GetRelativePath(root, preview).Replace('\\', '/'));
                        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                        File.WriteAllBytes(backup, existing);
                    }
                    Configuration.SaveAtomicBytes(preview, png);
                    results.Add(new(relative, definition.Name, "generated", preview, backup,
                        Convert.ToHexString(SHA256.HashData(png)), BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)),
                        BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4))));
                    Console.WriteLine("Generated " + relative);
                }
                catch (Exception error)
                {
                    results.Add(new(relative, definition.Name, "error", Error: error.Message));
                    Console.Error.WriteLine(relative + ": " + error.Message);
                }
            }
            int generated = results.Count(result => result.Status == "generated"), errors = results.Count - generated;
            string receipt = Configuration.Within(run, "receipt.json");
            File.WriteAllText(receipt, JsonSerializer.Serialize(new {
                runtimeRoot = runtime, generatedAtUtc = DateTime.UtcNow, era = "mid", filename = "preview_top.png",
                total = definitions.Count, generated, skipped = 0, errors, results
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine($"Road previews: {generated}/{definitions.Count} generated; {errors} errors; receipt: {receipt}");
            return errors == 0 ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
