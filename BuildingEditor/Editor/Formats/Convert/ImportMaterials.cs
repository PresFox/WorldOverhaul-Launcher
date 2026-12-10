using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using SharpGLTF.Schema2;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

public sealed record ImportedMaterials(string MtlText, IReadOnlyDictionary<string, byte[]> Textures)
{
    public IReadOnlyList<int> UnassignedDiffuseSlots { get; init; } = [];
}

/// <summary>Preparation-only material conversion. Produces local DDS bytes without writing files or using game media.</summary>
public static class ImportMaterials
{
    sealed class Input
    {
        public string Name = "Material";
        public Vector4 Color = Vector4.One;
        public Vector4 Specular = new(.04f, .04f, .04f, 1);
        public RgbaImage? Diffuse, SpecularMap, Normal, MetallicRoughness;
        public float Metallic, Roughness = 1, NormalScale = 1, NormalYSign = 1;
        public bool Pbr, Opaque, AuthoredDiffuseColour, RequestedDiffuseTexture;
    }

    public static ImportedMaterials FromObj(string path, IReadOnlyList<string> materialNames, string textureStem,
        List<string> warnings, Func<string, RgbaImage?>? decodeImage, Func<byte[], RgbaImage?>? decodeBytes = null, string? materialPath = null)
        => FromObj(path, materialNames, textureStem, warnings, decodeImage, decodeBytes, materialPath, null, CancellationToken.None);

