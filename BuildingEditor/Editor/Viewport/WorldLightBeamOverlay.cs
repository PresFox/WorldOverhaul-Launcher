using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Ui;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>Project worldLight's own NMF guides on the displayed frame, above the building.</summary>
internal sealed partial class WorldLightBeamOverlay(string gameRoot)
{
    static readonly Color DefaultBeam = Color.FromRgb(255, 214, 51);
    static readonly Color Limit = Color.FromRgb(232, 40, 28);
    static readonly Color Orange = Color.FromArgb(242, 255, 158, 26);
    static readonly Pen Border = new(EditorTheme.CardBorder, 1);
    readonly Dictionary<string, SceneModel?> _models = [];
    readonly Dictionary<(int Lamp, int Emitter, string Shape), Projected> _paths = [];
    sealed record Projected(Matrix4x4 Matrix, Size Size, StreamGeometry Geometry);

    internal void Draw(DrawingContext context, Size size, Matrix4x4 projection, Vector3 eye,
        IReadOnlyList<WorldLightBeam> beams, IReadOnlySet<int> uncolored, IReadOnlyDictionary<int, string> warnings,
        WorldLightBeam? hover, bool hoverAim, Point? mouse, string? tooltip, Vector3? heldGrip = null)
    {
        if (beams.Count == 0 || size.Width <= 0 || size.Height <= 0) return;
        using var clip = context.PushClip(new Rect(size));
        foreach (var beam in beams)
        {
            if (beam.Reach <= 0) continue;
            var rgb = beam.Lamp.Color;
            var color = warnings.ContainsKey(beam.Index) ? Limit :
                uncolored.Contains(beam.Index) ? DefaultBeam : Color.FromRgb(rgb.R, rgb.G, rgb.B);
            if (beam.Shape == WorldLightShape.Point)
            {
                if (beam.DiscDiameter > 0)
                {
                    var disc = Matrix4x4.CreateScale(beam.DiscDiameter, .05f, beam.DiscDiameter) *
                        Matrix4x4.CreateTranslation(beam.Light.X, 0, beam.Light.Z);
                    Paint(beam, "disc", disc, color, 31);
                }
                Paint(beam, "sphere", Matrix4x4.CreateScale(beam.Scale) *
                    Matrix4x4.CreateTranslation(beam.Light), color, 153);
            }
            else
            {
                bool spot = beam.Shape == WorldLightShape.Spot;
                var transform = Matrix4x4.CreateScale(beam.Scale) * Axes(beam, beam.Light);
                string shape = spot ? "beam_cone" : "beam_pyramid";
                if (DrawClipped(context, beam, shape, transform, projection, size, color)) continue;
                Paint(beam, shape, transform, color, 31);
                Paint(beam, shape + "_edges", transform, color, 191);
            }
        }

        // All grips lie over every beam. Aim stays level even on an inverted mount.
        foreach (var beam in beams)
        {
            if (beam.Aim is { } aim) Grip(beam, aim, true);
            if (beam.Tilt is { } tilt) Grip(beam, tilt, false);
        }

        if (mouse is { } at)
        {
            if (!warnings.TryGetValue(hover?.Index ?? -1, out var warning) && warnings.Count > 0)
                warning = warnings.Count == 1 ? "Another light is at its limit" : $"{warnings.Count} other lights are at their limits";
            Label(context, size, at, tooltip, warning);
        }

        void Grip(WorldLightBeam beam, Vector3 position, bool aim)
        {
            bool active = hover?.Key == beam.Key && hoverAim == aim;
            if (active && heldGrip is { } held) position = held;
            float radius = Math.Clamp(Vector3.Distance(eye, position) * .022f, .4f, 40f);
            var axes = aim ? Matrix4x4.CreateTranslation(position) : Axes(beam, position);
            var color = warnings.ContainsKey(beam.Index) ? Limit : active ? Colors.White : Orange;
            Paint(beam, aim ? "grip_aim" : "grip_tilt", Matrix4x4.CreateScale(radius) * axes, color, color.A);
        }

        void Paint(WorldLightBeam beam, string shape, Matrix4x4 transform, Color tint, byte opacity)
        {
            var matrix = transform * projection;
            var key = (beam.Index, beam.EmitterIndex, shape);
            if (!_paths.TryGetValue(key, out var path) || path.Matrix != matrix || path.Size != size)
            {
                if (Load(shape == "disc" ? "sphere" : shape) is not { } model) return;
                _paths[key] = path = new(matrix, size, ProjectMesh(model, matrix, size));
            }
            var brush = new SolidColorBrush(Color.FromArgb(opacity, tint.R, tint.G, tint.B));
            context.DrawGeometry(brush, null, path.Geometry);
        }
    }

