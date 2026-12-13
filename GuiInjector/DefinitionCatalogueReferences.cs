using System.Text.Json;
namespace WorldOverhaul.Injector;

// Catalogue selections are identifiers, never definition-local asset paths.
internal static class DefinitionCatalogueReferences
{
    internal sealed record Option(string Id,string Name);
    internal static string? Catalogue(string family,string key)=> (family,key) switch {
        ("heating","HEATING_MODEL")=>"heating",
        ("electricity","ELECTRICITY_MODEL")=>"electricity",
        ("fences","FENCE_MODEL")=>"fences",
        ("conveyors","CONVEYOR_MODEL")=>"conveyors",
        ("industrial_pipes","INDUSTRIAL_PIPE_MODEL")=>"industrial_pipes",
        ("factory_connections","FACTORY_CONNECTION_MODEL")=>"factory_connections",
        ("pipes","PRIMARY_MODEL" or "SECONDARY_MODEL" or "ALTERNATE_MODEL" or "PILLAR_MODEL" or "PORTAL_MODEL" or "CHANNEL_MODEL")=>"plumbing",
        ("foot_bridges","PRIMARY_MODEL" or "SECONDARY_MODEL" or "PILLAR_MODEL")=>"foot_bridges",
        (_,"SURFACE" or "FOUNDATION_SURFACE" or "BASE_SURFACE" or "BASE_SIBERIA_SURFACE" or "OUTSIDE_SURFACE")=>"surfaces",
        (_,"LIGHT_MODEL")=>"lights",
        (_,"PROP_MODEL")=>"props",
        (_,"BARRIER_MODEL")=>"barriers",
        (_,"POLE_MODEL")=>"poles",
        (_,"CATANARY_SET")=>"rail_catenary",
        (_,"TREE_HOLE_MODEL")=>"tree_holes",
        _=>null
    };
    internal static string[] ElectricityVariants(string runtimeRoot,string id) {
        var entry=CatalogueFiles.Read(runtimeRoot,"electricity").SelectMany(file=>file.Entries.EnumerateArray()).FirstOrDefault(e=>CatalogueIdentity.Reference(e)==id);
        if(entry.ValueKind!=JsonValueKind.Object||!entry.TryGetProperty("variants",out var variants))return [];
        return variants.ValueKind==JsonValueKind.Array?variants.EnumerateArray().Where(e=>e.TryGetProperty("id",out _)).Select(e=>e.GetProperty("id").GetString()!).ToArray():[];
    }
    internal static string AdjustBase(string text,string runtimeRoot,string family,string key,string? previous,string next,string newline)
    {
        string? catalogue=Catalogue(family,key);
        if(catalogue==null||previous==next||family is "conveyors" or "factory_connections")return text;
        var entries=CatalogueFiles.Read(runtimeRoot,catalogue,footpath:family=="footpaths")
            .SelectMany(file=>file.Entries.EnumerateArray().Select(entry=>(Entry:entry,file.EraSupported))).ToArray();
        if(catalogue is "plumbing" or "heating" or "industrial_pipes" or "fences" or "electricity") {
            // Pylon recipes are projected at the current spacing by ElectricityConstruction.
            // The other definitions own their base phases. The native registry composes era additions.
            if(entries.Count(e=>Reference(family,catalogue,e.Entry)==next)!=1)
                throw new IOException("Missing or ambiguous catalogue entry: "+next);
            return catalogue=="electricity"?ElectricityConstruction.WithoutOverride(text):text;
        }
        List<RoadPhase> Recipe(string? id) {
            if(string.IsNullOrEmpty(id))return [];
            var found=entries.Where(e=>Reference(family,catalogue,e.Entry)==id).ToArray();
            if(found.Length!=1)throw new IOException("Missing or ambiguous catalogue entry: "+id);
            return found[0].EraSupported?[]:RoadCatalogue.Phases(found[0].Entry);
        }
        return RoadLayoutDraft.ApplyRecipeDelta(text,Recipe(previous),Recipe(next),newline);
    }
    internal static bool IsReference(string family,string key)=>Catalogue(family,key)!=null;
    private static string Reference(string family,string catalogue,JsonElement entry)=>
        family=="footpaths" && catalogue is "surfaces" or "lights" or "barriers"?CatalogueIdentity.FootpathReference(entry):CatalogueIdentity.Reference(entry);
    internal static IReadOnlyList<Option> Read(string runtimeRoot,string family,string key,string? networkKind=null,string? definitionText=null)
    {
        string catalogue=Catalogue(family,key)??throw new IOException("Not a catalogue reference: "+key);
        var files=CatalogueFiles.Read(runtimeRoot,catalogue,footpath:family=="footpaths");
        var result=new List<Option>();
        void Add(JsonElement entry) {
            if(entry.TryGetProperty("models",out var models)&&models.ValueKind==JsonValueKind.Array) {foreach(var model in models.EnumerateArray())Add(model);return;}
            string? Value(string property)=>entry.TryGetProperty(property,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
            string id=Reference(family,catalogue,entry);
            if(!MatchesPlacement(entry,catalogue,definitionText))return;
            if(catalogue=="foot_bridges"&&Value("category")!=key.Split('_')[0].ToLowerInvariant())return;
            if(catalogue=="plumbing") {
                string? type=Value("type");
                string[] allowed=key switch {"PRIMARY_MODEL" or "ALTERNATE_MODEL"=>["pipe"],"SECONDARY_MODEL"=>["pipe","pipe_end"],"PILLAR_MODEL"=>["pillar"],"PORTAL_MODEL"=>["portal"],"CHANNEL_MODEL"=>["channel"],_=>[]};
                if(!allowed.Contains(type))return;
                if(!string.IsNullOrEmpty(networkKind)&&!string.Equals(Value("category"),networkKind,StringComparison.OrdinalIgnoreCase))return;
            }
            if(catalogue=="rail_catenary"&&Value("category")!="rail_catenary")return;
            if(result.Any(v=>v.Id==id))throw new IOException("Duplicate catalogue identifier: "+id);
            result.Add(new(id,Value("name")??id));
        }
        foreach(var file in files)foreach(var entry in file.Entries.EnumerateArray())Add(entry);
        return result.OrderBy(v=>v.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal static bool MatchesPlacement(JsonElement entry,string catalogue,string? text)
    {
        if(text==null)return true;
        var directives=InfrastructureDefinitions.Directives(text);
        string Token(string key)=>directives.FirstOrDefault(d=>d.Key=="$"+key).Value??"";
        bool Has(string key)=>directives.Any(d=>d.Key=="$"+key)||
            (key.StartsWith("SUBCATEGORY_",StringComparison.Ordinal)&&Token("SUBCATEGORY").Equals(key[12..],StringComparison.OrdinalIgnoreCase));
        string Field(string key)=>entry.TryGetProperty(key,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()!:"";
        bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        if(catalogue=="conveyors"&&Token("TRANSPORT_FAMILY") is {Length:>0} transport&&
           !Same(Field("category"),Same(transport,"BULK")?"bulk":"normal"))return false;
        if(catalogue=="industrial_pipes"&&Token("PIPE_MEDIUM") is {Length:>0} medium&&!Same(Field("medium"),medium))return false;
        if(catalogue is not ("electricity" or "heating" or "industrial_pipes"))return true;
        bool underground=Has("SUBCATEGORY_UNDERGROUND")||Has("SUBCATEGORY_LIQUID_UNDERGROUND")||Has("SUBCATEGORY_STEAM_UNDERGROUND")||Token("MAINTYPE")=="20";
        bool above=Has("SUBCATEGORY_OVERHEAD")||Has("SUBCATEGORY_ABOVE_GROUND")||Has("SUBCATEGORY_LIQUID_SURFACE")||Has("SUBCATEGORY_STEAM_SURFACE")||Token("MAINTYPE")=="10";
        if(!underground&&!above)return true;
        if(!Same(Field("category"),underground?"underground":catalogue=="electricity"?"overhead":"aboveground"))return false;
        string[] roles=catalogue=="electricity"?(underground?["cable","portal"]:["pylon"]):(underground?["primary","portal"]:["primary","secondary","pillar"]);
        return entry.TryGetProperty("models",out var models)&&models.ValueKind==JsonValueKind.Object&&
            roles.All(role=>models.TryGetProperty(role,out var v)&&v.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(v.GetString()));
    }
}
