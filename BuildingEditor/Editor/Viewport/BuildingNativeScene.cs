using System.Text;
using System.Text.RegularExpressions;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Stages read-only building assets for the native renderer. Keep alive until the
/// renderer has released its scene; Dispose deletes only this owner's random temporary folder.</summary>
internal sealed class BuildingNativeScene : IDisposable
{
    private readonly string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wo-bv"));
    private readonly string root;
    private int nextFile;
    private readonly Dictionary<object, Assets> sources = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> generated = new(StringComparer.OrdinalIgnoreCase);
    private string? committed;
    private bool disposed;
    private static readonly Regex TextureLine = new(
        @"(?m)^(?<indent>[ \t]*)\$(?<kind>TEXTURE(?:_NOMIP_MTL|_MTL_NOMIP|_NOMIP|_MTL|CUBE)?)[ \t]+(?<slot>\d+)[ \t]+(?<file>""[^""\r\n]+""|[^\s;#]+)(?<tail>[^\r\n]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    sealed class Assets
    {
        internal string? OriginalModel;
        internal string? Material;
        internal string? EmissiveMaterial;
        internal string? EmissiveModel;
        internal string? LegacyDefinition;
    }

    internal BuildingNativeScene() => root = PathGuard.Within(parent, Guid.NewGuid().ToString("N"));

    /// <summary>Uses the original authored NMF unless mesh editing replaced a mesh. Edited
    /// positions and the returned instance remain in building-local coordinates. The host
    /// places the instance at the current site's elevation when submitting it to C3D.</summary>
    internal IReadOnlyList<NativeViewerModelInstance> Stage(BuildingScene scene, BuildingScene? undergroundScene = null,
        float cutHeight = float.PositiveInfinity)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ObjectDisposedException.ThrowIf(disposed, this);
        CleanGenerated();
        var active = undergroundScene ?? scene;
        if (active.Meshes.Count == 0) return [];
        var building = scene.Building ?? throw new InvalidOperationException("Building assets require their owning building.");
        var source = active.UndergroundSource;
        var originalModel = source?.Model ?? building.Model;
        var meshes = active.Meshes.Select(item => item.Mesh).ToArray();
        var materialNames = undergroundScene != null && source == null
            ? active.Materials.Select(material => material.Name).ToArray() : originalModel.MaterialNames;
        var model = originalModel with { Meshes = meshes, MaterialNames = materialNames, Bounds = active.Bounds };
        string? modelPath = null;
        string? materialPath = source != null ? PathGuard.Within(building.Folder, source.MtlPath) :
            undergroundScene == null ? building.MaterialPath : null;
        if (cutHeight < active.Bounds.Max.Y)
            model = BuildingModelCut.Below(model, cutHeight);
        else if ((undergroundScene == null || source != null) && originalModel.Meshes.SequenceEqual(meshes, ReferenceEqualityComparer.Instance))
            modelPath = source == null ? building.ModelPath : PathGuard.Within(building.Folder, source.NmfPath);

        if (model.Meshes.Count == 0) return [];
        Directory.CreateDirectory(root);
        // Reopening/reimporting a file creates a new document/model object even when its path
        // is unchanged. Live geometry edits continue using the same material and textures.
        object sourceKey = undergroundScene == null ? building : (object?)source ?? undergroundScene;
        if (!sources.TryGetValue(sourceKey, out var assets))
            sources.Add(sourceKey, assets = new Assets());
        if (assets.Material == null)
        {
            var textures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            assets.Material = StageMaterial(model, materialPath, building, textures);
            if (undergroundScene == null && building.RenderConfig.EmissiveMaterial is { } night)
                StageNight(assets, building, model, textures, night);
            if (undergroundScene == null && WorldLightBlocks.UsesLegacyLights(building.IniText)
                && string.Equals(Path.GetExtension(building.IniPath), ".ini", StringComparison.OrdinalIgnoreCase)
                && File.Exists(building.IniPath))
                assets.LegacyDefinition = Path.GetFullPath(building.IniPath);
        }
        string stagedModel;
        if (modelPath != null) stagedModel = assets.OriginalModel ??= CopyAsset(modelPath);
        else
        {
            stagedModel = Destination(".nmf");
            generated.Add(stagedModel);
            File.WriteAllBytes(stagedModel, NmfWriter.Write(model));
        }
        // A same-mesh night skin follows edits and cuts. A separate window mesh
        // only matches the original uncut building, never an edited silhouette.
        bool showNight = undergroundScene == null && (modelPath != null || assets.EmissiveModel == null);
        return [new NativeViewerModelInstance("building", stagedModel, assets.Material, default,
            TransientModel: true) {
            EmissiveMaterial = showNight ? assets.EmissiveMaterial : null,
            EmissiveModel = showNight ? assets.EmissiveModel : null,
            BuildingDefinition = assets.LegacyDefinition
        }];
    }

