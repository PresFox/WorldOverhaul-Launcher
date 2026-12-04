using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

// Keep the production definition untouched. The native helper parses a private
// draft with the original definition path as its asset and family context.
internal sealed class RoadNativePreview : Border, IDisposable
{
    private readonly DefinitionDraft draft;
    private readonly bool bridgePreview;
    private bool Footpath=>draft.Family=="footpaths";
    private string SceneName=>bridgePreview?"Bridge":Footpath?"Footpath":"Road";
    private readonly Action<string> log;
    private readonly TextBlock status=new() {Text="Loading road preview…",Margin=new(8,4),TextWrapping=TextWrapping.Wrap,Foreground=Brushes.White};
    private readonly DispatcherTimer refreshTimer=new() {Interval=TimeSpan.FromMilliseconds(300)};
    private readonly CancellationTokenSource lifetime=new();
    private readonly DockPanel content=new();
    private readonly NativeViewerViewport? viewport;
    private NativeViewerClient? ownedClient;
    private readonly string? draftFile;
    private string? activeStagedFile;
    private readonly Func<string,string,CancellationToken,Task>? loadRoad;
    private string era="mid";
    private string? previewOverride,lastRenderedText;
    private long requestedRevision,forcedRevision,renderedForcedRevision=-1;
    private bool updating,loaded,disposed,refreshPending,modalActive,dispatchingEdit,interactionSync;
    private bool interactionDesired=true;
    private bool? interactionSent;
    private Task pending=Task.CompletedTask;
    internal event Action<float>? LaneClicked;
    internal event Action<string>? EraChanged;
    internal event Action<bool>? FirstPersonEditorChanged;
    internal Func<NativeViewerRoadEditTarget,string?>? EditTargetHint;
    internal Func<NativeViewerRoadEditTarget,Task>? EditTarget;
    internal NativeViewerViewport? Viewport=>viewport;
    internal Task<Exception?> Initialization=>viewport?.Initialization??Task.FromResult<Exception?>(null);
    internal bool FirstPersonEditor=>viewport?.CameraMode==NativeViewerCameraMode.FirstPersonEditor;

    internal RoadNativePreview(DefinitionDraft draft,string gameRoot,bool headless,Action<string> log)
    {
        this.draft=draft;this.log=log;bridgePreview=draft.Family=="road_bridges";
        status.Text="Loading "+SceneName.ToLowerInvariant()+" preview…";
        Name=SceneName+"NativePreview";MinHeight=180;Background=Brush.Parse("#303638");ClipToBounds=true;
        DockPanel.SetDock(status,Dock.Top);content.Children.Add(status);Child=content;
        refreshTimer.Tick+=(_,_)=>_ = FlushAsync();
        if(headless) {status.Text="Native C3D "+SceneName.ToLowerInvariant()+" preview";return;}
        string helper=Path.Combine(AppContext.BaseDirectory,"WorldOverhaul.NativeViewer.exe");
        string runtime=Path.Combine(gameRoot,"WorldOverhaul");
        draftFile=Path.Combine(runtime,"cache/gui_injector",SceneName.ToLowerInvariant()+"-preview",Guid.NewGuid().ToString("N"),"draft.ini");
        viewport=new NativeViewerViewport {
            Name=SceneName+"C3DViewport",ViewerExecutable=helper,GameRoot=gameRoot,ContentRoot=runtime,
            CameraMode=NativeViewerCameraMode.CenterOrbit,CameraStart=bridgePreview?null:NativeViewerCameraStart.Top,
            TimeOfDay=12,Interactive=true,LightControl=true,SeasonControl=true,ResetViewControl=true,PreviewFog=true,RoadJunctions=!bridgePreview&&!Footpath,FirstPersonEditorControl=true,FirstPersonEditorAvailable=!bridgePreview,
            Terrain=bridgePreview?NativeViewerTerrainPreset.Bridge:NativeViewerTerrainPreset.Flat,
            Season=NativeViewerSeason.Spring,RoadEra="mid",BridgeEra="mid",BridgeLength=250,BridgeHeight=10
        };
        viewport.Ready+=client=> {
            ownedClient=client;
            client.Diagnostic+=message=>log(SceneName+" preview: "+message);
            if(!disposed)_ = FlushAsync();
        };
        viewport.InitializationFailed+=ShowError;
        viewport.Failed+=ShowError;
        viewport.Clicked+=click=> {
            if(FirstPersonEditor) {
                if(click.Button=="left"&&click.EditTarget is {} target&&CanEditScene(click.SceneRevision))_ = EditSceneAsync(target,click.SceneRevision);
                return;
            }
            if(IsEditableLaneHit(click)&&click.WorldPosition is {} hit)LaneClicked?.Invoke(hit.X);
        };
        viewport.Hovered+=hover=>viewport.SetEditHoverText(hover.EditTarget is {} target&&CanEditScene(hover.SceneRevision)?EditTargetHint?.Invoke(target):null);
        viewport.CameraModeChanged+=mode=> {
            viewport.SetEditHoverText(null);UpdateInteraction();
            FirstPersonEditorChanged?.Invoke(mode==NativeViewerCameraMode.FirstPersonEditor);
        };
        viewport.EraChanged+=selected=> {
            era=selected.ToString().ToLowerInvariant();EraChanged?.Invoke(era);
        };
        content.Children.Add(viewport);
    }

