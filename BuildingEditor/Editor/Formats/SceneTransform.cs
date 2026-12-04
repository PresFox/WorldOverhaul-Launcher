using System.Numerics;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Formats;

/// <summary>
/// Model transforms for the editor's Mesh mode: rotate about the origin (right-handed, the
/// System.Numerics convention — the matrices below are the exact layouts
/// <c>Matrix4x4.CreateRotationX/Y/Z</c> produce, computed in double so multiples of 90° stay exact),
/// a uniform scale, and <see cref="Transform(SceneModel, Matrix4x4, int?)"/> for one mesh or the whole
/// model (the transform gizmo, UI-R19). Positions are transformed by the full matrix; normals by the
/// inverse transpose of its linear part and tangents / binormals by the linear part, both
/// re-normalised, so a rotation or a uniform scale leaves those frames as they were and a non-uniform
/// scale keeps the normals perpendicular to the surface.
/// </summary>
public static class SceneTransform
{
    /// <summary>A rotation axis; the mesh's own axes, not world screen directions.</summary>
    public enum Axis { X, Y, Z }

    /// <summary>Rotates the whole model about the origin by <paramref name="degrees"/> around
    /// <paramref name="axis"/> (right-handed): +90° about Y maps (x, y, z) to (z, y, -x).</summary>
    public static SceneModel Rotate(SceneModel model, Axis axis, double degrees) =>
        Transform(model, RotationMatrix(axis, degrees));

