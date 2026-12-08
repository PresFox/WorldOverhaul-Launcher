using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// Headless, fixture-only verification of the surface overview page and the
// Add/Edit surface modal. Everything happens in a private copy under --output;
// the source installation is only read from. Run with a new, unused output path:
//   worldOverhaul.exe --surface-library-ui-test --output <new-dir> [--runtime-root <dir>]
internal static class SurfaceEditorUiTests
{
    private const string FixtureName = "UI fixture lane";
    private const int CopiedSurfaces = 8;

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new IOException("Surface editor UI: " + message);
    }

    internal static int Run(string[] args)
    {
        try
        {
            string sourceRuntime = SourceRuntime(args);
            string sourceGame = Directory.GetParent(sourceRuntime)?.FullName
                ?? throw new IOException("The runtime root has no parent game folder: " + sourceRuntime);
            string output = Path.GetFullPath(Program.Argument(args, "--output") ?? throw new IOException("--output required"));
            if (File.Exists(output) || Directory.Exists(output))
                throw new IOException("Use a new --output folder; " + output + " already exists.");
            if (IsAtOrUnder(output, sourceRuntime) || IsAtOrUnder(output, sourceGame))
                throw new IOException("Use an --output folder outside the live installation: " + output);
            string game = Path.Combine(output, "fixture");
            string runtime = Path.Combine(game, "WorldOverhaul");
            string fullGame = Path.GetFullPath(game);
            if (!fullGame.StartsWith(output + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Refusing to prepare a fixture outside the output folder: " + fullGame);
            Directory.CreateDirectory(output);
            PrepareFixture(sourceGame, sourceRuntime, game, runtime);
            string surfacesRoot = Path.Combine(runtime, "vfx/infrastructure/content/surfaces");

            var library = new SurfaceLibrary(runtime);
            var entries = library.Load();
            var native = entries.First(entry => !entry.IsCustom && library.Edit(entry).Phases.Count > 0 && library.Validate(library.Edit(entry)) == null);
            SelfTests.SuppressSteamRefresh = SelfTests.SuppressRemoteFeeds = true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            var window = new MainWindow(game);
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                void OpenOverview()
                {
                    window.Navigate("create_content");
                    Dispatcher.UIThread.RunJobs();
                    Click(Named<Button>(window, "CreateContent_Surfaces"));
                    Check(Error(window).Length == 0, "could not open the surface overview: " + Error(window));
                }

                OpenOverview();
                Check(window.GetVisualDescendants().OfType<Button>().Count(b => b.Name?.StartsWith("EditSurface_") == true) == entries.Count,
                    "an installed surface was missing an edit action");
                Check(!window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "RemoveSurface_" + native.Id),
                    "a native surface offered removal");
                Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Source: " + native.Source), "source label missing");
                Render(window, Path.Combine(output, "surface-overview.png"), 1200, 900);

                foreach (bool copyExisting in new[] { false, true })
                {
                    Click(Named<Button>(window, "AddSurface"));
                    var chooser = Child(window, "NewContentDialog");
                    if (copyExisting)
                        Click(chooser.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, native.Id)));
                    Click(Named<Button>(chooser, copyExisting ? "NewContentContinue" : "NewContentBlank"));
                    var newDialog = Child(window, "SurfaceEditorDialog");
                    Check(Named<TextBox>(newDialog, "SurfaceDiffusePath").Text == (copyExisting ? library.Edit(native).DiffusePath : ""),
                        "new surface did not reflect the selected template");
                    Click(Named<Button>(newDialog, "CancelSurface"));
                    WaitFor(() => !newDialog.IsVisible, "closing an untouched new draft prompted to discard");
                }
                Check(library.Load().Count == entries.Count, "opening a new or copied draft published an entry");

                Click(Named<Button>(window, "EditSurface_" + native.Id));
                Click(Named<Button>(Child(window, "CatalogueEditChoice"), "EditSharedItem"));
                var existing = Child(window, "SurfaceEditorDialog");
                Click(Named<Button>(existing, "CancelSurface"));
                WaitFor(() => !existing.IsVisible, "closing an unchanged shared surface prompted to discard");

                VerifySharedSave(window, library, native, surfacesRoot, output);
                VerifyEmptyRecipes(window, library);
                VerifyNewSave(window, library, output);
                OpenOverview();
                var created = library.Load().Single(entry => entry.Name == FixtureName);
                Check(created.IsCustom && created.Source == "Custom", "new surface lost its source or ownership");
                Named<Button>(window, "EditSurface_" + created.Id);
                Render(window, Path.Combine(output, "surface-overview-saved.png"), 1200, 900);
                Click(Named<Button>(window, "RemoveSurface_" + created.Id));
                var confirm = window.OwnedWindows.Single();
                Check(Directory.Exists(created.Folder), "a new surface was removed before confirmation");
                Click(confirm.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Remove")));
                WaitFor(() => !library.Load().Any(e => e.Id == created.Id), "confirmed removal did not remove the custom surface");
                Console.WriteLine("PASS surface editor UI: appearance and details, blank/copy/edit entry points, construction, capture failure and retry, freshly captured previews, metadata-only save, discard and removal. Private fixture: " + output);
                return 0;
            }
            finally
            {
                if (window.IsVisible) window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Console.Error.WriteLine("FAIL: surface editor UI checks did not complete.");
            return 1;
        }
    }

    private static Window Child(Window owner, string name)
    {
        WaitFor(() => owner.OwnedWindows.Any(w => w.Name == name), name + " did not open");
        return owner.OwnedWindows.Single(w => w.Name == name);
    }

    private static void VerifySharedSave(Window owner, SurfaceLibrary library, SurfaceEntry entry, string surfacesRoot, string output)
    {
        var draft = library.Edit(entry);
        string[] originalTags = draft.Tags.ToArray();
        string material = Path.Combine(entry.Folder, draft.MaterialName);
        var materialBefore = File.ReadAllBytes(material);
        var catalogue = Path.Combine(surfacesRoot, "surfaces.json");
        var catalogueBefore = File.ReadAllBytes(catalogue);
        var filesBefore = Hashes(entry.Folder);
        int captures = 0;
        var editor = new SurfaceEditorDialog(library, draft, headless: true, capturePreview: () =>
            ++captures == 1 ? Task.FromException<byte[]>(new IOException("Fixture capture failure"))
                            : Task.FromResult(SurfaceLibraryTests.FramePng));
        _ = editor.ShowDialog<bool>(owner);
        Dispatcher.UIThread.RunJobs();
        var viewer = Named<NativeAssetPreview>(editor, "SurfaceNativePreview");
        var name = Named<TextBox>(editor, "SurfaceName");
        var save = Named<Button>(editor, "SaveSurface");
        Check(viewer.IsEffectivelyVisible && !Named<Grid>(editor, "CatalogueDetails").IsVisible && !save.IsVisible,
            "incorrect first page: " + Named<TextBlock>(editor, "SurfacePreviewError").Text);
        Check(Named<Image>(editor, "SurfaceDiffusePreview").Source != null, "diffuse thumbnail missing");
        var diffuse = Named<Slider>(editor, "SurfaceDiffuseStrength");
        double originalStrength = diffuse.Value;
        diffuse.Value = originalStrength > .5 ? .25 : .75;
        Render(editor, Path.Combine(output, "surface-material-sliders.png"), (int)editor.Width, (int)editor.Height);
        Click(Named<Button>(editor, "CatalogueNext"));
        Check(!viewer.IsEffectivelyVisible && name.IsEffectivelyVisible && save.IsEffectivelyVisible, "incorrect second page");
        Check(Named<TextBox>(editor, "SurfaceIdentifier").IsReadOnly && Named<TextBox>(editor, "SurfaceSource").IsReadOnly, "catalogue identity or source is editable");
        Named<TextBox>(editor, "SurfaceDescription").Text = "Fixture metadata";
        Named<TextBox>(editor, "SurfaceSet").Text = "Fixture set";
        Click(Named<Button>(editor, "CatalogueBack"));
        Check(ReferenceEquals(viewer, Named<NativeAssetPreview>(editor, "SurfaceNativePreview")) && diffuse.Value != originalStrength,
            "returning to appearance lost the viewer or the material draft");
        diffuse.Value = originalStrength; // The following save now changes only metadata.
        Click(Named<Button>(editor, "CatalogueNext"));
        Check(Named<TextBox>(editor, "SurfaceDescription").Text == "Fixture metadata", "switching pages lost metadata");
        Render(editor, Path.Combine(output, "surface-details.png"), (int)editor.Width, (int)editor.Height);
        Check(save.IsEnabled, "valid shared draft cannot save: " + Named<TextBlock>(editor, "SurfaceSaveReason").Text);
        Click(save);
        var confirm = Child(editor, "SurfaceUpdateRoads");
        Render(confirm, Path.Combine(output, "surface-update-choice.png"), 610, 280);
        Click(Named<Button>(confirm, "KeepEditing"));
        WaitFor(() => save.IsEffectivelyEnabled, "cancelled save left the editor disabled");
        Check(captures == 0, "a cancelled save requested a frame");
        Click(save);
        Click(Named<Button>(Child(editor, "SurfaceUpdateRoads"), "DiscardChanges"));
        WaitFor(() => Named<TextBlock>(editor, "SurfaceEditorError").Text?.Contains("Fixture capture failure") == true, "capture failure wasn't shown");
        Check(captures == 1 && editor.IsVisible && save.IsEffectivelyEnabled, "capture failure lost the editable draft");
        Check(Equal(filesBefore, Hashes(entry.Folder)) && catalogueBefore.SequenceEqual(File.ReadAllBytes(catalogue)), "cancelled or failed save changed the catalogue or surface files");
        Click(save);
        Click(Named<Button>(Child(editor, "SurfaceUpdateRoads"), "DiscardChanges"));
        WaitFor(() => !editor.IsVisible, "metadata save did not close the editor: " + Named<TextBlock>(editor, "SurfaceEditorError").Text);
        var updated = library.Edit(library.Load().Single(e => e.Id == entry.Id));
        Check(captures == 2 && File.ReadAllBytes(entry.PreviewPath).SequenceEqual(SurfaceLibraryTests.FramePng), "a metadata-only save omitted the freshly captured frame");
        Check(updated.Description == "Fixture metadata" && updated.Set == "Fixture set" && updated.Tags.SequenceEqual(originalTags), "metadata or tag order changed during save");
        Check(materialBefore.SequenceEqual(File.ReadAllBytes(material)), "metadata-only save changed the material");

        var discard = new SurfaceEditorDialog(library, updated, headless: true);
        _ = discard.ShowDialog<bool>(owner);
        Dispatcher.UIThread.RunJobs();
        Click(Named<Button>(discard, "CatalogueNext"));
        Named<TextBox>(discard, "SurfaceTags").Text = "unsaved, tags";
        Dispatcher.UIThread.RunJobs();
        discard.Close();
        Click(Named<Button>(Child(discard, "SurfaceDiscardConfirm"), "KeepEditing"));
        Check(discard.IsVisible && !discard.OwnedWindows.Any(), "Keep editing discarded the draft");
        discard.Close();
        Click(Named<Button>(Child(discard, "SurfaceDiscardConfirm"), "DiscardChanges"));
        WaitFor(() => !discard.IsVisible, "Discard changes kept the dialog open");
        Check(library.Edit(entry).Tags.SequenceEqual(originalTags), "discard wrote draft tags");
    }

    private static void VerifyEmptyRecipes(Window owner, SurfaceLibrary library)
    {
        var empty = library.Load().Where(entry => library.Edit(entry).Phases.Count == 0).ToArray();
        Check(empty.Length > 0, "the fixture needs an installed surface with an empty recipe");
        foreach (var entry in empty)
        {
            var draft = library.Edit(entry);
            int captures = 0;
            var editor = new SurfaceEditorDialog(library, draft, headless: true, capturePreview: () =>
            {
                captures++;
                return Task.FromResult(SurfaceLibraryTests.FramePng);
            });
            _ = editor.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();
            Click(Named<Button>(editor, "CatalogueNext"));
            string description = "Edited fixture " + entry.Name;
            Named<TextBox>(editor, "SurfaceDescription").Text = description;
            Dispatcher.UIThread.RunJobs();
            var save = Named<Button>(editor, "SaveSurface");
            Check(save.IsEffectivelyEnabled, entry.Id + " cannot save without phases: " + Named<TextBlock>(editor, "SurfaceSaveReason").Text);
            Click(save);
            Click(Named<Button>(Child(editor, "SurfaceUpdateRoads"), "DiscardChanges"));
            WaitFor(() => !editor.IsVisible, entry.Id + " could not save an empty recipe");
            var reopened = library.Edit(entry);
            Check(captures == 1 && reopened.Phases.Count == 0 && reopened.Description == description &&
                File.ReadAllBytes(entry.PreviewPath).SequenceEqual(SurfaceLibraryTests.FramePng), entry.Id + " lost its empty recipe or new preview");
        }
        Console.WriteLine("PASS empty surface recipes: " + string.Join(", ", empty.Select(e => e.Id)));
    }

    private static void VerifyNewSave(Window owner, SurfaceLibrary library, string output)
    {
        var blank = library.NewDraft();
        int captures = 0;
        var editor = new SurfaceEditorDialog(library, blank, headless: true, capturePreview: () =>
        {
            captures++;
            return Task.FromResult(SurfaceLibraryTests.FramePng);
        });
        _ = editor.ShowDialog<bool>(owner);
        Dispatcher.UIThread.RunJobs();
        var save = Named<Button>(editor, "SaveSurface");
        var diffuse = Named<TextBox>(editor, "SurfaceDiffusePath");
        Check(!save.IsEnabled && string.IsNullOrEmpty(blank.Name), "new surface starts with a valid identity");
        Check(File.Exists(blank.SpecularPath) && File.Exists(blank.BumpPath), "blank default maps missing");
        string validDiffuse = FindDiffuse(library);
        string invalid = Path.Combine(output, "invalid.dds");
        File.WriteAllText(invalid, "invalid DDS");
        diffuse.Text = invalid;
        Dispatcher.UIThread.RunJobs();
        Check(Named<TextBlock>(editor, "SurfaceDiffuseHint").IsVisible, "invalid texture has no diagnostic");
        diffuse.Text = validDiffuse;
        Dispatcher.UIThread.RunJobs();
        Check(Named<Image>(editor, "SurfaceDiffusePreview").Source != null, "selected diffuse was not previewed");
        Click(Named<Button>(editor, "CatalogueNext"));
        Named<TextBox>(editor, "SurfaceName").Text = FixtureName;
        Named<TextBox>(editor, "SurfaceTags").Text = "fixture, paths";
        Dispatcher.UIThread.RunJobs();
        Check(save.IsEnabled, "an empty construction recipe disabled Save on a valid new surface");
        void AddPhase()
        {
            Click(Named<Button>(editor, "AddSurfacePhase"));
            Click(Named<Button>(Child(editor, "ConstructionPhasePicker"), "ConfirmConstructionPhase"));
        }
        AddPhase();
        Check(!save.IsEnabled, "a phase with no resources allowed Save");
        Click(Named<Button>(editor, "AddSurfaceMaterial_0"));
        var picker = Child(editor, "ConstructionResourcePicker");
        var choices = Named<ComboBox>(picker, "ConstructionResourceChoice");
        var worker = choices.Items.OfType<ComboBoxItem>().Single(item => Equals(ToolTip.GetTip(item), "workers"));
        Check(AutomationProperties.GetName(worker) == "Workers", "resource picker did not label the worker resource");
        choices.SelectedItem = worker;
        Named<NumericUpDown>(picker, "ConstructionResourceAmount").Value = .25m;
        Click(Named<Button>(picker, "ConfirmConstructionResource"));
        var amount = Named<NumericUpDown>(editor, "SurfaceAmount_0_workers");
        Check(amount.Value == .25m, "worker amount lost after selection");
        Check(Named<Border>(editor, "SurfaceCostRow_0_workers").GetVisualDescendants().OfType<Image>().Any(image => image.Source != null), "worker resource icon missing");
        Check(save.IsEnabled, "valid new surface cannot save: " + Named<TextBlock>(editor, "SurfaceSaveReason").Text);
        AddPhase();
        Check(!save.IsEnabled, "incomplete second phase allowed Save");
        Click(Named<Button>(editor, "RemoveSurfacePhase_1"));
        Click(Named<Button>(editor, "AddSurfaceMaterial_0"));
        picker = Child(editor, "ConstructionResourcePicker");
        Check(Named<ComboBox>(picker, "ConstructionResourceChoice").Items.OfType<ComboBoxItem>().All(item => !Equals(ToolTip.GetTip(item), "workers")), "picker offered the same resource twice");
        Click(Named<Button>(picker, "CancelConstructionResource"));
        Check(save.IsEnabled, "cancelling the resource picker or removing the incomplete phase invalidated the draft");
        Render(editor, Path.Combine(output, "surface-construction.png"), (int)editor.Width, (int)editor.Height);
        Click(save);
        WaitFor(() => !editor.IsVisible, "new surface did not save: " + Named<TextBlock>(editor, "SurfaceEditorError").Text);
        var entry = library.Load().Single(e => e.Name == FixtureName);
        var saved = library.Edit(entry);
        Check(captures == 1 && File.ReadAllBytes(entry.PreviewPath).SequenceEqual(SurfaceLibraryTests.FramePng), "new surface did not publish the captured image");
        Check(saved.Tags.SequenceEqual(new[]{"fixture","paths"}) && saved.Phases.Single().Cost["workers"] == .25, "tags or construction did not round-trip");
        Check(File.Exists(Path.Combine(entry.Folder, saved.MaterialName)) && File.Exists(saved.DiffusePath) && !File.Exists(Path.Combine(entry.Folder, "surface.json")), "new surface did not use the central catalogue and owned assets");
    }

    private static bool IsAtOrUnder(string path, string parent) =>
        path.Equals(parent, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string SourceRuntime(string[] args)
    {
        string? given = Program.Argument(args, "--runtime-root") ?? Program.Argument(args, "--game-root");
        if (given == null) return Path.Combine(Configuration.DiscoverGameRoot(), "WorldOverhaul");
        string full = Path.GetFullPath(given);
        if (File.Exists(Path.Combine(full, "SOVIET64.exe")) || Directory.Exists(Path.Combine(full, "WorldOverhaul")))
            return Path.Combine(full, "WorldOverhaul");
        return full;
    }

    private static void PrepareFixture(string sourceGame, string sourceRuntime, string game, string runtime)
    {
        CopyTree(Path.Combine(sourceRuntime, "config/core"), Path.Combine(runtime, "config/core"));
        string registry = Path.Combine(sourceRuntime, ExperimentalPackages.FileName);
        if (File.Exists(registry)) File.Copy(registry, Path.Combine(runtime, ExperimentalPackages.FileName));
        string settings = Path.Combine(runtime, "config/launcher/settings.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        File.WriteAllText(settings, "ui_mode=asset_creator\n");
        string prices = Path.Combine(runtime, "vfx/launcher/startprices.json");
        Directory.CreateDirectory(Path.GetDirectoryName(prices)!);
        File.Copy(Path.Combine(sourceRuntime, "vfx/launcher/startprices.json"), prices);
        string resourceDefinitions = Path.Combine(runtime, "config/resources/native");
        Directory.CreateDirectory(resourceDefinitions);
        foreach (string id in new[] { "workers", "gravel" })
            File.WriteAllText(Path.Combine(resourceDefinitions, id + ".ini"), "$INTERNAL_NAME " + id + "\n$ICON " + id + ".png\n");
        foreach (string name in new[] { "blankbump.dds", "blankspecular.dds" })
        {
            string blank = Path.Combine(sourceGame, "media_soviet/buildings", name);
            if (!File.Exists(blank)) continue;
            string target = Path.Combine(game, "media_soviet/buildings", name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(blank, target, true);
        }
        CopyTree(Path.Combine(sourceGame, "media_soviet/resources"), Path.Combine(game, "media_soviet/resources"));
        string source = Path.Combine(sourceRuntime, "vfx/infrastructure/content/surfaces");
        if (!Directory.Exists(source)) throw new IOException("The source installation has no surface catalogue: " + source);
        string central=Path.Combine(source,"surfaces.json");
        var json=JsonNode.Parse(File.ReadAllText(central))!.AsObject();
        var entries=json["surfaces"]!.AsArray().OfType<JsonObject>()
            .Where((n, i) => i < CopiedSurfaces || n["construction_phases"] is JsonArray { Count: 0 })
            .Select(n=>(JsonObject)n.DeepClone()).ToArray();
        Check(entries.Length>0,"the central catalogue has no surfaces");
        string targetRoot=Path.Combine(runtime,"vfx/infrastructure/content/surfaces");Directory.CreateDirectory(targetRoot);
        foreach(var entry in entries) {
            string relative=(string?)entry["asset_directory"]??throw new IOException("Missing asset_directory");
            CopyTree(Configuration.Within(source,relative),Configuration.Within(targetRoot,relative));
        }
        json["surfaces"]=new JsonArray(entries.Cast<JsonNode>().ToArray());
        File.WriteAllText(Path.Combine(targetRoot,"surfaces.json"),json.ToJsonString());
    }
    private static string FindDiffuse(SurfaceLibrary library)
    {
        foreach (var entry in library.Load())
        {
            string candidate = library.Edit(entry).DiffusePath;
            if (File.Exists(candidate) && library.ValidateTexture(candidate, false) == null) return candidate;
        }
        throw new IOException("Surface editor UI: no copied surface texture satisfies the catalogue texture requirements");
    }

    private static void CopyTree(string from, string to)
    {
        if (!Directory.Exists(from)) throw new IOException("The source installation is missing " + from);
        foreach (string path in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, true);
        }
    }

    private static Dictionary<string, string> Hashes(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(folder, path), path => { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); });

    private static bool Equal(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out string? hash) && hash == pair.Value);

    private static string Error(MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(text => text.Name == "SurfaceLibraryError" && text.IsVisible)?.Text ?? "";

    private static T Named<T>(Visual host, string name) where T : Control
    {
        var found = host.GetVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name)
            ?? (host as ILogical)?.GetLogicalDescendants().OfType<T>().FirstOrDefault(control => control.Name == name);
        if (found != null) return found;
        string extra = host is MainWindow window && Error(window).Length > 0 ? " The page reported: " + Error(window) : "";
        throw new IOException("Surface editor UI: no " + typeof(T).Name + " named \"" + name + "\"." + extra);
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void WaitFor(Func<bool> condition, string message)
    {
        for (int attempt = 0; attempt < 400; attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            Thread.Sleep(25);
        }
        Dispatcher.UIThread.RunJobs();
        Check(condition(), message);
    }

    private static void Render(Window window, string path, int width, int height)
    {
        Dispatcher.UIThread.RunJobs();
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(path);
    }
}
