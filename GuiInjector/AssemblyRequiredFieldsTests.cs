using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// Exercises the real cards, selectors and controls, without writing the installed catalogue.
internal static class AssemblyRequiredFieldsTests
{
    internal static void Run(string runtimeRoot)
    {
        var owner = new Window { Width = 1000, Height = 750 };
        owner.Show();
        try
        {
            var conveyors = new AssemblyCatalogue(runtimeRoot, "conveyors");
            using var draft = conveyors.Copy(conveyors.Entries.First());
            var missing = draft.Parts("old").Single(part => part.ModelKey == "pillar");
            missing.ModelOwner![missing.ModelKey!] = "";
            var editor = new AssemblyEditorDialog(draft);
            _ = editor.ShowDialog<bool>(owner); Pump();
            var save = Find<Button>(editor, "SaveAssembly");
            Check(!save.IsEnabled && Marked(Find<Button>(editor, "CatalogueEraOld"), "Old era"),
                "The incomplete Old appearance must be marked from Mid");
            Click(editor, "CatalogueEraOld");
            var parts = draft.Parts("old");
            var table = CheckRows(editor, parts);
            Check(parts.All(part => Marked(table, part.Label) == (part.Label == missing.Label)),
                "Only the row with the missing pillar mesh should have a warning, even before selecting it");
            var secondary = parts.Single(p => p.ModelKey == "secondary");
            table.Select(secondary.Label); Pump();
            Check(table.SelectedKey == secondary.Label, "The selected model row must track the active part");
            CheckMaterialTarget(editor, draft, "old", secondary);
            table.Select(missing.Label); Pump();
            Check(Marked(editor, "Part") && Marked(editor, "Model") && !Marked(editor, "Material"),
                "A missing pillar mesh should mark its part and model while leaving its material complete");
            var choice = Find<CheckBox>(editor, "CatalogueUseMid");
            choice.IsChecked = true; Click(editor, "CatalogueUseMid");
            Check(draft.UsesMid("old") && save.IsEnabled && !Marked(editor, "Part") &&
                !Find<Button>(editor, "ChooseAssemblyModel").IsEffectivelyEnabled &&
                !Find<Button>(editor, "ChooseAssemblyMaterial").IsEffectivelyEnabled,
                "An explicit Mid choice must display its completed read-only appearance");
            CatalogueTabTests.Details(editor);
            Check(Find<TextBlock>(editor, "AssemblySource").Text == "Custom", "A conveyor copy shows its source as Custom");
            var name = Find<TextBox>(editor, "AssemblyName");
            string originalName = name.Text!;
            name.Text = " "; Pump();
            Check(Marked(editor, "Name") && !save.IsEnabled, "An empty name must flag the field and disable Save");
            name.Text = originalName; Pump();
            Check(!Marked(editor, "Name") && save.IsEnabled, "The name mark must clear when corrected");
            CatalogueTabTests.Appearance(editor);
            choice.IsChecked = false; Click(editor, "CatalogueUseMid");
            Check(!draft.UsesMid("old") && !save.IsEnabled && Marked(editor, "Model"),
                "Disabling Use Mid must restore the unfinished pillar draft");
            editor.Close(false); Pump();

            var junctions = new AssemblyCatalogue(runtimeRoot, "junctions");
            using var junction = junctions.Blank(junctions.Entries.First());
            var signals = new AssemblyEditorDialog(junction);
            _ = signals.ShowDialog<bool>(owner); Pump();
            var signalParts = junction.Parts("mid");
            CheckRows(signals, signalParts).Select(signalParts.Single(p => p.ModelKey == "light_model").Label);
            Pump();
            Check(Marked(signals, "Emissive texture") && Marked(signals, "Lamp"),
                "A missing signal texture must be identified at the lamp picker and its texture field");
            var glow = Find<TextBox>(signals, "Junction_glow");
            string originalGlow = glow.Text!;
            glow.Text = "-1"; Pump();
            Check(Marked(signals, "Signal glow"), "An invalid signal strength must be marked at its own field");
            glow.Text = originalGlow; Pump();
            Check(!Marked(signals, "Signal glow"), "A valid signal strength must clear its mark");
            signals.Close(false); Pump();

            var connections = new AssemblyCatalogue(runtimeRoot, "factory_connections");
            using var connection = connections.Edit(connections.Entries.First());
            var procedural = new AssemblyEditorDialog(connection);
            _ = procedural.ShowDialog<bool>(owner); Pump();
            var materials = connection.Parts("mid");
            var materialPicker = Find<ComboBox>(procedural, "AssemblyPart");
            Check(!procedural.GetVisualDescendants().OfType<CatalogueModelTable>().Any(t => t.IsEffectivelyVisible) &&
                materialPicker.IsEffectivelyVisible && materialPicker.ItemCount == materials.Count &&
                materials.All(p => p.ModelKey == null) && materials[materialPicker.SelectedIndex].Label.Equals("Surface", StringComparison.OrdinalIgnoreCase),
                "A procedural factory connection opens with its Surface role selected");
            int other = materialPicker.SelectedIndex == 0 ? 1 : 0;
            materialPicker.SelectedIndex = other; Pump();
            CheckMaterialTarget(procedural, connection, "mid", materials[other]);
            Check(!Find<Button>(procedural, "ChooseAssemblyModel").IsEffectivelyVisible &&
                Find<Button>(procedural, "ChooseAssemblyMaterial").IsEffectivelyEnabled,
                "A material-only part must offer its material editor without requiring a model");
            procedural.Close(false); Pump();
        }
        finally { owner.Close(); }
    }

