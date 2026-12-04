using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

// Opt-in native integration check. Uses real assets read-only and the preview's
// normal private cache. All edits stay in the draft; no input or focus changes.
internal static class RoadNativePreviewTests
{
    private static string definition = "", output = "";
    internal static int Run(string file, string evidence)
    {
        definition = Path.GetFullPath(file); output = Path.GetFullPath(evidence);
        Directory.CreateDirectory(output);
        return AppBuilder.Configure<TestApp>().UsePlatformDetect().StartWithClassicDesktopLifetime([]);
    }

    public sealed class TestApp : Application
    {
        public override void Initialize()
        {
            Styles.Add(new FluentTheme());
            Styles.Add(new Style(selector => selector.OfType<Popup>()) {
                Setters = { new Setter(Popup.PlacementConstraintAdjustmentProperty, PopupPositionerConstraintAdjustment.None) }
            });
        }
        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var request = DefinitionEditorLaunch.Parse(["--edit-definition", definition])!;
                if (request.Family != "roads") throw new IOException("Native road preview test requires a road definition.");
                var draft = new DefinitionDraft(request.Root, request.Family, request.Source);
                var preview = new RoadNativePreview(draft, request.GameRoot, false,
                    message => File.AppendAllText(Path.Combine(output, "native.log"), message + Environment.NewLine));
                var layout = new Grid { RowDefinitions = new("*,280"), Margin = new(16), RowSpacing = 12 };
                layout.Children.Add(new TextBlock { Text = "Offscreen road preview integration", VerticalAlignment = VerticalAlignment.Top });
                Grid.SetRow(preview, 1); layout.Children.Add(preview);
                var window = new Window {
                    Width = 1280, Height = 900, Content = layout, ShowActivated = false, ShowInTaskbar = false,
                    SystemDecorations = SystemDecorations.None, WindowStartupLocation = WindowStartupLocation.Manual,
                    Position = new PixelPoint(-14000, -14000), Title = "Offscreen road preview verification"
                };
                window.Opened += async (_, _) => {
                    window.Position = new PixelPoint(-14000, -14000);
                    int code = await VerifyAsync(window, preview, draft);
                    desktop.Shutdown(code);
                };
                desktop.MainWindow = window;
            }
            base.OnFrameworkInitializationCompleted();
        }
    }

    private static async Task<int> VerifyAsync(Window window, RoadNativePreview preview, DefinitionDraft draft)
    {
        byte[] original = File.ReadAllBytes(definition);
        string originalText = draft.Text;
        Process? helper = null;
        string? privateDraft = null;
        var states = new Dictionary<string, JsonElement>();
        Exception? failure = null;
        try
        {
            var viewport = preview.Viewport ?? throw new IOException("Native viewer helper is missing from the publication.");
            await WaitAsync(() => Task.FromResult(viewport.Client != null), "Native viewport did not become ready");
            var client = viewport.Client!; helper = Process.GetProcessById(client.ProcessId);
            var initial = await WaitStateAsync(client, state => !string.IsNullOrEmpty(state.GetProperty("road").GetString()) &&
                state.GetProperty("season").GetString() == "grow" && state.GetProperty("roadEra").GetString() == "mid",
                "Road did not load with Grow season and Mid era");
            await WaitAsync(() => Task.FromResult(!viewport.IsLoadingEra && viewport.SelectedSeason == NativeViewerSeason.Spring && viewport.SelectedEra == NativeViewerEra.Mid),
                "Initial season/era controls did not select Spring and Mid");
            await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
            Check(viewport.EraControl, "Completed initial load did not enable the era controls");
            var status = (TextBlock)typeof(RoadNativePreview).GetField("status", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(preview)!;
            Check(!status.IsVisible && string.IsNullOrEmpty(status.Text), "Completed initial load retained a loading/error banner: " + status.Text);
            window.UpdateLayout();
            // Inspect the first frame at the final embedded size before invoking
            // Reset: a test reset must not hide failed startup initialization.
            initial = await WaitStateAsync(client, state => GetClientRect(client.WindowHandle, out var size) &&
                size.Right > 1 && size.Bottom > 1 && state.GetProperty("width").GetInt32() == size.Right &&
                state.GetProperty("height").GetInt32() == size.Bottom, "Native viewport did not finish its initial resize");
            privateDraft = initial.GetProperty("road").GetString()!;
            Check(initial.GetProperty("embedded").GetBoolean(), "Renderer is not embedded");
            Check(initial.GetProperty("surfaceLayers").GetArrayLength() > 0, "Road has no rendered surface layers");
            Check(GetAncestor(client.WindowHandle, 2) == window.TryGetPlatformHandle()!.Handle, "Native child belongs to another window");
            Check(GetWindowRect(client.WindowHandle, out var bounds) && bounds.Right < 0, "Native child escaped the offscreen window");
            Check(Math.Abs(preview.Bounds.Height - 280) < 1 && preview.Bounds.Bottom <= window.Bounds.Height, "Native preview does not occupy the bottom 280px row");
            Check(initial.GetProperty("roadSourceDefinition").GetString() == definition, "Private draft lost its source definition context");
            Check(!string.Equals(privateDraft, definition, StringComparison.OrdinalIgnoreCase), "Preview used the installed definition as its editable draft");
            var initialCamera = initial.GetProperty("camera");
            Check(Math.Abs(initialCamera.GetProperty("pitch").GetDouble() + Math.PI / 2) < .001 &&
                Math.Abs(initialCamera.GetProperty("yaw").GetDouble() + Math.PI / 2) < .001,
                "Initial road camera is not top-down with the road left to right");
            states["initial"] = initial;

            await client.ResetViewAsync();
            var framed = await client.GetStateAsync();
            states["framed"] = framed;
            await client.MoveCameraAsync(0, 0, 5, 0, 0);
            string preservedCamera = (await client.GetStateAsync()).GetProperty("camera").GetRawText();
            var model = new RoadLayoutDraft(draft, new RoadCatalogue(Directory.GetParent(draft.Root)!.Parent!.FullName));
            model.Lanes[0].Width += 2; model.Apply();
            preview.Refresh();
            await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
            Check(File.Exists(privateDraft) && File.ReadAllText(privateDraft) == draft.Text, "Draft width change did not reach preview");
            var widened = await client.GetStateAsync();
            Check(widened.GetProperty("camera").GetRawText() == preservedCamera, "Refreshing the draft moved the camera");
            await client.ResetViewAsync();
            states["widened"] = await client.GetStateAsync();
            Check(states["widened"].GetProperty("camera").GetRawText() != framed.GetProperty("camera").GetRawText(), "Reset view did not follow the wider road");
            draft.Text = originalText; preview.Refresh();
            await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
            Check(File.ReadAllText(privateDraft) == originalText, "Original draft did not return to preview");
            await client.ResetViewAsync();
            states["restored"] = await client.GetStateAsync();
            Check(states["restored"].GetProperty("camera").GetRawText() == framed.GetProperty("camera").GetRawText(), "Restoring the road did not restore reset framing");

            var eraControls = ReadOverlays(viewport).Single(popup => popup.Child?.Name == "EraOverlay").Child!;
            var spinner = eraControls.GetVisualDescendants().OfType<Control>().Single(control => control.Name == "EraLoadingSpinner");
            var loadingLabel = eraControls.GetVisualDescendants().OfType<TextBlock>().Single(control => control.Name == "EraLoadingLabel");
            var changingEra = viewport.SetRoadEraAsync("late");
            Check(viewport.IsLoadingEra, "Programmatic era change did not report loading before awaiting it");
            Check(spinner.IsEffectivelyVisible && loadingLabel.IsEffectivelyVisible && loadingLabel.Text == "Loading era…", "Era loading indicator is missing");
            var loadingPopup = TopLevel.GetTopLevel(eraControls)!;
            loadingPopup.UpdateLayout();
            using (var image = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(loadingPopup.Bounds.Width), (int)Math.Ceiling(loadingPopup.Bounds.Height)))) {
                image.Render(loadingPopup);image.Save(Path.Combine(output, "era-loading.png"));
            }
            await changingEra;
            Check(!viewport.IsLoadingEra && !spinner.IsEffectivelyVisible && !loadingLabel.IsEffectivelyVisible, "Era loading indicator remained after completion");
            states["late"] = await WaitStateAsync(client, state => state.GetProperty("roadEra").GetString() == "late", "Late era did not load");
            Check(viewport.SelectedEra == NativeViewerEra.Late, "Completed era change did not update selection");
            bool invalidRejected = false;
            try { await viewport.SetRoadEraAsync("invalid-era"); }
            catch (ArgumentException) { invalidRejected = true; }
            Check(invalidRejected && !viewport.IsLoadingEra && !spinner.IsEffectivelyVisible, "Invalid era was accepted or left loading active");
            using (var canceled = new CancellationTokenSource())
            {
                canceled.Cancel();
                bool cancellationObserved = false;
                try { await viewport.SetRoadEraAsync("old", canceled.Token); }
                catch (OperationCanceledException) { cancellationObserved = true; }
                Check(cancellationObserved && !viewport.IsLoadingEra && !spinner.IsEffectivelyVisible, "Canceled era change left loading active");
            }
            preview.ViewEra("default");
            states["default"] = await WaitStateAsync(client, state => state.GetProperty("roadEra").GetString() == "default", "Default era did not return");
            await WaitAsync(() => Task.FromResult(!viewport.IsLoadingEra), "Default era change left loading active");
            await client.SetTimeOfDayAsync(0);
            states["night"] = await client.GetStateAsync();
            Check(states["night"].GetProperty("timeOfDay").GetDouble() == 0, "Night command was not applied");
            await VerifyLightOverridesAsync(preview, draft, client, privateDraft, states);
            await client.SetTimeOfDayAsync(12);
            long frames = states["night"].GetProperty("renderedFrames").GetInt64();
            await client.RenderFrameAsync();
            states["day"] = await WaitStateAsync(client, state => state.GetProperty("renderedFrames").GetInt64() > frames, "Embedded renderer did not produce a frame");
            Check(states["day"].GetProperty("timeOfDay").GetDouble() == 12, "Day command was not applied");
            var overlays = ReadOverlays(viewport);
            Check(overlays.Count() == 4, "Expected four native overlay groups");
            GetWindowRect(client.WindowHandle, out bounds);
            foreach (var popup in overlays)
            {
                Check(popup.IsOpen, "An enabled overlay did not open");
                nint handle = TopLevel.GetTopLevel(popup.Child!)!.TryGetPlatformHandle()!.Handle;
                Check(GetWindowRect(handle, out var panel) && panel.Right < 0, "Overlay escaped the offscreen window");
                Check(panel.Left >= bounds.Left && panel.Right <= bounds.Right && panel.Top >= bounds.Top && panel.Bottom <= bounds.Bottom, "Overlay extends outside the native viewport");
                Check(GetWindow(handle, 4) == window.TryGetPlatformHandle()!.Handle, "Overlay belongs to another window");
                Check(GetForegroundWindow() != handle, "Diagnostic overlay took keyboard focus");
            }
            Check(GetForegroundWindow() != window.TryGetPlatformHandle()!.Handle && GetForegroundWindow() != client.WindowHandle, "Diagnostic took keyboard focus");
            // The user may continue using other apps during this offscreen test.
            // Reject our windows taking focus, not an unrelated foreground change.
        }
        catch (Exception error) { failure = error; }
        finally
        {
            window.Close(); // Exercise native detachment before wrapper cleanup.
            preview.Dispose();
            if (helper != null)
            {
                try { await helper.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20)); }
                catch (Exception error) { failure ??= new IOException("Native helper remained alive after parent close", error); }
                helper.Dispose();
            }
            if (privateDraft != null)
            {
                try { await WaitAsync(() => Task.FromResult(!File.Exists(privateDraft)), "Private preview draft was not cleaned up", 10); }
                catch (Exception error) { failure ??= error; }
            }
            if (!SHA256.HashData(original).AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(definition))))
                failure ??= new IOException("Installed source definition changed during preview test");
        }
        File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new { passed = failure == null, sourcePreserved = File.ReadAllBytes(definition).AsSpan().SequenceEqual(original), states, error = failure?.ToString() }, new JsonSerializerOptions { WriteIndented = true }));
        if (failure != null) { Console.Error.WriteLine(failure); return 1; }
        Console.WriteLine("PASS: offscreen embedded road preview, Grow/Mid startup, era loading indicator and cancellation cleanup, private draft refresh, native light override/None/latest-selection/Cancel roundtrips, camera/time/season/era preservation, reset framing, native rendering, parent-close cleanup, source preservation. No native image capture is provided by renderFrame.");
        return 0;
    }

    private static async Task VerifyLightOverridesAsync(RoadNativePreview preview, DefinitionDraft draft,
        NativeViewerClient client, string privateDraft, Dictionary<string, JsonElement> states)
    {
        // Flush waits for the loadRoad IPC acknowledgement and era synchronization;
        // a private-file write alone does not establish that the scene changed.
        await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
        string draftBefore = draft.Text;
        var baseline = await client.GetStateAsync();
        var viewport = preview.Viewport!;
        var selectedEra = viewport.SelectedEra;
        var selectedSeason = viewport.SelectedSeason;
        var catalogue = new RoadCatalogue(Directory.GetParent(draft.Root)!.Parent!.FullName,
            baseline.GetProperty("roadEra").GetString()!);
        var layout = new RoadLayoutDraft(draft, catalogue);
        var original = layout.Lights.FirstOrDefault(light => light.Lane != null && light.CatalogueId.Length > 0)
            ?? throw new IOException("Native light override check requires a catalogue light on a lane.");
        var lane = original.Lane!;
        int originalBillboards = baseline.GetProperty("billboardCount").GetInt32();
        int originalInstances = baseline.GetProperty("modelInstances").GetArrayLength();
        Check(originalBillboards > 0, "Native light override fixture has no lamp effects");

        void Preserved(JsonElement state, string expectedText)
        {
            Check(draft.Text == draftBefore, "Temporary light preview modified the road draft");
            Check(File.ReadAllText(privateDraft) == expectedText, "Acknowledged preview did not retain the latest override text");
            foreach (string key in new[] { "camera", "timeOfDay", "season", "roadEra" })
                Check(state.GetProperty(key).GetRawText() == baseline.GetProperty(key).GetRawText(),
                    "Temporary light preview changed " + key);
            Check(viewport.SelectedEra == selectedEra && viewport.SelectedSeason == selectedSeason,
                "Temporary light preview changed the viewing controls");
        }

        string none = layout.PreviewLaneLight(lane, null);
        preview.PreviewOverride(none);
        await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var noLight = await client.GetStateAsync(); states["lightOverrideNone"] = noLight;
        Preserved(noLight, none);
        Check(noLight.GetProperty("billboardCount").GetInt32() < originalBillboards &&
            noLight.GetProperty("modelInstances").GetArrayLength() < originalInstances,
            "None did not remove the selected lane's native light models and effects");

        preview.PreviewOverride(null);
        await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var restored = await client.GetStateAsync(); states["lightOverrideRestored"] = restored;
        Preserved(restored, draftBefore);
        Check(restored.GetProperty("billboardCount").GetInt32() == originalBillboards &&
            restored.GetProperty("modelInstances").GetRawText() == baseline.GetProperty("modelInstances").GetRawText(),
            "Cancelling None did not restore the original native light placements");

        var first = original.Copy(); first.Offset += .1;
        var latest = original.Copy(); latest.Offset += .7; latest.Spacing = layout.LightSpacing(original) * 2;
        string latestText = layout.PreviewLaneLight(lane, latest);
        preview.PreviewOverride(layout.PreviewLaneLight(lane, first));
        preview.PreviewOverride(latestText);
        await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var changed = await client.GetStateAsync(); states["lightOverrideLatest"] = changed;
        Preserved(changed, latestText);
        double latestX = layout.LightCenter(latest), firstX = layout.LightCenter(first);
        var nativeLights = changed.GetProperty("modelInstances").EnumerateArray()
            .Where(instance => instance.GetProperty("id").GetString()!.StartsWith("road_object_", StringComparison.Ordinal)).ToArray();
        Check(nativeLights.Any(instance => Math.Abs(instance.GetProperty("position").GetProperty("x").GetDouble() - latestX) < .001),
            "Native light bases did not move to the latest temporary position");
        Check(!nativeLights.Any(instance => Math.Abs(instance.GetProperty("position").GetProperty("x").GetDouble() - firstX) < .001),
            "An older temporary light position remained in the native scene");
        Check(changed.GetProperty("billboardCount").GetInt32() < originalBillboards,
            "Native light spacing did not update from the latest temporary selection");

        preview.PreviewOverride(null);
        await preview.FlushAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var canceled = await client.GetStateAsync(); states["lightOverrideCanceled"] = canceled;
        Preserved(canceled, draftBefore);
        Check(canceled.GetProperty("billboardCount").GetInt32() == originalBillboards &&
            canceled.GetProperty("modelInstances").GetRawText() == baseline.GetProperty("modelInstances").GetRawText(),
            "Cancel did not restore the original native scene after temporary position/spacing changes");
    }

    private static IEnumerable<Popup> ReadOverlays(NativeViewerViewport viewport) =>
        (IEnumerable<Popup>)typeof(NativeViewerViewport).GetField("overlays", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(viewport)!;
    private static async Task<JsonElement> WaitStateAsync(NativeViewerClient client, Func<JsonElement, bool> ready, string message)
    {
        JsonElement state = default;
        await WaitAsync(async () => { state = await client.GetStateAsync(); return ready(state); }, message);
        return state;
    }
    private static async Task WaitAsync(Func<Task<bool>> ready, string message, int seconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline) { if (await ready()) return; await Task.Delay(50); }
        throw new IOException(message);
    }
    private static void Check(bool condition, string message) { if (!condition) throw new IOException(message); }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
}
