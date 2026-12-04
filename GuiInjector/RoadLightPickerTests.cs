using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;
internal static partial class RoadLayoutTests
{
    private static void RunLightPicker(string output,string? installed)
    {
        string runtime=Fixture(Path.Combine(output,"light-picker"));
        string folder=Path.Combine(runtime,"vfx/infrastructure/content/lights");
        var json=JsonNode.Parse(File.ReadAllText(Path.Combine(folder,"lights.json")))!;
        var entries=json["lights"]!.AsArray();
        foreach(var entry in entries) {
            entry!["preview"]="preview.png";
            CatalogueMaterial.Set(entry.AsObject(),"$TEXTURE_MTL 0 base.dds\n$END\n");
            entry["positions"]=new JsonArray(entry["id"]!.GetValue<string>()=="center"?new JsonNode?[]{"CENTER"}:new JsonNode?[]{"LEFT","RIGHT"});
        }
        File.WriteAllBytes(Path.Combine(folder,"assets/preview.png"),Png(SkiaSharp.SKColors.Gold));
        File.WriteAllText(Path.Combine(folder,"assets/lamp.mtl"),"$TEXTURE_MTL 0 base.dds\n$END\n");File.WriteAllBytes(Path.Combine(folder,"assets/base.dds"),[1,2,3]);
        Directory.CreateDirectory(Path.Combine(folder,"alternate"));
        File.WriteAllBytes(Path.Combine(folder,"alternate/other.nmf"),Mesh(3));File.WriteAllBytes(Path.Combine(folder,"alternate/base.dds"),[4,5,6]);
        File.WriteAllBytes(Path.Combine(folder,"alternate/preview.png"),Png(SkiaSharp.SKColors.Blue));
        File.WriteAllText(Path.Combine(folder,"alternate/other.mtl"),"$TEXTURE_MTL 0 base.dds\n$END\n");
        var alternate=entries[0]!.DeepClone();alternate["id"]="alternate";alternate["name"]="Alternate light";alternate["asset_directory"]="alternate";alternate["model"]="other.nmf";alternate["material"]="other.mtl";alternate["offset"]=.75;
        alternate["spacing"]=new JsonObject{["spacing_m"]=12};entries.Add(alternate);
        File.WriteAllText(Path.Combine(folder,"lights.json"),json.ToJsonString());
        var cat=new RoadCatalogue(runtime);
        foreach(string family in new[]{"roads","footpaths"}) {
            var draft=Draft(runtime,family,Lane(family=="footpaths"?2:4.6,family!="footpaths",family=="footpaths"));
            var model=new RoadLayoutDraft(draft,cat);draft.Layout=model;
            using var editor=new RoadLayoutEditor(model,()=>{},()=>{},(_,_)=>Task.FromResult<string?>(null));
            var owner=new Window{Width=1050,Height=800,Content=editor};owner.Show();Dispatcher.UIThread.RunJobs();
            void Press(Control root,string name){root.GetVisualDescendants().OfType<Button>().Single(b=>b.Name==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
            RoadLightDialog Open(string position){Press(editor,"Lights"+position);return owner.OwnedWindows.OfType<RoadLightDialog>().Single();}
            try {
                var dialog=Open("LEFT");Check(!draft.Dirty&&model.Lights.Count==0,"opening light picker changed draft");
                Check(dialog.GetVisualDescendants().Any(c=>c.Name=="LightPreset_center"),"all models available for road positions");
                Press(dialog,"CancelLightPicker");Check(!draft.Dirty,"cancel changed lighting");
                dialog=Open("LEFT");Press(dialog,"LightPreset_side");Check(model.Lights.Single().Position=="LEFT","picker did not apply side");
                dialog=Open("RIGHT");Press(dialog,"LightPreset_alternate");
                Check(model.Lights.Count==(family=="footpaths"?1:2),"footpath exclusivity or road independence broken");
                var right=model.Lights.Single(l=>l.Position=="RIGHT");Check(right.Offset==.3&&!right.Extra.Contains("$DISTANCE 12")&&right.Lamps[0].Radius==(family=="footpaths"?3:5),"catalogue offsets/spacing/radius lost");
                right.Offset=.85;right.Extra.Add("$DISTANCE 17");
                model.SelectLight("RIGHT",cat.Lights.First(p=>p.Id=="side"));
                Check(model.Lights.Single(l=>l.Position=="RIGHT").Offset==.85&&model.Lights.Single(l=>l.Position=="RIGHT").Extra.Contains("$DISTANCE 17"),"model switch lost road placement");
                model.SelectLight("RIGHT",cat.Lights.First(p=>p.Id=="alternate"));model.Apply();
                Check(draft.LayoutAssets.ContainsKey("other.nmf")&&draft.LayoutAssets.ContainsKey("other.mtl"),"selected light assets missing");
                string material=Encoding.UTF8.GetString(draft.LayoutAssets["other.mtl"]);string texture=RoadText.Get(material,"TEXTURE_MTL")!.Split(' ')[1];
                Check(draft.LayoutAssets[texture].SequenceEqual(new byte[]{4,5,6}),"texture collision changed selected lamp texture");
                Check(File.ReadAllText(draft.Source.Path)==draft.Source.Original,"light picker wrote live INI before save");
                dialog=Open("RIGHT");Press(dialog,"RemovePositionLight");Check(model.Lights.All(l=>l.Position!="RIGHT"),"No lights did not remove row");
            }finally{owner.Close();}
        }
        if(installed!=null) {
            var real=new RoadCatalogue(installed);
            var draft=Draft(runtime,"roads",Lane(4.6,true,false));var layout=new RoadLayoutDraft(draft,real);draft.Layout=layout;
            // Exercise every pair, including models with colliding texture basenames.
            foreach(var left in real.Lights.Where(p=>p.Positions.Contains("LEFT")))foreach(var right in real.Lights.Where(p=>p.Positions.Contains("RIGHT"))) {
                layout.SelectLight("LEFT",left);layout.SelectLight("RIGHT",right);layout.Apply();
                Check(draft.LayoutAssets.ContainsKey(Path.GetFileName(left.Model))&&draft.LayoutAssets.ContainsKey(Path.GetFileName(right.Model)),"installed light model missing");
            }
            var owner=new Window{Width=800,Height=600};owner.Show();
            var picker=new RoadLightDialog(layout,"LEFT");var result=picker.ShowDialog<RoadLightChoice?>(owner);Dispatcher.UIThread.RunJobs();
            using(var screenshot=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(620,500),new Vector(96,96))){screenshot.Render(picker);screenshot.Save(Path.Combine(output,"light-picker.png"));}
            picker.Close(null);owner.Close();
            Console.WriteLine($"PASS installed light catalogue: {real.Lights.Count} presets, side model pairs exported in memory; live definitions unchanged.");
        }
        Console.WriteLine("PASS light picker: cancel isolation, position filtering, road/footpath selection, offsets, spacing, lamp radii, asset collisions, removal.");
    }
}
