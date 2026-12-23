using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class ComponentConfigMenusTests
{
    private const string Descriptor = "$HEADER \"Easy start\"\n$FILE \"settings.ini\"\nStarting year\nstartDate=[NUMBER:1900:2100]\nName\nname=[TEXTBOX]\n";
    private const string Registry = "[component.easy_start]\nbinary=bin-exp/wo_easystart.dll\nloadOrder=40\nenabled=0\n";
    private const string Settings = "; keep this comment\r\nstartDate = 1930 ; preserved\r\nname=Tester\r\nunrelated=keep\r\n";

    internal static int Run(string[] args)
    {
        try
        {
            string output = Path.GetFullPath(Program.Argument(args, "--output") ?? Path.Combine(AppContext.BaseDirectory, "component-menu-tests"));
            string parent = Path.Combine(output, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(parent);
            int checks = 0, linkChecks = 0;
            void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
            void Reject(Action action, string message)
            {
                checks++;
                try { action(); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return; }
                throw new Exception("Accepted: " + message);
            }
            string Write(string root, string relative, string text, Encoding? encoding = null)
            {
                string path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
                return path;
            }
            string Fixture(string name)
            {
                string runtime = Path.Combine(parent, name, "WorldOverhaul");
                Write(runtime, "wo_packages.ini", Registry);
                // Discovery only checks presence; these are intentionally not
                // executable PE files, and must never be mapped or executed.
                Write(runtime, "bin-exp/wo_easystart.dll", "inert fixture");
                Write(runtime, "bin-exp/easy_start.menu", Descriptor, new UTF8Encoding(true));
                return runtime;
            }
            var root = Fixture("discovery");
            string settings = Write(root, "config/easy_start/settings.ini", Settings, new UTF8Encoding(true));
            Write(root, "bin-exp/wo_easystart.menu", "$FILE \"wrong.ini\"\nwrong=[TEXTBOX]");
            Write(root, "bin-exp/orphan.menu", "$FILE \"orphan.ini\"\nx=[TEXTBOX]");
            Write(root, "bin-exp/absent.dll", "inert");
            string registry = Write(root, "wo_packages.ini", Registry + "\n[component.absent]\nbinary=bin-exp/absent.dll\nenabled=1\n");
            var baseline = Files(root);
            var snapshot = ComponentConfigMenus.Read(root);
            Check(snapshot.Warning == null && snapshot.Entries.Count == 1, "Discovery included an orphan, DLL stem or absent menu.");
            Check(snapshot.Entries[0] is { ComponentId: "easy_start", Label: "Easy start", Enabled: false, Error: null }, "Disabled component or descriptor heading was lost.");
            var session = ComponentConfigMenus.Open(root, "easy_start");
            Check(session.Document.Value("startDate") == "1930", "Opened a configuration directory other than the component ID.");
            session.Save();
            Check(Same(baseline, Files(root)), "Discovery/open/unchanged Save wrote fixture files.");
            Reject(() => ComponentConfigMenus.Open(root, "../easy_start"), "Invalid component identity");
            session.Document.Set("startDate", "1940");
            Check(File.ReadAllBytes(settings).SequenceEqual(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(Settings))), "Draft edit wrote settings.");
            // An unrelated registry edit must not invalidate this page.
            File.AppendAllText(registry, "\n[component.unrelated]\nbinary=bin-exp/unrelated.dll\nenabled=0\n");
            session.Save();
            byte[] expected = [..new UTF8Encoding(true).GetPreamble(), ..Encoding.UTF8.GetBytes(Settings.Replace("1930", "1940"))];
            Check(File.ReadAllBytes(settings).SequenceEqual(expected), "Targeted save lost comments/BOM/newlines/unrelated values.");
            Check(ComponentConfigMenus.Open(root, "easy_start").Document.Value("startDate") == "1940", "Saved value did not reopen.");
            var afterSave = Files(root); session.Save();
            Check(Same(afterSave, Files(root)), "Repeated Save changed files.");

            string diagnostics = Path.Combine(parent, "embedded-diagnostics", "WorldOverhaul");
            Write(diagnostics, "wo_packages.ini", "[component.diagnostics]\nbinary=bin/wo_diagnostics.dll\nenabled=1\n");
            Write(diagnostics, "bin-exp/wo_diagnostics.dll", "inactive DLL");
            Write(diagnostics, "bin-exp/diagnostics.menu", Descriptor);
            Reject(() => ComponentConfigMenus.Open(diagnostics, "diagnostics"), "Embedded menu without the registered binary");
            Write(diagnostics, "bin/wo_diagnostics.dll", "active DLL");
            var cleanDiagnostics = Files(diagnostics);
            var embedded = ComponentConfigMenus.Open(diagnostics, "diagnostics");
            Check(ComponentConfigMenus.Read(diagnostics).Entries.Single() == embedded.Entry && embedded.Entry.Label == "Diagnostics"
                && Same(cleanDiagnostics, Files(diagnostics)), "Embedded Diagnostics discovery modified files or used the inactive descriptor.");
            embedded.Document.Set("performance_display", "on");
            embedded.Save();
            string diagnosticsSettings = Path.Combine(diagnostics, "config", "diagnostics", "settings.ini");
            Check(File.ReadAllText(diagnosticsSettings).Contains("performance_display=on"), "Embedded menu saved outside Diagnostics settings.");
            string overridePath = Path.Combine(diagnostics, "bin", "diagnostics.menu");
            // Even identical bytes belong to a different source after a package adds an override.
            using (var publishedMenu = typeof(ComponentConfigMenus).Assembly.GetManifestResourceStream(embedded.Entry.DescriptorPath)!)
            using (var copy = File.Create(overridePath)) publishedMenu.CopyTo(copy);
            Reject(embedded.Save, "Package override appeared while embedded menu was open");
            var identicalOverride = ComponentConfigMenus.Open(diagnostics, "diagnostics");
            Check(identicalOverride.Entry.DescriptorPath == overridePath, "An installed descriptor did not take precedence.");
            File.Delete(overridePath);
            Reject(identicalOverride.Save, "Package override disappeared while the menu was open");
            Write(diagnostics, "bin/diagnostics.menu", Descriptor.Replace("Easy start", "Package Diagnostics"));
            Check(ComponentConfigMenus.Read(diagnostics).Entries.Single().Label == "Package Diagnostics", "Package-specific menu was ignored.");
            Write(diagnostics, "bin/diagnostics.menu", "not a descriptor");
            Check(ComponentConfigMenus.Read(diagnostics).Entries.Single().Error != null, "A broken package menu silently fell back to the embedded menu.");
            Reject(() => ComponentConfigMenus.Open(diagnostics, "diagnostics"), "Broken Diagnostics override");

            string lighting = Path.Combine(parent, "embedded-worldlight", "WorldOverhaul");
            Write(lighting, "wo_packages.ini", "[component.worldlight]\nbinary=bin/wo_worldlight.dll\nenabled=0\n");
            Write(lighting, "bin/wo_worldlight.dll", "inert fixture");
            const string lightDefaults = "# Keep lamp limits\r\ntinyMaxStrength=600\r\nsmallMaxStrength=4000\r\nmidMaxStrength=8000\r\nlargeMaxStrength=12000\r\n"
                + "farlightMaxStrength=300000\r\noldEraLimiter=50\r\nmidEraLimiter=25\r\nlateEraLimiter=0\r\n";
            string lightPath = Write(lighting, "config/worldlight/settings.ini", lightDefaults);
            var lights = ComponentConfigMenus.Open(lighting, "worldLight");
            Check(ComponentConfigMenus.Read(lighting).Entries.Single() == lights.Entry && lights.Entry is { Label: "WorldLight", Enabled: false },
                "The WorldLight menu was unavailable for a disabled installation.");
            var controls = lights.Document.Descriptor.Fields.ToArray();
            Check(controls.Select(field => field.Key).SequenceEqual(["tinyMaxStrength", "smallMaxStrength", "midMaxStrength",
                "largeMaxStrength", "farlightMaxStrength", "oldEraLimiter", "midEraLimiter", "lateEraLimiter"]),
                "WorldLight controls do not match the eight shipped settings.");
            foreach (var field in controls) {
                decimal limit = field.Key.EndsWith("EraLimiter", StringComparison.Ordinal) ? 100 : field.Key == "farlightMaxStrength" ? 300000 : 12000;
                Check(field.Kind == "SLIDER" && field.Minimum == 0 && field.Maximum == limit
                    && field.Error(lights.Document.Value(field.Key)) == null, "Invalid WorldLight range or default for " + field.Key);
            }
            lights.Document.Set("oldEraLimiter", "65");
            lights.Save();
            Check(File.ReadAllText(lightPath) == lightDefaults.Replace("oldEraLimiter=50", "oldEraLimiter=65"),
                "WorldLight save changed unrelated limits or formatting.");
            Write(lighting, "bin/worldlight.menu", Descriptor);
            Reject(lights.Validate, "WorldLight menu replaced during editing");
            Check(ComponentConfigMenus.Open(lighting, "worldlight").Entry.Label == "Easy start", "WorldLight package menu did not override the bundled one.");

            const string metadata = "# Optional package\nname = \"WorldLight\"\nicon=vfx/worldlight/light.png\n"
                + "description=\"Lamp strength #1 = a brighter street\"\npage=https://example.test/lighting?a=1\n"
                + "menuFile=\"config/worldlight/lamps.menu\"\ndllFile = \"bin/wo_worldlight.dll\"\n";
            const string cardPath = "config/worldlight/worldOverhaul.ini";
            var customMenu = Write(lighting, "config/worldlight/lamps.menu", Descriptor.Replace("Easy start", "Lamp settings"));
            var beforeCard = ComponentConfigMenus.Open(lighting, "worldlight", useCard: true);
            Write(lighting, cardPath, metadata, new UTF8Encoding(true));
            Reject(beforeCard.Save, "A new card redirected an open sibling menu");
            ComponentCardInfo ReadCard() => ComponentCardInfo.Read(lighting, "worldLight", "bin/wo_worldlight.dll")
                ?? throw new Exception("Card missing.");
            var card = ReadCard();
            Check(card.Name == "WorldLight" && card.Description == "Lamp strength #1 = a brighter street" &&
                card.Icon == "vfx/worldlight/light.png" && card.Page?.AbsoluteUri == "https://example.test/lighting?a=1",
                "Component metadata lost quoted text or a website link.");
            var cards = new Dictionary<string, ComponentCardInfo> { ["worldlight"] = card };
            var custom = ComponentConfigMenus.Open(lighting, "worldlight", useCard: true);
            Check(ComponentConfigMenus.Read(lighting, cards).Entries.Single() == custom.Entry &&
                custom.Entry.DescriptorPath == customMenu && custom.Entry.Label == "Lamp settings", "Card menu did not win over sibling menu.");
            custom.Document.Set("name", "Never write");
            Write(lighting, cardPath, metadata.Replace("config/worldlight/lamps.menu", ""));
            Reject(custom.Save, "Menu location removed during editing");
            Check(!File.ReadAllText(lightPath).Contains("Never write"), "Changed card wrote settings before rejecting the save.");
            cards["worldlight"] = ReadCard();
            Check(ComponentConfigMenus.Read(lighting, cards).Entries.Count == 0, "Blank menuFile exposed an unrelated descriptor.");
            Write(lighting, cardPath, metadata.Replace("lamps.menu", "missing.menu"));
            cards["worldlight"] = ReadCard();
            Check(ComponentConfigMenus.Read(lighting, cards).Entries.Count == 0, "Missing menuFile exposed an unrelated descriptor.");
            foreach (var invalidCard in new[] {
                metadata.Replace("bin/wo_worldlight.dll", "bin/wo_core.dll"),
                metadata.Replace("vfx/worldlight", "../outside"),
                metadata.Replace("config/worldlight/lamps.menu", "C:/outside.menu"),
                metadata.Replace("lamps.menu", "settings.ini"),
                metadata.Replace("https://example.test", "file:///local"),
                metadata.Replace("https://example.test/", "../"),
                metadata.Replace("a=1", "id={workshopId}"),
                metadata + "NAME=duplicate\n", metadata + new string('#', 65536)
            }) {
                Write(lighting, cardPath, invalidCard);
                Reject(() => ReadCard(), "Unsafe or invalid card metadata");
            }
            foreach (string primary in new[] { "core", "infrastructure" }) {
                Write(lighting, $"config/{primary}/worldOverhaul.ini", metadata);
                Check(ComponentCardInfo.Read(lighting, primary, null) == null, "Card metadata overrode " + primary + ".");
            }

            string mixed = Fixture("registered-folder");
            Write(mixed, "wo_packages.ini", Registry.Replace("bin-exp/", "bin/"));
            Write(mixed, "bin/wo_easystart.dll", "inert fixture");
            Check(ComponentConfigMenus.Read(mixed).Entries.Count == 0,
                "A menu beside the unregistered DLL was used.");
            string binMenu = Write(mixed, "bin/easy_start.menu", Descriptor.Replace("Easy start", "Bin settings"));
            var binEntry = ComponentConfigMenus.Read(mixed).Entries.Single();
            Check(binEntry.Label == "Bin settings" && binEntry.DescriptorPath == binMenu, "Menu discovery chose the wrong copy.");
            var binSession = ComponentConfigMenus.Open(mixed, "easy_start");
            Check(binSession.Entry == binEntry, "Menu opening chose a different descriptor than discovery.");
            Write(mixed, "wo_packages.ini", Registry);
            Reject(binSession.Validate, "Registration moved to the other folder during editing");

            string invalid = Fixture("invalid");
            Write(invalid, "wo_packages.ini", Registry + "\n[component.broken]\nbinary=bin-exp/broken.dll\nenabled=1\n");
            Write(invalid, "bin-exp/broken.dll", "inert");
            Write(invalid, "bin-exp/broken.menu", "$HEADER \"Broken\"\n$WHAT \"no\"\n");
            var malformed = ComponentConfigMenus.Read(invalid);
            Check(malformed.Entries.Count == 2 && malformed.Entries.Single(x => x.ComponentId == "easy_start").Error == null, "Malformed menu hid another component.");
            Check(malformed.Entries.Single(x => x.ComponentId == "broken").Error?.Contains("broken.menu:2:") == true, "Menu diagnostic omitted filename/line.");
            Reject(() => ComponentConfigMenus.Open(invalid, "broken"), "Malformed menu");
            Write(invalid, "bin-exp/broken.menu", "$FILE \"../escape.ini\"\nx=[TEXTBOX]");
            Reject(() => ComponentConfigMenus.Open(invalid, "broken"), "Target file escape");
            Write(invalid, "bin-exp/broken.menu", new string('#', ComponentConfigMenus.MaximumDescriptorBytes + 1));
            Check(ComponentConfigMenus.Read(invalid).Entries.Single(x => x.ComponentId == "broken").Error?.Contains("KiB limit") == true, "Oversized descriptor accepted.");
            Write(invalid, "bin-exp/broken.menu", "$FILE \"settings.ini\"\nx=[TEXTBOX]");
            Check(ComponentConfigMenus.Read(invalid).Entries.Single(x => x.ComponentId == "broken").Label == "broken", "Missing heading did not fall back to component ID.");

            string absent = Fixture("missing-settings");
            var fresh = ComponentConfigMenus.Open(absent, "easy_start");
            string freshSettings = Path.Combine(absent, "config/easy_start/settings.ini");
            fresh.Save();
            Check(!Directory.Exists(Path.Combine(absent, "config")), "Open/no-op save created the config directory.");
            fresh.Document.Set("name", "New"); fresh.Save();
            Check(File.ReadAllText(freshSettings) == "name=New\n", "Missing settings were not created on actual Save.");
            Write(absent, "config/easy_start/settings.ini", "name=One\nNAME=Two\n");
            Reject(() => ComponentConfigMenus.Open(absent, "easy_start"), "Duplicate target keys");

            string conflicts = Fixture("conflicts");
            string conflictSettings = Write(conflicts, "config/easy_start/settings.ini", Settings);
            var conflict = ComponentConfigMenus.Open(conflicts, "easy_start");
            conflict.Document.Set("name", "Changed");
            string descriptorPath = Path.Combine(conflicts, "bin-exp/easy_start.menu");
            byte[] descriptorBytes = File.ReadAllBytes(descriptorPath);
            File.AppendAllText(descriptorPath, "# changed descriptor\n");
            Reject(conflict.Save, "Changed descriptor");
            Check(File.ReadAllText(conflictSettings) == Settings, "Descriptor conflict partially wrote settings.");
            File.WriteAllBytes(descriptorPath, descriptorBytes);
            Write(conflicts, "wo_packages.ini", Registry.Replace("enabled=0", "enabled=1"));
            Reject(conflict.Save, "Changed registration flags");
            Write(conflicts, "wo_packages.ini", Registry.Replace("wo_easystart.dll", "replacement.dll"));
            Write(conflicts, "bin-exp/replacement.dll", "inert");
            Reject(conflict.Save, "Changed component mapping");
            Write(conflicts, "wo_packages.ini", "# removed\n");
            Reject(conflict.Save, "Removed component");
            Write(conflicts, "wo_packages.ini", Registry);
            File.Delete(Path.Combine(conflicts, "bin-exp/wo_easystart.dll"));
            Reject(conflict.Save, "Removed DLL");
            Check(ComponentConfigMenus.Read(conflicts).Entries.Single().Error?.Contains("DLL is missing") == true, "Missing DLL was not explained.");
            Write(conflicts, "bin-exp/wo_easystart.dll", "inert fixture");
            File.AppendAllText(conflictSettings, "# external\n");
            Reject(conflict.Save, "External settings edit");
            Check(File.ReadAllText(conflictSettings) == Settings + "# external\n", "Conflict lost external edit.");

            string picks = Fixture("pickers");
            Write(picks, "bin-exp/easy_start.menu", "$FILE \"settings.ini\"\ntexture=[FILE:game:media_soviet]\nfolder=[FOLDER:mod:vfx]\nlocal=[FOLDER:config]\n");
            string media = Directory.GetParent(picks)!.FullName;
            Write(media, "media_soviet/texture.dds", "fixture");
            Directory.CreateDirectory(Path.Combine(picks, "vfx"));
            var picker = ComponentConfigMenus.Open(picks, "easy_start");
            var fields = picker.Document.Descriptor.Fields.ToArray();
            Check(picker.Document.PickerRoot(fields[0]) == Path.Combine(media, "media_soviet"), "game picker root mismatch.");
            Check(picker.Document.PickerRoot(fields[1]) == Path.Combine(picks, "vfx"), "mod picker root mismatch.");
            Check(picker.Document.PickerRoot(fields[2]) == Path.Combine(picks, "config", "easy_start"), "config picker root mismatch.");
            picker.Document.Set("texture", "texture.dds"); picker.Save();
            Check(ComponentConfigMenus.Open(picks, "easy_start").Document.Value("texture") == "texture.dds", "Picker did not round-trip relative value.");

            string linked = Fixture("linked-after-open");
            var linkedSession = ComponentConfigMenus.Open(linked, "easy_start");
            linkedSession.Document.Set("name", "Must not escape");
            string outside = Path.Combine(parent, "outside"); Directory.CreateDirectory(outside);
            if (TryDirectoryLink(Path.Combine(linked, "config"), outside))
            {
                linkChecks++;
                Reject(linkedSession.Save, "Config root redirected after opening");
                Reject(() => ComponentConfigMenus.Open(linked, "easy_start"), "Linked host config root");
                Check(!Directory.EnumerateFileSystemEntries(outside).Any(), "Linked target was written.");
            }
            string rootLink = Path.Combine(parent, "runtime-link");
            if (TryDirectoryLink(rootLink, root))
            {
                linkChecks++;
                Check(ComponentConfigMenus.Read(rootLink).Warning != null, "Linked runtime root was not rejected.");
                Reject(() => ComponentConfigMenus.Open(rootLink, "easy_start"), "Linked runtime root");
            }
            string result = $"PASS: {checks} component-menu assertions; {linkChecks}/2 filesystem-link scenarios exercised. No installed data or DLL execution.\n";
            File.WriteAllText(Path.Combine(parent, "results.txt"), result);
            Console.WriteLine(result + parent);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static Dictionary<string, string> Files(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(root, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
    private static bool Same(Dictionary<string, string> left, Dictionary<string, string> right)
        => left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);
    private static bool TryDirectoryLink(string link, string target)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, target); return true; }
            static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
            var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; New-Item -ItemType Junction -Path " + Quote(link) + " -Target " + Quote(target) + " | Out-Null" }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start);
            if (process == null) return false;
            string output = process.StandardOutput.ReadToEnd(), error = process.StandardError.ReadToEnd();
            if (!process.WaitForExit(20000)) { process.Kill(true); return false; }
            return process.ExitCode == 0 && Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or NotSupportedException) { return false; }
    }
}
