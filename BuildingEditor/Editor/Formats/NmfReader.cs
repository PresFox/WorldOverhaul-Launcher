using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>
/// Reads both NMF variants the engine loader accepts: "fromObj" (converter output) and "B3DMH"
/// (the game's native files). The walk below mirrors that loader (C3D_MESH::LoadFromMemory) as it is
/// written in the retired web tool's app.js (see the README's "Retired web tool"): the size word at
/// 0x10, the record length and the draw group length are never used to bound reading. Records follow
/// the material table back to back and inside a draw group every stream follows the previous one
/// with no alignment padding, because the loader advances its cursor by exactly the stream size.
/// </summary>
public static class NmfReader
{
    public const long MaxFileBytes = 64L * 1024 * 1024;

    /// <summary>
    /// The converter's limit, not the loader's: indices are u16, so only the first 65536 vertices of
    /// a group can ever be referenced, but a group may declare more and the loader allocates for
    /// what it declares. media_soviet/buildings/mesto4.nmf declares 65551 with every index below
    /// 65536. A count the file cannot hold is rejected by the stream bounds instead.
    /// </summary>
    public const int MaxVerticesPerGroup = 65536;
    public const string FromObjSignature = "fromObj";
    public const string NativeSignature = "B3DMH";

    const int HeaderBytes = 0x14;
    const int MaterialRecordBytes = 0x40;
    const int MaterialNameBytes = 48;
    const int RecordHeaderBytes = 0xE4;      // Signature, counts, name, matrices, box, draw-group count.
    const int GroupHeaderBytes = 0x1C;
    const int SubGroupBytes = 12;

    // Every bit app.js consumes, plus the two the loader reads as no stream at all: 0x02 is set by
    // the converter on every group, and 0x01 appears in 122 of the 612 shipped native files
    // (0x40139 instead of the converter's 0x4013A). Both are ignored, exactly like the loader.
    const uint KnownVertexFlags = 0x00001 | 0x00002 | 0x00008 | 0x00010 | 0x00020 | 0x00100 | 0x00200 | 0x00400 | 0x00800 | 0x10000 | 0x20000 | 0x40000;
    const uint KnownExtraStreamFlags = 0x00008 | 0x00010 | 0x00020 | 0x00100 | 0x00200 | 0x00400 | 0x00800;

