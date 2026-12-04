using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.Headless;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Styling;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace NativeViewerDemo;

internal static class Program {
    internal static string[] Arguments = [];
    [STAThread] public static void Main(string[] args) {
        Arguments = args;
        NativeLayoutSmoke.InitialForeground = NativeLayoutSmoke.GetForegroundWindow();
        if (Optional("--overlay-smoke-output") is { } output) {
            AppBuilder.Configure<DemoApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            Environment.ExitCode = OverlaySmoke.Run(output, Optional("--overlay-background"));
            return;
        }
        AppBuilder.Configure<DemoApp>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
    internal static string? Optional(string key) { int i = Array.IndexOf(Arguments, key); return i >= 0 && i + 1 < Arguments.Length ? Arguments[i + 1] : null; }
    internal static float? InitialTime() {
        if (Optional("--time") is not { } text) return null;
        float hour;
        var parts = text.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[0], out var hours) && int.TryParse(parts[1], out var minutes) &&
            hours >= 0 && minutes >= 0 && minutes < 60) hour = hours + minutes / 60f;
        else if (!float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out hour))
            throw new ArgumentException("--time must be decimal hours or HH:mm.");
        if (!float.IsFinite(hour) || hour < 0 || hour > 24) throw new ArgumentOutOfRangeException("--time", "Time must be from 00:00 to 24:00.");
        return hour;
    }
    internal static string Argument(string key) {
        int i = Array.IndexOf(Arguments, key);
        return i >= 0 && i + 1 < Arguments.Length ? Arguments[i + 1] : throw new ArgumentException($"Missing {key}");
    }
}

