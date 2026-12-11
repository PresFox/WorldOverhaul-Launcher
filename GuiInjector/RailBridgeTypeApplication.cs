using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// A type choice replaces structural parts in memory. DefinitionSave remains the
// sole publisher; templates, catalogues and the installed definition are read-only.
internal static class RailBridgeTypeApplication
{
    internal static readonly string[] StructuralTokens = ["CURVED_ALIGNMENT", "DECK_VERTICAL_OFFSET", "TRACK_VERTICAL_OFFSET",
        "PILLAR_DISTANCE", "PILLAR_SPACING", "PILLAR_END_CLEARANCE", "PILLAR_VERTICAL_OFFSET",
        "PILLARS_INSIDE_BUILDINGS_ONLY", "MAX_SPAN_LENGTH", "MIN_HEIGHT", "MAX_END_HEIGHT", "MESH_WIDTH_FACTOR",
        "PLACEMENT_CLEARANCE", "CROSSING_HEIGHT_TOLERANCE", "TEXTURE_V_SCALE"];
    static readonly string[] ModelTokens = ["PRIMARY_MODEL", "SECONDARY_MODEL", "PILLAR_MODEL"];
    static readonly Regex Marker = new(@"(?m)^[ \t]*# LAUNCHER_RAIL_BRIDGE_TYPE[^\r\n]*(?:\r?\n|$)");
    static readonly Regex WidthMarker = new(@"(?m)^[ \t]*#[ \t]*LAUNCHER_RAIL_BRIDGE_WIDTH_SCALE[^\r\n]*(?:\r?\n|$)");

