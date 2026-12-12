using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal sealed record RailClassAssetOption(string Reference, string Name, bool DisablesComponent = false)
{
    public override string ToString() => Name;
}

internal sealed record RailClassCatalogueAlias(string Source, string Draft);
internal sealed record RailClassAssetValidation(string Family, string Reference, string Era);

internal sealed record RailClassAssetTarget(string Key, string Reference, string Era, string Role, string Label,
    string? ModelPath, string? MaterialPath, IReadOnlyDictionary<string,string> SignalTexturePaths, JsonObject Metadata);

internal sealed class RailClassAssets(string runtime, RailClassDraft profile) : IDisposable
{
    internal const string TramPoles = "TRAM_POLES";
    static readonly Dictionary<string, (string Group, string File)> Families = new(StringComparer.Ordinal)
    {
        ["BALLAST_MATERIAL"] = ("rails", "ballast"),
        ["RAIL_MATERIAL"] = ("rails", "rail_materials"),
        ["SLEEPER_MODEL"] = ("rails", "sleeper_models"),
        ["SLEEPER_MATERIAL"] = ("rails", "sleeper_materials"),
        ["WIRE_MATERIAL"] = ("rails", "rail_wires"),
        ["CATANARY_SET"] = ("poles", "rail_catenary"),
        ["SIGNAL_MODEL"] = ("rail_signals", "rail_signals"),
        [TramPoles] = ("poles", "tram_poles")
    };
    static readonly JsonSerializerOptions Formatting = new(JsonSerializerOptions.Default) { WriteIndented = true };

    sealed record Family(string Path, string Array, byte[] OriginalBytes, JsonObject Document)
    {
        internal JsonArray Entries => Document[Array]!.AsArray();
        internal string Root => System.IO.Path.GetDirectoryName(Path)!;
        internal string Export() => Document.ToJsonString(Formatting) + Environment.NewLine;
    }

    sealed record Edit(Family Family, string Source, string Destination, string Working,
        Dictionary<string,byte[]> Before, JsonObject Data, string Reference, IReadOnlySet<string> Eras);

    readonly Dictionary<string, Family> families = new(StringComparer.Ordinal);
    readonly Dictionary<(string Key, string Reference), Edit> edits = [];
    readonly string scratch = Path.Combine(Path.GetTempPath(), "wo-rail-class-assets", Guid.NewGuid().ToString("N"));
    internal bool IsDirty => edits.Count > 0;
    internal static bool IsAsset(string key) => Families.ContainsKey(key);
    internal bool HasEra(string key) => CatalogueIdentity.EraSupported(Load(key).Document);

    Family Load(string key)
    {
        if (families.TryGetValue(key, out var saved)) return saved;
        var (group, array) = Families[key];
        string path = Configuration.Within(runtime, $"vfx/infrastructure/content/{group}/{array}.json");
        string text = RoadText.BoundedText(path);
        if (JsonNode.Parse(text) is not JsonObject document || document[array] is not JsonArray)
            throw new InvalidDataException("Catalogue needs a " + array + " array.");
        byte[] bytes = File.ReadAllBytes(path);
        if (RoadText.BoundedText(path) != text) throw new IOException("Catalogue changed while opening.");
        return families[key] = new Family(path, array, bytes, document);
    }

    internal IReadOnlyList<RailClassAssetOption> Options(string key) =>
        Load(key).Entries.OfType<JsonObject>().Select(e =>
        {
            string id = CatalogueIdentity.Reference(e);
            return new RailClassAssetOption(id, e["name"]?.GetValue<string>() ?? id,
                string.Equals(e["internal_name"]?.GetValue<string>(), "disabled", StringComparison.OrdinalIgnoreCase));
        }).ToArray();

    internal string? DefaultReference(string key)
    {
        var family = Load(key);
        var choices = Options(key);
        if (key == "SIGNAL_MODEL")
        {
            string? configured = ReadGlobal("rail_signals_id");
            if (choices.Any(option => option.Reference == configured)) return configured;
            if (choices.Any(option => option.Reference == "native_1")) return "native_1";
        }
        string? fallback = family.Document["fallback"]?.GetValue<string>();
        return choices.Any(option => option.Reference == fallback) ? fallback : choices.FirstOrDefault()?.Reference;
    }

