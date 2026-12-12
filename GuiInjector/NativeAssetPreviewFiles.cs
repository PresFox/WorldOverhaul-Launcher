using System.Text;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed record NativeAssetStagedScene(NativeViewerModelInstance[] Models, NativeViewerSurfaceLayer[] Surfaces,
    NativeViewerBillboard[] Lights, string? RoadSurfaceMaterial, string? JunctionCatalogue = null,
    IReadOnlyDictionary<string,string>? FactoryMaterials = null, string? RailBridgeDefinition = null);

/// <summary>Owns only a random temporary directory. Sources and catalogue files are read-only.</summary>
internal sealed class NativeAssetPreviewFiles : IDisposable
{
    const string JunctionDirectory = "native_1";
    readonly string mediaRoot;
    internal string Root { get; }
    readonly string mediaRelativeRoot;
    // Keep only the previous revision's adjusted maps. Each scene still gets private
    // immutable files, while moving a lamp or editing its diffuse tint reuses the bake.
    Dictionary<(CatalogueNormalAdjustment Adjustment,long Length,long Modified),string> recentNormals=new();
    int serial;
    internal static string BindTexturePaths(string material, IReadOnlyList<string> paths) =>
        CatalogueMaterialTuning.TextureLine.Replace(material, match => {
            if (!int.TryParse(match.Groups["slot"].Value, out int slot) || (uint)slot >= (uint)paths.Count)
                return match.Value;
            string path = Path.GetFullPath(paths[slot]).Replace('\\', '/');
            string token = match.Groups["kind"].Value.Contains("NOMIP", StringComparison.Ordinal) ? "$TEXTURE_NOMIP_MTL" : "$TEXTURE_MTL";
            return $"{match.Groups["indent"].Value}{token} {slot} \"{path}\"{match.Groups["tail"].Value}";
        });
    internal NativeAssetPreviewFiles(string mediaRoot) {
        this.mediaRoot = Path.GetFullPath(mediaRoot);
        string id = Guid.NewGuid().ToString("N")[..12];
        Root = Path.Combine(Path.GetTempPath(), "wo-ap", id);
        // The forestry and infrastructure catalogue readers require paths relative
        // to the game's media folder. Keep their files on the installation volume.
        mediaRelativeRoot = Path.Combine(Directory.GetParent(this.mediaRoot)!.FullName, "WorldOverhaul", "cache", "ap", id);
    }

