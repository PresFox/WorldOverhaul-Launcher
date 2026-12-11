using System.Runtime.InteropServices;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.Injector;

internal static class ElectricityLineIcon
{
    internal static async Task<byte[]> GenerateAsync(string runtime, string reference, string era, string? variant,
        double capacity, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var appearance = new ElectricityLineAppearance(runtime, reference, era, variant);
        var specimen = appearance.Underground
            ? ElectricityLinePreviewScene.BuildUnderground(appearance, length: 8, includeEndPortal: false)
            : new NativeAssetScene([appearance.Model("pylon")]);
        using var subject = await CaptureSideAsync(runtime, specimen, token);
        token.ThrowIfCancellationRequested();
        return DefinitionIcon.Electricity(subject, capacity, runtime);
    }

    static async Task<SKBitmap> CaptureSideAsync(string runtime, NativeAssetScene specimen, CancellationToken token)
    {
        string game = Directory.GetParent(runtime)!.FullName;
        string media = Path.Combine(game, "media_soviet");
        using var files = new NativeAssetPreviewFiles(media);
        var staged = files.Stage(specimen);
        token.ThrowIfCancellationRequested();
        await using var client = await NativeViewerClient.StartAsync(new(
            Path.Combine(AppContext.BaseDirectory, "WorldOverhaul.NativeViewer.exe"), game,
            CameraMode: NativeViewerCameraMode.Off, Width: 512, Height: 512,
            Hidden: true, ContentRoot: runtime), token);
        var result = await client.ReplaceAssetSceneAsync(staged.Models, staged.Surfaces, [], staged.Lights, token: token);
        long revision = result.GetProperty("roadSceneRevision").GetInt64();
        const int size = 1024;
        byte[] pixels = await client.CaptureModelSideAsync(revision, size, token);
        token.ThrowIfCancellationRequested();
        if (pixels.Length != size * size * 4)
            throw new IOException("The viewer returned a side view with the wrong dimensions.");
        var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        return bitmap;
    }
}
