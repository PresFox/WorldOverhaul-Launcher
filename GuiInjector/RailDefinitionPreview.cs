using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

// Drafts use the same source-definition resolution as RoadNativePreview. Each
// accepted load owns immutable files until the helper has released the scene.
internal sealed class RailDefinitionPreview : Border, IDisposable
{
    readonly DefinitionDraft draft;
    readonly Action<string> log;
    readonly string scratch;
    readonly DockPanel content=new();
    readonly TextBlock status=new() {Text="Loading rail preview…",Margin=new(8),TextWrapping=TextWrapping.Wrap};
    readonly DispatcherTimer debounce=new() {Interval=TimeSpan.FromMilliseconds(200)};
    readonly NativeViewerViewport? viewport;
    NativeViewerClient? client;
    Task pending=Task.CompletedTask;
    string era="default",key="";
    string? activeStagedFile;
    long revision,rendered=-1,sceneRevision;
    bool busy,disposed,loaded;
    internal event Action<string>? EraSelected;
    bool Bridge=>draft.Family=="rail_bridges";
    bool Guideway=>RailDefinitionKind.IsElevatedGuideway(draft.Family,draft.Get("RAIL_CLASS"));
    bool RiverCrossing=>Bridge&&!Guideway;
    NativeViewerTerrainPreset PreviewTerrain=>RiverCrossing?NativeViewerTerrainPreset.Bridge:NativeViewerTerrainPreset.ElectricityLine;

    internal RailDefinitionPreview(DefinitionDraft draft,string gameRoot,bool headless,Action<string> log)
    {
        this.draft=draft;this.log=log;
        scratch=Path.Combine(gameRoot,"WorldOverhaul","cache","rail",Guid.NewGuid().ToString("N")[..12]);
        Background=Brush.Parse("#303638");ClipToBounds=true;
        DockPanel.SetDock(status,Dock.Top);content.Children.Add(status);Child=content;
        debounce.Tick+=(_,_)=>{debounce.Stop();StartPending();};
        if(headless||Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime) {
            status.Text="Native rail definition preview";return;
        }
        viewport=new NativeViewerViewport {
            Name="RailDefinitionNativePreview",ViewerExecutable=Path.Combine(AppContext.BaseDirectory,"WorldOverhaul.NativeViewer.exe"),
            GameRoot=gameRoot,ContentRoot=Path.Combine(gameRoot,"WorldOverhaul"),
            CameraMode=NativeViewerCameraMode.CenterOrbit,Interactive=true,
            LightControl=true,EraControl=true,ResetViewControl=true,Season=NativeViewerSeason.Spring,
            Terrain=PreviewTerrain
        };
        viewport.EraChanged+=value=>EraSelected?.Invoke(value.ToString().ToLowerInvariant());
        viewport.Ready+=ready=>{
            if(disposed){_ = ready.DisposeAsync();return;}
            client=ready;rendered=-1;sceneRevision=0;loaded=false;StartPending();
        };
        viewport.InitializationFailed+=ShowError;viewport.Failed+=ShowError;
        content.Children.Add(viewport);
    }

    internal void SetViewportVisible(bool visible)
    {
        // The viewport owns native overlay windows as well as the embedded scene.
        if(viewport!=null)viewport.IsVisible=visible;
    }

    internal void Refresh(string selectedEra,bool force=false)
    {
        if(disposed)return;
        // Identity, icon and costs do not affect the native specimen.
        string nextKey=selectedEra+"\n"+string.Join("\n",InfrastructureDefinitions.Directives(draft.Text)
            .Where(d=>d.Key is not ("$NAME" or "$NAME_STR" or "$ICON" or "$BUILD_COST_MODIFY")&&!d.Key.StartsWith("$COST",StringComparison.Ordinal))
            .Select(d=>d.Key+" "+d.Value));
        era=selectedEra;
        if(viewport!=null && Enum.TryParse<NativeViewerEra>(era,true,out var selected) && viewport.SelectedEra!=selected)
            viewport.SetDisplayedEra(selected);
        if(!force&&key==nextKey)return;
        key=nextKey;++revision;debounce.Stop();debounce.Start();
    }

    void StartPending()
    {
        if(!disposed&&!busy&&client!=null&&viewport?.Client==client)pending=FlushAsync(client);
    }