    public static SceneModel Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The NMF file does not exist.", path);
        if (info.Length > MaxFileBytes) throw new InvalidDataException($"{path}: the NMF file is {info.Length} bytes, above the {MaxFileBytes / (1024 * 1024)} MiB limit.");
        return Read(File.ReadAllBytes(path), path);
    }

    public static SceneModel Read(byte[] bytes, string sourceName) => Read(bytes, sourceName, null);

    /// <summary>Translate a static model on a private copy, retaining its original vertex streams,
    /// material and LOD tables, custom tangent frames, and NMF signature.</summary>
    public static byte[] TranslateStatic(byte[] source, Vector3 offset, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!IsFinite(offset)) throw new InvalidDataException("Model placement requires finite coordinates.");
        var result = (byte[])source.Clone();
        if (offset != Vector3.Zero) Read(result, sourceName, offset);
        return result;
    }

    /// <summary>Scale baked static geometry along X on a private copy without rebuilding
    /// its streams, indices, materials or LOD records.</summary>
    public static byte[] ScaleStaticWidth(byte[] source, double factor, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!double.IsFinite(factor) || factor <= 0) throw new InvalidDataException("Model width requires a finite positive factor.");
        var result = (byte[])source.Clone();
        if (factor != 1) Read(result, sourceName, null, factor);
        // Reopen the result through the same stream walker used by the viewer.
        Read(result, sourceName);
        return result;
    }

    static SceneModel Read(byte[] bytes, string sourceName, Vector3? translation, double widthScale = 1)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string source = string.IsNullOrEmpty(sourceName) ? "the NMF data" : sourceName;
        if (bytes.Length < HeaderBytes) throw new InvalidDataException($"{source}: the file is too short to hold an NMF header ({bytes.Length} bytes).");
        string signature = ReadSignature(bytes, source);
        uint materialCount = U32(bytes, source, 8);
        uint objectCount = U32(bytes, source, 12);
        _ = U32(bytes, source, 16);   // Declared size; the loader never reads it, so neither do we.
        Require(bytes, source, HeaderBytes + (long)materialCount * MaterialRecordBytes, "the material table");
        var materialNames = new string[materialCount];
        for (int i = 0; i < materialNames.Length; i++) materialNames[i] = Text(bytes, HeaderBytes + i * MaterialRecordBytes, MaterialNameBytes);

        var meshes = new List<SceneMesh>();
        Vector3? origin = null;
        bool canTranslate = true;
        long offset = HeaderBytes + (long)materialCount * MaterialRecordBytes;
        for (uint record = 0; record < objectCount; record++)
        {
            if (offset + RecordHeaderBytes > bytes.Length)
            {
                // Some native files end with a truncated non-geometry record; the loader stops there.
                if (record == objectCount - 1) break;
                throw new InvalidDataException($"{source}: record {record} of {objectCount} runs past the end of the file at offset 0x{offset:X}.");
            }
            int type = I32(bytes, source, offset);
            int length = I32(bytes, source, offset + 4);
            string name = Text(bytes, (int)(offset + 8), 64);
            if (name.Length == 0) name = $"Object {record + 1}";
            // The NMF exporter writes world and parent-local transforms at +4C and +8C.
            // Static C3D rendering submits the baked vertices directly.
            if (type == 1 || (type == 2 && length != RecordHeaderBytes + 0x40)) canTranslate = false;
            if (widthScale != 1)
            {
                if (!canTranslate) throw new InvalidDataException($"{source}: changing width requires static geometry and supported helper records.");
                // Row-vector matrices: world' = world*S; childLocal' = S^-1*local*S.
                ScaleMatrixX(bytes, source, offset + 0x4C, widthScale, false);
                int parent = I16(bytes, source, offset + 0x48);
                ScaleMatrixX(bytes, source, offset + 0x8C, widthScale, parent != -1 && parent != record);
                if (type == 2) for (int column = 0; column < 4; column++)
                    WriteFloat(bytes, source, offset + RecordHeaderBytes + column * 4,
                        F32(bytes, source, offset + RecordHeaderBytes + column * 4) / widthScale);
                ScalePositionX(bytes, source, offset + 0xCC, 2, widthScale);
            }
            if (translation is {} move)
            {
                if (!canTranslate) throw new InvalidDataException($"{source}: changing placement requires static geometry and supported helper records.");
                TranslateVectors(bytes, source, offset + 0x7C, 1, move);
                // Root nodes use world space as their parent space. Some converters store
                // their own node index as the parent. Children keep their relative offsets.
                int parent = I16(bytes, source, offset + 0x48);
                if (parent == -1 || parent == record) TranslateVectors(bytes, source, offset + 0xBC, 1, move);
                if (type == 2) TranslateInverseMatrix(bytes, source, offset + RecordHeaderBytes, move);
                // Every complete record contributes its authored box to the C3D mesh bounds.
                TranslateVectors(bytes, source, offset + 0xCC, 2, move);
            }
            if (type == 1)
            {
                offset += RecordHeaderBytes + 0x40;      // Transform node: the record header plus one matrix.
                continue;
            }
            if (type == 2)
            {
                if (length <= 0) throw new InvalidDataException($"{source}: the skip record {name} at offset 0x{offset:X} has the invalid length {length}.");
                offset += length;
                continue;
            }
            if (type != 0) throw new InvalidDataException($"{source}: object {name} at offset 0x{offset:X} has the unknown record type {type}.");

            uint groupCount = U32(bytes, source, offset + RecordHeaderBytes);
            long cursor = offset + RecordHeaderBytes + 4;
            for (uint group = 0; group < groupCount; group++)
            {
                string label = groupCount > 1 ? $"{name}#{group + 1}" : name;
                Require(bytes, source, cursor + GroupHeaderBytes, $"the draw-group header of {label}");
                uint vertexCount = U32(bytes, source, cursor + 4);
                uint rawIndexCount = U32(bytes, source, cursor + 8);
                uint indexCount = rawIndexCount - rawIndexCount % 3;
                uint subGroupCount = U32(bytes, source, cursor + 12);
                uint extraSetCount = U32(bytes, source, cursor + 16);
                uint flags = U32(bytes, source, cursor + 20);
                uint extraFlags = U32(bytes, source, cursor + 24);
                if ((flags & 0x30000) != 0 || extraSetCount != 0) canTranslate = false;
                if (origin == null && vertexCount > 0 && indexCount >= 3)
                    origin = new Vector3(F32(bytes, source, offset + 0x7C), F32(bytes, source, offset + 0x80), F32(bytes, source, offset + 0x84));
                cursor += GroupHeaderBytes;

                if ((flags & ~KnownVertexFlags) != 0)
                    throw new InvalidDataException($"{source}: record {record} ({label}) uses the unknown vertex flag 0x{flags & ~KnownVertexFlags:X} (vertexFlags=0x{flags:X}).");
                if (extraSetCount > 0 && (extraFlags & ~KnownExtraStreamFlags) != 0)
                    throw new InvalidDataException($"{source}: record {record} ({label}) uses the unknown extra stream flag 0x{extraFlags & ~KnownExtraStreamFlags:X} (extraStreamFlags=0x{extraFlags:X}).");

                long indexOffset = cursor; cursor += (long)indexCount * 2;
                long positionOffset = cursor; cursor += (long)vertexCount * 12;
                long normalOffset = -1, tangentOffset = -1, binormalOffset = -1, uvOffset = -1;
                if ((flags & 0x00008) != 0) { normalOffset = cursor; cursor += (long)vertexCount * 12; }
                if ((flags & 0x00010) != 0) { tangentOffset = cursor; cursor += (long)vertexCount * 12; }
                if ((flags & 0x00020) != 0) { binormalOffset = cursor; cursor += (long)vertexCount * 12; }
                if ((flags & 0x00100) != 0) { uvOffset = cursor; cursor += (long)vertexCount * 8; }
                if ((flags & 0x00200) != 0) cursor += (long)vertexCount * 8;      // UV sets 1 to 3 are skipped.
                if ((flags & 0x00400) != 0) cursor += (long)vertexCount * 8;
                if ((flags & 0x00800) != 0) cursor += (long)vertexCount * 8;
                if ((flags & 0x20000) != 0) cursor += (long)vertexCount * 8;      // Bone weights.
                if ((flags & 0x10000) != 0) cursor += (long)vertexCount * 4;      // Bone indices.
                long faceDataOffset = cursor;
                if ((flags & 0x40000) != 0) cursor += (long)(indexCount / 3) * 40; // All planes, followed by all boxes.
                for (uint set = 0; set < extraSetCount; set++)                    // Alternate vertex sets.
                {
                    Require(bytes, source, cursor, $"the extra vertex streams of {label}");
                    cursor += (long)vertexCount * 12;
                    if ((extraFlags & 0x00008) != 0) cursor += (long)vertexCount * 12;
                    if ((extraFlags & 0x00010) != 0) cursor += (long)vertexCount * 16;
                    if ((extraFlags & 0x00020) != 0) cursor += (long)vertexCount * 12;
                    if ((extraFlags & 0x00100) != 0) cursor += (long)vertexCount * 8;
                    if ((extraFlags & 0x00200) != 0) cursor += (long)vertexCount * 8;
                    if ((extraFlags & 0x00400) != 0) cursor += (long)vertexCount * 8;
                    if ((extraFlags & 0x00800) != 0) cursor += (long)vertexCount * 8;
                }
                // The record length word is not trusted to bound the streams: the loader ignores it
                // and shipped files contradict it (samples_material/final.nmf declares 228 bytes for
                // a record two orders of magnitude larger). The file end is the only real bound.
                Require(bytes, source, cursor, $"the vertex streams of {label}");
                if (widthScale != 1)
                {
                    if ((flags & 0x30000) != 0 || extraSetCount != 0)
                        throw new InvalidDataException($"{source}: changing width requires a static model without skinning or morph targets.");
                    ScalePositionX(bytes, source, positionOffset, vertexCount, widthScale);
                    ScaleFramesX(bytes, source, normalOffset, tangentOffset, binormalOffset, vertexCount, widthScale);
                    if ((flags & 0x40000) != 0) ScaleFaceDataX(bytes, source, faceDataOffset, indexCount / 3, widthScale);
                }
                if (translation is {} delta)
                {
                    if ((flags & 0x30000) != 0 || extraSetCount != 0)
                        throw new InvalidDataException($"{source}: changing placement requires a static model without skinning or morph targets.");
                    TranslateVectors(bytes, source, positionOffset, vertexCount, delta);
                    if ((flags & 0x40000) != 0) TranslateFaceData(bytes, source, faceDataOffset, indexCount / 3, delta);
                }

                var ranges = new List<SceneRange>();
                for (uint sub = 0; sub < subGroupCount; sub++)
                {
                    Require(bytes, source, cursor + SubGroupBytes, $"the material ranges of {label}");
                    uint firstIndex = U32(bytes, source, cursor);
                    uint rangeCount = U32(bytes, source, cursor + 4);
                    ushort materialIndex = U16(bytes, source, cursor + 8);
                    short extra = I16(bytes, source, cursor + 10);
                    cursor += SubGroupBytes + (extra > 0 ? extra * 2 : 0);
                    if (rangeCount != 0 && (long)firstIndex + rangeCount <= indexCount) ranges.Add(new SceneRange((int)firstIndex, (int)rangeCount, materialIndex));
                }
                Require(bytes, source, cursor, $"the material ranges of {label}");
                if (ranges.Count == 0 && indexCount > 0) ranges.Add(new SceneRange(0, (int)indexCount, 0));

                var indices = new ushort[indexCount];
                for (int i = 0; i < indices.Length; i++)
                {
                    indices[i] = U16(bytes, source, indexOffset + i * 2);
                    if (indices[i] >= vertexCount)
                        throw new InvalidDataException($"{source}: record {record} ({label}) index {i} is {indices[i]}, at or above the vertex count {vertexCount}.");
                }

                var positions = new Vector3[vertexCount];
                for (int v = 0; v < positions.Length; v++)
                {
                    positions[v] = new Vector3(
                        F32(bytes, source, positionOffset + v * 12),
                        F32(bytes, source, positionOffset + v * 12 + 4),
                        F32(bytes, source, positionOffset + v * 12 + 8));
                    if (!IsFinite(positions[v]))
                        throw new InvalidDataException($"{source}: record {record} ({label}) vertex {v} is not finite ({positions[v]}).");
                }

                Vector3[] normals;
                if (normalOffset >= 0) normals = ReadVectors3(bytes, source, normalOffset, positions.Length);
                else normals = FlatNormals(positions, indices);

                Vector3[]? tangents = tangentOffset >= 0 ? ReadVectors3(bytes, source, tangentOffset, positions.Length) : null;
                Vector3[]? binormals = binormalOffset >= 0 ? ReadVectors3(bytes, source, binormalOffset, positions.Length) : null;
                Vector2[]? uvs = null;
                if (uvOffset >= 0)
                {
                    uvs = new Vector2[positions.Length];
                    for (int v = 0; v < uvs.Length; v++)
                        uvs[v] = new Vector2(F32(bytes, source, uvOffset + v * 8), F32(bytes, source, uvOffset + v * 8 + 4));
                }

                // Draw groups are packed with no padding, so the cursor is already the record end.
                meshes.Add(new SceneMesh(label, positions, normals, tangents, binormals, uvs, indices, ranges.ToArray(), Bounds3.FromPoints(positions)));
            }
            offset = cursor;
        }

        var bounds = Bounds3.Empty;
        foreach (var mesh in meshes) bounds = bounds.Union(mesh.Bounds);
        return new SceneModel(signature, materialNames, meshes, bounds) {
            Origin = origin ?? Vector3.Zero, CanTranslateOrigin = canTranslate && origin is {} pivot && IsFinite(pivot)
        };
    }

    /// <summary>
    /// Area-weighted per-vertex normals accumulated from the triangles, exactly as the loader and
    /// app.js derive them when the file carries no normal stream. Vertices of degenerate triangles
    /// keep a zero normal rather than a NaN.
    /// </summary>
    internal static Vector3[] FlatNormals(Vector3[] positions, ushort[] indices)
    {
        var normals = new Vector3[positions.Length];
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = positions[indices[i]];
            var b = positions[indices[i + 1]];
            var c = positions[indices[i + 2]];
            var face = Vector3.Cross(b - a, c - a);
            if (!IsFinite(face)) continue;
            normals[indices[i]] += face;
            normals[indices[i + 1]] += face;
            normals[indices[i + 2]] += face;
        }
        for (int i = 0; i < normals.Length; i++)
        {
            float length = normals[i].Length();
            normals[i] = length > 0f ? normals[i] / length : Vector3.Zero;
        }
        return normals;
    }

    static Vector3[] ReadVectors3(byte[] bytes, string source, long offset, int count)
    {
        var values = new Vector3[count];
        for (int i = 0; i < count; i++)
            values[i] = new Vector3(
                F32(bytes, source, offset + i * 12),
                F32(bytes, source, offset + i * 12 + 4),
                F32(bytes, source, offset + i * 12 + 8));
        return values;
    }

    static string ReadSignature(byte[] bytes, string source)
    {
        string signature = Text(bytes, 0, 8);
        if (signature is not (FromObjSignature or NativeSignature))
            throw new InvalidDataException($"{source}: unknown NMF signature \"{signature}\"; expected \"{FromObjSignature}\" or \"{NativeSignature}\".");
        return signature;
    }

    /// <summary>NUL-terminated text of exactly <paramref name="max"/> bytes, decoded as Latin-1.</summary>
    internal static string Text(byte[] bytes, int offset, int max)
    {
        int end = offset;
        int limit = Math.Min(bytes.Length, offset + max);
        while (end < limit && bytes[end] != 0) end++;
        return end <= offset ? "" : Encoding.Latin1.GetString(bytes, offset, end - offset);
    }

    static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    static void WriteFloat(byte[] bytes, string source, long at, double value)
    {
        Need(bytes, source, at, 4);
        float stored = (float)value;
        if (!float.IsFinite(stored)) throw new InvalidDataException($"{source}: changing width would produce non-finite geometry.");
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan((int)at, 4), stored);
    }

    static void ScaleMatrixX(byte[] bytes, string source, long at, double factor, bool child)
    {
        for (int row = 0; row < 4; row++)
        for (int column = 0; column < 4; column++)
        {
            double multiplier = (column == 0 ? factor : 1) / (child && row == 0 ? factor : 1);
            if (multiplier != 1) WriteFloat(bytes, source, at + row * 16 + column * 4,
                F32(bytes, source, at + row * 16 + column * 4) * multiplier);
        }
    }

    static void ScalePositionX(byte[] bytes, string source, long at, uint count, double factor)
    {
        Require(bytes, source, at + (long)count * 12, "model width vectors");
        for (uint i = 0; i < count; i++, at += 12)
            WriteFloat(bytes, source, at, F32(bytes, source, at) * factor);
    }

    static Vector3 WidthDirection(byte[] bytes, string source, long at, double xScale)
    {
        if (at < 0) return Vector3.Zero;
        double x = F32(bytes, source, at) * xScale, y = F32(bytes, source, at + 4), z = F32(bytes, source, at + 8);
        double magnitude = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
        if (!double.IsFinite(magnitude)) throw new InvalidDataException($"{source}: changing width encountered a non-finite direction.");
        if (magnitude == 0) return Vector3.Zero;
        x /= magnitude; y /= magnitude; z /= magnitude;
        double length = Math.Sqrt(x * x + y * y + z * z);
        return new((float)(x / length), (float)(y / length), (float)(z / length));
    }

    static void WriteDirection(byte[] bytes, string source, long at, Vector3 value)
    {
        if (at < 0) return;
        WriteFloat(bytes, source, at, value.X);
        WriteFloat(bytes, source, at + 4, value.Y);
        WriteFloat(bytes, source, at + 8, value.Z);
    }

    static void ScaleFramesX(byte[] bytes, string source, long normals, long tangents, long binormals, uint count, double factor)
    {
        for (uint vertex = 0; vertex < count; vertex++)
        {
            long delta = (long)vertex * 12;
            long nAt = normals < 0 ? -1 : normals + delta, tAt = tangents < 0 ? -1 : tangents + delta, bAt = binormals < 0 ? -1 : binormals + delta;
            Vector3 normal = WidthDirection(bytes, source, nAt, 1 / factor);
            Vector3 tangent = WidthDirection(bytes, source, tAt, factor);
            Vector3 binormal = WidthDirection(bytes, source, bAt, factor);
            // Normals use inverse-transpose; tangents use the forward transform.
            // Restore an orthogonal tangent frame while retaining its handedness.
            if (normal != Vector3.Zero && tangent != Vector3.Zero)
            {
                Vector3 projected = tangent - normal * Vector3.Dot(normal, tangent);
                if (projected.LengthSquared() > 1e-20f)
                {
                    tangent = Vector3.Normalize(projected);
                    if (binormal != Vector3.Zero)
                    {
                        Vector3 cross = Vector3.Normalize(Vector3.Cross(normal, tangent));
                        binormal = Vector3.Dot(cross, binormal) < 0 ? -cross : cross;
                    }
                }
            }
            WriteDirection(bytes, source, nAt, normal);
            WriteDirection(bytes, source, tAt, tangent);
            WriteDirection(bytes, source, bAt, binormal);
        }
    }

    static void ScaleFaceDataX(byte[] bytes, string source, long at, uint triangleCount, double factor)
    {
        for (uint triangle = 0; triangle < triangleCount; triangle++, at += 16)
        {
            double x = F32(bytes, source, at) / factor, y = F32(bytes, source, at + 4), z = F32(bytes, source, at + 8);
            double magnitude = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
            if (!double.IsFinite(magnitude)) throw new InvalidDataException($"{source}: changing width encountered a non-finite face plane.");
            if (magnitude == 0) continue;
            double length = magnitude * Math.Sqrt((x / magnitude) * (x / magnitude) + (y / magnitude) * (y / magnitude) + (z / magnitude) * (z / magnitude));
            WriteDirection(bytes, source, at, WidthDirection(bytes, source, at, 1 / factor));
            WriteFloat(bytes, source, at + 12, F32(bytes, source, at + 12) / length);
        }
        ScalePositionX(bytes, source, at, checked(2 * triangleCount), factor);
    }

    static void TranslateInverseMatrix(byte[] bytes, string source, long at, Vector3 delta)
    {
        // Helper records carry the inverse world matrix after their header. For the
        // row-vector convention, inverse(world * T) = inverse(T) * inverse(world).
        for (int column = 0; column < 4; column++, at += 4)
        {
            double change = (double)delta.X * F32(bytes, source, at)
                + (double)delta.Y * F32(bytes, source, at + 16) + (double)delta.Z * F32(bytes, source, at + 32);
            AddFloat(bytes, source, at + 48, -change);
        }
    }

    static void TranslateVectors(byte[] bytes, string source, long at, uint count, Vector3 delta)
    {
        Require(bytes, source, at + (long)count * 12, "model placement vectors");
        for (uint i = 0; i < count; i++, at += 12)
        {
            AddFloat(bytes, source, at, delta.X);
            AddFloat(bytes, source, at + 4, delta.Y);
            AddFloat(bytes, source, at + 8, delta.Z);
        }
    }

    static void TranslateFaceData(byte[] bytes, string source, long at, uint triangleCount, Vector3 delta)
    {
        for (uint i = 0; i < triangleCount; i++, at += 16)
        {
            // n·p + d = 0, so translating p changes only d. Keep the authored winding.
            double shift = (double)F32(bytes, source, at) * delta.X +
                (double)F32(bytes, source, at + 4) * delta.Y + (double)F32(bytes, source, at + 8) * delta.Z;
            AddFloat(bytes, source, at + 12, -shift);
        }
        TranslateVectors(bytes, source, at, checked(2 * triangleCount), delta);
    }

    static void AddFloat(byte[] bytes, string source, long at, double delta)
    {
        if (delta == 0) return;
        var value = (float)(F32(bytes, source, at) + delta);
        if (!float.IsFinite(value)) throw new InvalidDataException($"{source}: model placement would produce non-finite geometry.");
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan((int)at, 4), value);
    }

    static void Require(byte[] bytes, string source, long end, string what)
    {
        if (end > bytes.Length || end < 0)
            throw new InvalidDataException($"{source}: {what} runs past the end of the file (offset 0x{end:X}, file is {bytes.Length} bytes).");
    }

    static uint U32(byte[] bytes, string source, long at)
    {
        Need(bytes, source, at, 4);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)at, 4));
    }

    static int I32(byte[] bytes, string source, long at)
    {
        Need(bytes, source, at, 4);
        return BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan((int)at, 4));
    }

    static ushort U16(byte[] bytes, string source, long at)
    {
        Need(bytes, source, at, 2);
        return BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan((int)at, 2));
    }

    static short I16(byte[] bytes, string source, long at)
    {
        Need(bytes, source, at, 2);
        return BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan((int)at, 2));
    }

    static float F32(byte[] bytes, string source, long at)
    {
        Need(bytes, source, at, 4);
        return BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan((int)at, 4));
    }

    static void Need(byte[] bytes, string source, long at, int count)
    {
        if (at < 0 || at + count > bytes.Length)
            throw new InvalidDataException($"{source}: a read of {count} bytes at offset 0x{at:X} runs past the end of the file ({bytes.Length} bytes).");
    }
}
