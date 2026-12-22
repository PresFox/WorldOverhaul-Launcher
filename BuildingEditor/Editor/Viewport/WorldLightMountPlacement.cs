using System.Numerics;
using Avalonia;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Viewport;

internal static class WorldLightMountPlacement
{
    const float Radians = MathF.PI / 180f;
    const float PlaneTolerance = .001f; // metres
    const float EdgeTolerance = .00002f; // avoid hairline cracks between separately exported triangles
    const string InvalidBase = "This fixture has no flat mounting base.";
    const string NeedsGround = "A free-standing lamp needs dry land or a level yard at ground height.";
    internal enum Target { None, Building, CheckGround }

    internal static bool Fits(BuildingViewport view, WorldLightFixture fixture, WorldLightEra era,
        Vector3 position, Vector3 rotation, out string error)
    {
        // Validate the authored pose against the building itself, independent of temporary viewport cuts.
        if (view.Scene is not { Meshes.Count: > 0 } scene)
        {
            error = "Load a building model before placing a fixture.";
            return false;
        }
        // A replacement pole must go through the terrain check too.
        if (fixture.Surface == WorldLightSurface.Ground)
        {
            error = NeedsGround;
            return false;
        }
        if (!WorldLightMountFootprint.TryGet(fixture, era, out var hull, out var normal, out error)) return false;
        return Fits(scene, hull, normal, position, rotation, out error);
    }

    internal static bool Fits(BuildingScene scene, Vector3[] hull, Vector3 mountNormal, Vector3 position, Vector3 rotation) =>
        Fits(scene, hull, mountNormal, position, rotation, out _);

    internal static bool Fits(BuildingScene scene, Vector3[] hull, Vector3 mountNormal, Vector3 position, Vector3 rotation, out string error)
    {
        if (hull.Length is 0 or 2 || !float.IsFinite(position.LengthSquared()) || !float.IsFinite(rotation.LengthSquared()))
        {
            error = hull.Length is 0 or 2 ? InvalidBase : "The fixture position or rotation is invalid.";
            return false;
        }
        var pose = MountRotation(rotation);
        return Supported(scene, position, pose, hull, mountNormal, Vector3.TransformNormal(mountNormal, pose), float.PositiveInfinity, out error);
    }

    internal static bool TryPlace(BuildingViewport view, Point pointer, WorldLightFixture fixture, WorldLightEra era,
        Vector3 startingRotation, out Vector3 position, out Vector3 rotation, out string error) =>
        TryPlace(view, pointer, fixture, era, startingRotation, out position, out rotation, out error, out _);

    internal static bool TryPlace(BuildingViewport view, Point pointer, WorldLightFixture fixture, WorldLightEra era,
        Vector3 startingRotation, out Vector3 position, out Vector3 rotation, out string error, out Target target,
        float twist = 0)
    {
        position = default;
        rotation = startingRotation;
        target = Target.None;
        if (view.VisibleScene is not { } scene || scene != view.Scene)
        {
            error = "Load a building first.";
            return false;
        }
        if (!WorldLightMountFootprint.TryGet(fixture, era, out var hull, out var normal, out error)) return false;
        if (!view.TryPick(pointer, out var hit))
        {
            target = Target.CheckGround;
            error = "No dry ground here. Point at a wall, roof or dry land.";
            return false;
        }
        target = Target.Building;
        if (fixture.Surface == WorldLightSurface.Ground)
        {
            // A pole must stay upright even on sloping terrain. Only near-level
            // building faces can be yards; check their ground height asynchronously.
            Align(startingRotation, normal, Vector3.UnitY, out rotation, twist);
            position = hit.Point - Vector3.TransformNormal(hull[0], MountRotation(rotation));
            if (FaceNormal(hit, view.PickRay(pointer).Direction).Y >= .94f) target = Target.CheckGround;
            error = NeedsGround;
            return false;
        }
        return TryFit(scene, hit, view.PickRay(pointer).Direction, view.CutHeight, hull, normal, startingRotation,
            out position, out rotation, out error, twist, fixture.GetVariant(era)!.MountPoint);
    }

