using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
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
    private static string FixtureId = "ui_fixture_lane";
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
            Check(entries.Count > 0, "the fixture surface catalogue is empty");
            Check(entries.Any(entry => !entry.IsCustom), "the fixture has no native surface to check");
            Check(library.Resources.Count > 0, "the fixture has no materials, so the cost picker cannot be exercised");
            Check(library.PhaseOptions.Count > 0, "the fixture has no construction phase options");
            var blank = library.NewDraft();
            Check(blank.SpecularPath.Length > 0 && File.Exists(blank.SpecularPath), "a new draft does not default the specular map to the installed blank map");
            Check(blank.BumpPath.Length > 0 && File.Exists(blank.BumpPath), "a new draft does not default the bump map to the installed blank map");
            string diffuse = FindDiffuse(library, surfacesRoot);

            SelfTests.SuppressSteamRefresh = true;
            SelfTests.SuppressRemoteFeeds = true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            var window = new MainWindow(game);
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.Navigate("create_content");
                Dispatcher.UIThread.RunJobs();
                Click(Named<Button>(window, "CreateContent_Surfaces"));
                var add = Named<Button>(window, "AddSurface");
                Check(add.IsEnabled, "the Add surface button is disabled");
                Check(Error(window).Length == 0, "the surface page reported an error: " + Error(window));
                Check(window.GetVisualDescendants().OfType<Button>().Any(button => button.Name?.StartsWith("EditSurface_", StringComparison.Ordinal) == true),"native surfaces lack Edit");
                Check(!window.GetVisualDescendants().OfType<Button>().Any(button=>button.Name?.StartsWith("RemoveSurface_",StringComparison.Ordinal)==true),"native surface offered Remove");
                Check(window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text != null && text.Text.StartsWith("Source:", StringComparison.Ordinal)),
                    "the overview did not display catalogue source labels");
                Render(window, Path.Combine(output, "surface-overview.png"), 1200, 900);

                Click(add);
                var copyChoice=window.OwnedWindows.Single(owned=>owned.Name=="NewContentDialog");
                Named<RadioButton>(copyChoice,"NewContentCopy").IsChecked=true;
                Dispatcher.UIThread.RunJobs();
                Click(Named<Button>(copyChoice,"NewContentContinue"));
                var copyEditor=(SurfaceEditorDialog)window.OwnedWindows.Single(owned=>owned.Name=="SurfaceEditorDialog");
                Check(System.Text.RegularExpressions.Regex.IsMatch(Named<TextBox>(copyEditor,"SurfaceIdentifier").Text!,@"_\d{3}$"),"copied surface has no generated ID");
                Check(!string.IsNullOrWhiteSpace(Named<TextBox>(copyEditor,"SurfaceDiffusePath").Text),"copied surface has no source texture");
                copyEditor.Close();Dispatcher.UIThread.RunJobs();
                Check(!copyEditor.IsVisible && library.Load().Count==entries.Count,"cancelled surface copy wrote to the catalogue");

                var native=entries.First(e=>!e.IsCustom && e.Id=="asphalt_lane_2");
                var nativeBefore=Hashes(native.Folder);
                Click(Named<Button>(window,"EditSurface_"+native.Id));
                var nativeEditor=(SurfaceEditorDialog)window.OwnedWindows.Single();
                Dispatcher.UIThread.RunJobs();
                Check(Named<Image>(nativeEditor,"SurfaceLitPreview").Source!=null,"native lit preview missing");
                var originalPreview=Named<Image>(nativeEditor,"SurfaceLitPreview").Source;
                var comparisonBaseline=Named<Image>(nativeEditor,"SurfaceOriginalPreview").Source;
                Check(comparisonBaseline!=null&&!Named<TextBlock>(nativeEditor,"SurfaceOldLabel").IsVisible,"initial comparison baseline or labels incorrect");
                Named<Slider>(nativeEditor,"SurfaceDiffuseStrength").Value=.75;
                Named<Slider>(nativeEditor,"SurfaceShininess").Value=48;
                Dispatcher.UIThread.RunJobs();
                Check(!ReferenceEquals(originalPreview,Named<Image>(nativeEditor,"SurfaceLitPreview").Source),"slider did not refresh preview");
                Check(!nativeEditor.GetVisualDescendants().OfType<NumericUpDown>().Any(n=>n.IsEffectivelyVisible&&n.Name is "SurfaceRenderChannel" or "SurfacePhaseShowChannel_0"),"channel controls exposed");
                Check(ReferenceEquals(comparisonBaseline,Named<Image>(nativeEditor,"SurfaceOriginalPreview").Source),"old preview changed with sliders");
                Check(Named<TextBlock>(nativeEditor,"SurfaceOldLabel").IsVisible&&Named<TextBlock>(nativeEditor,"SurfaceNewLabel").IsVisible,"changed comparison labels missing");
                Render(nativeEditor,Path.Combine(output,"surface-material-sliders.png"),1040,860);
                Click(Named<Button>(nativeEditor,"SaveSurface"));
                WaitFor(()=>nativeEditor.OwnedWindows.Any(w=>w.Name=="SurfaceUpdateRoads"),"update prompt missing");
                var choice=nativeEditor.OwnedWindows.Single();
                Check(Equal(nativeBefore,Hashes(native.Folder)),"surface saved before confirmation");
                Click(Named<Button>(choice,"KeepEditing"));
                WaitFor(()=>Named<Button>(nativeEditor,"SaveSurface").IsEnabled,"cancel failed to restore editor");
                Check(Equal(nativeBefore,Hashes(native.Folder)),"cancelled save wrote files");
                Click(Named<Button>(nativeEditor,"SaveSurface"));
                WaitFor(()=>nativeEditor.OwnedWindows.Any(w=>w.Name=="SurfaceUpdateRoads"),"second update prompt missing");
                choice=nativeEditor.OwnedWindows.Single();
                Render(choice,Path.Combine(output,"surface-update-choice.png"),610,280);
                Click(Named<Button>(choice,"DiscardChanges"));
                WaitFor(()=>!nativeEditor.IsVisible,"native save did not close");
                var nativeAfter=library.Load().Single(e=>e.Id==native.Id);
                Check(!nativeAfter.IsCustom,"native edit changed ownership");
                Check(File.ReadAllText(Path.Combine(native.Folder,library.Edit(nativeAfter).MaterialName)).Contains("$SPECULARPOWER 48"),"shininess missing in saved material");
                add=Named<Button>(window,"AddSurface");
                Click(add);
                var creation=window.OwnedWindows.Single(owned=>owned.Name=="NewContentDialog");
                Click(Named<Button>(creation,"NewContentContinue"));
                var editor = (SurfaceEditorDialog)window.OwnedWindows.Single(owned => owned.Name == "SurfaceEditorDialog");
                Dispatcher.UIThread.RunJobs();
                Check(!Named<Button>(editor, "SaveSurface").IsEnabled, "Save is enabled before the surface has an identity");
                Check((Named<TextBox>(editor, "SurfaceIdentifier").Text ?? "").Length == 0, "a new surface dialog pre-filled the identifier");
                Check(Named<TextBox>(editor, "SurfaceSpecularPath").Text == blank.SpecularPath, "the dialog did not default the specular map to the installed blank map");
                Check(Named<TextBox>(editor, "SurfaceBumpPath").Text == blank.BumpPath, "the dialog did not default the bump map to the installed blank map");

                Named<TextBox>(editor, "SurfaceName").Text = FixtureName;
                Dispatcher.UIThread.RunJobs();
                FixtureId=Named<TextBox>(editor,"SurfaceIdentifier").Text!;
                Check(System.Text.RegularExpressions.Regex.IsMatch(FixtureId,@"^ui_fixture_lane_\d{3}$"),"name-based generated ID missing");
                Named<TextBox>(editor, "SurfaceDiffusePath").Text = diffuse;
                Dispatcher.UIThread.RunJobs();
                var diffuseHint = Named<TextBlock>(editor, "SurfaceDiffuseHint");
                Check(diffuseHint.Text!.StartsWith("Required.", StringComparison.Ordinal), "a valid diffuse texture was reported as a problem: " + diffuseHint.Text);
                Check(Named<Image>(editor, "SurfaceLitPreview").Source != null, "the valid diffuse texture was not previewed");
                Check(!Named<Button>(editor, "SaveSurface").IsEnabled, "Save was enabled before the phase had a material");

                Named<ComboBox>(editor, "SurfacePhaseChoice_0").SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                Check(!Named<Button>(editor, "SaveSurface").IsEnabled, "Save was enabled before a material amount was entered");

                Click(Named<Button>(editor, "AddSurfaceMaterial_0"));
                var picker = editor.OwnedWindows.Single(owned => owned.Name == "SurfaceResourcePicker");
                Check(picker.GetVisualDescendants().OfType<Button>().Where(b=>b.Tag is string).All(b=>ConstructionResources.CanAdd((string)b.Tag!)),"unsuitable resource offered for construction");
                foreach(string excluded in new[]{"water","colorwater","usagewater","fuel","oil","bitumen","food","meat","livestock","plants","clothes","eletronics","fertiliser_liquid","waste_mixed"})
                    Check(!ConstructionResources.CanAdd(excluded),"unsuitable resource allowed: "+excluded);
                foreach(string included in new[]{"workers","gravel","asphalt","steel","concrete","boards","ecomponents"})
                    Check(ConstructionResources.CanAdd(included),"construction resource excluded: "+included);
                var pick = picker.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.Name == "PickResource_workers")
                    ?? throw new IOException("Surface editor UI: the material picker listed no materials");
                string picked = pick.Name!["PickResource_".Length..];
                var selected = library.Resources.First(resource => resource.Id.Equals(picked, StringComparison.OrdinalIgnoreCase));
                string selectedLabel = selected.Name.Length > 0 ? selected.Name : selected.Id;
                Check(AutomationProperties.GetName(pick) == selectedLabel, "the picker labelled " + picked + " as " + AutomationProperties.GetName(pick));
                Check((ToolTip.GetTip(pick)?.ToString() ?? "") == picked, "the picker did not expose the raw material id as a tooltip");
                Click(pick);
                Check(!editor.OwnedWindows.Any(), "the picker stayed open after a material was chosen");
                var amount = Named<NumericUpDown>(editor, "SurfaceAmount_0_" + picked);
                var row = Named<Border>(editor, "SurfaceCostRow_0_" + picked);
                Check(row.GetVisualDescendants().OfType<TextBlock>().First().Text == selectedLabel, "the cost row labelled the material with the raw token " + picked);
                Check(row.GetVisualDescendants().OfType<Image>().Any(image=>image.Source!=null),"selected worker material has no icon");
                amount.Value = 0.25m;
                Dispatcher.UIThread.RunJobs();
                Check(Named<Button>(editor, "SaveSurface").IsEnabled, "Save stayed disabled after a valid identity, diffuse map, phase and material amount");

                Click(Named<Button>(editor, "AddSurfacePhase"));
                Named<Border>(editor, "SurfacePhase_1");
                Check(!Named<Button>(editor, "SaveSurface").IsEnabled, "an incomplete second phase still allowed Save");
                Click(Named<Button>(editor, "RemoveSurfacePhase_1"));
                Dispatcher.UIThread.RunJobs();
                Check(Named<Button>(editor, "SaveSurface").IsEnabled, "removing the incomplete phase did not restore a valid draft");
                Check(!editor.GetVisualDescendants().OfType<Border>().Any(border => border.Name == "SurfacePhase_1"), "the removed phase row is still in the dialog");

                Click(Named<Button>(editor, "AddSurfaceMaterial_0"));
                picker = editor.OwnedWindows.Single(owned => owned.Name == "SurfaceResourcePicker");
                Check(!picker.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "PickResource_" + picked), "the picker offered an already used material");
                Click(Named<Button>(picker, "CancelResourcePicker"));
                Dispatcher.UIThread.RunJobs();
                Check(!editor.OwnedWindows.Any(), "cancelling the material picker left it open");
                Check(Named<Button>(editor, "SaveSurface").IsEnabled, "cancelling the material picker changed the draft");
                string invalid=Path.Combine(output,"invalid.dds");File.WriteAllText(invalid,"not a texture");
                Named<TextBox>(editor,"SurfaceDiffusePath").Text=invalid;
                Dispatcher.UIThread.RunJobs();
                Check(!Named<Button>(editor,"SaveSurface").IsEnabled,"invalid DDS allowed Save");
                Check(Named<TextBlock>(editor,"SurfaceDiffuseHint").Text!.Contains("AI chat"),"invalid DDS omitted conversion hint");
                Named<TextBox>(editor,"SurfaceDiffusePath").Text=diffuse;
                Dispatcher.UIThread.RunJobs();
                Render(editor, Path.Combine(output, "surface-editor.png"), 1040, 860);
                var editorScroll=editor.GetVisualDescendants().OfType<ScrollViewer>().First();
                editorScroll.Offset=new Vector(0,editorScroll.Extent.Height);
                Dispatcher.UIThread.RunJobs();
                Render(editor,Path.Combine(output,"surface-construction.png"),1040,860);

                string folder = Path.Combine(surfacesRoot, FixtureId);
                Check(!Directory.Exists(folder), "the fixture already contains " + FixtureId);
                Click(Named<Button>(editor, "SaveSurface"));
                WaitFor(()=>editor.OwnedWindows.Any(w=>w.Name=="SurfaceUpdateRoads"),"save warning missing");
                Click(Named<Button>(editor.OwnedWindows.Single(),"DiscardChanges"));
                WaitFor(() => !editor.IsVisible, "the editor did not close after Save");
                FixtureId=new SurfaceLibrary(runtime).Load().Single(e=>e.Name==FixtureName).Id;
                folder=Path.Combine(surfacesRoot,FixtureId);
                Check(Directory.Exists(folder), "Save did not create the surface folder");
                Check(!File.Exists(Path.Combine(folder,"surface.json")),"central save wrote legacy surface.json");
                Check(JsonNode.Parse(File.ReadAllText(Path.Combine(surfacesRoot,"surfaces.json")))!["surfaces"]!.AsArray().OfType<JsonObject>().Any(e=>CatalogueIdentity.Reference(e)==FixtureId),"shared catalogue omitted saved surface");
                foreach (string file in new[] { FixtureId + ".dds", FixtureId + ".mtl" })
                    Check(File.Exists(Path.Combine(folder, file)), "Save did not write " + file);
                var saved = new SurfaceLibrary(runtime).Load().FirstOrDefault(entry => entry.Id == FixtureId);
                Check(saved != null && saved.IsCustom, "the saved surface is not discoverable as a custom surface");
                Check(saved!.Source=="Custom","source not persisted in central catalogue");
                Check(window.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "EditSurface_" + FixtureId), "the saved surface has no Edit action");
                Check(window.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "RemoveSurface_" + FixtureId), "the saved surface has no Remove action");
                Check(window.GetVisualDescendants().OfType<Button>().Where(button => button.Name?.StartsWith("RemoveSurface_", StringComparison.Ordinal) == true).All(button => button.Name == "RemoveSurface_" + FixtureId),
                    "a native surface offered a Remove action after a custom surface was saved");
                Check(window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text != null && text.Text.Contains("1 custom", StringComparison.Ordinal)),
                    "the overview did not count the new custom surface");
                Render(window, Path.Combine(output, "surface-overview-saved.png"), 1200, 900);

                var before = Hashes(folder);
                Click(Named<Button>(window, "EditSurface_" + FixtureId));
                var edit = (SurfaceEditorDialog)window.OwnedWindows.Single(owned => owned.Name == "SurfaceEditorDialog");
                Dispatcher.UIThread.RunJobs();
                Check(Named<TextBox>(edit, "SurfaceIdentifier").IsReadOnly, "an existing surface lets its identifier be changed");
                Check(Named<TextBox>(edit, "SurfaceName").Text == FixtureName, "the editor did not load the saved name");
                edit.Close();Dispatcher.UIThread.RunJobs();
                Check(!edit.IsVisible&&!edit.OwnedWindows.Any(),"unchanged edit raised unsaved warning");
                Click(Named<Button>(window,"EditSurface_"+FixtureId));
                edit=(SurfaceEditorDialog)window.OwnedWindows.Single(owned=>owned.Name=="SurfaceEditorDialog");
                Dispatcher.UIThread.RunJobs();
                Named<TextBox>(edit, "SurfaceName").Text = "Renamed but discarded";
                Dispatcher.UIThread.RunJobs();
                edit.Close();
                Dispatcher.UIThread.RunJobs();
                var discard = edit.OwnedWindows.Single(owned => owned.Name == "SurfaceDiscardConfirm");
                Check(Equal(before, Hashes(folder)), "opening or closing the editor wrote to disk before Save");
                Click(Named<Button>(discard, "KeepEditing"));
                Dispatcher.UIThread.RunJobs();
                Check(edit.IsVisible, "Keep editing closed the editor");
                Check(!edit.OwnedWindows.Any(), "the discard prompt stayed open after Keep editing");
                edit.Close();
                Dispatcher.UIThread.RunJobs();
                discard = edit.OwnedWindows.Single(owned => owned.Name == "SurfaceDiscardConfirm");
                Click(Named<Button>(discard, "DiscardChanges"));
                WaitFor(() => !edit.IsVisible, "Discard changes did not close the editor");
                Check(Equal(before, Hashes(folder)), "discarding changes wrote to disk");

                Click(Named<Button>(window, "RemoveSurface_" + FixtureId));
                var confirm = window.OwnedWindows.Single();
                Check(Directory.Exists(folder), "the surface was removed before the confirmation was accepted");
                Click(confirm.GetVisualDescendants().OfType<Button>().First(button => button.Content?.ToString() == "Remove"));
                WaitFor(() => !window.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "RemoveSurface_" + FixtureId),
                    "the removed surface is still listed");
                Check(!new SurfaceLibrary(runtime).Load().Any(entry => entry.Id == FixtureId), "the removed surface is still in the catalogue");

                Check(!Named<Button>(window, "Navigation_share_content").IsEnabled, "Workshop publishing must remain disabled");
                Dispatcher.UIThread.RunJobs();
                

                Console.WriteLine("PASS: surface overview permits native editing and custom removal; native material sliders and save confirmation/cancellation pass; the Add surface modal validates identity, texture, construction phase and material amount before Save; the installed blank maps default into a new draft; the material picker labels entries from the catalogue and refuses duplicates; discard/keep-editing and confirmed removal never wrote early. Fixture only. Rendered " + output);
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
        var entries=json["surfaces"]!.AsArray().OfType<JsonObject>().Take(CopiedSurfaces).Select(n=>(JsonObject)n.DeepClone()).ToArray();
        Check(entries.Length>0,"the central catalogue has no surfaces");
        string targetRoot=Path.Combine(runtime,"vfx/infrastructure/content/surfaces");Directory.CreateDirectory(targetRoot);
        foreach(var entry in entries) {
            string relative=(string?)entry["asset_directory"]??throw new IOException("Missing asset_directory");
            CopyTree(Configuration.Within(source,relative),Configuration.Within(targetRoot,relative));
        }
        json["surfaces"]=new JsonArray(entries.Cast<JsonNode>().ToArray());
        File.WriteAllText(Path.Combine(targetRoot,"surfaces.json"),json.ToJsonString());
    }
    private static string FindDiffuse(SurfaceLibrary library, string surfacesRoot)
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
        var found = host.GetVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name);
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
