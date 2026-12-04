namespace WorldOverhaul.Injector;

internal static partial class DefinitionSaveTests
{
    private static void TestDividerBarriers(string root,string runtime)
    {
        var catalogue=new RoadCatalogue(runtime);
        var source=InfrastructureDefinitions.Read(root,"roads").Single(d=>RoadText.Get(d.Original,"INTERNAL_NAME")=="road_asphalt_divided");
        DefinitionDraft Open(){var d=new DefinitionDraft(root,"roads",InfrastructureDefinitions.Parse(source.Path,File.ReadAllText(source.Path),"roads")!);d.Layout=new RoadLayoutDraft(d,catalogue);return d;}
        foreach(var barrier in catalogue.Barriers) {
            var draft=Open();var layout=draft.Layout!;
            var divider=layout.Lanes.First(l=>!l.VehicleLane&&!l.Pedestrians);
            layout.Lanes.Remove(divider);layout.Lanes.Add(divider);
            divider.Width=Math.Max(1,barrier.Width);divider.Barrier=barrier.Id;divider.Junctions=true;
            layout.Apply();draft.Save();
            var reopened=Open();var saved=reopened.Layout!;
            Check(saved.Lanes[^1].Barrier==barrier.Id&&!saved.Changed,"Barrier selection lost after parser-validated save: "+barrier.Id);
            Check(reopened.Text.Contains("$OFFSET "+RoadText.Number(saved.LaneCenter(saved.Lanes[^1])))&&reopened.Text.Contains("$DISTANCE "+RoadText.Number(barrier.Length)),"Wrong saved barrier placement");
            Check(File.Exists(Path.Combine(Path.GetDirectoryName(source.Path)!,Path.GetFileName(barrier.Model))),"Missing canonical barrier model");
            Console.WriteLine("PASS parser/save/reopen: "+barrier.Id);
        }
        var remove=Open();remove.Layout!.Lanes[^1].Barrier="";remove.Layout.Apply();remove.Save();
        Check(Open().Layout!.Lanes.All(l=>l.Barrier.Length==0),"Barrier removal did not persist");
        Console.WriteLine("PASS: all catalogue barriers saved through launcher parser with off-centre placement and canonical assets; removal persisted.");
    }
}
