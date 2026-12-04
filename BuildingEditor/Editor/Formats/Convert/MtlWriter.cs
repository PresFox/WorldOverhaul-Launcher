namespace WorldOverhaul.BuildingEditor.Formats.Convert;

/// <summary>
/// Writes the game-format MTL for a converted model: one <c>$SUBMATERIAL</c> block per material in
/// NMF order, the same template as <c>make_asset.py</c>'s <c>material_mtl</c>. The file uses CRLF
/// line endings exactly as the generator's Windows text-mode write produces.
/// </summary>
public static class MtlWriter
{
    /// <summary>Materials whose diffuse path is relative to <c>media_soviet</c> (<c>$TEXTURE 0</c>).</summary>
    public static string Write(IReadOnlyList<(string Name, string DiffuseRelativeToMedia)> materials)
    {
        ArgumentNullException.ThrowIfNull(materials);
        return Write(materials.Select(m => (m.Name, m.DiffuseRelativeToMedia, false)).ToList());
    }

    /// <summary>Materials whose diffuse is either relative to <c>media_soviet</c> (<c>$TEXTURE 0</c>) or,
    /// with <c>BesideMtl</c> set, a file name the game resolves beside the MTL (<c>$TEXTURE_MTL 0</c>),
    /// which is what a building folder outside <c>media_soviet</c> needs.</summary>
    public static string Write(IReadOnlyList<(string Name, string Diffuse, bool BesideMtl)> materials)
    {
        ArgumentNullException.ThrowIfNull(materials);
        var blocks = new string[materials.Count];
        for (int i = 0; i < materials.Count; i++) blocks[i] = Block(materials[i]);
        return Complete(blocks);
    }

    public sealed record Material(string Name, string Diffuse, string Specular, string Normal);

    /// <summary>Self-contained imported materials: all three maps resolve beside the MTL.</summary>
    public static string Write(IReadOnlyList<Material> materials) =>
        Complete(materials.Select(m => Block(m.Name, m.Diffuse, true, m.Specular, m.Normal, true, true)));

    /// <summary>Expresses legacy building materials in game syntax for a temporary preview.</summary>
    internal static string WriteBuildingPreview(IEnumerable<MaterialDefinition> materials) =>
        Complete(materials.Select(m => Block(m.Name, m.DiffuseTexture ?? "blankdiffuse.dds",
            m.DiffuseTexture != null && m.DiffuseRelativeToMtl, "blankspecular.dds", "blankbump.dds", false, false,
            m.DiffuseColor ?? new System.Numerics.Vector4(.75f, .75f, .75f, 1))));

    // $END terminates the whole native material file, not an individual submaterial.
    static string Complete(IEnumerable<string> blocks) => string.Join("\r\n\r\n", blocks) + "\r\n\r\n$END\r\n";

    static string Block((string Name, string Diffuse, bool BesideMtl) material) =>
        Block(material.Name, material.Diffuse, material.BesideMtl, "blankspecular.dds", "blankbump.dds", false, false);

    static string Block(string name, string diffuse, bool besideMtl, string specular, string normal, bool localMaps, bool imported,
        System.Numerics.Vector4? diffuseColor = null) => string.Join("\r\n", new[]
    {
        $"$SUBMATERIAL {name}",
        (besideMtl ? "$TEXTURE_MTL 0 " : "$TEXTURE 0 ") + diffuse,
        (localMaps ? "$TEXTURE_MTL 1 " : "$TEXTURE 1 ") + specular,
        (localMaps ? "$TEXTURE_MTL 2 " : "$TEXTURE 2 ") + normal,
        "",
        diffuseColor is { } c ? FormattableString.Invariant($"$DIFFUSECOLOR {c.X:F6} {c.Y:F6} {c.Z:F6} {c.W:F6}") :
            imported ? "$DIFFUSECOLOR 1.000000 1.000000 1.000000 1.000000" : "$DIFFUSECOLOR 0.850000 0.850000 0.850000 1.000000",
        imported ? "$SPECULARCOLOR 1.000000 1.000000 1.000000 1.000000" : "$SPECULARCOLOR 0.350000 0.350000 0.350000 1.000000",
        "$AMBIENTCOLOR 0.850000 0.850000 0.850000 1.000000",
        "",
        "$SPECULARPOWER 2.000000",
    });
}
