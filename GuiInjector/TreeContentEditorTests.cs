using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class TreeContentEditorTests
{
    // Use TreeContentLibraryTests' isolated fixture; no installed assets are edited.
    internal static void Run(string output,string? runtime=null)
    {
        string fixture=Path.Combine(output,"fixture");
        TreeContentLibraryTests.Run(fixture);
        if(runtime!=null)TreeContentLibraryTests.RunCurrent(runtime,Path.Combine(output,"current"));
        Program.BuildApp().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
        SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
        var launcher=new MainWindow(fixture,launcherOnly:true);
        var library=new TreeContentLibrary(Path.Combine(fixture,"WorldOverhaul"));
        var original=library.Load().First(e=>!e.IsNative);
        var draft=library.Edit(original);string before=draft.Data.ToJsonString();
        int confirms=0;TreeContentEntry? saved=null;
        using var editor=new TreeContentEditor(library,draft,e=>saved=e,()=>{},()=>{confirms++;return Task.FromResult(true);},headless:true,owner:launcher);
        var window=new Window{Width=1100,Height=980,Content=editor};window.Show();Pump();
        try{
            Check(!editor.IsDirty&&draft.Data.ToJsonString()==before,"open does not mutate draft");
            var controls=editor.GetVisualDescendants().OfType<NumericUpDown>().ToDictionary(c=>c.Name!);
            foreach(string key in new[]{"mature_height_m","scale0","scale1","color0","color1","color_variation0","color_variation1","color_variation2","billboard_distance","billboard_variations","wind_factor"})
                Check(controls.ContainsKey("TreeValue_"+key),"visible rendering control "+key);
            var advanced=editor.GetVisualDescendants().OfType<Expander>().Single(c=>c.Name=="TreeRenderingAdvanced");
            Check(!advanced.IsExpanded,"rendering options must start closed in a fresh session");
            advanced.IsExpanded=true;Pump();
            controls=editor.GetVisualDescendants().OfType<NumericUpDown>().ToDictionary(c=>c.Name!);
            foreach(string key in new[]{"clip_offset_high","clip_offset_billboard","clip_offset_shot_diff","clip_offset_shot_bump","optimization_clip_x","optimization_clip_y"})Check(controls.ContainsKey("TreeValue_"+key),"clip control "+key);
            controls["TreeValue_color_variation0"].Value=.65m;controls["TreeValue_clip_offset_high"].Value=-.2m;controls["TreeValue_billboard_variations"].Value=2.5m;Pump();
            Check(editor.IsDirty&&TreeContentLibrary.Number(draft.Data["billboard_variations"],"variations")==2.5,"fractional input is not truncated");
            Check(editor.GetVisualDescendants().OfType<TextBlock>().Single(c=>c.Name=="TreeContentError").Text?.Contains("integer")==true,"fractional variation count explained");
            controls["TreeValue_billboard_variations"].Value=3;Pump();
            using(var capture=new RenderTargetBitmap(new PixelSize(1100,980),new Vector(96,96))){capture.Render(window);capture.Save(Path.Combine(output,"tree-editor.png"));}
            advanced.BringIntoView();Pump();
            using(var capture=new RenderTargetBitmap(new PixelSize(1100,980),new Vector(96,96))){capture.Render(window);capture.Save(Path.Combine(output,"tree-rendering-controls.png"));}
            editor.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="SaveTreeContent").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Check(saved!=null&&confirms==1,"existing tree shared-save confirmation");
            var reopened=library.Edit(library.Resolve(saved!.Reference)!);
            Check(TreeContentLibrary.Number(reopened.Data["color_variation"]![0],"red")==.65&&TreeContentLibrary.Number(reopened.Data["clip_offset_high"],"clip")==-.2,"UI changes save and reopen");
            Check(JsonNode.DeepEquals(reopened.Data["unknown"],original.Data["unknown"]),"unrelated metadata retained");
            Check(File.ReadAllBytes(saved.TopPreviewPath).SequenceEqual(File.ReadAllBytes(original.TopPreviewPath)),"authored top preview preserved");
        }finally{window.Close();Pump();}
        var native=library.Load().First(e=>e.IsNative);var nativeDraft=library.Edit(native);int nativeConfirms=0;TreeContentEntry? copied=null;
        string catalogue=Path.Combine(fixture,"WorldOverhaul/vfx/core/trees/trees.json");byte[] sourceCatalogue=File.ReadAllBytes(catalogue);
        using var nativeEditor=new TreeContentEditor(library,nativeDraft,e=>copied=e,()=>{},()=>{nativeConfirms++;return Task.FromResult(false);},headless:true,owner:launcher);
        var nativeWindow=new Window{Width=1100,Height=980,Content=nativeEditor};nativeWindow.Show();Pump();
        try{
            Check(nativeEditor.GetVisualDescendants().OfType<Expander>().Single(c=>c.Name=="TreeRenderingAdvanced").IsExpanded,
                "reopening the tree editor must remember its rendering options in the same session");
            Check(nativeDraft.IsNew&&!nativeEditor.IsDirty&&sourceCatalogue.SequenceEqual(File.ReadAllBytes(catalogue)),"opening native edit creates only an in-memory copy");
            nativeEditor.GetVisualDescendants().OfType<Button>().Single(c=>c.Name=="SaveTreeContent").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            Check(copied!=null&&!copied.IsNative&&copied.Id!=native.Id&&nativeConfirms==0,"native copy saves a fresh identity without shared warning");
            Check(library.Resolve(native.Reference)!.IsNative,"native source entry retained after UI save");
        }finally{nativeWindow.Close();launcher.Close();Pump();}
        File.WriteAllText(Path.Combine(output,"passed.txt"),"Tree rendering validation, UI fields, draft preview binding, shared save and reopen passed.");
    }
    static void Pump()=>Dispatcher.UIThread.RunJobs();
    static void Check(bool value,string message){if(!value)throw new IOException("Tree editor test failed: "+message);}
}
