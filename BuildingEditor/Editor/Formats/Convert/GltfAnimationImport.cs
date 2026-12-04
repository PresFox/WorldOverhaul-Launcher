using System.Numerics;
using SharpGLTF.Schema2;

namespace WorldOverhaul.BuildingEditor.Formats.Convert;

public sealed record GltfAnimationClip(int Index, string Name, double DurationSeconds,
    IReadOnlyList<string> UnsupportedReasons)
{
    public bool IsSupported => UnsupportedReasons.Count == 0;
}

public sealed class GltfAnimationSource
{
    public IReadOnlyList<GltfAnimationClip> Clips { get; }
    public IReadOnlyList<NativeBone> Bones { get; }
    public IReadOnlyDictionary<ObjMesh, NativeMeshSkin> MeshBindings { get; }
    internal ModelRoot Model { get; }
    internal IReadOnlyList<Node> TrackNodes { get; }

    internal GltfAnimationSource(ModelRoot model, IReadOnlyList<GltfAnimationClip> clips,
        IReadOnlyList<NativeBone> bones, IReadOnlyDictionary<ObjMesh, NativeMeshSkin> skins,
        IReadOnlyList<Node> trackNodes)
    { Model = model; Clips = clips; Bones = bones; MeshBindings = skins; TrackNodes = trackNodes; }
}

