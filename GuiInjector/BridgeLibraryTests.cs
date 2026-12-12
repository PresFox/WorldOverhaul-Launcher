using System.Buffers.Binary;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static partial class DefinitionSaveTests
{
    private static byte[] BridgeMesh(double width)
    {
        byte[] bytes=new byte[88+256+112];"fromObj\0"u8.CopyTo(bytes);
        void U(int at,uint n)=>BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at,4),n);
        void F(int at,double n)=>BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(at,4),(float)n);
        U(8,1);U(12,1);U(16,(uint)bytes.Length);U(88,(uint)(bytes.Length-88));U(88+0xE8,2);U(88+0xF8,0x4013A);
        F(344,-width/2);F(348,0);F(352,-5);F(356,width/2);F(360,2);F(364,5);
        F(368,1);F(380,1);return bytes;
    }
    private static void TestBridgeLibrary(string root,string runtime,string output)
    {
        var catalogue=new RoadCatalogue(runtime);
        foreach(var type in catalogue.Bridges) {
            var real=BridgeCreation.New(root,catalogue,type,"Original library "+type.Name);
            Check(!Directory.Exists(Path.GetDirectoryName(real.Source.Path)),"Original library draft wrote before Save");
            real.Save();
            foreach(var model in type.Models)Check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(real.Source.Path)!,real.Get(model.Key)!)).SequenceEqual(File.ReadAllBytes(model.Value)),"Default creation altered original library model");
        }
        Console.WriteLine("PASS original library assets: all nine default bridges created through launcher parser Save, without model transformation.");
        // The installed NMF-format issue was explicitly deferred. Give this
        // isolated fixture supported deck/pillar meshes; keep real side assets,
        // INIs, materials, textures and launcher parser validation.
        foreach(var type in catalogue.Bridges)foreach(var key in new[]{"PRIMARY_MODEL","SECONDARY_MODEL","PILLAR_MODEL"})
            File.WriteAllBytes(type.Models[key],BridgeMesh(key=="PILLAR_MODEL"?3:type.Width));
        var libraryBefore=Hashes(Path.Combine(runtime,"vfx/infrastructure/surfaces/bridges"));
        foreach(var type in catalogue.Bridges) {
            var draft=BridgeCreation.New(root,catalogue,type,"Library "+type.Name);
            Check(draft.IsNew&&draft.Dirty&&!Directory.Exists(Path.GetDirectoryName(draft.Source.Path)),"New bridge created files before Save");
            Check(draft.Get("MAINTYPE")==null&&draft.Get("SUBTYPE")==null,"New bridge retained native identity");
            bool merge=type.Id is "road_bridge_prefab" or "road_bridge_concrete";
            Check((draft.Get("ALLOW_MERGE")!=null)==merge,"Wrong merge capability for type");
            if(merge)Check(draft.Get("PRIMARY_MODEL_SIDE")==Path.GetFileName(type.Models["PRIMARY_MODEL_SIDE"])&&draft.Get("PRIMARY_MODEL_SIDE_MODEL")==null,"Incorrect side model tokens");
            string path=draft.Save();Check(File.Exists(path),"Library bridge not published");
            var savedCosts=InfrastructureDefinitions.Directives(File.ReadAllText(path)).Where(d=>d.Key=="$COST_RESOURCE").ToArray();
            var structuralCosts=InfrastructureDefinitions.Directives(draft.LibrarySource!.Original).Where(d=>d.Key=="$COST_RESOURCE").ToArray();
            Check(savedCosts.Length>=structuralCosts.Length&&savedCosts.Take(structuralCosts.Length).Zip(structuralCosts).All(p=>{
                var a=p.First.Value.Split(' ',StringSplitOptions.RemoveEmptyEntries);var b=p.Second.Value.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                return a[0]==b[0]&&Math.Abs(RoadText.Numeric(a[1])-RoadText.Numeric(b[1]))<.000001;
            }),"Library structural recipe changed");
            if(merge)foreach(string key in new[]{"PRIMARY_MODEL_SIDE","SECONDARY_MODEL_SIDE"})Check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path)!,draft.Get(key)!)).SequenceEqual(File.ReadAllBytes(type.Models[key])),"Side model was altered during creation");
            Console.WriteLine("PASS direct library creation: "+type.Name+", detached draft, parser Save, native IDs removed and library recipe preserved.");
        }
        var concrete=catalogue.Bridges.Single(t=>t.Id=="road_bridge_concrete");
        var resized=BridgeCreation.New(root,catalogue,concrete,"Resized sides");var layout=resized.Layout!;double originalWidth=layout.BridgeWidth;
        string originalOffsets=resized.Get("SIDE_OFFSETS")!;
        layout.BridgeWidth=originalWidth*1.4;layout.Apply();layout.BridgeWidth=originalWidth*1.2;layout.Apply();
        Check(resized.Get("SIDE_OFFSETS")==BridgeStructure.ScaleOffsets(originalOffsets,1.2),"Offsets accumulated scaling");
        Check(Math.Abs(NmfDimensions.Parse(resized.LayoutAssets[resized.Get("PILLAR_MODEL")!]).Width-3.6)<.0001,"Pillar did not use the deck factor");
        foreach(string key in new[]{"PRIMARY_MODEL_SIDE","SECONDARY_MODEL_SIDE"})Check(!resized.LayoutAssets.ContainsKey(resized.Get(key)!),"Unchanged side model was scaled");
        resized.Save();string resizedPath=resized.Source.Path,folder=Path.GetDirectoryName(resizedPath)!;
        DefinitionDraft Open()=>new(root,"road_bridges",InfrastructureDefinitions.Parse(resizedPath,File.ReadAllText(resizedPath),"road_bridges")!);
        // Existing bridges use their own assets, including custom names/offsets.
        File.WriteAllBytes(Path.Combine(folder,"custom_deck.nmf"),BridgeMesh(originalWidth*1.2));
        File.WriteAllText(resizedPath,BridgeStructure.WithOffsets(InfrastructureEdit.Set(File.ReadAllText(resizedPath),"PRIMARY_MODEL","custom_deck.nmf"),"-4.1 4.4"));
        var existing=Open();existing.Layout=new RoadLayoutDraft(existing,catalogue);existing.Layout.BridgeWidth*=1.25;existing.Layout.Apply();existing.Save();
        Check(Open().Get("PRIMARY_MODEL")=="custom_deck.nmf"&&Open().Get("SIDE_OFFSETS")=="-5.125 5.5","Existing bridge assets/offsets replaced by library");
        var change=Open();change.Layout=new RoadLayoutDraft(change,catalogue);change.Layout.SelectBridge(catalogue.Bridges.Single(t=>t.Id=="road_bridge_wood"));change.Layout.Apply();change.Save();
        Check(BridgeStructure.SideTokens.All(k=>Open().Get(k)==null),"Type switch left stale side tokens");
        Check(!File.Exists(Path.Combine(folder,Path.GetFileName(concrete.Models["PRIMARY_MODEL_SIDE"]))),"Type switch retained obsolete side model");
        var invalid=BridgeCreation.New(root,catalogue,concrete,"Rejected bridge");invalid.Set("BRIDGE_MINIMUM_RADIUS","0");bool rejected=false;
        try{invalid.Save();}catch(IOException){rejected=true;}Check(rejected&&!Directory.Exists(Path.GetDirectoryName(invalid.Source.Path)),"Failed Save published new bridge");
        Check(Equal(libraryBefore,Hashes(Path.Combine(runtime,"vfx/infrastructure/surfaces/bridges"))),"Bridge saves changed library");
        Console.WriteLine("PASS side geometry: signed offsets, repeated width edits, unchanged side meshes, common deck/pillar scale, custom asset retention and type-switch cleanup.");
        TestMatchingBridges(root,runtime,output);
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        InjectorConfiguration.LoadOrCreate(runtime).SaveUiMode(LauncherMode.ContentCreator);
        var window=new MainWindow(Directory.GetParent(runtime)!.FullName);window.Show();window.Navigate("infra_road_bridges");Dispatcher.UIThread.RunJobs();
        void Click(Control owner,string label){owner.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
        T Find<T>(Control owner,string name) where T:Control=>owner.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
        int count=InfrastructureDefinitions.Read(root,"road_bridges").Count;
        try {
            Click(window,"Create new");var dialog=window.OwnedWindows.OfType<NewBridgeDialog>().Single();
            Check(!Find<Button>(dialog,"OpenNewBridgeEditor").IsEnabled,"Create modal accepted no type/name");Click(dialog,"Cancel");
            Check(InfrastructureDefinitions.Read(root,"road_bridges").Count==count,"Cancelled modal created a definition");
            void OpenEditor(string name) {
                Click(window,"Create new");dialog=window.OwnedWindows.OfType<NewBridgeDialog>().Single();
                Find<ComboBox>(dialog,"NewBridgeType").SelectedIndex=catalogue.Bridges.IndexOf(concrete);Dispatcher.UIThread.RunJobs();
                Find<TextBox>(dialog,"NewBridgeName").Text="Bad\"name";Dispatcher.UIThread.RunJobs();Check(!Find<Button>(dialog,"OpenNewBridgeEditor").IsEnabled,"Invalid bridge name accepted");
                Find<TextBox>(dialog,"NewBridgeName").Text=name;Dispatcher.UIThread.RunJobs();
                using(var capture=new RenderTargetBitmap(new PixelSize(560,290),new Vector(96,96))){capture.Render(dialog);capture.Save(Path.Combine(output,"new-bridge-dialog.png"));}
                Click(dialog,"Open editor");Check(Find<TextBox>(window,"DefinitionName").Text==name,"New bridge did not open editor");
                Check(InfrastructureDefinitions.Read(root,"road_bridges").Count==count,"Opening editor created files");
            }
            OpenEditor("Cancelled bridge");Click(window,"Cancel");Click(window.OwnedWindows.Single(),"Discard changes");
            Check(InfrastructureDefinitions.Read(root,"road_bridges").Count==count,"Discard created a bridge");
            OpenEditor("UI library bridge");Click(window,"Save");
            var deadline=DateTime.UtcNow.AddSeconds(35);
            while(InfrastructureDefinitions.Read(root,"road_bridges").Count==count&&DateTime.UtcNow<deadline){Thread.Sleep(10);Dispatcher.UIThread.RunJobs();}
            Dispatcher.UIThread.RunJobs();var created=InfrastructureDefinitions.Read(root,"road_bridges").Single(d=>d.Name=="UI library bridge");
            Check(RoadText.Get(created.Original,"ALLOW_MERGE")!=null&&InfrastructureDefinitions.Read(root,"road_bridges").Count==count+1,"UI Save failed");
            Console.WriteLine("PASS new bridge modal/editor: required name/type, invalid name, Cancel/Discard no files, library draft and parser-validated Save.");
        }finally{window.Close();}
    }
}
