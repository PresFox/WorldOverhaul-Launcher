using System.Globalization;
using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>
/// One material block of an MTL file. <see cref="DiffuseTexture"/> is the slot 0 texture;
/// <see cref="DiffuseRelativeToMtl"/> says whether that path resolves against the MTL's own folder
/// (Wavefront "map_Kd" and the game's "$TEXTURE_MTL") or against the media root ("$TEXTURE").
/// </summary>
public sealed record MaterialDefinition(string Name, string? DiffuseTexture, bool DiffuseRelativeToMtl, Vector4? DiffuseColor);

/// <summary>Parses both material grammars found in media_soviet: the game's "$" blocks and Wavefront.</summary>
public static class MtlMaterials
{
    public static IReadOnlyList<MaterialDefinition> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var materials = new List<MaterialDefinition>();
        string? name = null;
        string? diffuseTexture = null;
        bool diffuseRelativeToMtl = false;
        Vector4? diffuseColor = null;
        bool open = false;

        void Flush()
        {
            if (open && !string.IsNullOrEmpty(name)) materials.Add(new MaterialDefinition(name!, diffuseTexture, diffuseRelativeToMtl, diffuseColor));
            name = null;
            diffuseTexture = null;
            diffuseRelativeToMtl = false;
            diffuseColor = null;
            open = false;
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith('#')) continue;
            var head = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            string keyword = head[0].ToUpperInvariant();
            string rest = head.Length > 1 ? head[1].Trim() : "";
            switch (keyword)
            {
                case "$SUBMATERIAL":
                case "NEWMTL":
                    Flush();
                    name = rest;
                    open = true;
                    break;
                case "$TEXTURE":
                case "$TEXTURE_MTL":
                case "$TEXTURE_NOMIP":
                case "$TEXTURE_NOMIP_MTL":
                {
                    var fields = rest.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length < 2) throw new InvalidDataException($"Material {name ?? "?"}: {keyword} needs a slot and a path.");
                    if (!int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot))
                        throw new InvalidDataException($"Material {name ?? "?"}: {keyword} has the invalid slot \"{fields[0]}\".");
                    if (slot == 0) { diffuseTexture = fields[1].Trim(); diffuseRelativeToMtl = keyword is "$TEXTURE_MTL" or "$TEXTURE_NOMIP_MTL"; }
                    break;
                }
                case "MAP_KD":
                    if (open) { diffuseTexture = rest; diffuseRelativeToMtl = true; }
                    break;
                case "$DIFFUSECOLOR":
                case "KD":
                    if (open) diffuseColor = Colour(rest, keyword == "$DIFFUSECOLOR");
                    break;
                case "$END":
                    Flush();
                    break;
                default:
                    break;   // Every other directive is irrelevant to loading a building.
            }
        }
        Flush();
        return materials;
    }

    /// <summary>"$DIFFUSECOLOR r g b a" or Wavefront "Kd r g b"; a missing alpha is opaque.</summary>
    static Vector4 Colour(string text, bool fourComponents)
    {
        var fields = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int count = Math.Min(fourComponents ? 4 : 3, fields.Length);
        if (count < 3) throw new InvalidDataException("A diffuse colour needs three or four components: " + text);
        var values = new float[4];
        for (int i = 0; i < count; i++)
            if (!float.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                throw new InvalidDataException($"The diffuse colour component \"{fields[i]}\" is not a number.");
        if (count == 3) values[3] = 1f;
        return new Vector4(values[0], values[1], values[2], values[3]);
    }
}