/// <summary>Converts glTF global TRS transforms to native named matrix tracks. Geometry stays in
/// reader-baked world space. A skin's native inverse bind is inverse(meshWorld) * glTF inverseBind,
/// so the native palette produces exactly pLocal * glTF inverseBind * animatedJointWorld.</summary>
public static class GltfAnimationImport
{
    public static GltfAnimationSource Inspect(ModelRoot model, ObjModel geometry,
        IReadOnlyDictionary<ObjMesh, (Node Node, MeshPrimitive Primitive)> bindings)
    {
        var bones = new List<NativeBone>();
        var nodes = new List<Node>();
        var skins = new Dictionary<ObjMesh, NativeMeshSkin>();
        var globalReasons = new List<string>();
        var nodeBones = new Dictionary<Node, int[]>();

        int AddBone(Node node, Matrix4x4 inverseBind)
        {
            if (!IsFinite(inverseBind) || !Matrix4x4.Invert(inverseBind, out var bind) || !IsFinite(bind))
                throw new InvalidDataException($"Node {node.Name} has a nonfinite or singular bind matrix.");
            // Prefix contains a unique index. Sanitizing/truncating the source suffix cannot collide.
            string suffix = new string((node.Name ?? "node").Select(c => c is >= ' ' and <= '~' ? c : '_').ToArray());
            string name = $"b{bones.Count:D5}_{suffix}";
            if (name.Length > 63) name = name[..63];
            bones.Add(new NativeBone(name, bind, inverseBind)); nodes.Add(node);
            return bones.Count - 1;
        }

        foreach (var mesh in geometry.Meshes)
        {
            try
            {
                if (!bindings.TryGetValue(mesh, out var binding))
                    throw new InvalidDataException($"Missing glTF source binding for {mesh.Name}.");
                var (node, primitive) = binding;
                if (node.MorphWeights.Any(w => w != 0))
                    throw new InvalidDataException($"{mesh.Name}: nonzero base morph weights are not supported.");
                if (!IsFinite(node.WorldMatrix) || !Matrix4x4.Invert(node.WorldMatrix, out var inverseMesh) || !IsFinite(inverseMesh))
                    throw new InvalidDataException($"{mesh.Name}: singular mesh transform.");
                if (!nodeBones.TryGetValue(node, out var boneIndices))
                {
                    if (node.Skin == null) boneIndices = new[] { AddBone(node, inverseMesh) };
                    else
                    {
                        var joints = node.Skin.Joints.ToArray();
                        var inverseBinds = node.Skin.InverseBindMatrices.ToArray();
                        boneIndices = new int[joints.Length];
                        for (int j = 0; j < joints.Length; j++)
                            boneIndices[j] = AddBone(joints[j], inverseMesh * inverseBinds[j]);
                    }
                    nodeBones.Add(node, boneIndices);
                }
                var vertices = new NativeInfluence[mesh.Positions.Count][];
                if (node.Skin == null)
                {
                    if (primitive.VertexAccessors.Keys.Any(k => k.StartsWith("JOINTS_", StringComparison.Ordinal)))
                        throw new InvalidDataException($"{mesh.Name}: joint streams have no skin.");
                    for (int i = 0; i < vertices.Length; i++) vertices[i] = new[] { new NativeInfluence(boneIndices[0], 1) };
                }
                else
                {
                    var sets = primitive.VertexAccessors.Keys.Where(k => k.StartsWith("JOINTS_", StringComparison.Ordinal)).Order().ToArray();
                    if (sets.Length == 0) throw new InvalidDataException($"{mesh.Name}: skin has no JOINTS stream.");
                    if (primitive.VertexAccessors.Keys.Any(k => k.StartsWith("WEIGHTS_", StringComparison.Ordinal)
                        && !primitive.VertexAccessors.ContainsKey("JOINTS_" + k[8..])))
                        throw new InvalidDataException($"{mesh.Name}: weight stream has no matching joints.");
                    var influences = Enumerable.Range(0, vertices.Length).Select(_ => new Dictionary<int, float>()).ToArray();
                    foreach (string key in sets)
                    {
                        string weightKey = "WEIGHTS_" + key[7..];
                        if (!primitive.VertexAccessors.TryGetValue(weightKey, out var weightAccessor))
                            throw new InvalidDataException($"{mesh.Name}: {key} has no matching weights.");
                        var joints = primitive.VertexAccessors[key].AsVector4Array();
                        var weights = weightAccessor.AsVector4Array();
                        if (joints.Count != vertices.Length || weights.Count != vertices.Length)
                            throw new InvalidDataException($"{mesh.Name}: skin streams differ from the vertex count.");
                        for (int i = 0; i < vertices.Length; i++)
                        {
                            float[] js = { joints[i].X, joints[i].Y, joints[i].Z, joints[i].W };
                            float[] ws = { weights[i].X, weights[i].Y, weights[i].Z, weights[i].W };
                            for (int s = 0; s < 4; s++)
                            {
                                if (!float.IsFinite(ws[s]) || ws[s] < 0) throw new InvalidDataException($"{mesh.Name}: invalid skin weight.");
                                if (ws[s] == 0) continue;
                                int joint = (int)js[s];
                                if (js[s] != joint || joint < 0 || joint >= boneIndices.Length)
                                    throw new InvalidDataException($"{mesh.Name}: invalid joint index.");
                                int bone = boneIndices[joint];
                                influences[i][bone] = influences[i].GetValueOrDefault(bone) + ws[s];
                            }
                        }
                    }
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        if (influences[i].Count is < 1 or > 4)
                            throw new InvalidDataException($"{mesh.Name}: vertex {i} has {influences[i].Count} influences; native skinning requires 1–4 (no weights were dropped).");
                        vertices[i] = influences[i].OrderByDescending(v => v.Value).Select(v => new NativeInfluence(v.Key, v.Value)).ToArray();
                    }
                }
                skins.Add(mesh, new NativeMeshSkin(vertices));
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidOperationException)
            { globalReasons.Add(ex.Message); }
        }
        if (bones.Count > ushort.MaxValue) globalReasons.Add("Too many native transform nodes.");
        var affectingNodes = new HashSet<Node>();
        foreach (var trackNode in nodes)
            for (Node? ancestor = trackNode; ancestor != null; ancestor = ancestor.VisualParent)
                affectingNodes.Add(ancestor);
        var clips = new List<GltfAnimationClip>();
        for (int i = 0; i < model.LogicalAnimations.Count; i++)
        {
            var animation = model.LogicalAnimations[i];
            var reasons = new List<string>(globalReasons);
            foreach (var channel in animation.Channels)
            {
                if (channel.TargetNode == null || channel.TargetNodePath is not (PropertyPath.translation or PropertyPath.rotation or PropertyPath.scale))
                    reasons.Add($"Channel {channel.LogicalIndex}: {channel.TargetNodePath} animation is unsupported; only node translation, rotation and scale can become NAF tracks.");
                else if (!affectingNodes.Contains(channel.TargetNode))
                    reasons.Add($"Channel {channel.LogicalIndex}: node {channel.TargetNode.Name} does not drive any imported mesh or joint; this channel cannot be represented in the native model.");
            }
            if (!float.IsFinite(animation.Duration) || animation.Duration <= 0) reasons.Add("Clip must have a finite, positive duration.");
            if (animation.Channels.Count == 0) reasons.Add("Clip has no channels.");
            if (bones.Count == 0) reasons.Add("Clip has no imported geometry to bind.");
            clips.Add(new GltfAnimationClip(i, string.IsNullOrWhiteSpace(animation.Name) ? $"Animation {i + 1}" : animation.Name,
                animation.Duration, reasons.Distinct().ToArray()));
        }
        return new GltfAnimationSource(model, clips, bones, skins, nodes);
    }

    public static byte[] Sample(GltfAnimationSource source, int clipIndex, int framesPerSecond = 30,
        CancellationToken cancellationToken = default)
    {
        if (framesPerSecond is < 1 or > 240) throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        var clip = source.Clips.Single(c => c.Index == clipIndex);
        if (!clip.IsSupported) throw new InvalidDataException($"{clip.Name}: {string.Join("; ", clip.UnsupportedReasons)}");
        // Include the final pose and uniformly sample the actual source clock; no implicit loop is added.
        double sampleCount = Math.Ceiling(clip.DurationSeconds * framesPerSecond) + 1;
        if (sampleCount > 1_000_000 || sampleCount * source.Bones.Count * 64 > 256 * 1024 * 1024)
            throw new InvalidDataException("Sampled animation exceeds the 256 MiB / one-million-frame import limit.");
        int count = (int)sampleCount;
        var animation = source.Model.LogicalAnimations[clipIndex];
        var tracks = new List<NativeAnimationTrack>();
        for (int b = 0; b < source.Bones.Count; b++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frames = new Matrix4x4[count];
            for (int f = 0; f < count; f++)
            {
                if ((f & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
                frames[f] = source.TrackNodes[b].GetWorldMatrix(animation, (float)Math.Min((double)f / framesPerSecond, clip.DurationSeconds));
            }
            tracks.Add(new NativeAnimationTrack(source.Bones[b].Name, frames));
        }
        return NafWriter.Write(tracks, framesPerSecond);
    }

    static bool IsFinite(Matrix4x4 m) =>
        float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) && float.IsFinite(m.M14) &&
        float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) && float.IsFinite(m.M24) &&
        float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) && float.IsFinite(m.M34) &&
        float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43) && float.IsFinite(m.M44);
}
