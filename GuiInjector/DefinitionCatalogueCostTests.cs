using System.Text.Json;
namespace WorldOverhaul.Injector;
internal static class DefinitionCatalogueCostTests
{
    internal static void Run()
    {
        string root=Path.Combine(Path.GetTempPath(),"WO-SelectionCosts-"+Guid.NewGuid().ToString("N"));
        try {
            string folder=Path.Combine(root,"vfx/infrastructure/content/plumbing");Directory.CreateDirectory(folder);
            object Entry(int id,double amount)=>new {id,internal_name="pipe",category="water",construction_phases=new[]{new {phase="BUILD",amount_basis="SEGMENT_LENGTH",cost=new Dictionary<string,double>{{"steel",amount}}}}};
            string path=Path.Combine(folder,"plumbing.json");
            File.WriteAllText(path,JsonSerializer.Serialize(new {eraSupported=0,plumbing=new[]{Entry(1,2),Entry(2,5)}}));
            string text="$PRIMARY_MODEL water_pipe_1\n$PHASE BUILD\n# manual values\n$AMOUNT_BASIS SEGMENT_LENGTH\n$COST_RESOURCE steel 10\n$FUTURE_PHASE_FIELD retained\n$PHASE BUILD\n$AMOUNT_BASIS SEGMENT_LENGTH\n$COST_RESOURCE steel 4\n";
            var source=new InfrastructureDefinition(Path.Combine(root,"definition.ini"),"Test","","",false,text);
            var draft=new DefinitionDraft(Path.Combine(root,"config/infrastructure"),"pipes",source);
            try {draft.Set("PRIMARY_MODEL","water_pipe_2");throw new Exception("Ambiguous repeated phases were silently adjusted.");}catch(IOException){}
            if(draft.Text!=text)throw new Exception("Ambiguous selection changed the draft.");
            // A repeat with distinct rendering metadata is unambiguous: change
            // only the unmarked contribution and preserve the other occurrence.
            text=text.Replace("$COST_RESOURCE steel 4","$SHOW 1\n$COST_RESOURCE steel 4");
            source=new InfrastructureDefinition(source.Path,"Test","","",false,text);
            draft=new DefinitionDraft(Path.Combine(root,"config/infrastructure"),"pipes",source);
            draft.Set("PRIMARY_MODEL","water_pipe_2");
            if(!draft.Text.Contains("steel 13")||!draft.Text.Contains("steel 4")||!draft.Text.Contains("$FUTURE_PHASE_FIELD retained")||!draft.Text.Contains("# manual values"))throw new Exception("Selection delta lost manual or repeated phase data.");
            string once=draft.Text;draft.Set("PRIMARY_MODEL","water_pipe_2");if(draft.Text!=once)throw new Exception("Repeated selection applied the delta twice.");
            draft.Set("PRIMARY_MODEL","water_pipe_1");if(draft.Text!=text)throw new Exception("Reverse selection did not restore base.");
            File.WriteAllText(path,JsonSerializer.Serialize(new {eraSupported=1,plumbing=new[]{Entry(1,2),Entry(2,5)}}));
            draft.Set("PRIMARY_MODEL","water_pipe_2");if(draft.Text!=text.Replace("water_pipe_1","water_pipe_2"))throw new Exception("Era selection changed base costs.");
            string before=draft.Text;try {draft.Set("PRIMARY_MODEL","missing_99");throw new Exception("Missing catalogue selection accepted.");}catch(IOException){}
            if(draft.Text!=before)throw new Exception("Rejected selection mutated draft.");
            // Current split catalogues deliberately have no poles.json or rails.json.
            void Catalogue(string folder,string array,int eraSupported,object[] entries) {
                string dir=Path.Combine(root,"vfx/infrastructure/content",folder);Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir,array+".json"),JsonSerializer.Serialize(new Dictionary<string,object>{{"eraSupported",eraSupported},{array,entries}}));
            }
            object Pole(int id,string category)=>new {id,internal_name="native",category,name=category,era=new { @default=new {construction_phases=new[]{new {phase="BUILD",cost=new Dictionary<string,double>{{"steel",99}}}}}}};
            Catalogue("poles","tram_poles",1,[Pole(1,"tram")]);Catalogue("poles","trolley_poles",1,[Pole(2,"trolley")]);Catalogue("poles","rail_catenary",1,[Pole(3,"rail_catenary"),Pole(4,"rail_catenary")]);
            foreach(var (array,category,type,id) in new[]{("ballast","ballast","material",1),("rail_materials","rails","material",8),("sleeper_models","sleepers","model",13),("sleeper_materials","sleepers","material",21),("rail_wires","wires","material",23)})
                Catalogue("rails",array,0,[new {id,internal_name="asset",category,type,name=array}]);
            Catalogue("tree_holes","tree_holes",1,[new {id=5,internal_name="native",category="tree_hole",name="Tree grate",era=new { @default=new {construction_phases=Array.Empty<object>()}}}]);
            var poles=DefinitionCatalogueReferences.Read(root,"roads","POLE_MODEL");
            if(poles.Count!=4||!poles.Any(e=>e.Id=="tram_native_1")||!poles.Any(e=>e.Id=="trolley_native_2"))throw new Exception("Split pole selectors were not aggregated.");
            var catenaries=DefinitionCatalogueReferences.Read(root,"rails","CATANARY_SET");
            if(catenaries.Count!=2||catenaries.Any(e=>!e.Id.StartsWith("rail_catenary_",StringComparison.Ordinal)))throw new Exception("Rail catenary selector included road poles.");
            var holes=DefinitionCatalogueReferences.Read(root,"roads","TREE_HOLE_MODEL");
            if(holes.Count!=1||holes[0].Id!="tree_hole_native_5")throw new Exception("Tree hole catalogue selector missing.");
            foreach(string key in new[]{"BALLAST_MATERIAL","RAIL_MATERIAL","SLEEPER_MODEL","SLEEPER_MATERIAL","WIRE_MATERIAL","CATANARY_SET"})
                if(new RailClassLibrary(root).Choices(key).Count!=(key=="CATANARY_SET"?2:1))throw new Exception("Split rail class selector missing: "+key);
            string railText="$CATANARY_SET rail_catenary_native_3\n$PHASE BUILD\n$COST_RESOURCE steel 7\n# keep base recipe\n";
            var railSource=new InfrastructureDefinition(Path.Combine(root,"rail.ini"),"Rail","","",false,railText);
            var railDraft=new DefinitionDraft(Path.Combine(root,"config/infrastructure"),"rails",railSource);railDraft.Set("CATANARY_SET","rail_catenary_native_4");
            if(railDraft.Text!=railText.Replace("rail_catenary_native_3","rail_catenary_native_4"))throw new Exception("Era catenary change altered definition-owned costs.");
        }finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