    internal static ImportedMaterials FromObj(string path, IReadOnlyList<string> materialNames, string textureStem,
        List<string> warnings, Func<string, RgbaImage?>? decodeImage, Func<byte[], RgbaImage?>? decodeBytes,
        string? materialPath, IReadOnlyList<string>? outputNames, CancellationToken token)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var definitions = new Dictionary<string, Input>(StringComparer.Ordinal);
        var libraries = new List<string>();
        if (materialPath != null)
        {
            string selected = Path.GetFullPath(materialPath);
            if (!File.Exists(selected)) throw new FileNotFoundException("The selected Wavefront material file does not exist.", selected);
            libraries.Add(selected);
        }
        else
        {
            foreach (string raw in File.ReadLines(path))
            {
                var (key, rest) = Directive(raw);
                if (key != "mtllib") continue;
                // A single unquoted filename containing spaces is common; prefer it if it exists.
                string? whole = ModelConverter.FindTexture(rest.Trim('"'), folder);
                if (whole != null) libraries.Add(whole);
                else foreach (string libraryName in Tokens(rest))
                {
                    string? found = ModelConverter.FindTexture(libraryName, folder);
                    if (found != null) libraries.Add(found);
                    else warnings.Add($"Missing material library {libraryName}; affected materials use generated defaults.");
                }
            }
            if (libraries.Count == 0 && File.Exists(Path.ChangeExtension(path, ".mtl")))
            {
                libraries.Add(Path.ChangeExtension(path, ".mtl"));
                warnings.Add("OBJ has no resolved mtllib declaration; using the same-name MTL.");
            }
        }
        foreach (string library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Input? current = null;
            string baseFolder = Path.GetDirectoryName(library)!;
            foreach (string raw in File.ReadLines(library))
            {
                token.ThrowIfCancellationRequested();
                var (key, rest) = Directive(raw);
                if (key == "newmtl") { current = new Input { Name = rest }; definitions[rest] = current; continue; }
                if (current == null) continue;
                switch (key)
                {
                    case "kd": current.Color = Color(rest, current.Color.W); current.AuthoredDiffuseColour = true; break;
                    case "ks": current.Specular = Color(rest, 1); break;
                    case "d": current.Color.W = Number(rest); break;
                    case "tr": current.Color.W = 1 - Number(rest); break;
                    case "map_kd": current.RequestedDiffuseTexture = true; current.Diffuse = Map(rest); break;
                    case "map_ks": current.SpecularMap = Map(rest); break;
                    case "norm": case "map_kn":
                        current.Normal = Map(rest);
                        current.NormalYSign = -1;
                        if (current.Normal != null) warnings.Add($"{current.Name}: explicit normal map assumes standard +Y tangent normals; green is inverted to match the OBJ V-coordinate flip.");
                        break;
                    case "bump": case "map_bump": case "disp": warnings.Add($"{current.Name}: height/bump map is not an RGB tangent normal; omitted. Export an explicit norm map to preserve it."); break;
                    case "map_d": warnings.Add($"{current.Name}: separate opacity map is unsupported and omitted."); break;
                    case "ke": case "map_ke": case "pr": case "pm": case "map_pr": case "map_pm": warnings.Add($"{current.Name}: Wavefront {key} shading is unsupported and omitted."); break;
                }
                RgbaImage? Map(string reference)
                {
                    if (reference.StartsWith('-'))
                    {
                        warnings.Add($"{current.Name}: texture map options/transforms are unsupported; {reference} omitted.");
                        return null;
                    }
                    string? found = ModelConverter.FindTexture(reference.Trim('"'), baseFolder);
                    if (found == null) { warnings.Add($"{current.Name}: missing texture {reference}; generated fallback used."); return null; }
                    return Decode(File.ReadAllBytes(found), found, decodeImage, decodeBytes, warnings, outputNames != null);
                }
            }
        }
        if (outputNames != null && !definitions.Keys.Any(name => !string.IsNullOrWhiteSpace(name)))
            throw new InvalidDataException("This OBJ needs a Wavefront MTL containing newmtl definitions.");
        var inputs = new List<Input>();
        for (int i = 0; i < materialNames.Count; i++)
        {
            string name = materialNames[i];
            if (!definitions.TryGetValue(name, out var input))
            {
                input = new Input { Name = name };
                warnings.Add($"{name}: no Wavefront material definition; generated white material used.");
            }
            if (input.Color.W < 1 || HasAlpha(input.Diffuse)) warnings.Add($"{name}: alpha is retained in DDS, but native transparency/cutout behavior needs material configuration.");
            if (outputNames != null) input.Name = outputNames[i];
            inputs.Add(input);
        }
        return Build(inputs, textureStem, warnings, token, replacement:outputNames != null);
    }

    public static ImportedMaterials FromGltf(ModelRoot source, string sourcePath, IReadOnlyList<Material?> orderedMaterials,
        IReadOnlyList<string> materialNames, string textureStem, List<string> warnings,
        Func<string, RgbaImage?>? decodeImage, Func<byte[], RgbaImage?>? decodeBytes = null)
        => FromGltf(source, sourcePath, orderedMaterials, materialNames, textureStem, warnings, decodeImage, decodeBytes,
            CancellationToken.None, replacement:false);

    internal static ImportedMaterials FromGltf(ModelRoot source, string sourcePath, IReadOnlyList<Material?> orderedMaterials,
        IReadOnlyList<string> materialNames, string textureStem, List<string> warnings,
        Func<string, RgbaImage?>? decodeImage, Func<byte[], RgbaImage?>? decodeBytes, CancellationToken token, bool replacement)
    {
        if (orderedMaterials.Count != materialNames.Count) throw new InvalidDataException("glTF material order does not match geometry.");
        string folder = Path.GetDirectoryName(Path.GetFullPath(sourcePath))!;
        var inputs = new List<Input>();
        if (source.ExtensionsUsed.Any(e => e.StartsWith("KHR_materials_", StringComparison.Ordinal) || e == "KHR_texture_transform")) warnings.Add("glTF material extensions (including texture transforms and advanced PBR shading) are not reproduced; core material channels only are imported.");
        for (int i = 0; i < orderedMaterials.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var material = orderedMaterials[i];
            // A glTF base colour, including the specification's default white,
            // can be represented as a one-pixel DDS without a source image.
            var input = new Input { Name = materialNames[i], AuthoredDiffuseColour = true };
            if (material != null)
            {
                var color = material.FindChannel("BaseColor");
                var mr = material.FindChannel("MetallicRoughness");
                var normal = material.FindChannel("Normal");
                input.Color = color?.Color ?? Vector4.One;
                input.RequestedDiffuseTexture = color?.Texture != null;
                input.Diffuse = Channel(color);
                input.Normal = Channel(normal);
                input.NormalScale = normal.HasValue ? (float)normal.Value.Parameters[0].Value : 1;
                input.Pbr = mr.HasValue;
                input.Metallic = mr.HasValue ? (float)mr.Value.Parameters[0].Value : 0;
                input.Roughness = mr.HasValue ? (float)mr.Value.Parameters[1].Value : 1;
                input.MetallicRoughness = Channel(mr);
                input.Opaque = material.Alpha == AlphaMode.OPAQUE;
                if (!input.Opaque) warnings.Add($"{input.Name}: {material.Alpha} alpha retained in DDS; native blend/cutout setup and cutoff are not reproduced.");
                if (material.DoubleSided) warnings.Add($"{input.Name}: double-sided rendering is not reproduced by the game MTL.");
                if (material.Unlit) warnings.Add($"{input.Name}: unlit shading becomes a lit native material.");
                foreach (var extra in material.Channels)
                    if (extra.Key is not ("BaseColor" or "MetallicRoughness" or "Normal") && (extra.Texture != null || extra.Parameters.Any(parameter => !parameter.IsDefault)))
                        warnings.Add($"{input.Name}: {extra.Key} channel is not reproduced.");
                if (input.Pbr) warnings.Add($"{input.Name}: metallic/roughness is approximated as native RGB specular; PBR appearance and roughness response cannot be matched exactly.");
            }
            inputs.Add(input);

            RgbaImage? Channel(MaterialChannel? channel)
            {
                if (!channel.HasValue || channel.Value.Texture?.PrimaryImage is not { } image) return null;
                if (channel.Value.TextureCoordinate != 0)
                {
                    warnings.Add($"{input.Name}: TEXCOORD_{channel.Value.TextureCoordinate} is unsupported; channel texture omitted.");
                    return null;
                }
                warnings.Add($"{input.Name}: texture sampler and UV transform settings are not reproduced; native UV0 sampling is used.");
                var memory = image.Content;
                string? sourceFile = string.IsNullOrEmpty(memory.SourcePath) ? null : ModelConverter.FindTexture(memory.SourcePath, folder);
                return Decode(memory.Content.ToArray(), sourceFile, decodeImage, decodeBytes, warnings, replacement);
            }
        }
        return Build(inputs, textureStem, warnings, token, replacement);
    }

    static ImportedMaterials Build(IReadOnlyList<Input> inputs, string stem, List<string> warnings, CancellationToken token, bool replacement)
    {
        if (inputs.Count == 0) inputs = new[] { new Input() };
        // Never let source names become filenames or directives.
        stem = Regex.Replace(stem, "[^A-Za-z0-9_-]", "_");
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var materials = new List<MtlWriter.Material>();
        var missingDiffuse = new List<int>();
        for (int i = 0; i < inputs.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var input = inputs[i];
            if (input.Diffuse == null && (input.RequestedDiffuseTexture || !input.AuthoredDiffuseColour)) missingDiffuse.Add(i);
            RgbaImage diffuse = Multiply(input.Diffuse ?? Solid(255, 255, 255), input.Color, true, input.Opaque);
            RgbaImage specular = input.Pbr ? Specular(input, diffuse) : Multiply(input.SpecularMap ?? Solid(255, 255, 255), input.Specular, false, true);
            RgbaImage normal = input.Normal ?? Solid(128, 128, 255);
            if (input.Normal != null) normal = ScaleNormal(normal, input.NormalScale, input.NormalYSign);
            string prefix = $"{stem}_{i:D3}";
            Add(prefix + "_d.dds", diffuse, true, false);
            Add(prefix + "_s.dds", specular, false, false);
            Add(prefix + "_n.dds", normal, false, true);
            materials.Add(new MtlWriter.Material(input.Name.Replace('\r', '_').Replace('\n', '_'), prefix + "_d.dds", prefix + "_s.dds", prefix + "_n.dds"));
        }
        return new ImportedMaterials(MtlWriter.Write(materials), files) { UnassignedDiffuseSlots = missingDiffuse };

        void Add(string name, RgbaImage image, bool srgb, bool normal)
        {
            token.ThrowIfCancellationRequested();
            int w = Power(image.Width), h = Power(image.Height);
            if (replacement)
            {
                // Above the DDS size ceiling, scaling each axis independently
                // can distort an otherwise valid material.
                if (image.Width >= image.Height) h = w / (image.Width / image.Height);
                else w = h / (image.Height / image.Width);
            }
            if (w != image.Width || h != image.Height) warnings.Add($"{name}: resized {image.Width}x{image.Height} to {w}x{h} for DDS.");
            image = Filter(image, w, h, srgb, normal);
            files.Add(name, DdsWriter.Encode(image, level => Filter(level, Math.Max(1, level.Width / 2), Math.Max(1, level.Height / 2), srgb, normal)));
        }
    }

    static RgbaImage? Decode(byte[] bytes, string? path, Func<string, RgbaImage?>? fileDecoder, Func<byte[], RgbaImage?>? byteDecoder,
        List<string> warnings, bool replacement)
    {
        RgbaImage? result = null;
        try
        {
            result = bytes.AsSpan().StartsWith("DDS "u8) ? DdsImage.Decode(bytes, path ?? "embedded DDS")
                : byteDecoder?.Invoke(bytes) ?? (path == null ? null : fileDecoder?.Invoke(path));
        }
        catch (InvalidDataException ex) when (replacement)
        {
            throw new InvalidDataException($"Invalid model texture {path ?? "embedded image"}. {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException)) { warnings.Add($"Texture {path ?? "embedded image"}: {ex.Message}"); }
        if (result != null)
        {
            if (replacement) ModelTextureAspect.Validate(result.Width,result.Height);
            return result;
        }
        warnings.Add($"Texture {path ?? "embedded image"} could not be decoded; generated fallback used.");
        return null;
    }

    static RgbaImage Specular(Input input, RgbaImage diffuse)
    {
        var source = input.MetallicRoughness;
        int w = source?.Width ?? diffuse.Width, h = source?.Height ?? diffuse.Height;
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float metal = input.Metallic, rough = input.Roughness;
            if (source != null) { var p = source.Pixel(x, y); metal *= p[2] / 255f; rough *= p[1] / 255f; }
            var color = diffuse.Pixel(x * diffuse.Width / w, y * diffuse.Height / h);
            int at = (y * w + x) * 4;
            for (int c = 0; c < 3; c++) bytes[at + c] = Byte(((1 - metal) * .04f + metal * Linear(color[c] / 255f)) * (1 - .85f * rough));
            bytes[at + 3] = 255;
        }
        return new RgbaImage(w, h, bytes);
    }

    static RgbaImage Multiply(RgbaImage image, Vector4 factor, bool srgb, bool opaque)
    {
        var bytes = (byte[])image.Rgba.Clone();
        for (int i = 0; i < bytes.Length; i += 4)
        {
            for (int c = 0; c < 3; c++) { float v = bytes[i + c] / 255f; float f = c == 0 ? factor.X : c == 1 ? factor.Y : factor.Z; bytes[i + c] = Byte(srgb ? Srgb(Linear(v) * f) : v * f); }
            bytes[i + 3] = opaque ? (byte)255 : Byte(bytes[i + 3] / 255f * factor.W);
        }
        return new RgbaImage(image.Width, image.Height, bytes);
    }

    /// <summary>Scale a native RGB tangent-space normal map, preserving its alpha and normalizing each mip.</summary>
    public static byte[] EncodeNormalStrength(RgbaImage image, float strength)
    {
        if (!float.IsFinite(strength) || strength < 0 || strength > 2)
            throw new ArgumentOutOfRangeException(nameof(strength));
        var scaled = ScaleNormal(image, strength, 1, preserveAlpha: true);
        return DdsWriter.Encode(scaled, mip => Filter(mip, Math.Max(1, mip.Width / 2),
            Math.Max(1, mip.Height / 2), srgb: false, normal: true, preserveNormalAlpha: true));
    }

    static RgbaImage ScaleNormal(RgbaImage image, float scale, float ySign, bool preserveAlpha = false)
    {
        var bytes = (byte[])image.Rgba.Clone();
        for (int i = 0; i < bytes.Length; i += 4)
        {
            WriteNormal(bytes, i, new Vector3((bytes[i] / 255f * 2 - 1) * scale, (bytes[i + 1] / 255f * 2 - 1) * scale * ySign, bytes[i + 2] / 255f * 2 - 1));
            if (preserveAlpha) bytes[i + 3] = image.Rgba[i + 3];
        }
        return new RgbaImage(image.Width, image.Height, bytes);
    }

    // Diffuse filtering is linear-light and alpha weighted; normal filtering averages vectors then renormalizes.
    public static RgbaImage Filter(RgbaImage image, int width, int height, bool srgb, bool normal, bool preserveNormalAlpha = false)
    {
        if (width == image.Width && height == image.Height && !normal) return image;
        var bytes = new byte[width * height * 4];
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            Vector3 sum = Vector3.Zero; float alpha = 0, weight = 0; int count = 0;
            int x0 = x * image.Width / width, x1 = Math.Max(x0 + 1, (x + 1) * image.Width / width);
            int y0 = y * image.Height / height, y1 = Math.Max(y0 + 1, (y + 1) * image.Height / height);
            for (int sy = y0; sy < y1; sy++) for (int sx = x0; sx < x1; sx++)
            {
                var p = image.Pixel(sx, sy); float a = p[3] / 255f;
                var v = new Vector3(p[0], p[1], p[2]) / 255;
                if (normal) v = v * 2 - Vector3.One;
                else if (srgb) v = new Vector3(Linear(v.X), Linear(v.Y), Linear(v.Z)) * a;
                sum += v; weight += srgb ? a : 1; alpha += a; count++;
            }
            int at = (y * width + x) * 4;
            if (normal)
            {
                WriteNormal(bytes, at, sum);
                if (preserveNormalAlpha) bytes[at + 3] = Byte(alpha / count);
            }
            else
            {
                sum /= Math.Max(weight, 1e-8f);
                bytes[at] = Byte(srgb ? Srgb(sum.X) : sum.X); bytes[at + 1] = Byte(srgb ? Srgb(sum.Y) : sum.Y); bytes[at + 2] = Byte(srgb ? Srgb(sum.Z) : sum.Z);
                bytes[at + 3] = Byte(alpha / count);
            }
        }
        return new RgbaImage(width, height, bytes);
    }

    static void WriteNormal(byte[] bytes, int at, Vector3 n)
    {
        n = n.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(n);
        bytes[at] = Byte(n.X * .5f + .5f); bytes[at + 1] = Byte(n.Y * .5f + .5f); bytes[at + 2] = Byte(n.Z * .5f + .5f); bytes[at + 3] = 255;
    }
    static RgbaImage Solid(byte r, byte g, byte b) => new(1, 1, new byte[] { r, g, b, 255 });
    internal static int Power(int value) { int p = 1; while (p < 4096 && p <= value / 2) p *= 2; return p; }
    static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255);
    static float Linear(float v) => v <= .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f);
    static float Srgb(float v) => v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f;
    static bool HasAlpha(RgbaImage? image) => image != null && Enumerable.Range(0, image.Width * image.Height).Any(i => image.Rgba[i * 4 + 3] < 255);
    static float Number(string text)
    {
        float value = float.Parse(text, CultureInfo.InvariantCulture);
        if (!float.IsFinite(value)) throw new InvalidDataException("Material values must be finite.");
        return value;
    }
    static Vector4 Color(string text, float alpha) { var p = Tokens(text); return new Vector4(Number(p[0]), Number(p[1]), Number(p[2]), alpha); }
    static string[] Tokens(string text) => Regex.Matches(text, "\"[^\"]*\"|\\S+").Select(m => m.Value.Trim('"')).ToArray();
    static (string Key, string Value) Directive(string raw)
    {
        string line = raw.Split('#')[0].Trim();
        var p = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        return p.Length == 0 ? ("", "") : (p[0].ToLowerInvariant(), p.Length > 1 ? p[1] : "");
    }
}

