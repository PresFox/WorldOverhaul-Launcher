using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

internal static class RoadCatalogueReferenceTests
{
    private static void CheckSplitPoleCatalogues(string runtime,RoadCatalogue catalogue)
    {
        // Check selected-era projection against the authoritative split documents,
        // including IDs and top previews that were previously lost by poles.json.
        foreach(string era in new[]{"default","old","mid","late"}) {
            catalogue.ViewEra(era);
            foreach(var kind in new[]{(Catalogue:"tram_poles",Type:"tram"),(Catalogue:"trolley_poles",Type:"trolley")}) {
                var expected=new List<string>();
                foreach(var file in CatalogueFiles.Read(runtime,kind.Catalogue))foreach(var entry in file.Entries.EnumerateArray()) {
                    string id=CatalogueIdentity.Reference(entry);expected.Add(id);
                    var projection=entry.TryGetProperty("era",out var eras)?eras.GetProperty(era):entry;
                    string dir=RoadCatalogue.Local(file.Folder,entry.GetProperty("asset_directory").GetString()!);
                    var pole=catalogue.Props.SingleOrDefault(p=>p.Type==kind.Type&&p.Id==id)
                        ??throw new Exception("Missing split pole selector: "+id);
                    if(pole.Model!=RoadCatalogue.Local(dir,projection.GetProperty("model").GetString()!)||
                       pole.Material!=RoadCatalogue.Local(dir,projection.GetProperty("material").GetString()!)||
                       pole.PreviewTop!=RoadCatalogue.Local(dir,projection.GetProperty("preview_top").GetString()!)||
                       pole.EraSupported!=file.EraSupported)
                        throw new Exception("Split pole era projection mismatch: "+id+" "+era);
                }
                if(!expected.Order(StringComparer.Ordinal).SequenceEqual(catalogue.Props.Where(p=>p.Type==kind.Type).Select(p=>p.Id).Order(StringComparer.Ordinal)))
                    throw new Exception("Unexpected split pole selector rows: "+kind.Type);
            }
            if(catalogue.Props.Any(p=>p.Type=="rail_catenary"))throw new Exception("Road picker loaded unrelated rail catenary rows.");
        }
        catalogue.ViewEra("default");
    }
    private static void CheckNestedRepeatedObjects(string root,RoadCatalogue catalogue)
    {
        var source=InfrastructureDefinitions.Read(root,"roads").First();
        string surface=catalogue.Surfaces[0].Id,light=catalogue.Lights[0].Id,barrier=catalogue.Barriers[0].Id;
        string tree="$TREE\n$POSITION RIGHT\n$OFFSET 1.25\n$TREE_TYPE topol\n$TREE_HOLE_MODEL tree_hole_plain_6\n$DISTANCE 12\n$TREE_ADD\n";
        string Light(string position)=>"$LIGHTS\n$POSITION "+position+"\n$OFFSET 0.3\n$LIGHT_MODEL "+light+"\n$DISTANCE 24\n$LIGHTS_ADD\n";
        string Lane(string extra)=>"$LANE\n$WIDTH 3\n$DIRECTION BOTH\n$SURFACE "+surface+"\n$SUPPORTS PEDESTRIANS\n$CROSSING SERVICE_VEHICLES\n"+extra+"$LANE_ADD\n";
        string mesh="$MESH\n$BARRIER_MODEL "+barrier+"\n$POSITION CENTER\n$OFFSET 0\n$DISTANCE 17.25\n$ROTATION 0\n$MESH_ADD\n";
        string divider="$LANE_SPECIAL_DIVIDER\n$WIDTH 5\n$SURFACE "+surface+"\n$SUPPORTS NONE\n$CROSSING NONE\n"+mesh+"$LANE_ADD\n";
        string text="$INTERNAL_NAME nested_fixture\n$NAME_STR \"Nested fixture\"\n$ROAD_LAYOUT_START\n"+Lane(tree+Light("RIGHT"))+divider+Lane(Light("LEFT"))+"$ROAD_LAYOUT_END\n";
        var draft=new DefinitionDraft(root,"roads",InfrastructureDefinitions.Parse(source.Path,text,"roads")!);
        var layout=new RoadLayoutDraft(draft,catalogue);draft.Layout=layout;
        if(layout.Lights.Count!=2||!ReferenceEquals(layout.Lights[0].Lane,layout.Lanes[0])||!ReferenceEquals(layout.Lights[1].Lane,layout.Lanes[2]))throw new Exception("Nested light owner lost while reading.");
        if(layout.Lanes[1].Barrier!=barrier)throw new Exception("Nested catalogue barrier not recognized.");
        if(Math.Abs(layout.LightCenter(layout.Lights[0])-(-2.8))>1e-8)throw new Exception("Nested light placement used the road edge instead of lane edge.");
        layout.Apply();if(draft.Text!=text)throw new Exception("Opening nested road objects changed source.");
        layout.Lanes[0].Width+=.25;layout.Apply();
        var reopened=new RoadLayoutDraft(new DefinitionDraft(root,"roads",InfrastructureDefinitions.Parse(source.Path,draft.Text,"roads")!),catalogue);
        if(reopened.Lights.Count!=2||reopened.Lanes[1].Barrier!=barrier||!draft.Text.Contains(tree)||!draft.Text.Contains("$DISTANCE 17.25"))throw new Exception("Nested lights, trees or barrier spacing lost during lane edit.");
        bool laneOpen=false;int nesting=0;
        foreach(var token in RoadText.Tokens(draft.Text)) {
            if(token.Key.StartsWith("LANE",StringComparison.Ordinal)&&token.Key!="LANE_ADD")laneOpen=true;
            if(token.Key is "LIGHTS" or "MESH" or "TREE"){if(!laneOpen)throw new Exception("Repeated object exported outside its lane.");nesting++;}
            if(token.Key is "LIGHTS_ADD" or "MESH_ADD" or "TREE_ADD")nesting--;
            if(token.Key=="LANE_ADD"){if(nesting!=0)throw new Exception("Nested object boundaries were damaged.");laneOpen=false;}
        }
        layout.DuplicateLane(0);layout.Apply();
        if(layout.Lights.Count!=3||new RoadLayoutDraft(new DefinitionDraft(root,"roads",InfrastructureDefinitions.Parse(source.Path,draft.Text,"roads")!),catalogue).Lights.Count!=3)throw new Exception("Duplicated lane lost its light row.");
        layout.RemoveLane(1);layout.Apply();if(layout.Lights.Count!=2)throw new Exception("Removed lane retained its light row.");
    }
    internal static int Run(string runtime)
    {
        var catalogue=new RoadCatalogue(runtime);
        CheckSplitPoleCatalogues(runtime,catalogue);
        if(catalogue.Lights.Count==0||!catalogue.Props.Any(p=>p.Type=="tram")||!catalogue.Props.Any(p=>p.Type=="trolley"))throw new Exception("Missing era-aware lights or transport poles.");
        if(catalogue.Specials.Where(p=>p.Key.StartsWith("light:")).Any(p=>p.Value.Phases.Count>0))throw new Exception("Era lights leaked into base recipe.");
        if(catalogue.Props.Where(p=>p.Type is "tram" or "trolley").Any(p=>!p.EraSupported))throw new Exception("Era poles incorrectly treated as base recipe.");
        string root=Path.Combine(runtime,"config/infrastructure");int count=0;
        string Costs(string text)=>string.Join("\n",InfrastructureDefinitions.Directives(text).Where(t=>t.Key is "$PHASE" or "$COST_RESOURCE" or "$SHOW" or "$AMOUNT_BASIS").Select(t=>t.Key+" "+t.Value));
        foreach(string family in new[]{"roads","footpaths","road_bridges"})foreach(var source in InfrastructureDefinitions.Read(root,family)) {
            if(!Regex.IsMatch(source.Original,@"(?m)^\s*\$LANE(?:_SPECIAL_\w+)?\s*$"))continue;
            var draft=new DefinitionDraft(root,family,source);var layout=new RoadLayoutDraft(draft,catalogue);draft.Layout=layout;
            if(layout.Lanes.Any(l=>layout.Surface(l)==null))throw new Exception("Unresolved lane surface: "+source.Path);
            foreach(var light in layout.Lights.Where(l=>l.CatalogueId.Length>0))if(layout.LightPreset(light)==null||light.Lamps.Count==0)throw new Exception("Unresolved light: "+source.Path);
            layout.Apply();if(draft.Text!=source.Original)throw new Exception("Unchanged layout altered definition: "+source.Path);
            string costs=Costs(draft.Text);
            foreach(string era in new[]{"old","mid","late","default"}) {
                catalogue.ViewEra(era);layout.Apply();
                if(draft.Text!=source.Original)throw new Exception("Viewing era changed definition: "+source.Path);
            }
            if(layout.Lights.Count>0) {
                var light=layout.Lights[0];var other=catalogue.Lights.FirstOrDefault(p=>p.Id!=light.CatalogueId);
                if(other!=null){layout.SelectLight(light.Position,other);layout.Apply();if(Costs(draft.Text)!=costs)throw new Exception("Era light selection changed base recipe: "+source.Path);}
            }
            layout.Lanes[0].Width+=.01;layout.Apply();
            string after= draft.Text;layout.Apply();if(draft.Text!=after)throw new Exception("Repeated apply changed recipe twice: "+source.Path);
            if(!draft.Text.Contains("$SURFACE "))throw new Exception("Layout wrote legacy surface files: "+source.Path);
            if(draft.LayoutAssets.Count!=0)throw new Exception("Layout unnecessarily staged catalogue assets: "+source.Path);
            var reopened=new RoadLayoutDraft(new DefinitionDraft(root,family,InfrastructureDefinitions.Parse(source.Path,draft.Text,family)!),catalogue);
            if(reopened.Lanes.Count!=layout.Lanes.Count||reopened.Lights.Count!=layout.Lights.Count)throw new Exception("Layout round-trip mismatch: "+source.Path);
            count++;
        }
        CheckNestedRepeatedObjects(root,catalogue);
        var example=InfrastructureDefinitions.Read(root,"roads").First();
        string special="$INTERNAL_NAME fixture\n$NAME_STR \"Fixture\"\n$ROAD_LAYOUT_START\n$LANE_SPECIAL_DIVIDER\n$WIDTH 2\n$SURFACE "+catalogue.Surfaces[0].Id+"\n$SUPPORTS NONE\n$CROSSING NONE\n$LANE_ADD\n$ROAD_LAYOUT_END\n$MESH\n$BARRIER_MODEL "+catalogue.Barriers[0].Id+"\n$POSITION CENTER\n$OFFSET 0\n$DISTANCE 17.25\n$ROTATION 0\n$MESH_ADD\n$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$COST_RESOURCE steel 1 # launcher-added construction resource\n$PHASE SOVIET_CONSTRUCTION_STEEL_LAYING\n$COST_RESOURCE steel 9\n";
        var spacingDraft=new DefinitionDraft(root,"roads",InfrastructureDefinitions.Parse(example.Path,special,"roads")!);var spacingLayout=new RoadLayoutDraft(spacingDraft,catalogue);
        catalogue.ViewEra("old");spacingLayout.Apply();
        if(Costs(spacingDraft.Text)!=Costs(special)||!spacingDraft.Text.Contains("$DISTANCE 17.25"))throw new Exception("Repeated construction phases or authored prop spacing changed.");
        string authored="$PHASE X\n$UNKNOWN_PHASE setting\n$COST_RESOURCE steel 1 # keep\n$PHASE X\n$COST_RESOURCE steel 9\n";
        string edited=ConstructionBaseEdit.Set(authored,1,0,7);
        if(edited!=authored.Replace("steel 9","steel 7"))throw new Exception("Base edit lost repeated phase metadata.");
        Console.WriteLine($"PASS: {count} installed road/footpath/bridge definitions read, edited and reopened in memory with construction preserved; no runtime files written.");return 0;
    }
}
