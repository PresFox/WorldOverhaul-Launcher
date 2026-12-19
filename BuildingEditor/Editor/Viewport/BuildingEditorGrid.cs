using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Ground guides are native surface geometry so the building occludes them.</summary>
internal static class BuildingEditorGrid
{
    internal static IReadOnlyList<NativeViewerSurfaceLayer> Layers(string gameRoot, Bounds3 bounds, bool show, float siteElevation) =>
        Layers(gameRoot, bounds, show, new BuildingSite(new(0, siteElevation, 0), 0));

    internal static IReadOnlyList<NativeViewerSurfaceLayer> Layers(string gameRoot, Bounds3 bounds, bool show, BuildingSite site)
    {
        if (!show) return [];
        double left, right, near, far;
        if (site.Size > 0)
        {
            left = near = -site.Size / 2d;
            right = far = site.Size / 2d;
        }
        else
        {
            if (bounds.IsEmpty) return [];
            left = Math.Floor((bounds.Min.X - 10d) / 10) * 10;
            right = Math.Ceiling((bounds.Max.X + 10d) / 10) * 10;
            near = Math.Floor((bounds.Min.Z - 10d) / 10) * 10;
            far = Math.Ceiling((bounds.Max.Z + 10d) / 10) * 10;
        }
        double span = Math.Max(right - left, far - near);
        if (!double.IsFinite(span) || span <= 0) return [];
        // Keep oversized imported sites inside the viewer command budget. Ordinary sites
        // retain one-metre cells and every tenth line is more pronounced.
        double spacing = Math.Pow(10, Math.Max(0, Math.Ceiling(Math.Log10(span / 1000))));
        var vertices = new List<NativeViewerSurfaceVertex>();
        var indices = new List<uint>();
        float y = site.Origin.Y + 0.012f;
        void Strip(double x0, double z0, double x1, double z1, float alpha)
        {
            x0 += site.Origin.X;
            x1 += site.Origin.X;
            z0 += site.Origin.Z;
            z1 += site.Origin.Z;
            uint start = (uint)vertices.Count;
            vertices.Add(new((float)x0, y, (float)z0, 0, 0, Alpha: alpha));
            vertices.Add(new((float)x0, y, (float)z1, 0, 1, Alpha: alpha));
            vertices.Add(new((float)x1, y, (float)z1, 1, 1, Alpha: alpha));
            vertices.Add(new((float)x1, y, (float)z0, 1, 0, Alpha: alpha));
            indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
        }
        void Axis(double min, double max, bool alongZ)
        {
            double first = Math.Ceiling(min / spacing);
            int count = (int)Math.Max(0, Math.Floor(max / spacing) - first + 1);
            for (int i = 0; i < count; i++)
            {
                double cell = first + i;
                double centre = cell * spacing;
                bool major = cell % 10 == 0;
                double half = (major ? 0.044 : 0.02) * spacing;
                float alpha = major ? 0.95f : 0.65f;
                double start = site.Size > 0 ? Math.Max(min, centre - half) : centre - half;
                double end = site.Size > 0 ? Math.Min(max, centre + half) : centre + half;
                if (alongZ) Strip(start, near, end, far, alpha);
                else Strip(left, start, right, end, alpha);
            }
        }
        Axis(left, right, true);
        Axis(near, far, false);
        if (indices.Count == 0) return [];
        return [new NativeViewerSurfaceLayer("building-editor-grid",
            Path.Combine(gameRoot, "media_soviet", "blankdiffuse.dds"), vertices, indices, MaterialIsTexture: true)];
    }
}