    internal static async Task<(Vector3 Position, Vector3 Rotation, bool Supported)?> GroundMountAsync(BuildingViewport view,
        Ray ray, WorldLightFixture fixture, WorldLightEra era, Vector3 startingRotation, CancellationToken token,
        float twist = 0)
    {
        if (view.GameRenderer is not { } renderer ||
            !WorldLightMountFootprint.TryGet(fixture, era, out var hull, out var normal, out _)) return null;
        var foot = fixture.GetVariant(era)!.MountPoint;
        bool upright = fixture.Surface == WorldLightSurface.Ground;
        if (upright && view.Scene is { } scene && scene.Pick(ray, view.CutHeight, out _, out _, out float distance))
        {
            var yard = ray.At(distance);
            var below = await renderer.PickGroundAsync(new Ray(yard + Vector3.UnitY, -Vector3.UnitY), 0, token);
            bool atGrade = below is { } land && yard.Y - land.Point.Y is >= -.001f and <= 1f;
            var pose = Align(startingRotation, normal, Vector3.UnitY, out var standing, twist);
            return (yard - Vector3.TransformNormal(foot, pose), standing, atGrade);
        }
        float radius = MathF.Sqrt(hull.Max(v => Vector3.DistanceSquared(v, foot)));
        var contact = await renderer.PickGroundAsync(ray, radius, token);
        // A centre hit can anchor the preview even if the full base straddles a ridge.
        bool supported = contact != null;
        if (contact == null && radius > 0) contact = await renderer.PickGroundAsync(ray, 0, token);
        if (contact is not { } ground || view.ToScreen(ground.Point) == null) return null;
        var aligned = Align(startingRotation, normal, upright ? Vector3.UnitY : ground.Normal, out var rotation, twist);
        return (ground.Point - Vector3.TransformNormal(foot, aligned), rotation, supported);
    }

    // Terrain placement validates a circle enclosing every orientation of the base.
    // Check that same circle at the saved mount, allowing for millimetre rounding.
    internal static async Task<bool> OnGroundAsync(BuildingViewport view, WorldLightLamp lamp,
        Vector3[] hull, Vector3 normal)
    {
        if (view.GameRenderer is not { } renderer) return false;
        var ray = new Ray(lamp.Position + Vector3.UnitY, -Vector3.UnitY);
        float radius = MathF.Sqrt(hull.Max(v => v.LengthSquared()));
        var contact = await renderer.PickGroundAsync(ray, radius, CancellationToken.None);
        return contact is { } ground && Vector3.DistanceSquared(ground.Point, lamp.Position) <= .002f * .002f &&
            Vector3.Dot(ground.Normal, Vector3.TransformNormal(normal, MountRotation(lamp.Rotation))) >= .999f;
    }

    static Vector3 FaceNormal(PickResult hit, Vector3 rayDirection)
    {
        var mesh = hit.Mesh.Mesh;
        int i = hit.Triangle * 3;
        var a = mesh.Positions[mesh.Indices[i]];
        var b = mesh.Positions[mesh.Indices[i + 1]];
        var c = mesh.Positions[mesh.Indices[i + 2]];
        // Use the physical face rather than its interpolated shading normals. NMF winding can vary.
        var normal = Vector3.Cross(b - a, c - a);
        if (normal.LengthSquared() < 1e-20f) return Vector3.Zero;
        normal = Vector3.Normalize(normal);
        return Vector3.Dot(normal, rayDirection) > 0 ? -normal : normal;
    }

