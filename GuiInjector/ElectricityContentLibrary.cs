using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace WorldOverhaul.Injector;
internal sealed record ElectricityContentEntry(string Id, string Name, string Category, string Source,
    string Folder, string PreviewPath, JsonObject Data)
{
    internal bool IsNative => Source.Equals("Native", StringComparison.OrdinalIgnoreCase);
}
internal sealed class ElectricityContentDraft
{
    internal ElectricityContentEntry Entry { get; }
    internal bool IsNew { get; set; }
    internal bool IsBlank { get; }
    internal bool RequiresSharedSaveConfirmation => !IsNew;
    internal JsonObject Data { get; }
    internal byte[] OriginalCatalogue { get; }
    internal Dictionary<string, byte[]> OriginalAssets { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<Vector3> Attachments { get; }
    readonly List<Vector3> originalAttachments;
    readonly Vector3? originalReference;
    internal Vector3? WireReference { get; set; }
    internal byte[]? PendingPreview { get; set; }
    internal Dictionary<string, byte[]> PendingAssets { get; } = new();
    internal CatalogueReplacementAssets Replacements { get; } = new();
    internal Dictionary<string, string> ImportedModels { get; } = new();
    internal Dictionary<string, string> ImportedMaterials { get; } = new();
    internal Dictionary<string, string> ImportedMaterialTexts { get; } = new();
    internal string Name { get => Data["name"]?.GetValue<string>() ?? ""; set => Data["name"] = value; }
    internal IReadOnlyList<string> Roles => (Data["models"]?.AsObject() ?? new()).Select(p => p.Key).ToArray();
    internal ElectricityContentDraft(ElectricityContentEntry entry, byte[] original, bool blank = false)
    {
        Entry = entry; OriginalCatalogue = original; Data = (JsonObject)entry.Data.DeepClone(); IsBlank = blank;
        Attachments = (Data["wire_attachments"]?.AsArray() ?? new()).Select(p => Point(p!)).ToList();
        originalAttachments = Attachments.ToList();
        WireReference = Data["wire_reference"] is JsonObject point ? Point(point) : null;
        originalReference = WireReference;
        if (!blank) foreach (string path in Directory.EnumerateFiles(entry.Folder, "*", SearchOption.AllDirectories)) {
            string relative = Path.GetRelativePath(entry.Folder, path);
            OriginalAssets[relative] = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Local(relative)));
        }
    }
    internal string Asset(string role) => ImportedModels.TryGetValue(role, out var imported) ? imported : Local(Data["models"]?[role]?.GetValue<string>() ?? throw new IOException("Missing model: " + role));
    internal JsonObject Owner(string? variantId = null)
    {
        JsonObject owner = Data;
        if (variantId != null) owner = Data["variants"]?.AsArray().OfType<JsonObject>().FirstOrDefault(v => v["id"]?.GetValue<string>() == variantId)
            ?? throw new IOException("Unknown appearance: " + variantId);
        return owner;
    }
    JsonObject Material(string role, string? variantId) => Owner(variantId)["materials"]?[role]?.AsObject() ?? throw new IOException("Missing material: " + role);
    internal static string MaterialKey(string role, string? variantId) => (variantId ?? "default") + ":" + role;
    internal string MaterialPath(string role, string? variantId = null) => ImportedMaterials.TryGetValue(MaterialKey(role, variantId), out var imported) ? imported : Local(Material(role, variantId)["material"]!.GetValue<string>());
    internal string MaterialText(string role, string? variantId = null) {
        if (ImportedMaterialTexts.TryGetValue(MaterialKey(role, variantId), out var imported)) return imported;
        string relative = Material(role, variantId)["material"]!.GetValue<string>();
        return PendingAssets.TryGetValue(relative, out var pending) ? Encoding.UTF8.GetString(pending) : CatalogueMaterial.Read(Material(role, variantId), Entry.Folder);
    }
    internal void CheckAssets(bool allowAdded = false)
    {
        if (IsBlank) {
            if (Path.Exists(Entry.Folder)) throw new IOException("The new electricity draft's temporary asset path is no longer empty. Reopen before saving.");
            return;
        }
        var current = Directory.EnumerateFiles(Entry.Folder, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(Entry.Folder, p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // New staged files are permitted only if this draft owns them.
        current.ExceptWith(PendingAssets.Keys.Select(p => p.Replace('/', Path.DirectorySeparatorChar)));
        if (!allowAdded && !current.SetEquals(OriginalAssets.Keys)) throw new IOException("Electricity asset folder changed outside the editor. Reopen before saving.");
        foreach (var asset in OriginalAssets) {
            string path = Local(asset.Key);
            if (!File.Exists(path) || !System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(asset.Value))
                throw new IOException("Electricity asset changed outside the editor. Reopen before saving: " + asset.Key);
        }
    }
    IEnumerable<JsonObject> Appearances()
    {
        yield return Data;
        if (Data["variants"] is JsonArray variants)
            foreach (var owner in variants.OfType<JsonObject>()) yield return owner;
    }
    void Require(string relative)
    {
        string path = Local(relative);
        if (!PendingAssets.ContainsKey(relative) && !File.Exists(path)) throw new IOException("Missing electricity asset: " + relative);
    }
    byte[] Bytes(string relative) => PendingAssets.TryGetValue(relative, out var pending) ? pending : File.ReadAllBytes(Local(relative));

    internal void ValidateModels()
    {
        foreach (var owner in Appearances()) {
            if (owner["models"] is not JsonObject models) continue;
            foreach (var (role, model) in models) {
                string? relative = model?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(relative)) throw new IOException("Choose a model for " + role + ".");
                Require(relative);
                _ = WorldOverhaul.BuildingEditor.Formats.NmfReader.Read(Bytes(relative), relative);
            }
        }
    }

    internal void ValidateMaterials(bool wires)
    {
        foreach (var owner in Appearances()) {
            if (owner["models"] is JsonObject models && !wires)
                foreach (var (role, _) in models)
                    if (owner["materials"]?[role] is not JsonObject) throw new IOException("Choose a material for " + role + ".");
            if (owner["materials"] is not JsonObject materials) continue;
            foreach (var (role, binding) in materials) {
                if ((role == "wires") != wires) continue;
                string? relative = binding?["material"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(relative)) throw new IOException("Choose a material for " + role + ".");
                Require(relative);
                string text = PendingAssets.TryGetValue(relative, out var bytes) ? Encoding.UTF8.GetString(bytes) : CatalogueMaterial.Read(binding!.AsObject(), Entry.Folder);
                ElectricityContentLibrary.ValidateMaterialText(text);
                foreach (System.Text.RegularExpressions.Match line in CatalogueMaterialTuning.TextureLine.Matches(text)) {
                    string texture = line.Groups["file"].Value.Trim().Trim('"');
                    string resolved = Configuration.Within(Path.GetDirectoryName(Local(relative))!, texture);
                    string textureRelative = Path.GetRelativePath(Entry.Folder, resolved).Replace(Path.DirectorySeparatorChar, '/');
                    Require(textureRelative);
                    ElectricityContentLibrary.ValidateTexture(Bytes(textureRelative), textureRelative);
                }
            }
        }
        if (!wires) foreach (var owner in Appearances())
            if (owner["textures"] is JsonArray textures) foreach (var texture in textures) Require(texture!.GetValue<string>());
    }
    internal void ValidateAssets()
    {
        ValidateModels(); ValidateMaterials(false); ValidateMaterials(true);
    }
    internal string Local(string relative) => Configuration.Within(Entry.Folder, relative);
    internal void AddPoint(Vector3 point)
    {
        Attachments.Add(point);
        if (Data["wire_endpoint_order"] is JsonArray order) order.Add(Attachments.Count - 1);
    }
    internal void SetPoint(int index, Vector3 point) => Attachments[index] = point;
    internal void RemovePoint(int index)
    {
        Attachments.RemoveAt(index);
        if (Data["wire_endpoint_order"] is JsonArray order)
            Data["wire_endpoint_order"] = new JsonArray(order.Select(n => n!.GetValue<int>()).Where(i => i != index).Select(i => (JsonNode?)JsonValue.Create(i > index ? i - 1 : i)).ToArray());
    }
    internal void MovePoint(int index, int destination)
    {
        if (destination < 0 || destination >= Attachments.Count) throw new ArgumentOutOfRangeException(nameof(destination));
        var identities = Enumerable.Range(0, Attachments.Count).ToList();
        int identity = identities[index]; identities.RemoveAt(index); identities.Insert(destination, identity);
        var point = Attachments[index]; Attachments.RemoveAt(index); Attachments.Insert(destination, point);
        if (Data["wire_endpoint_order"] is JsonArray order)
            Data["wire_endpoint_order"] = new JsonArray(order.Select(n => (JsonNode?)JsonValue.Create(identities.IndexOf(n!.GetValue<int>()))).ToArray());
    }
    internal string? NameIssue() => string.IsNullOrWhiteSpace(Name) || Name.Length > 120 || Name.Any(char.IsControl)
        ? "Enter a name of up to 120 characters." : null;
    internal string? DimensionIssue(string property) => Data[property] != null &&
        (Data[property] is not JsonValue v || !v.TryGetValue<double>(out var value) || !double.IsFinite(value) || value <= 0)
        ? "Enter a positive number or leave the field empty." : null;
    internal void ValidateRecipes()
    {
        foreach (var owner in Appearances()) CatalogueRecipeEditor.Validate(owner);
    }
    internal JsonObject Prepared()
    {
        if (NameIssue() is {} issue) throw new IOException(issue);
        foreach (string property in new[] { "diameter_m", "model_extent_factor" })
            if (DimensionIssue(property) is {} problem) throw new IOException(property + ": " + problem);
        ValidateRecipes();
        foreach (var p in Attachments) Validate(p);
        if (WireReference is Vector3 reference) Validate(reference);
        var result = (JsonObject)Data.DeepClone();
        if (!Attachments.SequenceEqual(originalAttachments)) result["wire_attachments"] = new JsonArray(Attachments.Select(p => (JsonNode?)JsonPoint(p)).ToArray());
        if (WireReference != originalReference) { if (WireReference is Vector3 p) result["wire_reference"] = JsonPoint(p); else result.Remove("wire_reference"); }
        if (result["wire_endpoint_order"] is JsonArray order) {
            var indexes = order.Select(n => n!.GetValue<int>()).Order().ToArray();
            if (!indexes.SequenceEqual(Enumerable.Range(0, Attachments.Count))) throw new IOException("Wire endpoint order must contain each attachment exactly once.");
        }
        return result;
    }
    static void Validate(Vector3 point) { if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z)) throw new IOException("Attachment coordinates must be finite numbers."); }
    static Vector3 Point(JsonNode p) => new(p["x"]!.GetValue<float>(), p["y"]!.GetValue<float>(), p["z"]!.GetValue<float>());
    static JsonObject JsonPoint(Vector3 p) => new() { ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z };
}
internal sealed class ElectricityContentLibrary
{
    readonly string root, catalogue, media;
    internal string GameRoot => Path.GetDirectoryName(media)!;
    internal ElectricityContentLibrary(string runtimeRoot)
    {
        root = Configuration.Within(runtimeRoot, "vfx/infrastructure/content/electricity");
        media = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(runtimeRoot))!, "media_soviet");
        catalogue = Configuration.Within(root, "electricity.json");
    }
    internal IReadOnlyList<ElectricityContentEntry> Entries => Load();
    internal IReadOnlyList<ElectricityContentEntry> Load()
    {
        var document = Parse(Read());
        _ = CatalogueIdentity.NextId(Items(document));
        _ = CatalogueIdentity.EraSupported(document);
        var entries = Items(document).OfType<JsonObject>().Select(Entry).ToArray();
        if (entries.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Length) throw new IOException("Duplicate electricity catalogue identifiers.");
        return entries.OrderBy(e => e.Category).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    ElectricityContentEntry Entry(JsonObject data)
    {
        string folder = Configuration.Within(root, Text(data, "asset_directory"));
        string preview = data["preview"] is JsonValue p && !string.IsNullOrWhiteSpace(p.GetValue<string>()) ? Configuration.Within(folder, p.GetValue<string>()) : "";
        string identity = CatalogueIdentity.Reference(data);
        if (Text(data, "asset_directory") != identity) throw new IOException("Electricity asset directory must match its identifier: " + identity);
        return new(identity, Text(data, "name"), Text(data, "category"), CatalogueIdentity.Source(data), folder, preview, (JsonObject)data.DeepClone());
    }
    internal ElectricityContentDraft Edit(ElectricityContentEntry entry)
    {
        byte[] bytes = Read();
        var current = Items(Parse(bytes)).OfType<JsonObject>().SingleOrDefault(e => CatalogueIdentity.Reference(e) == entry.Id) ?? throw new IOException("Catalogue entry no longer exists.");
        if (!JsonNode.DeepEquals(current, entry.Data)) throw new IOException("Electricity catalogue changed. Refresh before editing.");
        return new(Entry(current), bytes);
    }
    internal ElectricityContentDraft CopyDraft(ElectricityContentEntry entry)
    {
        var draft = Edit(entry); draft.IsNew = true;
        draft.Name += " - Copy";
        CatalogueIdentity.ApplyAssetMetadata(draft.Data,null);
        draft.Data.Remove("native");
        foreach (string key in new[] { "id", "internal_name", "asset_directory" }) draft.Data.Remove(key);
        return draft;
    }
    internal ElectricityContentDraft NewDraft(string category)
    {
        if (category is not ("overhead" or "underground")) throw new ArgumentException("Choose overhead or underground electricity.", nameof(category));
        byte[] original = Read();
        var models = new JsonObject(); var materials = new JsonObject();
        foreach (string role in category == "overhead" ? new[] { "pylon" } : new[] { "cable", "portal" }) {
            models[role] = "";
            materials[role] = new JsonObject { ["material"] = "" };
        }
        var data = new JsonObject {
            ["name"] = "", ["source"] = "Custom", ["category"] = category,
            ["models"] = models, ["materials"] = materials, ["textures"] = new JsonArray(),
            ["construction_phases"] = new JsonArray()
        };
        if (category == "overhead") {
            materials["wires"] = new JsonObject { ["material"] = "" };
            data["wire_attachments"] = new JsonArray(); data["model_extent_factor"] = 1.0;
        }
        // This virtual source folder is never created. Imported bytes remain in
        // the draft until Save allocates the real catalogue identity and folder.
        string folder = Configuration.Within(root, ".blank-" + Guid.NewGuid().ToString("N"));
        return new(new ElectricityContentEntry("", "", category, "Custom", folder, "", data), original, blank: true) { IsNew = true };
    }
    static (byte[] Bytes,JsonObject Dimensions) ReadModel(ElectricityContentDraft draft,string role,string path)
    {
        if (!draft.Roles.Contains(role) || !Path.GetExtension(path).Equals(".nmf", StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose an NMF model for an existing model role.");
        byte[] bytes = ImportBytes(path);
        var model = WorldOverhaul.BuildingEditor.Formats.NmfReader.Read(bytes, path); var extent = model.Bounds.Extent;
        if (model.Bounds.IsEmpty || !float.IsFinite(extent.X) || !float.IsFinite(extent.Y) || !float.IsFinite(extent.Z)) throw new IOException("Invalid model bounds.");
        return (bytes,new JsonObject { ["width_m"] = extent.X, ["height_m"] = extent.Y, ["length_m"] = extent.Z });
    }

    static void SetModel(ElectricityContentDraft draft,string role,string path,string relative,(byte[] Bytes,JsonObject Dimensions) model)
    {
        if (draft.Data["model_dimensions"] is not JsonObject) draft.Data["model_dimensions"] = new JsonObject();
        draft.Data["model_dimensions"]![role] = model.Dimensions;
        draft.PendingAssets[relative] = model.Bytes;
        draft.Data["models"]![role] = relative;
        draft.ImportedModels[role] = path;
    }

    internal void ImportModel(ElectricityContentDraft draft, string role, string path)
    {
        string relative = "import_" + Guid.NewGuid().ToString("N") + "/" + Path.GetFileName(path);
        SetModel(draft,role,Path.GetFullPath(path),relative,ReadModel(draft,role,path));
    }

    internal void ImportReplacement(ElectricityContentDraft draft,string role,string modelPath,string materialPath,string? variantId)
    {
        var model = ReadModel(draft,role,modelPath);
        string absolute = Path.GetFullPath(modelPath);
        string relative = "import_" + Guid.NewGuid().ToString("N") + "/" + Path.GetFileName(absolute);
        // All model bytes and metadata are ready. The material importer validates its
        // full DDS set before committing the paired files to this detached draft.
        ImportMaterial(draft,role,materialPath,variantId,Path.ChangeExtension(relative,".mtl"));
        SetModel(draft,role,absolute,relative,model);
        draft.Replacements.Track([relative]);
        draft.Replacements.Pair(Path.ChangeExtension(relative,".mtl"));
    }

    internal void ImportTextureEdit(ElectricityContentDraft draft, string role, string path, string? variantId)
    {
        string previous = draft.MaterialPath(role, variantId);
        string relative = draft.Owner(variantId)["materials"]![role]!["material"]!.GetValue<string>();
        // A newly imported pair already owns an unpublished sibling MTL. An existing
        // catalogue binding may be shared by other appearances and needs a fresh path.
        ImportMaterial(draft, role, path, variantId, draft.Replacements.IsPaired(relative) ? relative : null, previous);
    }

    internal void ImportMaterial(ElectricityContentDraft draft, string role, string path, string? variantId = null,
        string? relativePath = null, string? previousMaterialPath = null)
    {
        var owner = draft.Owner(variantId);
        if (owner["materials"]?[role] is not JsonObject || !Path.GetExtension(path).Equals(".mtl", StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose an MTL for an existing material role.");
        string originalText = Encoding.UTF8.GetString(ImportBytes(path)).TrimStart('\uFEFF');
        _ = NormalizeMaterial(originalText);
        relativePath ??= "import_" + Guid.NewGuid().ToString("N") + "/" + Path.GetFileName(path);
        string folder = relativePath[..relativePath.LastIndexOf('/')];
        var assets = new Dictionary<string, byte[]>();
        var textures = new List<string>();
        int textureIndex = 0;
        string text = CatalogueMaterialTuning.TextureLine.Replace(originalText, match => {
            string token = match.Groups["kind"].Value;
            string texture = CatalogueMaterialTuning.TexturePath(match, Path.GetFullPath(path), media);
            if (!Path.GetExtension(texture).Equals(".dds", StringComparison.OrdinalIgnoreCase)) throw new IOException("Material textures must be DDS files.");
            string ownedName = "texture_" + textureIndex++ + ".dds";
            string relative = folder + "/" + ownedName;
            byte[] textureBytes = ImportBytes(texture); ValidateTexture(textureBytes, Path.GetFileName(texture));
            assets[relative] = textureBytes; textures.Add(relative);
            string local = token.Contains("MTL", StringComparison.OrdinalIgnoreCase) ? token : token + "_MTL";
            return match.Groups["indent"].Value + "$" + local + " " + match.Groups["slot"].Value + " " + ownedName + match.Groups["tail"].Value;
        });
        if (textures.Count == 0) throw new IOException("The material must reference a local DDS texture.");
        var material = (JsonObject)owner["materials"]![role]!.DeepClone();
        material["material"] = relativePath;
        material.Remove("file"); material.Remove("material_definition");
        assets[material["material"]!.GetValue<string>()] = new UTF8Encoding(false).GetBytes(text);
        if (previousMaterialPath != null) CatalogueMaterialTuning.RetainForTextureEdit(owner, role, previousMaterialPath, path, media);
        else CatalogueMaterialTuning.Clear(owner, role);
        foreach (var asset in assets) draft.PendingAssets[asset.Key] = asset.Value;
        draft.Replacements.Track(assets.Keys);
        owner["materials"]![role] = material; draft.ImportedMaterials[ElectricityContentDraft.MaterialKey(role, variantId)] = Path.GetFullPath(path);
        draft.ImportedMaterialTexts[ElectricityContentDraft.MaterialKey(role, variantId)] = originalText;
        var list = owner["textures"] as JsonArray ?? new JsonArray();
        if (list.Parent == null) owner["textures"] = list;
        foreach (string texture in textures) if (!list.Any(n => n?.ToString() == texture)) list.Add(texture);
    }
    internal static void ValidateTexture(byte[] bytes, string name)
    {
        try { ModelTextureImport.ValidateDds(bytes, name, checkAspect: false); }
        catch (InvalidDataException ex) { throw new IOException(ex.Message, ex); }
    }
    internal static void ValidateMaterialText(string text) => _ = NormalizeMaterial(text);
    static string NormalizeMaterial(string text)
    {
        string? block = null; var names = new HashSet<string>(StringComparer.Ordinal); var slots = new HashSet<int>(); var result = new StringBuilder();
        void Finish() { if (block != null && !slots.Contains(0)) throw new IOException("Material " + block + " requires diffuse texture slot 0."); block = null; slots.Clear(); }
        foreach (string raw in text.Replace("\r\n", "\n").Split('\n')) {
            string line = raw.Trim(); var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            string token = parts.Length == 0 ? "" : parts[0].ToUpperInvariant();
            if (token == "$SUBMATERIAL") {
                Finish(); block = parts.Length > 1 ? parts[1].Trim() : "";
                if (block.Length == 0 || !names.Add(block)) throw new IOException("Missing or duplicate submaterial name.");
            } else if (token == "$END") Finish();
            else if (token.StartsWith("$TEXTURE", StringComparison.Ordinal)) {
                if (block == null || parts.Length != 2) throw new IOException("Texture must belong to a submaterial.");
                if (token is not ("$TEXTURE" or "$TEXTURE_MTL" or "$TEXTURE_NOMIP" or "$TEXTURE_NOMIP_MTL" or "$TEXTURE_MTL_NOMIP")) throw new IOException("Unsupported texture directive: " + token);
                var fields = parts[1].Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length != 2 || !int.TryParse(fields[0], out int slot) || slot < 0 || !slots.Add(slot)) throw new IOException("Invalid or duplicate texture slot.");
            }
            result.AppendLine(raw);
        }
        Finish(); if (names.Count == 0) throw new IOException("Material requires a SUBMATERIAL block."); return result.ToString();
    }
    static byte[] ImportBytes(string path)
    {
        Configuration.Within(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileName(path));
        var info = new FileInfo(path); if (!info.Exists || info.Length == 0 || info.Length > 64 * 1024 * 1024) throw new IOException("Missing or oversized imported asset.");
        return File.ReadAllBytes(path);
    }
    // Keep an adjusted MTL beside the original so its unchanged texture references still
    // resolve. Bind only the edited appearance and part to the new MTL.
    void PrepareAdjustedMaterials(ElectricityContentDraft draft, JsonObject data, Dictionary<string, byte[]> assets)
    {
        void Stage(string relative, byte[] bytes)
        {
            if (draft.OriginalAssets.TryGetValue(relative.Replace('/', Path.DirectorySeparatorChar), out var hash)) {
                if (!System.Security.Cryptography.SHA256.HashData(bytes).AsSpan().SequenceEqual(hash))
                    throw new IOException("Adjusted asset conflicts with an existing file: " + relative);
            } else if (assets.TryGetValue(relative, out var other)) {
                if (!bytes.AsSpan().SequenceEqual(other)) throw new IOException("Conflicting adjusted asset: " + relative);
            } else assets.Add(relative, bytes);
        }
        string Store(string directory, string prefix, string extension, byte[] bytes)
        {
            string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..12].ToLowerInvariant();
            string filename = prefix + digest + extension;
            Stage(directory + filename, bytes);
            return filename;
        }

        void PrepareOwner(JsonObject owner, JsonObject? original)
        {
            if (owner[CatalogueMaterialTuning.Key] is not JsonObject adjustments) return;
            foreach (var (role, node) in adjustments) {
                if (node is not JsonObject records) continue;
                var binding = owner["materials"]?[role]?.AsObject() ?? throw new IOException("Missing adjusted material role: " + role);
                string relative = Text(binding, "material");
                bool sameBinding = relative == original?["materials"]?[role]?["material"]?.GetValue<string>();
                var previous = sameBinding ? original?[CatalogueMaterialTuning.Key]?[role] as JsonObject : null;
                if (JsonNode.DeepEquals(records, previous)) continue;

                string directory = (Path.GetDirectoryName(relative) ?? "").Replace('\\','/');
                if (directory.Length > 0) directory += "/";
                string path = draft.Local(relative);
                string material = assets.TryGetValue(relative, out var pending)
                    ? Encoding.UTF8.GetString(pending) : CatalogueMaterial.Read(binding, draft.Entry.Folder);
                material = CatalogueMaterialBlocks.ApplyColours(material, records);
                material = CatalogueMaterialBlocks.Map(material, (name, body) => {
                    if (records[name] is not JsonObject record || record["normal_strength"] == null ||
                        JsonNode.DeepEquals(record["normal_strength"], previous?[name]?["normal_strength"])) return body;
                    return CatalogueMaterialTuning.TextureLine.Replace(body, line => {
                        if (line.Groups["slot"].Value != "2") return line.Value;
                        string map = CatalogueMaterialTuning.TexturePath(line, path, media);
                        var normal = CatalogueMaterialTuning.Normal(record, draft.Entry.Folder, map)!;
                        string source = Path.GetRelativePath(draft.Entry.Folder, normal.Source).Replace('\\','/');
                        byte[] bytes = assets.TryGetValue(source, out var staged) ? staged : CatalogueNormalMap.ReadSource(normal.Source);
                        byte[] adjusted = CatalogueMaterialTuning.PackNormal(record, bytes, Stage)!;
                        string filename = Store(directory, "n_", ".dds", adjusted);
                        var textures = (owner["textures"] ??= new JsonArray()).AsArray();
                        if (!textures.Any(item => item?.GetValue<string>() == directory + filename)) textures.Add(directory + filename);
                        string directive = line.Groups["kind"].Value.Contains("NOMIP", StringComparison.OrdinalIgnoreCase)
                            ? "$TEXTURE_NOMIP_MTL" : "$TEXTURE_MTL";
                        return line.Groups["indent"].Value + directive + " 2 " + filename + line.Groups["tail"].Value;
                    });
                });
                ValidateMaterialText(material);
                if (draft.Replacements.IsPaired(relative)) assets[relative] = Encoding.UTF8.GetBytes(material);
                else binding["material"] = directory + Store(directory, "m_", ".mtl", Encoding.UTF8.GetBytes(material));
            }
        }
        PrepareOwner(data, draft.Entry.Data);
        if (data["variants"] is JsonArray variants) {
            var originals = (draft.Entry.Data["variants"] as JsonArray)?.OfType<JsonObject>();
            foreach (var variant in variants.OfType<JsonObject>()) {
                var original = originals?.FirstOrDefault(candidate => JsonNode.DeepEquals(candidate["id"], variant["id"]));
                PrepareOwner(variant, original);
            }
        }
    }

    internal ElectricityContentEntry Save(ElectricityContentDraft draft)
    {
        using var writer=CatalogueIdentity.OpenWriter(root);
        Check(draft.OriginalCatalogue); draft.CheckAssets(); draft.ValidateAssets();
        var document = Parse(draft.OriginalCatalogue); var entries = Items(document);
        var data = draft.Prepared();
        CatalogueIdentity.ApplyAssetMetadata(data,draft.IsNew?null:draft.Entry.Data);
        int index = -1;
        string targetFolder = draft.Entry.Folder;
        if (draft.IsNew) {
            // Allocate against the freshly checked catalogue, never at editor-open time.
            string identity = CatalogueIdentity.AssignNew(data, entries, draft.Name, draft.Entry.Category);
            targetFolder = Configuration.Within(root, identity);
            if (Directory.Exists(targetFolder) || File.Exists(targetFolder)) throw new IOException("The new electricity asset folder already exists.");
            data.Remove("native");
        } else {
            index = Enumerable.Range(0, entries.Count).Single(i => entries[i] is JsonObject item && CatalogueIdentity.Reference(item) == draft.Entry.Id);
            foreach (string key in new[] { "id", "internal_name", "category", "asset_directory" }) {
                if (draft.Entry.Data.ContainsKey(key)) data[key] = draft.Entry.Data[key]?.DeepClone();
                else data.Remove(key);
            }
            if (draft.PendingAssets.Count == 0 && draft.PendingPreview == null && JsonNode.DeepEquals(entries[index], data)) return Entry(data);
        }
        byte[]? preview = draft.PendingPreview;
        string? previewName = null;
        if (preview != null) {
            if (preview.Length == 0 || preview.Length > 8 * 1024 * 1024 || !preview.AsSpan().StartsWith(new byte[] {137,80,78,71,13,10,26,10})) throw new IOException("Preview must be a PNG up to 8 MiB.");
            using var image = SkiaSharp.SKBitmap.Decode(preview);
            if (image == null || image.Width > 4096 || image.Height > 4096) throw new IOException("Invalid or oversized preview image.");
            previewName = "preview_" + Guid.NewGuid().ToString("N") + ".png"; data["preview"] = previewName;
        }
        var assets = new Dictionary<string,byte[]>(draft.PendingAssets,StringComparer.OrdinalIgnoreCase);
        PrepareAdjustedMaterials(draft,data,assets);
        draft.Replacements.RemoveUnused(data,assets,draft.OriginalAssets.Keys);
        string? stage = null; bool published = false;
        var written = new List<string>();
        try {
            string writeFolder = targetFolder;
            if (draft.IsNew) {
                stage = Configuration.Within(Path.GetDirectoryName(root)!, ".electricity-save-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage); writeFolder = stage;
                foreach (var asset in draft.OriginalAssets) {
                    string destination = Configuration.Within(stage, asset.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(draft.Local(asset.Key), destination);
                }
            }
            void WriteNew(string filename, byte[] bytes)
            {
                string path = Configuration.Within(writeFolder,filename);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                written.Add(path);
                output.Write(bytes);
            }
            foreach (var asset in assets) WriteNew(asset.Key,asset.Value);
            if (previewName != null) WriteNew(previewName,preview!);
            if (draft.IsNew) entries.Add(data); else entries[index] = data;
            string text = document.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default) { WriteIndented = true });
            string old = Encoding.UTF8.GetString(draft.OriginalCatalogue);
            string newline = old.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            text = text.Replace("\r\n", "\n").Replace("\n", newline) + newline;
            byte[] content = Encoding.UTF8.GetBytes(text);
            if (draft.OriginalCatalogue.AsSpan().StartsWith(new byte[] {239,187,191})) content = new byte[] {239,187,191}.Concat(content).ToArray();
            Check(draft.OriginalCatalogue); draft.CheckAssets(allowAdded: !draft.IsNew);
            if (draft.IsNew) {
                if (Directory.Exists(targetFolder) || File.Exists(targetFolder)) throw new IOException("The new electricity asset folder already exists.");
                Directory.Move(stage!, targetFolder); stage = null; published = true;
            }
            Configuration.SaveAtomicBytes(catalogue, content);
            return Entry(data);
        } catch {
            if (published && Directory.Exists(targetFolder)) Directory.Delete(targetFolder, true);
            if (!draft.IsNew) foreach (string path in written) if (File.Exists(path)) File.Delete(path);
            throw;
        } finally { if (stage != null && Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
    void Check(byte[] expected) { if (!Read().AsSpan().SequenceEqual(expected)) throw new IOException("Electricity catalogue changed outside the editor. Reopen before saving."); }
    byte[] Read() { Configuration.Within(root, "electricity.json"); return File.ReadAllBytes(catalogue); }
    static JsonObject Parse(byte[] bytes) => JsonNode.Parse(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'))?.AsObject() ?? throw new IOException("Invalid electricity catalogue.");
    static JsonArray Items(JsonObject document) => document["electricity"]?.AsArray() ?? throw new IOException("Missing electricity catalogue entries.");
    static string Text(JsonObject node, string key) => node[key]?.GetValue<string>() ?? throw new IOException("Missing " + key + ".");
}
