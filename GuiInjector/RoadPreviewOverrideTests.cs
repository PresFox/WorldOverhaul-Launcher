using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

// Runs after the caller initializes Avalonia Headless. The controlled transport
// drives RoadNativePreview's production drain loop, rather than a second model
// of its ordering rules. It never starts the viewer or touches installed files.
internal static class RoadPreviewOverrideTests
{
    internal static void Run()
    {
        LatestSelectionAndCancel();
        ForceReloadAndDebounce();
        FailureAndRetry();
        Disposal();
        MainRoadPicking();
        Console.WriteLine("PASS: temporary road preview overrides, serialized latest-selection convergence, Cancel restoration, forced asset reloads, stale errors, retry and disposal.");
    }

    private static DefinitionDraft Draft()=>new(Path.GetTempPath(),"roads",
        new(Path.Combine(Path.GetTempPath(),"road-preview-ordering.ini"),"Test","","",false,"original"));

    private static void MainRoadPicking()
    {
        NativeViewerClick Hit(string kind,string? id)=>new("left",10,10,kind,id,new(0,0,0));
        foreach(string id in new[]{"road_layer_0","road_paint_1","road_direction_lane_2","road_crossing_0","road_divider_passage_0_lane_1"})
            Check(RoadNativePreview.IsEditableLaneHit(Hit("road",id)),"Main road surface cannot select its lane: "+id);
        Check(RoadNativePreview.IsEditableLaneHit(Hit("model","road_traffic_lane_1_car_0")),"Main road traffic cannot select its lane.");
        foreach(string id in new[]{"road_side_t_layer_0","road_side_cross_left_layer_0","road_side_cross_right_layer_0","road_junction_t_paint_0","road_junction_cross_surface_0"})
            Check(!RoadNativePreview.IsEditableLaneHit(Hit("road",id)),"Reference road incorrectly selects a main lane: "+id);
        foreach(var hit in new[]{Hit("terrain","terrain"),Hit("road",null),Hit("model","road_object_0"),
            Hit("road","road_layer_0") with {Button="right"},Hit("road","road_layer_0") with {WorldPosition=null}})
            Check(!RoadNativePreview.IsEditableLaneHit(hit),"Unrelated or incomplete hit selects a lane.");
    }

    private static void LatestSelectionAndCancel()
    {
        var draft=Draft();var transport=new Transport();var errors=new List<string>();
        using var preview=new RoadNativePreview(draft,transport.Load,errors.Add);
        Task initial=preview.FlushAsync();
        Check(transport.Calls.Count==1,"Initial preview was not requested.");
        transport.Calls[0].Complete();Finish(initial);

        preview.PreviewOverride("light A");Task pending=preview.FlushAsync();
        preview.PreviewOverride("light B");
        Check(ReferenceEquals(pending,preview.FlushAsync()),"A second native load was started while the first was pending.");
        Check(transport.Calls.Count==2,"The newer selection bypassed the active request.");
        transport.Calls[1].Complete();Pump(()=>transport.Calls.Count==3);
        Check(transport.Calls[2].Text=="light B","The newest selection was not loaded after the stale result.");
        preview.ViewEra("late");
        draft.Text="new road draft";
        preview.PreviewOverride(null);
        transport.Calls[2].Complete();Pump(()=>transport.Calls.Count==4);
        Check(transport.Calls[3].Text==draft.Text&&transport.Calls[3].Era=="late","Cancel did not restore the current draft and viewing era.");
        transport.Calls[3].Complete();Finish(pending);
        Check(transport.Scene==draft.Text&&transport.MaximumActive==1,"An old selection replaced the restored preview, or loads overlapped.");
        Check(errors.Count==0,"Successful override restoration reported an error.");
        Check(draft.Text=="new road draft","The preview override changed the definition draft.");
    }

