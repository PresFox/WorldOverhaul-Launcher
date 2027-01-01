using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

internal static partial class RoadLayoutTests
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception("Road layout: "+message);}
    private static void Reject(Action action,string message){try{action();}catch(IOException){return;}throw new Exception("Road layout accepted "+message);}
    private static byte[] Png(SKColor color){using var b=new SKBitmap(96,96);using(var c=new SKCanvas(b))c.Clear(color);using var i=SKImage.FromBitmap(b);using var d=i.Encode(SKEncodedImageFormat.Png,100);return d.ToArray();}
    private static byte[] MarkingPng(string id)
    {
        bool arrow=id=="direction_arrow";using var bitmap=new SKBitmap(arrow?512:128,2048);
        using(var canvas=new SKCanvas(bitmap)) {
            canvas.Clear(SKColors.Transparent);
            // Deliberately different from catalogue RGB metadata to prove the PNG is used.
            using var paint=new SKPaint{Color=arrow?SKColors.Lime:id=="lights"?SKColors.OrangeRed:id.StartsWith("white")?SKColors.Cyan:SKColors.Magenta};
            if(arrow)for(int y=0;y<2048;y+=1024){canvas.DrawRect(160,y+224,192,128,paint);canvas.DrawRect(244,y+352,24,448,paint);}
            else if(id=="lights")for(int y=0;y<2048;y+=256)canvas.DrawRect(48,y,32,32,paint);
            else for(int y=0;y<2048;y+=256)canvas.DrawRect(58,y,12,id.EndsWith("solid")?256:144,paint);
        }
        using var image=SKImage.FromBitmap(bitmap);using var data=image.Encode(SKEncodedImageFormat.Png,100);return data.ToArray();
    }
    private static void AcceptPolePicker(Window owner)
    {
        if(owner.OwnedWindows.OfType<RoadPoleDialog>().SingleOrDefault() is not {} picker)return;
        void Click(string name){picker.GetVisualDescendants().OfType<Button>().Single(b=>b.Name==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();}
        Click("PoleRight");
        Check(picker.GetVisualDescendants().OfType<Image>().All(i=>i.RenderTransform is ScaleTransform),"right pole previews not mirrored");
        Click(picker.GetVisualDescendants().OfType<Button>().First(b=>b.Name?.StartsWith("PolePreset_")==true).Name!);
        Click("ApplyPolePicker");
    }
    private static void SeedUiPoles(string runtime)
    {
        foreach(string type in new[]{"tram","trolley"}){
            string folder=Path.Combine(runtime,"vfx/infrastructure/content/props",type);Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder,"pole.nmf"),Mesh(1));File.WriteAllText(Path.Combine(folder,"pole.mtl"),"$END\n");File.WriteAllBytes(Path.Combine(folder,"preview.png"),Png(SKColors.Gold));
            AddFixtureProp(runtime,folder,new{id=type,name=type,type,source="Fixture",model="pole.nmf",material="pole.mtl",preview="preview.png",preview_top="preview.png",dimensions=new{width_m=1,length_m=1,height_m=8}});
        }
    }
    // Solid, distinct overlays make each slot readable independently of the underlying artwork.
    private static readonly Dictionary<string,SKColor> SignColours=new() {
        ["one_way"]=SKColors.Orange,["no_cars"]=SKColors.Navy,
        ["pedestrians_allowed"]=SKColors.Teal,["no_civilians"]=SKColors.Purple,
        ["tram"]=SKColors.Red,["tram_unwired"]=SKColors.Tomato,["tram_both"]=SKColors.Maroon,
        ["tram_only"]=SKColors.Indigo,["tram_unwired_only"]=SKColors.Orchid,["tram_both_only"]=SKColors.Coral,
        ["electric"]=SKColors.Gold,["tram_trolley"]=SKColors.Turquoise
    };
    private static string Fixture(string folder)
    {
        string runtime=Path.Combine(folder,"WorldOverhaul"),surfaces=Path.Combine(runtime,"vfx/infrastructure/surfaces");Directory.CreateDirectory(surfaces);
        void Json(string relative,object value){string p=Path.Combine(surfaces,relative);Directory.CreateDirectory(Path.GetDirectoryName(p)!);File.WriteAllText(p,JsonSerializer.Serialize(value));}
        object Phase(string name,double amount,string role="surface")=>new {phase="SOVIET_CONSTRUCTION_"+name,show_channel=1,role,cost=new Dictionary<string,double>{{"workers",amount},{"gravel",amount/2}}};
        var surfaceEntries=new List<object>();
        foreach(string id in new[]{"asphalt_lane","sidewalk_lane"}) {
            Directory.CreateDirectory(Path.Combine(surfaces,id));surfaceEntries.Add(new {id,name=id,asset_directory=id,material=id+".mtl",preview="preview.png",render_channel=id=="asphalt_lane"?2:3,construction_phases=new[]{Phase("GRAVEL_LAYING",1)}});
            File.WriteAllText(Path.Combine(surfaces,id,id+".mtl"),"$SUBMATERIAL test\n$TEXTURE_MTL 0 "+id+".dds\n$END\n");File.WriteAllBytes(Path.Combine(surfaces,id,id+".dds"),[1,2,3]);File.WriteAllBytes(Path.Combine(surfaces,id,"preview.png"),Png(id=="asphalt_lane"?SKColors.Gray:SKColors.BurlyWood));
        }
        Json("surfaces.json",new{surfaces=surfaceEntries});
        Json("special_lanes.json",new {special_lanes=new[]{new {id="tram",lane_token="$LANE_SPECIAL_TRAM",preview="tram.png",render_channel=4,construction_phases=new[]{Phase("STEEL_LAYING",2,"poles and footings"),Phase("STEEL_LAYING",3,"rails")}},new {id="trolley",lane_token="$LANE_SPECIAL_TROLLEY",preview="trolley.png",render_channel=4,construction_phases=new[]{Phase("STEEL_LAYING",2,"poles and footings"),Phase("WIRE_LAYING",4,"overhead wire")}},new {id="lights",lane_token="",preview="lights.png",render_channel=4,construction_phases=new[]{Phase("STEEL_LAYING",2,"lamp posts and footings")}}}});
        foreach(string name in new[]{"tram","trolley","lights"})File.WriteAllBytes(Path.Combine(surfaces,name+".png"),Png(new SKColor(250,230,140,70)));
        File.WriteAllBytes(Path.Combine(surfaces,"lights.png"),MarkingPng("lights"));
        var markings=(from color in new[]{"white","yellow"} from style in new[]{"solid","dashed"} select (object)new {id=color+"_"+style,token="$ADD_LINES "+color.ToUpperInvariant()+"_"+style.ToUpperInvariant(),preview=color+"_"+style+".png",color=color=="white"?"rgb(239, 243, 231)":"rgb(239, 190, 33)"}).ToList();
        markings.Add(new{id="direction_arrow",token=(string?)null,preview="direction_arrow.png"});Json("markings.json",new{markings});
        foreach(string id in new[]{"white_solid","white_dashed","yellow_solid","yellow_dashed","direction_arrow"})File.WriteAllBytes(Path.Combine(surfaces,id+".png"),MarkingPng(id));
        Directory.CreateDirectory(Path.Combine(surfaces,"assets"));File.WriteAllBytes(Path.Combine(surfaces,"assets/lamp.nmf"),Mesh(2));File.WriteAllText(Path.Combine(surfaces,"assets/lamp.mtl"),"$END\n");
        Json("lights.json",new {lights=new[]{new{id="side",name="Side",asset_directory="assets",model="lamp.nmf",material="lamp.mtl",offset=.3,lamps=new[]{new{offset_x=3,offset_y=10.67,offset_z=0,radius=5}}},new{id="center",name="Center",asset_directory="assets",model="lamp.nmf",material="lamp.mtl",offset=0.0,lamps=new[]{new{offset_x=3,offset_y=10.67,offset_z=0,radius=5},new{offset_x=-3,offset_y=10.67,offset_z=0,radius=5}}}}});
        File.WriteAllBytes(Path.Combine(surfaces,"assets/bridge.nmf"),Mesh(10));File.WriteAllBytes(Path.Combine(surfaces,"assets/pillar.nmf"),Mesh(3));File.WriteAllBytes(Path.Combine(surfaces,"assets/bridge.png"),Png(SKColors.Brown));
        Json("bridges.json",new {bridges=new[]{new{id="bridge",name="Bridge",asset_directory="assets",base_width_m=10,models=new{primary=new{model="bridge.nmf",material="lamp.mtl"},secondary=new{model="bridge.nmf",material="lamp.mtl"},pillar=new{model="pillar.nmf",material="lamp.mtl"}},geometry_tokens=new Dictionary<string,object>{{"PILLAR_DISTANCE",40},{"FORM","BRIDGE"}},construction_phases=new[]{new {phase="SOVIET_CONSTRUCTION_STEEL_LAYING",amount_basis="BRIDGE_PILLAR_QUANTITY",cost=new Dictionary<string,double>{{"steel",2}}}},icon=new{type_badge="bridge.png"}}}});
        string overlays=Path.Combine(runtime,"vfx/infrastructure/icon_overlays");Directory.CreateDirectory(overlays);
        foreach(var (name,colour) in SignColours)File.WriteAllBytes(Path.Combine(overlays,name+".png"),Png(colour));
        MigrateFixtureCatalogues(runtime);
        return runtime;
    }
    // Convert the compact historical seed to the current independent catalogues.
    // This is test setup only; production has no legacy-layout fallback.
    private static void MigrateFixtureCatalogues(string runtime)
    {
        string old=Path.Combine(runtime,"vfx/infrastructure/surfaces"),content=Path.Combine(runtime,"vfx/infrastructure/content");
        JsonObject Read(string name)=>JsonNode.Parse(File.ReadAllText(Path.Combine(old,name+".json")))!.AsObject();
        void CopyTree(string source,string target){Directory.CreateDirectory(target);foreach(string file in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){string dest=Path.Combine(target,Path.GetRelativePath(source,file));Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.Copy(file,dest,true);}}
        void Save(string group,string kind,JsonArray entries){string dir=Path.Combine(content,group);Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,kind+".json"),new JsonObject{[kind]=entries}.ToJsonString());}
        void Identify(JsonObject node,int id){node["internal_name"]=(string)node["id"]!;node["id"]=id;}
        var surfaces=Read("surfaces")["surfaces"]!.AsArray();int next=0;
        foreach(var node in surfaces.OfType<JsonObject>()) {
            Identify(node,++next);string dir=(string)node["asset_directory"]!;
            CopyTree(Path.Combine(old,dir),Path.Combine(content,"surfaces",dir));
        }Save("surfaces","surfaces",surfaces.DeepClone().AsArray());
        var specials=Read("special_lanes")["special_lanes"]!.AsArray();
        var lights=Read("lights")["lights"]!.AsArray();next=0;
        foreach(var node in lights.OfType<JsonObject>()) {
            Identify(node,++next);string dir=(string)node["asset_directory"]!;
            node["construction_phases"]=specials.OfType<JsonObject>().Single(n=>(string?)n["id"]=="lights")["construction_phases"]!.DeepClone();
            node.Remove("offset");CopyTree(Path.Combine(old,dir),Path.Combine(content,"lights",dir));
            node["preview"]="preview.png";File.Copy(Path.Combine(old,"lights.png"),Path.Combine(content,"lights",dir,"preview.png"),true);
        }Save("lights","lights",lights.DeepClone().AsArray());
        File.Copy(Path.Combine(old,"lights.png"),Path.Combine(content,"lights","lights.png"),true);
        var overlays=new JsonArray();next=0;
        foreach(var source in specials.OfType<JsonObject>().Where(n=>(string?)n["id"]!="lights")) {
            var node=source.DeepClone().AsObject();Identify(node,++next);string name=(string)node["internal_name"]!;
            node["name"]=name;node["asset_directory"]=name;
            // Pole recipes are owned by poles; overlays contain only rails/wires.
            node["construction_phases"]=new JsonArray(node["construction_phases"]!.AsArray().OfType<JsonObject>().Where(p=>!((string?)p["role"]??"").Contains("footings")).Select(p=>p.DeepClone()).ToArray());
            Directory.CreateDirectory(Path.Combine(content,"overlays",name));File.Copy(Path.Combine(old,(string)node["preview"]!),Path.Combine(content,"overlays",name,(string)node["preview"]!),true);
            overlays.Add(node);
        }Save("overlays","overlays",overlays);
        Save("props","props",new());Save("barriers","barriers",new());Save("poles","tram_poles",new());Save("poles","trolley_poles",new());
        var markings=Read("markings")["markings"]!.AsArray();next=0;
        foreach(var node in markings.OfType<JsonObject>()) {
            Identify(node,++next);string name=(string)node["internal_name"]!;node["asset_directory"]=name;
            if(name!="direction_arrow"){node["color_name"]=name.Split('_')[0];node["style"]=name.Split('_')[1];}
            Directory.CreateDirectory(Path.Combine(content,"markings",name));File.Copy(Path.Combine(old,(string)node["preview"]!),Path.Combine(content,"markings",name,(string)node["preview"]!),true);
        }Save("markings","markings",markings.DeepClone().AsArray());
    }
    private static void AddFixtureProp(string runtime,string folder,object data)
    {
        var node=JsonSerializer.SerializeToNode(data)!.AsObject();string type=(string)node["type"]!,name=(string)node["id"]!;
        string catalogue=type switch {"barrier"=>"barriers","tram"=>"tram_poles","trolley"=>"trolley_poles",_=>"props"};
        string root=Path.Combine(runtime,"vfx/infrastructure/content",type is "tram" or "trolley"?"poles":catalogue),path=Path.Combine(root,catalogue+".json");
        var document=JsonNode.Parse(File.ReadAllText(path))!.AsObject();var entries=document[catalogue]!.AsArray();
        node["id"]=entries.Count+1;node["internal_name"]=name;if(type is "tram" or "trolley")node["category"]=type;
        node["asset_directory"]=name;string destination=Path.Combine(root,name);Directory.CreateDirectory(destination);
        foreach(string file in Directory.GetFiles(folder)){string target=Path.Combine(destination,Path.GetFileName(file));if(!Path.GetFullPath(file).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase))File.Copy(file,target,true);}
        entries.Add(node);File.WriteAllText(path,document.ToJsonString());
    }
    private static byte[] Mesh(float width)
    {
        byte[] b=new byte[456];"fromObj\0"u8.CopyTo(b);
        void U(int at,uint v)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at,4),v);
        void F(int at,float v)=>System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at,4),v);
        U(8,1);U(12,1);U(16,456);U(88,368);U(88+0xe8,2);U(88+0xf8,0x4013a);F(344,-width/2);F(348,0);F(352,-5);F(356,width/2);F(360,3);F(364,5);return b;
    }
    private static string Lane(double width,bool vehicle,bool pedestrian,string direction="BOTH")=>"$LANE\n$WIDTH "+RoadText.Number(width)+"\n$DIRECTION "+direction+"\n$SURFACE_TEXTURE "+(vehicle?"asphalt_lane":"sidewalk_lane")+".mtl\n$SUPPORTS "+(vehicle?"ROAD_VEHICLES ":"")+(pedestrian?"PEDESTRIANS":vehicle?"":"NONE")+"\n$CROSSING NONE\n$LANE_ADD\n";
    private static string Divider(double width)=>Lane(width,false,false,"NONE").Replace("$LANE\n","$LANE_SPECIAL_DIVIDER\n");
    private static DefinitionDraft Draft(string runtime,string family,string lanes)
    {
        string root=Path.Combine(runtime,"config/infrastructure"),dir=Path.Combine(root,family,"custom/example");Directory.CreateDirectory(dir);
        string text="# Keep identity\n$INTERNAL_NAME example\n$NAME_STR \"Example\"\n$CATEGORY_ROAD\n$SUBCATEGORY_REGULAR\n$ICON icon.png\n$MAX_DRIVING_SPEED 80\n$ROAD_LAYOUT_START\n"+lanes+"$ROAD_LAYOUT_END\n# Keep this mesh\n$MESH\n$MODEL barrier.nmf\n$MATERIAL barrier.mtl\n$POSITION CENTER\n$MESH_ADD\n$PHASE SOVIET_CONSTRUCTION_GRAVEL_LAYING\n$SHOW 1\n$COST_RESOURCE gravel 1\n$COST_RESOURCE workers 1\n$MAINTYPE 2\n$SUBTYPE 0\n";
        if(family=="roads")text=RoadLayoutDraft.WithAutomaticRoadClassification(text);
        if(family=="road_bridges"){text+="$CONVERSION_GROUP bridge\n$PRIMARY_MODEL bridge.nmf\n$SECONDARY_MODEL bridge.nmf\n$PILLAR_MODEL pillar.nmf\n$PILLAR_DISTANCE 17\n$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$AMOUNT_BASIS BRIDGE_PILLAR_QUANTITY\n$COST_RESOURCE steel 2\n";File.WriteAllBytes(Path.Combine(dir,"bridge.nmf"),Mesh(10));File.WriteAllBytes(Path.Combine(dir,"pillar.nmf"),Mesh(3));}
        string file=Path.Combine(dir,"example.ini");File.WriteAllText(file,text);File.WriteAllBytes(Path.Combine(dir,"icon.png"),Png(SKColors.Green));
        return new(root,family,InfrastructureDefinitions.Parse(file,text,family)!);
    }
    private static void RainAndMarkingFlags(string folder)
    {
        string runtime=Fixture(Path.Combine(folder,"road-flags"));var cat=new RoadCatalogue(runtime);
        var draft=Draft(runtime,"roads",Lane(4.6,true,false,"A_TO_B")+Lane(4.6,true,false,"B_TO_A"));
        var model=new RoadLayoutDraft(draft,cat);draft.Layout=model;
        model.Apply();Check(!draft.Dirty,"opening road flag controls marked unchanged road dirty");
        model.RainSensitive=true;model.Apply();
        Check(RoadText.Tokens(draft.Text).Count(t=>t.Key=="RAIN_SENSITIVE")==1,"rain presence flag missing or duplicated");
        model.Outside="white";model.LaneLines="yellow";model.Apply();
        model.SetNoMarkings(true);model.Apply();
        Check(model.Outside=="none"&&model.LaneLines=="none"&&!draft.Text.Contains("$ADD_LINES"),"unsuitable road retained markings");
        Check(RoadText.Tokens(draft.Text).Count(t=>t.Key=="NO_MARKINGS")==2,"lane no-markings flags missing");
        model.Lanes.Add(model.Lanes[0].Copy());model.Apply();model.Apply();
        Check(RoadText.Tokens(draft.Text).Count(t=>t.Key=="NO_MARKINGS")==3,"new lane omitted flag or repeated Apply duplicated it");
        Check(RoadText.Tokens(draft.Text).Count(t=>t.Key=="RAIN_SENSITIVE")==1,"layout edit lost rain flag");
        var readDraft=new DefinitionDraft(draft.Root,"roads",InfrastructureDefinitions.Parse(draft.Source.Path,draft.Text,"roads")!);
        var reloaded=new RoadLayoutDraft(readDraft,cat);readDraft.Layout=reloaded;
        Check(reloaded.RainSensitive&&reloaded.NoMarkings,"saved flags did not reload as checked");
        reloaded.SetNoMarkings(false);reloaded.RainSensitive=false;reloaded.Apply();
        Check(!readDraft.Text.Contains("$NO_MARKINGS")&&!readDraft.Text.Contains("$RAIN_SENSITIVE"),"unchecked flags remained");
        Check(!readDraft.Text.Contains("$ADD_LINES"),"unchecking restored removed lines unexpectedly");
        Console.WriteLine("PASS: road rain/no-markings flags, unchanged opening, line removal, new lanes, repeated apply, reload and uncheck.");
    }
    // Width validation needs only real catalogue identities and surface lookup;
    // keep its current-schema fixture independent of the older rendering fixtures.
    private static string LaneWidthFixture(string folder)
    {
        string runtime=Path.Combine(folder,"WorldOverhaul"),content=Path.Combine(runtime,"vfx/infrastructure/content");
        void Json(string group,string file,object value) {
            string dir=Path.Combine(content,group);Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,file+".json"),JsonSerializer.Serialize(value));
        }
        var surfaces=new List<object>();int surfaceId=0;
        foreach(string name in new[]{"asphalt_lane","sidewalk_lane"}) {
            string dir=Path.Combine(content,"surfaces",name);Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,name+".mtl"),"$END\n");File.WriteAllBytes(Path.Combine(dir,"preview.png"),Png(SKColors.Gray));
            surfaces.Add(new{id=++surfaceId,internal_name=name,name,asset_directory=name,material=name+".mtl",preview="preview.png",
                construction_phases=new[]{new {phase="SOVIET_CONSTRUCTION_GRAVEL_LAYING",cost=new {workers=1,gravel=.1}}}});
        }
        Json("surfaces","surfaces",new{surfaces});
        Json("barriers","barriers",new{barriers=Array.Empty<object>()});
        Json("overlays","overlays",new{overlays=new[]{new{id=1,internal_name="tram",name="Tram",asset_directory="tram",lane_token="$LANE_SPECIAL_TRAM",preview="tram.png",render_channel=4}}});
        Directory.CreateDirectory(Path.Combine(content,"overlays/tram"));File.WriteAllBytes(Path.Combine(content,"overlays/tram/tram.png"),Png(SKColors.Gold));
        Json("poles","tram_poles",new{tram_poles=Array.Empty<object>()});
        Json("poles","trolley_poles",new{trolley_poles=Array.Empty<object>()});
        Json("markings","markings",new{markings=new[]{new{id=1,internal_name="direction_arrow",asset_directory="direction_arrow",preview="direction_arrow.png"}}});
        Directory.CreateDirectory(Path.Combine(content,"markings/direction_arrow"));File.WriteAllBytes(Path.Combine(content,"markings/direction_arrow/direction_arrow.png"),MarkingPng("direction_arrow"));
        Json("lights","lights",new{lights=Array.Empty<object>()});
        return runtime;
    }
    internal static void RunLaneWidthTests(string folder)
    {
        string runtime=LaneWidthFixture(Path.Combine(folder,"road-width-minimums"));var cat=new RoadCatalogue(runtime);
        foreach(string kind in new[]{"general","pedestrian","vehicle","shared","tram","footpath"}) {
            string family=kind=="footpath"?"footpaths":"roads";
            string block=Lane(.75,kind is "vehicle" or "shared",kind is "pedestrian" or "shared" or "footpath","A_TO_B");
            if(kind=="tram")block=block.Replace("$LANE\n","$LANE_SPECIAL_TRAM\n").Replace("$SUPPORTS NONE","$SUPPORTS TRAMS");
            var draft=Draft(runtime,family,block);var model=new RoadLayoutDraft(draft,cat);draft.Layout=model;var lane=model.Lanes[0];
            Check(lane.Width==.75&&!draft.Dirty&&draft.Text==draft.Source.Original,"opening a narrow authored "+kind+" lane changed it");
            Reject(()=>model.ValidateSave(),"unchanged narrow "+kind+" lane on Save");
            byte[] staged=[1,2,3];draft.LayoutAssets["width-validation-sentinel.bin"]=staged;
            Reject(()=>model.Apply(),"narrow "+kind+" lane on Apply");
            Check(draft.Text==draft.Source.Original&&ReferenceEquals(draft.LayoutAssets["width-validation-sentinel.bin"],staged),"rejected width mutated serialized text or staged assets");
            Reject(()=>model.SetLaneWidth(lane,.99),"general width below one metre");
            Check(lane.Width==.75,"rejected width edit partially changed the lane");
            if(kind=="shared") {
                Reject(()=>model.SetVehicles(lane,false),"narrow shared lane access transition");
                Check(lane.Vehicles&&lane.Pedestrians&&lane.Width==.75,"rejected access change partially changed the shared lane");
            }
            if(kind=="tram") {
                Reject(()=>lane.SetTramsOnly(false),"narrow tram access transition");
                Check(lane.TramsOnly&&!lane.Vehicles,"rejected tram access change partially changed the lane");
            }
            model.SetLaneWidth(lane,1);model.Apply();model.ValidateSave();
            Check(lane.Width==1,"exactly one metre was not accepted for "+kind);
            Check(File.ReadAllText(draft.Source.Path)==draft.Source.Original,"width validation rewrote the authored source");
        }
        var dividerDraft=Draft(runtime,"roads",Divider(.5));var dividerModel=new RoadLayoutDraft(dividerDraft,cat);dividerDraft.Layout=dividerModel;var divider=dividerModel.Lanes[0];
        dividerModel.Apply();dividerModel.ValidateSave();
        Check(divider.Width==.5&&!dividerDraft.Dirty,"sub-metre divider was changed or rejected");
        string direction=divider.Direction;
        Reject(()=>dividerModel.SetPedestrians(divider,true),"sub-metre divider becoming a pedestrian lane");
        Check(!divider.Pedestrians&&divider.Direction==direction&&divider.Width==.5,"rejected divider access change partially changed it");
        Reject(()=>dividerModel.SetLaneWidth(divider,.009),"divider below 0.01 metre");
        Check(divider.Width==.5,"rejected divider width changed it");
        dividerModel.SetLaneWidth(divider,.01);dividerModel.Apply();dividerModel.ValidateSave();
        Console.WriteLine("PASS: non-divider lanes require at least one metre, authored narrow lanes open unchanged, rejected edits preserve state, and dividers retain the 0.01 metre minimum.");
    }
    internal static void RunCrossingSettingTests(string folder)
    {
        string runtime=LaneWidthFixture(Path.Combine(folder,"crossing-setting"));var catalogue=new RoadCatalogue(runtime);
        string sidewalk=Lane(1.8,false,true).Replace("$CROSSING NONE","$CROSSING PEDESTRIANS");
        string vehicle=Lane(4.6,true,false,"A_TO_B");
        string reverse=Lane(4.6,true,false,"B_TO_A");
        string divider=Divider(.5);
        RoadLayoutDraft Read(string lanes,string family="roads") {
            var draft=Draft(runtime,family,lanes);var model=new RoadLayoutDraft(draft,catalogue);draft.Layout=model;return model;
        }
        var defaults=Read(sidewalk+vehicle.Replace("$CROSSING NONE\n","")+reverse.Replace("$CROSSING NONE\n",""));
        Check(defaults.PedestrianCrossings,"missing crossing directives did not default to enabled");
        defaults.Apply();Check(!defaults.Draft.Dirty&&defaults.Draft.Text==defaults.Draft.Source.Original,"reading the crossing default rewrote the definition");
        string original=defaults.Draft.Source.Original;
        string saved=File.ReadAllText(defaults.Draft.SaveReview());
        // Review the same definition without lane normalization to isolate the crossing edit from other Save defaults.
        var baseline=new DefinitionDraft(defaults.Draft.Root,"roads",defaults.Draft.Source);
        string saveBaseline=File.ReadAllText(baseline.SaveReview());
        Check(RoadText.Tokens(saved).Count(t=>t.Key=="CROSSING"&&t.Value=="PEDESTRIANS")==3,"explicit Save did not persist missing crossing defaults");
        Check(saved.Replace("$CROSSING PEDESTRIANS\n","")==saveBaseline.Replace("$CROSSING PEDESTRIANS\n",""),"crossing default save changed unrelated lane data");
        Check(File.ReadAllText(defaults.Draft.Source.Path)==original&&!defaults.Draft.Dirty&&defaults.Draft.Text==original,"preparing a save mutated the source or opening draft");
        // Reopen the exact saved bytes in the isolated fixture, then save again.
        File.WriteAllText(defaults.Draft.Source.Path,saved);
        var reopenedDraft=new DefinitionDraft(defaults.Draft.Root,"roads",InfrastructureDefinitions.Parse(defaults.Draft.Source.Path,saved,"roads")!);
        var reopenedDefault=new RoadLayoutDraft(reopenedDraft,catalogue);reopenedDraft.Layout=reopenedDefault;
        reopenedDefault.Apply();
        Check(reopenedDefault.PedestrianCrossings&&!reopenedDraft.Dirty&&File.ReadAllText(reopenedDraft.SaveReview())==saved,"saved default did not survive reopen and an identical second save");
        string authored="; prefix\r\n  $LANE\r\n  $WIDTH 4.6\r\n  $SUPPORTS ROAD_VEHICLES\r\n  $FUTURE_LANE_TOKEN keep # comment\r\n  $LANE_ADD # end\r\n; suffix\r\n";
        string normalized=defaults.WithCrossingDefaults(authored);
        Check(normalized.Replace("  $CROSSING PEDESTRIANS\r\n","")==authored&&defaults.WithCrossingDefaults(normalized)==normalized,"crossing default normalization changed comments, indentation, line endings or repeated-save identity");
        var off=Read(sidewalk+vehicle.Replace("$CROSSING NONE","$CROSSING ROAD_VEHICLES")+reverse);
        Check(!off.PedestrianCrossings,"sidewalk crossing access overrode an explicit road opt-out");
        off.Apply();Check(!off.Draft.Dirty,"reading an explicit road opt-out changed the definition");
        Check(off.WithCrossingDefaults(authored)==authored,"save normalization enabled an explicitly disabled road");
        var mixed=Read(sidewalk+vehicle.Replace("$CROSSING NONE","$CROSSING ALL")+reverse);
        Check(!mixed.PedestrianCrossings,"one blocked travel lane did not disable the shared crossing setting");
        var model=Read(sidewalk+vehicle.Replace("$CROSSING NONE","$CROSSING ROAD_VEHICLES TRAMS\n$FUTURE_LANE_TOKEN preserve")+reverse+divider);
        foreach(bool enabled in new[]{true,false,true,false}) {
            model.PedestrianCrossings=enabled;model.Apply();
            string serialized=model.Draft.Text;
            var reopened=new RoadLayoutDraft(new DefinitionDraft(model.Draft.Root,"roads",model.Draft.Source){Text=serialized},catalogue);
            Check(reopened.PedestrianCrossings==enabled,"shared crossing selection changed after reopen");
            Check(reopened.Lanes[0].Pedestrians&&reopened.Crossing(reopened.Lanes[0]).Contains("PEDESTRIANS"),"road crossing toggle removed inherent sidewalk traversal");
            Check(reopened.Lanes[1].OtherCrossing.Contains("TRAMS")&&serialized.Contains("$FUTURE_LANE_TOKEN preserve"),"crossing edit lost another permission or unrelated lane token");
            foreach(var lane in reopened.Lanes.Where(l=>!l.Pedestrians))Check(reopened.Crossing(lane).Split(' ').Any(s=>s is "PEDESTRIANS" or "ALL")==enabled,"shared crossing setting did not cover every travel lane and divider");
            Check(RoadText.Tokens(serialized).Count(t=>t.Key=="CROSSING")==model.Lanes.Count,"crossing edit duplicated or lost lane directives");
            model.Apply();Check(model.Draft.Text==serialized,"repeated crossing apply rewrote the result");
        }
        var footpath=Read(sidewalk,"footpaths");
        Check(!footpath.ShowPedestrianCrossings&&!footpath.PedestrianCrossings,"road-wide crossing option leaked into footpaths");
        string pathText=footpath.WithCrossingDefaults(authored);
        Check(RoadText.Get(pathText,"DIRECTION")=="BOTH"&&RoadText.Get(pathText,"SUPPORTS")==RoadLayoutDraft.FootpathAccess
            &&RoadText.Get(pathText,"CROSSING")==RoadLayoutDraft.FootpathAccess,"fixed pedestrian and service vehicle permissions were lost");
        Check(pathText.Contains("$FUTURE_LANE_TOKEN keep # comment\r\n")&&footpath.WithCrossingDefaults(pathText)==pathText,"footpath normalization lost an extension or changed on a second save");
        var bridge=Read(vehicle+reverse,"road_bridges");
        Check(!bridge.ShowPedestrianCrossings&&!bridge.PedestrianCrossings,"road-wide crossing option leaked into bridges");
        string bridgeText=bridge.WithCrossingDefaults(authored);
        Check(bridgeText==authored.Replace("  $LANE_ADD","  $CROSSING NONE\r\n  $LANE_ADD") && bridge.WithCrossingDefaults(bridgeText)==bridgeText,
            "bridge save must make crossing restrictions explicit and preserve unrelated tokens");
        foreach(string lanes in new[]{Lane(4.6,true,true)+Lane(4.6,true,true),sidewalk+sidewalk}) {
            var shared=Read(lanes);
            Check(shared.ShowPedestrianCrossings&&!shared.CanEditPedestrianCrossings&&shared.EffectivePedestrianCrossings,"all-shared or pedestrian road hid the crossing column or offered an impossible opt-out");
            shared.Apply();Check(!shared.Draft.Dirty,"opening an inherently crossable road rewrote its crossing tokens");
        }
        var access=Read(sidewalk+vehicle);
        Check(!access.PedestrianCrossings&&access.CanEditPedestrianCrossings,"explicit opt-out fixture did not start editable");
        access.SetPedestrians(access.Lanes[1],true);access.Apply();
        Check(!access.CanEditPedestrianCrossings&&access.EffectivePedestrianCrossings&&!access.PedestrianCrossings,"inherent crossing did not override the display while retaining the prior opt-out");
        access.SetPedestrians(access.Lanes[1],false);access.Apply();
        Check(access.CanEditPedestrianCrossings&&!access.EffectivePedestrianCrossings,"removing shared access lost the prior crossing opt-out");
        Console.WriteLine("PASS: shared crossing controls respect inherent pedestrian access, default on only when absent, persist defaults on explicit Save, preserve other tokens, and save/reopen identically.");
    }
    private static void RunRoadIconSlots()
    {
        using var icon=new SKBitmap(96,96);
        using var canvas=new SKCanvas(icon);
        using var wide=new SKBitmap(92,46);
        using var square=new SKBitmap(46,46);
        using var tall=new SKBitmap(46,92);
        wide.Erase(SKColors.Red);square.Erase(SKColors.Green);tall.Erase(SKColors.Blue);
        canvas.Clear(SKColors.Transparent);
        RoadLayoutRenderer.DrawRoadOverlays(canvas,wide,square,tall);
        // Check the solid interiors and the clear gaps, allowing for half-pixel antialiasing.
        foreach(var (left,right,top,color) in new[]{(10.5f,30.5f,76,SKColors.Red),(38f,58f,66,SKColors.Green),(65.5f,85.5f,46,SKColors.Blue)}) {
            int x=(int)MathF.Ceiling(left);
            Check(icon.GetPixel(x,top)==color&&icon.GetPixel((int)right-1,84)==color,"road icon slot lost its width, aspect ratio or baseline");
            Check(icon.GetPixel((int)left-1,80).Alpha==0&&icon.GetPixel((int)MathF.Ceiling(right),80).Alpha==0&&
                icon.GetPixel(x,top-2).Alpha==0&&icon.GetPixel(x,86).Alpha==0,"road icon overlay escaped its slot");
        }
        canvas.Clear(SKColors.Transparent);
        RoadLayoutRenderer.DrawRoadOverlays(canvas,null,square,null);
        Check(icon.GetPixel(48,80)==SKColors.Green&&icon.GetPixel(22,80).Alpha==0&&icon.GetPixel(74,80).Alpha==0,"empty slots moved the middle overlay");
        Console.WriteLine("PASS: three 20 px road icon slots, proportional heights, 7.5 px gaps and bottom alignment.");
    }

    private static void CheckSignSlots(byte[] image,string label,string? left,string? middle,string? right)
    {
        using var icon=SKBitmap.Decode(image);
        foreach(var (x,expected) in new[]{(22,left),(48,middle),(74,right)}) {
            var actual=SignColours.FirstOrDefault(pair=>pair.Value==icon.GetPixel(x,74)).Key;
            Check(actual==expected,$"{label} at x={x} expected {expected??"empty"}, got {actual??"empty"}");
        }
    }

    private static void RunRoadSigns(string folder)
    {
        string runtime=Fixture(Path.Combine(folder,"road-signs"));
        var catalogue=new RoadCatalogue(runtime);
        using var renderer=new RoadLayoutRenderer();
        string cars=Lane(4.6,true,false,"A_TO_B"),reverse=Lane(4.6,true,false,"B_TO_A"),walk=Lane(1.8,false,true);
        string tram=cars.Replace("$LANE\n","$LANE_SPECIAL_TRAM\n").Replace("$SUPPORTS ROAD_VEHICLES","$SUPPORTS TRAMS");
        string steam=tram.Replace("$LANE_SPECIAL_TRAM\n","$LANE_SPECIAL_TRAM_UNWIRED\n");
        string trolley=cars.Replace("$LANE\n","$LANE_SPECIAL_TROLLEY\n").Replace("$SUPPORTS ROAD_VEHICLES","$SUPPORTS ROAD_VEHICLES TROLLEYBUSES");
        string Cross(string block)=>block.Replace("$CROSSING NONE","$CROSSING ALL");
        RoadLayoutDraft Verify(string family,string lanes,string? left,string? middle,string? right) {
            var draft=Draft(runtime,family,lanes);
            var model=draft.Layout=new RoadLayoutDraft(draft,catalogue);
            byte[] preview=renderer.Icon(model);
            CheckSignSlots(preview,family,left,middle,right);
            var exported=family=="road_bridges"?RoadLayoutRenderer.ExportBridgePreviews(draft,draft.Text,null)
                :RoadLayoutRenderer.ExportTopPreviews(draft,draft.Text,includeIcon:true);
            Check(preview.SequenceEqual(exported["icon.png"]),family+" preview and exported signs disagree");
            return model;
        }
        var highway=Verify("roads",cars+cars,"one_way","no_civilians",null);
        highway.GenerateIcon(renderer);
        highway.PedestrianCrossings=true;
        Check(highway.IconNeedsRefresh,"permitting crossings did not invalidate the highway signs");
        CheckSignSlots(renderer.Icon(highway),"crossings enabled",null,null,null);
        highway.PedestrianCrossings=false;
        Check(!highway.IconNeedsRefresh,"restoring the highway restriction left the icon stale");
        var single=Verify("roads",reverse,"one_way","no_civilians",null);
        Check(renderer.Icon(single).SequenceEqual(renderer.Icon(Verify("roads",cars,"one_way","no_civilians",null))),
            "one-lane highway arrow must follow construction direction");
        Check(single.Lanes[0].Direction=="B_TO_A","generating the icon rewrote the lane direction");
        Check(renderer.Icon(highway).SequenceEqual(renderer.Icon(Verify("roads",reverse+reverse,"one_way","no_civilians",null))),
            "all reversed lanes on a one-way road must follow construction direction");
        var mixed=Verify("roads",cars+reverse,null,"no_civilians",null);
        Check(!renderer.Icon(mixed).SequenceEqual(renderer.Icon(Verify("roads",reverse+cars,null,"no_civilians",null))),
            "two-way icon lost the authored lane directions");
        Verify("roads",Cross(cars),null,null,null);
        Verify("road_bridges",Cross(cars),"one_way","no_civilians",null);
        Verify("road_tunnels",Cross(cars),null,null,null);
        Verify("road_tunnels",cars.Replace("$CROSSING NONE\n",""),"one_way","no_civilians",null);
        Verify("roads",cars+Lane(4.6,true,false),null,"no_civilians",null);
        Verify("roads",Cross(tram),null,"tram_only","tram");
        Verify("roads",Cross(steam),null,"tram_unwired_only","tram_unwired");
        Verify("roads",Cross(tram+steam+reverse),null,null,"tram_both");
        Verify("roads",Cross(tram+steam),null,"tram_both_only","tram_both");
        Verify("roads",cars+walk,null,"pedestrians_allowed",null);
        Verify("roads",tram+steam+trolley+walk,null,"pedestrians_allowed","tram_trolley");
        foreach(string family in new[]{"roads","road_bridges","road_tunnels"}) {
            Verify(family,cars+reverse,null,"no_civilians",null);
            Verify(family,tram,"one_way","tram_only","tram");
            Verify(family,steam,"one_way","tram_unwired_only","tram_unwired");
            Verify(family,tram+steam,"one_way","tram_both_only","tram_both");
            Verify(family,trolley,"one_way","no_civilians","electric");
            Verify(family,tram+trolley,"one_way","no_civilians","tram_trolley");
            Verify(family,steam+walk,"no_cars","pedestrians_allowed","tram_unwired");
            Verify(family,steam+walk+cars,null,"pedestrians_allowed","tram_unwired");
            Verify(family,tram+walk+cars,null,"pedestrians_allowed","tram");
        }
        Console.WriteLine("PASS: fixed road, bridge and tunnel signs, crossings, tram-only and shared access, mixed transit and icon freshness.");
    }

    private static void RunBridgeIconSlots(string folder)
    {
        string runtime=Fixture(Path.Combine(folder,"bridge-icon-slots"));
        string stamp=Path.Combine(runtime,"opaque-stamp.png");
        File.WriteAllBytes(stamp,Png(SKColors.Blue));
        string tram=Lane(4.6,true,false,"A_TO_B").Replace("$LANE\n","$LANE_SPECIAL_TRAM_UNWIRED\n")
            .Replace("$SUPPORTS ROAD_VEHICLES","$SUPPORTS ROAD_VEHICLES TRAMS");
        string trolley=Lane(4.6,true,false,"B_TO_A").Replace("$LANE\n","$LANE_SPECIAL_TROLLEY\n")
            .Replace("$SUPPORTS ROAD_VEHICLES","$SUPPORTS ROAD_VEHICLES TROLLEYBUSES");
        var draft=Draft(runtime,"road_bridges",tram+trolley);
        var artwork=RoadLayoutRenderer.ExportBridgePreviews(draft,draft.Text,stamp);
        using var icon=SKBitmap.Decode(artwork["icon.png"]);
        Check(icon.GetPixel(22,74)==SKColors.Blue,"unused left slot obscured the bridge stamp");
        CheckSignSlots(artwork["icon.png"],"opaque bridge stamp",null,"no_civilians","tram_trolley");
        var plain=RoadLayoutRenderer.ExportBridgePreviews(draft,draft.Text,null);
        Check(artwork["preview_top.png"].SequenceEqual(plain["preview_top.png"]),"bridge stamp changed the top preview");
        var layout=new RoadLayoutDraft(draft,new RoadCatalogue(runtime)) {
            BridgeType=new RoadBridgePreset("bridge","Bridge",runtime,[],[],[],10,[],""){IconStamp=stamp}
        };
        using var renderer=new RoadLayoutRenderer();
        Check(renderer.Icon(layout).SequenceEqual(artwork["icon.png"]),"bridge editor and exported icon disagree on stamp order");
        Console.WriteLine("PASS: bridge icon overlays remain visible above an opaque stamp in the editor and export.");
        foreach(string family in new[]{"roads","road_bridges"}) {
            var ramp=Draft(runtime,family,tram);
            ramp.Text+="$IS_RAMP\n";
            var rampLayout=new RoadLayoutDraft(ramp,layout.Catalogue);
            byte[] original=ramp.LoadBare();
            Check(rampLayout.IconSigns==default&&renderer.Icon(rampLayout).SequenceEqual(original),
                family+" ramp preview changed the original icon");
            File.WriteAllBytes(Path.Combine(ramp.AssetFolder,ramp.BasicIconName),original);
            File.WriteAllBytes(Path.Combine(ramp.AssetFolder,"icon.png"),artwork["icon.png"]);
            Check(RoadLayoutRenderer.RenderStructure(ramp,ramp.Text).Icon.SequenceEqual(original)&&
                RoadLayoutRenderer.ExportTopPreviews(ramp,ramp.Text,true,stamp)["icon.png"].SequenceEqual(original),
                family+" ramp export must restore the clean icon without a stamp or signs");
            ramp.Text=ramp.Text.Replace("$IS_RAMP","# $IS_RAMP");
            Check(!ramp.UsesRoadIconBase&&rampLayout.IconSigns!=default,"commented ramp flag suppressed ordinary signs");
        }
        Console.WriteLine("PASS: ground and elevated ramps preserve authored icons without overlays.");
    }

    private static void RunUnwiredTrams(string folder)
    {
        string runtime=Fixture(Path.Combine(folder,"unwired-tram"));
        SeedUiPoles(runtime);
        var catalogue=new RoadCatalogue(runtime);
        var pole=catalogue.Props.Single(p=>p.Type=="tram");
        pole.Phases.Add(new("SOVIET_CONSTRUCTION_WIRE_LAYING","SEGMENT_LENGTH",4,"wire",new(){{"workers",11}}));
        const string prop="$MESH\n$MODEL seat.nmf\n$MATERIAL seat.mtl\n$POSITION RIGHT\n$ROTATION 60\n$DISTANCE 8\n$START_SPACING 1\n$MESH_ADD\n";
        string wired=Lane(5.25,true,false,"B_TO_A").Replace("$LANE\n","$LANE_SPECIAL_TRAM\n")
            .Replace("$SUPPORTS ROAD_VEHICLES","$SUPPORTS TRAMS")
            .Replace("$LANE_ADD","$POLE_MODEL "+pole.Id+"\n$POLE_MATERIAL legacy.mtl\n$WIRES_TEXTURE wire.dds\n"+
                "$POSITION LEFT\n$ROTATION 90\n$DISTANCE 21\n$START_SPACING 3\n"+prop+"$LANE_ADD");
        var draft=Draft(runtime,"roads",wired);
        var layout=draft.Layout=new RoadLayoutDraft(draft,catalogue);
        var lane=layout.Lanes.Single();
        using var renderer=new RoadLayoutRenderer();
        byte[] tracks=renderer.LanePreview(layout,0);
        Check(lane.TramsOnly&&layout.PoleFor(lane)==pole&&layout.Recipe().Any(p=>p.Role=="wire"),"wired tram fixture lost its pole or wire cost");
        lane.SetSpecial(RoadLane.UnwiredTram);layout.Apply();
        Check(lane.TramsOnly&&lane.IsTram&&!lane.HasOverhead&&lane.Pole==""&&layout.PoleFor(lane)==null,"removing wires changed access or retained a pole");
        Check(tracks.SequenceEqual(renderer.LanePreview(layout,0)),"unwired tram lost its rail overlay");
        CheckSignSlots(renderer.Icon(layout),"unwired tram conversion","one_way","tram_unwired_only","tram_unwired");
        var recipe=layout.Recipe();
        Check(recipe.Single(p=>p.Role=="rails").Cost["workers"]==3&&recipe.All(p=>p.Role!="wire"),"unwired recipe must charge one rail overlay without a pole or wire");
        string saved=File.ReadAllText(draft.SaveReview());
        Check(saved.Contains("$SUBCATEGORY_TRAM_UNWIRED\n")&&saved.Contains("$LANE_SPECIAL_TRAM_UNWIRED\n")&&
            RoadText.Get(saved,"SUPPORTS")=="TRAMS"&&RoadText.Get(saved,"CROSSING")=="ROAD_VEHICLES","unwired tram classification or access was lost on export");
        string block=saved.Split("$LANE_ADD")[0];
        Check(block.Contains(prop)&&!RoadText.Tokens(block.Replace(prop,"")).Any(t=>t.Key is "POLE_MODEL" or "POLE_MATERIAL" or "WIRES_TEXTURE" or "POSITION" or "ROTATION" or "DISTANCE" or "START_SPACING"),
            "unwiring left lane placement directives behind or removed a nested object's own placement");
        Check(saved.Contains("$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING")&&!saved.Contains("$PHASE SOVIET_CONSTRUCTION_WIRE_LAYING"),"saved recipe lost rails or retained wires");
        Check(File.ReadAllText(draft.Source.Path)==draft.Source.Original,"tram review export changed the source");
        var reopened=new DefinitionDraft(draft.Root,"roads",InfrastructureDefinitions.Parse(draft.Source.Path,saved,"roads")!);
        var road=reopened.Layout=new RoadLayoutDraft(reopened,catalogue);
        var first=road.Lanes.Single();
        Check(!reopened.Dirty&&first.Special==RoadLane.UnwiredTram&&first.TramsOnly&&first.ExtensionLaneToken==null&&
            first.Width==5.25&&first.Direction=="B_TO_A"&&first.Surface==lane.Surface,"unwired lane did not reopen intact");
        var bridge=new RoadBridgePreset("bridge","Bridge",runtime,[],[],[],10,[],"");
        Check(MatchingBridge.CompatibilityIssues(road,bridge).Count==1&&MatchingBridge.CompatibilityIssues(road,bridge with {CanCarryTramsAndTrolleys=true}).Count==0,
            "unwired tracks bypassed the matching bridge tram capability check");
        first.SetTramsOnly(false);road.Apply();
        Check(RoadText.Get(reopened.Text,"SUPPORTS")=="ROAD_VEHICLES TRAMS"&&road.AutomaticSubcategory=="SUBCATEGORY_TRAM_UNWIRED","mixed road and tram access requires tracks without electrification");
        var filters=InfrastructureFilters.Values(InfrastructureDefinitions.Parse(draft.Source.Path,reopened.Text,"roads")!,"roads");
        Check(filters["Tram"]=="Supported"&&filters["Vehicle lanes"]=="1"&&filters["Direction"]=="One-way","mixed unwired lane missing from road filters");
        var other=road.AddDefaultLane();road.SetVehicles(other,true);
        foreach(string type in new[]{"tram","trolley"}) {
            other.SetSpecial(type);road.SelectPole(other,catalogue.Props.Single(p=>p.Type==type).Id);road.Apply();
            Check(road.AutomaticSubcategory=="SUBCATEGORY_ELECTRIC"&&reopened.Flag("SUBCATEGORY_")=="SUBCATEGORY_ELECTRIC","wired lane did not take priority over unwired tracks");
        }
        other.SetSpecial("none");road.Apply();
        Check(reopened.Flag("SUBCATEGORY_")=="SUBCATEGORY_TRAM_UNWIRED","removing the last overhead line left the road electric");
        Console.WriteLine("PASS: unwired tram conversion, review export and reopen, nested prop placement, rail costs, crossing, mixed access, classification and matching bridges.");
    }

    private static void RunUnwiredTramUi(string output)
    {
        string runtime=Fixture(Path.Combine(output,"unwired-tram-ui"));
        SeedUiPoles(runtime);
        var draft=Draft(runtime,"roads",Lane(4.6,true,false,"B_TO_A"));
        var layout=draft.Layout=new RoadLayoutDraft(draft,new RoadCatalogue(runtime));
        using var editor=new RoadLayoutEditor(layout,()=>{},()=>{},(_,_)=>Task.FromResult<string?>(null),externalPreview:true);
        var window=new Window{Width=1280,Height=208,Content=editor,Background=Brushes.Beige};
        window.Show();Dispatcher.UIThread.RunJobs();
        try {
            T Find<T>(string name) where T:Control=>editor.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
            void Type(int index){Find<ComboBox>("LaneType1").SelectedIndex=index;Dispatcher.UIThread.RunJobs();}
            editor.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="+ Add lane").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Type(4);
            var lane=layout.Lanes[1];
            Check(!window.OwnedWindows.Any()&&lane.Special==RoadLane.UnwiredTram&&lane.Vehicles&&lane.Direction=="A_TO_B"&&
                Find<CheckBox>("LaneTramsOnly1").IsEnabled&&!Find<Button>("LanePoles1").IsEnabled,"unwired selection requested poles or failed to enable tram access");
            Find<CheckBox>("LaneTramsOnly1").IsChecked=true;Dispatcher.UIThread.RunJobs();
            Check(lane.TramsOnly&&RoadAccessIcons.Allowed(lane).SequenceEqual(["Trams"]),"unwired trams-only control did not clear car access");
            Type(1);AcceptPolePicker(window);
            Check(lane.TramsOnly&&lane.HasOverhead&&layout.PoleFor(lane)!=null,"adding wires lost tram-only access or failed to select a pole");
            Type(4);
            Check(lane.TramsOnly&&!lane.HasOverhead&&Find<ComboBox>("LaneType1").SelectedIndex==4&&
                draft.Text.Contains("$LANE_SPECIAL_TRAM_UNWIRED")&&!draft.Text.Contains("$POLE_MODEL"),"removing wires via the Type dropdown lost access or retained the pole");
            Find<ComboBox>("LaneType0").SelectedIndex=1;Dispatcher.UIThread.RunJobs();AcceptPolePicker(window);
            Check(Find<ComboBox>("LaneType0").SelectedItem as string=="Electrified tram lane"&&
                Find<ComboBox>("LaneType1").SelectedItem as string=="Tram lane","tram lane labels are ambiguous");
            PathIcon TramIcon(int index)=>Find<CheckBox>("LaneTramsOnly"+index).GetVisualDescendants().OfType<PathIcon>().Single();
            Check(TramIcon(0).Bounds.Size==TramIcon(1).Bounds.Size&&TramIcon(0).Data!.Bounds!=TramIcon(1).Data!.Bounds,
                "tram buttons should have the same size and distinct glyphs");
            using var image=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1280,208),new Vector(96,96));
            image.Render(window);image.Save(Path.Combine(output,"unwired-tram.png"));
        } finally {window.Close();}
        Console.WriteLine("PASS: compact lane table adds an unwired tram lane and keeps tram-only access while changing electrification.");
    }

    internal static void Run(string folder)
    {
        RunRoadIconSlots();
        RunRoadSigns(folder);
        RunBridgeIconSlots(folder);
        RunUnwiredTrams(folder);
        RainAndMarkingFlags(folder);
        RunLaneWidthTests(folder);
        RunCrossingSettingTests(folder);
        PropCatalogueRoundtrip(folder);
        string runtime=Fixture(Path.Combine(folder,"road-layout"));var cat=new RoadCatalogue(runtime);
        var draft=Draft(runtime,"roads",Lane(1.8,false,true)+Lane(4.6,true,false,"A_TO_B")+Lane(4.6,true,false,"B_TO_A")+Divider(1.5));
        var model=new RoadLayoutDraft(draft,cat);draft.Layout=model;
        Check(!draft.Dirty&&model.Lanes.Count==4,"initial state dirty or wrong lane count");
        model.Outside="yellow";model.LaneLines="white";model.Apply();
        Check(draft.Text.Split("$ADD_LINES YELLOW_SOLID").Length==3&&draft.Text.Split("$ADD_LINES WHITE_DASHED").Length==2,"marking boundaries");
        Check(draft.Text.IndexOf("$ADD_LINES YELLOW_SOLID")<draft.Text.IndexOf("$LANE\n"),"outside line did not include sidewalk");
        var divider=model.Lanes[3];
        foreach(var test in new[]{(false,false,"NONE"),(true,false,"ROAD_VEHICLES"),(false,true,"PEDESTRIANS"),(true,true,"ALL")}) {divider.Junctions=test.Item1;model.PedestrianCrossings=test.Item2;Check(model.Crossing(divider)==test.Item3,"divider crossing table");}
        divider.Junctions=false;model.PedestrianCrossings=false;model.Outside="none";model.LaneLines="none";model.Apply();Check(draft.Text==draft.Source.Original&&!draft.Dirty,"reverting choices did not restore exact original");
        model.SetVehicles(model.Lanes[0],true);Check(model.Lanes[0].Width==4.6,"vehicle width not fixed");model.SetVehicles(model.Lanes[0],false);model.Lanes[0].Width=1.8;
        // Fixture values are independent of live catalogue prices. Verify the
        // contribution rules, not merged phase labels or a fixed resource total.
        double Workers(IEnumerable<RoadPhase> phases)=>phases.Sum(p=>p.Cost.GetValueOrDefault("workers"));
        double surfaceCost=model.Lanes.Sum(l=>Workers(cat.Surfaces.Single(s=>s.Id==l.Surface).Phases)*l.Width);
        double sharedCost=Workers(cat.Specials["lights"].Phases);
        double LaneCost(string special)=>Workers(cat.Specials[special].Phases.Where(p=>!p.Role.Contains("footings",StringComparison.OrdinalIgnoreCase)));
        void ExpectedCost(double expected,string reason)=>Check(Math.Abs(Workers(model.Recipe())-expected)<.000001,reason);
        ExpectedCost(surfaceCost,"surface cost must scale with lane width");
        model.SetLight("LEFT",true);ExpectedCost(surfaceCost+sharedCost,"one lighting row needs shared footings");
        model.SetLight("RIGHT",true);ExpectedCost(surfaceCost+sharedCost,"additional lighting duplicated shared footings");
        model.Lanes[1].Special="tram";ExpectedCost(surfaceCost+sharedCost+LaneCost("tram"),"tram must share existing footings");
        model.Lanes[2].Special="tram";ExpectedCost(surfaceCost+sharedCost+2*LaneCost("tram"),"second tram must add rails only");
        var steel=model.Recipe().Where(p=>p.Token=="SOVIET_CONSTRUCTION_STEEL_LAYING").ToArray();
        Check(steel.Length==1,"compatible steel-laying phases were not consolidated");
        model.SetLight("LEFT",false);model.SetLight("RIGHT",false);ExpectedCost(surfaceCost+2*LaneCost("tram"),"removed lights left a base contribution although no pole was selected");
        model.Lanes[2].Special="trolley";model.SetLight("LEFT",true);model.SetLight("RIGHT",true);model.Apply();
        ExpectedCost(surfaceCost+sharedCost+LaneCost("tram")+LaneCost("trolley"),"mixed tram/trolley/light costs");
        Check(draft.Text.Contains("$RENDER_CHANNEL 2")&&draft.Text.Contains("$SHOW 1")&&draft.Text.Contains("$MESH\n$MODEL barrier.nmf"),"channels or unrelated mesh lost");
        string prior=draft.Text;model.Apply();Check(prior==draft.Text,"repeated apply accumulated changes");
        draft.Set("MAX_DRIVING_SPEED","90");draft.Set("COST_BUILD_MODIFY","1.5");model.LaneLines="white";model.Apply();Check(draft.Get("MAX_DRIVING_SPEED")=="90"&&draft.Get("COST_BUILD_MODIFY")=="1.5","scalar edit lost");
        using(var renderer=new RoadLayoutRenderer()) {
            byte[] before=renderer.Preview(model);model.Lanes[1].Direction="B_TO_A";byte[] after=renderer.Preview(model);Check(!before.SequenceEqual(after),"directions did not change preview");
            draft.GeneratedLayoutIcon=renderer.Icon(model);using var png=SKBitmap.Decode(draft.GeneratedLayoutIcon);Check(png.Width==96&&png.Height==96&&png.GetPixel(0,0).Alpha==0,"generated icon format/padding");
        }
        model.Apply();string saved=draft.SaveReview();Check(File.ReadAllText(draft.Source.Path)==draft.Source.Original,"review export changed source");
        string exported=File.ReadAllText(saved);string icon=RoadText.Get(exported,"ICON")!;Check(File.Exists(Path.Combine(Path.GetDirectoryName(saved)!,icon)),"generated icon not saved");Check(!Directory.EnumerateFiles(Path.GetDirectoryName(saved)!,"*icon_basic*").Any(),"generated basic icon written");
        foreach(var asset in draft.LayoutAssets.Where(p=>!p.Key.EndsWith(".mtl")))Check(Directory.EnumerateFiles(Path.GetDirectoryName(saved)!).Any(p=>File.ReadAllBytes(p).SequenceEqual(asset.Value)),"review asset missing");
        var pathDraft=Draft(runtime,"footpaths",Lane(3,false,true));var path=new RoadLayoutDraft(pathDraft,cat);pathDraft.Layout=path;path.SetLight("LEFT",true);path.SetLight("RIGHT",true);path.Apply();Check(path.Lights.Count==1&&path.Lights[0].Position=="RIGHT"&&pathDraft.Text.Contains("$LIGHT_MODEL "+path.Lights[0].CatalogueId+"\n")&&!pathDraft.Text.Contains("$LAMP\n"),"footpath lighting restrictions");
        var bridgeDraft=Draft(runtime,"road_bridges",Lane(4.6,true,false)+Lane(4.6,true,false));
        // The geometry fixture uses a minimal synthetic mesh. Supply its
        // catalogue price independently of the definition's stale steel cost.
        cat.Bridges.Add(new("bridge","Bridge",bridgeDraft.AssetFolder,
            new(){{"PRIMARY_MODEL","bridge.nmf"}},new(),new(),10,
            [new("SOVIET_CONSTRUCTION_STEEL_LAYING","BRIDGE_PILLAR_QUANTITY",null,"",new(){{"steel",3}})],""));
        var bridge=new RoadLayoutDraft(bridgeDraft,cat);bridgeDraft.Layout=bridge;
        bridge.Outside="white";bridge.BridgeWidth=9;bridge.Apply();Reject(bridge.ValidateSave,"undersized bridge");
        bridge.BridgeWidth=bridge.RequiredBridgeWidth;bridge.Apply();Check(Math.Abs(bridge.BridgeWidth-9.2)<.0001,"full usable deck must fit both 4.6 metre lanes");
        string pillar=RoadText.Get(bridgeDraft.Text,"PILLAR_MODEL")!;Check(Math.Abs(NmfDimensions.Parse(bridgeDraft.LayoutAssets[pillar]).Width-2.76)<.0001,"pillar not scaled by deck factor");Check(bridgeDraft.Get("PILLAR_DISTANCE")=="17","basic pillar setting reset");
        // This synthetic fixture tests geometry/export, not native asset admission.
        // DefinitionSaveTests covers parser-backed bridge saves with real assets.
        Check(bridge.Recipe().Any(p=>p.Basis=="BRIDGE_PILLAR_QUANTITY")&&!bridge.ShowPedestrianCrossings,"bridge basis/pedestrian toggle");bridge.ValidateSave();bridgeDraft.SaveReview();
        Console.WriteLine("PASS: road layout import/revert, lane width/access, markings, crossings, shared phase costs, channel output, staged assets/icons, footpath lights and bridge geometry/cost bases.");
    }
    internal static int RunFocusedUi(string[] args)
    {
        try {
            string output=Path.GetFullPath(Program.Argument(args,"--output")??throw new ArgumentException("--output required"));Directory.CreateDirectory(output);
            SelfTests.SuppressSteamRefresh=true;SelfTests.SuppressRemoteFeeds=true;
            Program.BuildApp().UseHeadless(new Avalonia.Headless.AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).SetupWithoutStarting();
            RunRoadIconSlots();
            RunRoadSigns(output);
            RunBridgeIconSlots(output);
            RunUnwiredTrams(output);
            RunUnwiredTramUi(output);
            if(args.Contains("--tram-unwired-only"))return 0;
            RunLaneWidthTests(output);
            RunCrossingSettingTests(output);
            PropCatalogueRoundtrip(output);
            RunMarkingRendering(output);
            RunLightingRendering(output);
            RunLightPicker(output,Program.Argument(args,"--runtime-root"));
            RunDividerChanges(output);
            RunUi(output);
            InfrastructureEditTests.RunUi(output);
            InfrastructureDefinitionTests.RunUi(output);
            if(Program.Argument(args,"--runtime-root") is string runtime)RenderInstalled(runtime,output);
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    private static void RunMarkingRendering(string output)
    {
        string runtime=Fixture(Path.Combine(output,"marking-render"));var catalogue=new RoadCatalogue(runtime);
        Check(catalogue.DirectionArrowPreview.EndsWith("direction_arrow.png")&&!catalogue.Markings.ContainsKey("direction_arrow"),"tokenless arrow preview missing or treated as a boundary token");
        var draft=Draft(runtime,"roads",Lane(4.6,true,false,"A_TO_B"));var model=new RoadLayoutDraft(draft,catalogue);draft.Layout=model;
        using var renderer=new RoadLayoutRenderer();
        using var up=SKBitmap.Decode(renderer.Preview(model,168,360));
        Check(up.GetPixel(60,110)==SKColors.Lime&&up.GetPixel(60,250)==SKColors.Gray,"forward arrow PNG shape/placement");
        byte[] upIcon=renderer.Icon(model);using var icon=SKBitmap.Decode(upIcon);Check(HasColor(icon,SKColors.Lime),"arrow PNG missing from generated icon");
        model.Lanes[0].Direction="B_TO_A";
        using var down=SKBitmap.Decode(renderer.Preview(model,168,360));
        Check(down.GetPixel(60,250)==SKColors.Lime&&down.GetPixel(60,110)==SKColors.Gray,"reverse arrow PNG orientation");
        Check(upIcon.SequenceEqual(renderer.Icon(model)),"one-way icon did not follow construction direction");
        model.Lanes[0].Direction="NONE";
        using var none=SKBitmap.Decode(renderer.Preview(model,168,360));Check(!HasColor(none,SKColors.Lime),"directionless lane has arrows");
        model.Lanes.Add(new RoadLane{Width=4.6,Vehicles=true,Direction="NONE",Surface=model.Lanes[0].Surface});
        foreach(var (name,color) in new[]{("white",SKColors.Cyan),("yellow",SKColors.Magenta)}) {
            model.Outside=name;model.LaneLines=name;
            using var lines=SKBitmap.Decode(renderer.Preview(model,320,360));
            Check(lines.GetPixel(8,90)==color&&lines.GetPixel(312,90)==color,"outside solid PNG not at both outer edges");
            Check(lines.GetPixel(160,50)==color&&lines.GetPixel(160,90)==SKColors.Gray,"lane PNG dash pattern lost");
            // Rotated subpixel lines blend with the road at icon size; check their tint.
            using var lineIcon=SKBitmap.Decode(renderer.Icon(model));
            Check(lineIcon.Pixels.Any(p=>name=="white"?p.Green>p.Red+20&&p.Blue>p.Red+20:p.Red>p.Green+20&&p.Blue>p.Green+20),"line PNG missing from generated icon");
        }
        model.Outside=model.LaneLines="none";
        using var clear=SKBitmap.Decode(renderer.Preview(model,320,360));Check(!HasColor(clear,SKColors.Magenta)&&!HasColor(clear,SKColors.Cyan),"None did not remove PNG markings");
        Console.WriteLine("PASS: catalogue PNG arrows in preview/icons, reversed orientation, tokenless asset loading, both line colours, solid edges and dashed lane boundaries, None.");
        static bool HasColor(SKBitmap bitmap,SKColor color)=>bitmap.Pixels.Contains(color);
    }
    private static void RunLightingRendering(string output)
    {
        string runtime=Fixture(Path.Combine(output,"lighting-render"));var catalogue=new RoadCatalogue(runtime);
        foreach(string family in new[]{"roads","footpaths","road_bridges"}) {
            var draft=Draft(runtime,family,Lane(4.6,family!="footpaths",true,"NONE"));
            var model=new RoadLayoutDraft(draft,catalogue);draft.Layout=model;
            using var renderer=new RoadLayoutRenderer();
            foreach(string position in family=="footpaths"?new[]{"LEFT","RIGHT"}:new[]{"LEFT","CENTER","RIGHT"}) {
                model.Lights.Clear();byte[] unlit=renderer.Preview(model,320,360);
                byte[]? unlitIcon=model.IsGroundFootpath?null:renderer.Icon(model);
                model.SetLight(position,true);model.Lights[0].Offset=0;
                using var lit=SKBitmap.Decode(renderer.Preview(model,320,360));
                int x=position=="LEFT"?8:position=="RIGHT"?312:160;
                Check(lit.Pixels.Contains(SKColors.OrangeRed),"light PNG missing: "+family+" "+position);
                Check(Enumerable.Range(0,lit.Height).Any(y=>lit.GetPixel(x,y)==SKColors.OrangeRed),"light PNG row in wrong position: "+position);
                using var baseline=SKBitmap.Decode(unlit);
                Check(lit.GetPixel(x,200)==baseline.GetPixel(x,200),"light PNG transparent gap or repeat spacing lost");
                model.Lights[0].Offset=1;
                using var offset=SKBitmap.Decode(renderer.Preview(model,320,360));
                int shifted=x+(position=="RIGHT"?-66:66);
                Check(Enumerable.Range(0,offset.Height).Any(y=>offset.GetPixel(shifted,y)==SKColors.OrangeRed),"light row offset not applied");
                if(unlitIcon!=null)Check(!unlitIcon.SequenceEqual(renderer.Icon(model)),"light PNG missing from generated icon: "+family+" "+position);
                model.SetLight(position,false);
                Check(unlit.SequenceEqual(renderer.Preview(model,320,360))&&(unlitIcon==null||unlitIcon.SequenceEqual(renderer.Icon(model))),"disabling lights retained the preview overlay");
            }
        }
        Console.WriteLine("PASS: catalogue lighting in layout previews and generated road and bridge icons, with row offsets, transparent gaps and removal.");
    }
    internal static void RunUi(string output)
    {
        string game=Path.Combine(output,"road-ui-"+Guid.NewGuid().ToString("N")),runtime=Fixture(game);SeedUiPoles(runtime);var cat=new RoadCatalogue(runtime);
        foreach(string family in new[]{"roads","footpaths","road_bridges"}) {
            var draft=Draft(runtime,family,family=="footpaths"?Lane(3,false,true):Lane(1.8,false,true)+Lane(4.6,true,false,"A_TO_B")+Lane(4.6,true,false,"B_TO_A")+Divider(.8));
            var model=new RoadLayoutDraft(draft,cat);draft.Layout=model;
            using var editor=new RoadLayoutEditor(model,()=>{},()=>{},(_,_)=>Task.FromResult<string?>(null));
            if(model.IsGroundFootpath)editor.CaptureFootpathIcon=()=>Task.FromResult(Png(SKColors.Lime));
            var window=new Window{Width=1000,Height=850,Content=new ScrollViewer{Content=editor},Background=Brushes.Beige};window.Show();Dispatcher.UIThread.RunJobs();
            try {
                Check(!draft.Dirty,"UI initialization dirtied draft");
                Check(!model.IconNeedsRefresh,"opening a road incorrectly marks its icon outdated");
                T Find<T>(string name) where T:Control=>editor.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
                void Press(string name){Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();AcceptPolePicker(window);}
                RoadLaneDialog OpenLaneDialog(){editor.GetVisualDescendants().OfType<Button>().Single(b=>b.Content?.ToString()=="+ Add lane").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();return window.OwnedWindows.OfType<RoadLaneDialog>().Single();}
                T InDialog<T>(Window dialog,string name) where T:Control=>dialog.GetVisualDescendants().OfType<T>().Single(c=>c.Name==name);
                void DialogPress(Window dialog,string name){InDialog<Button>(dialog,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();AcceptPolePicker(window);}
                var numeric=Find<NumericUpDown>("LaneWidth0");string? numericText=numeric.Text;numeric.Text="invalid";Dispatcher.UIThread.RunJobs();Reject(()=>model.ValidateSave(),"invalid visible width");numeric.Text=numericText;Dispatcher.UIThread.RunJobs();Check(!draft.Dirty,"restored number remains dirty");
                if(family=="footpaths") {
                    Check(Find<Canvas>("LaneAccessIcons").Children.Count==0,"footpath access icons exposed");
                    Check(!editor.GetVisualDescendants().OfType<Button>().Any(b=>b.Content?.ToString()=="+ Add lane"),"footpath Add lane exposed");Find<Button>("LightsRIGHT").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();var lightPicker=window.OwnedWindows.OfType<RoadLightDialog>().Single();lightPicker.GetVisualDescendants().OfType<Button>().Single(b=>b.Name=="LightPreset_side").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();Check(model.Lights.Count==1&&model.Lights[0].Position=="RIGHT","footpath light selector");
                } else {
                    Check(Find<Canvas>("LaneAccessIcons").Children.Count==3,"access badges missing or shown on divider");
                    var vehicleBadge=Find<StackPanel>("LaneAccess1").Children.OfType<Border>().Single();Check(ToolTip.GetTip(vehicleBadge)?.ToString()=="Road vehicles: all road vehicles.","road vehicle tooltip unclear");
                    var canceled=OpenLaneDialog();DialogPress(canceled,"NewLaneTypeOption3");InDialog<NumericUpDown>(canceled,"NewLaneWidth").Value=2.5m;DialogPress(canceled,"CancelNewLane");
                    Check(model.Lanes.Count==4&&!draft.Dirty,"canceling new lane changed the layout");
                    var closed=OpenLaneDialog();DialogPress(closed,"NewLaneTypeOption1");closed.Close();Dispatcher.UIThread.RunJobs();Check(model.Lanes.Count==4&&!draft.Dirty,"closing new lane changed the layout");
                    Check(!editor.GetVisualDescendants().Any(c=>c.Name is "LaneVehicles3" or "LanePedestrians3"),"divider access controls exposed");
                    Check(Find<Grid>("LaneDirection1").Children.Count==2,"direction must have two buttons");
                    Check(Find<Avalonia.Controls.Primitives.ToggleButton>("LaneDirection1Option0").IsChecked==true,"current direction not selected");
                    foreach(string name in new[]{"OutsideLines","LaneLines"}) {
                        Press(name+"None");Check((name=="OutsideLines"?model.Outside:model.LaneLines)=="none","marking None did not apply");
                        foreach(int type in new[]{0,1}) {
                            Find<ComboBox>(name+"Type").SelectedIndex=type;Dispatcher.UIThread.RunJobs();
                            foreach(int colour in new[]{0,1}){Find<ComboBox>(name+"Colour").SelectedIndex=colour;Dispatcher.UIThread.RunJobs();}
                            string style=cat.Markings.Values.Select(m=>m.Style).Distinct().ElementAt(type);
                            Check((name=="OutsideLines"?model.OutsideStyle:model.LaneLineStyle)==style,"marking type did not apply");
                        }
                    }
                    model.OutsideStyle="dashed";model.LaneLineStyle="solid";model.Apply();
                    var markingDraft=new DefinitionDraft(draft.Root,family,InfrastructureDefinitions.Parse(draft.Source.Path,draft.Text,family)!);
                    var markingReopen=new RoadLayoutDraft(markingDraft,cat);
                    Check(markingReopen.OutsideStyle=="dashed"&&markingReopen.LaneLineStyle=="solid","marking styles changed on reopening");
                    Press("LaneDirection1Option1");Check(model.Lanes[1].Direction=="B_TO_A","reverse button not applied");
                    Press("LaneDirection1Option0");Check(model.Lanes[1].Direction=="A_TO_B","forward button not applied");
                    string beforePole=draft.Text;
                    Find<Button>("LaneSpecial1Option0").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
                    var cancelledPole=window.OwnedWindows.OfType<RoadPoleDialog>().Single();
                    InDialog<Button>(cancelledPole,"PoleRight").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    InDialog<Button>(cancelledPole,"CancelPolePicker").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();
                    Check(model.Lanes[1].Special=="none"&&draft.Text==beforePole,"cancelled pole picker changed lane");
                    Press("LaneSpecial1Option0");Check(model.Lanes[1].Special=="tram"&&model.Lanes[1].PolePosition=="RIGHT"&&model.Lanes[1].PoleRotation==180,"tram selection/placement not applied");
                    Find<CheckBox>("LanePedestrians1").IsChecked=true;Dispatcher.UIThread.RunJobs();
                    Press("LaneTramsOnly1Option0");Check(model.Lanes[1].TramsOnly&&!model.Lanes[1].Vehicles&&!model.Lanes[1].Pedestrians&&model.Lanes[1].Direction=="A_TO_B","trams-only permissions/direction incorrect");
                    Check(Find<StackPanel>("LaneAccess1").Children.Count==1&&ToolTip.GetTip(Find<StackPanel>("LaneAccess1").Children[0])?.ToString()?.StartsWith("Trams: only trams.")==true,"access badge did not update to trams only");
                    if(model.Bridge){model.BridgeWidth=model.RequiredBridgeWidth;model.Apply();}
                    string tramExport=draft.SaveReview(),tramText=File.ReadAllText(tramExport);
                    var tramBlock=System.Text.RegularExpressions.Regex.Matches(tramText,@"(?ms)^\$LANE(?:_SPECIAL_[A-Z_]+)?\s*\n.*?^\$LANE_ADD")[1].Value;
                    Check(RoadText.Get(tramBlock,"SUPPORTS")=="TRAMS"&&(RoadText.Get(tramBlock,"CROSSING")??"").Split(' ').Contains("ROAD_VEHICLES"),"trams-only export lacks exact supports or required road crossing");
                    Check(File.ReadAllText(draft.Source.Path)==draft.Source.Original,"tram export overwrote live definition");
                    var reloadedDraft=new DefinitionDraft(Path.Combine(runtime,"config/infrastructure"),family,InfrastructureDefinitions.Parse(draft.Source.Path,tramText,family)!);var reloaded=new RoadLayoutDraft(reloadedDraft,cat);reloadedDraft.Layout=reloaded;
                    Check(reloaded.Lanes[1].TramsOnly&&!reloadedDraft.Dirty,"trams-only state did not reopen cleanly");
                    using(var capture=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1000,850),new Vector(96,96))){capture.Render(window);capture.Save(Path.Combine(output,"trams-only-"+family+".png"));}
                    Press("LaneTramsOnly1Option0");Check(model.Lanes[1].Vehicles&&model.Lanes[1].Special=="tram"&&!model.Lanes[1].TramsOnly,"turning off trams-only did not restore road vehicles");
                    Press("LaneTramsOnly1Option0");
                    Press("LaneSpecial1Option1");Check(model.Lanes[1].Special=="trolley"&&Find<Avalonia.Controls.Primitives.ToggleButton>("LaneSpecial1Option0").IsChecked==false,"support buttons not exclusive");
                    Check(model.Lanes[1].Vehicles&&!editor.GetVisualDescendants().Any(c=>c.Name=="LaneTramsOnly1"),"trolley retained trams-only state");
                    Press("LaneSpecial1Option1");Check(model.Lanes[1].Special=="none","support could not be disabled");
                    Press("LaneSpecial1Option0");Press("LaneTramsOnly1Option0");Press("LaneSpecial1Option0");Check(model.Lanes[1].Vehicles&&model.Lanes[1].Special=="none","removing tram support stranded the lane");
                    Check(!Find<NumericUpDown>("LaneWidth1").IsEnabled,"vehicle width not locked");
                    for(int kind=0;kind<4;kind++) {
                        int count=model.Lanes.Count;string before=draft.Text;var dialog=OpenLaneDialog();DialogPress(dialog,"NewLaneTypeOption"+kind);
                        var newWidth=InDialog<NumericUpDown>(dialog,"NewLaneWidth");Check(newWidth.IsEnabled==(kind>=2),"new lane width lock incorrect");
                        Check(newWidth.Minimum==(kind==3 ? .01m : 1m),"new lane minimum width does not match its type");
                        decimal chosenWidth=kind==3 ? .5m : 1m;
                        if(kind>=2){newWidth.Text="invalid";DialogPress(dialog,"ConfirmNewLane");Check(dialog.IsVisible&&model.Lanes.Count==count,"invalid new lane accepted");if(kind==2){newWidth.Text=.99m.ToString(System.Globalization.CultureInfo.CurrentCulture);DialogPress(dialog,"ConfirmNewLane");Check(dialog.IsVisible&&model.Lanes.Count==count&&draft.Text==before,"sub-metre pedestrian lane accepted or parent changed");}newWidth.Value=chosenWidth;newWidth.Text=chosenWidth.ToString(System.Globalization.CultureInfo.CurrentCulture);}
                        else {DialogPress(dialog,"NewLaneDirectionOption1");DialogPress(dialog,"NewLaneSpecialOption0");}
                        if(kind==3)InDialog<CheckBox>(dialog,"NewLaneJunctions").IsChecked=true;
                        InDialog<ComboBox>(dialog,"NewLaneSurface").SelectedIndex=cat.Surfaces.Count-1;
                        int position=kind==0?0:kind==2?count:1;InDialog<ComboBox>(dialog,"NewLanePosition").SelectedIndex=position;Dispatcher.UIThread.RunJobs();
                        Check(model.Lanes.Count==count&&draft.Text==before,"dialog configured the parent draft before confirmation");
                        if(kind==1){using var capture=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(560,(int)Math.Ceiling(dialog.Bounds.Height)),new Vector(96,96));capture.Render(dialog);capture.Save(Path.Combine(output,"add-lane-"+family+".png"));}
                        DialogPress(dialog,"ConfirmNewLane");Check(model.Lanes.Count==count+1&&!dialog.IsVisible,"confirmed lane not inserted");
                        var added=model.Lanes[position];Check(added.Vehicles==(kind<2)&&added.Pedestrians==(kind is 1 or 2)&&added.Width==(kind<2?4.6:(double)chosenWidth)&&added.Surface==cat.Surfaces[^1].Id,"new lane configuration mismatch");
                        Check(added.Direction==(kind<2?"B_TO_A":kind==2?"BOTH":"NONE")&&added.Special==(kind<2?"tram":"none")&&added.Junctions==(kind==3),"new lane travel settings mismatch");
                        Check(!Find<Button>("MoveLaneUp0").IsEnabled&&!Find<Button>("MoveLaneDown"+(model.Lanes.Count-1)).IsEnabled,"reorder boundary controls enabled");
                        if(position>0){Press("MoveLaneUp"+position);Check(ReferenceEquals(model.Lanes[position-1],added),"up did not move lane left");Press("MoveLaneDown"+(position-1));Check(ReferenceEquals(model.Lanes[position],added),"down did not restore lane");}
                        else {Press("MoveLaneDown0");Check(ReferenceEquals(model.Lanes[1],added),"down did not move lane right");Press("MoveLaneUp1");Check(ReferenceEquals(model.Lanes[0],added),"up did not restore first lane");}
                        Press("RemoveLane"+position);Check(model.Lanes.Count==count,"temporary lane not removed");
                    }
                    var onlyDialog=OpenLaneDialog();DialogPress(onlyDialog,"NewLaneTypeOption1");DialogPress(onlyDialog,"NewLaneSpecialOption0");
                    var onlyButton=InDialog<Avalonia.Controls.Primitives.ToggleButton>(onlyDialog,"NewLaneTramsOnly");Check(onlyButton.IsEffectivelyVisible,"new lane trams-only control hidden");onlyButton.IsChecked=true;DialogPress(onlyDialog,"NewLaneTramsOnly");
                    Check(InDialog<Avalonia.Controls.Primitives.ToggleButton>(onlyDialog,"NewLaneTypeOption0").IsChecked==true,"trams-only left contradictory shared-lane type");DialogPress(onlyDialog,"ConfirmNewLane");
                    Check(model.Lanes[^1].TramsOnly&&model.Crossing(model.Lanes[^1]).Split(' ').Contains("ROAD_VEHICLES"),"new trams-only lane or crossing incorrect");Press("RemoveLane"+(model.Lanes.Count-1));
                }
                Find<Button>("GenerateRoadIcon").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();Check(draft.GeneratedLayoutIcon!=null&&!model.IconNeedsRefresh,"Generate icon button did not mark current layout");
                if(family=="roads") {
                    void Stale(Action change,Action undo,string reason) {change();Check(model.IconNeedsRefresh,"icon freshness missed "+reason);undo();Check(!model.IconNeedsRefresh,"reverting "+reason+" did not restore icon freshness");}
                    var lane=model.Lanes[1];string direction=lane.Direction,surface=lane.Surface;double width=lane.Width;
                    Stale(()=>lane.Direction=direction=="A_TO_B"?"B_TO_A":"A_TO_B",()=>lane.Direction=direction,"direction");
                    Stale(()=>lane.Surface=cat.Surfaces.First(s=>s.Id!=surface).Id,()=>lane.Surface=surface,"surface");
                    Stale(()=>lane.Width+=1,()=>lane.Width=width,"width");
                    Stale(()=>model.Lanes.Add(lane.Copy()),()=>model.Lanes.RemoveAt(model.Lanes.Count-1),"lane count");
                    Stale(()=>model.Lanes.Reverse(),()=>model.Lanes.Reverse(),"lane order");
                    bool pedestrians=lane.Pedestrians;Stale(()=>lane.Pedestrians=!pedestrians,()=>lane.Pedestrians=pedestrians,"travel access");
                    string lines=model.Outside;Stale(()=>model.Outside=lines=="white"?"yellow":"white",()=>model.Outside=lines,"markings");
                    string special=lane.Special;Stale(()=>lane.Special=special=="tram"?"trolley":"tram",()=>lane.Special=special,"tram/trolley support");
                    draft.Set("NAME_STR","Renamed road");draft.Set("COST_BUILD_MODIFY","1.5");
                    Check(!model.IconNeedsRefresh,"name or cost change marked icon outdated");
                    model.PedestrianCrossings=!model.PedestrianCrossings;
                    Check(model.IconNeedsRefresh==!model.Lanes.Any(l=>l.Pedestrians),"crossing edit must refresh the icon only when it changes the pedestrian sign");
                    Console.WriteLine("PASS icon freshness: current generation, later visual edits, reverted edits, and nonvisual exclusions.");
                }
                using var screenshot=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1000,850),new Vector(96,96));screenshot.Render(window);screenshot.Save(Path.Combine(output,"road-layout-"+family+".png"));
            }finally{window.Close();}
        }
        Console.WriteLine("PASS: road layouts and lane modal; trams-only permissions, .bak exports/reopen, required ROAD_VEHICLES crossing and support transitions; four lane types, insertion/reorder, draft isolation, existing controls and icons.");
    }
    internal static int ValidateInstalled(string runtime)
    {
        try {
            var catalogue=new RoadCatalogue(runtime);int count=0,unmatched=0,failed=0;bool bridgeTypesChecked=false;
            using var renderer=new RoadLayoutRenderer();
            string root=Path.Combine(runtime,"config/infrastructure");
            foreach(string family in new[]{"roads","footpaths","road_bridges"})foreach(var definition in InfrastructureDefinitions.Read(root,family)) {
                try {
                    var draft=new DefinitionDraft(root,family,definition);var model=new RoadLayoutDraft(draft,catalogue);draft.Layout=model;
                    Check(!draft.Dirty,"installed definition dirty on open: "+definition.Name);model.Apply();Check(draft.Text==definition.Original,"unchanged import altered text");
                    foreach(var lane in model.Lanes.Where(l=>model.Surface(l)==null)){Console.WriteLine("UNMAPPED: "+definition.Name+" / "+lane.Surface);unmatched++;}
                    renderer.Preview(model);if(!model.IsGroundFootpath)renderer.Icon(model);
                    if(model.Lanes.All(l=>model.Surface(l)!=null)) {
                        if(model.Bridge)model.BridgeWidth=model.RequiredBridgeWidth;
                        model.SetLight("LEFT",true);model.Apply();
                        if(model.Bridge&&!bridgeTypesChecked) {
                            foreach(var type in catalogue.Bridges) {model.SelectBridge(type);model.Apply();model.ValidateSave();renderer.Icon(model);Check(draft.Get("PILLAR_DISTANCE")==RoadText.Get(definition.Original,"PILLAR_DISTANCE"),"bridge type reset pillar spacing");}
                            bridgeTypesChecked=true;
                        }
                        Check(File.ReadAllText(definition.Path)==definition.Original,"validation wrote definition");
                    }
                    count++;
                }catch(Exception e){failed++;Console.WriteLine("FAIL: "+definition.Path+" / "+e.Message);}
            }
            Console.WriteLine($"Installed catalogue: {catalogue.Surfaces.Count} surfaces, {catalogue.Bridges.Count} bridge types; {count} definitions inspected, {unmatched} unmapped surfaces, {failed} failures. Bridge type switching checked: {bridgeTypesChecked}. Read-only; exports and previews held in memory.");
            return failed==0&&unmatched==0?0:1;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    internal static void RenderInstalled(string runtime,string output)
    {
        var catalogue=new RoadCatalogue(runtime);string root=Path.Combine(runtime,"config/infrastructure");
        foreach(var example in new[]{("roads","road_asphalt_divided"),("footpaths","pedestrianway_brick"),("road_bridges","road_bridge_prefab")}) {
            var definition=InfrastructureDefinitions.Read(root,example.Item1).First(d=>RoadText.Get(d.Original,"INTERNAL_NAME")==example.Item2);
            var draft=new DefinitionDraft(root,example.Item1,definition);var model=new RoadLayoutDraft(draft,catalogue);draft.Layout=model;
            using var editor=new RoadLayoutEditor(model,()=>{},()=>{},(_,_)=>Task.FromResult<string?>(null));
            var scroll=new ScrollViewer{Content=editor,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
            var window=new Window{Width=944,Height=900,FontSize=14,Background=Brush.Parse("#F5EFE1"),Content=new Border{Padding=new Thickness(14),Child=scroll}};window.Show();Dispatcher.UIThread.RunJobs();
            try {
                Check(!draft.Dirty,"installed UI dirty on open: "+example.Item1+"; layout changed="+model.Changed+"; "+model.ControlValidation?.Invoke());
                using(var screenshot=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(944,900),new Vector(96,96))){screenshot.Render(window);screenshot.Save(Path.Combine(output,"installed-"+example.Item1+".png"));}
                if(!model.IsGroundFootpath) {
                    using var renderer=new RoadLayoutRenderer();File.WriteAllBytes(Path.Combine(output,"icon-"+example.Item1+".png"),renderer.Icon(model));
                }
                if(!model.Footpath) {
                    void ClickButton(string name){editor.GetVisualDescendants().OfType<Button>().Single(b=>b.Name==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Dispatcher.UIThread.RunJobs();AcceptPolePicker(window);}
                    ClickButton("LaneSpecial0Option0");ClickButton("LaneTramsOnly0Option0");Check(model.Lanes[0].TramsOnly,"installed trams-only control failed");
                    using var capture=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(944,900),new Vector(96,96));capture.Render(window);capture.Save(Path.Combine(output,"installed-"+example.Item1+"-trams-only.png"));
                }
                foreach(var button in editor.GetVisualDescendants().OfType<Button>().Where(b=>b.IsEffectivelyVisible)) {
                    var position=button.TranslatePoint(new Point(0,0),editor);
                    Check(position==null||position.Value.X+button.Bounds.Width<=editor.Bounds.Width+1,"button outside road editor: "+button.Content);
                }
            } finally {window.Close();}
        }
        Console.WriteLine("PASS: installed road, footpath and bridge controls rendered; initial drafts unchanged and actions fit the editor width.");
    }
}