    internal static bool TryFit(BuildingScene scene, PickResult hit, Vector3 rayDirection, float cutHeight,
        Vector3[] hull, Vector3 mountNormal, Vector3 startingRotation,
        out Vector3 position, out Vector3 rotation, out string error, float twist = 0, Vector3 mountPoint = default)
    {
        position = hit.Point;
        rotation = startingRotation;
        var normal = FaceNormal(hit, rayDirection);
        if (hull.Length is 0 or 2 || normal == Vector3.Zero)
        {
            error = hull.Length is 0 or 2 ? InvalidBase : "This face is too small to orient the light.";
            return false;
        }
        var pose = Align(startingRotation, mountNormal, normal, out rotation, twist);
        position -= Vector3.TransformNormal(mountPoint, pose);
        if (hull.Length == 1) { error = ""; return true; } // A bare bulb needs just the point we picked.
        return Supported(scene, position, pose, hull, mountNormal, normal, cutHeight, out error);
    }

    static bool Supported(BuildingScene scene, Vector3 position, Matrix4x4 pose, Vector3[] hull,
        Vector3 mountNormal, Vector3 normal, float cutHeight, out string error)
    {
        if (hull.Length == 1)
        {
            var contact = position + Vector3.TransformNormal(hull[0], pose);
            var ray = new Ray(contact + normal * (2 * PlaneTolerance), -normal);
            bool touches = scene.Pick(ray, cutHeight, out _, out _, out float distance) &&
                Math.Abs(distance - 2 * PlaneTolerance) <= PlaneTolerance;
            error = touches ? "" : "The light must touch a surface.";
            return touches;
        }
        var tangent = Math.Abs(mountNormal.X) < .95f ? Vector3.UnitX : Vector3.UnitZ;
        var localU = Vector3.Normalize(tangent - Vector3.Dot(tangent, mountNormal) * mountNormal);
        var localV = Vector3.Cross(mountNormal, localU);
        var u = Vector3.TransformNormal(localU, pose);
        var v = Vector3.TransformNormal(localV, pose);
        var footprint = new Vector2[hull.Length];
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (int n = 0; n < hull.Length; ++n)
        {
            footprint[n] = new(Vector3.Dot(hull[n], localU), Vector3.Dot(hull[n], localV));
            var corner = position + Vector3.TransformNormal(hull[n], pose);
            min = Vector3.Min(min, corner);
            max = Vector3.Max(max, corner);
        }
        if (max.Y > cutHeight + PlaneTolerance)
        {
            error = "The view cuts through the base. Raise the cut height.";
            return false;
        }
        var bounds = new Bounds3(min, max).Expand(PlaneTolerance);
        var origin = position + normal * Vector3.Dot(hull[0], mountNormal);
        return Covered(scene, origin, normal, u, v, footprint, bounds, out error);
    }

    internal static Vector3 ChangeSurface(Vector3 rotation, WorldLightSurface oldSurface, WorldLightSurface newSurface)
    {
        if (oldSurface == newSurface) return rotation;
        static Vector3 Normal(WorldLightSurface surface) =>
            surface == WorldLightSurface.Wall ? Vector3.UnitZ : Vector3.UnitY;
        var target = Vector3.TransformNormal(Normal(oldSurface), MountRotation(rotation));
        Align(rotation, Normal(newSurface), target, out var aligned);
        return aligned;
    }

    internal static Matrix4x4 MountRotation(Vector3 rotation)
    {
        var angles = rotation * Radians;
        return Matrix4x4.CreateRotationZ(angles.Z) * Matrix4x4.CreateRotationX(angles.Y) *
            Matrix4x4.CreateRotationY(angles.X);
    }

    // The local contact axis is +Z for a wall plate and +Y for a pedestal.
    // Turn the whole fixture in the plane of the support, independent of head aim.
    internal static Vector3 Spin(Vector3 start, Vector3 localNormal, float degrees)
    {
        var pose = MountRotation(start);
        return Angles(Matrix4x4.CreateFromAxisAngle(localNormal, degrees * Radians) * pose);
    }

