using System.Text.Json;
using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;

// Current catalogues reference authoritative MTL files. Inline overloads support legacy fixtures.
internal static class CatalogueMaterial
{
    internal static string Read(JsonObject entry, string folder)
    {
        using var document = JsonDocument.Parse(entry.ToJsonString());
        return Read(document.RootElement, folder);
    }
    internal static string Read(JsonElement entry, string folder)
    {
        string? relative = entry.TryGetProperty("material", out var material) ? material.GetString()
            : entry.TryGetProperty("file", out var file) ? file.GetString() : null;
        if (string.IsNullOrWhiteSpace(relative)) throw new IOException("Catalogue material reference is missing.");
        string path = Configuration.Within(folder, relative);
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new IOException("Material file is too large.");
        return File.ReadAllText(path);
    }
    internal static string Read(JsonElement entry)
    {
        if(!entry.TryGetProperty("material_definition",out var lines)||lines.ValueKind!=JsonValueKind.Array)
            throw new IOException("Catalogue entry is missing material_definition.");
        return string.Join("\n",lines.EnumerateArray().Select(line=>line.GetString()??throw new IOException("Invalid material line.")))+"\n";
    }
    internal static string Read(JsonObject entry)
    {
        using var doc=JsonDocument.Parse(entry.ToJsonString());return Read(doc.RootElement);
    }
    internal static void Set(JsonObject entry,string text)
    {
        var lines=new JsonArray();foreach(string line in text.Replace("\r\n","\n").TrimEnd('\n').Split('\n'))lines.Add(line);
        entry["material_definition"]=lines;
    }
}

