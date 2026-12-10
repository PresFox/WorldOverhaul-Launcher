using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

internal static class CatalogueIdentity
{
    // A catalogue JSON is shared by all entries. Serialize its snapshot check,
    // asset publication and JSON replacement across open launcher instances.
    internal static FileStream OpenWriter(string directory)
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Configuration.Within(directory,".catalogue-save.lock"),FileMode.OpenOrCreate,
            FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
    }

    internal static string Source(JsonObject entry, bool nativeFallback = true)
    {
        if (entry["source"] is JsonValue source && source.TryGetValue<string>(out var name) && !string.IsNullOrWhiteSpace(name))
            return name;
        bool isNative = entry["native"] is JsonValue flag && flag.TryGetValue<bool>(out var native) ? native : nativeFallback;
        return isNative ? "Native" : "Custom";
    }

    // Provenance and the legacy set belong to the catalogue, not the editor form.
    internal static void ApplyAssetMetadata(JsonObject entry, JsonObject? existing)
    {
        if (existing == null)
        {
            entry["source"] = "Custom";
            entry.Remove("set");
            return;
        }
        foreach (string key in new[] { "source", "set" })
        {
            if (existing.TryGetPropertyValue(key, out var value)) entry[key] = value?.DeepClone();
            else entry.Remove(key);
        }
    }

    // Early footpath catalogues use the definition reference itself as their id.
    // Current catalogues use the same numeric identity policy as every road.
    internal static string FootpathReference(JsonElement entry)
    {
        if (!entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String)
            return Reference(entry);
        string reference = id.GetString()!;
        if (!Regex.IsMatch(reference, @"\A[a-zA-Z0-9_-]+\z"))
            throw new IOException("Invalid footpath catalogue reference.");
        return reference;
    }
    internal static string Reference(JsonObject entry)
    {
        using var document = JsonDocument.Parse(entry.ToJsonString());
        return Reference(document.RootElement);
    }
    internal static string Reference(JsonElement entry)
    {
        if (!entry.TryGetProperty("id", out var id) || !id.TryGetUInt64(out var number) || number == 0)
            throw new IOException("Catalogue id must be a positive integer.");
        string Segment(string key, bool optional = false)
        {
            if (!entry.TryGetProperty(key, out var value) && optional) return "";
            string text = value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
            if ((text.Length == 0 && !optional) || text.Any(c => !(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-')))
                throw new IOException($"Invalid catalogue {key}.");
            return text.ToLowerInvariant();
        }
        string category = Segment("category", true);
        return (category.Length == 0 ? "" : category + "_") + Segment("internal_name") + "_" + number;
    }
    internal static ulong NextId(JsonArray entries)
    {
        var ids = new HashSet<ulong>();
        ulong maximum = 0;
        foreach (var node in entries)
        {
            var entry = node as JsonObject ?? throw new IOException("Invalid catalogue entry.");
            _ = Reference(entry);
            using var document = JsonDocument.Parse(entry.ToJsonString());
            ulong id = document.RootElement.GetProperty("id").GetUInt64();
            if (!ids.Add(id)) throw new IOException($"Duplicate catalogue id {id}.");
            maximum = Math.Max(maximum, id);
        }
        if (maximum == ulong.MaxValue) throw new IOException("Catalogue identifiers are exhausted.");
        return maximum + 1;
    }
    internal static string AssignNew(JsonObject entry, JsonArray entries, string internalName, string? category = null)
    {
        entry["id"] = NextId(entries);
        entry["internal_name"] = NameSegment(internalName);
        if (category != null) entry["category"] = category;
        string reference = Reference(entry);
        entry["asset_directory"] = reference;
        return reference;
    }
    internal static bool EraSupported(JsonObject document)
    {
        using var json = JsonDocument.Parse(document.ToJsonString());
        return EraSupported(json.RootElement);
    }
    internal static bool EraSupported(JsonElement document)
    {
        if (!document.TryGetProperty("eraSupported", out var value)) return false;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int enabled) || enabled is not (0 or 1))
            throw new IOException("eraSupported must be 0 or 1.");
        return enabled == 1;
    }
    internal static string NameSegment(string display)
    {
        string name = Regex.Replace(display.ToLowerInvariant(), "[^a-z0-9_-]+", "_").Trim('_', '-');
        return name.Length == 0 ? "content" : name;
    }
}
