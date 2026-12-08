using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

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
            var picker = Find<ComboBox>(editor, "AssemblyPart");
            int index = draft.Parts("old").ToList().FindIndex(p => p.ModelKey == "pillar");
            picker.SelectedIndex = index; Pump();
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
            Find<ComboBox>(signals, "AssemblyPart").SelectedIndex = junction.Parts("mid").ToList()
                .FindIndex(p => p.ModelKey == "light_model");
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
        }
        finally { owner.Close(); }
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