public sealed class DemoApp : Application {
    public override void Initialize() {
        Styles.Add(new FluentTheme());
        if (Program.Optional("--window-layout-smoke-output") is not null)
            Styles.Add(new Style(selector => selector.OfType<Popup>()) {
                Setters = { new Setter(Popup.PlacementConstraintAdjustmentProperty, PopupPositionerConstraintAdjustment.None) }
            });
    }
    public override void OnFrameworkInitializationCompleted() {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            bool roadDemo = Program.Optional("--road") is not null;
            var status = new TextBlock { Text = "Starting native viewport…", Margin = new Thickness(8) };
            var viewport = new NativeViewerViewport { ViewerExecutable = Program.Argument("--viewer"), GameRoot = Program.Argument("--game-root"),
                ContentRoot = Program.Optional("--content-root"), Road = Program.Optional("--road"), RoadEra = Program.Optional("--road-era") ?? "default",
                RoadLength = float.TryParse(Program.Optional("--road-length"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var roadLength) ? roadLength : 250,
                StartupCommands = Program.Optional("--startup"), Model = Program.Optional("--model"), Material = Program.Optional("--material"),
                Trees = Program.Arguments.Contains("--trees"), TreeCatalogue = Program.Optional("--tree-catalogue"),
                CameraMode = Program.Optional("--camera-mode") == "point-orbit" ? NativeViewerCameraMode.PointOrbit : Enum.TryParse<NativeViewerCameraMode>(Program.Optional("--camera-mode"), true, out var initialMode) ? initialMode : roadDemo ? NativeViewerCameraMode.PointOrbit : NativeViewerCameraMode.Free,
                CameraStart = Enum.TryParse<NativeViewerCameraStart>(Program.Optional("--camera-start"), true, out var cameraStart) ? cameraStart : roadDemo ? NativeViewerCameraStart.Top : null,
                Lighting = Enum.TryParse<NativeViewerLighting>(Program.Optional("--lighting"), true, out var lighting) ? lighting : NativeViewerLighting.Day,
                TimeOfDay = Program.InitialTime(),
                LightControl = true, SeasonControl = true, EraControl = roadDemo, ResetViewControl = true, Interactive = true, Underground = Program.Arguments.Contains("--underground") };
            void Log(string message) {
                if (Program.Optional("--log") is { } path) {
                    try { File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{System.Environment.NewLine}"); } catch { }
                }
            }
            if (roadDemo) {
                viewport.Ready += client => { Log("Native road viewport ready"); client.Diagnostic += Log; };
                viewport.Failed += error => { status.Text = error.Message; status.IsVisible = true; Log(error.ToString()); };
                viewport.SeasonChanged += season => Log($"Selected season: {season}");
                viewport.EraChanged += era => Log($"Road era changed: {era}");
                status.IsVisible = false;
                status.Foreground = Avalonia.Media.Brushes.White;
                status.VerticalAlignment = VerticalAlignment.Top;
                // Keep errors outside native airspace so they remain readable if startup fails.
                DockPanel.SetDock(status, Dock.Top);
                var roadLayout = new DockPanel { Children = { status, viewport } };
                desktop.MainWindow = new Window {
                    Title = "WorldOverhaul road preview — left-drag orbit · wheel zoom", Width = 1100, Height = 350,
                    MinWidth = 640, MinHeight = 260, Content = roadLayout,
                    Background = Avalonia.Media.Brushes.Black, ShowActivated = false
                };
                if (Program.Optional("--window-layout-smoke-output") is { } layoutOutput) {
                    var diagnosticWindow = desktop.MainWindow;
                    diagnosticWindow.ShowInTaskbar = false;
                    diagnosticWindow.SystemDecorations = SystemDecorations.None;
                    diagnosticWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                    diagnosticWindow.Position = new PixelPoint(-14000, -14000);
                    diagnosticWindow.Opened += (_, _) => diagnosticWindow.Position = new PixelPoint(-14000, -14000);
                    viewport.Ready += async _ => await NativeLayoutSmoke.RunAsync(diagnosticWindow, viewport, layoutOutput);
                }
                base.OnFrameworkInitializationCompleted();
                return;
            }
            var input = new ComboBox { ItemsSource = Enum.GetValues<NativeViewerCameraMode>(), SelectedItem = viewport.CameraMode, Width = 100, Margin = new Thickness(8) };
            var underground = new CheckBox { Content = "Underground", IsChecked = viewport.Underground, Margin = new Thickness(8) };
            var sky = new CheckBox { Content = "Sky", IsChecked = true, Margin = new Thickness(8) };
            var terrain = new CheckBox { Content = "Terrain", IsChecked = true, Margin = new Thickness(8) };
            var weather = new ComboBox { ItemsSource = new[] { "day", "sunset", "night" }, SelectedIndex = viewport.Lighting == NativeViewerLighting.Night ? 2 : 0, MinWidth = 110, Margin = new Thickness(8) };
            async Task Send(Func<NativeViewerClient, Task> action) {
                if (viewport.Client is not { } client) return;
                try { await action(client); status.Text = "Command applied"; }
                catch (Exception e) { status.Text = e.Message; }
            }
            input.SelectionChanged += async (_, _) => { if (input.SelectedItem is NativeViewerCameraMode mode) await Send(c => c.SetCameraModeAsync(mode)); };
            underground.IsCheckedChanged += async (_, _) => await Send(c => c.SetUndergroundAsync(underground.IsChecked == true));
            async Task Environment() => await Send(c => c.SetEnvironmentAsync(terrain.IsChecked == true, sky.IsChecked == true, weather.SelectedItem?.ToString() ?? "day"));
            sky.IsCheckedChanged += async (_, _) => await Environment();
            terrain.IsCheckedChanged += async (_, _) => await Environment();
            weather.SelectionChanged += async (_, _) => await Environment();
            float groundElevation = 0;
            viewport.Ready += async client => {
                try {
                    var state = await client.GetStateAsync();
                    groundElevation = state.GetProperty("groundElevation").GetSingle();
                    status.Text = "Native viewport ready — click terrain for camera controls";
                } catch (Exception error) { status.Text = error.Message; }
            };
            viewport.Failed += error => Dispatcher.UIThread.Post(() => status.Text = error.Message);
            viewport.Clicked += click => status.Text = $"{click.Button}: {click.HitKind} {click.ObjectId} at {click.WorldPosition}";
            viewport.SeasonChanged += season => status.Text = $"Selected season: {season}";
            var marker = new NativeViewerPrimitive("demo-sphere", NativeViewerPrimitiveType.Sphere, new(0, 2, 0), new(0, 0, 0), new(2, 2, 2), new(1, .8f, 0));
            var box = new NativeViewerPrimitive("demo-box", NativeViewerPrimitiveType.Box, new(3, 1, 0), new(0, .3f, 0), new(2, 2, 2), new(.2f, .6f, 1));
            var add = new Button { Content = "Add markers", Margin = new Thickness(4) };
            var move = new Button { Content = "Move sphere", Margin = new Thickness(4) };
            var remove = new Button { Content = "Remove markers", Margin = new Thickness(4) };
            add.Click += async (_, _) => await Send(async c => {
                marker = marker with { Position = new(marker.Position.X, groundElevation + 2, 0) };
                box = box with { Position = new(3, groundElevation + 1, 0) };
                await c.AddPrimitiveAsync(marker); await c.AddPrimitiveAsync(box);
            });
            move.Click += async (_, _) => await Send(async c => { marker = marker with { Position = new(marker.Position.X + 1, groundElevation + 2, 0) }; await c.UpdatePrimitiveAsync(marker); });
            remove.Click += async (_, _) => await Send(async c => { await c.RemovePrimitiveAsync(marker.Id); await c.RemovePrimitiveAsync(box.Id); });
            var addBillboard = new Button { Content = "Add billboard", Margin = new Thickness(4), IsEnabled = Program.Optional("--billboard-texture") is not null };
            var removeBillboard = new Button { Content = "Remove billboard", Margin = new Thickness(4), IsEnabled = addBillboard.IsEnabled };
            addBillboard.Click += async (_, _) => await Send(c => c.AddBillboardAsync(new("demo-billboard", Program.Argument("--billboard-texture"), new(0, groundElevation + 4, 0), 2, 2, new(1, 1, 1))));
            removeBillboard.Click += async (_, _) => await Send(c => c.RemoveBillboardAsync("demo-billboard"));
            var addGlow = new Button { Content = "Add lamp glow", Margin = new Thickness(4) };
            var addGround = new Button { Content = "Add ground light", Margin = new Thickness(4) };
            addGround.Click += async (_, _) => await Send(c => c.AddBillboardAsync(new("demo-ground-light", "", new(0, groundElevation, 0), 10, 10, new(1, .9f, .65f), Pickable: false, Style: NativeViewerBillboardStyle.GroundLight, Strength: 1)));
            var removeGlow = new Button { Content = "Remove lamp glow", Margin = new Thickness(4) };
            addGlow.Click += async (_, _) => await Send(c => c.AddBillboardAsync(new("demo-lamp-glow", "", new(0, groundElevation + 4, 0), 2, 2,
                new(1, .8f, .4f), Style: NativeViewerBillboardStyle.LampGlow, Strength: 1)));
            removeGlow.Click += async (_, _) => await Send(c => c.RemoveBillboardAsync("demo-lamp-glow"));
            var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Children = { input, underground, terrain, sky, weather, add, move, remove, addBillboard, removeBillboard, addGlow, removeGlow, addGround } };
            var layout = new DockPanel();
            DockPanel.SetDock(toolbar, Dock.Top); DockPanel.SetDock(status, Dock.Bottom);
            layout.Children.Add(toolbar); layout.Children.Add(status); layout.Children.Add(viewport);
            desktop.MainWindow = new Window { Title = "Native viewport API demonstration", Width = 1000, Height = 700, Content = layout };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
