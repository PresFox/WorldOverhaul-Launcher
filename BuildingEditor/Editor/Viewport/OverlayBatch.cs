using System.Numerics;
using Avalonia;
using Avalonia.Input;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>A flat or textured quad for the overlay layer. Corners are world positions in
/// order near-left, near-right, far-right, far-left (the "near" edge is the front/stop side, so
/// the decal U runs across the width and V runs from front to back).</summary>
public sealed record OverlayQuad(Vector3[] Corners, Vector4 Color, OverlayTexture? Texture = null,
    Vector4? Tint = null, bool UvRotated = false, bool Outline = false, Vector2[]? Uvs = null)
{
    // Composite directional road bands once, in order, over the native image.
    internal bool ProjectedOnly { get; init; }
}

/// <summary>A filled triangle (the marker direction arrow).</summary>
public sealed record OverlayTriangle(Vector3 A, Vector3 B, Vector3 C, Vector4 Color);

/// <summary>A line segment.</summary>
public sealed record OverlayLine(Vector3 A, Vector3 B, Vector4 Color);

public enum HandleShape { Square, Diamond, TurnPoint }

/// <summary>A draggable control handle. A <see cref="HandleShape.TurnPoint"/> is an orange diamond
/// of size * 1.3 inside a 16-segment ring of radius size * 1.9.</summary>
public sealed record OverlayHandle(Vector3 Point, float Size, Vector4 Color, HandleShape Shape);

/// <summary>Everything the viewport's overlay layer draws this frame. The batch is replaced, never
/// mutated in place: ToolState builds a fresh one and assigns <see cref="BuildingViewport.Overlay"/>.</summary>
public sealed class OverlayBatch
{
    public List<OverlayQuad> Ground = [];
    public List<OverlayQuad> Quads = [];
    public List<OverlayTriangle> Tris = [];
    public List<OverlayLine> Lines = [];
    public List<OverlayHandle> Handles = [];

    /// <summary>The transform gizmo (UI-R19), drawn last with the depth test off so it always reads
    /// through the building and the terrain. Every stroke is a ribbon of triangles, never a GL line:
    /// ANGLE / D3D11 ignores <c>glLineWidth</c>, so a line would be one pixel wide.</summary>
    public List<OverlayTriangle> Gizmo = [];
}

/// <summary>A decoded decal texture. The GL handle is created lazily on the GL thread and cached
/// per viewport by reference; it is freed on deinit or context loss.</summary>
public sealed class OverlayTexture
{
    OverlayTexture(string name, RgbaImage image)
    {
        Name = name;
        Image = image;
    }

    public static OverlayTexture FromImage(RgbaImage image, string name) => new(name, image);

    public string Name { get; }
    public RgbaImage Image { get; }
}

/// <summary>Consumes viewport input for the tool layer (placement, selection, drag). The viewport
/// calls it before its own camera logic; a <c>true</c> result means the event is consumed.</summary>
public interface IViewportInputHandler
{
    bool OnPointerPressed(ViewportPointerEvent e);
    bool OnPointerMoved(ViewportPointerEvent e);
    bool OnPointerReleased(ViewportPointerEvent e);
    bool OnWheel(ViewportPointerEvent e, float delta);
    bool OnKeyDown(Key key, KeyModifiers modifiers);
}

/// <summary>A pointer/keyboard event passed to <see cref="IViewportInputHandler"/>. Its own record so
/// tests can construct it without a real Avalonia event.</summary>
public readonly record struct ViewportPointerEvent(Point Position, MouseButton Button, KeyModifiers Modifiers, int ClickCount);
