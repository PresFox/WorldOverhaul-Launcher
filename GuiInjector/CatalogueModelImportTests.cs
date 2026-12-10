using Avalonia;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal static partial class CatalogueModelImportTests
{
    internal static int Run(string[] args)
    {
        try
        {
            string Arg(string key) => Path.GetFullPath(Program.Argument(args,key) ?? throw new IOException(key+" required"));
            string source = Arg("--runtime-root"), output = Arg("--output");
            if (Path.Exists(output) || output.StartsWith(source,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Use a fresh output directory outside the runtime.");
            ModelTextureImportTests.Run(output);
            string game = Path.Combine(output,"game");
            string runtime = Path.Combine(game,"WorldOverhaul");
            var sourceLibrary = new RoadContentLibrary(source);
            var origin = sourceLibrary.Load(RoadContentKind.Lights).Single(e => e.Data["internal_name"]?.GetValue<string>() == "moscow_single");
            string catalogue = Path.Combine(runtime,"vfx/infrastructure/content/lights");
            CopyFiles(origin.Folder,Path.Combine(catalogue,Path.GetFileName(origin.Folder)));
            File.Copy(Path.Combine(Path.GetDirectoryName(origin.Folder)!,"lights.json"),Path.Combine(catalogue,"lights.json"));
            string media = Path.Combine(Path.GetDirectoryName(source)!,"media_soviet");
            foreach (string file in new[] {"blankdiffuse.dds","blankspecular.dds","blankbump.dds","buildings/blankspecular.dds","buildings/blankbump.dds"})
            {
                string target = Path.Combine(game,"media_soviet",file);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(media,file),target);
            }
            var inputs = CreateInputs(Path.Combine(output,"inputs"));
            var originals = Directory.GetFiles(Path.GetDirectoryName(inputs.Obj)!).ToDictionary(path => path,File.ReadAllBytes);
            SelfTests.SuppressSteamRefresh = SelfTests.SuppressRemoteFeeds = true;
            Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing=false }).SetupWithoutStarting();
            var owner = new Window { Width=1200,Height=900 };
            owner.Show();
            try
            {
                var library = new RoadContentLibrary(runtime);
                var entry = library.Load(RoadContentKind.Lights).Single(e => e.Id == origin.Id);
                CheckOtherFormats(owner,game,inputs,library.Edit(entry));
                CheckTextureMode(owner,game,inputs);
                CheckNewAsset(owner,runtime,library,entry,inputs.Glb);
                CheckParentRoundTrip(owner,runtime,library,entry,inputs);
                CheckSeasonalModel(owner,sourceLibrary,runtime,inputs.Glb);
                Check(originals.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)), "import modified a source file");
            }
            finally { owner.Close(); Pump(); }
            Console.WriteLine("PASS catalogue model import: OBJ, Wavefront MTL, NMF, embedded GLB, per-submaterial DDS, cancel, save and reopen.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void CheckSeasonalModel(Window owner,RoadContentLibrary source,string runtime,string glb)
    {
        var prop=source.Load(RoadContentKind.Props).First(p=>p.Data["era"]?["old"]?["material_variants"] is JsonObject);
        string target=Path.Combine(runtime,"vfx/infrastructure/content/props");
        CopyFiles(prop.Folder,Path.Combine(target,Path.GetFileName(prop.Folder)));
        File.Copy(Path.Combine(Path.GetDirectoryName(prop.Folder)!,"props.json"),Path.Combine(target,"props.json"));
        var library=new RoadContentLibrary(runtime);
        var draft=library.Edit(library.Load(RoadContentKind.Props).Single(p=>p.Id==prop.Id));
        var window=new RoadContentEditorDialog(library,draft,runtime);
        _=window.ShowDialog<bool>(owner); Pump(); Click(Button(window,"CatalogueEraOld"));
        var seasons=Find<ComboBox>(window,"ContentSeason");
        string grow=draft.MaterialPath;
        var original=draft.ActiveData["material_variants"]!.DeepClone();
        seasons.SelectedItem="winter"; Pump();
        string previous=draft.MaterialPath;
        Click(Button(window,"ChooseContentmodel"));
        var import=window.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
        SelectFile(import,"ImportModelFile",glb);
        Click(Button(import,"SaveModelImport"));
        Wait(()=>!import.IsVisible&&draft.MaterialPath!=previous,"the winter replacement was not staged");
        string staged=draft.MaterialPath;
        Check(Text(window,"ContentMaterial")==Path.GetFileName(staged),"the selected season must show the imported material");
        seasons.SelectedItem="grow"; Pump();
        Check(draft.MaterialPath==grow,"changing the winter model replaced the grow material");
        seasons.SelectedItem="winter"; Pump();
        Check(draft.MaterialPath==staged,"switching seasons discarded the replacement material");
        Click(Button(window,"CatalogueNext")); Click(Button(window,"SaveRoadContent"));
        Click(Button(window.OwnedWindows.Single(),"ConfirmContentSave"));
        Wait(()=>!window.IsVisible||Button(window,"SaveRoadContent").IsEffectivelyEnabled,"seasonal Save did not finish");
        Check(!window.IsVisible,"seasonal Save failed: "+(window.IsVisible?Text(window,"CatalogueNotificationMessage"):""));
        var saved=library.Edit(library.Load(RoadContentKind.Props).Single(p=>p.Id==prop.Id));
        saved.SelectedEra="old"; saved.SelectSeason("winter");
        var variants=saved.ActiveData["material_variants"]!;
        Check(File.Exists(saved.MaterialPath)&&Path.ChangeExtension(saved.ModelPath,".mtl")==saved.MaterialPath&&
            JsonNode.DeepEquals(original["grow"],variants["grow"])&&JsonNode.DeepEquals(original["harvest"],variants["harvest"]),
            "the model and winter MTL must reopen as a pair with the other seasons preserved");
    }

    static void CheckOtherFormats(Window owner,string game,Inputs input,RoadContentDraft native)
    {
        ModelImportFiles Apply(string model,string? material)
        {
            var dialog = new CatalogueModelImportDialog(game);
            var result = dialog.ShowDialog<ModelImportFiles?>(owner);
            Pump();
            SelectFile(dialog,"ImportModelFile",model);
            if (material == null)
            {
                Check(!Button(dialog,"ImportMaterialFile").IsEffectivelyEnabled && Text(dialog,"ImportMaterialName") == "embedded.mtl",
                    "GLB supplies its own same-named material");
                DisabledReason(Button(dialog,"ImportMaterialFile"),"GLB","material");
            }
            else SelectFile(dialog,"ImportMaterialFile",material);
            Check(Button(dialog,"SaveModelImport").IsEffectivelyEnabled,"a complete material can be applied");
            Click(Button(dialog,"SaveModelImport"));
            Wait(() => result.IsCompleted, "import result did not complete");
            return result.GetAwaiter().GetResult() ?? throw new IOException("No imported model returned.");
        }

        using (var files = Apply(input.Obj,input.Mtl))
        {
            var blocks = CatalogueMaterialBlocks.Read(File.ReadAllText(files.MaterialPath!));
            Check(blocks.ContainsKey("pole") && blocks.ContainsKey("glass"), "Wavefront names were translated into game submaterial blocks");
            CheckColour(Map(files.MaterialPath!,"pole",0,game), red:true);
            CheckColour(Map(files.MaterialPath!,"pole",1,game), red:false);
        }
        using (var files = Apply(native.ModelPath,native.MaterialPath))
        {
            Check(File.ReadAllBytes(files.ModelPath).SequenceEqual(File.ReadAllBytes(native.ModelPath)), "native NMF bytes changed");
            string name = CatalogueMaterialBlocks.Read(File.ReadAllText(native.MaterialPath)).Keys.First();
            Check(File.ReadAllBytes(Map(files.MaterialPath!,name,0,game)).SequenceEqual(File.ReadAllBytes(Map(native.MaterialPath,name,0,game))),
                "native MTL lost its diffuse DDS");
        }
        using (var files = Apply(input.Glb,null))
        {
            Check(Path.GetFileNameWithoutExtension(files.MaterialPath) == Path.GetFileNameWithoutExtension(input.Glb),
                "embedded material keeps the GLB basename");
            CheckColour(Map(files.MaterialPath!,"glass",0,game), red:true);
        }
    }

    static void CheckTextureMode(Window owner, string game, Inputs input)
    {
        using var native = ReplacementModelImport.Stage(input.Obj, input.Mtl, decodeBytes: ModelTextureImport.DecodeImage);
        string fixture = Path.Combine(game, "texture-mode");
        Directory.CreateDirectory(fixture);
        string material = Path.Combine(fixture, "authored.mtl");
        string odd = Path.Combine(game, "media_soviet", "authored_odd.dds");
        // Heights 29 and 32 both use eight DXT5 block rows. The last row is
        // partially cropped at 29 pixels without changing the one-level payload.
        byte[] atypical = DdsWriter.EncodeDxt5(new RgbaImage(16, 32, new byte[16 * 32 * 4]), mipChain: false);
        BinaryPrimitives.WriteUInt32LittleEndian(atypical.AsSpan(12), 29);
        Check(ModelTextureImport.ValidateDds(atypical, "authored_odd.dds", checkAspect: false) == (16, 29),
            "atypical DDS fixture has the wrong geometry or payload");
        File.WriteAllBytes(odd, atypical);
        File.Copy(input.Dds, Path.Combine(fixture, "authored_normal.dds"));
        const string suffix = "$END\n$SUBMATERIAL unused\n$TEXTURE_MTL 0 missing.dds\n";
        string text = """
            $SUBMATERIAL pole
            $TEXTURE 0 authored_odd.dds
            $DIFFUSECOLOR 0.3 0.4 0.5 0.6
            $SUBMATERIAL glass
            $TEXTURE 0 authored_odd.dds
            $TEXTURE_MTL 1 authored_normal.dds
            $TEXTURE 2 authored_odd.dds
            $SPECULARCOLOR 0.6 0.7 0.8 1
            """ + "\n" + suffix;
        File.WriteAllText(material, text);
        byte[] geometry = File.ReadAllBytes(native.ModelPath);

        (CatalogueModelImportDialog Dialog, Task<ModelImportFiles?> Result) Open()
        {
            var result = CatalogueModelImportDialog.EditTextureAsync(owner, game, native.ModelPath, material, "glass", treeMaterial: true);
            Pump();
            var dialog = owner.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
            Wait(() => Button(dialog,"SaveModelImport").IsEffectivelyEnabled, "texture dialog did not preload");
            var selector = Find<ComboBox>(dialog,"ImportSubmaterial");
            Check(dialog.Title == "Edit texture" &&
                !dialog.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "ImportModelFile" && button.IsEffectivelyVisible) &&
                Text(dialog,"ImportModelName") == Path.GetFileName(native.ModelPath) &&
                Text(dialog,"ImportMaterialName") == "authored.mtl" && (string?)selector.SelectedItem == "glass" &&
                selector.Items.Cast<string>().SequenceEqual(["pole", "glass"]) &&
                Text(dialog,"ImportDiffuseMap") == "authored_odd.dds" && Text(dialog,"ImportBumpMap") == "authored_normal.dds" &&
                !dialog.GetVisualDescendants().OfType<Button>().Any(button => button.Name == "ImportSpecularFile"),
                "texture mode must preload model, authored material, active block, diffuse and tree bump maps");
            return (dialog, result);
        }
        var untouched = Open();
        SelectFile(untouched.Dialog,"ImportMaterialFile",material);
        Click(Button(untouched.Dialog,"SaveModelImport"));
        Wait(() => untouched.Result.IsCompleted, "unchanged texture apply did not finish");
        Check(untouched.Result.GetAwaiter().GetResult() == null, "applying unchanged preloaded assets returned a replacement");

        var edited = Open();
        SelectFile(edited.Dialog,"ImportBumpFile",input.Diffuse);
        Click(Button(edited.Dialog,"SaveModelImport"));
        Wait(() => edited.Result.IsCompleted, "changed texture apply did not finish");
        using var files = edited.Result.GetAwaiter().GetResult() ?? throw new IOException("No edited texture package returned.");
        string saved = File.ReadAllText(files.MaterialPath!);
        Check(geometry.SequenceEqual(File.ReadAllBytes(files.ModelPath)) &&
            atypical.SequenceEqual(File.ReadAllBytes(Map(files.MaterialPath!, "glass", 0, game))) &&
            atypical.SequenceEqual(File.ReadAllBytes(Map(files.MaterialPath!, "glass", 2, game))) &&
            saved.Contains("$SPECULARCOLOR 0.6 0.7 0.8 1", StringComparison.Ordinal) && saved.EndsWith(suffix, StringComparison.Ordinal) &&
            !File.ReadAllBytes(Map(files.MaterialPath!, "glass", 1, game)).SequenceEqual(File.ReadAllBytes(input.Dds)) &&
            File.ReadAllText(material) == text && File.ReadAllBytes(native.ModelPath).SequenceEqual(geometry),
            "texture edit did not preserve geometry, original material properties, untouched maps and live files");
    }

    static void CheckParentRoundTrip(Window owner,string runtime,RoadContentLibrary library,RoadContentEntry entry,Inputs input)
    {
        var draft = library.Edit(entry);
        byte[] preview = File.ReadAllBytes(draft.PreviewPath), top = File.ReadAllBytes(draft.PreviewTopPath);
        string catalogue = Path.Combine(Path.GetDirectoryName(entry.Folder)!,"lights.json");
        byte[] before = File.ReadAllBytes(catalogue);
        RoadContentEditorDialog OpenParent()
        {
            var parent = new RoadContentEditorDialog(library,draft,runtime) {
                CaptureLightAppearance=_ => Task.FromResult(new LightPreviewImages(preview,top)) };
            _=parent.ShowDialog<bool>(owner); Pump(); Click(Button(parent,"CatalogueEraOld"));
            return parent;
        }
        var editor = OpenParent();
        string originalModel = draft.ModelPath, originalMaterial = draft.MaterialPath;
        CatalogueModelImportDialog Open()
        {
            Click(Button(editor,"ChooseContentmodel"));
            Wait(() => editor.OwnedWindows.OfType<CatalogueModelImportDialog>().Any(), "Change model did not open its import dialog");
            var dialog = editor.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
            Check(Text(dialog,"ImportModelName")=="No model selected" && !Button(dialog,"SaveModelImport").IsEffectivelyEnabled &&
                Button(dialog,"ImportModelFile").IsEffectivelyEnabled && !dialog.GetVisualDescendants().OfType<Slider>().Any(),
                "the replacement opens empty, without adjustment sliders");
            var help = Find<TextBlock>(dialog,"ImportFormatHelp");
            Check(help.IsEffectivelyVisible && new[] {"NMF","OBJ","GLB","MTL","PNG","JPEG","DDS","convert"}
                .All(word => help.Text?.Contains(word,StringComparison.OrdinalIgnoreCase)==true),
                "visible import help explains conversion of source models, materials and textures");
            foreach (string name in new[] {"ImportMaterialFile","ImportSubmaterial","ImportDiffuseFile","ImportSpecularFile","ImportBumpFile","SaveModelImport"})
                DisabledReason(Find<Control>(dialog,name),"model");
            return dialog;
        }
        var cancelled = Open();
        SelectFile(cancelled,"ImportModelFile",input.Obj);
        SelectFile(cancelled,"ImportDiffuseFile",input.Diffuse);
        Click(Button(cancelled,"CancelModelImport"));
        Check(!cancelled.IsVisible && draft.ModelPath==originalModel && draft.MaterialPath==originalMaterial,
            "cancelling an edited replacement keeps the parent model and material");

        var discard = Open();
        SelectFile(discard,"ImportModelFile",input.Glb);
        Click(Button(discard,"SaveModelImport"));
        Wait(() => !discard.IsVisible && draft.ModelPath!=originalModel,"parent did not stage GLB");
        string discardedPath = draft.ModelPath;
        Click(Button(editor,"CancelRoadContent"));
        var confirmation = editor.OwnedWindows.Single();
        Click(confirmation.GetVisualDescendants().OfType<Button>().Single(b => b.Content?.ToString()=="Discard changes"));
        Check(!editor.IsVisible && !File.Exists(discardedPath) && File.ReadAllBytes(catalogue).SequenceEqual(before),
            "discarding the parent removes the applied replacement and leaves the catalogue intact");
        draft = library.Edit(entry);
        editor = OpenParent();

        var window = Open();
        SelectFile(window,"ImportModelFile",input.Obj);
        var selector = Find<ComboBox>(window,"ImportSubmaterial");
        Check(selector.Items.Cast<string>().ToHashSet().SetEquals(["pole","glass"]) && !Button(window,"SaveModelImport").IsEffectivelyEnabled,
            "an OBJ starts with its named slots awaiting explicit materials");
        selector.SelectedItem="pole"; Pump();
        SelectFile(window,"ImportDiffuseFile",input.Diffuse);
        SelectFile(window,"ImportSpecularFile",input.Specular);
        SelectFile(window,"ImportBumpFile",input.Dds);
        var diffuse = Text(window,"ImportDiffuseMap");
        SelectFile(window,"ImportDiffuseFile",input.Invalid,expectError:true);
        Check(Text(window,"ImportDiffuseMap")==diffuse, "invalid ratio replaced the current diffuse");
        selector.SelectedItem="glass"; Pump();
        Check(!Button(window,"SaveModelImport").IsEffectivelyEnabled && Text(window,"ImportDiffuseMap")!=diffuse,
            "a texture assigned to the pole did not fill the glass");
        var apply = Button(window,"SaveModelImport");
        string missing = DisabledReason(apply,"glass","diffuse");
        SelectFile(window,"ImportDiffuseFile",input.Specular);
        Check(apply.IsEffectivelyEnabled && ToolTip.GetTip(apply)?.ToString()!=missing,
            "filling the missing diffuse enables Use model and clears its previous explanation");
        Click(Button(window,"SaveModelImport"));
        Wait(() => !window.IsVisible && draft.ModelPath!=originalModel, "the parent did not receive the staged model");
        Check(File.Exists(draft.ModelPath) && File.Exists(draft.MaterialPath) && File.ReadAllBytes(catalogue).SequenceEqual(before),
            "Use model edits only the parent draft");
        string stagedModel = draft.ModelPath;
        Click(Button(editor,"CatalogueNext"));
        Click(Button(editor,"SaveRoadContent"));
        Click(Button(editor.OwnedWindows.Single(),"ConfirmContentSave"));
        Wait(() => !editor.IsVisible || Button(editor,"SaveRoadContent").IsEffectivelyEnabled,"parent Save did not finish");
        if(editor.IsVisible)throw new IOException("Parent Save failed: "+Text(editor,"CatalogueNotificationMessage"));
        var saved = library.Edit(library.Load(RoadContentKind.Lights).Single(e => e.Id == entry.Id));
        saved.SelectedEra = "old";
        Check(File.Exists(saved.ModelPath) && !File.Exists(stagedModel) && NmfReader.Read(saved.ModelPath).MaterialNames.Contains("glass"),
            "the saved NMF reopens from the catalogue independently of its temporary files");
        string game = Path.GetDirectoryName(runtime)!;
        var red = CheckColour(Map(saved.MaterialPath,"pole",0,game),true);
        var green = CheckColour(Map(saved.MaterialPath,"pole",1,game),false);
        Check(red.Width==2*red.Height && green.Height==4*green.Width, "each model texture retains its own aspect ratio and orientation");
        Check(File.ReadAllBytes(Map(saved.MaterialPath,"pole",2,game)).SequenceEqual(File.ReadAllBytes(input.Dds)),"authored DDS changed");
        CheckColour(Map(saved.MaterialPath,"glass",0,game),false);
        var reopened = new RoadContentEditorDialog(library,saved,runtime);
        _=reopened.ShowDialog<bool>(owner); Pump(); Click(Button(reopened,"CatalogueEraOld"));
        Check(Find<ComboBox>(reopened,"CatalogueSubmaterial").Items.Cast<string>().Contains("glass"),"the saved glass is selectable after reopening");
        Click(Button(reopened,"CancelRoadContent"));
    }

    static void CheckNewAsset(Window owner,string runtime,RoadContentLibrary library,RoadContentEntry original,string glb)
    {
        string folder = Path.GetDirectoryName(original.Folder)!;
        string catalogue = Path.Combine(folder,"lights.json");
        byte[] before = File.ReadAllBytes(catalogue);
        JsonArray Entries() => JsonNode.Parse(File.ReadAllText(catalogue))!["lights"]!.AsArray();
        var existingEntries = Entries().Select(node => node!.DeepClone()).ToArray();
        var originalFolders = Directory.GetDirectories(folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Hash(string path) { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
        var files = originalFolders.SelectMany(dir => Directory.GetFiles(dir,"*",SearchOption.AllDirectories))
            .ToDictionary(path => path, Hash);
        var source = library.Edit(original);
        var photos = new LightPreviewImages(File.ReadAllBytes(source.PreviewPath),File.ReadAllBytes(source.PreviewTopPath));
        void Unpublished() => Check(File.ReadAllBytes(catalogue).SequenceEqual(before) &&
            originalFolders.SetEquals(Directory.GetDirectories(folder)),"an unsaved new entry changed the catalogue or created an asset folder");
        RoadContentEditorDialog OpenWithStagedModel(out RoadContentDraft draft)
        {
            draft = library.NewDraft(RoadContentKind.Lights);
            var parent = new RoadContentEditorDialog(library,draft,runtime) { CaptureLightAppearance=_=>Task.FromResult(photos) };
            _=parent.ShowDialog<bool>(owner); Pump();
            Click(Button(parent,"ChooseContentmodel"));
            var importer = parent.OwnedWindows.OfType<CatalogueModelImportDialog>().Single();
            SelectFile(importer,"ImportModelFile",glb);
            Click(Button(importer,"SaveModelImport"));
            var staged = draft;
            Wait(()=>!importer.IsVisible && File.Exists(staged.ModelPath),"new asset did not receive staged GLB");
            Unpublished();
            return parent;
        }

        var discard = OpenWithStagedModel(out var abandoned);
        string abandonedModel = abandoned.ModelPath, abandonedMtl = abandoned.MaterialPath;
        Click(Button(discard,"CancelRoadContent"));
        var prompt = discard.OwnedWindows.Single();
        Click(prompt.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="Discard changes"));
        Check(!File.Exists(abandonedModel) && !File.Exists(abandonedMtl),"discard retained staged new-entry files");
        Unpublished();

        var create = OpenWithStagedModel(out _);
        foreach (string era in new[] {"Old","Late"})
        {
            Click(Button(create,"CatalogueEra"+era));
            var inherit = Find<CheckBox>(create,"CatalogueUseMid");
            inherit.IsChecked=true; Click(inherit);
        }
        Click(Button(create,"CatalogueNext"));
        Find<TextBox>(create,"ContentName").Text="Embedded GLB import fixture"; Pump();
        Click(Button(create,"SaveRoadContent"));
        Wait(()=>!create.IsVisible || Button(create,"SaveRoadContent").IsEffectivelyEnabled,"new entry Save did not finish");
        if(create.IsVisible)throw new IOException("New entry Save failed: "+Text(create,"CatalogueNotificationMessage"));
        var added = library.Load(RoadContentKind.Lights).Single(e=>e.Name=="Embedded GLB import fixture");
        var addedFolders = Directory.GetDirectories(folder).Except(originalFolders,StringComparer.OrdinalIgnoreCase);
        Check(addedFolders.SequenceEqual([added.Folder]), "new entry needs exactly one new catalogue asset folder");
        var onDisk = Entries();
        Check(onDisk.Count==existingEntries.Length+1 && existingEntries.All(prior=>onDisk.Any(n=>JsonNode.DeepEquals(n,prior))) &&
            files.All(pair=>File.Exists(pair.Key) && Hash(pair.Key)==pair.Value),"creating a new entry changed an existing entry or asset");
        var saved = library.Edit(added);
        string stem = Path.GetFileNameWithoutExtension(glb);
        Check(Path.GetFileName(saved.ModelPath)==stem+".nmf" && Path.GetFileName(saved.MaterialPath)==stem+".mtl" &&
            File.Exists(saved.ModelPath) && File.Exists(saved.MaterialPath),"the new folder lacks the model and material named after the GLB source");
        CheckColour(Map(saved.MaterialPath,"glass",0,Path.GetDirectoryName(runtime)!),true);
        var reopen = new RoadContentEditorDialog(library,saved,runtime);
        _=reopen.ShowDialog<bool>(owner); Pump();
        Check(Text(reopen,"LightModelName")==stem+".nmf" && Find<ComboBox>(reopen,"CatalogueSubmaterial").SelectedItem as string=="glass",
            "reopening the new entry did not restore its model and embedded material");
        Click(Button(reopen,"CancelRoadContent"));
    }

    static string Map(string material,string block,int slot,string game)
    {
        string body = CatalogueMaterialBlocks.Read(File.ReadAllText(material))[block];
        var row = CatalogueMaterialTuning.TextureLine.Matches(body).Single(m => m.Groups["slot"].Value == slot.ToString());
        return CatalogueMaterialTuning.TexturePath(row,material,Path.Combine(game,"media_soviet"));
    }

    static RgbaImage CheckColour(string path,bool red)
    {
        var image = DdsImage.Decode(File.ReadAllBytes(path),path);
        var pixel = image.Pixel(image.Width/2,image.Height/2);
        Check(red ? pixel[0]>225 && pixel[1]<25 : pixel[1]>225 && pixel[0]<25, "wrong texture colour in "+path);
        return image;
    }

    static string DisabledReason(Control control,params string[] words)
    {
        string reason = ToolTip.GetTip(control)?.ToString() ?? "";
        Check(!control.IsEffectivelyEnabled && ToolTip.GetShowOnDisabled(control) &&
            words.All(word => reason.Contains(word,StringComparison.OrdinalIgnoreCase)),
            control.Name+" must offer a disabled tooltip explaining "+string.Join(" and ",words));
        return reason;
    }

    static void SelectFile(CatalogueModelImportDialog window,string action,string path,bool expectError=false)
    {
        bool picked=false;
        window.PickFile=options => {
            Check(options.FileTypeFilter!.SelectMany(f => f.Patterns ?? []).Contains("*"+Path.GetExtension(path)),
                "the file picker did not offer "+Path.GetExtension(path));
            picked=true;return Task.FromResult<string?>(path);
        };
        Click(Button(window,action));
        Wait(() => picked && Button(window,action).IsEffectivelyEnabled,action+" did not finish");
        bool error = Find<Control>(window,"CatalogueNotifications").IsEffectivelyVisible && Text(window,"CatalogueNotificationSeverity")=="Error";
        Check(error==expectError,action+": "+Text(window,"CatalogueNotificationMessage"));
    }

    static T Find<T>(Window window,string name) where T:Control => window.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
    static Button Button(Window window,string name) => Find<Button>(window,name);
    static string Text(Window window,string name) => Find<TextBlock>(window,name).Text ?? "";
    static void Click(Button button)
    {
        Check(button.IsEffectivelyEnabled,"disabled button "+button.Name);
        button.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Pump();
    }
    static void Pump() => Dispatcher.UIThread.RunJobs();
    static void Wait(Func<bool> done,string error)
    {
        for(int i=0;i<1000;i++){Pump();if(done()) return;Thread.Sleep(10);}
        throw new IOException(error);
    }
    static void Check(bool condition,string message) { if(!condition) throw new IOException("Catalogue model import: "+message); }
}