    internal static void ValidateSelectedType(DefinitionDraft draft)
    {
        if (draft.Family != "rail_bridges") return;
        string runtime = Directory.GetParent(draft.Root)!.Parent!.FullName;
        // Only a confirmed type carries catalogue limits. Legacy/local geometry
        // and unavailable catalogues retain their existing parser validation.
        var type = RailBridgeTypeLibrary.Match(runtime, draft).Entry;
        if (type == null || (type.CompatibleRailClasses.Count == 0 && type.MaxSpeedKmh == null)) return;
        if (UnavailableReason(draft, type) is {} reason)
            throw new IOException(type.Name + ": " + reason + " Choose compatible settings or another bridge type.");
        if (type.MaxSpeedKmh is {} speed && double.TryParse(draft.Get("MAX_SPEED"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double current) && current > speed)
            throw new IOException($"{type.Name}: Maximum speed {speed:0.##} km/h; this definition uses {current:0.##} km/h.");
    }
    static readonly Regex OwnedAsset = new(@"\brbtype_[a-f0-9]{24}\.(?:nmfdebug|nmf|mtl|dds|png)\b", RegexOptions.IgnoreCase);

    internal static string? UnavailableReason(DefinitionDraft draft, RailBridgeTypeEntry type)
    {
        if (draft.Family != "rail_bridges") return "This type is for rail bridges.";
        if (!SupportsRailClass(type, draft.Get("RAIL_CLASS")))
            return "Compatible rail classes: " + string.Join(", ", type.CompatibleRailClasses) + ".";
        return null;
    }

    internal static bool SupportsRailClass(RailBridgeTypeEntry type, string? classId) =>
        type.CompatibleRailClasses.Count == 0 || type.CompatibleRailClasses.Contains(classId ?? "", StringComparer.OrdinalIgnoreCase);

    internal static void ChangeGuidewayClass(string runtimeRoot, DefinitionDraft draft, RailClassEntry selected)
    {
        if (!RailDefinitionKind.IsElevatedGuideway(draft.Family, draft.Get("RAIL_CLASS")) ||
            !RailDefinitionKind.IsGuidewayClass(selected.Id))
            throw new IOException("Choose a maglev or monorail guideway class.");

        var type = RailBridgeTypePicker.ReadChoices(runtimeRoot, true)
            .FirstOrDefault(candidate => SupportsRailClass(candidate, selected.Id));
        bool fromCatalogue = type != null;
        if (type == null)
        {
            var template = InfrastructureDefinitions.Read(draft.Root, draft.Family)
                .Where(entry => entry.Error == null && string.Equals(RoadText.Get(entry.Original, "RAIL_CLASS"),
                    selected.Id, StringComparison.OrdinalIgnoreCase)).OrderBy(entry => entry.Disabled).FirstOrDefault()
                ?? throw new IOException("No installed guideway template for " + selected.Name + ".");
            string folder = Path.GetDirectoryName(template.Path)!;
            string Asset(string key) => Configuration.Within(folder, RoadText.Get(template.Original, key)
                ?? throw new IOException("Missing " + key + " in " + template.Name + "."));
            var materials = ModelTokens.Select(key => key.Replace("MODEL", "MATERIAL", StringComparison.Ordinal));
            type = new(selected.Id, template.Name, folder, template.Path, template.Original,
                RoadText.Get(template.Original, "CURVED_ALIGNMENT") == null ? "straight" : "curved",
                [selected.Id], null, ModelTokens.ToDictionary(key => key, Asset), materials.ToDictionary(key => key, Asset),
                new Dictionary<string, string?>(), new Dictionary<string, string?>(), null, null, template.Original);
        }

        // The retained preview observes the existing draft. Publish to it only
        // after every replacement mesh and material has loaded successfully.
        var staged = new DefinitionDraft(draft.Root, draft.Family, draft.Source) {
            Text = draft.Text, LibrarySource = draft.LibrarySource, LayoutAssets = draft.LayoutAssets,
            ImportedAssets = draft.ImportedAssets, BridgeModels = draft.BridgeModels
        };
        staged.Set("POWER_MODE", "INTEGRATED");
        staged.ApplyRailClass(selected, type, updateRecipe: false);
        Apply(staged, type);
        if (!fromCatalogue) staged.Text = Marker.Replace(staged.Text, "");
        staged.Text = InfrastructureEdit.WithModifier(ConstructionResourceEdits.RestoreRecipe(staged.Text,
            type.ConstructionRecipe), InfrastructureEdit.Modifier(draft.Text));
        draft.LayoutAssets = staged.LayoutAssets;
        draft.ImportedAssets = staged.ImportedAssets;
        draft.BridgeModels = staged.BridgeModels;
        draft.BareIcon = staged.BareIcon ?? draft.BareIcon;
        draft.GeneratedLayoutIcon = null;
        draft.Text = staged.Text;
    }

    internal static void Apply(DefinitionDraft draft, RailBridgeTypeEntry type)
    {
        if (UnavailableReason(draft, type) is {} reason) throw new IOException(reason);
        if (!Regex.IsMatch(type.Id, @"^[A-Za-z0-9_-]+$")) throw new IOException("Invalid rail bridge type identity.");
        byte[]? icon = null;
        if (type.IconPath is {} iconPath)
        {
            var file = new FileInfo(iconPath);
            if (!file.Exists || file.Length > DefinitionIcon.MaxBytes)
                throw new IOException("Missing or oversized bridge type icon: " + file.Name);
            icon = DefinitionIcon.Prepare(File.ReadAllBytes(iconPath));
        }
        string nextText = DefinitionDraft.ClampRailSpeed(RailBridgeWidthCosts.ResetType(draft.Text), draft.ReadRailClass(), type);
        string newline = draft.Newline;
        var assets = new Dictionary<string, byte[]>(draft.LayoutAssets, StringComparer.OrdinalIgnoreCase);
        var imported = new Dictionary<string, byte[]>(draft.ImportedAssets, StringComparer.OrdinalIgnoreCase);
        var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        string Local(string absolute) => Configuration.Within(type.Folder, Path.GetRelativePath(type.Folder, absolute));
        string Stage(string source, bool material)
        {
            source = Local(source);
            if (staged.TryGetValue(source, out string? existing)) return existing;
            var info = new FileInfo(source);
            if (!info.Exists || info.Length > 64L * 1024 * 1024) throw new IOException("Missing or oversized bridge type asset: " + info.Name);
            totalBytes += info.Length;
            if (totalBytes > 256L * 1024 * 1024) throw new IOException("Bridge type dependencies exceed 256 MiB.");
            byte[] data;
            if (material)
            {
                string text = File.ReadAllText(source);
                text = CatalogueMaterialTuning.TextureLine.Replace(text, match =>
                {
                    // MTL-local references travel with this type. Native media references
                    // retain their spelling and remain owned by the game installation.
                    if (!match.Groups["kind"].Value.Contains("MTL", StringComparison.OrdinalIgnoreCase)) return match.Value;
                    string relative = match.Groups["file"].Value.Trim().Trim('"');
                    string texture = Configuration.Within(Path.GetDirectoryName(source)!, relative);
                    string name = Stage(texture, false);
                    var file = match.Groups["file"];
                    int offset = file.Index - match.Index;
                    return match.Value[..offset] + name + match.Value[(offset + file.Length)..];
                });
                data = Encoding.UTF8.GetBytes(text);
            }
            else data = File.ReadAllBytes(source);
            string extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension is not (".nmf" or ".mtl" or ".dds" or ".png" or ".nmfdebug"))
                throw new IOException("Unsupported bridge type dependency: " + extension);
            // Flat staging also works with the shared cost preview and Save pipeline.
            string alias = "rbtype_" + Convert.ToHexString(SHA256.HashData(data))[..24].ToLowerInvariant() + extension;
            if (assets.TryGetValue(alias, out var prior) && !prior.AsSpan().SequenceEqual(data))
                throw new IOException("Conflicting bridge type asset: " + alias);
            if (imported.TryGetValue(alias, out prior) && !prior.AsSpan().SequenceEqual(data))
                throw new IOException("Conflicting imported bridge type asset: " + alias);
            string installed = Configuration.Within(draft.AssetFolder, alias);
            if (File.Exists(installed) && !File.ReadAllBytes(installed).AsSpan().SequenceEqual(data))
                throw new IOException("Conflicting local bridge type asset: " + alias);
            assets[alias] = data; imported[alias] = data; staged[source] = alias;
            return alias;
        }
        string Replace(string text, string key, string? value)
        {
            if (value != null && (value.Contains('\r') || value.Contains('\n'))) throw new IOException("Invalid bridge type property: " + key);
            text = BridgeStructure.Remove(text, key);
            return value == null ? text : text + (text.EndsWith('\n') ? "" : newline) + "$" + key +
                (value.Length > 0 ? " " + value : "") + newline;
        }
        foreach (string key in StructuralTokens)
        {
            // Explicit null/false is an instruction to remove the token, not a
            // missing value that an editor default may restore.
            if (!type.RequiredTokens.TryGetValue(key, out string? value))
            {
                value = RoadText.Get(type.DefinitionText, key);
                if (value == null && type.EditorDefaults.TryGetValue(key, out string? fallback)) value = fallback;
            }
            nextText = Replace(nextText, key, value);
        }
        foreach (string key in ModelTokens)
        {
            string materialKey = key.Replace("MODEL", "MATERIAL", StringComparison.Ordinal);
            if (!type.Models.TryGetValue(key, out string? model) || !type.Materials.TryGetValue(materialKey, out string? material))
                throw new IOException("Bridge type needs " + DefinitionDraft.Label(key) + " and its material.");
            nextText = Replace(nextText, key, Stage(model, false));
            nextText = Replace(nextText, materialKey, Stage(material, true));
        }
        bool spanOnly = RoadText.Get(nextText, "PILLARS_INSIDE_BUILDINGS_ONLY") != null;
        if (spanOnly != (RoadText.Get(nextText, "MAX_SPAN_LENGTH") != null))
            throw new IOException("Bridge type must pair its building-only pillars and maximum span length.");
        // A newly selected type starts at its authored width. Its old scale
        // provenance cannot describe these replacement structural models.
        nextText = WidthMarker.Replace(Marker.Replace(nextText, ""), "");
        nextText += (nextText.EndsWith('\n') ? "" : newline) + "# LAUNCHER_RAIL_BRIDGE_TYPE " + type.Id + newline;
        PruneDetachedAssets(draft, nextText, assets, imported);
        // Clear pending overrides for the replaced structural parts.
        var models = new Dictionary<string, byte[]>(draft.BridgeModels);
        foreach (string key in ModelTokens) models.Remove(key);
        draft.LayoutAssets = assets;
        draft.ImportedAssets = imported;
        draft.BridgeModels = models;
        if (icon != null)
        {
            draft.BareIcon = icon;
            draft.GeneratedLayoutIcon = null;
        }
        draft.Text = nextText;
    }

