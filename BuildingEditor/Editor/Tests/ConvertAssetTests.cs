using System.Buffers.Binary;
using System.Text;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>The DDS encoder, the MTL writer, the renderconfig rewrite and the end-to-end conversion.</summary>
internal static class ConvertAssetTests
{
    public static void Dds()
    {
        // A solid-colour block encodes to the two matching endpoints.
        var red = Solid(4, 4, 255, 0, 0, 255);
        var redDds = DdsWriter.EncodeDxt1(red, mipChain: false);
        Check.Equal(128 + 8, redDds.Length, "a single 4x4 DXT1 block");
        Check.Equal(0xF800, BinaryPrimitives.ReadUInt16LittleEndian(redDds.AsSpan(128, 2)), "endpoint 0 is red");
        Check.Equal(0xF800, BinaryPrimitives.ReadUInt16LittleEndian(redDds.AsSpan(130, 2)), "endpoint 1 is red");
        var redBack = DdsImage.Decode(redDds, "red.dds");
        Check.Equal(255, redBack.Pixel(0, 0)[0], "red decodes back red");
        Check.Equal(0, redBack.Pixel(0, 0)[2], "red has no blue");

        // Blocks whose principal-axis high end packs below the low end take the endpoint-swap path:
        // (200,255,0) packs as 0xCFE0, (210,0,0) as 0xD000, so the encoder must swap and index
        // against the swapped palette (the review found the indices inverted here, MAE 67/255).
        var swap = Checker(16, 16, (200, 255, 0), (210, 0, 0));
        var swapBack = DdsImage.Decode(DdsWriter.EncodeDxt1(swap, mipChain: false), "swap.dds");
        double swapMae = Mae(swap, swapBack);
        Check.Require(swapMae < 8.0, $"DXT1 endpoint-swap blocks mean absolute error {swapMae:F2} is above 8/255");
        Check.Require(swapBack.Pixel(0, 0)[1] > 200 && swapBack.Pixel(1, 0)[1] < 50, "the swapped block keeps green where the source is green");

        // DXT5 alpha round-trips within the encoder's quantisation: a constant colour and a smooth
        // alpha ramp isolate the alpha channel, so the combined MAE measures the alpha error only.
        var alpha = AlphaGradient(8, 8);
        var dxt5 = DdsWriter.EncodeDxt5(alpha, mipChain: false);
        var alphaBack = DdsImage.Decode(dxt5, "alpha.dds");
        double alphaMae = Mae(alpha, alphaBack);
        Check.Require(alphaMae < 8.0, $"DXT5 alpha mean absolute error {alphaMae:F2} is above 8/255");
        Check.Equal(0, alphaBack.Pixel(0, 0)[3], "DXT5 keeps a transparent corner transparent");
        Check.Equal(255, alphaBack.Pixel(7, 7)[3], "DXT5 keeps an opaque corner opaque");

        // The fixture texture: the 128-byte header equals the Python header byte for byte, and the
        // DXT1 round trip stays within the encoder's quantisation.
        string fixture = Fixtures.BuildingFile("two_floor_test_asphalt.dds");
        var fixtureBytes = File.ReadAllBytes(fixture);
        var python = DdsImage.Decode(fixtureBytes, fixture);
        Check.Equal(1024, python.Width, "fixture width");
        var reencoded = DdsWriter.EncodeDxt1(python);
        Check.Require(reencoded.AsSpan(0, 128).SequenceEqual(fixtureBytes.AsSpan(0, 128)), "the 128-byte header equals the Python header");
        Check.Equal(11u, BinaryPrimitives.ReadUInt32LittleEndian(reencoded.AsSpan(28, 4)), "mip count 11");
        Check.Equal(524288u, BinaryPrimitives.ReadUInt32LittleEndian(reencoded.AsSpan(20, 4)), "linear size 524288");
        Check.Equal(fixtureBytes.Length, reencoded.Length, "the re-encoded file matches the fixture's size (8-byte 2x2 and 1x1 levels)");
        double mae = Mae(python, DdsImage.Decode(reencoded, "reencoded.dds"));
        Check.Require(mae < 8.0, $"DXT1 mean absolute error {mae:F2} is above 8/255");
        Console.WriteLine($"NOTE convert.dds: DXT1 round-trip MAE {mae:F2}/255 (limit 8), DXT5 alpha MAE {alphaMae:F2}/255");
    }

