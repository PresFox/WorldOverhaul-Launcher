using System.Numerics;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Filled editor guides take part in C3D's depth test. Only selection handles, wire
/// strokes and the gizmo are composited over the captured image.</summary>
internal sealed class BuildingEditorSurfaces(string gameRoot) : IDisposable
{
    readonly NativeOverlayDecals decals = new();
    static readonly Vector2[] DefaultUvs = [new(0, 0), new(0, 1), new(1, 1), new(1, 0)];
    static readonly Vector2[] RotatedUvs = [new(1, 1), new(1, 0), new(0, 0), new(0, 1)];
    Bounds3? loadedBounds;
    bool loadedGrid;
    float loadedSiteElevation;
    OverlayBatch? loaded;

    public async Task UpdateAsync(NativeViewerClient client, Bounds3 bounds, bool grid, OverlayBatch? overlay,
        float siteElevation, CancellationToken token)
    {
        if (loadedBounds == bounds && loadedGrid == grid && loadedSiteElevation == siteElevation && SameFaces(loaded, overlay)) return;
        var layers = await Task.Run(() => Build(bounds, grid, overlay, siteElevation), token);
        await client.ReplaceSurfaceLayersAsync(layers, token);
        loadedBounds = bounds;
        loadedGrid = grid;
        loadedSiteElevation = siteElevation;
        loaded = overlay;
    }

    static bool SameFaces(OverlayBatch? a, OverlayBatch? b) =>
        ReferenceEquals(a, b) || a != null && b != null &&
        SameQuads(a.Ground, b.Ground) && SameQuads(a.Quads, b.Quads) && a.Tris.SequenceEqual(b.Tris);

    static bool SameQuads(List<OverlayQuad> previous, List<OverlayQuad> next)
    {
        if (previous.Count != next.Count) return false;
        for (int i = 0; i < previous.Count; i++)
        {
            var a = previous[i];
            var b = next[i];
            if (a.Color != b.Color || a.Texture != b.Texture || a.Tint != b.Tint || a.UvRotated != b.UvRotated ||
                a.ProjectedOnly != b.ProjectedOnly ||
                !a.Corners.AsSpan().SequenceEqual(b.Corners) || !a.Uvs.AsSpan().SequenceEqual(b.Uvs))
                return false;
        }
        return true;
    }

    IReadOnlyList<NativeViewerSurfaceLayer> Build(Bounds3 bounds, bool grid, OverlayBatch? batch, float siteElevation)
    {
        var layers = new List<NativeViewerSurfaceLayer>(BuildingEditorGrid.Layers(gameRoot, bounds, grid, siteElevation));
        if (batch == null || bounds.IsEmpty) return layers;
        List<NativeViewerSurfaceVertex> vertices = [];
        List<uint> indices = [];
        string? activeTexture = null;
        void Face(string texture, ReadOnlySpan<Vector3> points, ReadOnlySpan<Vector2> uv)
        {
            if (texture != activeTexture)
            {
                activeTexture = texture;
                vertices = [];
                indices = [];
                layers.Add(new NativeViewerSurfaceLayer("building-editor-guide-" + layers.Count,
                    texture, vertices, indices, NativeViewerSurfaceShaderProfile.BridgeDeck, MaterialIsTexture: true));
            }
            uint start = (uint)vertices.Count;
            for (int i = 0; i < points.Length; i++)
            {
                var p = points[i];
                vertices.Add(new(p.X, p.Y + siteElevation, p.Z, uv[i].X, uv[i].Y));
            }
            indices.AddRange([start, start + 1, start + 2]);
            if (points.Length == 4) indices.AddRange([start, start + 2, start + 3]);
        }
        void Quads(List<OverlayQuad> quads)
        {
            foreach (var q in quads)
            {
                if (q.ProjectedOnly || q.Corners.Length != 4) continue;
                var uv = q.Uvs ?? (q.UvRotated ? RotatedUvs : DefaultUvs);
                Face(decals.Get(q.Texture, q.Color, q.Tint), q.Corners, uv);
            }
        }
        Quads(batch.Ground);
        Quads(batch.Quads);
        foreach (var tri in batch.Tris)
            Face(decals.Get(null, tri.Color, null), [tri.A, tri.B, tri.C], DefaultUvs);
        return layers;
    }

    public void Dispose() => decals.Dispose();
}