    string? ReadGlobal(string key)
    {
        string settings = Configuration.Within(runtime, "config/infrastructure/settings.ini");
        if (!File.Exists(settings)) return null;
        var matches = Regex.Matches(RoadText.BoundedText(settings), @"(?im)^\s*" + key + @"[ \t]*=[ \t]*([A-Za-z0-9_-]+)[ \t]*(?:[;#][^\r\n]*)?\r?$");
        return matches.LastOrDefault()?.Groups[1].Value.ToLowerInvariant();
    }

    static JsonObject Entry(Family family, string reference) =>
        family.Entries.OfType<JsonObject>().SingleOrDefault(e => CatalogueIdentity.Reference(e).Equals(reference, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidDataException("Catalogue entry not available: " + reference);

    static string DirectoryName(JsonObject entry) => entry["asset_directory"]?.GetValue<string>() ??
        throw new InvalidDataException("Catalogue entry has no asset directory.");

    static JsonObject Appearance(JsonObject entry, string era, bool write)
    {
        if (entry["era"] is not JsonObject eras) return entry;
        if (eras[era] is JsonObject authored) return authored;
        var fallback = (eras["default"] ?? eras["mid"])?.AsObject() ??
            throw new InvalidDataException("Catalogue entry has no Default or Mid appearance.");
        if (!write) return fallback;
        var copy = fallback.DeepClone().AsObject();
        eras[era] = copy;
        return copy;
    }

    static IEnumerable<(string Role, string Label, JsonObject Owner)> Parts(string key, JsonObject appearance)
    {
        if (key == "SIGNAL_MODEL")
        {
            foreach (string role in new[] { "regular", "chain" })
                if (appearance[role] is JsonObject signal)
                    yield return (role, role == "regular" ? "Regular signal" : "Chain signal", signal);
            yield break;
        }
        yield return ("main", key == "SLEEPER_MATERIAL" ? "Mesh material" : "Appearance", appearance);
        if (key == "SLEEPER_MATERIAL" && appearance["materials"]?["flat"] is JsonObject flat)
            yield return ("flat", "Flat material", flat);
    }

    static string? AssetPath(JsonObject owner, string key, string folder) =>
        owner[key] is JsonValue value && value.TryGetValue<string>(out string? path) && !string.IsNullOrWhiteSpace(path)
            ? Configuration.Within(folder, path) : null;

    internal IEnumerable<string> ComponentPreviews(string key, string reference, string era)
    {
        if (reference.Length == 0) reference = DefaultReference(key) ?? "";
        var family = Load(key);
        var entry = Entry(family, reference);
        string folder = Configuration.Within(family.Root, DirectoryName(entry));
        var appearance = Appearance(entry, era, false);
        // A signal pack can have individual regular and chain previews or
        // a single shared illustration of the complete assembly.
        var images = Parts(key, appearance).Select(p => AssetPath(p.Owner, "preview", folder))
            .OfType<string>().Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (images.Length > 0) return images;
        if (AssetPath(appearance, "preview", folder) is string image && File.Exists(image)) return [image];
        if (AssetPath(appearance, "model", folder) is string model && File.Exists(model)) return [model];
        if (appearance["textures"] is JsonArray { Count: > 0 } textures &&
            textures[0] is JsonValue first && first.TryGetValue<string>(out var diffuse))
            return [Configuration.Within(folder, diffuse)];
        return [];
    }

    internal IReadOnlyList<RailClassAssetTarget> Targets(string key, string reference, string era)
    {
        if (era is not ("default" or "old" or "mid" or "late")) throw new ArgumentOutOfRangeException(nameof(era));
        if (string.IsNullOrWhiteSpace(reference)) reference = DefaultReference(key) ?? "";
        if (reference.Length == 0) return [];
        var family = Load(key);
        var entry = Entry(family, reference);
        string folder = edits.TryGetValue((key, CatalogueIdentity.Reference(entry)), out var edit)
            ? edit.Working : Configuration.Within(family.Root, DirectoryName(entry));
        return Parts(key, Appearance(entry, era, false)).Select(part =>
        {
            var signals = part.Owner["signal_textures"] as JsonObject;
            var paths = signals?.ToDictionary(pair => pair.Key, pair => Configuration.Within(folder, pair.Value!.GetValue<string>()),
                StringComparer.OrdinalIgnoreCase) ?? new(StringComparer.OrdinalIgnoreCase);
            return new RailClassAssetTarget(key, CatalogueIdentity.Reference(entry), era, part.Role, part.Label,
                AssetPath(part.Owner, "model", folder), AssetPath(part.Owner, "material", folder), paths, part.Owner.DeepClone().AsObject());
        }).ToArray();
    }

    // Stage edits in a fresh directory, so an invalid package or metadata edit
    // cannot partially change the currently visible draft.
    void Update(RailClassAssetTarget target, Action<JsonObject, JsonObject, string> change)
    {
        var family = Load(target.Key);
        var source = Entry(family, target.Reference);
        var data = source.DeepClone().AsObject();
        bool staged = edits.TryGetValue((target.Key, target.Reference), out var prior);
        string sourceFolder = prior?.Source ?? Configuration.Within(family.Root, DirectoryName(source));
        var before = prior?.Before ?? SurfaceLibrary.Snapshot(sourceFolder);
        string reference = target.Reference;
        if (!staged && target.Key != TramPoles)
        {
            string name = (source["name"]?.GetValue<string>() ?? reference) + " (custom)";
            data["name"] = name;
            reference = CatalogueIdentity.AssignNew(data, family.Entries, source["internal_name"]!.GetValue<string>());
            CatalogueIdentity.ApplyAssetMetadata(data, null);
        }
        string destination = Configuration.Within(family.Root, DirectoryName(data));
        string working = Configuration.Within(scratch, Guid.NewGuid().ToString("N"));
        var appearance = Appearance(data, target.Era, true);
        var owner = Parts(target.Key, appearance).Single(part => part.Role == target.Role).Owner;
        try
        {
            CopyFiles(working, prior == null ? before : SurfaceLibrary.Snapshot(prior.Working));
            change(appearance, owner, working);
            var eras = new HashSet<string>(prior?.Eras ?? (IEnumerable<string>)[]);
            eras.Add(data["era"] is JsonObject ? target.Era : "default");
            if (reference == target.Reference) family.Entries[family.Entries.IndexOf(source)] = data;
            else family.Entries.Add(data);
            edits[(target.Key, reference)] = new(family, sourceFolder, destination, working, before, data, reference, eras);
            if (target.Key != TramPoles) profile.Settings[target.Key] = reference;
        }
        catch
        {
            DeleteScratch(working);
            throw;
        }
    }

    static void CopyFiles(string folder, IReadOnlyDictionary<string,byte[]> files)
    {
        Directory.CreateDirectory(folder);
        foreach (var (relative, bytes) in files)
        {
            string path = Configuration.Within(folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
    }

    static void DeleteScratch(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    static string NewPart(string folder)
    {
        string relative = "edit_" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Configuration.Within(folder, relative));
        return relative;
    }

    static JsonArray Textures(IEnumerable<string> paths) =>
        new(paths.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => (JsonNode?)JsonValue.Create(path)).ToArray());

    static void MergeTextures(JsonObject owner, IEnumerable<string> paths)
    {
        var previous = owner["textures"] as JsonArray;
        owner["textures"] = Textures((previous?.Select(node => node!.GetValue<string>()) ?? []).Concat(paths));
    }

    internal void ApplyModel(RailClassAssetTarget target, ModelImportFiles import) => ApplyPackage(target, import, true);
    internal void ApplyTexture(RailClassAssetTarget target, ModelImportFiles import) => ApplyPackage(target, import, false);

    void ApplyPackage(RailClassAssetTarget target, ModelImportFiles import, bool model)
    {
        if ((!model && target.ModelPath == null) || import.MaterialPath == null)
            throw new InvalidDataException("Choose a model and material package.");
        var mesh = NmfReader.Read(import.ModelPath);
        if (mesh.Bounds.IsEmpty || mesh.Meshes.All(part => part.TriangleCount == 0))
            throw new InvalidDataException("Choose a drawable model.");
        Update(target, (appearance, owner, working) =>
        {
            string relative = NewPart(working);
            string staging = Configuration.Within(working, relative);
            import.CopyTo(staging);
            string modelName = Path.GetFileName(import.ModelPath);
            owner["material"] = relative + "/" + Path.GetFileName(import.MaterialPath);
            if (model)
            {
                owner["model"] = relative + "/" + modelName;
                var size = mesh.Bounds.Max - mesh.Bounds.Min;
                owner["dimensions"] = new JsonObject { ["width_m"] = size.X, ["height_m"] = size.Y, ["length_m"] = size.Z };
            }
            else File.Delete(Configuration.Within(staging, modelName));

            var paths = Directory.EnumerateFiles(staging, "*.dds").Select(file => relative + "/" + Path.GetFileName(file));
            if (target.Key == "SIGNAL_MODEL") MergeTextures(appearance, paths);
            else owner["textures"] = Textures(paths);
        });
    }

    internal string ReplaceTexture(RailClassAssetTarget target, string submaterial, SurfaceTextureKind slot, string imagePath)
    {
        string message = "";
        Update(target, (appearance, owner, working) =>
        {
            string source = AssetPath(owner, "material", working) ?? throw new InvalidDataException("Choose a material.");
            string relative = NewPart(working);
            string staging = Configuration.Within(working, relative);
            string text = RoadContentLibrary.ReadAuthoredMaterial(source);
            int slotIndex = (int)slot;
            var blocks = CatalogueMaterialBlocks.Read(text);
            if (!blocks.ContainsKey(submaterial)) throw new InvalidDataException("Choose a submaterial.");
            var prepared = ModelTextureImport.Prepare(imagePath, slot, staging);
            message = prepared.Message;
            string texture = InstallPreparedTexture(prepared, staging);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { texture };
            var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string Media() => Path.Combine(Directory.GetParent(Path.GetFullPath(runtime))!.FullName, "media_soviet");
            string ReplaceLines(string body, bool selected)
            {
                bool found = false;
                string result = CatalogueMaterialTuning.TextureLine.Replace(body, line =>
                {
                    bool replaced = selected && int.Parse(line.Groups["slot"].Value, CultureInfo.InvariantCulture) == slotIndex;
                    found |= replaced;
                    string token = line.Groups["kind"].Value;
                    if (!token.Contains("MTL", StringComparison.OrdinalIgnoreCase)) token += "_MTL";
                    string prefix = line.Groups["indent"].Value + "$" + token + " " + line.Groups["slot"].Value + " ";
                    string tail = line.Groups["tail"].Value;
                    if (replaced) return prefix + QuotePath(texture) + tail;
                    string path = CatalogueMaterialTuning.TexturePath(line, source, Media());
                    if (!sources.TryGetValue(path, out var name))
                    {
                        string basename = Path.GetFileName(path);
                        name = basename;
                        for (int i = 2; !names.Add(name); i++)
                            name = Path.GetFileNameWithoutExtension(basename) + "_" + i + Path.GetExtension(basename);
                        File.Copy(path, Configuration.Within(staging, name));
                        sources.Add(path, name);
                    }
                    return prefix + QuotePath(name) + tail;
                });
                if (selected && !found) result = result.TrimEnd('\r', '\n') + Environment.NewLine +
                    $"$TEXTURE_MTL {slotIndex} {QuotePath(texture)}" + Environment.NewLine;
                return result;
            }
            text = CatalogueMaterialBlocks.Map(text, (name, body) => ReplaceLines(body, name == submaterial));
            string material = Path.GetFileName(source);
            Configuration.SaveAtomic(Configuration.Within(staging, material), text);
            owner["material"] = relative + "/" + material;
            if (target.Key == "SIGNAL_MODEL") MergeTextures(appearance, names.Select(name => relative + "/" + name));
            else owner["textures"] = Textures(names.Select(name => relative + "/" + name));
        });
        return message;
    }

    internal string ReplaceSignalTexture(RailClassAssetTarget target, string color, string path)
    {
        string message = "";
        Update(target, (appearance, owner, working) =>
        {
            if (owner["signal_textures"] is not JsonObject maps || maps[color] is not JsonValue previous)
                throw new InvalidDataException("Choose an existing lamp texture.");
            string oldPath = previous.GetValue<string>();
            string relative = NewPart(working);
            string staging = Configuration.Within(working, relative);
            var prepared = ModelTextureImport.Prepare(path, SurfaceTextureKind.Diffuse, staging);
            message = prepared.Message;
            string nextPath = relative + "/" + InstallPreparedTexture(prepared, staging);
            maps[color] = nextPath;
            if (owner["lights"] is JsonArray lights)
                foreach (var light in lights.OfType<JsonObject>().Where(light => light["emissive"]?.GetValue<string>() == oldPath
                    && (light["light"]?.GetValue<string>() == color || light["id"]?.GetValue<string>() == color)))
                    light["emissive"] = nextPath;
            MergeTextures(appearance, [nextPath]);
        });
        return message;
    }

    static string QuotePath(string path) => path.Any(char.IsWhiteSpace) ? "\"" + path + "\"" : path;

    static string InstallPreparedTexture(SurfaceTextureImportResult prepared, string staging)
    {
        string name = CatalogueIdentity.NameSegment(Path.GetFileNameWithoutExtension(prepared.Path)) + ".dds";
        File.Move(prepared.Path, Configuration.Within(staging, name));
        Directory.Delete(Path.GetDirectoryName(prepared.Path)!);
        return name;
    }

    internal void UpdateMetadata(RailClassAssetTarget target, JsonObject updates)
    {
        if (updates.Count == 0) return;
        Update(target, (_, owner, _) =>
        {
            foreach (var (key, value) in updates)
            {
                switch (target.Key, key)
                {
                    case ("SIGNAL_MODEL", "glow"):
                    case (TramPoles, "wire_height"):
                        RequireNumber(value, nonnegative: true);
                        break;
                    case ("SIGNAL_MODEL", "lights"):
                        ValidateTransforms(owner[key], value, ["offset", "world_offset_m"], ["yaw_radians"]);
                        break;
                    case ("CATANARY_SET", "wires"):
                        ValidateTransforms(owner[key], value, ["offset"], []);
                        break;
                    default: throw new InvalidDataException("Unsupported asset setting: " + key);
                }
                owner[key] = value?.DeepClone();
            }
        });
    }

    static void RequireNumber(JsonNode? value, bool nonnegative = false)
    {
        if (value is not JsonValue || !double.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
            || !double.IsFinite(n) || Math.Abs(n) > float.MaxValue || (nonnegative && n < 0))
            throw new InvalidDataException("Enter a finite " + (nonnegative ? "nonnegative " : "") + "number.");
    }

    static void ValidateTransforms(JsonNode? saved, JsonNode? draft, string[] vectors, string[] scalars)
    {
        if (saved is not JsonArray before || draft is not JsonArray after || before.Count != after.Count)
            throw new InvalidDataException("Keep the authored attachment and lamp identities.");
        for (int i = 0; i < before.Count; i++)
        {
            var original = before[i]!.AsObject();
            var next = after[i]!.AsObject();
            foreach (string key in original.Select(pair => pair.Key).Union(next.Select(pair => pair.Key)))
            {
                if (JsonNode.DeepEquals(original[key], next[key])) continue;
                if (vectors.Contains(key))
                {
                    ValidateVector(next[key], key);
                }
                else if (scalars.Contains(key)) RequireNumber(next[key]);
                else throw new InvalidDataException("Cannot change attachment field " + key + ".");
            }
        }
    }

    static void ValidateVector(JsonNode? value, string key)
    {
        if (value is JsonArray vector && vector.Count == 3)
        {
            foreach (var number in vector) RequireNumber(number);
            return;
        }
        if (value is JsonValue scalar && scalar.TryGetValue<string>(out string? text))
        {
            var fields = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 3 && fields.All(field =>
                double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                double.IsFinite(number) && Math.Abs(number) <= float.MaxValue)) return;
        }
        throw new InvalidDataException("Enter three finite coordinates for " + key + ".");
    }

    internal IReadOnlyList<RailClassCatalogueAlias> PreviewFiles(string scratchDirectory)
    {
        var result = new List<RailClassCatalogueAlias>();
        foreach (var familyEdits in edits.Values.GroupBy(edit => edit.Family))
        {
            var family = familyEdits.Key;
            string root = Configuration.Within(scratchDirectory, Path.GetFileName(family.Root));
            Directory.CreateDirectory(root);
            string path = Configuration.Within(root, Path.GetFileName(family.Path));
            File.WriteAllText(path, family.Export(), new UTF8Encoding(false));
            foreach (var edit in familyEdits)
                CopyFiles(Configuration.Within(root, DirectoryName(edit.Data)), SurfaceLibrary.Snapshot(edit.Working));
            result.Add(new(family.Path, path));
        }
        return result;
    }

    internal IReadOnlyList<RailClassAssetValidation> ValidationTargets() => edits.Values
        .SelectMany(edit => edit.Eras.Select(era => new RailClassAssetValidation(edit.Family.Array, edit.Reference, era)))
        .ToArray();

    internal void Publish(Action validate, Action saveProfile, Action rollbackProfile)
    {
        if (!IsDirty)
        {
            validate();
            saveProfile();
            return;
        }
        var changes = edits.Values.ToArray();
        var documents = changes.Select(edit => edit.Family).Distinct().ToArray();
        var leases = new List<FileStream>();
        string vfx = Configuration.Within(runtime, "vfx/infrastructure/content");
        string staging = Configuration.Within(vfx, ".rail-edit-" + Guid.NewGuid().ToString("N"));
        string backup = Configuration.Within(staging, "backup");
        bool committed = false;
        try
        {
            foreach (string root in documents.Select(family => family.Root).Distinct().Order(StringComparer.OrdinalIgnoreCase))
                leases.Add(CatalogueIdentity.OpenWriter(root));
            foreach (var document in documents)
                if (!File.ReadAllBytes(document.Path).AsSpan().SequenceEqual(document.OriginalBytes))
                    throw new IOException("Catalogue changed outside this editor. Reopen before saving.");
            validate();
            var folders = new List<SurfaceLibrary.SurfaceFolderUpdate>();
            foreach (var edit in changes)
            {
                // Even a copy must use the exact asset version the player edited.
                var latest = SurfaceLibrary.Snapshot(edit.Source);
                if (edit.Before.Count != latest.Count || edit.Before.Any(pair =>
                    !latest.TryGetValue(pair.Key, out var bytes) || !bytes.AsSpan().SequenceEqual(pair.Value)))
                    throw new IOException("Rail assets changed outside this editor. Reopen before saving.");
                string stage = Configuration.Within(staging, folders.Count.ToString(CultureInfo.InvariantCulture));
                CopyFiles(stage, SurfaceLibrary.Snapshot(edit.Working));
                folders.Add(new(edit.Destination, stage, edit.Source == edit.Destination ? edit.Before : null));
            }
            var written = new List<(Family Family, string Text)>();
            SurfaceLibrary.CommitFolders(folders, backup, () =>
            {
                foreach (var document in documents)
                {
                    string next = document.Export();
                    byte[] content = Encoding.UTF8.GetBytes(next);
                    if (document.OriginalBytes.AsSpan().StartsWith(Encoding.UTF8.Preamble))
                        content = [..Encoding.UTF8.Preamble, ..content];
                    if (!File.ReadAllBytes(document.Path).AsSpan().SequenceEqual(document.OriginalBytes))
                        throw new IOException("Catalogue changed during Save.");
                    Configuration.SaveAtomicBytes(document.Path, content);
                    written.Add((document, next));
                }
                saveProfile();
            }, () =>
            {
                var failures = new List<Exception>();
                try { rollbackProfile(); } catch (Exception error) { failures.Add(error); }
                foreach (var (document, next) in written.AsEnumerable().Reverse())
                    try
                    {
                        if (RoadText.BoundedText(document.Path) != next)
                            throw new IOException("Catalogue changed during rollback: " + document.Path);
                        Configuration.SaveAtomicBytes(document.Path, document.OriginalBytes);
                    }
                    catch (Exception error) { failures.Add(error); }
                if (failures.Count > 0) throw new AggregateException(failures);
            });
            committed = true;
            edits.Clear();
            families.Clear();
        }
        finally
        {
            foreach (var lease in leases) lease.Dispose();
            if (committed || !Directory.Exists(backup) || !Directory.EnumerateFileSystemEntries(backup).Any())
                DeleteScratch(staging);
        }
    }

    public void Dispose() => DeleteScratch(scratch);
}