    static CatalogueModelTable CheckRows(Control editor, IReadOnlyList<AssemblyPart> parts)
    {
        var table = Find<CatalogueModelTable>(editor, "AssemblyModels");
        Check(!editor.GetVisualDescendants().OfType<ComboBox>().Any(c => c.Name == "AssemblyPart" && c.IsEffectivelyVisible),
            "The part dropdown has been replaced by the model table");
        var rows = table.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
        Check(rows.Length == parts.Count && rows.Select(row => row.Name).SequenceEqual(
            Enumerable.Range(1, parts.Count).Select(i => "AssemblyPart" + i)),
            "The table must expose one selectable row for each catalogue part, in authored order");
        return table;
    }

    static void CheckMaterialTarget(Control editor, AssemblyDraft draft, string era, AssemblyPart target)
    {
        var appearance = draft.Appearance(era);
        var before = appearance[CatalogueMaterialTuning.Key]?.DeepClone();
        var slider = Find<Slider>(editor, "CatalogueSpecularStrength");
        double value = slider.Value < 1 ? 1.53 : .47;
        slider.Value = value;
        Pump();
        string role = target.Role(appearance);
        var records = CatalogueMaterialTuning.Records(appearance, role);
        Check(records != null &&
            records.Any(record => (double?)record.Value?["specular"]?["strength"] == value),
            "Selecting " + target.Label + " must retarget the material controls to that row");
        foreach (var part in draft.Parts(era).Where(p => p.Role(appearance) != role))
            Check(JsonNode.DeepEquals(before?[part.Role(appearance)], CatalogueMaterialTuning.Records(appearance, part.Role(appearance))),
                "Editing " + target.Label + " changed another material role");
        if (before == null) appearance.Remove(CatalogueMaterialTuning.Key);
        else appearance[CatalogueMaterialTuning.Key] = before;
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidDataException(message);
    }
    static T Find<T>(Control owner, string name) where T : Control =>
        owner.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    static bool Marked(Control owner, string label) =>
        owner.GetVisualDescendants().OfType<CatalogueIssueIcon>().Any(icon => icon.IsVisible &&
            AutomationProperties.GetName(icon) == label && !string.IsNullOrWhiteSpace(icon.Issue));
    static void Click(Control owner, string name)
    {
        Find<Button>(owner, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    static void Pump() => Dispatcher.UIThread.RunJobs();
}
