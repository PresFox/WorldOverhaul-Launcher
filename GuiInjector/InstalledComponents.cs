using System.Globalization;
using System.Text;

namespace WorldOverhaul.Injector;

internal sealed record InstalledComponentEntry(string Id, string Label, string RelativeBinary, bool? Enabled);
internal sealed record InstalledComponentSnapshot(IReadOnlyList<InstalledComponentEntry> Entries, string? Warning);

// Presence is the inventory authority. Registrations enrich identities and flags,
// but a missing or malformed registry must not hide the DLLs that are installed.
// Discovery never opens a DLL, reads exports or loads executable code.
internal static class InstalledComponents
{
    internal static InstalledComponentSnapshot Read(string runtimeRoot)
    {
        var entries = new List<InstalledComponentEntry>();
        var warnings = new List<string>();
        var registrations = new Dictionary<string, ExperimentalPackageEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            string root = Path.GetFullPath(runtimeRoot);
            // Checking a child also checks bin-exp itself for a directory link.
            string directory = Path.GetDirectoryName(Configuration.Within(root, "bin-exp/.inventory"))!;
            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.Directory) == 0)
                    throw new IOException("bin-exp is not a directory.");
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
            {
                return new([], null);
            }

            try
            {
                string path = Configuration.Within(root, ExperimentalPackages.FileName);
                try
                {
                    if (new FileInfo(path).Length > 1024 * 1024)
                        throw new InvalidDataException("wo_packages.ini exceeds the 1 MiB limit.");
                    foreach (var registration in ExperimentalPackages.Parse(File.ReadAllText(path, new UTF8Encoding(false, true))))
                        registrations.Add(Path.GetFileName(registration.Binary.Replace('\\', '/')), registration);
                }
                catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { }
            }
            catch (Exception ex) when (Expected(ex))
            {
                registrations.Clear();
                warnings.Add("Could not read component registrations: " + ex.Message);
            }

            foreach (string path in Directory.EnumerateFileSystemEntries(directory))
            {
                if (!Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                string filename = Path.GetFileName(path);
                try
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.Directory) != 0) continue;
                    string relative = "bin-exp/" + filename;
                    Configuration.Within(root, relative);
                    // Also reject dangling links, for which File.Exists is false.
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Linked files are not supported.");
                    registrations.TryGetValue(filename, out var registration);
                    string id = registration?.Id ?? InferredId(filename);
                    entries.Add(new(id, Label(id), relative, registration?.Enabled));
                }
                catch (Exception ex) when (Expected(ex))
                {
                    warnings.Add("Could not inspect " + filename + ": " + ex.Message);
                }
            }
        }
        catch (Exception ex) when (Expected(ex))
        {
            warnings.Add("Could not scan installed components: " + ex.Message);
        }

        // Prefer an explicitly registered binary if an inferred filename shares
        // its identity. Stable ordering also makes filesystem order irrelevant.
        var unique = entries.OrderByDescending(x => x.Enabled.HasValue)
            .ThenBy(x => x.RelativeBinary, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => Priority(x.Id))
            .ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new(unique, warnings.Count == 0 ? null : string.Join("\n", warnings.Distinct()));
    }

    internal static string? KnownKind(string id) => id.Replace("_", "").Replace("-", "").ToLowerInvariant() switch
    {
        "core" => "core",
        "infrastructure" => "infrastructure",
        "dronecam" => "dronecam",
        "diagnostics" => "diagnostics",
        "easystart" => "easy_start",
        _ => null
    };

    private static int Priority(string id) => KnownKind(id) switch
    {
        "core" => 0, "infrastructure" => 1, "dronecam" => 2, "diagnostics" => 3, "easy_start" => 4, _ => 5
    };

    private static string Label(string id) => KnownKind(id) switch
    {
        "core" => "Core",
        "infrastructure" => "Infrastructure",
        "dronecam" => "Dronecam",
        "diagnostics" => "Diagnostics",
        "easy_start" => "Easy Start",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.Replace('_', ' ').Replace('-', ' '))
    };

    private static string InferredId(string filename)
    {
        string stem = Path.GetFileNameWithoutExtension(filename);
        if (stem.StartsWith("wo_", StringComparison.OrdinalIgnoreCase)) stem = stem[3..];
        string id = new(stem.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? char.ToLowerInvariant(c) : '_').Take(128).ToArray());
        return id.Length == 0 ? "component" : KnownKind(id) ?? id;
    }

    private static bool Expected(Exception ex) => ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
