using System.Numerics;
using System.Text;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

public sealed record NativeBone(string Name, Matrix4x4 BindMatrix, Matrix4x4 InverseBindMatrix);
public readonly record struct NativeInfluence(int BoneIndex, float Weight);
public sealed record NativeMeshSkin(IReadOnlyList<NativeInfluence[]> Vertices);
public sealed record NativeAnimationTrack(string Name, IReadOnlyList<Matrix4x4> Frames);

/// <summary>Native named matrix tracks. Matrices use System.Numerics row-vector convention;
/// writing its rows is the same byte layout as column-major Blender column-vector matrices.</summary>
public static class NafWriter
{
    public static byte[] Write(IReadOnlyList<NativeAnimationTrack> tracks, int framesPerSecond)
    {
        if (framesPerSecond is < 1 or > 240) throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        if (tracks.Count == 0) throw new InvalidDataException("Animation contains no bound tracks.");
        int frames = tracks[0].Frames.Count;
        if (frames == 0 || tracks.Any(t => t.Frames.Count != frames))
            throw new InvalidDataException("Animation tracks must have the same nonzero frame count.");
        if (tracks.Select(t => t.Name).Distinct(StringComparer.Ordinal).Count() != tracks.Count)
            throw new InvalidDataException("Animation track names must be unique.");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("B3DAM\0"u8); writer.Write((byte)'1'); writer.Write((byte)'0');
        writer.Write(0u); writer.Write((uint)tracks.Count); writer.Write((uint)framesPerSecond);
        writer.Write(1u); writer.Write((uint)frames); writer.Write(0u);
        foreach (var track in tracks)
        {
            WriteName(writer, track.Name);
            foreach (var matrix in track.Frames) WriteMatrix(writer, matrix);
        }
        return stream.ToArray();
    }

    internal static void WriteName(BinaryWriter writer, string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 63 || name.Any(c => c < 32 || c > 126))
            throw new InvalidDataException($"Native track name must contain 1–63 printable ASCII characters: {name}");
        var bytes = Encoding.ASCII.GetBytes(name);
        writer.Write(bytes); writer.Write(new byte[64 - bytes.Length]);
    }

    internal static void WriteMatrix(BinaryWriter writer, Matrix4x4 m)
    {
        float[] values = { m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,
            m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44 };
        if (values.Any(v => !float.IsFinite(v))) throw new InvalidDataException("Animation matrix contains nonfinite values.");
        foreach (float value in values) writer.Write(value);
    }
}
