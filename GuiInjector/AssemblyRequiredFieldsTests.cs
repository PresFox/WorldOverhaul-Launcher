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
    internal static void Run(string runtimeRoot, string output)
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
            Check(Find<TextBlock>(editor, "ImportFormatHelp").IsEffectivelyVisible && !save.IsVisible &&
                (ToolTip.GetTip(save) as string)?.Contains("Old") == true, "The model editor must explain the incomplete era");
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
            var editTexture = Find<Button>(editor, "EditCatalogueTexture");
            Check(editTexture.IsEffectivelyVisible && editTexture.IsEffectivelyEnabled,
                "A complete editable model must offer Edit texture independently of model replacement");
            CheckMaterialTarget(editor, draft, "old", secondary);
            table.Select(missing.Label); Pump();
            Check(Marked(editor, "Part") && Marked(editor, "Model") && !Marked(editor, "Material"),
                "A missing pillar mesh should mark its part and model while leaving its material complete");
            var choice = Find<CheckBox>(editor, "CatalogueUseMid");
            choice.IsChecked = true; Click(editor, "CatalogueUseMid");
            Check(draft.UsesMid("old") && save.IsEnabled && !Marked(editor, "Part") &&
                !Find<Button>(editor, "ChooseAssemblyModel").IsEffectivelyEnabled &&
                !editTexture.IsEffectivelyEnabled &&
                !editor.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "ChooseAssemblyMaterial"),
                "An explicit Mid choice must display its completed read-only appearance");
            foreach (string id in new[] { "ChooseAssemblyModel", "GenerateAssemblyPreview" })
            {
                var button = Find<Button>(editor, id);
                Check(ToolTip.GetShowOnDisabled(button) && AutomationProperties.GetHelpText(button)?.Contains("Mid") == true,
                    "The inherited model action must explain how to edit Mid: " + id);
            }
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

            CheckBridge(runtimeRoot, owner);
            CheckRailingOffsetControls(runtimeRoot, owner);
            var plumbing = new AssemblyCatalogue(runtimeRoot, "plumbing");
            using var empty = plumbing.Blank(plumbing.Entries.First());
            var pipe = new AssemblyEditorDialog(empty);
            _ = pipe.ShowDialog<bool>(owner); Pump();
            var preview = Find<Button>(pipe, "GenerateAssemblyPreview");
            Check(!preview.IsEnabled && ToolTip.GetShowOnDisabled(preview) &&
                AutomationProperties.GetHelpText(preview)?.Contains("model and material") == true &&
                Equals(Find<Button>(pipe, "ChooseAssemblyModel").Content, "Add model"),
                "A new single-model part must offer Add model and explain what its catalogue preview needs");
            pipe.Close(false); Pump();

            var junctions = new AssemblyCatalogue(runtimeRoot, "junctions");
            using var junction = junctions.Blank(junctions.Entries.First());
            var signals = new AssemblyEditorDialog(junction);
            _ = signals.ShowDialog<bool>(owner); Pump();
            var signalParts = junction.Parts("mid");
            var element = Find<ComboBox>(signals, "AssemblyJunctionElement");
            var chooser = Find<Border>(signals, "AssemblyJunctionElementPicker");
            var settings = Find<Border>(signals, "AssemblyJunctionSettings");
            var appearanceGrid = Find<Grid>(signals, "CatalogueAppearance");
            var left = (Grid)chooser.Parent!;
            var rows = Find<CatalogueModelTable>(signals, "AssemblyModels");
            Check(element.GetVisualAncestors().Contains(chooser) && element.FindAncestorOfType<ScrollViewer>() == null &&
                left.Parent == appearanceGrid && Grid.GetColumn(left) == 0 && Grid.GetRow(chooser) == 0 &&
                rows.GetVisualAncestors().OfType<ScrollViewer>().Any(scroll => scroll.Parent == left && Grid.GetRow(scroll) == 1) &&
                settings.Parent == appearanceGrid && Grid.GetRow(settings) == 1 && Grid.GetColumn(settings) == 1 &&
                element.ItemCount == 5 && element.SelectedIndex == 0,
                "The five-element selector belongs above Models on the left, with settings in the lower right");
            Check(Find<Button>(signals, "CatalogueNext").IsEffectivelyVisible &&
                !signals.GetVisualDescendants().OfType<Control>().Any(c => c.Name is "IncludeJunctionCrossing" or
                "ChooseAssemblyMaterial" or "GenerateAssemblyPreview" or "ImportFormatHelp"),
                "Junctions must use the shared model workflow and independent signal parts");
            CheckRows(signals, signalParts.Take(2).ToArray()).Select(signalParts[0].Label);
            Pump();
            Check(!signals.GetVisualDescendants().OfType<TextBox>().Any(box => box.Name == "Junction_glow"),
                "A signal pole must not show head lighting controls");
            element.SelectedIndex = 1; Pump();
            Check(CheckRows(signals, signalParts.Skip(2).Take(2).ToArray()).SelectedKey == "Priority road sign" &&
                Find<TextBox>(signals, "Junction_rotationY").IsEffectivelyVisible,
                "The priority road assembly must target its own sign face");
            element.SelectedIndex = 2; Pump();
            Click(signals, "CatalogueEraOld");
            Check(element.SelectedIndex == 2 &&
                CheckRows(signals, junction.Parts("old").Skip(4).Take(2).ToArray()).SelectedKey == "Give way sign",
                "Changing eras must preserve the selected sign assembly and component");
            Click(signals, "CatalogueEraMid");
            element.SelectedIndex = 3; Pump();
            var crossing = JunctionSignalsEditor.BlankCrossing();
            var crossingParts = AssemblySpecialParts.CrossingModels(crossing);
            Check(CheckRows(signals, crossingParts).SelectedKey == "Pedestrian crossing signal" &&
                Equals(Find<Button>(signals, "ChooseAssemblyModel").Content, "Add pedestrian crossing signal model") &&
                !junction.Appearance("mid").ContainsKey("pedestrian_crossing"),
                "Browsing an empty crossing should offer its pole and head without adding it to the draft");
            var nativeEntry = junctions.Entries.First();
            var nativeCrossing = junctions.Parts(nativeEntry["era"]!["mid"]!.AsObject())
                .Single(p => p.Label == "Pedestrian crossing signal");
            string source = junctions.Folder(nativeEntry);
            junction.ImportReplacement("mid", crossingParts[1], Path.Combine(source, nativeCrossing.Model!),
                Path.Combine(source, nativeCrossing.Material), crossing);
            element.SelectedIndex = 0; element.SelectedIndex = 3; Pump();
            Check(ReferenceEquals(junction.Appearance("mid")["pedestrian_crossing"], crossing) &&
                !junction.Appearance("old").ContainsKey("pedestrian_crossing") &&
                Find<RadioButton>(signals, "JunctionPhaseWait").IsChecked == true &&
                Find<RadioButton>(signals, "JunctionPedestrianPhaseWait").IsEffectivelyVisible &&
                signals.GetVisualDescendants().OfType<ComboBox>().Count(control => control.Name == "JunctionGroup" && control.IsEffectivelyVisible) == 2 &&
                Equals(Find<Button>(signals, "ChooseAssemblyModel").Content, "Change pedestrian crossing signal model"),
                "Importing the first crossing model should expose its own signal controls only in the edited era");
            junction.Appearance("mid").Remove("pedestrian_crossing");
            element.SelectedIndex = 0; Pump();
            CheckRows(signals, signalParts.Take(2).ToArray()).Select(signalParts[1].Label);
            Pump();
            Check(Marked(signals, "Emissive texture") && Marked(signals, "Lamp"),
                "A missing signal texture must be identified at the phase's DDS field and in the head's lamp status");
            var glow = Find<Slider>(signals, "Junction_glow");
            double originalGlow = glow.Value;
            glow.Value = 2; Pump();
            Check(glow.Minimum == 0 && (double?)junction.Appearance("mid")["glow"] == 2 && !Marked(signals, "Signal glow"),
                "The head glow slider must update the signal strength within its valid range");
            glow.Value = originalGlow; Pump();
            signals.Close(false); Pump();

            var connections = new AssemblyCatalogue(runtimeRoot, "factory_connections");
            using var connection = connections.Edit(connections.Entries.First());
            var procedural = new AssemblyEditorDialog(connection);
            _ = procedural.ShowDialog<bool>(owner); Pump();
            Check(Find<Button>(procedural, "CatalogueNext").IsEffectivelyVisible &&
                !Find<Button>(procedural, "SaveAssembly").IsEffectivelyVisible &&
                !procedural.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "ImportFormatHelp"),
                "Factory connections open on Appearance with Next and material-specific controls");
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
            Click(procedural,"CatalogueNext");
            CatalogueTabTests.CheckHeader(procedural,1,"SaveAssembly","CancelAssembly");
            CatalogueTabTests.Render(procedural,output,"factory-connection-details");
            procedural.Close(false); Pump();
        }
        finally { owner.Close(); }
    }

    static void CheckBridge(string runtimeRoot, Window owner)
    {
        var bridges = new AssemblyCatalogue(runtimeRoot, "road_bridges");
        using var draft = bridges.Edit(bridges.Entries.First());
        var editor = new AssemblyEditorDialog(draft);
        _ = editor.ShowDialog<bool>(owner); Pump();
        var alignment = Find<ComboBox>(editor, "AssemblyBridgeAlignment");
        var offset = Find<TextBox>(editor, "AssemblyOffsetDeck");
        string originalOffset = offset.Text!;
        offset.Text = "NaN"; Pump();
        Check(!Find<Button>(editor, "SaveAssembly").IsEnabled, "An invalid bridge offset must disable Save");
        offset.Text = "-0.125"; Pump();
        Check(draft.BridgeVerticalOffset("DECK_VERTICAL_OFFSET") == -.125 && Find<Button>(editor, "SaveAssembly").IsEnabled,
            "A signed decimal bridge offset must update the draft and clear the validation error");
        offset.Text = originalOffset; Pump();
        int previousAlignment = alignment.SelectedIndex;
        var before = draft.Data.DeepClone();
        alignment.SelectedIndex = 1 - previousAlignment; Pump();
        Check(alignment.IsEffectivelyVisible && (string?)draft.Data["bridge_type"] ==
            (alignment.SelectedIndex == 1 ? "curved" : "straight"), "Changing Alignment must update this bridge type");
        alignment.SelectedIndex = previousAlignment; Pump();
        Check(JsonNode.DeepEquals(before, draft.Data), "Restoring Alignment must restore the original catalogue representation");
        var parts = draft.Parts("default");
        var table = CheckRows(editor, parts);
        var pillar = parts.Single(p => p.Label == "Pillar");
        var composed = draft.Scene("default", pillar)!;
        Check(composed.Bridge != null && composed.Models.Count > 1 && composed.Models.Any(m=>m.Model == draft.Resolve(pillar.Model!)),
            "The pillar role must display the assembled bridge over water");
        table.Select(pillar.Label); Pump();
        CheckMaterialTarget(editor, draft, "default", pillar);
        var deck = Find<TextBox>(editor, "AssemblyLimit_usableDeck");
        Check(deck.IsEffectivelyVisible && !editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Name=="GenerateAssemblyPreview") &&
            Find<Image>(editor, "AssemblyCatalogueThumbnail").Source != null &&
            Find<Button>(editor, "CatalogueNext").IsEffectivelyVisible &&
            Find<TextBlock>(editor, "AssemblyMaterialFile").FindAncestorOfType<CatalogueModelMaterialControls>() != null &&
            !editor.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "ChooseAssemblyMaterial"),
            "The bridge must show its limits, automatic catalogue thumbnail and selected material on Appearance");
        var material = Find<ComboBox>(editor, "CatalogueSubmaterial").FindAncestorOfType<CatalogueModelMaterialControls>()!;
        var settings = deck.GetVisualAncestors().OfType<Border>().Single(c => AutomationProperties.GetName(c) == "Bridge settings");
        Check(Grid.GetRow(material) == 1 && Grid.GetRow(settings) == 1 && Grid.GetColumn(settings) == 1 &&
            ReferenceEquals(material.Parent, settings.Parent),
            "Bridge settings and material settings must occupy adjacent cells of the same lower row");
        string previous = deck.Text!;
        deck.Text = "140"; Pump();
        Click(editor, "CatalogueNext");
        var save = Find<Button>(editor, "SaveAssembly");
        var width = Find<TextBox>(editor, "AssemblyLimit_max_width_m");
        var speed = Find<TextBox>(editor, "AssemblyLimit_max_speed_kmh");
        Check(width.IsEffectivelyVisible && speed.IsEffectivelyVisible && !alignment.IsEffectivelyVisible,
            "The bridge width and speed limits belong in General on Details; Alignment belongs on Appearance");
        Check(save.IsEffectivelyVisible && !save.IsEnabled && AutomationProperties.GetHelpText(save)?.Contains("100%") == true,
            "Save must be on Details and explain the invalid bridge limit");
        deck.Text = previous; Pump();
        Check(save.IsEnabled && ToolTip.GetTip(save) == null, "Correcting the bridge limit must clear its Save warning");
        editor.Close(false); Pump();
    }

    internal static void CheckBridgeThumbnail(string fixture)
    {
        var catalogue = new AssemblyCatalogue(fixture,"road_bridges");
        var row = catalogue.Entries.First();
        string id = catalogue.Id(row), folder = catalogue.Folder(row);
        string source = Path.Combine(folder,(string)row["source_icon"]!);
        byte[] sourceIcon = File.ReadAllBytes(source);
        string unrelated = Path.Combine(folder,"bridge_preview.png");
        File.WriteAllBytes(unrelated,sourceIcon);
        var owner = new Window { Width=1100,Height=750 };
        owner.Show();
        try
        {
            string? published = null;
            foreach (byte tint in new byte[] { 70, 180 })
            {
                var current = new AssemblyCatalogue(fixture,"road_bridges");
                using var draft = current.Edit(current.Entries.Single(entry=>current.Id(entry)==id));
                using var bitmap = new SkiaSharp.SKBitmap(16,16);
                bitmap.Erase(new SkiaSharp.SKColor(tint,30,30));
                using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
                byte[] frame = data.ToArray();
                int captures = 0;
                var editor = new AssemblyEditorDialog(draft) { CaptureBridgeThumbnail = scene => {
                    var pillar = draft.Parts("default").Single(p=>p.Label=="Pillar");
                    Check(scene.Bridge?.CurvedAlignment==draft.BridgeCurvedAlignment &&
                        scene.Models.Any(m=>m.Model==draft.Resolve(pillar.Model!)) &&
                        scene.Models.Any(m=>m.Model!=draft.Resolve(pillar.Model!)),"capturing selected pillar lost the complete bridge");
                    Check(scene.Models.Where(m=>m.Model==draft.Resolve(pillar.Model!)).Any(m=>
                        m.MaterialText!=null && CatalogueMaterialBlocks.Read(m.MaterialText).Values.Any(block=>
                            Math.Abs(CatalogueMaterialBlocks.ReadColour(block,"specular").Take(3).Max()-tint/100d)<.001)),
                        "bridge thumbnail did not receive the current pillar material");
                    captures++;
                    return Task.FromResult(frame);
                } };
                _=editor.ShowDialog<bool>(owner); Pump();
                Find<CatalogueModelTable>(editor,"AssemblyModels").Select("Pillar"); Pump();
                var alignment = Find<ComboBox>(editor,"AssemblyBridgeAlignment");
                alignment.SelectedIndex = 1 - alignment.SelectedIndex; Pump();
                Find<Slider>(editor,"CatalogueSpecularStrength").Value = tint/100d;
                Check(captures==0 && File.ReadAllBytes(unrelated).SequenceEqual(sourceIcon),"selecting or editing a part published a thumbnail");
                Click(editor,"CatalogueNext"); Click(editor,"SaveAssembly");
                var confirm = editor.OwnedWindows.Single().GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Save changes");
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for(int i=0;i<1000&&editor.IsVisible;i++){ Pump(); Thread.Sleep(10); }
                if(editor.IsVisible)throw new IOException("Bridge thumbnail save failed: "+Find<TextBlock>(editor,"CatalogueNotificationMessage").Text);
                var readback = BridgePresetCatalogue.Read(fixture).Single(p=>p.Id==id);
                Check(captures==1 && File.ReadAllBytes(readback.CataloguePreview!).SequenceEqual(frame),
                    "the chooser reopened without the bridge image from this Save");
                Check((published==null || published==readback.CataloguePreview) && readback.CataloguePreview!=unrelated &&
                    File.ReadAllBytes(unrelated).SequenceEqual(sourceIcon) && readback.Icon==source &&
                    File.ReadAllBytes(source).SequenceEqual(sourceIcon),"repeated captures must preserve the stable preview filename, user file and original icon");
                published=readback.CataloguePreview;
            }
        }
        finally { owner.Close(); Pump(); }
    }

    static void CheckRailingOffsetControls(string runtimeRoot, Window owner)
    {
        var bridges = new AssemblyCatalogue(runtimeRoot, "road_bridges");
        using var draft = bridges.Edit(bridges.Entries.Single(p => bridges.Id(p) == "road_bridge_concrete"));
        var before = draft.Data.DeepClone();
        var editor = new AssemblyEditorDialog(draft);
        _ = editor.ShowDialog<bool>(owner); Pump();
        var left = Find<TextBox>(editor, "AssemblyOffsetLeft");
        var right = Find<TextBox>(editor, "AssemblyOffsetRight");
        var surface = Find<TextBox>(editor, "AssemblyOffsetSurface");
        var save = Find<Button>(editor, "SaveAssembly");
        string l = left.Text!, r = right.Text!, s = surface.Text!;
        left.Text = "1"; Pump();
        Check(!save.IsEnabled, "An invalid left railing sign must disable Save");
        left.Text = "-4.375"; right.Text = "0"; surface.Text = "-0.25"; Pump();
        Check(save.IsEnabled && draft.BridgeRailingOffsets() == (-4.375, 0) && draft.BridgeVerticalOffset("SURFACE_VERTICAL_OFFSET") == -.25,
            "The two independent railing controls and the surface control must update the effective bridge geometry");
        right.Text = "-2"; Pump();
        Check(!save.IsEnabled, "An invalid right railing sign must disable Save");
        left.Text = l; right.Text = r; surface.Text = s; Pump();
        Check(save.IsEnabled && JsonNode.DeepEquals(before, draft.Data), "Restoring the three fields must restore authored and inferred offsets");
        editor.Close(false); Pump();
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
