using System.Globalization;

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
        try
        {
            string root = Path.GetFullPath(runtimeRoot);
            IReadOnlyList<ExperimentalPackageEntry> registrations = [];
            try
            {
                registrations = ExperimentalPackages.Parse(ExperimentalPackages.ReadText(root));
            }
            catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { }
            catch (Exception ex) when (Expected(ex))
            {
                warnings.Add("Could not read component registrations: " + ex.Message);
            }

            var byPath = registrations.ToDictionary(x => x.Binary, StringComparer.OrdinalIgnoreCase);
            var registeredIds = registrations.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var registeredNames = registrations.Select(x => Path.GetFileName(x.Binary)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in new[] { "bin-exp", "bin" })
            {
                try
                {
                    string directory = Path.GetDirectoryName(Configuration.Within(root, folder + "/.inventory"))!;
                    if ((File.GetAttributes(directory) & FileAttributes.Directory) == 0)
                        throw new IOException(folder + " is not a directory.");
                    foreach (string path in Directory.EnumerateFileSystemEntries(directory))
                    {
                        if (!Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                        string filename = Path.GetFileName(path);
                        string relative = folder + "/" + filename;
                        byPath.TryGetValue(relative, out var registration);
                        string id = registration?.Id ?? InferredId(filename);
                        if (registration == null && (registeredNames.Contains(filename) || registeredIds.Contains(id) ||
                            IsClassicPackage(relative))) continue;
                        try
                        {
                            var attributes = File.GetAttributes(path);
                            if ((attributes & FileAttributes.Directory) != 0) continue;
                            Configuration.Within(root, relative);
                            if ((attributes & FileAttributes.ReparsePoint) != 0)
                                throw new IOException("Linked files are not supported.");
                            entries.Add(new(id, Label(id), relative, registration?.Enabled));
                        }
                        catch (Exception ex) when (Expected(ex))
                        {
                            warnings.Add("Could not inspect " + relative + ": " + ex.Message);
                        }
                    }
                }
                catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException) { }
                catch (Exception ex) when (Expected(ex))
                {
                    warnings.Add("Could not scan " + folder + ": " + ex.Message);
                }
            }
        }
        catch (Exception ex) when (Expected(ex))
        {
            warnings.Add("Could not scan installed components: " + ex.Message);
        }

        // Where two unregistered files infer the same identity, choose consistently.
        var unique = entries.OrderBy(x => x.RelativeBinary, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => Priority(x.Id))
            .ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new(unique, warnings.Count == 0 ? null : string.Join("\n", warnings.Distinct()));
    }

    private static bool IsClassicPackage(string relative) =>
        relative.Equals("bin/WorldOverhaul.dll", StringComparison.OrdinalIgnoreCase) ||
        relative.Equals("bin/WorldOverhaulLoader.dll", StringComparison.OrdinalIgnoreCase) ||
        PackagePaths.IsRetiredWorkshopManager(relative);

    internal static string? KnownKind(string id) => id.Replace("_", "").Replace("-", "").ToLowerInvariant() switch
    {
        "core" => "core",
        "infrastructure" => "infrastructure",
        "dronecam" => "dronecam",
        "diagnostics" => "diagnostics",
        "easystart" => "easy_start",
        _ => null
    };

    internal static int Priority(string id) => KnownKind(id) switch
    {
        "core" => 0, "infrastructure" => 1, "dronecam" => 2, "diagnostics" => 3, "easy_start" => 4, _ => 5
    };

    internal static string Label(string id) => KnownKind(id) switch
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