    public static void Mtl()
    {
        string fixture = Fixtures.BuildingFile("two_floor_test.mtl");
        var expected = File.ReadAllBytes(fixture);
        var written = Encoding.UTF8.GetBytes(MtlWriter.Write(new[] { ("two_floor_test", "workshop_wip/9000000042/two_floor_test/two_floor_test_asphalt.dds") }));
        Check.Require(written.AsSpan().SequenceEqual(expected), "one material equals the fixture's two_floor_test.mtl bytes");

        var two = MtlWriter.Write(new[] { ("a", "textures/a.dds"), ("b", "textures/b.dds") });
        Check.Equal(2, CountOccurrences(two, "$SUBMATERIAL"), "two materials -> two blocks");
        Check.Equal(2, CountOccurrences(two, "$END"), "two END directives");
        Check.Require(two.Contains("$TEXTURE 0 textures/a.dds\r\n"), "the first diffuse path");
        Check.Require(two.Contains("$TEXTURE 0 textures/b.dds\r\n"), "the second diffuse path");

        // A building folder outside media_soviet (a subscribed workshop item) references its
        // texture beside the MTL; one inside it keeps the media-relative path.
        var beside = MtlWriter.Write(new[] { ("c", "c.dds", true) });
        Check.Require(beside.Contains("$TEXTURE_MTL 0 c.dds\r\n") && !beside.Contains("$TEXTURE 0 "), "BesideMtl writes $TEXTURE_MTL");
        string media = Fixtures.MediaRoot;
        var inside = ModelConverter.TextureReference(Path.Combine(media, "workshop_wip", "x", "x_t.dds"), media);
        Check.Require(inside == ("workshop_wip/x/x_t.dds", false), $"inside media_soviet -> media-relative $TEXTURE, got {inside}");
        var outside = ModelConverter.TextureReference(Path.Combine(Path.GetTempPath(), "x", "x_t.dds"), media);
        Check.Require(outside == ("x_t.dds", true), $"outside media_soviet -> $TEXTURE_MTL by file name, got {outside}");

        // map_Kd as exporters write it: relative, absolute (Blender's default), or a dead path whose
        // file name exists beside the OBJ; a texture that exists nowhere resolves to null.
        string objFolder = Path.Combine(Path.GetTempPath(), "be-mtl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(objFolder, "tex"));
        try
        {
            string texture = Path.Combine(objFolder, "tex", "wall.png");
            File.WriteAllBytes(texture, new byte[] { 1 });
            Check.Equal(texture, ModelConverter.FindTexture("tex/wall.png", objFolder), "a relative map_Kd resolves against the OBJ folder");
            Check.Equal(texture, ModelConverter.FindTexture(texture, objFolder), "an absolute map_Kd is read as is");
            File.WriteAllBytes(Path.Combine(objFolder, "wall.png"), new byte[] { 1 });
            Check.Equal(Path.Combine(objFolder, "wall.png"), ModelConverter.FindTexture(@"D:\nowhere\old\wall.png", objFolder), "a dead absolute path falls back to the file name beside the OBJ");
            Check.Require(ModelConverter.FindTexture("missing.png", objFolder) == null, "a texture that exists nowhere resolves to null");
        }
        finally
        {
            try { Directory.Delete(objFolder, true); } catch (IOException) { }
        }
    }

    public static void RenderConfig()
    {
        var created = ModelConverter.RenderConfigTemplate("two_floor_test_src");
        Check.Require(created.StartsWith("$TYPE_WORKSHOP\r\nMODEL two_floor_test_src.nmf\r\nMATERIAL two_floor_test_src.nmf.mtl\r\n", StringComparison.Ordinal), "the template names the stem and the game material file");
        Check.Require(created.EndsWith("END\r\n", StringComparison.Ordinal), "the template ends with END");

        var after = ModelConverter.RewriteRenderConfig("$TYPE_WORKSHOP\r\nMODEL old.nmf\r\nMATERIAL old.mtl\r\nLIFE 3800.0\r\nCUSTOM keep me\r\n", "new.nmf", "new.mtl");
        Check.Require(after.Contains("MODEL new.nmf\r\n"), "MODEL rewritten");
        Check.Require(after.Contains("MATERIAL new.mtl\r\n"), "MATERIAL rewritten");
        Check.Require(after.Contains("LIFE 3800.0\r\n"), "LIFE kept");
        Check.Require(after.Contains("CUSTOM keep me\r\n"), "the custom line is kept");
        Check.Require(!after.Contains("old.nmf") && !after.Contains("old.mtl"), "the old names are gone");

        var inserted = ModelConverter.RewriteRenderConfig("$TYPE_WORKSHOP\r\nLIFE 1\r\n", "m.nmf", "m.mtl");
        Check.Require(inserted.StartsWith("$TYPE_WORKSHOP\r\nMODEL m.nmf\r\nMATERIAL m.mtl\r\nLIFE 1\r\n", StringComparison.Ordinal), "MODEL/MATERIAL are inserted after the first line");
    }

    public static void Flow()
    {
        string source = Fixtures.Directory(Fixtures.Building);
        string temp = Path.Combine(Path.GetTempPath(), "be-flow-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(source, temp);
        try
        {
            foreach (var name in new[] { "two_floor_test.nmf", "two_floor_test.mtl", "two_floor_test_asphalt.dds" })
            {
                string p = Path.Combine(temp, name);
                if (File.Exists(p)) File.Delete(p);
            }
            string srcObj = Path.Combine(Fixtures.GameRoot, "WorldOverhaul", "assets", "two_floor_test", "two_floor_test_src.obj");
            string objPath = Path.Combine(temp, "two_floor_test_src.obj");
            File.Copy(Fixtures.File(srcObj), objPath);
            File.WriteAllText(Path.Combine(temp, "two_floor_test_src.mtl"), "newmtl two_floor_test\nmap_Kd imagegui.png\n");

            RgbaImage? Decode(string path)
            {
                var rgba = new byte[128 * 128 * RgbaImage.BytesPerPixel];
                for (int i = 0; i < 128 * 128; i++) { rgba[i * 4] = 128; rgba[i * 4 + 1] = 128; rgba[i * 4 + 2] = 128; rgba[i * 4 + 3] = 255; }
                return new RgbaImage(128, 128, rgba);
            }

            var result = ModelConverter.ConvertObj(objPath, temp, Fixtures.MediaRoot, decodeImage: Decode);
            Check.Require(File.Exists(result.NmfPath), "the NMF was written");
            Check.Require(File.Exists(result.MtlPath), "the MTL was written");
            Check.Equal("two_floor_test_src.nmf.mtl", Path.GetFileName(result.MtlPath), "the game material is <stem>.nmf.mtl");
            Check.Require(File.ReadAllText(Path.Combine(temp, "two_floor_test_src.mtl")).StartsWith("newmtl ", StringComparison.Ordinal), "the Wavefront MTL beside the OBJ is left alone");
            Check.Equal(1, result.TexturePaths.Count, "one texture was written");
            Check.Require(result.TexturePaths[0].EndsWith("two_floor_test_src_imagegui.dds", StringComparison.Ordinal), "the texture name");

            var renderconfig = RenderConfigParser.Parse(File.ReadAllText(Path.Combine(temp, "renderconfig.ini")));
            Check.Equal("two_floor_test_src.nmf", renderconfig.Model, "renderconfig MODEL");
            Check.Equal("two_floor_test_src.nmf.mtl", renderconfig.Material, "renderconfig MATERIAL");

            // A second conversion (no re-export) reuses the DDS already in the folder instead of
            // copying it under a longer name, so repeated imports stay idempotent.
            var again = ModelConverter.ConvertObj(objPath, temp, Fixtures.MediaRoot, decodeImage: Decode);
            Check.Equal(1, again.TexturePaths.Count, "the second conversion still names one texture");
            Check.Require(!Directory.GetFiles(temp, "*.dds").Any(f => Path.GetFileName(f).StartsWith("two_floor_test_src_two_floor_test_src", StringComparison.Ordinal)), "no doubled texture name after a second conversion");

            var loaded = BuildingStore.Load(temp, Fixtures.GameRoot);
            string[] names = ["ground_slab", "upper_slab", "ramp_deck", "structure"];
            Check.Equal(names.Length, loaded.Model.Meshes.Count, "four meshes");
            for (int i = 0; i < names.Length; i++) Check.Equal(names[i], loaded.Model.Meshes[i].Name, $"mesh {i} name");
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }   // Deletion is blocked; Fable moves it out.
        }
    }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source)) CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }

    static int CountOccurrences(string text, string needle)
    {
        int count = 0, at = 0;
        while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0) { count++; at += needle.Length; }
        return count;
    }

    static RgbaImage Solid(int w, int h, byte r, byte g, byte b, byte a)
    {
        var rgba = new byte[w * h * RgbaImage.BytesPerPixel];
        for (int i = 0; i < w * h; i++) { rgba[i * 4] = r; rgba[i * 4 + 1] = g; rgba[i * 4 + 2] = b; rgba[i * 4 + 3] = a; }
        return new RgbaImage(w, h, rgba);
    }

    /// <summary>A per-pixel checkerboard of two opaque colours.</summary>
    static RgbaImage Checker(int w, int h, (byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        var rgba = new byte[w * h * RgbaImage.BytesPerPixel];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var c = (x + y) % 2 == 0 ? a : b;
                int at = (y * w + x) * RgbaImage.BytesPerPixel;
                rgba[at] = c.R; rgba[at + 1] = c.G; rgba[at + 2] = c.B; rgba[at + 3] = 255;
            }
        return new RgbaImage(w, h, rgba);
    }

    static RgbaImage AlphaGradient(int w, int h)
    {
        var rgba = new byte[w * h * RgbaImage.BytesPerPixel];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int at = (y * w + x) * RgbaImage.BytesPerPixel;
                rgba[at] = 128;
                rgba[at + 1] = 128;
                rgba[at + 2] = 128;
                rgba[at + 3] = (byte)((x + y * w) * 255 / (w * h - 1));
            }
        return new RgbaImage(w, h, rgba);
    }

    /// <summary>Mean absolute error in 8-bit units over all four channels.</summary>
    static double Mae(RgbaImage a, RgbaImage b)
    {
        long sum = 0;
        int count = Math.Min(a.Rgba.Length, b.Rgba.Length);
        for (int i = 0; i < count; i++) sum += Math.Abs(a.Rgba[i] - b.Rgba[i]);
        return count == 0 ? 0 : (double)sum / count;
    }
}
