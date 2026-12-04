using System.Text.Json;
namespace WorldOverhaul.Injector;
internal static class BugCategories
{
    internal static readonly string[] Names = ["roads","rails","graphics","buildings","vehicles","gui","workshop","crash","other","power","pipes","heat","injector"];
    internal static Dictionary<string,string> Parse(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var result = new Dictionary<string,string>();
        foreach (var item in doc.RootElement.GetProperty("tags").EnumerateArray()) {
            string name = item.GetProperty("name").GetString()!, id = item.GetProperty("id").GetString()!;
            if (Names.Contains(name) && ulong.TryParse(id,out ulong parsed) && parsed > 0 && !result.TryAdd(name,id)) throw new InvalidDataException("Duplicate bug category.");
        }
        return result;
    }
}
