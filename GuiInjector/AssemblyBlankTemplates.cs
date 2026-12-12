using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyCatalogue
{
    // These are attachment roles in the installed family formats. A first item
    // can be authored with the same editor even before a catalogue has examples.
    internal JsonObject EmptyTemplate(JsonObject? subtype = null)
    {
        var entry=new JsonObject { ["name"]="",["source"]="Custom",["description"]="" };
        var view=new JsonObject { ["construction_phases"]=new JsonArray() };
        var schema=(subtype?["era"]?["mid"] ?? subtype?["era"]?["default"] ?? subtype) as JsonObject;
        string Subtype(string field,string fallback) => (string?)subtype?[field] ?? fallback;
        void SetModelRoles(bool sharedMaterial,params string[] roles)
        {
            if(schema?["models"] is JsonObject { Count: >0 } parts)
                roles=parts.Select(part=>part.Key).ToArray();
            var models=new JsonObject();
            foreach(string role in roles)models[role]="";
            view["models"]=models;
            if(sharedMaterial){view["material"]="";view["textures"]=new JsonArray();}
            else SetMaterialRoles(roles);
        }
        void SetMaterialRoles(params string[] roles)
        {
            var materials=new JsonObject();
            foreach(string role in roles)materials[role]=new JsonObject { ["material"]="",["textures"]=new JsonArray() };
            view["materials"]=materials;
        }
        switch(Family)
        {
            case "fences":
                SetModelRoles(false,"primary","secondary");break;
            case "foot_bridges":
            case "plumbing":
                entry["category"]=Subtype("category",Family=="foot_bridges"?"primary":"water");
                entry["type"]=Subtype("type",Family=="foot_bridges"?"concrete":"pipe");
                view["model"]="";view["material"]="";view["textures"]=new JsonArray();break;
            case "heating":
            case "industrial_pipes":
                entry["category"]=Subtype("category","aboveground");
                if(Family=="industrial_pipes")entry["medium"]=Subtype("medium","liquid");
                SetModelRoles(Family=="heating","primary","secondary","pillar");break;
            case "conveyors":
                entry["category"]=Subtype("category","normal");
                SetModelRoles(false,"primary","secondary","pillar");break;
            case "factory_connections":
                entry["geometry"]="procedural_ribbon";
                view["models"]=new JsonObject();
                SetMaterialRoles("foundation","gravel","surface","edge","arrows","arrows_forward","arrows_reverse",
                    "edge_blueprint","surface_blueprint","arrows_blueprint");break;
            case "junctions":
                view=JunctionSignalsEditor.Blank();break;
            case "rail_crossings":
                view["pole_model"] = "";
                view["pole_material"] = "";
                view["barrier_model"] = "";
                view["barrier_material"] = "";
                view["mirror_x"] = false;
                view["glow"] = 0;
                view["barrier"] = new JsonObject
                {
                    ["pivot"] = new JsonArray(0, 0, 0),
                    ["axis"] = new JsonArray(0, 0, 1),
                    ["open_angle"] = 0,
                    ["closed_angle"] = Math.PI / 2
                };
                view["lights"] = new JsonArray();
                view["textures"] = new JsonArray();
                break;
            default:
                throw new IOException("Bridge type creation requires a definition template.");
        }
        foreach (var field in new[]{"construction_basis","cost_unit"})
            if (subtype?[field] is {} units) entry[field]=units.DeepClone();
        if (subtype?["tags"] is JsonArray) entry["tags"]=new JsonArray();
        if(CatalogueIdentity.EraSupported(document))
            entry["era"]=new JsonObject { ["old"]=view.DeepClone(),["mid"]=view,["late"]=view.DeepClone() };
        else foreach(var (key,value) in view)entry[key]=value?.DeepClone();
        return entry;
    }
}
