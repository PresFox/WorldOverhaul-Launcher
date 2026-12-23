using System.Text;

namespace WorldOverhaul.Injector;

// Workshop metadata describes a card. It cannot register a DLL or change which
// component owns its switch and settings directory.
internal sealed record ComponentCardInfo(string Name, string Icon, string Description, Uri? Page,
    string MenuFile, string DllFile)
{
    private static Uri? PageUri(string page)
    {
        if (page.Length == 0) return null;
        if (!Uri.TryCreate(page, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || !uri.IsWellFormedOriginalString())
            throw new InvalidDataException("Expected an absolute HTTPS component page URL.");
        return uri;
    }

    // Missing or malformed optional metadata leaves the usual component
    // label, logo and descriptor rules in effect.
    internal static ComponentCardInfo? TryRead(string root, string id, string? installedBinary,
        Action<Exception>? report = null)
    {
        try { return Read(root, id, installedBinary); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            report?.Invoke(ex);
            return null;
        }
    }

    internal static ComponentCardInfo? Read(string root, string id, string? installedBinary)
    {
        if (!ComponentSwitches.ValidId(id) || id.ToLowerInvariant() is "core" or "infrastructure") return null;
        string path = PackagePaths.Resolve(root, $"config/{id.ToLowerInvariant()}/worldOverhaul.ini");
        if (!File.Exists(path)) return null;
        using var file = File.OpenRead(path);
        if (file.Length > 64 * 1024) throw new InvalidDataException("Component card exceeds 64 KiB.");
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        string text = new UTF8Encoding(false, true).GetString(bytes);

        string Field(string key)
        {
            string value = CurrentSettingsText.Read(text, key, inlineComments: false) ?? "";
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            else if (value.StartsWith('"') || value.EndsWith('"')) throw new InvalidDataException("Unpaired quote in " + key);
            return value.Trim();
        }
        string Relative(string key, params string[] extensions)
        {
            string value = Field(key).Replace('\\', '/');
            if (value.Length == 0) return "";
            PackagePaths.Resolve(root, value);
            if (!extensions.Contains(Path.GetExtension(value), StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected file type for " + key);
            return value;
        }

        string name = Field("name"), description = Field("description");
        if (name.Length is 0 or > 128 || description.Length > 1024)
            throw new InvalidDataException("Invalid component name or description length.");
        string dll = Relative("dllFile", ".dll");
        if (dll.Length == 0 || (installedBinary != null && !dll.Equals(installedBinary, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Card DLL does not match the installed component.");
        return new(name, Relative("icon", ".png", ".jpg", ".jpeg", ".dds"), description,
            PageUri(Field("page")), Relative("menuFile", ".menu"), dll);
    }
}
