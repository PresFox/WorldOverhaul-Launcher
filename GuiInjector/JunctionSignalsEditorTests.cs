using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static class JunctionSignalsEditorTests
{
    // Called after headless Avalonia initialization. Publication uses a private fixture.
    internal static void Run(string runtimeRoot, string fixture)
    {
        var junctions = new AssemblyCatalogue(runtimeRoot, "junctions");
        var row = junctions.Entries.First();
        bool AssetExists(string relative) => File.Exists(Configuration.Within(junctions.Folder(row), relative));
        foreach (var (_, appearance) in row["era"]!.AsObject())
            JunctionSignalsEditor.Validate(appearance!.AsObject(), AssetExists);

        var mid = row["era"]!["mid"]!.DeepClone().AsObject();
        var copy = mid.DeepClone();
        var light = mid["lights"]!.AsArray()[0]!.AsObject();
        string emissive = light["emissive"]!.GetValue<string>();
        var blank = JunctionSignalsEditor.Blank();
        Check(AssemblySpecialParts.Read("junctions", blank).Count() == 6, "a blank junction needs its traffic signal and two priority sign assemblies");
        Reject(() => JunctionSignalsEditor.Validate(blank, AssetExists), "a blank junction accepted missing emissives");
        foreach (var item in blank["lights"]!.AsArray()) item!["emissive"] = emissive;
        JunctionSignalsEditor.Validate(blank, AssetExists);
        blank["lights"]![0]!["rotation"] = new JsonArray(0, "invalid", 0);
        Reject(() => JunctionSignalsEditor.Validate(blank, AssetExists), "invalid rotation accepted");
        light["emissive"] = "../mask.dds";
        Reject(() => JunctionSignalsEditor.Validate(mid, _ => true), "nonlocal emissive accepted");
        light["emissive"] = emissive;
        var crossing = mid["pedestrian_crossing"]!.AsObject();
        var points = crossing["lights"]!.AsArray();
        points.Add(points[0]!.DeepClone());
        Reject(() => JunctionSignalsEditor.Validate(mid, AssetExists), "duplicate crossing lamp accepted");
        points.RemoveAt(points.Count - 1);
        Check(JsonNode.DeepEquals(mid, copy), "validation modified authored signal data");

        var bridges = new AssemblyCatalogue(runtimeRoot, "road_bridges");
        foreach (var bridge in bridges.Entries)
        {
            string folder = bridges.Folder(bridge);
            // Only the template bytes are read by this check. Model and image contents are irrelevant to path validation.
            var files = Directory.EnumerateFiles(folder).ToDictionary(path => Path.GetFileName(path),
                path => Path.GetExtension(path).Equals(".ini", StringComparison.OrdinalIgnoreCase) ? File.ReadAllBytes(path) : Array.Empty<byte>(),
                StringComparer.OrdinalIgnoreCase);
            AssemblySpecialParts.ValidateBridge(bridge, folder, files);
            string primary = AssemblySpecialParts.Read("road_bridges", bridge).First(part => part.Label == "Primary deck").Model!;
            files.Remove(primary);
            Reject(() => AssemblySpecialParts.ValidateBridge(bridge, folder, files), "missing bridge deck accepted");
        }

        int updates = 0, rebuilds = 0;
        var window = new Window { Width = 620, Height = 720 };
        try
        {
            var head = AssemblySpecialParts.Read("junctions", mid).First(part => part.ModelKey == "light_model");
            window.Content = new JunctionSignalsEditor(window, mid, head, _ => throw new InvalidOperationException(), () => rebuilds++, () => updates++);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
            Check(JsonNode.DeepEquals(mid, copy), "opening the signal controls rewrote authored fields");
            var active = mid["lights"]!.AsArray();
            int count = active.Count;
            Find<ComboBox>("JunctionPhase").SelectedIndex = 2;
            Find<TextBox>("Junction_offsetX").Text = "3";
            Find<TextBox>("Junction_rotationY").Text = "90";
            Find<TextBox>("Junction_glow").Text = "2";
            Dispatcher.UIThread.RunJobs();
            Check((string?)light["light"] == "go" && (double?)light["offset"]?[0] == 3 && (double?)light["rotation"]?[1] == 90 && (double?)mid["glow"] == 2,
                "signal phase, offset, rotation or glow was not updated");
            Find<Button>("AddJunctionLamp").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(active.Count == count + 1, "lamp wasn't added");
            Find<Button>("RemoveJunctionLamp").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(active.Count == count && updates >= 6, "lamp was not removed or the preview did not receive edits");
            var include = Find<CheckBox>("IncludeJunctionCrossing");
            include.IsChecked = false;
            include.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!mid.ContainsKey("pedestrian_crossing") && rebuilds == 1, "turning off a crossing did not refresh its visible parts");
            include.IsChecked = true;
            include.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(ReferenceEquals(mid["pedestrian_crossing"], crossing) && rebuilds == 2, "re-enabling the crossing lost its authored data");
        }
        finally { window.Close(); }
        BlankRoundTrip(junctions, row, fixture);
        Console.WriteLine("PASS junction signal controls, blank junction publication and reopen, native signal validation and installed road bridge roles.");
    }

    static void BlankRoundTrip(AssemblyCatalogue installed, JsonObject example, string fixture)
    {
        string runtime = Path.Combine(Directory.GetParent(fixture)!.FullName, "junction-test", "WorldOverhaul");
        string catalogueFolder = Path.Combine(runtime, "vfx/infrastructure/content/junctions");
        Directory.CreateDirectory(catalogueFolder);
        // A blank can start without the source entry's asset folder. Every required
        // model, material and lamp texture must be imported into the new entry.
        File.Copy(Path.Combine(installed.Root, "junctions.json"), Path.Combine(catalogueFolder, "junctions.json"));
        var library = new AssemblyCatalogue(runtime, "junctions");
        using var draft = library.Blank(library.Entries.First());
        draft.Data["name"] = "Signal test junction";
        string source = installed.Folder(example);
        var authored = example["era"]!["mid"]!.AsObject();
        var appearance = draft.Appearance("mid");
        var window = new Window();
        try
        {
            window.Content = new JunctionSignalsEditor(window, appearance, draft.Parts("mid")[0], draft.ImportTexture, () => {}, () => {});
            window.Show(); Dispatcher.UIThread.RunJobs();
            var include = window.GetVisualDescendants().OfType<CheckBox>().Single(check => check.Name == "IncludeJunctionCrossing");
            include.IsChecked = true;
            include.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        finally { window.Close(); }
        var authoredParts = AssemblySpecialParts.Read("junctions", authored).ToDictionary(part => part.Label);
        foreach (var target in draft.Parts("mid"))
        {
            var from = authoredParts[target.Label];
            draft.ImportModel("mid", target, Path.Combine(source, from.Model!));
            draft.ImportMaterial("mid", target, Path.Combine(source, from.Material));
        }
        foreach (string? group in new string?[] { null, "pedestrian_crossing" })
        {
            var from = group == null ? authored : authored[group]!.AsObject();
            var target = group == null ? appearance : appearance[group]!.AsObject();
            foreach (var lamp in target["lights"]!.AsArray().OfType<JsonObject>())
            {
                var matching = from["lights"]!.AsArray().OfType<JsonObject>().First(l =>
                    (string?)l["light"] == (string?)lamp["light"] && (string?)l["face"] == (string?)lamp["face"]);
                lamp["emissive"] = draft.ImportTexture(Path.Combine(source, (string)matching["emissive"]!));
            }
        }
        Check(appearance["preview"] == null && appearance["construction_phases"] is JsonArray { Count: 0 } &&
            draft.EraIssue("mid") == null, "Mid must be complete without an optional preview or construction recipe");
        Check(draft.EraIssue("old") != null && draft.EraIssue("late") != null &&
            !draft.UsesMid("old") && !draft.UsesMid("late"), "blank Old and Late must require an explicit choice");
        var oldCatalogue = File.ReadAllBytes(Path.Combine(catalogueFolder, "junctions.json"));
        draft.SetUseMid("old", true);
        bool missingLateRefused = false;
        try { draft.Save(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { missingLateRefused = true; }
        Check(missingLateRefused && oldCatalogue.SequenceEqual(File.ReadAllBytes(Path.Combine(catalogueFolder, "junctions.json"))),
            "a blank Late without Use Mid was published");
        draft.SetUseMid("late", true);
        draft.Save();
        var reloaded = new AssemblyCatalogue(runtime, "junctions");
        var saved = reloaded.Entries.Single(entry => (string?)entry["name"] == "Signal test junction");
        string folder = reloaded.Folder(saved);
        Check(reloaded.Id(saved) != library.Id(library.Entries.First()), "new junction reused a template identity");
        foreach (var (_, node) in saved["era"]!.AsObject())
        {
            var view = node!.AsObject();
            JunctionSignalsEditor.Validate(view, relative => File.Exists(Configuration.Within(folder, relative)));
            var parts = AssemblySpecialParts.Read("junctions", view).ToArray();
            Check(parts.Length == 8 && parts.All(p => File.Exists(Configuration.Within(folder, p.Model!)) && File.Exists(Configuration.Within(folder, p.Material))),
                "reopened blank junction did not own all eight signal, pole, and sign assets");
            Check(JsonNode.DeepEquals(view, saved["era"]!["mid"]), "an explicitly inherited era did not receive the populated Mid appearance");
        }
    }

    static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
    static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException(message);
    }
}
