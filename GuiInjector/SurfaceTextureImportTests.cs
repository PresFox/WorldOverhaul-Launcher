using Avalonia.Controls;
using Avalonia.Threading;
using SkiaSharp;
using System.Buffers.Binary;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Exercises the same selection handler as the three texture picker buttons against a private catalogue.
internal static partial class SurfaceEditorUiTests
{
    static void VerifyTextureImports(Window owner, SurfaceLibrary library, string output)
    {
        string inputs = Directory.CreateDirectory(Path.Combine(output, "texture-import-inputs")).FullName;
        string diffuse = Image(inputs, "horizontal.png", 2048, 512, SKEncodedImageFormat.Png,
            new(255, 0, 0, 128), SKColors.Lime, SKColors.Blue, SKColors.Yellow);
        string specular = Image(inputs, "specular.jpeg", 128, 512, SKEncodedImageFormat.Jpeg,
            SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.Yellow);
        var tangent = new SKColor(204, 128, 229);
        string normal = Image(inputs, "horizontal-normal.png", 256, 64, SKEncodedImageFormat.Png,
            tangent, tangent, tangent, tangent);
        string narrow = Image(inputs, "narrow.png", 256, 2048, SKEncodedImageFormat.Png,
            SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.Yellow);
        string square = Image(inputs, "square.png", 64, 64, SKEncodedImageFormat.Png,
            SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.Yellow);
        string odd = Image(inputs, "non-power-of-two.JPG", 1200, 150, SKEncodedImageFormat.Jpeg,
            SKColors.Red, SKColors.Lime, SKColors.Blue, SKColors.Yellow);
        string corrupt = Path.Combine(inputs, "truncated.jpg");
        File.WriteAllBytes(corrupt, [0xff, 0xd8, 0xff]);
        var originals = Directory.GetFiles(inputs).ToDictionary(path => path, File.ReadAllBytes);
        var resized = SurfaceTextureImport.Prepare(odd, SurfaceTextureKind.Diffuse,
            Directory.CreateDirectory(Path.Combine(output, "texture-import-resized")).FullName);
        Check(resized.LowResolution, "The undersized non-power-of-two diffuse did not produce a quality warning.");
        var rotated = Dds(resized.Path, 128, 1024, diffuse: true);
        Pixel(rotated, .25, .25, SKColors.Blue);
        Pixel(rotated, .75, .75, SKColors.Lime);

        var draft = library.NewDraft();
        draft.Name = "Texture import round trip";
        var editor = Open(owner, library, draft);
        Select(editor, SurfaceTextureKind.Diffuse, diffuse, "Success");
        var painted = Dds(draft.DiffusePath, 512, 2048, diffuse: true);
        Pixel(painted, .25, .25, SKColors.Blue);
        Pixel(painted, .75, .25, new(255, 0, 0, 128));
        Pixel(painted, .25, .75, SKColors.Yellow);
        Pixel(painted, .75, .75, SKColors.Lime);

        // A ready-to-use DDS must be copied byte-for-byte, including authored mip levels.
        string authored = Path.Combine(inputs, "authored.dds");
        byte[] sourceDds = File.ReadAllBytes(draft.DiffusePath);
        sourceDds[^1] ^= 0x31;
        File.WriteAllBytes(authored, sourceDds);
        Select(editor, SurfaceTextureKind.Diffuse, authored, "Success");
        Check(draft.DiffusePath != authored && File.ReadAllBytes(draft.DiffusePath).SequenceEqual(sourceDds),
            "The ready-to-use DDS was re-encoded or retained as an external reference.");

        Select(editor, SurfaceTextureKind.Specular, specular, "Success");
        var shine = Dds(draft.SpecularPath, 128, 512, diffuse: false);
        Pixel(shine, .25, .25, SKColors.Red);
        Pixel(shine, .75, .75, SKColors.Yellow);
        Select(editor, SurfaceTextureKind.Normal, normal, "Success");
        var relief = Dds(draft.BumpPath, 64, 256, diffuse: false);
        Pixel(relief, .5, .5, new(127, 204, 229));
        string[] selected = [draft.DiffusePath, draft.SpecularPath, draft.BumpPath];
        byte[][] expected = selected.Select(File.ReadAllBytes).ToArray();

        foreach (var (kind, path, reason) in new[] {
            (SurfaceTextureKind.Specular, narrow, "aspect ratio"), (SurfaceTextureKind.Normal, narrow, "aspect ratio"),
            (SurfaceTextureKind.Diffuse, narrow, "aspect ratio"), (SurfaceTextureKind.Diffuse, square, "1:4 or 1:8"),
            (SurfaceTextureKind.Specular, corrupt, "JPEG") })
        {
            Select(editor, kind, path, "Error", reason);
            Check(selected.SequenceEqual(new[] { draft.DiffusePath, draft.SpecularPath, draft.BumpPath }) &&
                  selected.Select((file, i) => File.ReadAllBytes(file).SequenceEqual(expected[i])).All(match => match),
                "A failed selection changed an existing map.");
        }

        Click(Named<Button>(editor, "CatalogueNext"));
        var save = Named<Button>(editor, "SaveSurface");
        Check(save.IsEffectivelyEnabled, "Maps of the same aspect at different resolutions must allow saving.");
        Click(save);
        WaitFor(() => !editor.IsVisible, "saving imported textures did not close the editor");
        var entry = library.Load().Single(e => e.Name == draft.Name);
        var reopened = library.Edit(entry);
        string[] owned = [reopened.DiffusePath, reopened.SpecularPath, reopened.BumpPath];
        string material = File.ReadAllText(Path.Combine(entry.Folder, reopened.MaterialName));
        for (int i = 0; i < owned.Length; i++)
            Check(Path.GetDirectoryName(owned[i]) == entry.Folder && File.ReadAllBytes(owned[i]).SequenceEqual(expected[i]) &&
                material.Contains(Path.GetFileName(owned[i]), StringComparison.OrdinalIgnoreCase),
                "The saved material did not reopen with the imported map at slot " + i + ".");
        Check(selected.All(path => !File.Exists(path)), "Saving left draft textures on disk.");

        string catalogue = Path.Combine(Path.GetDirectoryName(entry.Folder)!, "surfaces.json");
        byte[] savedRegistry = File.ReadAllBytes(catalogue);
        var cancelled = library.NewDraft();
        cancelled.Name = "Texture import discard";
        string blankNormal = cancelled.BumpPath;
        editor = Open(owner, library, cancelled);
        Select(editor, SurfaceTextureKind.Specular, narrow, "Success");
        string firstOptional = cancelled.SpecularPath;
        Select(editor, SurfaceTextureKind.Normal, normal, "Error", "aspect ratio");
        Check(cancelled.SpecularPath == firstOptional && cancelled.BumpPath == blankNormal && cancelled.DiffusePath == "",
            "The optional maps accepted different aspects before a diffuse map was selected.");
        Select(editor, SurfaceTextureKind.Diffuse, narrow, "Warning", "512 × 2048");
        Dds(cancelled.DiffusePath, 256, 2048, diffuse: true);
        string staged = cancelled.DiffusePath;
        Select(editor, SurfaceTextureKind.Specular, specular, "Error", "aspect ratio");
        Select(editor, SurfaceTextureKind.Normal, normal, "Error", "aspect ratio");
        Check(cancelled.DiffusePath == staged && cancelled.SpecularPath == firstOptional && cancelled.BumpPath == blankNormal,
            "Rejecting 1:4 optional maps on a 1:8 surface lost its diffuse, specular or stock blank normal.");
        Click(Named<Button>(editor, "CatalogueNext"));
        Check(Named<Button>(editor, "SaveSurface").IsEffectivelyEnabled, "A diffuse quality warning blocked saving.");
        Click(Named<Button>(editor, "CancelSurface"));
        var confirm = editor.OwnedWindows.Single(w => w.Name == "SurfaceDiscardConfirm");
        Click(Named<Button>(confirm, "DiscardChanges"));
        WaitFor(() => !editor.IsVisible, "discarding an imported texture did not close the editor");
        Check(!File.Exists(staged) && !File.Exists(firstOptional) && File.ReadAllBytes(catalogue).SequenceEqual(savedRegistry),
            "Discard published a catalogue change or retained staged textures.");
        Check(originals.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)) &&
            File.ReadAllBytes(authored).SequenceEqual(sourceDds), "Import changed a selected source file.");
        Console.WriteLine("PASS surface texture imports: orientation, tangent normals, DDS mip chains, source preservation, independent map resolutions, warnings, rejected picks, save/reopen and discard.");
    }

    static SurfaceEditorDialog Open(Window owner, SurfaceLibrary library, SurfaceDraft draft)
    {
        var editor = new SurfaceEditorDialog(library, draft, headless: true,
            capturePreview: () => Task.FromResult(SurfaceLibraryTests.FramePng));
        _ = editor.ShowDialog<bool>(owner);
        Dispatcher.UIThread.RunJobs();
        return editor;
    }

    static void Select(SurfaceEditorDialog editor, SurfaceTextureKind kind, string file, string expectedSeverity, string? detail = null)
    {
        var pick = editor.ImportTextureAsync(kind, file);
        WaitFor(() => pick.IsCompleted, "texture import did not finish: " + Path.GetFileName(file));
        pick.GetAwaiter().GetResult();
        CatalogueNotificationTests.CheckMessage(editor, expectedSeverity, detail ?? Path.GetFileName(file));
    }

    static string Image(string folder, string file, int width, int height, SKEncodedImageFormat format,
        SKColor topLeft, SKColor topRight, SKColor bottomLeft, SKColor bottomRight)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        var corners = new[] { topLeft, topRight, bottomLeft, bottomRight };
        for (int i = 0; i < corners.Length; i++)
        {
            paint.Color = corners[i];
            canvas.DrawRect((i % 2) * (width / 2), (i / 2) * (height / 2), width / 2, height / 2, paint);
        }
        using var data = bitmap.Encode(format, 98);
        string path = Path.Combine(folder, file);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    static RgbaImage Dds(string path, int width, int height, bool diffuse)
    {
        byte[] data = File.ReadAllBytes(path);
        bool bc3 = data.AsSpan(84, 4).SequenceEqual("DXT5"u8);
        Check(bc3 || (!diffuse && data.AsSpan(84, 4).SequenceEqual("DXT1"u8)), "Unexpected DDS compression for " + path);
        int levels = 0, length = 128, w = width, h = height;
        while (true)
        {
            levels++;
            length += ((w + 3) / 4) * ((h + 3) / 4) * (bc3 ? 16 : 8);
            if (w == 1 && h == 1) break;
            w = Math.Max(1, w / 2);
            h = Math.Max(1, h / 2);
        }
        Check(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(28)) == levels && data.Length == length,
            "Incomplete DDS mip chain in " + path);
        var image = DdsImage.Decode(data, path);
        Check(image.Width == width && image.Height == height, $"Expected {width}×{height}, got {image.Width}×{image.Height}.");
        return image;
    }

    static void Pixel(RgbaImage image, double x, double y, SKColor expected)
    {
        var rgba = image.Pixel((int)(x * image.Width), (int)(y * image.Height));
        Check(Math.Abs(rgba[0] - expected.Red) <= 12 && Math.Abs(rgba[1] - expected.Green) <= 12 &&
              Math.Abs(rgba[2] - expected.Blue) <= 12 && Math.Abs(rgba[3] - expected.Alpha) <= 8,
            $"Expected {expected} at ({x}, {y}), got RGBA ({rgba[0]}, {rgba[1]}, {rgba[2]}, {rgba[3]}).");
    }

}
