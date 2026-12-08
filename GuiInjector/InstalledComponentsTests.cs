using System.Security.Cryptography;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class InstalledComponentsTests
{
    internal static int Run(string[] args)
    {
        try
        {
            string output = Path.GetFullPath(Program.Argument(args, "--output") ?? Path.Combine(AppContext.BaseDirectory, "installed-components-tests"));
            string parent = Path.Combine(output, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(parent);
            int checks = 0;
            void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
            string Write(string root, string relative, string contents = "inert fixture, not executable")
            {
                string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, contents, new UTF8Encoding(false));
                return path;
            }

            string root = Path.Combine(parent, "inventory");
            foreach (string name in new[] { "wo_easystart.dll", "wo_dronecam.dll", "wo_infrastructure.dll", "wo_diagnostics.dll", "WO_CORE.DLL", "wo_weather_tools.dll", "analytics.dll" })
                Write(root, "bin-exp/" + name);
            Write(root, "bin-exp/wo_core.pdb");
            Write(root, "bin-exp/orphan.menu");
            Write(root, "bin-exp/nested/wo_nested.dll");
            Directory.CreateDirectory(Path.Combine(root, "bin-exp", "folder.dll"));
            Write(root, "wo_packages.ini", "[component.easy_start]\nbinary=bin-exp/wo_easystart.dll\nloadOrder=0\nenabled=0\n"
                + "[component.core]\nbinary=bin-exp/wo_core.dll\nloadOrder=90\nenabled=1\n"
                + "[component.missing]\nbinary=bin-exp/missing.dll\nenabled=1\n");
            var before = Files(root);
            var snapshot = InstalledComponents.Read(root);
            Check(snapshot.Warning == null, "Valid inventory reported a warning.");
            Check(snapshot.Entries.Select(x => x.Id).SequenceEqual(new[] { "core", "infrastructure", "dronecam", "diagnostics", "easy_start", "analytics", "weather_tools" }), "Physical DLL inventory or required order is incorrect.");
            Check(snapshot.Entries.Take(5).Select(x => x.Label).SequenceEqual(new[] { "Core", "Infrastructure", "Dronecam", "Diagnostics", "Easy Start" }), "Known labels are incorrect.");
            Check(snapshot.Entries.Single(x => x.Id == "weather_tools").Label == "Weather Tools", "Extra component name is not readable.");
            Check(snapshot.Entries.Single(x => x.Id == "core") is { Enabled: true, RelativeBinary: "bin-exp/WO_CORE.DLL" }, "Registry filename mapping lost case or enabled state.");
            Check(snapshot.Entries.Single(x => x.Id == "easy_start").Enabled == false && snapshot.Entries.Single(x => x.Id == "dronecam").Enabled == null, "Registered disabled and unregistered states were conflated.");
            Check(Same(before, Files(root)), "Inventory wrote fixture files.");

            File.Delete(Path.Combine(root, "bin-exp", "wo_dronecam.dll"));
            Check(!InstalledComponents.Read(root).Entries.Any(x => x.Id == "dronecam"), "Removed physical DLL remained in inventory.");

            string aliases = Path.Combine(parent, "aliases");
            Write(aliases, "bin-exp/custom_camera.dll");
            Write(aliases, "bin-exp/wo_dronecam.dll");
            Write(aliases, "bin-exp/wo_extra_tools.dll");
            Write(aliases, "wo_packages.ini", "[component.Dronecam]\nbinary=bin-exp/custom_camera.dll\nenabled=0\n"
                + "[component.creator_tools]\nbinary=bin-exp/wo_extra_tools.dll\nenabled=1\n");
            var mapped = InstalledComponents.Read(aliases);
            Check(mapped.Entries.Count == 2 && mapped.Entries[0] is { Id: "Dronecam", RelativeBinary: "bin-exp/custom_camera.dll", Enabled: false }, "Registered identity did not win case-insensitive deduplication.");
            Check(mapped.Entries[1] is { Id: "creator_tools", Label: "Creator Tools" }, "Custom registry identity was not used.");

            string mixed = Path.Combine(parent, "mixed-folders");
            foreach (string file in new[] { "bin/wo_core.dll", "bin-exp/wo_core.dll", "bin/shared.dll", "bin-exp/shared.dll",
                "bin-exp/stale.dll", "bin/weather.dll", "bin/WorldOverhaul.dll", "bin/workshopManager.dll" })
                Write(mixed, file);
            Write(mixed, "wo_packages.ini", "[component.core]\nbinary=bin/wo_core.dll\nenabled=1\n" +
                "[component.first]\nbinary=bin/shared.dll\nenabled=0\n[component.second]\nbinary=bin-exp/shared.dll\nenabled=1\n" +
                "[component.missing]\nbinary=bin/stale.dll\nenabled=1\n");
            var both = InstalledComponents.Read(mixed);
            Check(both.Warning == null && both.Entries.Select(x => x.Id).SequenceEqual(new[] { "core", "first", "second", "weather" }),
                "Mixed folders introduced a duplicate, a missing registration or a classic package.");
            Check(both.Entries[0] is { RelativeBinary: "bin/wo_core.dll", Enabled: true } &&
                both.Entries[1] is { RelativeBinary: "bin/shared.dll", Enabled: false } &&
                both.Entries[2] is { RelativeBinary: "bin-exp/shared.dll", Enabled: true },
                "Registration did not bind the exact folder and filename.");

            string oneFolder = Path.Combine(parent, "one-readable-folder");
            Write(oneFolder, "bin-exp", "regular file");
            Write(oneFolder, "bin/wo_core.dll");
            var partial = InstalledComponents.Read(oneFolder);
            Check(partial.Warning?.Contains("bin-exp") == true && partial.Entries.Single().Id == "core",
                "An invalid bin-exp folder hid the valid bin folder.");

            string unregistered = Path.Combine(parent, "no-registry");
            Write(unregistered, "bin-exp/wo_easystart.dll");
            before = Files(unregistered);
            var plain = InstalledComponents.Read(unregistered);
            Check(plain.Warning == null && plain.Entries.Single() is { Id: "easy_start", Label: "Easy Start", Enabled: null }, "Registry-free discovery failed.");
            Check(Same(before, Files(unregistered)), "Registry-free discovery created files.");
            Write(unregistered, "wo_packages.ini", "[component.easy_start]\nbinary=bin-exp/wo_easystart.dll\nenabled=maybe\n");
            var malformed = InstalledComponents.Read(unregistered);
            Check(malformed.Warning != null && malformed.Entries.Single().Id == "easy_start" && malformed.Entries[0].Enabled == null, "Malformed registry hid a physical component or retained invalid flags.");

            string absent = Path.Combine(parent, "absent");
            var missing = InstalledComponents.Read(absent);
            Check(missing.Warning == null && missing.Entries.Count == 0 && !Directory.Exists(absent), "Missing runtime should be empty and unchanged.");
            Directory.CreateDirectory(absent);
            missing = InstalledComponents.Read(absent);
            Check(missing.Warning == null && missing.Entries.Count == 0 && !Directory.EnumerateFileSystemEntries(absent).Any(), "Missing bin-exp should be empty and unchanged.");

            string result = $"PASS: {checks} installed-component assertions. No installed data or DLL execution.\n";
            File.WriteAllText(Path.Combine(parent, "results.txt"), result);
            Console.WriteLine(result + parent);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static Dictionary<string, string> Files(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(root, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
    private static bool Same(Dictionary<string, string> left, Dictionary<string, string> right)
        => left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out string? value) && value == pair.Value);
}
