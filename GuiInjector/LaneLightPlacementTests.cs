using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class LaneLightPlacementTests
{
    internal static void Run(string runtime)
    {
        static void Check(bool value,string message){if(!value)throw new Exception("Lane lights: "+message);}
        static void Reject(Action action,string message){try{action();}catch(IOException){return;}throw new Exception("Lane lights accepted "+message);}
        var catalogue=new RoadCatalogue(runtime,"mid");
        var first=catalogue.Lights[0];var second=catalogue.Lights.First(p=>p.Id!=first.Id);
        string root=Path.Combine(runtime,"config/infrastructure");
        string fakePath=Path.Combine(root,"roads/custom/lane_light_fixture/road.ini");
        string surface=catalogue.Surfaces[0].Id;
        string Light(string id,string position,string other="")=>"$LIGHTS\n$POSITION "+position+" # side\n$OFFSET 0.3 # authored\n$LIGHT_MODEL "+id+"\n"+other+"$LIGHTS_ADD\n";
        string Lane(string objects)=>"$LANE\n# keep lane comment\n$WIDTH 3\n$SURFACE "+surface+"\n$DIRECTION BOTH\n$SUPPORTS PEDESTRIANS\n$CROSSING NONE\n$FUTURE_LANE 9\n"+objects+"$LANE_ADD\n";
        const string tree="$TREE\n$TREE_TYPE keep_tree\n$FUTURE_TREE 7\n$TREE_ADD\n";
        const string recipe="$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$FUTURE_PHASE keep\n$COST_RESOURCE steel 100 # manual base\n$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$COST_RESOURCE steel 23 # repeated phase\n";
        string row1=Light(first.Id,"LEFT","$DISTANCE 24 # authored spacing\n$ROTATION 180\n$TURNRATE 0.4\n$FUTURE_LIGHT keep\n");
        string row2=Light(first.Id,"LEFT","$DISTANCE 37\n$FUTURE_LIGHT another_lane\n");
        string global=Light(first.Id,"RIGHT","$DISTANCE 41\n$FUTURE_LIGHT global\n");
        string lane2=Lane(row2);
        string original="$INTERNAL_NAME lane_light_fixture\n$NAME_STR \"Lane fixture\"\n$FUTURE_TOP 5\n$ROAD_LAYOUT_START\n"+Lane(tree+row1)+lane2+"$ROAD_LAYOUT_END\n"+global+recipe;
        RoadLayoutDraft Open(string text,string family="roads")
        {
            var source=new InfrastructureDefinition(fakePath,"Fixture","","",false,text);
            var draft=new DefinitionDraft(root,family,source);
            var layout=new RoadLayoutDraft(draft,catalogue);draft.Layout=layout;return layout;
        }
        var layout=Open(original);var draft=layout.Draft;var lane=layout.Lanes[0];
        draft.LayoutAssets["pending.dds"]=[8,4];
        var existing=layout.Lights.First(l=>ReferenceEquals(l.Lane,lane));
        Check(layout.LightSpacing(existing)==24,"authored spacing was not read");
        var candidate=layout.CreateLaneLight(lane,second,"RIGHT",.75,18.5,existing);
        Check(existing.Spacing==24&&existing.Position=="LEFT","creating candidate mutated original light");
        string preview=layout.PreviewLaneLight(lane,candidate);
        Check(draft.Text==original&&!layout.Changed&&draft.LayoutAssets["pending.dds"].SequenceEqual(new byte[]{8,4}),"preview changed draft state/assets/costs");
        Check(preview.Contains(lane2)&&preview.Contains(global)&&preview.Contains(tree)&&preview.EndsWith(recipe),"preview altered unrelated blocks or base costs");
        Check(preview.Contains("$DISTANCE 18.5 # authored spacing")&&preview.Contains("$POSITION RIGHT # side")&&preview.Contains("$OFFSET 0.75 # authored"),"placement values/comments not preserved");
        Check(preview.Contains("$ROTATION 180\n$TURNRATE 0.4\n$FUTURE_LIGHT keep"),"other placement tokens lost");
        Check(layout.PreviewLaneLight(lane,existing.Copy())==original,"unchanged candidate rewrote source");
        layout.ReplaceLaneLight(lane,candidate);
        Check(draft.Text==preview&&layout.Lights.Count==3,"apply did not commit one lane placement");
        Check(layout.Lights.Any(l=>ReferenceEquals(l.Lane,layout.Lanes[1])&&l.Spacing==37)&&layout.Lights.Any(l=>l.Lane==null&&l.Spacing==41),"same-position lights on other lanes or global placement were removed");
        layout.Apply();Check(draft.Text==preview,"ordinary Apply rebuilt unrelated blocks after lane edit");
        var reopened=Open(draft.Text);
        Check(reopened.Lights.First(l=>ReferenceEquals(l.Lane,reopened.Lanes[0])).Spacing==18.5,"spacing failed reopen");
        Check(Regex.Matches(draft.Text,@"(?m)^\$DISTANCE").Count==3,"distance duplicated");
        layout.ReplaceLaneLight(lane,null);
        Check(layout.Lights.Count==2&&!layout.Lights.Any(l=>ReferenceEquals(l.Lane,lane))&&draft.Text.Contains(lane2)&&draft.Text.Contains(global)&&draft.Text.Contains(tree),"None removed unrelated placement");
        Check(draft.Text.EndsWith(recipe),"era-aware None changed authoritative base");
        string afterNone=draft.Text;layout.ReplaceLaneLight(lane,null);layout.Apply();Check(draft.Text==afterNone,"None/repeated apply was not idempotent");
        var empty=layout.CreateLaneLight(lane,first,"CENTER",0,null);
        Check(empty.Spacing==null&&layout.LightSpacing(empty)==20,"new road spacing default changed");
        layout.ReplaceLaneLight(lane,empty);layout.Apply();
        Check(!Regex.Match(draft.Text,@"(?ms)^\$LIGHTS\n.*?^\$LIGHTS_ADD").Value.Contains("$DISTANCE"),"implicit spacing unnecessarily serialized");
        Check(layout.Lights.First(l=>ReferenceEquals(l.Lane,lane)).Lamps.SequenceEqual(first.Lamps),"catalogue lamp data changed");
        Reject(()=>layout.CreateLaneLight(lane,first,"WRONG",0,20),"invalid position");
        Reject(()=>layout.CreateLaneLight(lane,first,"LEFT",double.NaN,20),"invalid offset");
        Reject(()=>layout.CreateLaneLight(lane,first,"LEFT",0,0),"zero spacing");
        Reject(()=>layout.ReplaceLaneLight(new RoadLane(),empty),"foreign lane");
        var footpath=Open("$INTERNAL_NAME foot_fixture\n$NAME_STR \"Foot fixture\"\n"+Lane("")+recipe,"footpaths");
        Check(footpath.LightSpacing(null)==14,"footpath default spacing changed");
        var footLight=footpath.CreateLaneLight(footpath.Lanes[0],first,"LEFT",.3,null);
        Check(footLight.Lamps.SequenceEqual(first.Lamps),"footpath imposed legacy lamp-radius override");
        Reject(()=>footpath.CreateLaneLight(footpath.Lanes[0],first,"CENTER",0,null),"footpath center");
        var multiple=Open(original.Replace(tree+row1,tree+row1+row1));
        var replacement=multiple.CreateLaneLight(multiple.Lanes[0],second,"LEFT",.3,20,multiple.Lights[0]);
        multiple.ReplaceLaneLight(multiple.Lanes[0],replacement);
        Check(multiple.Lights.Count(l=>ReferenceEquals(l.Lane,multiple.Lanes[0]))==1&&multiple.Draft.Text.Contains(lane2),"multiple rows were not replaced only on selected lane");
        var duplicate=existing.Copy();duplicate.Extra.Add("$DISTANCE 55 # second spacing");duplicate.Spacing=19;
        Check(duplicate.Extra.Count(e=>e.StartsWith("$DISTANCE"))==1&&duplicate.Extra.Contains("# second spacing"),"spacing duplicate/comment normalization failed");
        NonEraTransitions();
        var rainModel=Open(original);
        rainModel.ReplaceLaneLight(rainModel.Lanes[0],rainModel.CreateLaneLight(rainModel.Lanes[0],second,"LEFT",.4,20,rainModel.Lights[0]));
        string beforeRain=rainModel.Draft.Text;
        rainModel.RainSensitive=true;rainModel.Apply();
        Check(rainModel.Draft.Text==beforeRain+"$RAIN_SENSITIVE\n","rain setting was skipped after lane light edit or unrelated text changed");
        rainModel.RainSensitive=false;rainModel.Apply();
        Check(rainModel.Draft.Text==beforeRain,"rain setting did not clear after lane light edit");
        Console.WriteLine("PASS: lane light isolation, local preview/cancel, None, spacing/comments, defaults, repeated apply, era/base cost transitions and reopen.");

        void NonEraTransitions()
        {
            // Add a memory-only flat preset to verify the existing subtract-old /
            // add-new path without changing the installed catalogue fixture.
            var flat=first with {Id="lane_flat_fixture",ConstructionKey="light:lane_flat_fixture"};
            catalogue.Lights.Add(flat);
            catalogue.Specials.Add(flat.ConstructionKey,new(flat.ConstructionKey,"","",4,[new("SOVIET_CONSTRUCTION_STEEL_LAYING","SEGMENT_LENGTH",null,"",new(){{"steel",5}})]));
            var model=Open(original);var target=model.Lanes[0];var old=model.Lights.First(l=>ReferenceEquals(l.Lane,target));
            model.ReplaceLaneLight(target,model.CreateLaneLight(target,flat,"LEFT",.3,24,old));
            Check(model.Draft.Text.Contains("steel 105 # manual base")&&model.Draft.Text.Contains("steel 23 # repeated phase"),"non-era selection lost manual base or repeated phase");
            string once=model.Draft.Text;model.Apply();Check(model.Draft.Text==once,"non-era cost added twice");
            var selected=model.Lights.First(l=>ReferenceEquals(l.Lane,target));
            model.ReplaceLaneLight(target,model.CreateLaneLight(target,first,"LEFT",.3,24,selected));
            Check(model.Draft.Text.EndsWith(recipe),"flat-to-era transition did not remove only old base contribution");
        }
    }
}
