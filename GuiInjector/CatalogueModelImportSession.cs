using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

/// <summary>Detached working files for one model chooser. Complete hands a separate, self-contained
/// package to the catalogue draft. Closing either owner only removes its own temporary files.</summary>
internal sealed class CatalogueModelImportSession(string gameRoot, bool treeMaterial = false) : IDisposable
{
    readonly string media = Path.Combine(Path.GetFullPath(gameRoot), "media_soviet");
    const int MaxTextureBytes = 64 * 1024 * 1024;
    const long MaxPackageBytes = 256L * 1024 * 1024;
    static readonly Regex MaterialEnd = new(@"(?im)^[ 	]*\$END(?=[ 	\r\n;#]|\z)");
    ModelImportFiles? model;
    string? sourcePath;
    string material = "";
    string? originalTextureMaterial;
    Dictionary<(string Name,int Slot),string> problems = [];
    bool disposed;

    internal string? ModelPath => model?.ModelPath;
    internal string? MaterialPath => Path.ChangeExtension(ModelPath, ".mtl");
    internal IReadOnlyList<string> Submaterials { get; private set; } = [];
    internal bool CanApply => model != null && problems.Count == 0;
    internal string? FirstIssue => model == null ? "Choose a model first." : problems.Values.FirstOrDefault();
    internal IReadOnlyList<string> MissingDiffuse => Submaterials.Where(name => problems.ContainsKey((name,0))).ToArray();
    internal IReadOnlyList<string> Warnings => (model?.Warnings ?? []).Concat(problems.Values).Distinct().ToArray();

    internal void PreloadNative(string modelPath, string materialPath, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (model != null) throw new InvalidOperationException("This session already has a model.");
        var mesh = NmfReader.Read(modelPath);
        if (mesh.Bounds.IsEmpty || mesh.Meshes.All(part => part.TriangleCount == 0))
            throw new InvalidDataException("This NMF has no drawable model.");
        SetNativeMaterial(modelPath, materialPath, token);
        originalTextureMaterial = TextureMaterialFingerprint();
        sourcePath = modelPath;
    }

    void SetNativeMaterial(string modelPath, string materialPath, CancellationToken token)
    {
        string text = RoadContentLibrary.ReadAuthoredMaterial(materialPath);
        string[] names = CatalogueMaterialBlocks.Read(text[..MaterialEndIndex(text)]).Keys.ToArray();
        if (names.Length == 0) throw new InvalidDataException("The selected game material has no submaterials to edit.");
        var next = Pack(modelPath, materialPath, text, checkAspect: false, warnings: [], wasConverted: false, token);
        try
        {
            string stagedText = RoadContentLibrary.ReadAuthoredMaterial(next.MaterialPath!);
            token.ThrowIfCancellationRequested();
            var previous = model;
            model = next;
            material = stagedText;
            Submaterials = names;
            problems.Clear();
            previous?.Dispose();
        }
        catch { next.Dispose(); throw; }
    }

    string TextureMaterialFingerprint()
    {
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return ReplaceTextureLines(material, line =>
        {
            string path = CatalogueMaterialTuning.TexturePath(line, MaterialPath!, media);
            if (!hashes.TryGetValue(path, out string? hash))
            {
                using var input = File.OpenRead(path);
                hashes[path] = hash = Convert.ToHexString(SHA256.HashData(input));
            }
            return LocalReference(line, hash);
        });
    }

    int MaterialEndIndex(string text)
    {
        if (treeMaterial && MaterialEnd.Match(text) is { Success: true } end) return end.Index;
        return text.Length;
    }

    string ReplaceTextureLines(string text, MatchEvaluator replace)
    {
        int end = MaterialEndIndex(text);
        return CatalogueMaterialTuning.TextureLine.Replace(text[..end], replace) + text[end..];
    }

    internal ModelImportFiles? CompleteTextureEdit(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (originalTextureMaterial == null) throw new InvalidOperationException("Open a native model and material first.");
        return TextureMaterialFingerprint() == originalTextureMaterial ? null : Complete(token);
    }

