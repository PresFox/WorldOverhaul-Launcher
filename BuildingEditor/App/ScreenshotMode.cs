using System.Runtime.InteropServices;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.BuildingEditor.App;

/// <summary>
/// The <c>--screenshot &lt;png&gt;</c> path opens the editor, waits for the building,
/// captures a game-rendered frame, saves it, prints the distinct-colour tally and exits. With
/// <c>--underground</c> the underground view is switched on and the capture waits for the
/// underground model; <c>--wireframe</c> switches the wireframe on. A 15 s watchdog guarantees
/// the process always exits.
/// </summary>
internal static class ScreenshotMode
{
    const int SampleGrid = 64;
    const int MinimumColours = 32;

    public static void Run(IClassicDesktopStyleApplicationLifetime desktop, string outputPath, string[] args)
    {
        var location = Program.ResolveBuilding(args, out string gameRoot);
        var window = EditorWindow.ForCapture(location, gameRoot, Program.WorkshopCache(args));
        desktop.MainWindow = window;

        var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        bool done = false;

        async void Finish(int code)
        {
            if (done) return;
            done = true;
            watchdog.Stop();
            Environment.ExitCode = code;
            await window.Host.StopGameRendererAsync();
            desktop.Shutdown();
        }

        void Fail(int code, string message)
        {
            if (done) return;
            Console.Error.WriteLine($"screenshot: {message}");
            EditorLog.Write($"screenshot: {message}");
            Finish(code);
        }

        void OnCaptured(WriteableBitmap? frame)
        {
            using var bitmap = frame;
            if (done) return;
            if (bitmap == null)
            {
                Fail(2, "Could not capture a frame from the game renderer");
                return;
            }
            try
            {
                string full = Path.GetFullPath(outputPath);
                var directory = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                bitmap.Save(full);
                int colours = DistinctColours(bitmap);
                string line = $"screenshot: {bitmap.PixelSize.Width}x{bitmap.PixelSize.Height}, {colours} distinct colours";
                Console.WriteLine(line);
                EditorLog.Write(line);
                Finish(colours < MinimumColours ? 3 : 0);
            }
            catch (Exception ex)
            {
                EditorLog.WriteException("saving the screenshot failed", ex);
                Fail(2, "saving failed: " + ex.Message);
            }
        }

        watchdog.Tick += (_, _) => Fail(2, "no frame rendered within 15 s");
        watchdog.Start();
        StartAsync();

        async void StartAsync()
        {
            try
            {
                await window.BuildingShown;
                if (done) return;
                if (window.Host.Viewport.Scene == null)
                {
                    Fail(2, "The building could not be loaded");
                    return;
                }
                if (Array.IndexOf(args, "--underground") >= 0)
                {
                    // The underground model loads on a worker thread after the building; the view
                    // is switched now and the capture waits for the model (or gives up).
                    window.ShowUndergroundView(true);
                    var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
                    while (window.Host.Viewport.UndergroundScene == null && DateTime.UtcNow < deadline && !done)
                        await Task.Delay(50);
                    if (done) return;
                    if (window.Host.Viewport.UndergroundScene == null)
                    {
                        Fail(2, "no underground model loaded within 8 s (does building.ini declare $UNDERGROUND_MESH_WORKSHOP?)");
                        return;
                    }
                }
                if (Array.IndexOf(args, "--wireframe") >= 0) window.ShowWireframe(true);
                window.Host.Viewport.RequestScreenshot(OnCaptured);
            }
            catch (Exception ex)
            {
                EditorLog.WriteException("screenshot failed", ex);
                Fail(2, ex.Message);
            }
        }
    }

    /// <summary>Distinct RGB values on a 64x64 grid over the frame, ignoring alpha.</summary>
    static int DistinctColours(WriteableBitmap bitmap)
    {
        using var locked = bitmap.Lock();
        int width = locked.Size.Width;
        int height = locked.Size.Height;
        int stride = locked.RowBytes;
        var pixels = new byte[stride * height];
        Marshal.Copy(locked.Address, pixels, 0, pixels.Length);
        var seen = new HashSet<int>();
        for (int gy = 0; gy < SampleGrid; gy++)
            for (int gx = 0; gx < SampleGrid; gx++)
            {
                int x = Math.Min(width - 1, gx * width / SampleGrid);
                int y = Math.Min(height - 1, gy * height / SampleGrid);
                int at = y * stride + x * 4;
                seen.Add(pixels[at] | (pixels[at + 1] << 8) | (pixels[at + 2] << 16));
            }
        return seen.Count;
    }
}