    // Called after C3D acknowledges a replacement. The committed file remains available for
    // native scene rollback/resize; superseded or abandoned edits are disposable snapshots.
    internal void Commit(IReadOnlyList<NativeViewerModelInstance> models)
    {
        committed = models.Count == 0 ? null : models[0].Model;
        CleanGenerated();
    }

    void CleanGenerated()
    {
        foreach (var path in generated.ToArray())
        {
            if (path == committed) continue;
            try { File.Delete(path); generated.Remove(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    string Destination(string extension) => PathGuard.Within(root,
        (++nextFile).ToString("x", System.Globalization.CultureInfo.InvariantCulture) + extension);

    string CopyAsset(string source)
    {
        source = PathGuard.Within(Path.GetDirectoryName(Path.GetFullPath(source))!, Path.GetFileName(source));
        if (!File.Exists(source)) throw new FileNotFoundException("Native building preview asset is missing.", source);
        if (new FileInfo(source).Length > 256L * 1024 * 1024) throw new IOException("Native building preview asset exceeds 256 MiB.");
        string destination = Destination(Path.GetExtension(source));
        File.Copy(source, destination);
        return destination;
    }

    void StageNight(Assets assets, LoadedBuilding owner, SceneModel model, Dictionary<string, string> textures, string night)
    {
        try
        {
            string material = BuildingStore.MaterialAsset(owner.Location, night);
            string? separate = null;
            if (owner.RenderConfig.EmissiveModel is { } declared)
            {
                string path = BuildingStore.ModelAsset(owner.Location, declared);
                if (!path.Equals(owner.ModelPath, StringComparison.OrdinalIgnoreCase))
                    separate = CopyAsset(path);
            }
            assets.EmissiveMaterial = StageMaterial(model, material, owner, textures, emissive: true);
            assets.EmissiveModel = separate;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            EditorLog.Write($"Native building preview: using the daytime material because {night} could not be staged. {ex.Message}");
        }
    }

    string StageMaterial(SceneModel model, string? material, LoadedBuilding owner, Dictionary<string, string> copied,
        bool emissive = false)
    {
        string Copy(string source)
        {
            if (!copied.TryGetValue(source, out var destination)) copied.Add(source, destination = CopyAsset(source));
            return destination;
        }
        string text = "";
        string mtlFolder = material == null ? owner.Folder : Path.GetDirectoryName(Path.GetFullPath(material))!;
        if (material != null && File.Exists(material))
        {
            material = PathGuard.Within(mtlFolder, Path.GetFileName(material));
            if (new FileInfo(material).Length > 2 * 1024 * 1024) throw new IOException("Building material exceeds 2 MiB.");
            text = File.ReadAllText(material);
        }
        if (!text.Contains("$SUBMATERIAL", StringComparison.OrdinalIgnoreCase))
        {
            if (emissive) throw new InvalidDataException($"Missing or invalid emissive material: {material}");
            bool missing = text.Length == 0;
            EditorLog.Write(missing ? "Native building preview: missing material; using neutral materials." : "Native building preview: converting legacy Wavefront materials.");
            var definitions = missing ? Array.Empty<MaterialDefinition>() : MtlMaterials.Parse(text);
            var names = model.MaterialNames.Count > 0 ? model.MaterialNames : new[] { "material" };
            text = MtlWriter.WriteBuildingPreview(names.Select(name =>
            {
                var definition = definitions.FirstOrDefault(item => item.Name == name) ?? definitions.FirstOrDefault();
                return definition == null ? new MaterialDefinition(name, null, false, null) : definition with { Name = name };
            }));
        }
        string LocalTexture(string reference)
        {
            if (Path.IsPathRooted(reference)) throw new InvalidDataException("Expected a relative material texture path.");
            string resolved = Path.GetFullPath(Path.Combine(mtlFolder, reference));
            // Shared Workshop textures legitimately sit beside a building folder. Keep
            // them inside the selected media/workshop tree and reject linked paths.
            foreach (string? allowed in new[] { owner.Location.MediaRoot, owner.Location.WorkshopRoot, owner.Folder })
            {
                if (allowed == null) continue;
                string relative = Path.GetRelativePath(allowed, resolved);
                if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                return PathGuard.Within(allowed, relative);
            }
            throw new InvalidDataException("Material texture escapes the selected building asset roots.");
        }
        text = TextureLine.Replace(text, match =>
        {
            string reference = match.Groups["file"].Value.Trim('"');
            string kind = match.Groups["kind"].Value.ToUpperInvariant();
            string texture;
            try
            {
                string source;
                if (kind.Contains("MTL", StringComparison.Ordinal)) source = LocalTexture(reference);
                else if (reference.StartsWith("workshop_subscribed/", StringComparison.OrdinalIgnoreCase) || reference.StartsWith("workshop_subscribed\\", StringComparison.OrdinalIgnoreCase))
                    source = PathGuard.Within(owner.Location.WorkshopRoot ?? throw new IOException("Workshop texture root is unavailable."), reference[20..]);
                else source = PathGuard.Within(owner.Location.MediaRoot, reference);
                texture = Copy(source);
            }
            catch (Exception ex) when (!emissive && (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException))
            {
                EditorLog.Write("Native building texture unavailable: " + reference + ": " + ex.Message);
                if (kind == "TEXTURECUBE") return "# Unavailable cube texture slot " + match.Groups["slot"].Value;
                string? fallback = match.Groups["slot"].Value switch { "0" => "blankdiffuse.dds", "1" => "blankspecular.dds", "2" => "blankbump.dds", _ => null };
                if (fallback == null) return "# Unavailable optional texture slot " + match.Groups["slot"].Value;
                try { texture = Copy(PathGuard.Within(owner.Location.MediaRoot, fallback)); }
                catch (Exception fallbackError) when (fallbackError is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    EditorLog.Write("Native building fallback texture unavailable: " + fallbackError.Message);
                    return "# Unavailable texture slot " + match.Groups["slot"].Value;
                }
            }
            string directive = kind == "TEXTURECUBE" ? "$TEXTURECUBE " :
                kind.Contains("NOMIP", StringComparison.Ordinal) ? "$TEXTURE_NOMIP_MTL " : "$TEXTURE_MTL ";
            return match.Groups["indent"].Value + directive +
                match.Groups["slot"].Value + " " + Path.GetFileName(texture) + match.Groups["tail"].Value;
        });
        string stagedMaterial = Destination(".mtl");
        File.WriteAllText(stagedMaterial, text, new UTF8Encoding(false));
        return stagedMaterial;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try
        {
            string owned = PathGuard.Within(parent, Path.GetFileName(root));
            if (owned == root && Directory.Exists(owned)) Directory.Delete(owned, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