    static Matrix4x4 Align(Vector3 start, Vector3 localNormal, Vector3 target, out Vector3 rotation, float twist = 0)
    {
        var pose = MountRotation(start);
        var from = Vector3.TransformNormal(localNormal, pose);
        target = Vector3.Normalize(target);
        var axis = Vector3.Cross(from, target);
        float sine = axis.Length(), cosine = Vector3.Dot(from, target);
        if (localNormal == Vector3.UnitY && Vector3.DistanceSquared(from, Vector3.UnitY) < 1e-12f &&
            Math.Abs(target.Y) < 1e-4f)
        {
            // A pedestal mounted on a wall starts with its forward axis pointing
            // down the wall on all four sides, with its existing yaw as twist.
            pose *= Matrix4x4.CreateRotationX(MathF.Acos(target.Y)) *
                Matrix4x4.CreateRotationY(MathF.Atan2(target.X, target.Z));
        }
        else if (sine < 1e-6f && cosine > 0)
        {
            if (twist == 0)
            {
                rotation = start; // keep the exact authored values when sliding along a plane
                return pose;
            }
        }
        else
        {
            // Opposite faces have no unique shortest axis. Keep the lamp's up or heading.
            axis = sine < 1e-6f
                ? Vector3.TransformNormal(localNormal == Vector3.UnitZ ? Vector3.UnitY : Vector3.UnitZ, pose)
                : axis / sine;
            pose *= Matrix4x4.CreateFromAxisAngle(axis, MathF.Atan2(sine, cosine));
        }
        if (twist != 0) pose *= Matrix4x4.CreateFromAxisAngle(target, twist * Radians);
        rotation = Angles(pose);
        return pose;
    }

    static Vector3 Angles(Matrix4x4 pose)
    {
        // Undo worldLight's roll about Z, pitch about X and yaw about Y.
        float level = MathF.Sqrt(pose.M31 * pose.M31 + pose.M33 * pose.M33);
        float pitch = MathF.Atan2(-pose.M32, level);
        float yaw = level < 1e-6f ? MathF.Atan2(-pose.M13, pose.M11) : MathF.Atan2(pose.M31, pose.M33);
        float roll = level < 1e-6f ? 0f : MathF.Atan2(pose.M12, pose.M22);
        return new Vector3(yaw, pitch, roll) / Radians;
    }

