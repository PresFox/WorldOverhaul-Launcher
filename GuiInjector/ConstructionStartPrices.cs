using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed class ConstructionStartPrices
{
    internal sealed record Price(decimal Rub,decimal Usd);
    private readonly Dictionary<string,Dictionary<string,Price>> eras=new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> resources=new(StringComparer.OrdinalIgnoreCase);

    internal static string NormalizeResource(string resource)=>resource.Equals("prefabs",StringComparison.OrdinalIgnoreCase)?"prefabpanels":resource;
    internal bool Contains(string resource)=>resources.Contains(NormalizeResource(resource));
    internal bool TryGet(string resource,string era,out Price price)
    {
        string key=era.ToLowerInvariant();
        if(key=="default")key="mid";
        price=null!;
        return eras.TryGetValue(key,out var prices)&&prices.TryGetValue(NormalizeResource(resource),out price!);
    }

    internal static ConstructionStartPrices Load(string gameRoot)
    {
        string path=Configuration.Within(gameRoot,"WorldOverhaul/vfx/launcher/startprices.json");
        try {
            using var stream=File.OpenRead(path);
            using var document=JsonDocument.Parse(stream);
            var root=Object(document.RootElement,"root");
            if(!root.TryGetValue("startprices",out var data))throw new InvalidDataException("Missing startprices object.");
            var result=new ConstructionStartPrices();
            foreach(var era in Object(data,"startprices")) {
                if(era.Key is not ("old" or "mid" or "late"))throw new InvalidDataException("Unknown price era: "+era.Key);
                var prices=new Dictionary<string,Price>(StringComparer.OrdinalIgnoreCase);
                foreach(var resource in Object(era.Value,"startprices."+era.Key)) {
                    if(!ConstructionResources.CanAdd(resource.Key))throw new InvalidDataException("Invalid resource identifier: "+resource.Key);
                    string id=NormalizeResource(resource.Key);
                    var fields=Object(resource.Value,era.Key+"."+resource.Key);
                    if(fields.Keys.Any(key=>key is not ("rub" or "usd")))throw new InvalidDataException("Unknown price field for "+era.Key+"."+resource.Key);
                    decimal ReadPrice(string currency) {
                        if(!fields.TryGetValue(currency,out var value)||value.ValueKind!=JsonValueKind.Number||!value.TryGetDecimal(out decimal amount)||amount<0)
                            throw new InvalidDataException("Expected a nonnegative decimal price for "+era.Key+"."+resource.Key+"."+currency);
                        return amount;
                    }
                    if(!prices.TryAdd(id,new(ReadPrice("rub"),ReadPrice("usd"))))throw new InvalidDataException("Duplicate resource identifier: "+era.Key+"."+id);
                    result.resources.Add(id);
                }
                result.eras.Add(era.Key,prices);
            }
            return result;
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) {
            throw new InvalidDataException("Cannot load construction start prices from "+path+": "+ex.Message,ex);
        }
    }

    private static Dictionary<string,JsonElement> Object(JsonElement element,string location)
    {
        if(element.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Expected an object at "+location+".");
        var fields=new Dictionary<string,JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach(var property in element.EnumerateObject())
            if(!fields.TryAdd(property.Name,property.Value))throw new InvalidDataException("Duplicate key at "+location+": "+property.Name);
        return fields;
    }
}
