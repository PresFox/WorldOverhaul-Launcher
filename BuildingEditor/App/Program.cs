using System.Runtime.InteropServices;
using Avalonia;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Tests;

namespace WorldOverhaul.BuildingEditor.App;

internal static class Program
{
    /// <summary>Default fixture for unattended editor screenshots.</summary>
    public const string DefaultBuilding = @"workshop_wip\9000000042\two_floor_test";

    [STAThread]
    public static int Main(string[] args)
    {
        if (Argument(args, "--native-viewer") is { } viewer)
            Environment.SetEnvironmentVariable(
                Viewport.NativeViewer.NativeViewerLocator.EnvironmentVariable, Path.GetFullPath(viewer));
        EditorLog.Sink = FileSink();
        if (args.Contains("--self-test"))
        {
            string? gameRoot = Argument(args, "--game-root") ?? GameRoot.TryDiscover();
            EditorLog.Write($"Self-test starting; game root={gameRoot ?? "(not found)"}");
            return BuildingEditorTests.Run(gameRoot);
        }
        if (args.Contains("--ui-smoke-test"))
        {
            string? outputDirectory = Argument(args, "--ui-smoke-test");
            if (string.IsNullOrEmpty(outputDirectory))
            {
                Console.Error.WriteLine("--ui-smoke-test needs an output directory (where the two screenshots are written).");
                return 2;
            }
            EditorLog.Write($"UI smoke test starting; output={outputDirectory}");
            BuildingEditorTests.HeadlessAppBuilder = BuildApp;
            return BuildingEditorTests.RunUi(outputDirectory);
        }
        int convertIndex = Array.IndexOf(args, "--convert");
        if (convertIndex >= 0)
        {
            string? obj = convertIndex + 1 < args.Length ? args[convertIndex + 1] : null;
            string? folder = convertIndex + 2 < args.Length ? args[convertIndex + 2] : null;
            if (string.IsNullOrEmpty(obj) || string.IsNullOrEmpty(folder))
            {
                Console.Error.WriteLine("--convert needs a model path and a building folder: --convert <model> <folder>");
                return 2;
            }
            string gameRoot = Argument(args, "--game-root") ?? GameRoot.Discover();
            // The command line has no Skia, so glTF textures cannot be decoded here; the converter
            // warns and falls back to the base-colour factor / blankdiffuse. OBJ is unaffected.
            var result = ModelConverter.Convert(obj, folder, GameRoot.MediaRoot(gameRoot));
            Console.WriteLine($"Converted {obj} -> {result.NmfPath}");
            foreach (var warning in result.Warnings) Console.WriteLine($"warning: {warning}");
            Console.WriteLine($"NMF SHA-256 {Sha256Hex(File.ReadAllBytes(result.NmfPath))}");
            return 0;
        }
        try
        {
            BuildApp().StartWithClassicDesktopLifetime(args);
            return Environment.ExitCode;
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("Fatal application exception", ex);
            if (OperatingSystem.IsWindows()) MessageBoxW(0, ex.Message + "\n\nLog: " + LogPath, "Building Editor - startup failed", 0x10);
            else Console.Error.WriteLine(ex);
            return 1;
        }
    }

    public static AppBuilder BuildApp() => AppBuilder.Configure<EditorApp>().UsePlatformDetect().LogToTrace();

    internal static string? Argument(string[] args, string key)
    {
        int index = Array.IndexOf(args, key);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>The building this run should open: --native by $TYPE name, else --building, else
    /// the fixed fixture. A native match is resolved against the game's buildings_types catalogue.</summary>
    internal static BuildingLocation ResolveBuilding(string[] args, out string gameRoot)
    {
        gameRoot = Argument(args, "--game-root") ?? GameRoot.Discover();
        string? native = Argument(args, "--native");
        if (!string.IsNullOrEmpty(native))
        {
            var match = new BuildingSources(gameRoot, WorkshopCache(args)).All(BuildingSource.Native)
                .SingleOrDefault(e => e.Name.Equals(native, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                throw new IOException($"No native building named \"{native}\" (media_soviet/buildings_types/{native}.ini).");
            return match;
        }
        string folder = Argument(args, "--building") ?? Path.Combine(GameRoot.MediaRoot(gameRoot), DefaultBuilding);
        return BuildingStore.LocationOf(folder, gameRoot);
    }

    /// <summary>The --workshop-cache override, or null to use the launcher's default cache path.</summary>
    internal static string? WorkshopCache(string[] args) => Argument(args, "--workshop-cache");

    internal static string LogPath => Path.Combine(AppContext.BaseDirectory, "logs", "building_editor.log");

    /// <summary>Appends to logs\building_editor.log beside the executable; a write failure is not fatal.</summary>
    static Action<string>? FileSink()
    {
        string path = LogPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} Building Editor {typeof(Program).Assembly.GetName().Version} starting; executable={Environment.ProcessPath}; working directory={Environment.CurrentDirectory}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return message =>
        {
            try { File.AppendAllText(path, message + Environment.NewLine); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
    }

    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(nint window, string text, string caption, uint type);
}
