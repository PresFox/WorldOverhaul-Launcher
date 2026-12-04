using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Globalization;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace WorldOverhaul.Injector;

internal static class LaneLightDialogTests
{
    // The caller creates an isolated runtime snapshot; never pass an installation.
    // This method owns headless application setup for the combined selector suite.
    internal static void Run(string runtime, string output)
    {
        Directory.CreateDirectory(output);
        CheckRanges();
        SelfTests.SuppressRemoteFeeds = SelfTests.SuppressSteamRefresh = true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        string settings = Path.Combine(runtime, "config/core/settings.ini");
        byte[]? originalSettings = File.Exists(settings) ? File.ReadAllBytes(settings) : null;
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "# Fixture-specific eras\neraOn=1\nold=BEFORE_1945\nmid=1945_1999\nlate=FROM_2000\n");
        var owner = new Window { Width = 1200, Height = 850 }; owner.Show(); Pump();
        try
        {
            var catalogue = new RoadCatalogue(runtime, "mid");
            string infrastructure = Path.Combine(runtime, "config/infrastructure");
            var source = InfrastructureDefinitions.Read(infrastructure, "roads").First(d => d.Error == null && d.Original.Contains("$LANE_ADD"));
            var draft = new DefinitionDraft(infrastructure, "roads", source);
            var layout = new RoadLayoutDraft(draft, catalogue);
            var lane = layout.Lanes[0];
            var library = new RoadContentLibrary(runtime);
            var entries = library.Load(RoadContentKind.Lights);
            var native = entries.First(e => LaneLightDialog.IsNative(e) && catalogue.Lights.Any(l => l.Id == e.Id));
            var preset = catalogue.Lights.Single(l => l.Id == native.Id);
            layout.ReplaceLaneLight(lane, layout.CreateLaneLight(lane, preset, "LEFT", .35, null));
            string baseline = draft.Text;
            var requests = new List<string?>();
            (LaneLightDialog Dialog, Task<LaneLightDialogResult?> Result) Open()
            {
                var dialog = new LaneLightDialog(layout, lane, runtime, requests.Add);
                var result = dialog.ShowDialog<LaneLightDialogResult?>(owner); Pump(); return (dialog, result);
            }

            var first = Open();
            Check(requests.Count == 0 && draft.Text == baseline, "opening changes nothing");
            Check(Find<WrapPanel>(first.Dialog, "LaneLightChoices").Children[0].Name == "LaneLightChoice_none", "None is the first model choice");
            Check(Find<WrapPanel>(first.Dialog, "LaneLightChoices").Children.Select(c => c.Bounds.Y).Distinct().Count() > 1, "model buttons wrap");
            Check(first.Dialog.GetVisualDescendants().OfType<Image>().Count(i => i.Name?.StartsWith("LaneLightPreview_") == true && i.Source != null) == 3, "three authored previews");
            Check(first.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Mid · 1945–1999"), "INI year badges");
            Check(first.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Position on lane"), "placement label");
            Check(Find<TextBlock>(first.Dialog, "LaneLightLivePreviewNotice").Text == "Changes will be visible on the preview right away", "approved footer message");
            Check(!first.Dialog.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "LaneLightOffset" || c.Name?.StartsWith("LaneLightPosition_") == true), "position and offset controls are replaced by the lane strip");
            var initialLight = layout.Lights.Single(l => ReferenceEquals(l.Lane, lane));
            Check(Near(Find<LaneLightPlacementStrip>(first.Dialog, "LaneLightStrip").MarkerAcross, layout.LightCenter(initialLight)) && Find<NumericUpDown>(first.Dialog, "LaneLightSpacing").Value == 20, "existing pole position and implicit spacing loaded");
            if (native.Data["era"]?["mid"]?["preview_top"] == null)
                Check(!Find<LaneLightPlacementStrip>(first.Dialog, "LaneLightStrip").HasTopPreview, "missing top preview uses the placement marker");
            Render(first.Dialog, Path.Combine(output, "lane-lights-selector.png"));
            CheckTopPreview(first.Dialog, initialLight, native, output);
            CheckStripScale(layout, lane, first.Dialog, initialLight, native);
            CheckCompactFooter(first.Dialog);
            Click(Find<Button>(first.Dialog, "ApplyLaneLight"));
            Check(first.Result.Result?.Light is { Spacing: null }, "unchanged Apply retains absent spacing");
            Check(draft.Text == baseline && requests.Last() == null, "Apply returns a result without saving or mutating the road");
            layout.ReplaceLaneLight(lane, first.Result.Result!.Light);
            Check(draft.Text == baseline, "committing unchanged selection preserves text");

            var placement = Open();
            double initialAcross = Find<LaneLightPlacementStrip>(placement.Dialog, "LaneLightStrip").MarkerAcross;
            Click(Find<Button>(placement.Dialog, "LaneLightMoveDown"));
            Check(Near(Find<LaneLightPlacementStrip>(placement.Dialog, "LaneLightStrip").MarkerAcross, initialAcross + .1), "down arrow moves the marker toward the next lane");
            Find<NumericUpDown>(placement.Dialog, "LaneLightSpacing").Value = 31.25m; Pump();
            var temporaryLight = PreviewLight();
            Check(temporaryLight.Spacing == 31.25 && Near(temporaryLight.Offset, .45) && temporaryLight.Position == "LEFT", "strip movement requests a live temporary preview while retaining the original anchor");
            Check(draft.Text == baseline, "live preview does not mutate the road draft");
            Click(Find<Button>(placement.Dialog, "LaneLightMoveUp"));
            Check(Near(Find<LaneLightPlacementStrip>(placement.Dialog, "LaneLightStrip").MarkerAcross, initialAcross) && Near(PreviewLight().Offset, .35), "up arrow reverses the down nudge");
            Click(Find<Button>(placement.Dialog, "CancelLaneLight"));
            Check(placement.Result.Result == null && requests.Last() == null && draft.Text == baseline, "Cancel restores preview and discards selection changes");

            layout.ReplaceLaneLight(lane, layout.CreateLaneLight(lane, preset, "RIGHT", .35, null));
            string rightBaseline = draft.Text;
            var rightPlacement = Open();
            double rightAcross = Find<LaneLightPlacementStrip>(rightPlacement.Dialog, "LaneLightStrip").MarkerAcross;
            Click(Find<Button>(rightPlacement.Dialog, "LaneLightMoveDown"));
            var rightTemporary = PreviewLight();
            Check(Near(Find<LaneLightPlacementStrip>(rightPlacement.Dialog, "LaneLightStrip").MarkerAcross, rightAcross + .1) && rightTemporary.Position == "RIGHT" && Near(rightTemporary.Offset, .25), "down moves in the same visual direction for right-anchored lights");
            Click(Find<Button>(rightPlacement.Dialog, "ApplyLaneLight"));
            Check(rightPlacement.Result.Result?.Light is { Position: "RIGHT" } appliedRight && Near(appliedRight.Offset, .25), "Apply returns the nudged right-anchor placement");
            Check(draft.Text == rightBaseline && requests.Last() == null, "Apply remains local until the caller commits");
            layout.ReplaceLaneLight(lane, layout.CreateLaneLight(lane, preset, "LEFT", .35, null));
            Check(draft.Text == baseline, "restoring the fixture anchor leaves its definition unchanged");

            var none = Open(); Click(Find<Button>(none.Dialog, "LaneLightChoice_none"));
            Check(!Find<Button>(none.Dialog, "EditLaneLight").IsEnabled && !Find<Grid>(none.Dialog, "LaneLightPlacement").IsEnabled, "None disables edit and placement");
            Click(Find<Button>(none.Dialog, "ApplyLaneLight"));
            Check(none.Result.Result is { Light: null } && draft.Text == baseline, "None is distinct from Cancel and is still local");

            var invalid = Open();
            Find<NumericUpDown>(invalid.Dialog, "LaneLightSpacing").Text = "not a number"; Pump();
            Check(!Find<Button>(invalid.Dialog, "ApplyLaneLight").IsEnabled, "invalid raw numeric input disables Apply");
            Click(Find<Button>(invalid.Dialog, "ApplyLaneLight")); Check(invalid.Dialog.IsVisible, "invalid text cannot apply a stale valid value");
            invalid.Dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); Pump();
            Check(invalid.Result.Result == null && requests.Last() == null, "Escape restores preview");
            var close = Open(); Click(Find<Button>(close.Dialog, "LaneLightMoveDown")); close.Dialog.Close(); Pump();
            Check(close.Result.Result == null && requests.Last() == null && draft.Text == baseline, "window close restores preview");

            var copy = Open(); int count = library.Load(RoadContentKind.Lights).Count;
            Click(Find<Button>(copy.Dialog, "EditLaneLight"));
            var nested = copy.Dialog.OwnedWindows.OfType<RoadContentEditorDialog>().Single();
            Check(nested.Title == "Add light", "Native edit opens an independent copy draft");
            Check(Find<TextBox>(nested, "ContentName").Text?.EndsWith(" - Copy") == true, "Native copy has an editable copy name");
            Click(Find<Button>(nested, "CancelRoadContent")); Pump();
            if (nested.IsVisible && nested.OwnedWindows.Any()) Click(nested.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Discard changes"));
            Wait(() => !nested.IsVisible && Find<Button>(copy.Dialog, "EditLaneLight").IsEnabled);
            Check(library.Load(RoadContentKind.Lights).Count == count && draft.Text == baseline, "cancelled Native copy publishes no catalogue entry");
            copy.Dialog.Close(); Pump();

            var custom = entries.FirstOrDefault(e => !LaneLightDialog.IsNative(e) && catalogue.Lights.Any(l => l.Id == e.Id));
            if (custom != null)
            {
                var existing = Open(); Click(Find<Button>(existing.Dialog, "LaneLightChoice_" + custom.Id)); Click(Find<Button>(existing.Dialog, "EditLaneLight"));
                var nestedExisting = existing.Dialog.OwnedWindows.OfType<RoadContentEditorDialog>().Single();
                Check(nestedExisting.Title == "Edit light" && Find<TextBox>(nestedExisting, "ContentName").Text == custom.Name, "non-Native edit opens existing catalogue entry");
                Click(Find<Button>(nestedExisting, "CancelRoadContent")); Wait(() => !nestedExisting.IsVisible); existing.Dialog.Close(); Pump();
            }

            string? oldPreview = native.Data["era"]?["old"]?["preview"]?.GetValue<string>();
            if (oldPreview != null)
            {
                string file = Configuration.Within(native.Folder, oldPreview); byte[] image = File.ReadAllBytes(file);
                try
                {
                    File.Delete(file); var missing = Open();
                    Check(Find<TextBlock>(missing.Dialog, "LaneLightMissingPreview_old").IsVisible, "missing preview has an explicit placeholder");
                    Render(missing.Dialog, Path.Combine(output, "lane-lights-missing-preview.png")); missing.Dialog.Close(); Pump();
                }
                finally { File.WriteAllBytes(file, image); }
            }
            File.WriteAllText(settings, "old=BEFORE_1910\nmid=1910_1959\nlate=FROM_1960\n");
            var reread = Open(); Check(reread.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Mid · 1910–1959"), "each dialog opening rereads Core settings"); reread.Dialog.Close(); Pump();
            File.WriteAllText(settings, "old=BEFORE_1910\n");
            var unavailable = Open(); Check(unavailable.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Old · Years unavailable"), "missing ranges never substitute fallback years"); unavailable.Dialog.Close(); Pump();
            Check(draft.Text == baseline && File.ReadAllText(source.Path) == source.Original, "all UI interactions leave source definition unchanged");
            Console.WriteLine("PASS lane Lights UI: wrapping choices, authored era previews, INI years, visual lane placement in both anchor orientations, local live preview, unchanged Apply, None, cancellation, invalid input, Native/non-Native nested editing and missing previews.");

            RoadLight PreviewLight()
            {
                var previewDraft = new DefinitionDraft(infrastructure, "roads", source) { Text = requests.Last() ?? throw new IOException("Expected a temporary road preview.") };
                var previewLayout = new RoadLayoutDraft(previewDraft, catalogue);
                return previewLayout.Lights.Single(l => ReferenceEquals(l.Lane, previewLayout.Lanes[0]));
            }
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); Pump();
            if (originalSettings != null) File.WriteAllBytes(settings, originalSettings); else File.Delete(settings);
        }
    }

    private static void CheckRanges()
    {
        var ranges = CoreEraRanges.Parse("\uFEFF# Custom periods\r\neraOn=true\r\nOLD=\"before_1945\"\r\nmid=1945_1999\r\nlate=from_2000\r\n");
        Check(ranges.Error == null && ranges.Badge("old") == "Old · Before 1945" && ranges.Badge("late") == "Late · 2000 onward", "Core range grammar and boundaries");
        foreach (string invalid in new[] { "", "old=BEFORE_1930\nmid=1931_1979\nlate=FROM_1980", "old=BEFORE_1930\nmid=1930_1979\nlate=FROM_1979", "old=BEFORE_1930\nmid=1930_1979\nlate=FROM_1980\nOLD=BEFORE_1930", "old=BEFORE_+1930\nmid=1930_1979\nlate=FROM_1980", "old=BEFORE_1930\nmid=1930_2147483647\nlate=FROM_2147483647", "eraOn=yes\nold=BEFORE_1930\nmid=1930_1979\nlate=FROM_1980" })
            Check(CoreEraRanges.Parse(invalid).Error != null, "invalid/missing/overlapping/duplicate ranges unavailable");
        Check(CoreEraRanges.Parse("old=BEFORE_-10\nmid=-10_9\nlate=FROM_10").Error == null, "signed int32 years match Core");
    }
    private static void CheckTopPreview(LaneLightDialog dialog, RoadLight light, RoadContentEntry entry, string output)
    {
        var strip = Find<LaneLightPlacementStrip>(dialog, "LaneLightStrip");
        double originalAcross = strip.MarkerAcross;
        string relative = "mid/lane_strip_test_" + Guid.NewGuid().ToString("N") + ".png";
        string path = Configuration.Within(entry.Folder, relative);
        var fixtureData = (JsonObject)entry.Data.DeepClone();
        var fixtureEntry = entry with { Data = fixtureData };
        var era = (JsonObject)fixtureData["era"]!["mid"]!;
        try
        {
            // Synthetic test artwork only: a translucent top silhouette exercises
            // the existing PNG path without inventing an authored model preview.
            using (var image = new SKBitmap(128, 48))
            {
                using (var canvas = new SKCanvas(image))
                {
                    canvas.Clear(SKColors.Transparent);
                    using var paint = new SKPaint { Color = new SKColor(244, 190, 55), IsAntialias = true };
                    canvas.DrawRoundRect(new SKRect(4, 19, 124, 29), 3, 3, paint);
                    canvas.DrawCircle(12, 24, 10, paint);
                }
                using var png = SKImage.FromBitmap(image);
                using var encoded = png.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                encoded.SaveTo(stream);
            }
            era["preview_top"] = relative;
            strip.SetLight(light, fixtureEntry, reloadAssets: true); Pump();
            Check(strip.HasTopPreview && Near(strip.MarkerAcross, originalAcross), "optional authored top path renders without moving the pole base");
            Render(dialog, Path.Combine(output, "lane-lights-top-preview-fixture.png"));

            foreach (string unavailable in new[] { "mid/does_not_exist.png", "../outside-entry.png" })
            {
                era["preview_top"] = unavailable;
                strip.SetLight(light, fixtureEntry, reloadAssets: true); Pump();
                Check(!strip.HasTopPreview && Near(strip.MarkerAcross, originalAcross) && Find<Button>(dialog, "ApplyLaneLight").IsEnabled, "missing or escaping top preview leaves placement usable");
            }
            File.WriteAllText(path, "Invalid preview fixture"); era["preview_top"] = relative;
            strip.SetLight(light, fixtureEntry, reloadAssets: true); Pump();
            Check(!strip.HasTopPreview && Near(strip.MarkerAcross, originalAcross) && Find<Button>(dialog, "ApplyLaneLight").IsEnabled, "invalid top image falls back without invalidating placement");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            strip.SetLight(light, entry, reloadAssets: true); Pump();
        }
    }
    private static void CheckStripScale(RoadLayoutDraft layout, RoadLane lane, LaneLightDialog dialog, RoadLight light, RoadContentEntry entry)
    {
        var strip = Find<LaneLightPlacementStrip>(dialog, "LaneLightStrip");
        double originalWidth = lane.Width, originalHeight = strip.Height;
        int index = layout.Lanes.IndexOf(lane);
        RoadLane? neighbour = index + 1 < layout.Lanes.Count ? layout.Lanes[index + 1] : index > 0 ? layout.Lanes[index - 1] : null;
        double neighbourWidth = neighbour?.Width ?? 0;
        try
        {
            Check(LaneLightPlacementStrip.PixelsPerMetre == 20, "lane-strip scale is twenty pixels per metre");
            lane.Width += 1; strip.SetLight(light, entry); Pump();
            Check(Near(strip.Height - originalHeight, 20), "one extra metre of selected lane increases strip height without zooming");
            lane.Width = originalWidth; strip.SetLight(light, entry); Pump();
            if (neighbour != null)
            {
                neighbour.Width += 1; strip.SetLight(light, entry); Pump();
                Check(Near(strip.Height - originalHeight, 10), "one extra metre of bordering lane adds only its visible half to strip height");
            }
        }
        finally
        {
            lane.Width = originalWidth;
            if (neighbour != null) neighbour.Width = neighbourWidth;
            strip.SetLight(light, entry); Pump();
        }
        Check(Near(strip.Height, originalHeight), "restoring lane widths restores the fixed-scale strip height");
    }
    private static void CheckCompactFooter(LaneLightDialog dialog)
    {
        double originalWidth = dialog.Width, originalHeight = dialog.Height;
        try
        {
            dialog.Width = 850; dialog.Height = 550; Pump();
            foreach (string name in new[] { "EditLaneLight", "LaneLightLivePreviewNotice", "CancelLaneLight", "ApplyLaneLight" })
            {
                var control = Find<Control>(dialog, name);
                Point? origin = control.TranslatePoint(default, dialog);
                Check(origin is { } p && p.X >= 0 && p.Y >= 0 && p.X + control.Bounds.Width <= dialog.Bounds.Width + 1 && p.Y + control.Bounds.Height <= dialog.Bounds.Height + 1, "compact dialog keeps footer controls inside the window: " + name);
            }
        }
        finally { dialog.Width = originalWidth; dialog.Height = originalHeight; Pump(); }
    }
    private static T Find<T>(Window window, string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static bool Near(double actual, double expected) => Math.Abs(actual - expected) < 1e-8;
    private static void Check(bool condition, string why) { if (!condition) throw new IOException("Lane Lights UI: " + why); }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    private static void Wait(Func<bool> ready) { for (int i = 0; i < 250; i++) { Pump(); if (ready()) return; Thread.Sleep(20); } throw new IOException("Lane Lights UI: modal operation did not complete."); }
    private static void Render(Window window, string path)
    {
        Pump(); using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)); bitmap.Render(window); bitmap.Save(path);
    }
}
