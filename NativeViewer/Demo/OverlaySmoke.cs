using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace NativeViewerDemo;

// Exercises only managed controls; no native HWND, engine, or installed data writes.
internal static class OverlaySmoke
{
    static readonly string[] GroupNames = ["LightOverlay", "SeasonOverlay", "EraOverlay", "ResetOverlay"];
    static readonly string[] FlagNames = ["LightControl", "SeasonControl", "EraControl", "ResetViewControl"];

    public static int Run(string output, string? background)
    {
        try {
            var defaults = new NativeViewerViewport();
            foreach (var name in FlagNames) {
                if (typeof(NativeViewerViewport).GetField(name + "Property", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not StyledProperty<bool>)
                    throw new Exception($"{name} is not a bindable StyledProperty<bool>");
                if ((bool)typeof(NativeViewerViewport).GetProperty(name)!.GetValue(defaults)!)
                    throw new Exception($"{name} must default to hidden");
            }
            var viewport = new NativeViewerViewport { LightControl = true, SeasonControl = true, EraControl = true, ResetViewControl = true };
            var factory = typeof(NativeViewerViewport).GetMethod("CreateOverlayContent", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var strip = (Control)factory.Invoke(viewport, null)!;
            strip.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
            strip.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
            strip.Margin = new Thickness(8);
            strip.MaxWidth = 1084;
            var grid = new Grid { Background = new SolidColorBrush(Color.FromRgb(66, 89, 52)) };
            using var bitmap = background is null ? null : new Bitmap(background);
            if (bitmap is not null) grid.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Fill });
            grid.Children.Add(strip);
            var window = new Window { Width = 1100, Height = 350, Content = grid, SystemDecorations = SystemDecorations.None };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var groups = GroupNames.Select(name => strip.GetVisualDescendants().OfType<Border>().Single(x => x.Name == name)).ToArray();
            foreach (var group in groups)
                if (!IsTranslucent(group.Background)) throw new Exception($"{group.Name} has no translucent glass background");
            if (!groups[0].GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Time"))
                throw new Exception("Time panel must have a Time label");
            if (groups.Any(group => Math.Abs(group.Bounds.Height - groups[0].Bounds.Height) > 1))
                throw new Exception("All four glass panels must have the same compact height");
            var buttons = strip.GetVisualDescendants().OfType<Button>().Where(x => x.Name is not null && (x.Name.StartsWith("Season") || x.Name.StartsWith("Era") || x.Name == "ResetView")).ToArray();
            if (buttons.Length != 7) throw new Exception($"Expected 7 buttons, found {buttons.Length}");
            var timeSlider = strip.GetVisualDescendants().OfType<Slider>().Single();
            var clock = strip.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "TimeOfDayLabel");
            if (timeSlider.Name != "DaylightSlider" || timeSlider.Minimum != 0 || timeSlider.Maximum != 24 ||
                timeSlider.TickFrequency != .25 || timeSlider.SmallChange != .25 || !timeSlider.IsSnapToTickEnabled)
                throw new Exception("Time slider must cover 0–24 hours in quarter-hour steps");
            CheckTime(12, "12:00");
            timeSlider.Value = 0; CheckTime(0, "00:00");
            timeSlider.Value = 24; CheckTime(24, "24:00");
            timeSlider.Value = 9.5; CheckTime(9.5f, "09:30");
            void CheckTime(float expected, string label) {
                if (timeSlider.Value != expected || viewport.SelectedTimeOfDay != expected || clock.Text != label)
                    throw new Exception($"Expected time {expected}/{label}, got slider={timeSlider.Value}, selected={viewport.SelectedTimeOfDay}, label={clock.Text}");
            }
            NativeViewerSeason? season = null; NativeViewerEra? era = null;
            viewport.SeasonChanged += value => season = value;
            viewport.EraChanged += value => era = value;
            buttons.Single(x => x.Name == "SeasonWinter").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            buttons.Single(x => x.Name == "EraOld").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (season != NativeViewerSeason.Winter || viewport.SelectedSeason != season) throw new Exception("Season selection/callback failed");
            if (era != NativeViewerEra.Old || viewport.SelectedEra != era) throw new Exception("Era selection/callback failed");
            for (var i = 0; i < FlagNames.Length; i++) {
                var flag = typeof(NativeViewerViewport).GetProperty(FlagNames[i])!;
                flag.SetValue(viewport, false);
                if (groups[i].IsVisible || groups.Where((_, index) => index != i).Any(group => !group.IsVisible))
                    throw new Exception($"{FlagNames[i]} did not independently hide its group");
                flag.SetValue(viewport, true);
                if (groups.Any(group => !group.IsVisible)) throw new Exception($"{FlagNames[i]} did not restore its group");
                CheckTime(9.5f, "09:30");
            }
            foreach (var flag in FlagNames) typeof(NativeViewerViewport).GetProperty(flag)!.SetValue(viewport, false);
            if (groups.Any(group => group.IsVisible)) throw new Exception("All-off left a visible group");
            foreach (var flag in FlagNames) typeof(NativeViewerViewport).GetProperty(flag)!.SetValue(viewport, true);
            if (groups.Any(group => !group.IsVisible) || viewport.SelectedSeason != season || viewport.SelectedEra != era)
                throw new Exception("Restoring groups lost visibility or selected values");
            CheckTime(9.5f, "09:30");
            Dispatcher.UIThread.RunJobs();
            foreach (var button in buttons) {
                if (!IsTranslucent(button.Background)) throw new Exception($"Button {button.Name} is not translucent");
            }
            CheckLayout(strip, window);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            using (var frame = window.CaptureRenderedFrame() ?? throw new Exception("Missing headless frame")) frame.Save(output);
            window.Width = 650; strip.MaxWidth = 634;
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            CheckLayout(strip, window);
            using (var frame = window.CaptureRenderedFrame() ?? throw new Exception("Missing narrow headless frame"))
                frame.Save(Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + "-narrow.png"));
            window.Close();
            File.WriteAllText(output + ".txt", "PASS: 4 named glass groups; 4 bindable visibility flags default hidden; 7 translucent buttons; time slider 0–24 in quarter-hour steps; noon, midnight, end-of-day and 09:30 labels/selection; time/season/era retained through visibility changes; season/era callbacks; separate-group layout at 1100 and 650 px. Headless only; native popup placement and sun rendering need their separate native checks.\n");
            return 0;
        } catch (Exception error) {
            File.WriteAllText(output + ".txt", error.ToString());
            return 1;
        }
    }

    static void CheckLayout(Control strip, Window window)
    {
        if (strip.Bounds.Width > window.ClientSize.Width || strip.Bounds.Height > window.ClientSize.Height) throw new Exception("Control strip exceeds viewport");
        foreach (var button in strip.GetVisualDescendants().OfType<Button>().Where(x => x.Name is not null && (x.Name.StartsWith("Season") || x.Name.StartsWith("Era") || x.Name == "ResetView"))) {
            var point = button.TranslatePoint(new Point(), strip) ?? throw new Exception("Missing button layout");
            if (point.X < 0 || point.Y < 0 || point.X + button.Bounds.Width > strip.Bounds.Width + 1 || point.Y + button.Bounds.Height > strip.Bounds.Height + 1)
                throw new Exception($"Button {button.Name} exceeds control strip");
        }
        var groupBounds = new List<Rect>();
        foreach (var name in GroupNames) {
            var group = strip.GetVisualDescendants().OfType<Border>().Single(x => x.Name == name);
            var point = group.TranslatePoint(new Point(), strip) ?? throw new Exception("Missing group layout");
            var bounds = new Rect(point, group.Bounds.Size);
            if (bounds.Left < 0 || bounds.Top < 0 || bounds.Right > strip.Bounds.Width + 1 || bounds.Bottom > strip.Bounds.Height + 1)
                throw new Exception($"{name} exceeds the control area");
            if (groupBounds.Any(previous => previous.Intersects(bounds))) throw new Exception($"{name} overlaps another control group");
            groupBounds.Add(bounds);
        }
    }

    static bool IsTranslucent(IBrush? brush) => brush switch {
        ISolidColorBrush solid => solid.Opacity < 1 || solid.Color.A < 255,
        IGradientBrush gradient => gradient.Opacity < 1 || gradient.GradientStops.All(stop => stop.Color.A < 255),
        _ => brush is { Opacity: < 1 }
    };
}