    private static void ForceReloadAndDebounce()
    {
        var draft=Draft();var transport=new Transport();
        using var preview=new RoadNativePreview(draft,transport.Load,_=>{});
        preview.PreviewOverride("first");preview.PreviewOverride("second");preview.PreviewOverride(null);
        Check(transport.Calls.Count==0,"A picker change bypassed the debounce.");
        Task pending=preview.FlushAsync();
        Check(transport.Calls.Single().Text==draft.Text,"Pre-debounce Cancel still loaded a discarded selection.");
        preview.Refresh(force:true);
        transport.Calls[0].Complete();Pump(()=>transport.Calls.Count==2);
        Check(transport.Calls[1].Text==draft.Text,"An asset-only refresh was lost while a load was active.");
        transport.Calls[1].Complete();Finish(pending);
        preview.Refresh();Finish(preview.FlushAsync());
        Check(transport.Calls.Count==2,"An unchanged ordinary refresh unnecessarily reloaded the road.");
        preview.PreviewOverride(draft.Text);pending=preview.FlushAsync();
        Check(transport.Calls.Count==3,"A saved catalogue edit with unchanged reference text did not reload.");
        transport.Calls[2].Complete();Finish(pending);
        Check(transport.MaximumActive==1,"Forced reloads overlapped.");
    }

    private static void FailureAndRetry()
    {
        var draft=Draft();var transport=new Transport();var errors=new List<string>();
        using var preview=new RoadNativePreview(draft,transport.Load,errors.Add);
        preview.PreviewOverride("bad selection");Task pending=preview.FlushAsync();
        preview.PreviewOverride(null);
        transport.Calls[0].Fail();Pump(()=>transport.Calls.Count==2);
        Check(errors.Count==0,"An obsolete selection error replaced the restored preview's status.");
        transport.Calls[1].Complete();Finish(pending);
        Check(transport.Scene==draft.Text,"Failed stale load prevented Cancel restoration.");

        preview.PreviewOverride("retry me");pending=preview.FlushAsync();
        transport.Calls[2].Fail();Finish(pending);
        Check(errors.Count==1,"The current failed selection was not reported.");
        preview.Refresh();pending=preview.FlushAsync();
        Check(transport.Calls.Count==4,"A failed request was incorrectly cached as successfully rendered.");
        transport.Calls[3].Complete();Finish(pending);
        Check(transport.Scene=="retry me","Retry did not replace the failed preview.");
        var panel=(DockPanel)preview.Child!;
        Check(!((TextBlock)panel.Children[0]).IsVisible,"Successful retry left the old error visible.");
    }

    private static void Disposal()
    {
        var transport=new Transport();var errors=new List<string>();
        var preview=new RoadNativePreview(Draft(),transport.Load,errors.Add);
        Task pending=preview.FlushAsync();
        preview.Dispose();Finish(pending);
        preview.PreviewOverride("after disposal");preview.Refresh(force:true);Finish(preview.FlushAsync());
        Check(transport.Calls.Count==1&&transport.Active==0&&errors.Count==0,"Disposal started a later request or failed to cancel the pending operation cleanly.");
    }

    private sealed class Request(string text,string era)
    {
        internal readonly string Text=text,Era=era;
        internal readonly TaskCompletionSource<bool> Completion=new();
        internal void Complete()=>Completion.TrySetResult(true);
        internal void Fail()=>Completion.TrySetException(new IOException("Controlled preview load failure"));
    }

    private sealed class Transport
    {
        internal readonly List<Request> Calls=[];
        internal int Active,MaximumActive;
        internal string? Scene;
        internal async Task Load(string text,string era,CancellationToken token)
        {
            Check(token.CanBeCanceled,"Preview load has no lifetime cancellation token.");
            var request=new Request(text,era);Calls.Add(request);
            MaximumActive=Math.Max(MaximumActive,++Active);
            using var registration=token.Register(()=>request.Completion.TrySetCanceled(token));
            try {await request.Completion.Task;Scene=text;}
            finally {Active--;}
        }
    }

    private static void Finish(Task task)
    {
        Pump(()=>task.IsCompleted);task.GetAwaiter().GetResult();
    }
    private static void Pump(Func<bool> completed)
    {
        var timeout=Stopwatch.StartNew();
        while(!completed()) {
            Dispatcher.UIThread.RunJobs();
            if(timeout.Elapsed>TimeSpan.FromSeconds(3))throw new IOException("Timed out waiting for the controlled preview request.");
            Thread.Sleep(1);
        }
        Dispatcher.UIThread.RunJobs();
    }
    private static void Check(bool condition,string message) {if(!condition)throw new IOException(message);}
}
