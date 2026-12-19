namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>
/// A building's main model, first skin and optional night assets.
/// <see cref="Lines"/> keeps the original directives, including alternate skins.
/// </summary>
public sealed record RenderConfig(string? Model, string? Material, IReadOnlyList<string> Lines)
{
    public static RenderConfig Empty { get; } = new(null, null, Array.Empty<string>());
    public string? EmissiveMaterial { get; init; }
    public string? EmissiveModel { get; init; }
}

public static class RenderConfigParser
{
    public static RenderConfig Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return FromLines(text.Split('\n'));
    }

    /// <summary>Parses an already-split set of lines (the native building's synthesised
    /// <c>buildingtypes.ini</c> block, for example).</summary>
    public static RenderConfig FromLines(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var kept = new List<string>(lines.Count);
        string? model = null;
        string? material = null;
        string? emissiveMaterial = null, emissiveModel = null;
        int skins = 0;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            kept.Add(line);
            var fields = line.TrimStart('\uFEFF').Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2) continue;
            var value = fields[1].Trim();
            if (value.Length > 0 && value[0] is '"' or '\'')
            {
                int end = value.IndexOf(value[0], 1);
                if (end > 0) value = value[1..end];
            }
            else
            {
                for (int i = 1; i < value.Length; ++i)
                    if (char.IsWhiteSpace(value[i - 1]) && (value[i] is ';' or '#' || value.AsSpan(i).StartsWith("//")))
                    {
                        value = value[..i].TrimEnd();
                        break;
                    }
            }
            if (value.Length == 0) continue;
            if (fields[0].Equals("MODEL", StringComparison.OrdinalIgnoreCase)) model = value;
            else if (fields[0].Equals("MATERIAL", StringComparison.OrdinalIgnoreCase))
            {
                material ??= value;
                ++skins;
            }
            // A second skin's night material must never be applied to the first skin.
            else if (skins <= 1 && fields[0].Equals("MATERIALEMISSIVE", StringComparison.OrdinalIgnoreCase))
                emissiveMaterial ??= value;
            else if (fields[0].Equals("MODELEMISSIVE", StringComparison.OrdinalIgnoreCase))
                emissiveModel ??= value;
        }
        return new RenderConfig(model, material, kept) { EmissiveMaterial = emissiveMaterial, EmissiveModel = emissiveModel };
    }
}
