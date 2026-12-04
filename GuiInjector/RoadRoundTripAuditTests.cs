using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class RoadRoundTripAuditTests
{
    internal static void Run(string runtime)
    {
        static void Check(bool value,string message){if(!value)throw new IOException(message);}
        const string phase="SOVIET_CONSTRUCTION_GRAVEL_LAYING";
        RoadPhase Recipe(double amount)=>new(phase,"SEGMENT_LENGTH",1,"",new(){{"gravel",amount}});
        string original="$PHASE "+phase+"\n$SHOW 1\n$COST_RESOURCE gravel 100 # manually edited\n";
        string changed=RoadLayoutDraft.ApplyRecipeDelta(original,[Recipe(2)],[Recipe(5)],"\n");
        Check(changed.Contains("gravel 103 # manually edited"),"Selection delta replaced a manual cost.");
        Check(RoadLayoutDraft.ApplyRecipeDelta(changed,[Recipe(5)],[Recipe(2)],"\n")==original,"Reverting a selection did not restore the recipe.");
        Check(RoadLayoutDraft.ApplyRecipeDelta(original,[Recipe(2)],[Recipe(2)],"\n")==original,"Unchanged contributions rewrote construction.");
        string extension=original.Replace("$COST_RESOURCE","$FUTURE_PHASE_OPTION 19\n$COST_RESOURCE");
        Check(RoadLayoutDraft.ApplyRecipeDelta(extension,[Recipe(2)],[Recipe(5)],"\n").Contains("$FUTURE_PHASE_OPTION 19\n$COST_RESOURCE gravel 103"),"Unknown phase member interrupted cost delta.");
        ConstructionDeltaPreservationTests.Run();
        var catalogue=new RoadCatalogue(runtime);
        string root=Path.Combine(runtime,"config/infrastructure");
        var source=InfrastructureDefinitions.Read(root,"roads").First(s=>s.Error==null&&s.Original.Contains("$ROAD_LAYOUT_START")&&s.Original.Contains("$SURFACE asphalt_lane"));
        string text=source.Original.Replace("$ROAD_LAYOUT_START","$ROAD_LAYOUT_START\n# preserve layout comment\n$FUTURE_LAYOUT_OPTION 42");
        text=Regex.Replace(text,@"(?m)^(\$WIDTH[^\r\n]*)","$1\n# preserve lane comment\n$FUTURE_LANE_OPTION 7",RegexOptions.None,TimeSpan.FromSeconds(1));
        var draft=new DefinitionDraft(root,"roads",source with {Original=text});
        var layout=new RoadLayoutDraft(draft,catalogue);
        double width=layout.Lanes[0].Width;
        layout.Lanes[0].Width=width+.25;layout.Apply();
        Check(draft.Text.Contains("$FUTURE_LAYOUT_OPTION 42")&&draft.Text.Contains("# preserve layout comment"),"Unknown layout data was lost.");
        Check(draft.Text.Contains("$FUTURE_LANE_OPTION 7")&&draft.Text.Contains("# preserve lane comment"),"Unknown lane data was lost.");
        string once=draft.Text;layout.Apply();
        Check(draft.Text==once,"Repeated layout apply changed text or costs.");
        layout.Lanes[0].Width=width;layout.Apply();
        Check(draft.Text.Contains("$FUTURE_LAYOUT_OPTION 42"),"Reverting lost extensions.");
        var blueprint=DdsImage.Decode(RoadBlueprint.Generate(layout),"generated road blueprint");
        Check(blueprint.Width==1024&&blueprint.Height==2048,"Blueprint dimensions.");
        Console.WriteLine("PASS: road construction deltas, manual costs, extension/comment preservation, repeated/reverted edits and authored DDS composition.");
    }
}

