using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal static class LaneTopPreviewTests
{
    // Run against a fresh isolated tester snapshot. The audit is independently
    // produced from original straight RGBA PNG bytes, not by this decoder.
    internal static void Run(string runtime, string auditPath, string output)
    {
        Directory.CreateDirectory(output);
        string synthetic = Path.Combine(output, "straight-rgba.png");
        File.WriteAllBytes(synthetic, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAB8AAAAZCAYAAADJ9/UkAAAASUlEQVR4nGNgGDFgwf//A+2EUTAKBgYwwlkL/v9DkUlgZKK15Uy0tmDQWj4KRsEoGFzgv4LDaEMAP1iIVkeMAhhY8P8vnD1iAQBiOg08qkKyxgAAAABJRU5ErkJggg=="));
        using (var image = LaneTopPreview.Load(synthetic)!)
        {
            Check(image.MarkerBounds == new SKRectI(2, 8, 6, 11) && image.Base == new SKPoint(4, 9.5f), $"exact RGBA, including alpha; exclude near-colour and near-alpha samples (bounds {image.MarkerBounds}, base {image.Base})");
            Check(image.Bitmap.Width == 31 && image.Bitmap.Height == 25, "transparent margins retained");
            CheckMotion(image, "synthetic");
        }
        using (var legacy = new SKBitmap(31, 25))
        {
            legacy.Erase(SKColors.Transparent);
            for (int y = 4; y < 10; y++) for (int x = 3; x < 12; x++) legacy.SetPixel(x, y, SKColors.Red);
            Save(legacy, Path.Combine(output, "legacy.png"));
        }
        using (var legacy = LaneTopPreview.Load(Path.Combine(output, "legacy.png"))!)
        using (var rendered = new SKBitmap(200, 200))
        using (var canvas = new SKCanvas(rendered))
        {
            Check(legacy.Base == null, "legacy image without marker");
            canvas.Clear(SKColors.Transparent);
            legacy.Draw(canvas, new(100, 100), 0, 20, new(new(-1, 0, -2), new(2, 1, 1)));
            Check(rendered.GetPixel(81, 61).Red == 255 && rendered.GetPixel(138, 118).Red == 255
                && rendered.GetPixel(78, 58).Alpha == 0 && rendered.GetPixel(142, 122).Alpha == 0, "legacy alpha crop uses unchanged model extents");
        }

        using var audit = JsonDocument.Parse(File.ReadAllBytes(auditPath));
        int count = 0;
        foreach (var row in audit.RootElement.EnumerateArray())
        {
            string path = row.GetProperty("path").GetString()!;
            using var asset = LaneTopPreview.Load(Path.Combine(runtime, path));
            Check(asset != null, "load " + path);
            var expected = row.GetProperty("marker").EnumerateArray().Select(n => n.GetInt32()).ToArray();
            Check(asset!.MarkerBounds == new SKRectI(expected[0], expected[1], expected[2], expected[3]), "original PNG marker " + path);
            Check(asset.Bitmap.Width == row.GetProperty("width").GetInt32() && asset.Bitmap.Height == row.GetProperty("height").GetInt32(), "full PNG extent " + path);
            CheckMotion(asset, path);
            count++;
        }
        LaneLightPlacementTests.Run(runtime);
        LaneTreePlacementTests.Run(runtime);
        CaptureDialogs(runtime, output);
        File.WriteAllText(Path.Combine(output, "passed.txt"), $"{count} current top previews: exact RGBA/base/full extent, rotation, 0.1 m = 2 px, resize; legacy fallback; light/tree placement regressions and headless dialogs passed.");
    }

    private static void CheckMotion(LaneTopPreview image, string label)
    {
        // Place away from clipping so the entire canopy/circle and its margins
        // contribute to these comparisons. Model bounds deliberately disagree.
        var bounds = new Bounds3(new(-.1f, 0, -.2f), new(.3f, 1, .4f));
        using (var full = new SKBitmap(image.Bitmap.Width + 128, image.Bitmap.Height + 128))
        using (var canvas = new SKCanvas(full))
        {
            canvas.Clear(SKColors.Transparent);
            var anchor = image.Base!.Value;
            image.Draw(canvas, new(anchor.X + 64, anchor.Y + 64), 0, 20, bounds);
            for (int y = 0; y < image.Bitmap.Height; y++) for (int x = 0; x < image.Bitmap.Width; x++)
            {
                // The output uses premultiplied colour. Alpha coverage is exact,
                // so it independently proves no crop/stretch, even for faint circles.
                Check(full.GetPixel(x + 64, y + 64).Alpha == image.Bitmap.GetPixel(x, y).Alpha, "full authored coverage at 20 px/m " + label);
            }
        }
        foreach (float angle in new[] { 0f, 90f, 180f, 270f, 37f })
        {
            using var first = Draw(1024, 512.5f);
            using var nudged = Draw(1024, 514.5f);
            using var wider = Draw(1224, 512.5f);
            for (int y = 0; y < 1022; y++)
            {
                // Arbitrary-angle rasterization may round a filtered channel by
                // one or two levels after translating its floating-point matrix.
                int tolerance = angle == 37 ? 2 : 0;
                Check(SamePixels(first.GetPixelSpan().Slice(y * first.RowBytes, first.RowBytes), nudged.GetPixelSpan().Slice((y + 2) * nudged.RowBytes, first.RowBytes), tolerance), $"two-pixel nudge {label}, angle {angle}, row {y}");
                Check(SamePixels(first.GetPixelSpan().Slice(y * first.RowBytes, first.RowBytes), wider.GetPixelSpan().Slice(y * wider.RowBytes + 100 * 4, first.RowBytes), tolerance), $"resize keeps scale and base {label}, angle {angle}, row {y}");
            }
            SKBitmap Draw(int width, float y)
            {
                var bitmap = new SKBitmap(width, 1024);
                using var canvas = new SKCanvas(bitmap); canvas.Clear(SKColors.Transparent);
                image.Draw(canvas, new(width / 2f, y), angle, 20, bounds); return bitmap;
            }
        }
    }

    private static bool SamePixels(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int tolerance)
    {
        if (a.SequenceEqual(b)) return true;
        for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > tolerance) return false;
        return true;
    }

    private static void CaptureDialogs(string runtime, string output)
    {
        SelfTests.SuppressRemoteFeeds = SelfTests.SuppressSteamRefresh = true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        string infrastructure = Path.Combine(runtime, "config/infrastructure");
        var source = InfrastructureDefinitions.Read(infrastructure, "roads").First(d => d.Error == null && d.Original.Contains("road_test_trees_mixed"));
        var catalogue = new RoadCatalogue(runtime, "mid");
        var layout = new RoadLayoutDraft(new DefinitionDraft(infrastructure, "roads", source), catalogue);
        var lane = layout.Lanes[0];
        var owner = new Window { Width = 1200, Height = 950 }; owner.Show(); Pump();
        try
        {
            foreach (string era in new[] { "old", "mid", "late" })
            foreach (string id in new[] { "side_1", "center_2" })
            {
                catalogue.ViewEra(era);
                var preset = catalogue.Lights.Single(p => p.Id == id);
                layout.ReplaceLaneLight(lane, layout.CreateLaneLight(lane, preset, "LEFT", .3, null));
                var dialog = new LaneLightDialog(layout, lane, runtime, _ => { });
                _ = dialog.ShowDialog<LaneLightDialogResult?>(owner); Pump();
                var strip = Find<LaneLightPlacementStrip>(dialog, "LaneLightStrip");
                Check(strip.HasTopPreview, "authored light top visible: " + id + " " + era);
                double across = strip.MarkerAcross;
                var before = StripBitmap(strip);
                Click(Find<Button>(dialog, "LaneLightMoveDown"));
                using var after = StripBitmap(strip);
                Save(before, Path.Combine(output, $"strip-light-{id}-{era}-before.png"));
                Save(after, Path.Combine(output, $"strip-light-{id}-{era}-after.png"));
                Render(dialog, Path.Combine(output, $"light-{id}-{era}.png"));
                Check(Math.Abs(strip.MarkerAcross - across - .1) < 1e-6, "light dialog 0.1 m nudge");
                CheckMarkerShift(before, after, 2, id + " " + era); before.Dispose();
                Render(dialog, Path.Combine(output, $"light-{id}-{era}.png"));
                double height = strip.Height;
                dialog.Width = 850; Pump();
                Check(strip.Height == height, "light resize preserves metre scale");
                Render(dialog, Path.Combine(output, $"light-{id}-{era}-narrow.png"));
                dialog.Close(); Pump();
            }
            foreach (string era in new[] { "old", "mid", "late" })
            foreach (string hole in new[] { "tree_hole_default_8", "tree_hole_native_5", "tree_hole_plain_6" })
            {
                catalogue.ViewEra(era);
                var tree = layout.CreateLaneTree(lane, "strom"); tree.HoleId = hole;
                layout.ReplaceLaneTree(lane, tree);
                var dialog = new LaneTreeDialog(layout, lane, runtime, _ => { });
                _ = dialog.ShowDialog<LaneTreeDialogResult?>(owner); Pump();
                Click(Find<Button>(dialog, "NextLaneTree"));
                var strip = Find<LaneTreePlacementStrip>(dialog, "LaneTreeStrip");
                Check(strip.HasTopPreview, "tree and hole top visible " + hole);
                double across = strip.MarkerAcross;
                using var before = StripBitmap(strip);
                Click(Find<Button>(dialog, "LaneTreeMoveDown"));
                using var after = StripBitmap(strip);
                Save(before, Path.Combine(output, $"strip-tree-{hole}-{era}-before.png"));
                Save(after, Path.Combine(output, $"strip-tree-{hole}-{era}-after.png"));
                Render(dialog, Path.Combine(output, $"tree-{hole}-{era}.png"));
                Check(Math.Abs(strip.MarkerAcross - across - .1) < 1e-6, "tree dialog 0.1 m nudge");
                CheckMarkerShift(before, after, 2, hole + " " + era);
                Render(dialog, Path.Combine(output, $"tree-{hole}-{era}.png"));
                double height = strip.Height; dialog.Width = 850; Pump();
                Check(strip.Height == height, "tree resize preserves metre scale");
                Render(dialog, Path.Combine(output, $"tree-{hole}-{era}-narrow.png"));
                dialog.Close(); Pump();
            }
        }
        finally { foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); Pump(); }
        Check(File.ReadAllText(source.Path) == source.Original, "headless previews do not save the definition");
    }

    private static void CheckMarkerShift(SKBitmap before, SKBitmap after, float expected, string context)
    {
        var a = BlueBounds(before); var b = BlueBounds(after);
        Check(Math.Abs(a.MidX - b.MidX) < .01 && Math.Abs(b.MidY - a.MidY - expected) < .01, "visible authored base moves exactly two pixels: " + context);
    }
    private static SKRectI BlueBounds(SKBitmap image)
    {
        int l = image.Width, r = -1, t = image.Height, b = -1;
        for (int y = 0; y < image.Height; y++) for (int x = image.Width / 2 - 60; x < image.Width / 2 + 60; x++)
        {
            var c = image.GetPixel(x, y);
            // A one-pixel authored outline can cover four output pixels at a
            // half-pixel anchor. Detect its blue chroma after compositing, not
            // exact original RGBA (that is checked before filtering above).
            if (c.Red < 110 && c.Blue - c.Red > 100 && c.Green - c.Red > 55 && c.Blue - c.Green > 35)
            { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
        }
        Check(r >= l, "authored blue outline remains visible, without oversized dot"); return new(l, t, r + 1, b + 1);
    }
    private static SKBitmap StripBitmap(Control strip)
    {
        var bitmap = (Bitmap)strip.GetVisualDescendants().OfType<Image>().Single().Source!;
        using var stream = new MemoryStream(); bitmap.Save(stream); return SKBitmap.Decode(stream.ToArray());
    }
    private static void Render(Window window, string path)
    { Pump(); using var image = new RenderTargetBitmap(new((int)window.Bounds.Width, (int)window.Bounds.Height), new(96, 96)); image.Render(window); image.Save(path); }
    private static void Save(SKBitmap image, string path) { using var data = image.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(path, data.ToArray()); }
    private static T Find<T>(Window window, string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    private static void Check(bool condition, string why) { if (!condition) throw new IOException("Placement anchor: " + why); }
}
