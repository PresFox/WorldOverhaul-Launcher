using System.Text;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal sealed record NativeAssetStagedScene(NativeViewerModelInstance[] Models, NativeViewerSurfaceLayer[] Surfaces,
    NativeViewerBillboard[] Lights, string? RoadSurfaceMaterial);

/// <summary>Owns only a random temporary directory. Sources and catalogue files are read-only.</summary>
internal sealed class NativeAssetPreviewFiles : IDisposable
{
    readonly string mediaRoot;
    internal string Root { get; }
    readonly string treeRoot;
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
        // Forestry uses media-relative paths, so its private catalogue remains
        // on the installation volume. Model/surface loaders accept absolute paths.
        treeRoot = Path.Combine(Directory.GetParent(this.mediaRoot)!.FullName, "WorldOverhaul", "cache", "ap", id);
    }

    internal NativeAssetStagedScene Stage(NativeAssetScene scene)
    {
        string folder = Path.Combine(Root, (++serial).ToString());
        Directory.CreateDirectory(folder);
        var copied = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var usedNormals = new Dictionary<(CatalogueNormalAdjustment,long,long),string>();
        int asset = 0;
        string Copy(string source) {
            source = Path.GetFullPath(source);
            if (copied.TryGetValue(source, out var existing)) return existing;
            if (!File.Exists(source)) throw new FileNotFoundException("Preview asset is missing.", source);
            string path = Path.Combine(folder, (++asset).ToString() + Path.GetExtension(source));
            if (Encoding.UTF8.GetByteCount(path) >= 120) throw new IOException("Preview temporary path exceeds C3D's asset path limit.");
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
                            baked=Path.Combine(folder,(++asset).ToString()+".dds");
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
            string result = Path.Combine(folder, (++asset).ToString() + ".mtl");
            File.WriteAllText(result, text, new UTF8Encoding(false)); return result;
        }
        var models = scene.Models.Select(model => new NativeViewerModelInstance(model.Id, Copy(model.Model),
            Material(model.Material, model.MaterialText, model.NormalMaps), model.Position, model.Rotation,
            ShaderProfile: model.Shader, Scale: model.Scale, MeshPart: model.MeshPart, AxisScale: model.AxisScale)).ToArray();
        var surfaces = (scene.Surfaces ?? []).Select(surface => surface.Layer with {
            Material = surface.Layer.MaterialIsTexture ? Copy(surface.Layer.Material) : Material(surface.Layer.Material, surface.MaterialText)
        }).ToArray();
        var lights = (scene.Lights ?? []).Select(light => string.IsNullOrEmpty(light.Texture) ? light : light with { Texture = Copy(light.Texture) }).ToArray();
        string? roadMaterial = scene.RoadSurface is {} road ? Material(road.Path, road.MaterialText, surfaceNormal:road.Normal) : null;
        recentNormals=usedNormals;
        return new(models, surfaces, lights, roadMaterial);
    }

    internal string StageTree(JsonObject data, IReadOnlyDictionary<string,string> assets)
    {
        bool seasons = data["seasons"]?["seasons"]?.GetValue<bool>() == true;
        var roles = seasons ? new[]{"material", "material_fall", "material_winter"} : new[]{"material"};
        var staged = Stage(new(roles.Select(role => new NativeAssetModel(role, assets["model"], assets[role])).ToArray()));
        string sourceFolder = Path.GetDirectoryName(staged.Models[0].Model)!;
        string folder = Path.Combine(treeRoot, (++serial).ToString());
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
        foreach(string path in new[]{Root,treeRoot})
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
