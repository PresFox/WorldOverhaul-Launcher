using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class InstallationPathsTests
{
    internal static void Run()
    {
        RunRelocation();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Installation junction regressions require Windows.");
        string sandbox = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "WorldOverhaul-installation-paths-" + Guid.NewGuid().ToString("N")));
        string physical = Path.Combine(sandbox, "Real Steam library");
        string game = Path.Combine(physical, "steamapps", "common", "Game with spaces");
        string runtime = Path.Combine(game, "WorldOverhaul");
        string infrastructure = Path.Combine(runtime, "config", "infrastructure");
        string definition = Path.Combine(infrastructure, "roads", "custom", "road", "definition.ini");
        string alias = Path.Combine(sandbox, "Old Steam alias");
        string secondAlias = Path.Combine(sandbox, "Earlier Steam alias");
        string gameAlias = Path.Combine(sandbox, "Selected installation");
        string outside = Path.Combine(sandbox, "Unrelated files");
        var directoryLinks = new List<string>();
        var fileLinks = new List<string>();
        int checks = 0;
        void Check(bool passed, string message)
        {
            checks++;
            if (!passed) throw new IOException("Installation paths: " + message);
        }
        bool Same(string first, string second) => Path.TrimEndingDirectorySeparator(first).Equals(Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);
        void Reject(Action action, string message)
        {
            checks++;
            try { action(); }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException) { return; }
            throw new IOException("Installation paths accepted " + message);
        }
        void Junction(string link, string target)
        {
            try { CreateJunction(link, target); checks++; }
            finally { if (Directory.Exists(link)) directoryLinks.Add(link); }
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(definition)!);
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(game, "SOVIET64.exe"), "fixture only; never executed");
            const string definitionText = "$INTERNAL_NAME relocation_test\n$NAME_STR \"Relocation test road\"\n";
            File.WriteAllText(definition, definitionText);
            File.WriteAllText(Path.Combine(outside, "settings.ini"), "untouched=1\n");
            File.WriteAllText(Path.Combine(outside, "definition.ini"), definitionText);
            File.WriteAllText(Path.Combine(outside, "component.dll"), "not executable");
            Junction(alias, physical);
            Junction(secondAlias, alias);
            Junction(gameAlias, game);
            string aliasGame = Path.Combine(alias, "steamapps", "common", "Game with spaces");
            string chainedGame = Path.Combine(secondAlias, "steamapps", "common", "Game with spaces");
            Check(Same(InstallationPaths.ResolveDirectory(game), game), "direct physical installation changed");
            Check(Same(InstallationPaths.ResolveDirectory(aliasGame), game), "junction ancestor was not resolved");
            Check(Same(InstallationPaths.ResolveDirectory(gameAlias), game), "selected-root junction was not resolved");
            Check(Same(InstallationPaths.ResolveDirectory(chainedGame), game), "chained junctions were not resolved");
            Check(Same(InstallationPaths.ResolveDirectory(aliasGame + Path.DirectorySeparatorChar), game), "trailing directory separator changed the installation");
            Reject(() => InstallationPaths.ResolveDirectory(Path.Combine(sandbox, "missing")), "missing installation");

            string resolved = InstallationPaths.ResolveDirectory(aliasGame);
            string settings = Configuration.Within(resolved, "WorldOverhaul/config/settings.ini");
            Configuration.SaveAtomic(settings, "value=1\n");
            Configuration.SaveAtomic(settings, "value=2\n", "value=1\n");
            Check(Same(settings, Path.Combine(runtime, "config", "settings.ini")) && File.ReadAllText(settings) == "value=2\n", "canonical configuration write/read");
            Reject(() => Configuration.SaveAtomic(settings, "value=3\n", "value=1\n"), "stale configuration write");
            Check(File.ReadAllText(settings) == "value=2\n", "conflict changed configuration");
            Reject(() => Configuration.Within(resolved, "../escape.ini"), "parent traversal");
            Reject(() => Configuration.Within(resolved, Path.Combine(outside, "settings.ini")), "absolute target");

            string aliasDefinition = Path.Combine(aliasGame, Path.GetRelativePath(game, definition));
            foreach (string[] args in new[] {
                new[] { "--edit-definition", aliasDefinition },
                new[] { "--edit-definition", aliasDefinition, "--game-root", game },
                new[] { "--edit-definition", definition, "--game-root", aliasGame },
                new[] { "--edit-definition", Path.GetRelativePath(game, definition), "--game-root", aliasGame }
            }) {
                var launch = DefinitionEditorLaunch.Parse(args, sandbox) ?? throw new IOException("Editor launch was not parsed.");
                Check(Same(launch.GameRoot, game) && Same(launch.Root, infrastructure) && Same(launch.Source.Path, definition), "editor paths did not retain their physical installation identity");
            }

            string linkedConfig = Path.Combine(runtime, "config", "linked");
            string linkedDlls = Path.Combine(runtime, "bin-exp");
            string linkedRoad = Path.Combine(infrastructure, "roads", "custom", "linked_road");
            Junction(linkedConfig, outside);
            Junction(linkedDlls, outside);
            Junction(linkedRoad, outside);
            Reject(() => Configuration.Within(resolved, "WorldOverhaul/config/linked/settings.ini"), "linked configuration directory");
            Reject(() => Configuration.Within(resolved, "WorldOverhaul/bin-exp/component.dll"), "linked DLL directory");
            Reject(() => PackagePaths.Resolve(runtime, "bin-exp/component.dll"), "linked package DLL directory");
            Reject(() => DefinitionEditorLaunch.Parse(["--edit-definition", Path.Combine(aliasGame, "WorldOverhaul/config/infrastructure/roads/custom/linked_road/definition.ini")]), "linked definition inside an aliased installation");
            string linkedFile = Path.Combine(runtime, "config", "linked-file.ini");
            try {
                File.CreateSymbolicLink(linkedFile, Path.Combine(outside, "settings.ini"));
                fileLinks.Add(linkedFile);
                Reject(() => Configuration.Within(resolved, "WorldOverhaul/config/linked-file.ini"), "linked configuration file");
            }
            catch (UnauthorizedAccessException) { Console.WriteLine("NOTE: leaf symlink fixture needs Windows symlink privilege; mandatory directory-junction checks completed."); }
            catch (IOException error) when ((error.HResult & 0xffff) == 1314) { Console.WriteLine("NOTE: leaf symlink fixture needs Windows symlink privilege; mandatory directory-junction checks completed."); }

            string workshop = Path.Combine(physical, "steamapps", "workshop", "content", "784150", "42");
            Directory.CreateDirectory(workshop);
            string aliasedWorkshop = Path.Combine(alias, Path.GetRelativePath(physical, workshop));
            string absentWorkshop = Path.Combine(alias, "not-installed");
            var inventory = new SteamResult(SteamInventory.AppId, "fixture", [
                new(42, 5, aliasedWorkshop, 123, 456, 0, 0), new(43, 1, "", 0, 0, 0, 0), new(44, 1, absentWorkshop, 0, 0, 0, 0)
            ]);
            var normalized = SteamInventory.NormalizeFolders(inventory);
            Check(Same(normalized.Items[0].Folder, workshop), "Workshop installation alias was not resolved");
            Check(normalized.Items[0] == (inventory.Items[0] with { Folder = normalized.Items[0].Folder }), "Workshop metadata changed during normalization");
            Check(normalized.Items[1] == inventory.Items[1] && normalized.Items[2] == inventory.Items[2], "missing/uninstalled Workshop folder changed");
            Check(inventory.Items[0].Folder == aliasedWorkshop, "normalization mutated the supplied inventory");
            Check(File.ReadAllText(definition) == definitionText && File.ReadAllText(Path.Combine(outside, "settings.ini")) == "untouched=1\n", "unrelated files changed");
            Console.WriteLine($"PASS: {checks} installation-path checks: ancestor/root/chained junctions, configuration writes, editor identity, Workshop paths and inner-link rejection.");
        }
        finally
        {
            Cleanup(sandbox, directoryLinks, fileLinks);
        }
    }

    private static void RunRelocation()
    {
        string sandbox = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "WorldOverhaul-installation-paths-" + Guid.NewGuid().ToString("N")));
        string original = Path.Combine(sandbox, "First location"), moved = Path.Combine(sandbox, "Completely different folder");
        string unrelated = Path.Combine(sandbox, "Unrelated working directory");
        string previousWorkingDirectory = Environment.CurrentDirectory;
        void Check(bool passed, string message) { if (!passed) throw new IOException("Executable-relative discovery: " + message); }
        try
        {
            Directory.CreateDirectory(Path.Combine(original, "WorldOverhaul/include"));
            Directory.CreateDirectory(unrelated);
            File.WriteAllText(Path.Combine(original, "SOVIET64.exe"), "fixture only; never executed");
            File.WriteAllText(Path.Combine(unrelated, "SOVIET64.exe"), "different fixture; never executed");
            Environment.CurrentDirectory = unrelated;
            Check(Configuration.DiscoverGameRoot(Path.Combine(original, "WorldOverhaul/include")) == original,
                "working directory overrode the executable location");
            // Only these two generated directories are moved, inside the owned sandbox.
            foreach (string directory in new[] { original, moved })
                if (!Path.GetFullPath(directory).StartsWith(sandbox + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Unexpected relocation fixture destination.");
            Directory.Move(original, moved);
            Check(!Directory.Exists(original), "old location still exists");
            Check(Configuration.DiscoverGameRoot(Path.Combine(moved, "WorldOverhaul/include")) == moved,
                "the relocated launcher retained its old installation");
            string orphan = Path.Combine(sandbox, "Orphan launcher/include");
            Directory.CreateDirectory(orphan);
            bool rejected = false;
            try { Configuration.DiscoverGameRoot(orphan); }
            catch (IOException) { rejected = true; }
            Check(rejected, "an unrelated working-directory game was selected");
            Console.WriteLine("PASS: executable-relative discovery after relocation without junctions; unrelated working-directory game ignored.");
        }
        finally
        {
            Environment.CurrentDirectory = previousWorkingDirectory;
            Cleanup(sandbox, [], []);
        }
    }

    internal static void RunUi()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Installation junction regressions require Windows.");
        string sandbox = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "WorldOverhaul-installation-paths-" + Guid.NewGuid().ToString("N")));
        string physical = Path.Combine(sandbox, "Current Steam library");
        string game = Path.Combine(physical, "steamapps", "common", "Game");
        string runtime = Path.Combine(game, "WorldOverhaul");
        string alias = Path.Combine(sandbox, "Old Steam location");
        var directoryLinks = new List<string>();
        MainWindow? window = null;
        bool suppressSteam = SelfTests.SuppressSteamRefresh, suppressRemote = SelfTests.SuppressRemoteFeeds;
        void Check(bool valid, string message) { if (!valid) throw new IOException("Installation startup: " + message); }
        try
        {
            Directory.CreateDirectory(runtime);
            File.WriteAllText(Path.Combine(game, "SOVIET64.exe"), "fixture only; never executed");
            var config = InjectorConfiguration.LoadOrCreate(runtime);
            string originalConfig = File.ReadAllText(config.FilePath);
            try { CreateJunction(alias, physical); }
            finally { if (Directory.Exists(alias)) directoryLinks.Add(alias); }
            SelfTests.SuppressSteamRefresh = true;
            SelfTests.SuppressRemoteFeeds = true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true }).SetupWithoutStarting();
            window = new MainWindow(Path.Combine(alias, "steamapps", "common", "Game"));
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var log = SessionLog.Current ?? throw new IOException("Startup did not create its session log.");
            Check(log.FilePath.Equals(Path.Combine(runtime, "logs", "gui_injector.log"), StringComparison.OrdinalIgnoreCase), "session log retained the junction alias");
            Check(Directory.Exists(Path.Combine(runtime, "screenshots")), "startup screenshots directory was not created under the real root");
            foreach (string page in new[] { "settings", "diagnostics" })
            {
                window.Navigate(page);
                Dispatcher.UIThread.RunJobs();
                Check(window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text?.Contains(game, StringComparison.OrdinalIgnoreCase) == true), page + " does not display the physical game root");
            }
            Check(!log.Text.Contains("Linked directories are not supported", StringComparison.Ordinal) && !log.Text.Contains("Action failed", StringComparison.Ordinal), "a startup page failed");
            Check(!log.Text.Contains("SteamAPI_Init starting", StringComparison.Ordinal), "headless startup contacted Steam");
            Check(File.ReadAllText(config.FilePath) == originalConfig, "startup changed existing injector settings");
            window.Close(); window = null;
            Dispatcher.UIThread.RunJobs();
            Console.WriteLine("PASS: headless launcher startup through an ancestor junction; physical-root log/settings/diagnostics and shutdown. No Steam or game launch.");
        }
        finally
        {
            window?.Close();
            SelfTests.SuppressSteamRefresh = suppressSteam;
            SelfTests.SuppressRemoteFeeds = suppressRemote;
            Cleanup(sandbox, directoryLinks, []);
        }
    }

    private static void CreateJunction(string link, string target)
    {
        // Generated fixture paths are passed only to mklink; cleanup never goes through cmd.
        if (link.IndexOfAny(['"', '%', '!']) >= 0 || target.IndexOfAny(['"', '%', '!']) >= 0)
            throw new IOException("Unsupported character in junction fixture path.");
        var start = new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        using var process = Process.Start(start) ?? throw new IOException("Could not create the junction test process.");
        string stdout = process.StandardOutput.ReadToEnd(), stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(20000)) { process.Kill(true); throw new IOException("Timed out creating the junction fixture."); }
        if (process.ExitCode != 0 || !Directory.Exists(link) || (File.GetAttributes(link) & FileAttributes.ReparsePoint) == 0)
            throw new IOException("Mandatory junction fixture failed: " + stdout + stderr);
    }

    private static void Cleanup(string sandbox, List<string> directoryLinks, List<string> fileLinks)
    {
        string relative = Path.GetRelativePath(Path.GetTempPath(), sandbox);
        if (Path.GetFileName(relative) != relative || !relative.StartsWith("WorldOverhaul-installation-paths-", StringComparison.Ordinal))
            throw new IOException("Refusing unexpected installation-path fixture cleanup.");
        // Delete each link itself first. Never recursively remove a path with fixture links in it.
        foreach (string link in fileLinks.AsEnumerable().Reverse()) File.Delete(link);
        foreach (string link in directoryLinks.AsEnumerable().Reverse()) Directory.Delete(link, false);
        if (Directory.Exists(sandbox)) Directory.Delete(sandbox, true);
    }
}
