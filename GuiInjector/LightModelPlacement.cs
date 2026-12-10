using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Infrastructure applies verticalOffset to both the pole and its lamp origins. It
// consumes horizontal placement from local NMF geometry and lamp.offset_x/z.
internal static class LightModelPlacement
{
    internal const string Key = "editor_model_placement";

    static double Coordinate(JsonNode? node,string key)
    {
        double value=node?[key]?.Deserialize<double>()??0;
        if(!double.IsFinite(value)||value is < -1000 or > 1000)
            throw new InvalidDataException("Light coordinates must be between −1000 and 1000 metres.");
        return value;
    }

    static Vector3 Position(JsonObject row) => new((float)Coordinate(row[Key],"x"),
        (float)Coordinate(row,"verticalOffset"),(float)Coordinate(row[Key],"z"));

    internal static Vector3 Position(RoadContentDraft appearance) => Position(appearance.Data);

    static bool UsesPublishedMesh(RoadContentDraft a) => a.AssetSource is {} source
        && string.Equals(a.ModelPath,Configuration.Within(source.Folder,source.Data["model"]!.GetValue<string>()),
            StringComparison.OrdinalIgnoreCase);

    // The chosen file may already contain the previous horizontal placement.
    internal static Vector3 MeshShift(RoadContentDraft appearance)
    {
        var target=Position(appearance);
        var previous=UsesPublishedMesh(appearance)?Position(appearance.AssetSource!.Data):Vector3.Zero;
        return new(target.X-previous.X,0,target.Z-previous.Z);
    }

    internal static void SetPosition(RoadContentDraft appearance,Vector3 target)
    {
        var previous=Position(appearance);
        if(previous==target)return;
        if(!float.IsFinite(target.X)||!float.IsFinite(target.Y)||!float.IsFinite(target.Z)||
            Math.Abs(target.X)>1000||Math.Abs(target.Y)>1000||Math.Abs(target.Z)>1000)
            throw new InvalidDataException("Light coordinates must be between −1000 and 1000 metres.");

        var lamps=appearance.Data["lamps"]?.AsArray().OfType<JsonObject>().ToArray()??[];
        double dx=(double)target.X-previous.X,dz=(double)target.Z-previous.Z;
        if(dx!=0||dz!=0)
        {
            foreach(var lamp in lamps)
                if(Math.Abs(Coordinate(lamp,"offset_x")+dx)>1000||Math.Abs(Coordinate(lamp,"offset_z")+dz)>1000)
                    throw new InvalidDataException("This move would put a lamp outside the supported range of −1000 to 1000 metres.");
            foreach(var lamp in lamps)
            {
                if(dx!=0)lamp["offset_x"]=Coordinate(lamp,"offset_x")+dx;
                if(dz!=0)lamp["offset_z"]=Coordinate(lamp,"offset_z")+dz;
            }
            var origin=appearance.AssetSource?.Data;
            if(origin?[Key] is {} saved&&target.X==Position(origin).X&&target.Z==Position(origin).Z)
                appearance.Data[Key]=saved.DeepClone();
            else if(target.X==0&&target.Z==0)appearance.Data.Remove(Key);
            else
            {
                var placed=appearance.Data[Key] as JsonObject;
                if(placed==null)appearance.Data[Key]=placed=new JsonObject();
                placed["x"]=target.X;placed["z"]=target.Z;
            }
        }
        if(previous.Y!=target.Y)
        {
            if(target.Y==0&&appearance.AssetSource?.Data["verticalOffset"]==null)appearance.Data.Remove("verticalOffset");
            else appearance.Data["verticalOffset"]=target.Y;
        }
    }

    // Always derive the published model from its untouched source. Setting X/Z
    // back to zero restores that source byte-for-byte, even after reopening.
    internal static void Pack(RoadContentDraft a,JsonObject data,Dictionary<string,byte[]> assets,string modelName)
    {
        Vector3 target=Position(a);
        target.Y=0;
        if(MeshShift(a)==Vector3.Zero&&UsesPublishedMesh(a))return;
        byte[] source=assets[modelName];
        if(UsesPublishedMesh(a)&&a.AssetSource!.Data[Key]?["source_hash"] is JsonValue original)
        {
            string hash=original.GetValue<string>();
            if(hash.Length!=64||!hash.All(char.IsAsciiHexDigit))throw new InvalidDataException("Invalid light model source hash.");
            string key=SourceName(hash).Replace('/',Path.DirectorySeparatorChar);
            var snapshot=a.CopySource!=null?a.CopiedFiles:a.OriginalFiles;
            if(!snapshot.TryGetValue(key,out source!)||
                !Convert.ToHexString(SHA256.HashData(source)).Equals(hash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The original light model is missing or has changed. Choose the model again.");
        }
        if(target==Vector3.Zero){data.Remove(Key);assets[modelName]=source;return;}
        var bytes=NmfReader.TranslateStatic(source,target,a.ModelPath);
        string digest=Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
        assets[SourceName(digest)]=source;
        data[Key]=new JsonObject{["x"]=target.X,["z"]=target.Z,["source_hash"]=digest};
        assets[modelName]=bytes;
    }

    static string SourceName(string hash)=>"_editor/light-models/"+hash.ToLowerInvariant()+".nmf";
}
