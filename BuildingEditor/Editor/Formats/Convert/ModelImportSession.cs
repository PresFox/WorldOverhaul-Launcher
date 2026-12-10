using System.Security.Cryptography;
using System.Text;
using SharpGLTF.Schema2;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

public sealed record ModelImportAnimation(int Index, string Name, double DurationSeconds,
    IReadOnlyList<string> UnsupportedReasons)
{
    public bool IsSupported => UnsupportedReasons.Count == 0;
}

/// <summary>A parsed import, shared by every host. Inspection never changes the source or a definition.</summary>
public sealed class ModelImportSession
{
    readonly ObjModel original;
    readonly MeshPreparationResult prepared;
    readonly ImportedMaterials materials;
    readonly GltfAnimationSource? animation;
    readonly string stem;
    readonly string materialName;
    public string SourcePath { get; }
    public string Name => Path.GetFileName(SourcePath);
    public int VertexCount => prepared.PreparedVertexCount;
    public int TriangleCount => prepared.Model.Meshes.Sum(mesh => mesh.Triangles.Count);
    public int MeshCount => prepared.Model.Meshes.Count;
    public IReadOnlyList<string> Warnings { get; }
    public IReadOnlyList<ModelImportAnimation> Animations { get; }

    ModelImportSession(string sourcePath, string stem, string materialName, ObjModel original, ImportedMaterials materials,
        GltfAnimationSource? animation, List<string> warnings)
    {
        SourcePath = sourcePath; this.stem = stem; this.original = original;
        this.materialName = materialName;
        this.materials = materials; this.animation = animation;
        Animations = animation?.Clips.Select(clip => new ModelImportAnimation(clip.Index, clip.Name,
            clip.DurationSeconds, clip.UnsupportedReasons)).ToArray() ?? [];
        bool hasAnimation = Animations.Any(clip => clip.IsSupported);
        prepared = MeshPreparation.Prepare(original, deduplicate: !hasAnimation,
            vertexBones: hasAnimation ? (mesh, vertex) => animation!.MeshBindings[original.Meshes[mesh]]
                .Vertices[vertex].Select(influence => influence.BoneIndex) : null);
        warnings.AddRange(prepared.Warnings);
        if (Animations.Count > 0)
            warnings.Add("Imported animations are separate NAF files. Their game actions and playback timing must be assigned in the definition that uses them.");
        Warnings = warnings.Distinct(StringComparer.Ordinal).ToArray();
    }

    public static ModelImportSession Open(string sourcePath,
        Func<string, RgbaImage?>? decodeImage = null, Func<byte[], RgbaImage?>? decodeBytes = null,
        string? wavefrontMaterialPath = null) =>
        OpenCore(sourcePath, decodeImage, decodeBytes, wavefrontMaterialPath, replacement:false, CancellationToken.None);

    internal static ModelImportSession OpenReplacement(string sourcePath, Func<string, RgbaImage?>? decodeImage,
        Func<byte[], RgbaImage?>? decodeBytes, string? wavefrontMaterialPath, CancellationToken token) =>
        OpenCore(sourcePath, decodeImage, decodeBytes, wavefrontMaterialPath, replacement:true, token);

