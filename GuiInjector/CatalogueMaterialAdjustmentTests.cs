using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal static class CatalogueMaterialAdjustmentTests
{
    internal static void Run(string root)
    {
        string runtime=Path.Combine(root,"material-tuning","WorldOverhaul");
        string inputs=Path.Combine(root,"material-tuning","inputs");
        Directory.CreateDirectory(inputs);
        Vector3[] positions=[new(-1,0,-1),new(1,0,-1),new(0,3,1)];
        var bounds=Bounds3.FromPoints(positions);
        var mesh=new SceneMesh("lamp",positions,[Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],null,null,
            [new(0,0),new(1,0),new(.5f,1)],[0,1,2],[new(0,3,0)],bounds);
        var model=Path.Combine(inputs,"model.nmf");
        File.WriteAllBytes(model,NmfWriter.Write(new SceneModel("lamp",["paint","glass"],[mesh],bounds)));
        byte[] source=DdsWriter.Encode(new RgbaImage(4,4,Enumerable.Range(0,16).SelectMany(_=>new byte[]{191,163,227,96}).ToArray()));
        File.WriteAllBytes(Path.Combine(inputs,"normal.dds"),source);
        string material=Path.Combine(inputs,"sample.mtl");
        string Body(string name)=>"$SUBMATERIAL "+name+"\n$DIFFUSECOLOR 0.8 0.4 0.2 0.6\n$SPECULARCOLOR 1 1 1 1\n"+
            "$TEXTURE_MTL 0 normal.dds\n$TEXTURE_MTL 1 normal.dds\n$TEXTURE_NOMIP_MTL 2 normal.dds ; bump\n";
        string pipeMtl=Body("pipe").Replace("\n","\r\r\n")+"$END\r\r\n";
        var pipeSettings=new JsonObject {["pipe"]=new JsonObject {["specular"]=new JsonObject {["strength"]=.5,["tint"]=new JsonArray(1.0,1.0,1.0,1.0)}}};
        Check(CatalogueMaterialBlocks.ApplyColours(pipeMtl,pipeSettings)==pipeMtl.Replace("$SPECULARCOLOR 1 1 1 1","$SPECULARCOLOR 0.5 0.5 0.5 1"),"native pipe line endings retained");
        Check(CatalogueMaterialTuning.TextureLine.Matches(CatalogueMaterialBlocks.Read(pipeMtl)["pipe"]).Count==3,"native pipe texture lines");
        string repeated=pipeMtl.Replace("$SPECULARCOLOR 1 1 1 1","  $SPECULARCOLOR 0 0 0 1 ; first\r\r\n$SPECULARCOLOR 1 1 1 1");
        Check(CatalogueMaterialBlocks.ReadColour(CatalogueMaterialBlocks.Read(repeated)["pipe"],"specular")[0]==1,"last repeated colour is effective");
        Check(CatalogueMaterialBlocks.ApplyColours(repeated,pipeSettings)==repeated.Replace("0 0 0 1 ; first","0.5 0.5 0.5 1 ; first").Replace("$SPECULARCOLOR 1 1 1 1","$SPECULARCOLOR 0.5 0.5 0.5 1"),"all repeated colour tokens updated");
        File.WriteAllText(material,Body("paint")+Body("glass")+"$END\n");
        var library=new RoadContentLibrary(runtime);
        var blank=library.NewDraft(RoadContentKind.Lights);
        blank.Data["name"]="Material fixture";blank.ModelPath=model;blank.MaterialPath=material;
        blank.Eras["old"].UseMid=true;blank.Eras["late"].UseMid=true;
        var original=library.Save(blank);
        var draft=library.Edit(original);draft.SelectedEra="old";
        string raw=library.OriginalMaterialText(draft);
        var record=CatalogueMaterialTuning.Edit(draft.ActiveData,draft.Active.MaterialRole,"paint");
        record["diffuse"]=new JsonObject{["strength"]=.5,["tint"]=new JsonArray(1.0,.5,.25,.6)};
        record["normal_strength"]=0.0;
        string body=CatalogueMaterialBlocks.Read(library.MaterialText(draft))["paint"];
        Check(CatalogueMaterialBlocks.ReadColour(body,"diffuse").SequenceEqual(new[]{.5,.25,.125,.6}),"tint and alpha preview");
        var normals=library.NormalMaps(draft)!;
        Check(normals.Count==1&&normals["paint"].Strength==0,"selected submaterial only");
        using(var previews=new NativeAssetPreviewFiles(Path.Combine(root,"material-tuning","media_soviet"))){
            var staged=previews.Stage(new([new("fixture",draft.ModelPath,draft.MaterialPath,library.MaterialText(draft),NormalMaps:normals)]));
            CheckBaked(staged.Models.Single().Material);
        }
        var saved=library.Save(draft);
        var reopened=library.Edit(saved);reopened.SelectedEra="old";
        CheckBaked(reopened.MaterialPath);
        Check(reopened.Eras["mid"].MaterialPath!=reopened.MaterialPath,"shared era separated");
        Check(library.OriginalMaterialText(reopened.Eras["mid"])==raw,"other era MTL preserved");
        var stored=CatalogueMaterialTuning.Records(reopened.ActiveData,"default")!["paint"]!.AsObject();
        Check(File.ReadAllBytes(Configuration.Within(saved.Folder,stored["normal_source"]!.GetValue<string>())).SequenceEqual(source),"immutable normal preserved");
        stored["normal_strength"]=1.0;
        var reset=library.Edit(library.Save(reopened));reset.SelectedEra="old";
        Check(NormalBytes(reset.MaterialPath,"paint").SequenceEqual(source),"100 percent restores exact source after reopen");

        string catalogue=Path.Combine(runtime,"vfx/infrastructure/content/lights/lights.json");
        var json=JsonNode.Parse(File.ReadAllText(catalogue))!.AsObject();
        var row=json["lights"]!.AsArray().Single(entry=>entry!["name"]!.GetValue<string>()=="Material fixture")!;
        foreach (var era in row["era"]!.AsObject().Select(pair=>pair.Value!.AsObject())) {
            string path=era["material"]!.GetValue<string>();
            era.Remove("material");
            era.Remove(CatalogueMaterialTuning.Key);
            era["material_variants"]=new JsonObject{["grow"]=path,["harvest"]=path,["winter"]=path};
        }
        File.WriteAllText(catalogue,json.ToJsonString());
        var seasonal=library.Edit(library.Load(RoadContentKind.Lights).Single(entry=>entry.Id==original.Id));
        seasonal.SelectSeason("winter");
        CatalogueMaterialTuning.Edit(seasonal.ActiveData,seasonal.Active.MaterialRole,"paint")["normal_strength"]=0.0;
        var seasonalSaved=library.Edit(library.Save(seasonal));
        Check(NormalBytes(seasonalSaved.MaterialPath,"paint").SequenceEqual(source),"other season preserved");
        seasonalSaved.SelectSeason("winter");CheckBaked(seasonalSaved.MaterialPath);

        void CheckBaked(string mtl){
            var bytes=NormalBytes(mtl,"paint");var pixel=DdsImage.Decode(bytes,"baked normal").Pixel(0,0);
            Check(Math.Abs(pixel[0]-128)<=5&&Math.Abs(pixel[1]-128)<=5&&pixel[2]>=247&&Math.Abs(pixel[3]-96)<=2,"flat vector and alpha");
            Check(NormalBytes(mtl,"glass").SequenceEqual(source),"untouched material normal");
        }
        static byte[] NormalBytes(string mtl,string name){
            var block=CatalogueMaterialBlocks.Read(File.ReadAllText(mtl))[name];
            var line=CatalogueMaterialTuning.TextureLine.Matches(block).Single(line=>line.Groups["slot"].Value=="2");
            return File.ReadAllBytes(CatalogueMaterialTuning.TexturePath(line,mtl,""));
        }
        static void Check(bool success,string operation){if(!success)throw new IOException("Catalogue material adjustment: "+operation);}
    }
}