    internal void SetModel(string modelPath, string? materialPath = null, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        Exception? imageError = null;
        RgbaImage? Decode(byte[] bytes)
        {
            try { return ModelTextureImport.DecodeImage(bytes); }
            catch (InvalidDataException ex) { imageError ??= ex; throw; }
        }
        var next = ReplacementModelImport.Stage(modelPath, materialPath, decodeBytes:Decode, token:token);
        try
        {
            // The general converter can fall back when an image fails to decode. A catalogue import
            // must report a bad selected texture even if that fallback produced a valid DDS.
            if (imageError != null) throw new InvalidDataException(imageError.Message,imageError);
            string text = RoadContentLibrary.ReadAuthoredMaterial(next.MaterialPath!);
            var blocks = CatalogueMaterialBlocks.Read(text);
            if (blocks.Count == 0) throw new InvalidDataException("The selected model has no submaterials to edit.");
            var issues = InspectTextures(blocks,next,token);
            token.ThrowIfCancellationRequested();
            Configuration.SaveAtomic(Path.ChangeExtension(next.ModelPath,".mtl"),text);
            var previous = model;
            model = next;
            sourcePath = Path.GetFullPath(modelPath);
            material = text;
            Submaterials = blocks.Keys.ToArray();
            problems = issues;
            previous?.Dispose();
        }
        catch { next.Dispose(); throw; }
    }

    internal void SetMaterial(string materialPath, CancellationToken token = default)
    {
        if (sourcePath == null) throw new InvalidOperationException("Choose the model first.");
        if (originalTextureMaterial == null) SetModel(sourcePath, materialPath, token);
        else SetNativeMaterial(ModelPath!, materialPath, token);
    }

