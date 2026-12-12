using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class LaneTreeDialogTests
{
    // Run against a fresh isolated tester snapshot, never an installation.
    internal static void Run(string runtime, string output)
    {
        Directory.CreateDirectory(output);
        SelfTests.SuppressRemoteFeeds = SelfTests.SuppressSteamRefresh = true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        UiAudience.SetCurrentMode(LauncherMode.ContentCreator);
        string settings = Path.Combine(runtime, "config/core/settings.ini");
        byte[]? originalSettings = File.Exists(settings) ? File.ReadAllBytes(settings) : null;
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "old=BEFORE_1945\nmid=1945_1999\nlate=FROM_2000\n");
        var owner = new Window { Width = 1200, Height = 900 }; owner.Show(); Pump();
        try
        {
            string infrastructure = Path.Combine(runtime, "config/infrastructure");
            var source = InfrastructureDefinitions.Read(infrastructure, "roads").First(d => d.Error == null && d.Original.Contains("road_test_trees_mixed"));
            var draft = new DefinitionDraft(infrastructure, "roads", source);
            var catalogue = new RoadCatalogue(runtime, "mid"); var layout = new RoadLayoutDraft(draft, catalogue); var lane = layout.Lanes[0];
            var trees = new TreeContentLibrary(runtime); var families = trees.Families();
            Check(trees.Load().All(e => e.Data["type"]?.GetValue<string>() == "tree"), "tree-only choices");
            var requests = new List<string?>(); string baseline = draft.Text;
            (LaneTreeDialog Dialog, Task<LaneTreeDialogResult?> Result) Open()
            {
                var dialog = new LaneTreeDialog(layout, lane, runtime, requests.Add);
                var result = dialog.ShowDialog<LaneTreeDialogResult?>(owner); Pump(); return (dialog, result);
            }
            var first = Open();
            Check(draft.Text == baseline && requests.Count == 0, "opening changes neither draft nor preview");
            var buttons = Find<WrapPanel>(first.Dialog, "LaneTreeChoices").Children;
            Check(buttons[0].Name == "LaneTreeChoice_none" && buttons[^1].Name == "CreateLaneTreeContent", "None first, Create new last");
            Check(buttons.Count == families.Count + 2, "one button per family");
            Check(buttons.Select(c => c.Bounds.Y).Distinct().Count() > 1, "choices wrap onto another row");
            Check(Find<Image>(first.Dialog, "LaneTreePreview").Source != null, "authored seasonal panorama");
            Check(Find<TextBlock>(first.Dialog, "LaneTreeMatureNotice").Text == "Road preview shows fully grown trees.", "mature-preview warning");
            Render(first.Dialog, Path.Combine(output, "lane-trees-page1.png"));
            var slider = Find<Slider>(first.Dialog, "LaneTreeInitialSize"); var growth = Find<CheckBox>(first.Dialog, "LaneTreeAllowGrowth");
            slider.Value = 100; Pump(); Check(growth.IsChecked == false, "mature size disables growth");
            slider.Value = 70; Pump(); Check(growth.IsChecked == true, "moving away from mature checks growth");
            growth.IsChecked = false; slider.Value = 50; Pump(); Check(growth.IsChecked == false, "manual growth choice remains at smaller sizes");
            Check(Find<TreeHeightGuide>(first.Dialog, "LaneTreeHeightGuide").IsVisible, "young size shows height guide");
            Render(first.Dialog, Path.Combine(output, "lane-trees-height-guide.png"));
            slider.Value = 100; Pump(); Check(!Find<TreeHeightGuide>(first.Dialog, "LaneTreeHeightGuide").IsVisible, "mature hides height guide");
            slider.Value = 20; Pump();
            Check(PreviewPlacement().Size == 125 && growth.IsChecked == true, "20 percent maps to native smallest tree and auto growth");
            Check(draft.Text == baseline, "size preview does not mutate draft");
            Click(Find<Button>(first.Dialog, "NextLaneTree"));
            Check(first.Dialog.Step == 2 && Find<Button>(first.Dialog, "NextLaneTree").Content?.ToString() == "Apply", "second step ends with Apply");
            Check(Find<WrapPanel>(first.Dialog, "LaneTreeChoices").Children[0] is Button firstHole && firstHole.Content?.ToString() == "Tree hole", "plain soil option keeps Tree hole label and is first");
            Check(first.Dialog.GetVisualDescendants().OfType<Image>().Count(i => i.Name?.StartsWith("LaneTreeHolePreview_") == true && i.Source != null) == 3, "three authored era hole previews");
            Check(first.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Mid · 1945–1999"), "era badges use current installation INI");
            Check(PreviewPlacement().HoleId == "tree_hole_plain_6", "existing selected hole is retained");
            double across = Find<LaneTreePlacementStrip>(first.Dialog, "LaneTreeStrip").MarkerAcross;
            Click(Find<Button>(first.Dialog, "LaneTreeMoveDown"));
            Check(Math.Abs(Find<LaneTreePlacementStrip>(first.Dialog, "LaneTreeStrip").MarkerAcross - across - .1) < 1e-8, "nudge moves across lane in preview coordinates");
            Find<NumericUpDown>(first.Dialog, "LaneTreeSpacing").Value = 16.5m; Pump();
            Check(PreviewPlacement().Spacing == 16.5 && draft.Text == baseline, "spacing previews locally");
            Click(Find<Button>(first.Dialog, "LaneTreeHoleChoice_tree_hole_default_8"));
            Check(PreviewPlacement().HoleId == "tree_hole_default_8", "plain soil is an explicit catalogue reference");
            Render(first.Dialog, Path.Combine(output, "lane-trees-page2.png"));
            CheckCompactFooter(first.Dialog);
            Click(Find<Button>(first.Dialog, "BackLaneTree"));
            Check(first.Dialog.Step == 1 && slider.Value == 20 && growth.IsChecked == true, "Back retains size and growth");
            Click(Find<Button>(first.Dialog, "NextLaneTree")); Click(Find<Button>(first.Dialog, "NextLaneTree"));
            Check(first.Result.Result?.Placement is { HoleId: "tree_hole_default_8", Size: 125, Growth: true, Spacing: 16.5 }, "Apply returns complete placement");
            Check(requests.Last() == null && draft.Text == baseline, "Apply restores temporary preview and leaves commit to caller");

            var unchanged = Open(); Click(Find<Button>(unchanged.Dialog, "NextLaneTree")); Click(Find<Button>(unchanged.Dialog, "NextLaneTree"));
            layout.ReplaceLaneTree(lane, unchanged.Result.Result!.Placement);
            Check(draft.Text == baseline, "unchanged Apply does not rewrite placement or neighbouring content");
            var cancel = Open(); Find<Slider>(cancel.Dialog, "LaneTreeInitialSize").Value = 60; Pump(); Click(Find<Button>(cancel.Dialog, "CancelLaneTree"));
            Check(cancel.Result.Result == null && requests.Last() == null && draft.Text == baseline, "Cancel discards changes and restores preview");
            var escape = Open(); Find<Slider>(escape.Dialog, "LaneTreeInitialSize").Value = 40; Pump(); escape.Dialog.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape }); Pump();
            Check(escape.Result.Result == null && requests.Last() == null, "Escape restores preview");

            var none = Open(); Click(Find<Button>(none.Dialog, "LaneTreeChoice_none"));
            Check(!Find<Slider>(none.Dialog, "LaneTreeInitialSize").IsEnabled && !Find<Button>(none.Dialog, "EditLaneTree").IsEnabled, "None disables tree settings");
            Click(Find<Button>(none.Dialog, "NextLaneTree")); Check(!Find<Grid>(none.Dialog, "LaneTreePlacement").IsEnabled, "None disables placement"); Click(Find<Button>(none.Dialog, "NextLaneTree"));
            Check(none.Result.Result is { Placement: null } && draft.Text == baseline, "None returns removal, distinct from Cancel");

            layout.ReplaceLaneTree(lane, null); string withoutTree = draft.Text;
            var add = Open(); var selected = families.First(f => f.Variants.Any(e => e.InternalName == "strom")); Click(Find<Button>(add.Dialog, "LaneTreeChoice_" + selected.Key));
            Check(PreviewPlacement().HoleId == "tree_hole_default_8" && PreviewPlacement().Size == 1, "new tree defaults to Tree hole and mature");
            Click(Find<Button>(add.Dialog, "NextLaneTree")); Find<NumericUpDown>(add.Dialog, "LaneTreeSpacing").Text = "bad"; Pump();
            Check(!Find<Button>(add.Dialog, "NextLaneTree").IsEnabled, "invalid spacing cannot apply stale values"); add.Dialog.Close(); Pump();
            Check(draft.Text == withoutTree && requests.Last() == null, "window close restores unchanged road");

            var edit = Open(); Click(Find<Button>(edit.Dialog, "LaneTreeChoice_" + selected.Key)); Click(Find<Button>(edit.Dialog, "EditLaneTree"));
            var nested = edit.Dialog.OwnedWindows.Single(); Check(nested.Title == "Create tree", "native Edit opens a copy editor"); nested.Close(false); Wait(() => !nested.IsVisible && Find<Button>(edit.Dialog, "EditLaneTree").IsEnabled); edit.Dialog.Close(); Pump();
            Check(trees.Load().Count == families.Sum(f => f.Variants.Count), "cancelled nested edit publishes no tree");
            File.WriteAllText(settings, "old=BEFORE_1910\n");
            var unavailable = Open(); Click(Find<Button>(unavailable.Dialog, "LaneTreeChoice_" + selected.Key)); Click(Find<Button>(unavailable.Dialog, "NextLaneTree"));
            Check(unavailable.Dialog.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Old · Years unavailable"), "bad ranges show explicit unavailable state"); unavailable.Dialog.Close(); Pump();
            Check(File.ReadAllText(source.Path) == source.Original, "UI does not write definition to disk");
            Console.WriteLine("PASS lane Trees UI: grouped choices, two pages, authored previews, initial-height guide and growth, INI years, fixed-scale placement, temporary preview, Apply/Cancel/None, Native copy cancellation and compact footer.");

            LaneTreePlacement PreviewPlacement()
            {
                var temporary = new DefinitionDraft(infrastructure, "roads", source) { Text = requests.Last() ?? throw new IOException("Expected temporary preview text.") };
                var previewLayout = new RoadLayoutDraft(temporary, catalogue); return previewLayout.ReadLaneTree(previewLayout.Lanes[0]) ?? throw new IOException("Expected preview tree.");
            }
        }
        finally
        {
            foreach (var child in owner.OwnedWindows.ToArray()) child.Close(); owner.Close(); Pump();
            if (originalSettings != null) File.WriteAllBytes(settings, originalSettings); else File.Delete(settings);
        }
    }
    private static void CheckCompactFooter(LaneTreeDialog dialog)
    {
        double originalWidth = dialog.Width, originalHeight = dialog.Height;
        try
        {
            dialog.Width = 850; dialog.Height = 560; Pump();
            foreach (string name in new[] { "EditLaneTree", "LaneTreeLivePreviewNotice", "LaneTreeMatureNotice", "CancelLaneTree", "BackLaneTree", "NextLaneTree" })
            {
                var control = Find<Control>(dialog, name); Point? origin = control.TranslatePoint(default, dialog);
                Check(origin is { } p && p.X >= 0 && p.Y >= 0 && p.X + control.Bounds.Width <= dialog.Bounds.Width + 1 && p.Y + control.Bounds.Height <= dialog.Bounds.Height + 1, "compact footer stays inside window: " + name);
            }
        }
        finally { dialog.Width = originalWidth; dialog.Height = originalHeight; Pump(); }
    }
    private static T Find<T>(Window window, string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Check(bool value, string why) { if (!value) throw new IOException("Lane Trees UI: " + why); }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    private static void Wait(Func<bool> ready) { for (int i = 0; i < 250; i++) { Pump(); if (ready()) return; Thread.Sleep(20); } throw new IOException("Lane Trees UI: modal operation did not complete."); }
    private static void Render(Window window, string path) { Pump(); using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96)); bitmap.Render(window); bitmap.Save(path); }
}
