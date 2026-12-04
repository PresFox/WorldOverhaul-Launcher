namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>
/// A building's renderconfig.ini. The first whitespace-separated token of a line is the key;
/// MODEL and MATERIAL are the only keys the editor needs, both relative to the building folder.
/// <see cref="Lines"/> keeps the file verbatim for the placeholder window.
/// </summary>
public sealed record RenderConfig(string? Model, string? Material, IReadOnlyList<string> Lines)
{
    public static RenderConfig Empty { get; } = new(null, null, Array.Empty<string>());
}

public static class RenderConfigParser
{
    public static RenderConfig Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FromLines(text.Split('\n'));
    }

    /// <summary>Parses an already-split set of lines (the native building's synthesised
    /// <c>buildingtypes.ini</c> block, for example), with the same last-wins semantics as
    /// <see cref="Parse"/>.</summary>
    public static RenderConfig FromLines(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var kept = new List<string>(lines.Count);
        string? model = null;
        string? material = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            kept.Add(line);
            var fields = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;
            var value = fields[1].Trim();
            if (value.Length == 0) continue;
            if (fields[0].Equals("MODEL", StringComparison.OrdinalIgnoreCase)) model = value;
            else if (fields[0].Equals("MATERIAL", StringComparison.OrdinalIgnoreCase)) material = value;
        }
        return new RenderConfig(model, material, kept);
    }
}