    async Task FlushAsync(NativeViewerClient connection)
    {
        busy=true;
        try {
            while(!disposed&&client==connection&&viewport?.Client==connection&&rendered!=revision) {
                long current=revision;
                string selectedEra=era;
                string? staged=null;
                try {
                    staged=Stage(draft.PreviewText());
                    if(!loaded) {
                        await connection.SetTerrainPresetAsync(PreviewTerrain);
                        await connection.SetWaterAsync(RiverCrossing);
                        if(disposed||client!=connection||viewport?.Client!=connection)return;
                        if(current!=revision)continue;
                    }
                    var reply=Bridge
                        ?await connection.LoadBridgeAsync(staged,selectedEra,length:200,height:10,sourceDefinition:draft.Source.Path,preserveView:loaded)
                        :await connection.LoadRailAsync(staged,selectedEra,length:string.Equals(draft.Get("FORM"),"TUNNEL",StringComparison.OrdinalIgnoreCase)?64:200,
                            sourceDefinition:(draft.LibrarySource??draft.Source).Path,preserveView:loaded);
                    if(disposed||client!=connection||viewport?.Client!=connection)return;
                    sceneRevision=reply.GetProperty("roadSceneRevision").GetInt64();
                    if(sceneRevision<=0)throw new IOException("The native rail preview has no current scene revision.");
                    string? previous=activeStagedFile;
                    activeStagedFile=staged;staged=null;
                    DiscardStage(previous);
                    loaded=true;rendered=current;
                    if(current==revision)status.IsVisible=false;
                } catch(Exception error) {
                    if(disposed||client!=connection)return;
                    if(current!=revision)continue;
                    ShowError(error);break;
                } finally { if(!disposed)DiscardStage(staged); }
            }
        } finally {
            busy=false;
            if(!disposed&&client!=connection)Dispatcher.UIThread.Post(StartPending);
        }
    }

    string Stage(string text)
    {
        string folder=Directory.CreateDirectory(Path.Combine(scratch,Guid.NewGuid().ToString("N")[..12])).FullName;
        string path=Path.Combine(folder,"draft.ini");
        try {
        // Copy original dependencies too: a staged material must find its original
        // textures beside it, including subdirectories and library-copy drafts.
        if(Directory.Exists(draft.AssetFolder))foreach(string file in Directory.EnumerateFiles(draft.AssetFolder,"*",SearchOption.AllDirectories)
            .Where(file=>Path.GetExtension(file).ToLowerInvariant() is ".nmf" or ".mtl" or ".dds" or ".png" or ".nmfdebug" or ".tga" or ".bmp" or ".jpg" or ".jpeg")) {
            string relative=Path.GetRelativePath(draft.AssetFolder,file);
            string source=Configuration.Within(draft.AssetFolder,relative),target=Configuration.Within(folder,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(source,target);
        }
        var assets=new Dictionary<string,byte[]>(draft.ImportedAssets,StringComparer.OrdinalIgnoreCase);
        foreach(var asset in draft.LayoutAssets)assets[asset.Key]=asset.Value;
        foreach(var model in draft.BridgeModels) {
            string name=draft.Get(model.Key)??throw new IOException("Missing rail bridge model filename: "+model.Key);
            if(assets.TryGetValue(name,out var previous)&&!previous.SequenceEqual(model.Value))
                throw new IOException("Conflicting preview assets named "+name);
            assets[name]=model.Value;
        }
        foreach(var asset in assets) {
            string target=Configuration.Within(folder,asset.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.WriteAllBytes(target,asset.Value);
        }
        Configuration.SaveAtomic(path,text);return path;
        } catch {DiscardStage(path);throw;}
    }

    void DiscardStage(string? file)
    {
        if(file==null||file==activeStagedFile)return;
        try {
            string folder=Configuration.Within(scratch,Path.GetRelativePath(scratch,Path.GetDirectoryName(file)!));
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        } catch(Exception error) when(error is IOException or UnauthorizedAccessException) {log("Rail preview cleanup: "+error.Message);}
    }

    internal async Task<byte[]> CaptureModelPreviewAsync()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(viewport==null)throw new InvalidOperationException("Open the rail definition in the native viewer to generate its icon.");
        if(await viewport.Initialization is {} failure)throw new IOException("The rail viewer could not initialize.",failure);
        Refresh(era);debounce.Stop();StartPending();await pending;
        var connection=client;
        long captured=revision,capturedScene=sceneRevision;
        if(disposed||connection==null||viewport.Client!=connection||!loaded||rendered!=captured||capturedScene<=0)
            throw new IOException("Wait until the viewer shows the edited railway, then generate its icon.");
        byte[] image=await connection.CaptureRailDefinitionPreviewAsync(capturedScene);
        if(disposed||revision!=captured||client!=connection||viewport.Client!=connection||connection.RoadSceneRevision!=capturedScene)
            throw new IOException("The railway changed during capture. Generate its icon again.");
        return image;
    }

    void ShowError(Exception error)
    {
        if(disposed)return;
        status.Text="Rail preview unavailable: "+error.Message;status.IsVisible=true;log(status.Text);
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;debounce.Stop();content.Children.Clear();_ = ReleaseAsync();
    }
    async Task ReleaseAsync()
    {
        try {
            await pending;
            if(client!=null)await client.DisposeAsync();
            // Validate the cleanup target against this preview's private root.
            string folder=Configuration.Within(Path.GetDirectoryName(scratch)!,Path.GetFileName(scratch));
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        } catch(Exception error) {log("Rail preview cleanup: "+error.Message);}
    }
}