    static ModelImportSession OpenCore(string sourcePath, Func<string, RgbaImage?>? decodeImage,
        Func<byte[], RgbaImage?>? decodeBytes, string? wavefrontMaterialPath, bool replacement, CancellationToken token)
    {
        string path = Path.GetFullPath(sourcePath);
        if (!ModelConverter.IsConvertible(path)) throw new InvalidDataException("Choose an OBJ with its MTL/textures, or a GLB model.");
        if (!File.Exists(path)) throw new FileNotFoundException("The selected model no longer exists.", path);
        if (new FileInfo(path).Length > 256L * 1024 * 1024)
            throw new InvalidDataException("The selected model exceeds the 256 MiB import limit.");
        string stem = FileStem(Path.GetFileNameWithoutExtension(path));
        var warnings = new List<string>();
        ObjModel geometry;
        ImportedMaterials materialData;
        GltfAnimationSource? animation = null;
        if (Path.GetExtension(path).Equals(".obj", StringComparison.OrdinalIgnoreCase))
        {
            geometry = ObjReader.Read(path);
            token.ThrowIfCancellationRequested();
            var names = replacement ? ReplacementModelImport.SlotNames(geometry.Materials,warnings) : geometry.Materials;
            if (replacement && wavefrontMaterialPath == null)
            {
                // The user chose the textures-only flow, even if an mtllib
                // happens to exist beside the OBJ.
                materialData = new ImportedMaterials(MtlWriter.Write(names.Select(name => (name,"blankdiffuse.dds")).ToArray()),
                    new Dictionary<string,byte[]>()) { UnassignedDiffuseSlots = Enumerable.Range(0,names.Count).ToArray() };
            }
            else
                materialData = ImportMaterials.FromObj(path, geometry.Materials, stem, warnings, decodeImage, decodeBytes,
                    materialPath: wavefrontMaterialPath, outputNames: replacement ? names : null, token:token);
            if (replacement) geometry = geometry with { Materials = names };
        }
        else
        {
            var source = ModelRoot.Load(path);
            geometry = GltfReader.Read(source, path, out var geometryWarnings, out _, out var bindings,
                out var orderedMaterials, readMaterialImages: false);
            warnings.AddRange(geometryWarnings);
            token.ThrowIfCancellationRequested();
            if (replacement) geometry = geometry with { Materials = ReplacementModelImport.SlotNames(geometry.Materials,warnings) };
            materialData = ImportMaterials.FromGltf(source, path, orderedMaterials, geometry.Materials,
                stem, warnings, decodeImage, decodeBytes, token, replacement);
            animation = GltfAnimationImport.Inspect(source, geometry, bindings);
            if (bindings.Values.Any(binding => binding.Primitive.MorphTargetsCount > 0))
                warnings.Add("Morph targets (shape keys) are not converted. The model uses its base mesh, and clips that animate morph weights cannot be imported.");
        }
        if (geometry.Meshes.Count == 0) throw new InvalidDataException("The selected model contains no triangle geometry.");
        token.ThrowIfCancellationRequested();
        return new ModelImportSession(path, stem, replacement ? stem + ".mtl" : ModelConverter.GameMaterialName(stem),
            geometry, materialData, animation, warnings);
    }

    public ModelImportFiles Export(IReadOnlyCollection<int> animationIndices, int samplesPerSecond = 30,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(animationIndices);
        if (samplesPerSecond is < 1 or > 120) throw new ArgumentOutOfRangeException(nameof(samplesPerSecond));
        cancellationToken.ThrowIfCancellationRequested();
        int[] selected = animationIndices.Distinct().Order().ToArray();
        foreach (int index in selected)
        {
            var clip = Animations.SingleOrDefault(clip => clip.Index == index)
                ?? throw new InvalidDataException("An animation selection no longer belongs to this model.");
            if (!clip.IsSupported) throw new InvalidDataException($"Animation '{clip.Name}' cannot be imported: {string.Join("; ", clip.UnsupportedReasons)}");
        }
        byte[] model;
        if (selected.Length > 0)
        {
            var skins = new Dictionary<ObjMesh, NativeMeshSkin>();
            for (int i = 0; i < prepared.Model.Meshes.Count; i++)
            {
                var mapping = prepared.Sources[i];
                var source = animation!.MeshBindings[original.Meshes[mapping.SourceMeshIndex]];
                skins.Add(prepared.Model.Meshes[i], new NativeMeshSkin(mapping.SourceVertexIndices
                    .Select(vertex => source.Vertices[vertex]).ToArray()));
            }
            model = NmfWriter.Write(prepared.Model, animation!.Bones, skins);
        }
        else model = NmfWriter.Write(prepared.Model);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [stem + ".nmf"] = model,
            [materialName] = new UTF8Encoding(false).GetBytes(materials.MtlText)
        };
        foreach (var texture in materials.Textures) files.Add(texture.Key, texture.Value);
        var animationNames = new List<string>();
        foreach (int index in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var clip = Animations.Single(clip => clip.Index == index);
            string name = $"{stem}_anim_{index + 1}_{FileStem(clip.Name)}.naf";
            files.Add(name, GltfAnimationImport.Sample(animation!, index, samplesPerSecond, cancellationToken));
            animationNames.Add(name);
        }
        var warnings = Warnings.ToList();
        foreach (var clip in Animations.Where(clip => !selected.Contains(clip.Index)))
            warnings.Add($"Animation '{clip.Name}' was not imported.");
        cancellationToken.ThrowIfCancellationRequested();
        return ModelImportFiles.Stage(stem + ".nmf", materialName, files,
            animationNames, warnings, cancellationToken, materials.UnassignedDiffuseSlots);
    }

    internal static string FileStem(string name)
    {
        string value = new(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
        value = value.Trim('_');
        if (value.Length == 0) value = "model";
        if (value.Length <= 40 && value == name) return value;
        string hash = System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8].ToLowerInvariant();
        return value[..Math.Min(value.Length, 31)] + "_" + hash;
    }
}

