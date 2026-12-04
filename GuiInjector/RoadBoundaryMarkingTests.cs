using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class RoadBoundaryMarkingTests
{
    // Read-only fixtures: all edits are detached in memory, never saved to the installation.
    internal static void Run(string runtime)
    {
        static void Check(bool value,string message){if(!value)throw new IOException(message);}
        static (int Boundary,string Profile)[] Boundaries(string text)
        {
            int boundary=0;var result=new List<(int,string)>();
            foreach(var token in RoadText.Tokens(text)) {
                if(token.Key=="LANE_ADD")boundary++;
                if(token.Key=="ADD_LINES")result.Add((boundary,token.Value));
            }
            return result.ToArray();
        }
        var catalogue=new RoadCatalogue(runtime);
        string root=Path.Combine(runtime,"config/infrastructure");
        var source=InfrastructureDefinitions.Read(root,"roads").Single(s=>s.Original.Contains("$INTERNAL_NAME road_avenue_country_lights"));
        string authored=source.Original.Replace("$ADD_LINES white_solid_1","$ADD_LINES white_solid_1 # edge boundary");
        var draft=new DefinitionDraft(root,"roads",source with {Original=authored});
        var layout=new RoadLayoutDraft(draft,catalogue);
        string direct=RoadLayoutDraft.WithoutLaneContent(authored);
        Check(RoadText.Get(direct,"SURFACE")==null&&RoadText.Get(direct,"LIGHT_MODEL")==null&&RoadText.Get(direct,"FOUNDATION_SURFACE")==RoadText.Get(authored,"FOUNDATION_SURFACE"),"Generic controls see nested lane/object references.");
        Check(!layout.Changed&&draft.Text==authored,"Opening a boundary-marked road changed the draft.");
        var expected=Boundaries(authored);
        Check(expected.SequenceEqual(new[]{(1,"white_solid_1"),(2,"white_dashed_2"),(5,"white_dashed_2"),(6,"white_solid_1")}),"Tester marking fixture changed unexpectedly.");
        layout.Lanes[1].Direction="A_TO_B";layout.Apply();
        Check(Boundaries(draft.Text).SequenceEqual(expected),"Direction edit changed per-boundary marking profiles.");
        layout.SetLaneWidth(layout.Lanes[0],layout.Lanes[0].Width+.1);layout.Apply();
        Check(Boundaries(draft.Text).SequenceEqual(expected),"Width edit changed per-boundary marking profiles.");
        Check(Regex.Matches(draft.Text,"# edge boundary").Count==2,"Marking comments were lost or duplicated.");
        for(int i=0;i<=layout.Lanes.Count;i++)
            Check(layout.MarkingsAtBoundary(i).Select(m=>m.Id).SequenceEqual(expected.Where(p=>p.Boundary==i).Select(p=>p.Profile)),"Icon boundary profiles differ from serialized markings.");
        string once=draft.Text;layout.Apply();Check(draft.Text==once,"Repeated apply duplicated boundary markings.");
        // Reorder existing lane instances: the authored interior boundary follows
        // its owner instead of inheriting whichever ordinal is now in that slot.
        (layout.Lanes[0],layout.Lanes[1])=(layout.Lanes[1],layout.Lanes[0]);layout.Apply();
        Check(Boundaries(draft.Text).SequenceEqual(new[]{(1,"white_dashed_2"),(2,"white_solid_1"),(5,"white_dashed_2"),(6,"white_solid_1")}),"Reordering detached boundary paint from its lane.");
        layout.LaneLines="none";layout.Apply();
        Check(Boundaries(draft.Text).Length==0,"Explicit marking removal retained authored marking tokens.");
        Check(Regex.Matches(draft.Text,"# edge boundary").Count==2,"Explicit marking removal discarded comments.");
        layout.LaneLines="white";layout.LaneLineStyle="dashed";layout.LaneMarkingId="white_dashed_2";layout.Apply();
        Check(Boundaries(draft.Text).All(p=>p.Profile=="white_dashed_2"),"Explicit marking selection did not replace the requested group.");
        // Geometry and top-level asset changes made after opening the layout
        // must not be reset to the layout's original scalar snapshot.
        draft.Text=draft.Text.Replace("$FOUNDATION_SURFACE road_foundation_24","$FOUNDATION_SURFACE test_foundation");
        draft.Text+="\n$CURVED_ALIGNMENT\n$FOUNDATION_TEXTURE custom.dds\n";
        layout.Lanes[1].Direction="B_TO_A";layout.Apply();
        Check(RoadText.Get(draft.Text,"FOUNDATION_SURFACE")=="test_foundation"&&
              RoadText.Get(draft.Text,"FOUNDATION_TEXTURE")=="custom.dds"&&
              RoadText.Tokens(draft.Text).Any(t=>t.Key=="CURVED_ALIGNMENT"),"Layout apply reset concurrent geometry/asset edits.");
        foreach(string family in new[]{"foot_bridges","foot_tunnels","road_tunnels"})
        foreach(var item in InfrastructureDefinitions.Read(root,family).Where(s=>s.Error==null)) {
            var edit=new DefinitionDraft(root,family,item);var lanes=new RoadLayoutDraft(edit,catalogue);
            Check(!lanes.Changed&&edit.Text==item.Original,"Opening "+family+" modified the definition.");
            if(lanes.Footpath) {
                Check(lanes.Lanes.Count==1,"Foot structure lost its single-lane contract.");
                lanes.Lanes[0].Direction="A_TO_B"; // serialized foot lane remains bidirectional
            } else lanes.Lanes[0].Direction=lanes.Lanes[0].Direction=="A_TO_B"?"B_TO_A":"A_TO_B";
            lanes.Apply();
            Check(edit.Text.Contains("$ROAD_LAYOUT_START")==item.Original.Contains("$ROAD_LAYOUT_START"),"Lane edit changed wrapper syntax for "+family);
            Check(!lanes.Bridge,"Foot structures must not enter the road bridge resizing flow.");
            Check(!lanes.ShowPedestrianCrossings,"Road crossing controls leaked into "+family);
            foreach(string key in new[]{"PRIMARY_MODEL","PRIMARY_MATERIAL","TUNNEL_TUBE_WIDTH","TUNNEL_PROFILE"})
                Check(RoadText.Get(edit.Text,key)==RoadText.Get(item.Original,key),"Lane edit changed unrelated "+key+" in "+family);
        }
        Console.WriteLine("PASS: authored boundary profiles/comments, reordering, repeated apply, explicit marking changes, icon profiles and lane-aware foot/road structures.");
    }
}