    static Matrix4x4 Axes(WorldLightBeam beam, Vector3 position)
    {
        var up = beam.Up;
        var forward = beam.Direction;
        var side = Vector3.Cross(up, forward);
        return new Matrix4x4(
            side.X, side.Y, side.Z, 0,
            up.X, up.Y, up.Z, 0,
            forward.X, forward.Y, forward.Z, 0,
            position.X, position.Y, position.Z, 1);
    }

    SceneModel? Load(string name)
    {
        if (_models.TryGetValue(name, out var model)) return model;
        var file = name == "sphere"
            ? Path.Combine(gameRoot, "media_soviet", "editor", "sphere.nmf")
            : Path.Combine(gameRoot, "WorldOverhaul", "vfx", "worldlight", "shapes", name + ".nmf");
        try { model = NmfReader.Read(file); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // An older installation can have the catalogue without the shapes.
            // Keep the remaining guides and fixture editor usable.
            model = null;
        }
        return _models[name] = model;
    }

    static StreamGeometry ProjectMesh(SceneModel model, Matrix4x4 matrix, Size size)
    {
        // One nonzero fill for a whole mesh prevents overlapping triangles in
        // the ribbons and the back of a sphere from accumulating opacity.
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.SetFillRule(FillRule.NonZero);
        Span<Vector3> triangle = stackalloc Vector3[3];
        Span<Point> points = stackalloc Point[5];
        foreach (var mesh in model.Meshes)
        {
            for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
            {
                for (int j = 0; j < 3; j++) triangle[j] = mesh.Positions[mesh.Indices[i + j]];
                int count = EditorGuidePainter.ProjectPolygon(triangle, matrix, size, points);
                if (count < 3) continue;
                double area = 0;
                for (int j = 0; j < count; ++j)
                {
                    var a = points[j];
                    var b = points[(j + 1) % count];
                    area += a.X * b.Y - a.Y * b.X;
                }
                if (area == 0 || !double.IsFinite(area)) continue;
                path.BeginFigure(points[0], true);
                for (int j = 1; j < count; j++) path.LineTo(points[area > 0 ? j : count - j]);
                path.EndFigure(true);
            }
        }
        return geometry;
    }

    internal static void Label(DrawingContext context, Size size, Point mouse, string? tooltip, string? warning)
    {
        if (string.IsNullOrEmpty(tooltip) && string.IsNullOrEmpty(warning)) return;
        FormattedText? Text(string? value, IBrush brush) => string.IsNullOrEmpty(value) ? null :
            new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 13, brush)
            { MaxTextWidth = Math.Max(1, size.Width - 24) };
        var normal = Text(tooltip, EditorTheme.TextStrong);
        var error = Text(warning, EditorTheme.ErrorText);
        double width = Math.Max(normal?.Width ?? 0, error?.Width ?? 0) + 18;
        double height = (normal?.Height ?? 0) + (error?.Height ?? 0) + 12;
        double x = mouse.X + 16 + width <= size.Width ? mouse.X + 16 : mouse.X - 16 - width;
        double y = mouse.Y + 16 + height <= size.Height ? mouse.Y + 16 : mouse.Y - 16 - height;
        var box = new Rect(Math.Clamp(x, 0, Math.Max(0, size.Width - width)),
            Math.Clamp(y, 0, Math.Max(0, size.Height - height)), width, height);
        context.DrawRectangle(EditorTheme.Panel, Border, box, 3, 3);
        if (normal != null) context.DrawText(normal, new Point(box.Left + 9, box.Top + 6));
        if (error != null) context.DrawText(error, new Point(box.Left + 9, box.Top + 6 + (normal?.Height ?? 0)));
    }
}
