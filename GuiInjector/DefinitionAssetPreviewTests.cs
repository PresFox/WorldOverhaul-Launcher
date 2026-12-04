using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Resolves individual assets only. No native process, UI, assembled geometry,
// definition Save, or installed-content mutation is exercised by this audit.
internal static class DefinitionAssetPreviewTests
{
    static readonly string[] Eras = ["default", "old", "mid", "late"];
    static readonly Regex Texture = new(@"(?mi)^\s*\$(?<kind>TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL)?)\s+\d+\s+(?:""(?<path>[^""]+)""|(?<path>[^\s;#]+))");
    internal static int Run(string output, string runtime)
    {
        output = Path.GetFullPath(output); runtime = Path.GetFullPath(runtime);
        if (Path.Exists(output) || output.StartsWith(runtime + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Use a new output directory outside the supplied runtime.");
        Directory.CreateDirectory(output);
        string game = Directory.GetParent(runtime)!.FullName, root = Path.Combine(runtime, "config/infrastructure");
        string scratch = Path.Combine(output, "scratch");
        var protectedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var validatedModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validatedMaterials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<object>(); var failures = new List<string>();
        int definitions = 0, profiles = 0, choices = 0, noAssets = 0;
        string? exampleModel = null;
        string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
        void Preserve(string path)
        {
            path = Path.GetFullPath(path);
            if (!path.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith(output + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Resolved asset escapes the supplied game fixture: " + path);
            if (!File.Exists(path)) throw new FileNotFoundException("Resolved preview asset is missing.", path);
            if (!protectedFiles.ContainsKey(path)) protectedFiles[path] = Hash(path);
        }
        void Material(string path, string? editedText)
        {
            Preserve(path);
            string key = path + "\n" + editedText;
            if (validatedMaterials.Contains(key)) return;
            string text = editedText ?? File.ReadAllText(path);
            if (MtlMaterials.Parse(text).Count == 0) throw new InvalidDataException("Material has no submaterials: " + path);
            foreach (Match match in Texture.Matches(text))
            {
                string owner = match.Groups["kind"].Value.Contains("MTL", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetDirectoryName(path)! : Path.Combine(game, "media_soviet");
                Preserve(Path.GetFullPath(Path.Combine(owner, match.Groups["path"].Value)));
            }
            validatedMaterials.Add(key);
        }
        void Audit(string kind, string id, string era, Func<IReadOnlyList<DefinitionPreviewAsset>> resolve)
        {
            var errors = new List<string>(); var assets = new List<object>();
            try
            {
                var resolved = resolve(); choices += resolved.Count;
                if (resolved.Count == 0) noAssets++;
                if (resolved.Select(a => a.Id).Distinct(StringComparer.Ordinal).Count() != resolved.Count)
                    errors.Add("Duplicate selection identities.");
                foreach (var asset in resolved)
                {
                    foreach (var model in asset.Scene.Models)
                    {
                        try
                        {
                            Preserve(model.Model);
                            if (!validatedModels.Contains(model.Model)) {
                                var geometry=NmfReader.Read(model.Model);
                                if(Math.Abs(geometry.Bounds.Min.Y+model.Position.Y-10)>0.001f)
                                    throw new IOException("Isolated model base is not aligned with the preview ground.");
                                validatedModels.Add(model.Model);
                            }
                            exampleModel ??= model.Model;
                            Material(model.Material, model.MaterialText);
                        }
                        catch (Exception error) { errors.Add(asset.Id + ": " + error.Message); }
                        assets.Add(new { choice = asset.Id, model = model.Model, material = model.Material });
                    }
                    foreach (var surface in asset.Scene.Surfaces ?? [])
                    {
                        try
                        {
                            if (surface.Layer.MaterialIsTexture) Preserve(surface.Layer.Material);
                            else Material(surface.Layer.Material, surface.MaterialText);
                        }
                        catch (Exception error) { errors.Add(asset.Id + ": " + error.Message); }
                        assets.Add(new { choice = asset.Id, surfaceMaterial = surface.Layer.Material });
                    }
                }
                rows.Add(new { kind, id, era, status = errors.Count > 0 ? "error" : resolved.Count == 0 ? "no-assets" : "resolved", choices = resolved.Count, assets, errors });
            }
            catch (Exception error) { errors.Add(error.Message); rows.Add(new { kind, id, era, status = "error", errors }); }
            failures.AddRange(errors.Select(e => kind + "/" + id + "/" + era + ": " + e));
        }
        try
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(runtime, "config"), "*.ini", SearchOption.AllDirectories)) Preserve(file);
            foreach (string file in Directory.EnumerateFiles(Path.Combine(runtime, "vfx"), "*.json", SearchOption.AllDirectories)) Preserve(file);
            foreach (var family in InfrastructureDefinitions.Families)
            foreach (var source in InfrastructureDefinitions.Read(root, family.Id))
            {
                definitions++;
                foreach (string era in Eras)
                {
                    var draft = new DefinitionDraft(root, family.Id, source);
                    Audit(family.Id, source.Path, era, () => DefinitionPreviewAssets.Read(draft, era, scratch));
                    if (draft.Text != source.Original || draft.Dirty) failures.Add("Preview resolution changed the draft: " + source.Path);
                }
            }
            foreach (var profile in new RailClassLibrary(runtime).Load())
            {
                profiles++;
                foreach (string era in Eras) Audit("rail-profile", profile.Id, era, () =>
                {
                    var assets = new List<DefinitionPreviewAsset>();
                    DefinitionPreviewAssets.AddRailClass(assets, runtime, profile.Settings, era); return assets;
                });
            }
            InvalidAssets(output, exampleModel);
        }
        catch (Exception error) { failures.Add(error.ToString()); }
        foreach (var file in protectedFiles)
            if (!File.Exists(file.Key) || Hash(file.Key) != file.Value) failures.Add("Source changed: " + file.Key);
        File.WriteAllText(Path.Combine(output, "results.json"), JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(new {
            definitions, profiles, viewingEras = Eras, choices, noAssets, models = validatedModels.Count,
            materials = validatedMaterials.Count, protectedFiles = protectedFiles.Count, failures,
            scope = "Individual resolved assets only; no-assets does not assert that an assembled native scene is unavailable. No UI/game/native process or definition Save."
        }, new JsonSerializerOptions { WriteIndented = true }));
        foreach (string failure in failures) Console.Error.WriteLine(failure);
        Console.WriteLine($"Definition preview assets: {definitions} definitions, {profiles} profiles, {choices} choices, {noAssets} no-assets rows; {failures.Count} failures.");
        return failures.Count == 0 ? 0 : 1;
    }

    static void InvalidAssets(string output, string? exampleModel)
    {
        static void Reject(Action action, string label)
        {
            try { action(); } catch (IOException) { return; } catch (InvalidDataException) { return; } catch (ArgumentException) { return; }
            throw new IOException("Invalid preview asset accepted: " + label);
        }
        string small = Path.Combine(Path.GetTempPath(), "wodap-" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            string media = Path.Combine(small, "media"); Directory.CreateDirectory(media);
            using var staging = new NativeAssetPreviewFiles(media);
            Reject(() => staging.Stage(new([new("missing", Path.Combine(small, "missing.nmf"), Path.Combine(small, "missing.mtl"))])), "missing mesh");
            if (exampleModel != null)
                Reject(() => staging.Stage(new([new("missing-material", exampleModel, Path.Combine(small, "missing.mtl"))])), "missing material");
            string config = Path.Combine(output, "negative/config/infrastructure"), file = Path.Combine(config, "rail_bridges/custom/test/test.ini");
            const string empty = "$INTERNAL_NAME empty\n$NAME_STR Empty\n";
            var source = new InfrastructureDefinition(file, "Empty", "", "", false, empty);
            var draft = new DefinitionDraft(config, "rail_bridges", source);
            if (DefinitionPreviewAssets.Read(draft, "default", Path.Combine(output, "negative-scratch")).Count != 0)
                throw new IOException("An asset-free definition unexpectedly produced choices.");
            draft.Text = empty + "$PRIMARY_MODEL ../outside.nmf\n$PRIMARY_MATERIAL missing.mtl\n";
            Reject(() => DefinitionPreviewAssets.Read(draft, "default", Path.Combine(output, "negative-scratch")), "escaped local mesh");
            if (source.Original != empty) throw new IOException("Invalid preview changed the source definition.");
        }
        finally { if (Directory.Exists(small)) Directory.Delete(small, true); }
    }
}