    internal static void PruneDetachedAssets(DefinitionDraft draft, string text,
        Dictionary<string, byte[]> assets, Dictionary<string, byte[]> imported)
    {
        var retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        void References(string content)
        {
            foreach (Match match in OwnedAsset.Matches(content))
                if (retained.Add(match.Value)) pending.Enqueue(match.Value);
        }
        References(text);
        // Non-type materials may share a staged texture. Keep those references
        // conservatively, including existing local materials not changed here.
        foreach (var (name, data) in assets.Concat(imported))
            if (name.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase) && !OwnedAsset.IsMatch(name))
                References(Encoding.UTF8.GetString(data));
        if (Directory.Exists(draft.AssetFolder))
            foreach (string path in Directory.EnumerateFiles(draft.AssetFolder, "*.mtl"))
                if (!OwnedAsset.IsMatch(Path.GetFileName(path))) References(RoadText.BoundedText(path));
        while (pending.TryDequeue(out string? name))
        {
            if (!name.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase)) continue;
            if (assets.TryGetValue(name, out var data) || imported.TryGetValue(name, out data))
                References(Encoding.UTF8.GetString(data));
            else
            {
                string path = Configuration.Within(draft.AssetFolder, name);
                if (File.Exists(path)) References(RoadText.BoundedText(path));
            }
        }
        foreach (string name in assets.Keys.Concat(imported.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
            if (OwnedAsset.Match(name) is { Success: true } match && match.Value.Length == name.Length && !retained.Contains(name))
            { assets.Remove(name); imported.Remove(name); }
    }
}
