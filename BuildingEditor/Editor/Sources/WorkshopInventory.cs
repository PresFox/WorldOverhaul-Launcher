using System.Text.Json;

namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>One installed Steam workshop item from the launcher's inventory cache.</summary>
public sealed record WorkshopInventoryItem(ulong Id, uint State, string Folder);

/// <summary>Reads the launcher's Steam workshop inventory cache. The cache is read-only here: the
/// editor lists installed buildings from it, it never rewrites it.</summary>
public static class WorkshopInventory
{
    public const uint AppId = 784150;
    const long MaxCacheBytes = 32L * 1024 * 1024;

    /// <summary>The items of the cache file, or null when the file does not exist. A cache over
    /// 32 MiB or one whose App ID is not 784150 is rejected with the launcher's own messages.</summary>
    public static IReadOnlyList<WorkshopInventoryItem>? ReadCache(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > MaxCacheBytes) throw new InvalidDataException("Workshop cache is too large.");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        if (!root.TryGetProperty("AppId", out var appId) || !appId.TryGetUInt32(out var app) || app != AppId)
            throw new InvalidDataException("Workshop cache has a different App ID.");
        if (!root.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array)
            return Array.Empty<WorkshopInventoryItem>();
        var result = new List<WorkshopInventoryItem>();
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("Id", out var id) || !id.TryGetUInt64(out var itemId)) continue;
            if (!item.TryGetProperty("State", out var state) || !state.TryGetUInt32(out var itemState)) continue;
            if (!item.TryGetProperty("Folder", out var folder) || folder.ValueKind != JsonValueKind.String) continue;
            result.Add(new WorkshopInventoryItem(itemId, itemState, folder.GetString() ?? ""));
        }
        return result;
    }

    /// <summary>The launcher's installed test: the Installed bit (4) set, and none of Needs update
    /// (8), Downloading (16) or Download pending (32).</summary>
    public static bool IsInstalled(uint state) => (state & 4) != 0 && (state & (8 | 16 | 32)) == 0;

    // A copied game can live outside Steam. Only discover sibling packages under
    // a verified Workshop library, never under an arbitrary inventory path.
    internal static string? ContentRoot(string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        for (DirectoryInfo? item = new(folder); item != null; item = item.Parent)
            if (item.Name.Length > 0 && item.Name.All(char.IsAsciiDigit) &&
                item.Parent is { Name: "784150" } root &&
                root.Parent?.Name.Equals("content", comparison) == true &&
                root.Parent.Parent?.Name.Equals("workshop", comparison) == true)
                return root.FullName;
        return null;
    }
}
