using System.Reflection;

namespace WorldOverhaul.Injector;

internal static partial class DefinitionSaveTests
{
    // Preparation must preserve authored catalogue references and recipes. Full
    // Commit remains gated by the launcher parser; this test does not bypass it.
    private static void TestCataloguePreparation(string root)
    {
        var cases = new[] {
            ("heating", "$HEATING_MODEL aboveground_1"),
            ("electricity", "$ELECTRICITY_MODEL overhead_2"),
            ("pipes", "$PRIMARY_MODEL sewage_pipe_4\n$SECONDARY_MODEL sewage_pipe_end_4\n$PILLAR_MODEL sewage_pillar_4\n$CHANNEL_MODEL sewage_channel_4\n$PORTAL_MODEL shared_portal_2\n$ALTERNATE_MODEL sewage_pipe_4"),
            ("foot_bridges", "$PRIMARY_MODEL primary_1\n$SECONDARY_MODEL secondary_1\n$PILLAR_MODEL pillar_1"),
            ("rails", "$RAIL_CLASS CONVENTIONAL_WOOD")
        };
        var textField=typeof(DefinitionSave).GetField("text",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var assetsField=typeof(DefinitionSave).GetField("assets",BindingFlags.Instance|BindingFlags.NonPublic)!;
        foreach(var (family,selection) in cases) foreach(string nl in new[]{"\n","\r\n"}) {
            string recipe="$PHASE FIRST\n$COST_RESOURCE workers 1.125 # authored\n$COST_RESOURCE steel 0.25\n$PHASE SECOND\n$COST_RESOURCE workers 0.5\n";
            string original=("# catalogue definition\n$INTERNAL_NAME sample\n$NAME_STR \"Sample\"\n"+selection+"\n$FUTURE_OPTION preserve_me # untouched\n"+recipe).Replace("\n",nl);
            var source=new InfrastructureDefinition(Path.Combine(root,family,"native/sample/definition.ini"),"Sample","","",false,original);
            var draft=new DefinitionDraft(root,family,source);
            draft.Text=InfrastructureEdit.Set(draft.Text,"NAME_STR","\"Edited sample\"");
            var prepared=DefinitionSave.Prepare(draft);
            string actual=(string)textField.GetValue(prepared)!;
            string expected=InfrastructureEdit.Set(original,"NAME_STR","\"Edited sample\"")+"$COST_BUILD_MODIFY 1.0"+nl;
            Check(actual==expected,"Preparation rewrote catalogue references, comments or construction data: "+family);
            Check(((Dictionary<string,byte[]>)assetsField.GetValue(prepared)!).Count==0,"Preparation materialized shared catalogue assets: "+family);
            Check(draft.Source.Original==original,"Preparation changed the source definition: "+family);
        }
        Check(!Directory.Exists(root),"Preparation wrote a definition directory");
        Console.WriteLine("PASS catalogue save preparation: catalogue IDs, unknown directives, comments, repeated construction phases/costs and line endings preserved; no shared assets staged or files written.");
    }
}
