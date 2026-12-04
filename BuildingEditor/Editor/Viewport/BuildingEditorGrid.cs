using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Ground guides are native surface geometry so the building occludes them.</summary>
internal static class BuildingEditorGrid
{
    internal static IReadOnlyList<NativeViewerSurfaceLayer> Layers(string gameRoot, Bounds3 bounds, bool show, float siteElevation)
    {
        if (!show || bounds.IsEmpty) return [];
        double left = Math.Floor((bounds.Min.X - 10d) / 10) * 10;
        double right = Math.Ceiling((bounds.Max.X + 10d) / 10) * 10;
        double near = Math.Floor((bounds.Min.Z - 10d) / 10) * 10;
        double far = Math.Ceiling((bounds.Max.Z + 10d) / 10) * 10;
        double span = Math.Max(right - left, far - near);
        if (!double.IsFinite(span) || span <= 0) return [];
        // Keep oversized imported sites inside the viewer command budget. Ordinary sites
        // retain one-metre cells and every tenth line is more pronounced.
        double spacing = Math.Pow(10, Math.Max(0, Math.Ceiling(Math.Log10(span / 1000))));
        var vertices = new List<NativeViewerSurfaceVertex>();
        var indices = new List<uint>();
        float y = siteElevation + 0.012f;
        void Strip(double x0, double z0, double x1, double z1, float alpha)
        {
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
                if (alongZ) Strip(centre - half, near, centre + half, far, alpha);
                else Strip(left, centre - half, right, centre + half, alpha);
            }
        }
        Axis(left, right, true);
        Axis(near, far, false);
        if (indices.Count == 0) return [];
        return [new NativeViewerSurfaceLayer("building-editor-grid",
            Path.Combine(gameRoot, "media_soviet", "blankdiffuse.dds"), vertices, indices, MaterialIsTexture: true)];
    }
}