    Dictionary<(string,int),string> InspectTextures(Dictionary<string,string> blocks, ModelImportFiles next, CancellationToken token)
    {
        var issues = new Dictionary<(string,int),string>();
        var checkedPaths = new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name,body) in blocks)
        {
            var slots = new HashSet<int>();
            foreach (Match line in CatalogueMaterialTuning.TextureLine.Matches(body))
            {
                token.ThrowIfCancellationRequested();
                int slot = Slot(line);
                if (!slots.Add(slot)) throw new InvalidDataException($"Submaterial {name} has two textures in slot {slot}.");
                string path = CatalogueMaterialTuning.TexturePath(line,next.MaterialPath!,media);
                if (!checkedPaths.TryGetValue(path,out var issue))
                {
                    try { ReadTexture(path); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                    { issue = ex.Message; }
                    checkedPaths[path] = issue;
                }
                if (issue != null) issues[(name,slot)] = $"{name}, texture slot {slot}: {issue}";
            }
            if (!slots.Contains(0)) issues[(name,0)] = $"Choose a diffuse texture for {name}.";
        }
        if (next.UnassignedDiffuseSlots.Count > 0)
        {
            var names = NmfReader.Read(next.ModelPath).MaterialNames;
            foreach (int index in next.UnassignedDiffuseSlots)
                issues[(names[index],0)] = $"Choose a diffuse texture for {names[index]}.";
        }
        return issues;
    }

    internal string? TextureName(string submaterial, SurfaceTextureKind slot, int? nativeSlot = null)
    {
        int index = nativeSlot ?? (int)slot;
        if (!CatalogueMaterialBlocks.Read(material[..MaterialEndIndex(material)]).TryGetValue(submaterial,out var body) ||
            problems.ContainsKey((submaterial,index))) return null;
        var line = CatalogueMaterialTuning.TextureLine.Matches(body).FirstOrDefault(m => Slot(m) == index);
        return line == null ? null : Path.GetFileName(line.Groups["file"].Value.Trim().Trim('"').Replace('\\','/'));
    }

    internal string SetTexture(string submaterial, SurfaceTextureKind slot, string imagePath, CancellationToken token = default,
        int? nativeSlot = null)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if (!Submaterials.Contains(submaterial) || !Enum.IsDefined(slot))
            throw new InvalidOperationException("Choose a model and one of its material slots first.");
        token.ThrowIfCancellationRequested();
        string folder = Path.GetDirectoryName(ModelPath!)!;
        var prepared = ModelTextureImport.Prepare(imagePath,slot,folder);
        token.ThrowIfCancellationRequested();
        byte[] bytes = ReadTexture(prepared.Path);
        string name = TextureFilename(prepared.Path,candidate =>
        {
            string path = Configuration.Within(folder,candidate);
            return File.Exists(path) && !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
        });
        string target = Configuration.Within(folder,name);
        if (!File.Exists(target)) Configuration.SaveAtomicBytes(target,bytes);
        int index = nativeSlot ?? (int)slot;
        int end = MaterialEndIndex(material);
        string text = CatalogueMaterialBlocks.Map(material[..end],(block,body) =>
            block == submaterial ? ReplaceTexture(body,index,name) : body) + material[end..];
        token.ThrowIfCancellationRequested();
        Configuration.SaveAtomic(MaterialPath!,text);
        material = text;
        problems.Remove((submaterial,index));
        return prepared.Message;
    }

    static int Slot(Match line) => int.Parse(line.Groups["slot"].Value,System.Globalization.CultureInfo.InvariantCulture);

    // Keep names recognizable and portable. Two source directories can each contain a diffuse.dds.
    static string TextureFilename(string path,Func<string,bool> unavailable)
    {
        string stem = new(Path.GetFileNameWithoutExtension(path).Select(c =>
            char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').Take(96).ToArray());
        if (stem.Length == 0) stem = "texture";
        string name = stem + ".dds";
        for (int n = 2; unavailable(name); n++) name = stem + "_" + n + ".dds";
        return name;
    }

    static string LocalReference(Match line,string filename)
    {
        var kind = line.Groups["kind"];
        var file = line.Groups["file"];
        string token = kind.Value.Contains("MTL",StringComparison.OrdinalIgnoreCase) ? kind.Value : kind.Value + "_MTL";
        return line.Value[..(kind.Index-line.Index)] + token +
            line.Value[(kind.Index+kind.Length-line.Index)..(file.Index-line.Index)] + filename + line.Groups["tail"].Value;
    }

    static string ReplaceTexture(string body,int slot,string name)
    {
        bool replaced = false;
        string result = CatalogueMaterialTuning.TextureLine.Replace(body,line =>
        {
            if (Slot(line) != slot) return line.Value;
            replaced = true;
            return LocalReference(line,name);
        });
        if (replaced) return result;
        string newline = body.Contains("\r\n",StringComparison.Ordinal) ? "\r\n" : "\n";
        return body.TrimEnd('\r','\n') + newline + $"$TEXTURE_MTL {slot} {name}" + newline;
    }

    static byte[] ReadTexture(string path,long remaining = MaxPackageBytes, bool checkAspect = true)
    {
        if (!Path.GetExtension(path).Equals(".dds",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A game material must reference DDS textures.");
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > MaxTextureBytes)
            throw new InvalidDataException($"{Path.GetFileName(path)} must be between 1 byte and 64 MiB.");
        if (stream.Length > remaining) throw new InvalidDataException("The selected model and textures exceed 256 MiB.");
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        ModelTextureImport.ValidateDds(bytes,Path.GetFileName(path), checkAspect);
        return bytes;
    }

    internal ModelImportFiles Complete(CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if (!CanApply) throw new InvalidOperationException(FirstIssue);
        return Pack(ModelPath!, MaterialPath!, material, checkAspect: originalTextureMaterial == null,
            warnings: model!.Warnings, wasConverted: model.WasConverted, token);
    }

    ModelImportFiles Pack(string modelPath, string materialPath, string text, bool checkAspect,
        IReadOnlyList<string> warnings, bool wasConverted, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string modelName = Path.GetFileName(modelPath), materialName = Path.ChangeExtension(modelName, ".mtl");
        var files = new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase) { [modelName] = File.ReadAllBytes(modelPath) };
        var sources = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = files[modelName].Length;
        // Freeze both media-relative and material-relative maps. The catalogue editor can keep
        // this bundle open while the player edits other settings or changes eras.
        string packed = ReplaceTextureLines(text,line =>
        {
            token.ThrowIfCancellationRequested();
            string path = CatalogueMaterialTuning.TexturePath(line,materialPath,media);
            if (!sources.TryGetValue(path,out var name))
            {
                byte[] bytes = ReadTexture(path,MaxPackageBytes-totalBytes,checkAspect);
                name = TextureFilename(path,candidate => files.TryGetValue(candidate,out var stored) && !stored.AsSpan().SequenceEqual(bytes));
                if (files.TryAdd(name,bytes)) totalBytes += bytes.Length;
                sources.Add(path,name);
            }
            return LocalReference(line,name);
        });
        files.Add(materialName,new UTF8Encoding(false).GetBytes(packed));
        return ModelImportFiles.Stage(modelName,materialName,files,[],warnings,token,wasConverted:wasConverted);
    }

    public void Dispose()
    {
        disposed = true;
        model?.Dispose();
        model = null;
    }
}
