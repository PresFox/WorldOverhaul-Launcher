using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static partial class RoadContentUiTests
{
    const string Lens = "fixture_lamp_glass";
    const double LensStrength = 1.35;

    sealed record LightMaterialFixture(string Pole, string PoleBody, byte[] Mid);

    // Installed lamps have one submaterial. Extend only the test's private Old
    // appearance so switching eras exercises both a one-choice and a two-choice MTL.
    static LightMaterialFixture CreateLightMaterialFixture(RoadContentEntry fixture)
    {
        string Material(string era) => Configuration.Within(fixture.Folder,
            fixture.Data["era"]![era]!["material"]!.GetValue<string>());
        string path = Material("old");
        string original = File.ReadAllText(path);
        var pole = CatalogueMaterialBlocks.Read(original).Single();
        int end = original.IndexOf("$END", StringComparison.OrdinalIgnoreCase);
        Check(end >= 0 && path != Material("mid"), "fixture has a separate Old MTL");
        // The second block deliberately uses a different diffuse map and no bump.
        // Use valid, locally owned texture bytes so the real Save path can validate it.
        string diffuse = CatalogueMaterialTuning.TextureLine.Matches(pole.Value)
            .Single(m => m.Groups["slot"].Value == "0").Groups["file"].Value.Trim('"');
        string folder = Path.GetDirectoryName(path)!;
        File.Copy(Configuration.Within(folder, diffuse), Path.Combine(folder, "fixture_glass.dds"));
        string glass = $"$SUBMATERIAL {Lens}\n$TEXTURE_MTL 0 fixture_glass.dds\n$DIFFUSECOLOR 0.3 0.4 0.5 1\n";
        File.WriteAllText(path, original.Insert(end, glass));
        return new(pole.Key, pole.Value, File.ReadAllBytes(Material("mid")));
    }

    static void CheckLightSubmaterials(Window editor, RoadContentDraft draft)
    {
        var blocks = CatalogueMaterialBlocks.Read(File.ReadAllText(draft.MaterialPath));
        var choices = Find<ComboBox>(editor,"CatalogueSubmaterial");
        Check(choices.IsEffectivelyVisible && choices.Items.Cast<string>().SequenceEqual(blocks.Keys),
            "submaterial dropdown shows every named MTL block, including a single choice");
        Check(choices.SelectedItem is string name && blocks.ContainsKey(name), "an existing submaterial is selected");
        CheckLightMaps(editor, blocks[(string)choices.SelectedItem!]);
        if (draft.SelectedEra == "mid") CheckMaterialLayout(editor, choices, draft.ActiveData["lamps"]!.AsArray().Count);
    }

    static void CheckMaterialLayout(Window editor, ComboBox choices, int originalLampCount)
    {
        var host = (Window)editor.Owner!;
        var material = choices.GetVisualAncestors().OfType<CatalogueModelMaterialControls>().Single();
        var labels = material.GetVisualDescendants().OfType<TextBlock>();
        var heading = labels.Single(text => text.Text == "Material settings");
        var label = labels.Single(text => text.Text == "Submaterial");
        var model = Find<CatalogueModelTable>(editor,"LightModelsTable");
        var bump = Find<Slider>(editor,"CatalogueBumpStrength");
        Rect Box(Control child) => new(child.TranslatePoint(default,editor)!.Value,child.Bounds.Size);
        double Baseline(TextBlock title) => Box(title).Top + title.TextLayout.TextLines[0].Baseline;
        static ScrollViewer Pane(Control child) => child.GetVisualAncestors().OfType<ScrollViewer>().First();
        void CheckRow()
        {
            var lamps = Find<Border>(editor,"LightLampsPanel");
            var lampsTitle = lamps.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Lamps");
            var left = Box(material.GetVisualDescendants().OfType<Border>().Single(b => AutomationProperties.GetName(b) == "Material settings"));
            var right = Box(lamps);
            Check(Math.Abs(left.Top - right.Top) < 2 && Math.Abs(left.Bottom - right.Bottom) < 2 &&
                left.Right <= right.Left && Box(Pane(model)).Bottom <= left.Top + 1,
                $"lower section borders align at {left.Top:F1}–{left.Bottom:F1} and {right.Top:F1}–{right.Bottom:F1}");
            Check(Math.Abs(Baseline(heading) - Baseline(lampsTitle)) < 2,
                $"lower section headings align at {Baseline(heading):F1} and {Baseline(lampsTitle):F1}");
        }
        void CheckReachable(Control child)
        {
            child.BringIntoView(); Pump(); editor.UpdateLayout();
            var bounds = Box(child);
            var viewport = Box(Pane(child));
            Check(bounds.Top >= viewport.Top - 1 && bounds.Bottom <= viewport.Bottom + 1,
                child.Name + " is fully reachable");
        }
        var menu = Box(choices);
        var caption = Box(label);
        Check(Box(heading).Bottom <= menu.Top && caption.Right <= menu.Left &&
            Math.Abs(caption.Center.Y-menu.Center.Y) < 2 && menu.Width < material.Bounds.Width * .75,
            "Submaterial and its compact dropdown share one row below Material settings");
        CheckRow();
        double width = host.Width, height = host.Height;
        try
        {
            host.Width=780; host.Height=580; Pump(); editor.UpdateLayout();
            CheckRow();
            int lastLamp = originalLampCount + 6;
            for (int i = originalLampCount; i < lastLamp; i++) Click(Find<Button>(editor,"AddViewerLamp"));
            CheckReachable(bump);
            var lastStrength = Find<NumericUpDown>(editor,$"Lamp{lastLamp}Strength");
            var leftOffset = Pane(bump).Offset;
            CheckReachable(lastStrength);
            Check(Pane(lastStrength).Offset.Y > 0 && Pane(bump).Offset == leftOffset,
                "scrolling to the last lamp leaves the material controls in place");
            CheckRow();
            CheckReachable(Find<Button>(editor,"ChooseContentmodel"));
            for (int i = lastLamp; i > originalLampCount; i--) Click(Find<Button>(editor,$"RemoveLamp{i}"));
        }
        finally { host.Width=width; host.Height=height; Pump(); editor.UpdateLayout(); }
    }

    static void CheckLightMaps(Window editor, string body)
    {
        string[] names = ["CatalogueDiffuseMap", "CatalogueSpecularMap", "CatalogueBumpMap"];
        for (int slot = 0; slot < names.Length; slot++)
        {
            var line = CatalogueMaterialTuning.TextureLine.Matches(body)
                .FirstOrDefault(m => m.Groups["slot"].Value == slot.ToString());
            string expected = line == null ? "—" : Path.GetFileName(line.Groups["file"].Value.Trim('"'));
            var map = Find<TextBlock>(editor,names[slot]);
            Check(map.IsEffectivelyVisible && map.Text == expected, $"{names[slot]} displays {expected}");
        }
    }

    static void EditOldLightSubmaterial(Window editor, RoadContentDraft draft)
    {
        CheckLightSubmaterials(editor, draft);
        var blocks = CatalogueMaterialBlocks.Read(File.ReadAllText(draft.MaterialPath));
        var choices = Find<ComboBox>(editor,"CatalogueSubmaterial");
        string pole = blocks.Keys.Single(name => name != Lens);
        choices.SelectedItem = Lens;
        Pump();
        CheckLightMaps(editor, blocks[Lens]);
        var edit = Find<Button>(editor, "EditCatalogueTexture");
        Check(edit.IsEffectivelyEnabled && edit.Classes.Contains("catalogueEditAction"), "the selected material has a blue Edit texture action");
        string model = draft.ModelPath, material = draft.MaterialPath;
        var before = draft.ActiveData.DeepClone();
        Click(edit);
        var dialog = editor.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
        Wait(() => Find<Button>(dialog, "SaveModelImport").IsEffectivelyEnabled);
        Check((string?)Find<ComboBox>(dialog, "ImportSubmaterial").SelectedItem == Lens,
            "editing the selected glass opens that submaterial");
        Click(Find<Button>(dialog, "SaveModelImport"));
        Wait(() => !dialog.IsVisible);
        Check(draft.ModelPath == model && draft.MaterialPath == material &&
            System.Text.Json.Nodes.JsonNode.DeepEquals(before, draft.ActiveData), "an unchanged texture edit rewrote the light draft");
        Check(!Find<Slider>(editor, "CatalogueBumpStrength").IsEffectivelyEnabled,
            "normal strength is disabled when the selected MTL block has no normal map");
        var diffuse = Find<Slider>(editor,"CatalogueDiffuseStrength");
        Check(Math.Abs(diffuse.Value - .5) < .001, "selecting the glass reads its authored diffuse strength");
        diffuse.Value = LensStrength;
        choices.SelectedItem = pole;
        Pump();
        CheckLightMaps(editor, blocks[pole]);
        double original = CatalogueMaterialBlocks.ReadColour(blocks[pole],"diffuse").Take(3).Max();
        Check(Math.Abs(Find<Slider>(editor,"CatalogueDiffuseStrength").Value - original) < .001,
            "editing the selected glass leaves the pole submaterial unchanged");
        CheckOldLightSubmaterial(editor);
    }

    static void CheckOldLightSubmaterial(Window editor)
    {
        Find<ComboBox>(editor,"CatalogueSubmaterial").SelectedItem = Lens;
        Pump();
        Check(Math.Abs(Find<Slider>(editor,"CatalogueDiffuseStrength").Value - LensStrength) < .001,
            "reselecting the glass restores its edited strength");
        Check(Find<TextBlock>(editor,"CatalogueDiffuseMap").Text == "fixture_glass.dds",
            "reselecting the glass restores its own texture");
    }

    static void CheckSavedLightMaterials(RoadContentDraft saved, LightMaterialFixture fixture)
    {
        saved.SelectedEra = "mid";
        Check(File.ReadAllBytes(saved.MaterialPath).SequenceEqual(fixture.Mid),
            "editing Old leaves the Mid MTL byte-for-byte unchanged");
        saved.SelectedEra = "old";
        var blocks = CatalogueMaterialBlocks.Read(File.ReadAllText(saved.MaterialPath));
        Check(blocks[fixture.Pole] == fixture.PoleBody, "the published pole block is unchanged");
        double[] rgb = CatalogueMaterialBlocks.ReadColour(blocks[Lens], "diffuse");
        Check(Math.Abs(rgb[0] - LensStrength * .6) < .001 && Math.Abs(rgb[1] - LensStrength * .8) < .001 &&
            Math.Abs(rgb[2] - LensStrength) < .001 && rgb[3] == 1, "Save publishes the glass adjustment in the actual MTL");
    }

    static void CheckModelRowSelection()
    {
        var table = new CatalogueModelTable();
        var first = new TextBox { Text = "pole.nmf" };
        var second = new TextBlock { Text = "fixture-glass.nmf" };
        table.AddModel("pole",first,new TextBlock(),new TextBlock(),rowName:"TestPole");
        table.AddModel("glass",second,new TextBlock(),new TextBlock(),rowName:"TestGlass");
        var window = new Window { Width = 900, Height = 300, Content = table };
        window.Show();
        try
        {
            Pump();
            var pole = Find<Border>(window, "TestPoleOutline");
            var glass = Find<Border>(window, "TestGlassOutline");
            var point = second.TranslatePoint(new Point(second.Bounds.Width/2,second.Bounds.Height/2),window)
                ?? throw new IOException("second model row is detached");
            window.MouseMove(point, RawInputModifiers.None);
            window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            Pump();
            Check(table.SelectedKey == "glass" && glass.Classes.Contains("selected") && !pole.Classes.Contains("selected"),
                "clicking the second model moves the selection outline");
            first.Focus();
            Pump();
            Check(table.SelectedKey == "pole" && pole.Classes.Contains("selected") && !glass.Classes.Contains("selected"),
                "focusing an input moves selection to its enclosing model");
        }
        finally { window.Close(); Pump(); }
    }
}
