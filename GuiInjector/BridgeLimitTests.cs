namespace WorldOverhaul.Injector;

internal static partial class DefinitionSaveTests
{
    // Uses copied definitions/assets and the launcher parser, without requiring
    // model-width editing. Native model format coverage is a separate concern.
    private static void TestBridgeLimits(string root)
    {
        var source=InfrastructureDefinitions.Read(root,"road_bridges").Single();
        string folder=Path.GetDirectoryName(source.Path)!;
        DefinitionDraft Open()=>new(root,"road_bridges",InfrastructureDefinitions.Parse(source.Path,File.ReadAllText(source.Path),"road_bridges")!);
        var before=Hashes(folder);var draft=Open();
        draft.SetBridgeLimit("BRIDGE_MAXIMUM_GRADE","0");draft.SetBridgeLimit("BRIDGE_MINIMUM_RADIUS","85.5");
        Check(Equal(before,Hashes(folder)),"Editing bridge limits wrote before Save");
        draft.Save();
        var saved=Open();Check(!saved.Dirty&&saved.Get("BRIDGE_MAXIMUM_GRADE")=="0"&&saved.Get("BRIDGE_MINIMUM_RADIUS")=="85.5","Bridge limit save/reopen failed");
        Check(saved.Get("MAX_SLOPE_COMPONENT")==InfrastructureEdit.Value(source.Original,"MAX_SLOPE_COMPONENT")&&saved.Get("MAX_SAMPLE_TURN_ANGLE")==InfrastructureEdit.Value(source.Original,"MAX_SAMPLE_TURN_ANGLE"),"Bridge limits changed legacy placement settings");
        foreach(var (key,value) in new[]{("BRIDGE_MINIMUM_RADIUS","0"),("BRIDGE_MAXIMUM_GRADE","-1"),("BRIDGE_MAXIMUM_GRADE","NaN"),("BRIDGE_MINIMUM_RADIUS","1e50")}) {
            var invalid=Open();invalid.Set(key,value);var snapshot=Hashes(folder);bool rejected=false;
            try {invalid.Save();}catch(IOException){rejected=true;}
            Check(rejected&&Equal(snapshot,Hashes(folder)),"Parser accepted invalid bridge limit or wrote failed save");
        }
        saved=Open();saved.SetBridgeLimit("BRIDGE_MAXIMUM_GRADE","");saved.SetBridgeLimit("BRIDGE_MINIMUM_RADIUS","");saved.Save();
        Check(Open().Get("BRIDGE_MAXIMUM_GRADE")==null&&Open().Get("BRIDGE_MINIMUM_RADIUS")==null,"Default bridge limits not omitted");
        string profiles=Path.Combine(root,"rails/profiles/rail_classes.ini"),profileText=File.ReadAllText(profiles);
        var rail=InfrastructureDefinitions.Read(root,"rail_bridges").First();var railDraft=new DefinitionDraft(root,"rail_bridges",rail);
        railDraft.Set("MAX_SPEED","130");railDraft.Save();
        Check(File.ReadAllText(profiles)==profileText&&!InfrastructureDefinitions.Directives(File.ReadAllText(rail.Path)).Any(d=>DefinitionDraft.IsBridgeLimit(d.Key[1..])),"Rail bridge save wrote inherited limits");
        Console.WriteLine("PASS bridge limits: detached edits, parser-validated save/reopen, zero slope, rejected invalid values with no writes, omitted defaults, legacy fields and rail profiles preserved.");
    }
}