    /// <summary>Scales the whole model about the origin by <paramref name="factor"/>, which must be
    /// finite and greater than zero. A uniform scale leaves the normal / tangent / binormal
    /// directions unchanged.</summary>
    public static SceneModel Scale(SceneModel model, double factor)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!double.IsFinite(factor) || factor <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "The scale factor must be finite and greater than zero.");
        return Transform(model, Matrix4x4.CreateScale((float)factor));
    }

    /// <summary>Applies <paramref name="matrix"/> to every mesh of the model; see
    /// <see cref="Transform(SceneModel, Matrix4x4, int?)"/>.</summary>
    public static SceneModel Transform(SceneModel model, Matrix4x4 matrix) => Transform(model, matrix, null);

    /// <summary>Applies <paramref name="matrix"/> to the model: positions by the full matrix, normals
    /// by the inverse transpose of its linear 3x3 and tangents / binormals by that linear part, all
    /// re-normalised. With <paramref name="meshIndex"/> given only that mesh is transformed and every
    /// other one passes through by reference (the gizmo's node edits); null transforms them all. UVs,
    /// indices, ranges, names and material names pass through; the transformed meshes' bounds and the
    /// model bounds are recomputed.</summary>
    public static SceneModel Transform(SceneModel model, Matrix4x4 matrix, int? meshIndex)
    {
        ArgumentNullException.ThrowIfNull(model);

        // The affine part in double (row-vector convention, matching Vector3.Transform).
        double a11 = matrix.M11, a12 = matrix.M12, a13 = matrix.M13, t1 = matrix.M41;
        double a21 = matrix.M21, a22 = matrix.M22, a23 = matrix.M23, t2 = matrix.M42;
        double a31 = matrix.M31, a32 = matrix.M32, a33 = matrix.M33, t3 = matrix.M43;

        // Normals: the inverse transpose of the linear 3x3, so a non-uniform scale keeps them
        // perpendicular to the surface. A rotation is its own inverse transpose and a uniform scale
        // only changes the length, which the re-normalisation drops, so both give exactly the result
        // the column-normalised rotation part used to give. A singular linear part (a zero scale) has
        // no inverse: it falls back to that older rule rather than throwing.
        (double n11, double n12, double n13, double n21, double n22, double n23, double n31, double n32, double n33) =
            NormalMatrix(a11, a12, a13, a21, a22, a23, a31, a32, a33);

        var meshes = new SceneMesh[model.Meshes.Count];
        for (int i = 0; i < meshes.Length; i++)
        {
            if (meshIndex is int only && only != i)
            {
                meshes[i] = model.Meshes[i];   // untouched nodes pass through by reference
                continue;
            }
            var mesh = model.Meshes[i];
            var positions = new Vector3[mesh.Positions.Length];
            for (int v = 0; v < positions.Length; v++)
            {
                var p = mesh.Positions[v];
                positions[v] = SnapVector(
                    a11 * p.X + a21 * p.Y + a31 * p.Z + t1,
                    a12 * p.X + a22 * p.Y + a32 * p.Z + t2,
                    a13 * p.X + a23 * p.Y + a33 * p.Z + t3);
            }

            var normals = TransformUnit(mesh.Normals, n11, n12, n13, n21, n22, n23, n31, n32, n33);
            var tangents = mesh.Tangents == null ? null : TransformUnit(mesh.Tangents, a11, a12, a13, a21, a22, a23, a31, a32, a33);
            var binormals = mesh.Binormals == null ? null : TransformUnit(mesh.Binormals, a11, a12, a13, a21, a22, a23, a31, a32, a33);
            meshes[i] = mesh with
            {
                Positions = positions,
                Normals = normals,
                Tangents = tangents,
                Binormals = binormals,
                Bounds = Bounds3.FromPoints(positions),
            };
        }

        var bounds = Bounds3.Empty;
        foreach (var mesh in meshes) bounds = bounds.Union(mesh.Bounds);
        return new SceneModel(model.Signature, model.MaterialNames, meshes, bounds);
    }

    static Matrix4x4 RotationMatrix(Axis axis, double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        double c = Snap(Math.Cos(radians));
        double s = Snap(Math.Sin(radians));
        float cf = (float)c, sf = (float)s;
        return axis switch
        {
            Axis.X => new Matrix4x4(1f, 0f, 0f, 0f, 0f, cf, sf, 0f, 0f, -sf, cf, 0f, 0f, 0f, 0f, 1f),
            Axis.Y => new Matrix4x4(cf, 0f, -sf, 0f, 0f, 1f, 0f, 0f, sf, 0f, cf, 0f, 0f, 0f, 0f, 1f),
            _ => new Matrix4x4(cf, sf, 0f, 0f, -sf, cf, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f),
        };
    }

    static Vector3[] TransformUnit(Vector3[] vectors, double r11, double r12, double r13, double r21, double r22, double r23, double r31, double r32, double r33)
    {
        var result = new Vector3[vectors.Length];
        for (int i = 0; i < vectors.Length; i++)
        {
            var v = vectors[i];
            double x = r11 * v.X + r21 * v.Y + r31 * v.Z;
            double y = r12 * v.X + r22 * v.Y + r32 * v.Z;
            double z = r13 * v.X + r23 * v.Y + r33 * v.Z;
            double length = Math.Sqrt(x * x + y * y + z * z);
            result[i] = length < 1e-12 ? Vector3.Zero : SnapVector(x / length, y / length, z / length);
        }
        return result;
    }

    /// <summary>The matrix normals are transformed by: the inverse transpose of the linear 3x3, in the
    /// same row-vector layout the positions use. A singular linear part falls back to the linear part
    /// with each column re-normalised (the pre-UI-R19 rule).</summary>
    static (double, double, double, double, double, double, double, double, double) NormalMatrix(
        double a11, double a12, double a13, double a21, double a22, double a23, double a31, double a32, double a33)
    {
        double c11 = a22 * a33 - a23 * a32;
        double c12 = a13 * a32 - a12 * a33;
        double c13 = a12 * a23 - a13 * a22;
        double c21 = a23 * a31 - a21 * a33;
        double c22 = a11 * a33 - a13 * a31;
        double c23 = a13 * a21 - a11 * a23;
        double c31 = a21 * a32 - a22 * a31;
        double c32 = a12 * a31 - a11 * a32;
        double c33 = a11 * a22 - a12 * a21;
        double determinant = a11 * c11 + a12 * c21 + a13 * c31;
        if (!double.IsFinite(determinant) || Math.Abs(determinant) < 1e-12)
        {
            (double r11, double r21, double r31) = NormalizeColumn(a11, a21, a31);
            (double r12, double r22, double r32) = NormalizeColumn(a12, a22, a32);
            (double r13, double r23, double r33) = NormalizeColumn(a13, a23, a33);
            return (r11, r12, r13, r21, r22, r23, r31, r32, r33);
        }
        double inverse = 1.0 / determinant;
        // The inverse is the adjugate over the determinant; transposing it swaps the off-diagonals.
        return (c11 * inverse, c21 * inverse, c31 * inverse,
                c12 * inverse, c22 * inverse, c32 * inverse,
                c13 * inverse, c23 * inverse, c33 * inverse);
    }

    static (double X, double Y, double Z) NormalizeColumn(double x, double y, double z)
    {
        double length = Math.Sqrt(x * x + y * y + z * z);
        if (length < 1e-12) return (1.0, 0.0, 0.0);
        return (x / length, y / length, z / length);
    }

    static Vector3 SnapVector(double x, double y, double z) => new(Snap(x), Snap(y), Snap(z));

    /// <summary>Snaps a component to zero when its magnitude is below 1e-9, so multiples of 90° keep
    /// their exact permutation and four +90° turns reproduce the input exactly.</summary>
    static float Snap(double value) => (float)(Math.Abs(value) < 1e-9 ? 0.0 : value);
}