    static bool Covered(BuildingScene scene, Vector3 origin, Vector3 normal, Vector3 u, Vector3 v,
        Vector2[] footprint, Bounds3 bounds, out string error)
    {
        Vector2 Project(Vector3 point) => new(Vector3.Dot(point - origin, u), Vector3.Dot(point - origin, v));
        // Subtract the union of coplanar faces. Summing areas double-counts duplicates, and
        // testing only the corners misses openings or seams inside the mount.
        var uncovered = new List<Vector2[]> { footprint };
        var remaining = new List<Vector2[]>();
        foreach (var data in scene.Meshes)
        {
            var mesh = data.Mesh;
            if (Disjoint(bounds, mesh.Bounds.Min, mesh.Bounds.Max)) continue;
            for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
            {
                var a = mesh.Positions[mesh.Indices[i]];
                var b = mesh.Positions[mesh.Indices[i + 1]];
                var c = mesh.Positions[mesh.Indices[i + 2]];
                if (Disjoint(bounds, Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)))) continue;
                float da = Vector3.Dot(normal, a - origin), db = Vector3.Dot(normal, b - origin), dc = Vector3.Dot(normal, c - origin);
                if (MathF.Abs(da) > PlaneTolerance || MathF.Abs(db) > PlaneTolerance || MathF.Abs(dc) > PlaneTolerance)
                {
                    if (Math.Max(da, Math.Max(db, dc)) > PlaneTolerance && Math.Min(da, Math.Min(db, dc)) <= PlaneTolerance &&
                        CrossesMount(footprint, Project(a), Project(b), Project(c), da, db, dc))
                    {
                        error = "Another part of the building sticks through the base.";
                        return false;
                    }
                    continue;
                }
                if (uncovered.Count == 0) continue;
                var x = Project(a);
                var y = Project(b);
                var z = Project(c);
                float area = Cross(y - x, z - x);
                if (MathF.Abs(area) < 1e-12f) continue;
                if (area < 0) (y, z) = (z, y);
                remaining.Clear();
                foreach (var polygon in uncovered) Subtract(polygon, x, y, z, remaining);
                (remaining, uncovered) = (uncovered, remaining);
            }
        }
        if (uncovered.Count == 0)
        {
            error = "";
            return true;
        }
        // A surviving original corner overhangs the supporting plane. With every
        // corner supported, the uncovered area is a gap under the plate.
        error = uncovered.Any(piece => piece.Any(p => Array.IndexOf(footprint, p) >= 0))
            ? "The base overhangs the flat surface. Move or rotate it."
            : "There is a gap under the base.";
        return false;
    }

    static bool Disjoint(Bounds3 bounds, Vector3 min, Vector3 max) =>
        min.X > bounds.Max.X || min.Y > bounds.Max.Y || min.Z > bounds.Max.Z ||
        max.X < bounds.Min.X || max.Y < bounds.Min.Y || max.Z < bounds.Min.Z;

    static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // Clip the contact polygon against each triangle edge, retaining just the outside pieces.
    static void Subtract(Vector2[] polygon, Vector2 a, Vector2 b, Vector2 c, List<Vector2[]> outside)
    {
        for (int i = 0; i < 3; ++i)
        {
            var edge = b - a;
            float margin = EdgeTolerance * edge.Length();
            int inside = 0;
            foreach (var point in polygon)
                if (Cross(edge, point - a) >= -margin) inside++;
            if (inside == 0) { outside.Add(polygon); return; }
            if (inside < polygon.Length)
            {
                var keep = new List<Vector2>(polygon.Length + 1);
                var remove = new List<Vector2>(polygon.Length + 1);
                var previous = polygon[^1];
                float d0 = Cross(edge, previous - a) + margin;
                foreach (var point in polygon)
                {
                    float d1 = Cross(edge, point - a) + margin;
                    if ((d0 < 0) != (d1 < 0))
                    {
                        var intersection = Vector2.Lerp(previous, point, d0 / (d0 - d1));
                        keep.Add(intersection);
                        remove.Add(intersection);
                    }
                    (d1 < 0 ? keep : remove).Add(point);
                    previous = point;
                    d0 = d1;
                }
                outside.Add(keep.ToArray());
                polygon = remove.ToArray();
            }
            (a, b, c) = (b, c, a);
        }
    }

    // Even a complete plane cannot support a mount through which another wall protrudes.
    // Intersect that triangle just in front of the plane and clip the segment to the footprint.
    static bool CrossesMount(Vector2[] hull, Vector2 a, Vector2 b, Vector2 c, float da, float db, float dc)
    {
        if ((da > PlaneTolerance) == (db > PlaneTolerance)) (a, c, da, dc) = (c, a, dc, da);
        else if ((da > PlaneTolerance) == (dc > PlaneTolerance)) (a, b, da, db) = (b, a, db, da);
        var p = Vector2.Lerp(a, b, (PlaneTolerance - da) / (db - da));
        var q = Vector2.Lerp(a, c, (PlaneTolerance - da) / (dc - da));
        float winding = Math.Sign(Cross(hull[1] - hull[0], hull[2] - hull[0]));
        var previous = hull[^1];
        foreach (var point in hull)
        {
            var edge = point - previous;
            float margin = EdgeTolerance * edge.Length();
            float d0 = winding * Cross(edge, p - previous) - margin;
            float d1 = winding * Cross(edge, q - previous) - margin;
            if (d0 < 0 && d1 < 0) return false;
            if (d0 < 0) p = Vector2.Lerp(p, q, d0 / (d0 - d1));
            else if (d1 < 0) q = Vector2.Lerp(p, q, d0 / (d0 - d1));
            previous = point;
        }
        return true;
    }
}
