using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyCatalogue
{
    // These are attachment roles in the installed family formats. A first item
    // can be authored with the same editor even before a catalogue has examples.
    internal JsonObject EmptyTemplate()
    {
        var entry=new JsonObject { ["name"]="",["source"]="Custom",["set"]="",["description"]="" };
        var view=new JsonObject { ["construction_phases"]=new JsonArray() };
        void SetModelRoles(bool sharedMaterial,params string[] roles)
        {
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
                entry["category"]=Family=="foot_bridges"?"primary":"water";
                entry["type"]=Family=="foot_bridges"?"concrete":"pipe";
                view["model"]="";view["material"]="";view["textures"]=new JsonArray();break;
            case "heating":
            case "industrial_pipes":
                entry["category"]="aboveground";
                if(Family=="industrial_pipes")entry["medium"]="liquid";
                SetModelRoles(Family=="heating","primary","secondary","pillar");break;
            case "conveyors":
                entry["category"]="normal";
                SetModelRoles(false,"primary","secondary","pillar");break;
            case "factory_connections":
                view["models"]=new JsonObject();
                SetMaterialRoles("foundation","gravel","surface","edge","arrows","arrows_forward","arrows_reverse",
                    "edge_blueprint","surface_blueprint","arrows_blueprint");break;
            case "junctions":
                view=JunctionSignalsEditor.Blank();break;
            default:
                throw new IOException("Bridge type creation requires a definition template.");
        }
        if(CatalogueIdentity.EraSupported(document))
            entry["era"]=new JsonObject { ["old"]=view.DeepClone(),["mid"]=view,["late"]=view.DeepClone() };
        else foreach(var (key,value) in view)entry[key]=value?.DeepClone();
        return entry;
    }
}
