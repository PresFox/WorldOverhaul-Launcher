using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class RoadRoundTripAuditTests
{
    internal static void Run(string runtime)
    {
        static void Check(bool value,string message){if(!value)throw new IOException(message);}
        ConstructionDeltaPreservationTests.Run();
        var catalogue=new RoadCatalogue(runtime);
        string root=Path.Combine(runtime,"config/infrastructure");
        var source=InfrastructureDefinitions.Read(root,"roads").First(s=>s.Error==null&&s.Original.Contains("$ROAD_LAYOUT_START")&&s.Original.Contains("$SURFACE asphalt_lane"));
        string text=source.Original.Replace("$ROAD_LAYOUT_START","$ROAD_LAYOUT_START\n# preserve layout comment\n$FUTURE_LAYOUT_OPTION 42");
        text=Regex.Replace(text,@"(?m)^(\$WIDTH[^\r\n]*)","$1\n# preserve lane comment\n$FUTURE_LANE_OPTION 7",RegexOptions.None,TimeSpan.FromSeconds(1));
        var draft=new DefinitionDraft(root,"roads",source with {Original=text});
        var layout=draft.Layout=new RoadLayoutDraft(draft,catalogue);
        layout.ClampDrivingSpeed();
        string baseline=draft.PreviewText();
        draft.Text=Regex.Replace(draft.Text,@"(?m)^\$COST_RESOURCE workers [^\r\n]*","$$COST_RESOURCE workers 9876");
        Check(draft.PreviewText()==baseline,"Opening a stale road recipe failed to reprice it.");
        double width=layout.Lanes[0].Width;
        layout.Lanes[0].Width=width+.25;layout.Apply();
        Check(draft.Text.Contains("$FUTURE_LAYOUT_OPTION 42")&&draft.Text.Contains("# preserve layout comment"),"Unknown layout data was lost.");
        Check(draft.Text.Contains("$FUTURE_LANE_OPTION 7")&&draft.Text.Contains("# preserve lane comment"),"Unknown lane data was lost.");
        string once=draft.Text;layout.Apply();
        Check(draft.Text==once,"Repeated layout apply changed text or costs.");
        layout.Lanes[0].Width=width;layout.Apply();
        Check(draft.Text.Contains("$FUTURE_LAYOUT_OPTION 42"),"Reverting lost extensions.");
        Check(InfrastructureEdit.Costs(draft.PreviewText(),1m)==InfrastructureEdit.Costs(baseline,1m),"Reverting the lane did not restore catalogue prices.");
        var blueprint=DdsImage.Decode(RoadBlueprint.Generate(layout),"generated road blueprint");
        Check(blueprint.Width==1024&&blueprint.Height==2048,"Blueprint dimensions.");
        Console.WriteLine("PASS: road construction recalculation, extension/comment preservation, repeated/reverted edits and authored DDS composition.");
    }
}