    // The injected transport exercises this same debounce/drain path without
    // loading a native renderer in focused headless tests.
    internal RoadNativePreview(DefinitionDraft draft,Func<string,string,CancellationToken,Task> loadRoad,Action<string> log)
        :this(draft,"",true,log) {this.loadRoad=loadRoad;}

    private string PreviewText=>draft.PreviewText(previewOverride);

    private bool CanEditScene(long sceneRevision)=>FirstPersonEditor&&!disposed&&loaded&&!updating&&!refreshPending&&!modalActive&&!dispatchingEdit&&
        previewOverride==null&&lastRenderedText==PreviewText&&renderedForcedRevision==forcedRevision&&
        sceneRevision>0&&sceneRevision==viewport?.Client?.RoadSceneRevision;

    private async Task EditSceneAsync(NativeViewerRoadEditTarget target,long sceneRevision)
    {
        if(!CanEditScene(sceneRevision)||EditTarget==null||EditTargetHint?.Invoke(target)==null)return;
        dispatchingEdit=true;viewport?.SetEditHoverText(null);UpdateInteraction();
        try {await EditTarget(target);await FlushAsync();}
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested) { }
        catch(Exception error) {ShowError(error);}
        finally {dispatchingEdit=false;UpdateInteraction();}
    }

    internal void SetModalActive(bool active)
    {
        modalActive=active;viewport?.SetEditHoverText(null);UpdateInteraction();
        if(!active&&!disposed)_ = FlushAsync();
    }

    internal async Task ExitFirstPersonEditorAsync()
    {
        if(disposed||viewport==null||!FirstPersonEditor)return;
        viewport.SetEditHoverText(null);
        try {await viewport.SetCameraModeAsync(NativeViewerCameraMode.CenterOrbit,lifetime.Token);}
        catch(OperationCanceledException) when(lifetime.IsCancellationRequested) { }
        catch(Exception error) {ShowError(error);}
    }

    private void UpdateInteraction()
    {
        // A queued or failed draft must not strand the ordinary camera controls.
        // Picking still requires the accepted scene revision in CanEditScene.
        interactionDesired=!modalActive&&!dispatchingEdit&&!updating;
        if(viewport!=null)viewport.FirstPersonEditorAvailable=!bridgePreview||
            (loaded&&!draft.IsEmptyNewLayout&&!refreshPending&&previewOverride==null);
        if(!interactionDesired)viewport?.SetEditHoverText(null);
        if(!disposed&&viewport?.Client!=null&&!interactionSync)_ = SyncInteractionAsync();
    }

    private async Task SyncInteractionAsync()
    {
        interactionSync=true;
        try {
            while(!disposed&&viewport!=null&&interactionSent!=interactionDesired) {
                bool enabled=interactionDesired;
                await viewport.SetInteractionEnabledAsync(enabled,lifetime.Token);
                interactionSent=enabled;
            }
        }catch(OperationCanceledException) when(lifetime.IsCancellationRequested) { }
        catch(Exception error) {ShowError(error);}
        finally {interactionSync=false;}
    }

    // The reference roads and their junction surfaces are context, not lanes in
    // the edited definition. Their transverse coordinates must not select a lane.
    internal static bool IsEditableLaneHit(NativeViewerClick click)
    {
        if(click.Button!="left"||click.WorldPosition is null||click.ObjectId is not {} id)return false;
        if(click.HitKind=="model")return id.StartsWith("road_traffic_lane_",StringComparison.Ordinal);
        return click.HitKind=="road" && (id.StartsWith("road_layer_",StringComparison.Ordinal)||id.StartsWith("bridge_layer_",StringComparison.Ordinal)||
            id.StartsWith("road_paint_",StringComparison.Ordinal)||
            id.StartsWith("road_direction_",StringComparison.Ordinal)||id.StartsWith("road_crossing_",StringComparison.Ordinal)||
            id.StartsWith("road_divider_passage_",StringComparison.Ordinal));
    }

    internal void PreviewOverride(string? text)
    {
        previewOverride=text;
        // A nested catalogue save can change assets while leaving the reference
        // text unchanged, so an explicit picker request also invalidates that cache.
        Refresh(force:true);
    }

    internal void Refresh(bool force=false)
    {
        if(disposed||(viewport==null&&loadRoad==null))return;
        requestedRevision++;
        if(force)forcedRevision++;
        refreshPending=true;UpdateInteraction();
        refreshTimer.Stop();refreshTimer.Start();
    }

    internal Task FlushAsync()
    {
        refreshTimer.Stop();
        // There is only one native load in flight, including during cancellation
        // restoration. Do not cancel the IPC operation halfway through its reply.
        if(!disposed&&!updating)pending=UpdateAsync();
        return pending;
    }

    internal async Task<byte[]> CaptureFootpathIconAsync()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(!Footpath||viewport==null)throw new InvalidOperationException("Open the footpath in the native viewer to generate its icon.");
        var token=lifetime.Token;
        if(await Initialization.WaitAsync(token) is {} failure)
            throw new IOException("The footpath viewer could not initialize.",failure);

        // A surface can have been applied while its temporary picker preview is
        // still rendering. Wait for the committed draft before taking the photo.
        await FlushAsync();
        token.ThrowIfCancellationRequested();
        var client=viewport.Client;
        if(client==null||!loaded||refreshPending||viewport.IsLoadingEra||previewOverride!=null||lastRenderedText!=PreviewText)
            throw new IOException("Wait until the viewer shows the edited footpath, then generate its icon.");

        long revision=client.RoadSceneRevision;
        string capturedText=PreviewText;
        string capturedEra=era;
        long capturedAssets=forcedRevision;
        byte[] frame=await client.CaptureFootpathIconAsync(revision,token);
        token.ThrowIfCancellationRequested();
        if(client.RoadSceneRevision!=revision||viewport.IsLoadingEra||previewOverride!=null||PreviewText!=capturedText||era!=capturedEra||forcedRevision!=capturedAssets)
            throw new IOException("The footpath changed during capture. Generate its icon again.");
        return DefinitionIcon.FromFootpathFrame(frame,capturedText,viewport.ContentRoot!);
    }

    internal async void ViewEra(string value)
    {
        if(disposed||value==era)return;
        era=value;
        if(!loaded||viewport==null||updating)return;
        try {await SetEraAsync(value);}
        catch(OperationCanceledException) { }
        catch(Exception error) {ShowError(error);}
    }

    private Task SetEraAsync(string value)=>bridgePreview
        ?viewport!.SetBridgeEraAsync(value,lifetime.Token):viewport!.SetRoadEraAsync(value,lifetime.Token);

    private async Task UpdateAsync()
    {
        if(draft.IsEmptyNewLayout){status.Text="Add a lane to preview your "+SceneName.ToLowerInvariant()+".";status.IsVisible=true;return;}
        if(disposed||updating||(loadRoad==null&&(ownedClient==null||viewport?.Client==null||draftFile==null)))return;
        updating=true;UpdateInteraction();
        try {
            while(!disposed) {
                string text=PreviewText,loadingEra=era;
                string? stagedFile=null;
                long revision=requestedRevision,force=forcedRevision;
                if(text==lastRenderedText&&force==renderedForcedRevision)break;
                try {
                    if(loadRoad!=null)await loadRoad(text,loadingEra,lifetime.Token);
                    else {
                        if(bridgePreview||Footpath)stagedFile=StagePreview(text);
                        else Configuration.SaveAtomic(draftFile!,text);
                        if(bridgePreview)
                            await viewport!.Client!.LoadBridgeAsync(stagedFile!,loadingEra,250,10,lifetime.Token,
                                sourceDefinition:draft.Source.Path,preserveView:loaded);
                        else
                            await viewport!.Client!.LoadRoadAsync(stagedFile??draftFile!,loadingEra,250,lifetime.Token,
                                sourceDefinition:(draft.LibrarySource??draft.Source).Path,preserveView:true,junctionScene:!Footpath);
                        if(stagedFile!=null) {
                            string? previous=activeStagedFile;activeStagedFile=stagedFile;
                            DiscardStagedPreview(previous);
                        }
                    }
                    if(disposed)return;
                    // Even an obsolete successful call changed the native scene.
                    // Recording it ensures Cancel reloads the draft instead of
                    // mistaking the previously displayed draft for the current one.
                    lastRenderedText=text;renderedForcedRevision=force;
                    if(force!=forcedRevision||text!=PreviewText)continue;
                    loaded=true;
                    if(viewport!=null) {
                        if(bridgePreview) {
                            viewport.Bridge=activeStagedFile;viewport.BridgeSourceDefinition=draft.Source.Path;
                            viewport.BridgeEra=loadingEra;
                        }else {
                            viewport.Road=activeStagedFile??draftFile;viewport.RoadSourceDefinition=(draft.LibrarySource??draft.Source).Path;
                            viewport.RoadEra=loadingEra;
                        }
                        viewport.EraControl=true;
                        // Era changes share the viewer's existing serialized era
                        // commands. Time, season and camera are retained by loadRoad.
                        string syncedEra;
                        do {
                            syncedEra=era;
                            await SetEraAsync(syncedEra);
                        } while(!disposed&&force==forcedRevision&&text==PreviewText&&syncedEra!=era);
                    }
                    if(disposed)return;
                    if(force!=forcedRevision||text!=PreviewText)continue;
                    status.Text="";status.IsVisible=false;
                }
                catch(OperationCanceledException) when(lifetime.IsCancellationRequested) {return;}
                catch(Exception error) {
                    DiscardStagedPreview(stagedFile);
                    // A failed selection must not overwrite the restored preview's
                    // status, and retrying the same selection must remain possible.
                    lastRenderedText=null;
                    if(revision==requestedRevision&&text==PreviewText) {ShowError(error);break;}
                }
                // A newer request bypasses another debounce wait after a slow
                // native load; the last requested selection always settles last.
            }
        }
        finally {
            updating=false;
            refreshPending=lastRenderedText!=PreviewText||renderedForcedRevision!=forcedRevision;
            UpdateInteraction();
        }
    }

    private void ShowError(Exception error)
    {
        if(disposed)return;
        status.Text=(loaded?"Preview unchanged: ":SceneName+" preview unavailable: ")+error.Message;
        status.IsVisible=true;log(SceneName+" preview: "+error);
    }

    private string StagePreview(string text)
    {
        string folder=Path.Combine(Path.GetDirectoryName(draftFile!)!,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        // A new bridge's library assets live outside its logical definition
        // directory. Stage them before applying draft replacements.
        if(draft.LibrarySource!=null)foreach(string file in Directory.EnumerateFiles(draft.AssetFolder)
            .Where(file=>Path.GetExtension(file).ToLowerInvariant() is ".nmf" or ".mtl" or ".dds" or ".png" or ".nmfdebug"))
            File.Copy(Configuration.Within(draft.AssetFolder,Path.GetFileName(file)),Configuration.Within(folder,Path.GetFileName(file)));
        var assets=new Dictionary<string,byte[]>(draft.LayoutAssets,StringComparer.OrdinalIgnoreCase);
        if(Footpath&&(draft.GeneratedLayoutIcon??draft.BareIcon) is {} icon&&draft.Get("ICON") is {} iconName)
            assets[iconName]=icon;
        foreach(var model in draft.BridgeModels) {
            string name=draft.Get(model.Key)??throw new IOException("Missing bridge model filename: "+model.Key);
            if(assets.TryGetValue(name,out var previous)&&!previous.SequenceEqual(model.Value))
                throw new IOException("Conflicting bridge preview assets named "+name);
            assets[name]=model.Value;
        }
        // Each load owns immutable replacements, so era reloads and an older
        // accepted scene cannot read partially rewritten models or materials.
        foreach(var asset in assets) {
            string destination=Configuration.Within(folder,asset.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.WriteAllBytes(destination,asset.Value);
        }
        string candidate=Path.Combine(folder,"draft.ini");Configuration.SaveAtomic(candidate,text);return candidate;
    }

    private void DiscardStagedPreview(string? file)
    {
        if(file==null||file==activeStagedFile)return;
        try {
            string root=Path.GetDirectoryName(draftFile!)!;
            string folder=Configuration.Within(root,Path.GetRelativePath(root,Path.GetDirectoryName(file)!));
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException) {log(SceneName+" preview cleanup: "+error.Message);}
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;refreshTimer.Stop();viewport?.SetEditHoverText(null);lifetime.Cancel();
        var client=ownedClient??viewport?.Client;
        if(viewport!=null)content.Children.Remove(viewport);
        _=CleanupAsync(client);
    }

    private async Task CleanupAsync(NativeViewerClient? client)
    {
        try {
            await pending;
            if(client!=null)await client.DisposeAsync();
            if(draftFile!=null) {
                File.Delete(draftFile);
                string folder=Path.GetDirectoryName(draftFile)!;
                if(Directory.Exists(folder))Directory.Delete(folder,true);
            }
        }
        catch(Exception error) {log(SceneName+" preview cleanup: "+error.Message);}
        finally {lifetime.Dispose();}
    }
}
