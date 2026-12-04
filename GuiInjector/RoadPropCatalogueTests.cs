using System.Text.Json;
namespace WorldOverhaul.Injector;
internal static partial class RoadLayoutTests
{
    private static void PropCatalogueRoundtrip(string folder)
    {
        string runtime=Fixture(Path.Combine(folder,"prop-catalogue")),surfaces=Path.Combine(runtime,"vfx/infrastructure/content");
        foreach(string type in new[]{"barrier","tram","trolley"})foreach(string era in new[]{"modern","old"}) {
            string id=type+"_"+era,dir=Path.Combine(surfaces,"props",id);Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir,id+".nmf"),Mesh(1));File.WriteAllText(Path.Combine(dir,id+".mtl"),"$TEXTURE_MTL 0 "+id+".dds\n$END\n");File.WriteAllBytes(Path.Combine(dir,id+".dds"),[1,2,3]);File.WriteAllBytes(Path.Combine(dir,"preview.png"),Png(SkiaSharp.SKColors.Gold));
            AddFixtureProp(runtime,dir,new{id,name=id,type,source="Test library",model=id+".nmf",material=id+".mtl",preview="preview.png",preview_top="preview.png",dimensions=new{width_m=1,length_m=5,height_m=8}});
        }
        var cat=new RoadCatalogue(runtime);Check(cat.Props.Count==6&&cat.Barriers.Count==2,"prop types not separated");Check(cat.Props.All(p=>p.Source=="Test library"),"prop source missing");
        foreach(var pole in cat.Props.Where(p=>p.Type!="barrier")) {
            string lane=Lane(4.6,true,false,"A_TO_B").Replace("$LANE\n","$LANE_SPECIAL_"+(pole.Type=="tram"?"TRAM":"TROLLEY")+"\n");
            var draft=Draft(runtime,"roads",lane);var model=new RoadLayoutDraft(draft,cat);model.SelectPole(model.Lanes[0],pole.Id);model.Apply();
            Check(draft.Text.Contains("$POLE_MODEL "+pole.Id+"\n")&&!draft.Text.Contains("$POLE_MATERIAL"),"selected pole catalogue reference missing or expanded into assets");
            Check(!draft.LayoutAssets.Keys.Any(p=>p.EndsWith(".nmf")||p.EndsWith(".mtl")||p.EndsWith(".dds")),"catalogue-owned pole assets copied into the definition");
            var reopened=new RoadLayoutDraft(draft,cat);Check(reopened.Lanes[0].Pole==pole.Id,"pole selection not recovered");
            Check(reopened.Lanes[0].PolePosition=="LEFT"&&reopened.Lanes[0].PoleRotation==0,"legacy placement defaults");
            using var renderer=new RoadLayoutRenderer();var icon=renderer.Icon(model);model.GenerateIcon(renderer);
            model.Lanes[0].PolePosition="RIGHT";model.Lanes[0].PoleRotation=180;model.Apply();
            Check(draft.Text.Contains("$POSITION RIGHT")&&draft.Text.Contains("$ROTATION 180"),"right placement not written");
            Check(!model.IconNeedsRefresh&&renderer.Icon(model).SequenceEqual(icon),"pole placement changed icon");
            reopened=new RoadLayoutDraft(draft,cat);Check(reopened.Lanes[0].PolePosition=="RIGHT"&&reopened.Lanes[0].PoleRotation==180,"right placement not recovered");
            Check(System.Text.RegularExpressions.Regex.Matches(draft.Text,@"(?m)^\$POSITION RIGHT").Count==1,"duplicate pole placement tokens");
            var cloned=model.Lanes[0].Copy();Check(cloned.PolePosition=="RIGHT"&&cloned.PoleRotation==180,"duplicate lane lost pole placement");
            model.Lanes[0].SetSpecial(pole.Type=="tram"?"trolley":"tram");Check(model.PoleFor(model.Lanes[0])==null,"wrong pole type retained");
        }
        var selected=cat.Props.First(p=>p.Type=="tram");string local=Path.Combine(runtime,"pole-match");Directory.CreateDirectory(local);
        string modelName=Path.GetFileName(selected.Model),materialName=Path.GetFileName(selected.Material);File.WriteAllBytes(Path.Combine(local,modelName),[9,8,7]);
        Check(cat.MatchPole("tram",modelName,materialName,local)==null,"different custom model matched library filename");
        string alias=Path.GetFileNameWithoutExtension(modelName)+"_abcdef123456.nmf";File.Copy(selected.Model,Path.Combine(local,alias));
        Check(cat.MatchPole("tram",alias,materialName,local)?.Id==selected.Id,"staged collision alias not recovered");
        var unknown=Draft(runtime,"roads",Lane(4.6,true,false,"A_TO_B").Replace("$LANE\n","$LANE_SPECIAL_TRAM\n$POLE_MODEL custom.nmf\n$POLE_MATERIAL custom.mtl\n"));
        string normalized=RoadLayoutDraft.WithPoleDefaults(unknown.Text);
        Check(normalized.Contains("$POSITION LEFT")&&normalized.Contains("$ROTATION 0")&&RoadLayoutDraft.WithPoleDefaults(normalized)==normalized,"default migration not idempotent");
        var kept=new RoadLayoutDraft(unknown,cat);kept.Apply();Check(!unknown.Dirty,"unknown pole dirtied on opening");kept.Lanes[0].Direction="B_TO_A";kept.Apply();Check(unknown.Text.Contains("$POLE_MODEL custom.nmf")&&unknown.Text.Contains("$POLE_MATERIAL custom.mtl"),"unknown pole lost during lane edit");
    }
}