/// <summary>Temporary converted files, or an unchanged existing NMF. The receiving editor owns this lifetime.</summary>
public sealed class ModelImportFiles : IDisposable
{
    readonly string? ownedFolder;
    readonly string[] paths;
    bool disposed;
    public string ModelPath { get; }
    public string? MaterialPath { get; }
    public IReadOnlyList<string> AnimationPaths { get; }
    public IReadOnlyList<string> Warnings { get; }
    public IReadOnlyList<int> UnassignedDiffuseSlots { get; private init; } = [];
    public bool WasConverted { get; private init; }

    ModelImportFiles(string modelPath, string? materialPath, string[] paths, string[] animations,
        IReadOnlyList<string> warnings, string? ownedFolder)
    {
        ModelPath = modelPath; MaterialPath = materialPath; this.paths = paths;
        AnimationPaths = animations; Warnings = warnings; this.ownedFolder = ownedFolder;
    }

    public static ModelImportFiles ForExisting(string path)
    {
        string full = Path.GetFullPath(path);
        if (!Path.GetExtension(full).Equals(".nmf", StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            throw new InvalidDataException("Choose an existing NMF model.");
        return new(full, null, [full], [], [], null);
    }

    public static ModelImportFiles Stage(string model, string material, IReadOnlyDictionary<string, byte[]> files,
        IReadOnlyList<string> animations, IReadOnlyList<string> warnings, CancellationToken token,
        IReadOnlyList<int>? unassignedDiffuseSlots = null, bool wasConverted = true)
    {
        token.ThrowIfCancellationRequested();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in files.Keys)
        {
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name || name.EndsWith('.') || name.EndsWith(' ') ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !names.Add(name))
                throw new InvalidDataException("Import outputs must have unique local filenames.");
        }
        if (!names.Contains(model) || !names.Contains(material) || animations.Any(name => !names.Contains(name)))
            throw new InvalidDataException("The staged package is missing a model, material or animation file.");
        string folder = Path.Combine(ImportRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                File.WriteAllBytes(Path.Combine(folder, file.Key), file.Value);
            }
            token.ThrowIfCancellationRequested();
            return new(Path.Combine(folder, model), Path.Combine(folder, material),
                files.Keys.Select(name => Path.Combine(folder, name)).ToArray(),
                animations.Select(name => Path.Combine(folder, name)).ToArray(), warnings.ToArray(), folder)
                { UnassignedDiffuseSlots = unassignedDiffuseSlots?.ToArray() ?? [], WasConverted = wasConverted };
        }
        catch { RemoveOwnedFolder(folder); throw; }
    }

    public ConversionResult CopyTo(string destination, bool overwrite = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (MaterialPath == null) throw new InvalidOperationException("An existing NMF needs its material selected by the editor.");
        string folder = Path.GetFullPath(destination);
        Directory.CreateDirectory(folder);
        var copies = paths.Select(source => (Source: source, Destination: Path.Combine(folder, Path.GetFileName(source)))).ToArray();
        if (!overwrite && copies.Any(file => File.Exists(file.Destination)))
            throw new IOException("This folder already contains files with the imported model's names.");
        var original = new Dictionary<string, byte[]?>();
        try
        {
            foreach (var file in copies)
            {
                original[file.Destination] = File.Exists(file.Destination) ? File.ReadAllBytes(file.Destination) : null;
                AtomicFile.Save(file.Destination, File.ReadAllBytes(file.Source), null);
            }
        }
        catch
        {
            foreach (var file in original)
            {
                if (file.Value == null) File.Delete(file.Key);
                else AtomicFile.Save(file.Key, file.Value, null);
            }
            throw;
        }
        return new(Path.Combine(folder, Path.GetFileName(ModelPath)), Path.Combine(folder, Path.GetFileName(MaterialPath)),
            copies.Where(file => Path.GetExtension(file.Source).Equals(".dds", StringComparison.OrdinalIgnoreCase))
                .Select(file => file.Destination).ToArray(), Warnings)
        {
            AnimationPaths = AnimationPaths.Select(path => Path.Combine(folder, Path.GetFileName(path))).ToArray()
        };
    }

    static string ImportRoot => Path.Combine(Path.GetTempPath(), "WorldOverhaul", "model-imports");
    static void RemoveOwnedFolder(string folder)
    {
        string full = Path.GetFullPath(folder);
        string root = Path.GetFullPath(ImportRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Import cleanup is outside its temporary folder.");
        if (Directory.Exists(full)) Directory.Delete(full, true);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (ownedFolder == null) return;
        try { RemoveOwnedFolder(ownedFolder); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
