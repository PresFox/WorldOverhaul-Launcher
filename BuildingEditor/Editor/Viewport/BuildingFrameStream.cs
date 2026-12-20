using System.IO.MemoryMappedFiles;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Receives a native C3D render target at one pixel size. The viewport owns this
/// object and serializes configuration, capture and resize on the UI thread.</summary>
internal sealed class BuildingFrameStream : IDisposable
{
    const int HeaderBytes = 64;
    readonly string name = @"Local\WO-Building-" + Guid.NewGuid().ToString("N");
    readonly MemoryMappedFile mapping;
    readonly MemoryMappedViewAccessor view;
    readonly int stride;
    byte[]? pendingPixels;
    WriteableBitmap? spare;
    bool disposed;

    public int Width { get; }
    public int Height { get; }
    public WriteableBitmap? Bitmap { get; private set; }
    public TimeSpan? NextBlink { get; private set; }

    public BuildingFrameStream(int width, int height)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The C3D building viewport requires Windows.");
        if (width is < 16 or > 8192) throw new ArgumentOutOfRangeException(nameof(width));
        if (height is < 16 or > 8192) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        stride = checked(width * 4);
        long capacity = HeaderBytes + (long)stride * height;
        mapping = MemoryMappedFile.CreateNew(name, capacity, MemoryMappedFileAccess.ReadWrite);
        try { view = mapping.CreateViewAccessor(0, capacity, MemoryMappedFileAccess.Read); }
        catch { mapping.Dispose(); throw; }
    }

    public Task ConfigureAsync(NativeViewerClient client, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return client.SendAsync("setFrameStream", new { name, width = Width, height = Height }, token);
    }

    public async Task<bool> CaptureAsync(NativeViewerClient client, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var reply = await client.SendAsync("captureEditorFrame", cancellationToken: token);
        if (disposed) return false;
        token.ThrowIfCancellationRequested();
        ReadPublishedPixels(reply);
        NextBlink = reply.TryGetProperty("nextBlinkSeconds", out var delay)
            ? TimeSpan.FromSeconds(Math.Max(0.001, delay.GetDouble())) : null;
        return true;
    }

    // Keep the frame still being composited untouched until the matching
    // projection and all of its overlays can be published together.
    internal void PresentFrame()
    {
        var next = spare ?? NewBitmap();
        using (var destination = next.Lock()) CopyToBitmap(pendingPixels!, destination);
        spare = Bitmap;
        Bitmap = next;
    }

    internal async Task<byte[]> CapturePreviewImageAsync(NativeViewerClient client, string command, long sceneRevision, CancellationToken token)
    {
        var reply = await client.SendAsync(command, new { name, size = Width, sceneRevision }, token);
        token.ThrowIfCancellationRequested();
        ReadFrame(reply);
        using var png = new MemoryStream();
        Bitmap!.Save(png);
        return png.ToArray();
    }

    void ReadFrame(System.Text.Json.JsonElement reply)
    {
        ReadPublishedPixels(reply);
        Bitmap ??= NewBitmap();
        using var destination = Bitmap.Lock();
        CopyToBitmap(pendingPixels!, destination);
    }

    internal async Task<byte[]> CaptureLightTopAsync(NativeViewerClient client, long sceneRevision,
        float centerX, float centerZ, float worldWidth, CancellationToken token)
    {
        var reply = await client.SendAsync("captureLightTop", new { name, sceneRevision, size = Width, centerX, centerZ, worldWidth }, token);
        token.ThrowIfCancellationRequested();
        ReadPublishedPixels(reply);
        // The native plate supplies straight BGRA, including real transparency.
        // A normal viewport bitmap declares its unused fourth byte opaque.
        return pendingPixels!;
    }

    internal async Task<byte[]> CaptureModelSideAsync(NativeViewerClient client, long sceneRevision, CancellationToken token)
    {
        var reply = await client.SendAsync("captureModelSide", new { name, sceneRevision, size = Width }, token);
        token.ThrowIfCancellationRequested();
        ReadPublishedPixels(reply);
        return pendingPixels!; // Straight BGRA, top-to-bottom, with transparent background.
    }

    void ReadPublishedPixels(System.Text.Json.JsonElement reply)
    {
        long sequence = reply.GetProperty("frameSequence").GetInt64();
        long request = reply.GetProperty("id").GetInt64();
        if (!ReadPixels(sequence, request))
            throw new IOException("The game renderer returned an incomplete or superseded building frame.");
    }

    unsafe bool ReadPixels(long sequence, long request)
    {
        // The native writer publishes odd/copy/even with interlocked operations. Only
        // publish the private pixel copy after checking the same even sequence at both ends.
        if (sequence <= 0 || (sequence & 1) != 0) return false;
        byte* address = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref address);
        try
        {
            byte* header = address + view.PointerOffset;
            if (Volatile.Read(ref *(long*)header) != sequence) return false;
            if (*(int*)(header + 8) != Width || *(int*)(header + 12) != Height ||
                *(int*)(header + 16) != stride || *(long*)(header + 24) != request) return false;
            pendingPixels ??= GC.AllocateUninitializedArray<byte>(checked(stride * Height));
            new ReadOnlySpan<byte>(header + HeaderBytes, pendingPixels.Length).CopyTo(pendingPixels);
            Thread.MemoryBarrier();
            return Volatile.Read(ref *(long*)header) == sequence;
        }
        finally { view.SafeMemoryMappedViewHandle.ReleasePointer(); }
    }

    unsafe void CopyToBitmap(byte[] pixels, ILockedFramebuffer destination)
    {
        if (destination.RowBytes == stride)
        {
            pixels.AsSpan().CopyTo(new Span<byte>((void*)destination.Address, pixels.Length));
            return;
        }
        for (int y = 0; y < Height; y++)
            pixels.AsSpan(y * stride, stride).CopyTo(new Span<byte>(
                (byte*)destination.Address + y * destination.RowBytes, stride));
    }

    WriteableBitmap NewBitmap() => new(new PixelSize(Width, Height), new Vector(96, 96),
        PixelFormat.Bgra8888, AlphaFormat.Opaque);

    /// <summary>An independent copy of the last successfully published frame, owned by the caller.</summary>
    public WriteableBitmap? Snapshot()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Bitmap == null) return null;
        var copy = NewBitmap();
        try
        {
            using var locked = copy.Lock();
            Bitmap.CopyPixels(new PixelRect(0, 0, Width, Height), locked.Address,
                checked(locked.RowBytes * Height), locked.RowBytes);
            return copy;
        }
        catch { copy.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Bitmap?.Dispose();
        spare?.Dispose();
        spare = null;
        Bitmap = null;
        pendingPixels = null;
        view.Dispose();
        mapping.Dispose();
    }
}
