using System.Text.Json;
namespace WorldOverhaul.Injector;

internal static class DefinitionSelectionTests
{
    internal static void Run(string output,string? runtime=null)
    {
        void Check(bool ok,string message){if(!ok)throw new Exception("Definition selection: "+message);}
        JsonElement Entry(string json)=>JsonSerializer.Deserialize<JsonElement>(json);
        bool Matches(string json,string catalogue,string text)=>DefinitionCatalogueReferences.MatchesPlacement(Entry(json),catalogue,text);
        const string above="{\"category\":\"aboveground\",\"medium\":\"liquid\",\"models\":{\"primary\":\"a\",\"secondary\":\"b\",\"pillar\":\"c\"}}";
        const string below="{\"category\":\"underground\",\"medium\":\"liquid\",\"models\":{\"primary\":\"a\",\"portal\":\"b\"}}";
        Check(Matches(above,"heating","$SUBCATEGORY_ABOVE_GROUND"),"aboveground heating rejected");
        Check(!Matches(below,"heating","$SUBCATEGORY_ABOVE_GROUND"),"underground heating offered aboveground");
        Check(Matches(below,"heating","$SUBCATEGORY UNDERGROUND"),"canonical underground heating rejected");
        Check(!Matches(above,"heating","$SUBCATEGORY underground"),"canonical underground heating offered aboveground models");
        Check(!Matches(below,"heating","$SUBCATEGORY ABOVE_GROUND"),"canonical aboveground heating offered underground models");
        Check(!Matches(above,"industrial_pipes","$SUBCATEGORY LIQUID_UNDERGROUND\n$PIPE_MEDIUM LIQUID"),"canonical underground pipe offered surface models");
        Check(Matches(below,"industrial_pipes","$MAINTYPE 20\n$PIPE_MEDIUM LIQUID"),"underground liquid rejected");
        Check(!Matches(above,"industrial_pipes","$SUBCATEGORY_LIQUID_UNDERGROUND\n$PIPE_MEDIUM LIQUID"),"surface pipe offered underground");
        Check(!Matches(above,"industrial_pipes","$PIPE_MEDIUM STEAM"),"wrong pipe medium");
        Check(Matches("{\"category\":\"bulk\"}","conveyors","$TRANSPORT_FAMILY BULK"),"bulk rejected");
        Check(!Matches("{\"category\":\"normal\"}","conveyors","$TRANSPORT_FAMILY BULK"),"normal offered for bulk");
        Check(!Matches("{\"category\":\"underground\",\"models\":{\"cable\":\"a\",\"portal\":\"b\"}}","electricity","$SUBCATEGORY_OVERHEAD"),"underground electricity offered overhead");
        Check(!Matches("{\"category\":\"underground\",\"models\":{\"cable\":\"a\",\"portal\":\"b\"}}","electricity","$SUBCATEGORY OVERHEAD"),"canonical overhead electricity offered underground");
        var profiles=new[]{new RailClassEntry{Id="WOOD",VehicleGroup="CONVENTIONAL TRAM"},new RailClassEntry{Id="CONCRETE",VehicleGroup="CONVENTIONAL"},new RailClassEntry{Id="METRO",VehicleGroup="METRO"}};
        Check(RailUpgradeEditor.SharesVehicleGroup("WOOD","CONCRETE",profiles),"wood/concrete upgrade missing");
        Check(!RailUpgradeEditor.SharesVehicleGroup("WOOD","METRO",profiles),"incompatible vehicle group");
        Check(RailUpgradeEditor.SharesVehicleGroup("unknown","UNKNOWN",profiles),"native unknown-class fallback");
        InfrastructureDefinition Rail(string id,string text)=>new("",id,"","",false,"$INTERNAL_NAME "+id+"\n$RAIL_CLASS CONCRETE\n$POWER_MODE OVERHEAD\n"+text);
        var target=Rail("target","$FORM SURFACE\n");var member=Rail("member","$FORM BRIDGE\n$CONVERSION_GROUP TEST\n");
        string source="$FORM BRIDGE\n$CONVERSION_GROUP TEST\n";
        Check(RailUpgradeEditor.Unavailable(target,"WOOD","source",profiles,source,"rail_bridges",[target,member])==null,"valid bridge counterpart rejected");
        Check(RailUpgradeEditor.Unavailable(target,"WOOD","source",profiles,source,"rail_bridges",[target])!=null,"missing bridge counterpart accepted");
        Check(RailUpgradeEditor.Unavailable(member,"WOOD","source",profiles)=="Choose a surface railway as the upgrade target.","bridge target accepted");
        Check(RailUpgradeEditor.SetTarget("$CONVERT_TO missing\n","missing",false)=="","missing target not removable");
        string root=Path.Combine(output,"copy-fixture",Guid.NewGuid().ToString("N"),"config","infrastructure");
        string file=Path.Combine(root,"cableways","native","cable","definition.ini");Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        const string original="$INTERNAL_NAME cable\r\n$NAME 2818\r\n$MAINTYPE 10\r\n# untouched\r\n";
        File.WriteAllText(file,original,new System.Text.UTF8Encoding(true));
        var definition=new InfrastructureDefinition(file,"Cableway","","",false,original);
        string copy=InfrastructureCopy.Create(root,"cableways",definition);
        string copied=File.ReadAllText(copy);
        Check(copied.Contains("$NAME 2818\r\n")&&copied.Contains("$NAME_STR \"Cableway - Copy\"\r\n"),"NAME-only copy lost display data");
        Check(!copied.Contains("$MAINTYPE")&&copied.Contains("# untouched\r\n"),"copy native IDs/comments");
        Check(File.ReadAllText(file)==original&&File.ReadAllBytes(copy).AsSpan().StartsWith(new byte[]{239,187,191}),"copy modified source/BOM");
        Check(InfrastructureCopy.Create(root,"cableways",definition)!=copy,"copy identity reused");
        if(runtime!=null) {
            Check(DefinitionCatalogueReferences.Read(runtime,"heating","HEATING_MODEL",definitionText:"$SUBCATEGORY_ABOVE_GROUND").All(e=>e.Id.StartsWith("aboveground_")),"tester heating role filter");
            Check(DefinitionCatalogueReferences.Read(runtime,"electricity","ELECTRICITY_MODEL",definitionText:"$SUBCATEGORY_OVERHEAD").All(e=>e.Id.StartsWith("overhead_")),"tester electric role filter");
        }
        Console.WriteLine("PASS: definition placement/medium/family filters, native rail conversion compatibility, NAME-only copying and independent identities.");
    }
}
