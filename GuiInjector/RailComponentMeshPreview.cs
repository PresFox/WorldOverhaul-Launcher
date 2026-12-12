using System.Numerics;
using Avalonia.Media.Imaging;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal static class RailComponentMeshPreview
{
    const int Width = 192, Height = 128, Margin = 12;
    const int MaxModelBytes = 512 * 1024, MaxTriangles = 6000;
    static readonly Vector3 View = Vector3.Normalize(new Vector3(1f, 0.8f, 1.4f));
    static readonly Vector3 Right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, View));
    static readonly Vector3 Up = Vector3.Cross(View, Right);
    static readonly Vector3 Light = Vector3.Normalize(new Vector3(-0.45f, -0.75f, 0.6f));

    readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, float Depth, SKColor Color);

    internal static Bitmap? Render(string modelPath)
    {
        try
        {
            using var file = File.OpenRead(modelPath);
            long length = file.Length;
            if (length is < 20 or > MaxModelBytes) return null;
            var bytes = new byte[(int)length];
            file.ReadExactly(bytes);
            var model = NmfReader.Read(bytes, modelPath);
            int triangleCount = model.Meshes.Sum(mesh => mesh.TriangleCount);
            if (triangleCount is 0 or > MaxTriangles) return null;

            Vector3 extent = model.Bounds.Max - model.Bounds.Min;
            float size = Math.Max(extent.X, Math.Max(extent.Y, extent.Z));
            if (!float.IsFinite(size) || size <= 1e-8f) return null;
            Vector3 center = model.Bounds.Min + 0.5f * extent;
            var faces = new List<Face>(triangleCount);
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            foreach (var mesh in model.Meshes)
            {
                if (mesh.TriangleCount == 0) continue;
                var projected = new Vector3[mesh.Positions.Length];
                for (int i = 0; i < projected.Length; i++)
                    projected[i] = Project((mesh.Positions[i] - center) / size);

                for (int i = 0; i < mesh.Indices.Length; i += 3)
                {
                    Vector3 a = projected[mesh.Indices[i]];
                    Vector3 b = projected[mesh.Indices[i + 1]];
                    Vector3 c = projected[mesh.Indices[i + 2]];
                    Vector3 normal = Vector3.Cross(b - a, c - a);
                    if (Math.Abs(normal.Z) <= 1e-10f) continue;

                    // Thin sheets can be visible from either side. Shade the face toward the camera.
                    normal = Vector3.Normalize(normal) * MathF.Sign(normal.Z);
                    float shade = 0.43f + 0.53f * Math.Max(0f, Vector3.Dot(normal, Light));
                    var color = new SKColor((byte)(152 * shade), (byte)(162 * shade), (byte)(167 * shade));
                    faces.Add(new Face(a, b, c, (a.Z + b.Z + c.Z) / 3f, color));
                    min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
                    max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
                }
            }
            return faces.Count == 0 ? null : Draw(faces, min, max);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    static Vector3 Project(Vector3 point) =>
        new(Vector3.Dot(point, Right), -Vector3.Dot(point, Up), Vector3.Dot(point, View));

    static Bitmap? Draw(List<Face> faces, Vector3 min, Vector3 max)
    {
        float scale = Math.Min((Width - 2f * Margin) / (max.X - min.X), (Height - 2f * Margin) / (max.Y - min.Y));
        float x = 0.5f * (Width - (min.X + max.X) * scale);
        float y = 0.5f * (Height - (min.Y + max.Y) * scale);
        faces.Sort((a, b) => a.Depth.CompareTo(b.Depth));

        using var bitmap = new SKBitmap(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var path = new SKPath();
        foreach (var face in faces)
        {
            path.Reset();
            path.MoveTo(x + scale * face.A.X, y + scale * face.A.Y);
            path.LineTo(x + scale * face.B.X, y + scale * face.B.Y);
            path.LineTo(x + scale * face.C.X, y + scale * face.C.Y);
            path.Close();
            paint.Color = face.Color;
            canvas.DrawPath(path, paint);
        }

        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        if (encoded == null) return null;
        using var stream = new MemoryStream(encoded.ToArray(), writable: false);
        return new Bitmap(stream);
    }
}
