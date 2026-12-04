using System.Numerics;
using System.Runtime.CompilerServices;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// How far the model, and each of its nodes, has been turned away from the orientation of the file on
/// disk (UI-R20 Design 7, the user's correction of 2026-09-24: the transform panel's rotation fields
/// are ABSOLUTE, not a running total of the turns applied).
/// <para>
/// The orientation is kept in a side table keyed by <see cref="SceneModel"/> and
/// <see cref="SceneMesh"/> INSTANCES, never by value: a missing key is the identity, which is what the
/// loaded model, the saved model and every untouched node are. Because
/// <c>SceneTransform.Transform</c> builds new instances for the meshes it transforms and passes the
/// others through by reference, an undo, a redo or a <c>ResetModel</c> restores the right orientation
/// on its own — the instance they put back carries its own entry (or none). Nothing here is reset by
/// a target change, a toggle or an undo; only a save clears it, because the file then holds the turn.
/// </para>
/// <para>
/// The table is a <see cref="ConditionalWeakTable{TKey,TValue}"/>, so an instance that falls out of the
/// history takes its entry with it and nothing is leaked.
/// </para>
/// </summary>
internal static class ModelOrientation
{
    /// <summary>Below this the quaternion's vector part reads as no rotation at all.</summary>
    const float IdentityEpsilon = 1e-6f;

    /// <summary>|sin| of the SECOND shown turn (the one about the depth axis) at or above this is the
    /// gimbal case: the first and third turns coincide, and the rule is first = 0 with the third
    /// taking the whole turn.</summary>
    const float GimbalLimit = 0.999999f;

    static readonly ConditionalWeakTable<object, StrongBox<Quaternion>> Table = new();

    /// <summary>The orientation recorded for a model or a mesh instance; the identity when it carries
    /// none, which is what "as the file has it" means.</summary>
    public static Quaternion Of(object? key) =>
        key != null && Table.TryGetValue(key, out var box) ? box.Value : Quaternion.Identity;

    /// <summary>Records an instance's orientation. The identity is stored as no entry at all, so the
    /// table only ever holds what actually differs from the file.</summary>
    public static void Set(object key, Quaternion orientation)
    {
        ArgumentNullException.ThrowIfNull(key);
        var value = Normalise(orientation);
        if (IsIdentity(value))
        {
            Table.Remove(key);
            return;
        }
        if (Table.TryGetValue(key, out var box)) box.Value = value;
        else Table.Add(key, new StrongBox<Quaternion>(value));
    }

