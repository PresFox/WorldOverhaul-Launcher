using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed record WorkshopCategory(string Id, string Label, string NativeType);
internal sealed record WorkshopMod(WorkshopItem Item, string Name, string Category, string? PreviewPath, string? MetadataIssue, string? IncompatibilityReason = null, string Description = "")
{
    public bool CanEnable => MetadataIssue == null && IncompatibilityReason == null;
    public bool Matches(string query) => string.IsNullOrWhiteSpace(query) || Name.Contains(query, StringComparison.OrdinalIgnoreCase) || Item.Id.ToString().Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
}

internal static class WorkshopCatalogue
{
    // Primary Steam categories and exact native parser tokens (SOVIET64 14083F870).
    public static readonly WorkshopCategory[] Categories =
    [
        new("text", "Text modification", "WORKSHOP_ITEMTYPE_TEXT"),
        new("vehicle_skin", "Vehicle skin", "WORKSHOP_ITEMTYPE_VEHICLESKIN"),
        new("landscape", "Landscape", "WORKSHOP_ITEMTYPE_LANDSCAPE"),
        new("vehicle", "Vehicle", "WORKSHOP_ITEMTYPE_VEHICLE"),
        new("building_skin", "Building skin", "WORKSHOP_ITEMTYPE_BUILDINGSKIN"),
        new("editor", "Building editor element", "WORKSHOP_ITEMTYPE_BUILDINGEDITOR_ELEMENT"),
        new("building", "Building", "WORKSHOP_ITEMTYPE_BUILDING"),
        new("script", "Script", "WORKSHOP_ITEMTYPE_SCRIPT")
    ];
    public static List<WorkshopMod> Read(SteamResult inventory, bool details = true) => inventory.Items.Select(item => ReadItem(item,details)).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    public static WorkshopMod ReadItem(WorkshopItem item, bool details = true)
    {
        string name = "Workshop item " + item.Id, category = "uncategorized"; string? preview = null;
        try
        {
            if ((item.State & 4) == 0 || (item.State & (8 | 16 | 32)) != 0 || string.IsNullOrWhiteSpace(item.Folder) || !Directory.Exists(item.Folder))
                throw new InvalidDataException("Not installed or the installed folder is unavailable.");
            string path = Configuration.Within(item.Folder,"workshopconfig.ini");
            if (!File.Exists(path)) throw new InvalidDataException("workshopconfig.ini is missing.");
            if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("workshopconfig.ini exceeds 1 MiB.");
            string text = File.ReadAllText(path,new UTF8Encoding(false,true));
            var metadata = Parse(text);
            if (metadata.TryGetValue("$ITEM_NAME",out var title)) name = title;
            if (metadata.TryGetValue("$ITEM_TYPE",out var type)) category = Categories.FirstOrDefault(c => c.NativeType == type.ToUpperInvariant())?.Id ?? "uncategorized";
            var image = Configuration.Within(item.Folder,"previewimage.png");
            if (details && File.Exists(image)) preview = image; // Native fixed filename, not a remote URL or INI-supplied path.
            if (!metadata.TryGetValue("$ITEM_ID",out var id) || !ulong.TryParse(id,out var parsed) || parsed != item.Id)
                throw new InvalidDataException("Local $ITEM_ID is missing or does not match the subscribed item.");
            if (string.IsNullOrWhiteSpace(title)) throw new InvalidDataException("Local $ITEM_NAME is missing or empty.");
            if (category == "uncategorized") throw new InvalidDataException("Local $ITEM_TYPE is missing or unknown.");
            if ((item.State & (16 | 32)) != 0) throw new InvalidDataException("Steam is downloading or preparing this item. Refresh after it finishes.");
            // Compatibility rules are deliberately not inferred from descriptions/types.
            return new(item,name,category,preview,null,Description: details ? metadata.GetValueOrDefault("$ITEM_DESC", "") : "");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return new(item,name,category,preview,ex.Message);
        }
    }

    public static Dictionary<string,string> Parse(string text)
    {
        if (text.Contains('\0')) throw new InvalidDataException("Metadata contains NUL bytes.");
        int position = 0;
        (string Text, bool Quoted)? Next()
        {
            while (position < text.Length)
            {
                if (char.IsWhiteSpace(text[position]) || text[position] == '\uFEFF') { position++; continue; }
                if (text[position] == '#') { while (position < text.Length && text[position] != '\n') position++; continue; }
                bool quoted = text[position] == '"'; if (quoted) position++;
                int start = position;
                if (quoted)
                {
                    while (position < text.Length && text[position] != '"') position++;
                    if (position == text.Length) throw new InvalidDataException("Unterminated quoted text in workshopconfig.ini.");
                    return (text[start..position++],true);
                }
                while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] != '"') position++;
                return (text[start..position],false);
            }
            return null;
        }
        var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        while (Next() is { } token)
        {
            if (token.Quoted) continue;
            string key = token.Text.ToUpperInvariant();
            if (key is not ("$ITEM_NAME" or "$ITEM_DESC" or "$ITEM_TYPE" or "$ITEM_ID")) continue;
            var value = Next() ?? throw new InvalidDataException("Missing " + key + " value.");
            bool quotedText = key is "$ITEM_NAME" or "$ITEM_DESC";
            if (quotedText && !value.Quoted) throw new InvalidDataException(key + " must be quoted.");
            if (!quotedText && (value.Quoted || value.Text.StartsWith('$'))) throw new InvalidDataException("Invalid " + key + " value.");
            if (!result.TryAdd(key,value.Text)) throw new InvalidDataException("Duplicate " + key + ".");
        }
        return result;
    }

    public static string SerializeWhitelist(bool filterEnabled, IEnumerable<ulong> ids, bool loadWorkshopWip = false, IEnumerable<ulong>? requiredContent = null)
    {
        var required = (requiredContent ?? []).ToHashSet();
        return "# Workshop loading policy. Restart after changes.\n$ENABLED " + (filterEnabled ? "1" : "0") + "\n$MODE WHITELIST\n"
            + "$LOAD_WORKSHOP_WIP " + (loadWorkshopWip ? "1" : "0") + "\n# Required subscribed content (managed by injector preparation).\n"
            + string.Concat(required.Order().Select(id => "$REQUIRED_CONTENT_ID " + id + "\n"))
            + "# Optional subscribed items selected by the user.\n"
            + string.Concat(ids.Distinct().Where(id => !required.Contains(id)).Order().Select(id => "$WORKSHOP_ID " + id + "\n"));
    }

    public static void Cache(string runtimeRoot, SteamResult inventory) => Configuration.SaveAtomic(Configuration.Within(runtimeRoot,"cache/gui_injector/workshop_inventory.json"),JsonSerializer.Serialize(inventory));
    public static SteamResult? ReadCache(string runtimeRoot)
    {
        string path = Configuration.Within(runtimeRoot,"cache/gui_injector/workshop_inventory.json");
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 32 * 1024 * 1024) throw new InvalidDataException("Workshop cache is too large.");
        var result = JsonSerializer.Deserialize<SteamResult>(File.ReadAllText(path));
        if (result?.AppId != SteamInventory.AppId) throw new InvalidDataException("Workshop cache has a different App ID.");
        return SteamInventory.NormalizeFolders(result);
    }
}
