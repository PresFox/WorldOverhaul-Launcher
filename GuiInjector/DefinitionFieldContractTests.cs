namespace WorldOverhaul.Injector;

internal static class DefinitionFieldContractTests
{
    internal static void Run(string output)
    {
        static void Check(bool value,string message){if(!value)throw new IOException(message);}
        string root=Path.Combine(Path.GetFullPath(output),"WorldOverhaul/config/infrastructure");
        DefinitionDraft Draft(string family,string text)=>new(root,family,new InfrastructureDefinition(Path.Combine(root,family,"sample.ini"),"Sample","","",false,text));
        var bridge=Draft("rail_bridges","$INTERNAL_NAME bridge\r\n$CURVED_ALIGNMENT # keep me\r\n$UNKNOWN 3\r\n");
        bridge.SetPresence("CURVED_ALIGNMENT",false);
        Check(bridge.Text.Contains("# keep me\r\n$UNKNOWN 3"),"Removing a flag loses its comment or unrelated line.");
        bridge.SetRailBridgeSpan(true,"0");
        Check(bridge.Get("PILLARS_INSIDE_BUILDINGS_ONLY")==""&&bridge.Get("MAX_SPAN_LENGTH")=="0","Paired span fields not added.");
        string valid=bridge.Text;
        foreach(string invalid in new[]{"-1","NaN","Infinity","1 2",""}) {
            bool rejected=false;try{bridge.SetRailBridgeSpan(true,invalid);}catch(IOException){rejected=true;}
            Check(rejected&&bridge.Text==valid,"Invalid span mutated draft.");
        }
        bridge.Text+="$MAX_SPAN_LENGTH 2\r\n";string repeated=bridge.Text;
        bool duplicateRejected=false;try{bridge.SetRailBridgeSpan(false,null);}catch(IOException){duplicateRejected=true;}
        Check(duplicateRejected&&bridge.Text==repeated,"Paired removal was not transactional.");
        bridge.Text=valid;bridge.SetRailBridgeSpan(false,null);
        Check(bridge.Get("MAX_SPAN_LENGTH")==null&&bridge.Get("PILLARS_INSIDE_BUILDINGS_ONLY")==null,"Span removal incomplete.");
        Check(Draft("rails","$FORM TUNNEL\n").OptionalScalars().Contains("TUNNEL_MINIMUM_SAMPLES"),"Rail tunnel counts missing.");
        Check(!Draft("rails","$FORM SURFACE\n").OptionalScalars().Contains("TUNNEL_MINIMUM_SAMPLES"),"Tunnel controls leaked into surface rail.");
        Check(!Draft("airports","$AIRPORT_KIND TAXIWAY\n").OptionalScalars().Contains("APPROACH_LENGTH"),"Runway approach leaked into taxiway.");
        Check(Draft("pipes","").OptionalScalars().Contains("TIME_BASE"),"TIME_BASE missing.");
        Check(!DefinitionFieldContract.ValidNumber("TIME_BASE","0")&&DefinitionFieldContract.ValidNumber("TIME_BASE","1"),"TIME_BASE positivity failed.");
        Check(!DefinitionFieldContract.ValidNumber("TUNNEL_MINIMUM_SAMPLES","1.5")&&DefinitionFieldContract.ValidNumber("TUNNEL_MINIMUM_SAMPLES","2"),"Integer count validation failed.");
        Check(DefinitionFieldContract.ValidNumber("VERTICAL_OFFSET","-0.12"),"Signed offset rejected.");
        Check(DefinitionFieldContract.EnumChoices("fences","FENCE_STYLE").SequenceEqual(new[]{"MESH","PANEL"}),"Fence styles mismatch.");
        Check(!DefinitionDraft.Scalars.Contains("OMIT_CONCRETE_IF_ENDPOINT_USES_CONCRETE"),"Retired token exposed.");
        Directory.CreateDirectory(output);File.WriteAllText(Path.Combine(output,"definition-fields.txt"),"Definition field contract checks passed.\n");
    }
}