    /// <summary>
    /// Carries the orientation from the model a transform started on to the one it produced.
    /// <paramref name="rotation"/> is the transform's own rotation — the identity for a move or a
    /// scale. A whole-model transform (<paramref name="meshIndex"/> null) turns the model and every
    /// node; a node transform turns that node alone and leaves the model's own orientation as it was,
    /// the other nodes keeping their instances and so their entries.
    /// </summary>
    public static void Carry(SceneModel before, SceneModel after, int? meshIndex, Quaternion rotation)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (ReferenceEquals(before, after)) return;
        if (meshIndex is not int index)
        {
            Set(after, Quaternion.Concatenate(Of(before), rotation));
            int shared = Math.Min(before.Meshes.Count, after.Meshes.Count);
            for (int i = 0; i < shared; i++)
            {
                if (ReferenceEquals(before.Meshes[i], after.Meshes[i])) continue;
                Set(after.Meshes[i], Quaternion.Concatenate(Of(before.Meshes[i]), rotation));
            }
            return;
        }
        Set(after, Of(before));
        if (index < 0 || index >= after.Meshes.Count || index >= before.Meshes.Count) return;
        if (ReferenceEquals(before.Meshes[index], after.Meshes[index])) return;
        Set(after.Meshes[index], Quaternion.Concatenate(Of(before.Meshes[index]), rotation));
    }

    /// <summary>Drops a saved model's entries and its nodes': the file now holds the turn, so the
    /// orientation relative to it is the identity again.</summary>
    public static void Forget(SceneModel model)
    {
        if (model == null) return;
        Table.Remove(model);
        foreach (var mesh in model.Meshes) Table.Remove(mesh);
    }

    /// <summary>
    /// The quaternion of an Euler triple in DEGREES, given in the SHOWN (Blender-style) order the
    /// transform panel uses since UI-R21 — X across, Y depth, <b>Z up, applied LAST</b> (the user's
    /// request of 2026-09-24: "Make up the last of the three coordinates"). The shown axes map onto the
    /// file's like this: shown X is file X, shown Y is file Z (depth) and shown Z is file Y (up), so the
    /// product is <c>Concatenate(Concatenate(R_fileX(x), R_fileZ(y)), R_fileY(z))</c> — Blender's XYZ
    /// order read in Blender's own frame. <c>Vector3.Transform</c> and the editor's row-vector matrices
    /// see the same turn.
    /// </summary>
    public static Quaternion FromEuler(Vector3 shownDegrees)
    {
        var x = Quaternion.CreateFromAxisAngle(Vector3.UnitX, Radians(shownDegrees.X));
        var y = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Radians(shownDegrees.Y));
        var z = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Radians(shownDegrees.Z));
        return Normalise(Quaternion.Concatenate(Quaternion.Concatenate(x, y), z));
    }

    /// <summary>
    /// The exact inverse of <see cref="FromEuler"/>, in degrees and in the same shown order. A
    /// single-axis turn comes back on its own axis. The gimbal case is a building rolled ±90° about the
    /// DEPTH axis (the second shown turn), not the common quarter turn about the vertical: there the
    /// first and third turns are the same rotation, and the rule is first = 0 with the third taking the
    /// whole of it — so the triple that comes back may differ from the one that went in while standing
    /// for exactly the same orientation.
    /// </summary>
    public static Vector3 ToEuler(Quaternion orientation)
    {
        var m = Matrix4x4.CreateFromQuaternion(Normalise(orientation));
        // Derivation. m is the row-vector product A = Rx(a) * Rz(b) * Ry(c) with a / b / c the shown
        // triple, and System.Numerics' rotations are
        //   Rx = [1,0,0; 0,ca,sa; 0,-sa,ca]   Rz = [cb,sb,0; -sb,cb,0; 0,0,1]
        //   Ry = [cc,0,-sc; 0,1,0; sc,0,cc]
        // Multiplying out:
        //   M11 = cb·cc            M12 = sb              M13 = -cb·sc
        //   M21 = sa·sc - ca·sb·cc M22 = ca·cb           M23 = ca·sb·sc + sa·cc
        //   M31 = sa·sb·cc + ca·sc M32 = -sa·cb          M33 = ca·cc - sa·sb·sc
        // So b = asin(M12); away from the gimbal M32 / M22 = -tan a and M13 / M11 = -tan c. At
        // |sin b| = 1 the matrix depends only on a ± c (the sign following sb), so putting a = 0 makes
        // c = atan2(M31, M33) carry the whole turn, for either sign of sb.
        float sinB = Math.Clamp(m.M12, -1f, 1f);
        float b = MathF.Asin(sinB);
        float a, c;
        if (MathF.Abs(sinB) < GimbalLimit)
        {
            a = MathF.Atan2(-m.M32, m.M22);
            c = MathF.Atan2(-m.M13, m.M11);
        }
        else
        {
            a = 0f;
            c = MathF.Atan2(m.M31, m.M33);
        }
        return new Vector3(Degrees(a), Degrees(b), Degrees(c));
    }

    /// <summary>The rotation that takes <paramref name="from"/> to <paramref name="to"/>, so that
    /// <c>Concatenate(from, delta) == to</c>.</summary>
    public static Quaternion Delta(Quaternion from, Quaternion to) =>
        Normalise(Quaternion.Concatenate(Quaternion.Inverse(Normalise(from)), Normalise(to)));

    /// <summary>A rotation about <paramref name="pivot"/> as the editor's row-vector matrix.</summary>
    public static Matrix4x4 MatrixAbout(Vector3 pivot, Quaternion rotation) =>
        Matrix4x4.CreateTranslation(-pivot)
        * Matrix4x4.CreateFromQuaternion(Normalise(rotation))
        * Matrix4x4.CreateTranslation(pivot);

    static bool IsIdentity(Quaternion q) =>
        MathF.Abs(q.X) <= IdentityEpsilon && MathF.Abs(q.Y) <= IdentityEpsilon && MathF.Abs(q.Z) <= IdentityEpsilon;

    static Quaternion Normalise(Quaternion q)
    {
        float length = q.Length();
        return !float.IsFinite(length) || length <= 1e-9f ? Quaternion.Identity : Quaternion.Normalize(q);
    }

    static float Radians(float degrees) => degrees * MathF.PI / 180f;

    static float Degrees(float radians) => radians * 180f / MathF.PI;
}