    internal NativeAssetStagedScene Stage(NativeAssetScene scene)
    {
        bool junctionPreview = scene.Junction != null;
        string revision = Path.Combine(junctionPreview ? mediaRelativeRoot : Root, (++serial).ToString());
        string folder = junctionPreview ? Path.Combine(revision, JunctionDirectory) : revision;
        Directory.CreateDirectory(folder);
        if (scene.RailBridge is {} bridgeSource)
            foreach (var assetFile in bridgeSource.Assets) {
                string destination = Configuration.Within(folder,assetFile.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllBytes(destination,assetFile.Value);
            }
        var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var usedNormals = new Dictionary<(CatalogueNormalAdjustment,long,long),string>();
        int asset = 0;
        string AssetPath(string extension) {
            string path;
            do { path = Path.Combine(folder, (++asset).ToString() + extension); } while (Path.Exists(path));
            string enginePath = junctionPreview ? Path.GetRelativePath(mediaRoot, path) : path;
            if (Encoding.UTF8.GetByteCount(enginePath) >= 120) throw new IOException("Preview temporary path exceeds C3D's asset path limit.");
            return path;
        }
        string Copy(string source) {
            source = Path.GetFullPath(source);
            if (copied.TryGetValue(source, out var existing)) return existing;
            if (!File.Exists(source)) throw new FileNotFoundException("Preview asset is missing.", source);
            string path = AssetPath(Path.GetExtension(source));
            File.Copy(source, path); copied.Add(source, path); return path;
        }
        string Material(string source, string? text, IReadOnlyDictionary<string,CatalogueNormalAdjustment>? normals = null,
            CatalogueNormalAdjustment? surfaceNormal = null) {
            source = Path.GetFullPath(source);
            text ??= File.ReadAllText(source);
            string owner = Path.GetDirectoryName(source)!;
            string StageTextures(string body, CatalogueNormalAdjustment? normal) => CatalogueMaterialTuning.TextureLine.Replace(body, match => {
                string reference = match.Groups["file"].Value.Trim('"');
                string kind = match.Groups["kind"].Value;
                string texture = Path.GetFullPath(Path.Combine(kind.Contains("MTL", StringComparison.Ordinal) ? owner : mediaRoot, reference));
                string staged;
                if (normal != null && match.Groups["slot"].Value == "2") {
                    if (normal.Strength == 1) staged = Copy(normal.Source);
                    else {
                        var input=new FileInfo(normal.Source);
                        var key=(normal,input.Length,input.LastWriteTimeUtc.Ticks);
                        if (!usedNormals.TryGetValue(key,out var baked)) {
                            baked=AssetPath(".dds");
                            if (recentNormals.TryGetValue(key,out var previous)) File.Copy(previous,baked);
                            else File.WriteAllBytes(baked,CatalogueNormalMap.Bake(CatalogueNormalMap.ReadSource(normal.Source),normal.Strength));
                            usedNormals.Add(key,baked);
                        }
                        staged=baked;
                    }
                } else staged = Copy(texture);
                return match.Groups["indent"].Value + (kind.Contains("NOMIP", StringComparison.Ordinal) ? "$TEXTURE_NOMIP_MTL " : "$TEXTURE_MTL ") + match.Groups["slot"].Value + " " + Path.GetFileName(staged) + match.Groups["tail"].Value;
            });
            text = normals is { Count: >0 } ? CatalogueMaterialBlocks.Map(text,
                (name,body) => StageTextures(body,normals.GetValueOrDefault(name))) : StageTextures(text,surfaceNormal);
            string result = AssetPath(".mtl");
            File.WriteAllText(result, text, new UTF8Encoding(false)); return result;
        }
        var models = scene.Models.Select(model => new NativeViewerModelInstance(model.Id, Copy(model.Model),
            Material(model.Material, model.MaterialText, model.NormalMaps), model.Position, model.Rotation,
            MirrorX: model.MirrorX, ShaderProfile: model.Shader, Scale: model.Scale, MeshPart: model.MeshPart, AxisScale: model.AxisScale)).ToArray();
        var surfaces = (scene.Surfaces ?? []).Select(surface => surface.Layer with {
            Material = surface.Layer.MaterialIsTexture ? Copy(surface.Layer.Material) : Material(surface.Layer.Material, surface.MaterialText)
        }).ToArray();
        var lights = (scene.Lights ?? []).Select(light => string.IsNullOrEmpty(light.Texture) ? light : light with { Texture = Copy(light.Texture) }).ToArray();
        string? roadMaterial = scene.RoadSurface is {} road ? Material(road.Path, road.MaterialText, surfaceNormal:road.Normal) : null;
        string? junctionCatalogue = scene.Junction is {} junction ? StageJunction(revision, junction, models, Copy) : null;
        var factory = scene.FactoryConnection?.Materials.ToDictionary(pair => pair.Key,
            pair => Material(pair.Value.Path, pair.Value.Text, pair.Value.NormalMaps), StringComparer.Ordinal);
        string? railDefinition = null;
        if (scene.RailBridge is {} railBridge) {
            string text = railBridge.Definition;
            foreach (var model in models) {
                if (!BridgeStructure.ModelTokens.Contains(model.Id)) throw new IOException("Unknown rail bridge model role: " + model.Id);
                text = InfrastructureEdit.Set(text,model.Id,Path.GetFileName(model.Model));
                text = InfrastructureEdit.Set(text,model.Id.Replace("MODEL","MATERIAL",StringComparison.Ordinal),Path.GetFileName(model.Material));
            }
            railDefinition = AssetPath(".ini");
            File.WriteAllText(railDefinition,text,new UTF8Encoding(false));
        }
        recentNormals=usedNormals;
        return new(models, surfaces, lights, roadMaterial, junctionCatalogue, factory, railDefinition);
    }

    static string StageJunction(string revision, NativeJunctionPreview junction, NativeViewerModelInstance[] models, Func<string, string> copy)
    {
        var view = junction.Appearance.DeepClone().AsObject();
        var staged = models.ToDictionary(model => model.Id, StringComparer.Ordinal);
        var parts = AssemblySpecialParts.Read("junctions", view).ToArray();
        foreach (var part in parts)
        {
            var model = staged[part.Role(view)];
            part.ModelOwner![part.ModelKey!] = Path.GetFileName(model.Model);
            part.MaterialOwner[part.MaterialKey] = Path.GetFileName(model.Material);
        }
        foreach (var owner in parts.Select(part => part.MaterialOwner).Distinct())
        {
            // Listing images and advisory dependency lists refer to the source catalogue.
            // The staged materials contain the authoritative texture dependencies.
            owner.Remove("preview");
            owner.Remove("preview_top");
            owner.Remove("textures");
            owner.Remove("material_definition");
            if (owner["lights"] is not JsonArray lamps) continue;
            foreach (var lamp in lamps.OfType<JsonObject>())
            {
                string path = junction.Emissives[lamp["emissive"]!.GetValue<string>()];
                lamp["emissive"] = Path.GetFileName(copy(path));
            }
        }
        if (view["markings"] is JsonArray markings)
        {
            for (int i = 0; i < markings.Count; ++i)
            {
                if (markings[i] is not JsonObject row || row["texture"] is not JsonValue value ||
                    !value.TryGetValue<string>(out string? texture) || texture == null ||
                    !Path.GetExtension(texture).Equals(".dds", StringComparison.OrdinalIgnoreCase)) continue;
                // A missing optional texture stays missing without accidentally resolving
                // to another copied file with the same short basename.
                row["texture"] = junction.Markings != null && junction.Markings.TryGetValue(texture, out var path) && File.Exists(path)
                    ? Path.GetFileName(copy(path)) : $"missing_{i}.dds";
            }
        }
        view.Remove(CatalogueMaterialTuning.Key);
        view.Remove("construction_phases");

        var eras = new JsonObject { ["default"] = view };
        if (junction.Era != "default") eras[junction.Era] = view.DeepClone();
        var entry = new JsonObject {
            ["id"] = 1, ["internal_name"] = "native", ["name"] = "Junction preview",
            ["asset_directory"] = JunctionDirectory, ["era"] = eras
        };
        var catalogue = new JsonObject { ["eraSupported"] = 1, ["junctions"] = new JsonArray(entry) };
        string file = Path.Combine(revision, "junctions.json");
        File.WriteAllText(file, catalogue.ToJsonString());
        return file;
    }

    internal string StageTree(JsonObject data, IReadOnlyDictionary<string,string> assets)
    {
        bool seasons = data["seasons"]?["seasons"]?.GetValue<bool>() == true;
        var roles = seasons ? new[]{"material", "material_fall", "material_winter"} : new[]{"material"};
        var staged = Stage(new(roles.Select(role => new NativeAssetModel(role, assets["model"], assets[role])).ToArray()));
        string sourceFolder = Path.GetDirectoryName(staged.Models[0].Model)!;
        string folder = Path.Combine(mediaRelativeRoot, (++serial).ToString());
        string species = Path.Combine(folder, "preview_1");
        Directory.CreateDirectory(species);
        foreach (string file in Directory.GetFiles(sourceFolder)) File.Copy(file, Path.Combine(species, Path.GetFileName(file)));
        var copy = (JsonObject)data.DeepClone();
        copy["id"] = 1; copy["internal_name"] = "preview"; copy["location"] = "local";
        copy["model"] = Path.GetFileName(staged.Models[0].Model);
        copy["material"] = Path.GetFileName(staged.Models[0].Material);
        copy.Remove("preview"); copy.Remove("preview_top");
        if (seasons) for(int i=1;i<roles.Length;i++) copy["seasons"]![roles[i]] = Path.GetFileName(staged.Models[i].Material);
        string catalogue = Path.Combine(folder,"trees.json");
        File.WriteAllText(catalogue, new JsonObject { ["trees"] = new JsonArray(copy) }.ToJsonString());
        return catalogue;
    }

    public void Dispose() {
        foreach(string path in new[]{Root,mediaRelativeRoot})
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
