using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>One placed emitter in building space, also used as the immutable starting pose for a drag.</summary>
internal sealed record WorldLightBeam
{
    private const float Radians = MathF.PI / 180f;
    private readonly WorldLightVariant _variant;
    private readonly Matrix4x4 _mount;
    private readonly Vector3 _pitchAxis = Vector3.UnitX;
    private readonly Vector3 _yawAxis = Vector3.UnitY;

    public int Index { get; }
    internal int EmitterIndex { get; }
    internal (int Lamp, int Emitter) Key => (Index, EmitterIndex);
    public WorldLightLamp Lamp { get; }
    public WorldLightShape Shape { get; }
    public Vector2 Turn { get; }
    public Vector3 Light { get; }
    public Vector3 Direction { get; }
    public Vector3 Up { get; }
    public float Reach { get; }
    public Vector3 Scale { get; }
    public float AxisLength { get; private init; }
    public float DiscDiameter { get; }
    public Vector3? Aim { get; private init; }
    public Vector3? Tilt { get; private init; }

    // Grips follow the central ray. The outer rays of the guide have their own limits.
    internal WorldLightBeam LimitGrips(float length)
    {
        if (Shape == WorldLightShape.Point || length >= Scale.Z || Scale.Z <= 0) return this;
        Vector3? Limit(Vector3? grip, float limit) => grip is { } p && Vector3.Distance(Light, p) > limit
            ? Light + Direction * limit : grip;
        return this with
        {
            AxisLength = length,
            Aim = Limit(Aim, length),
            Tilt = Limit(Tilt, Aim == null ? length : length / 2),
        };
    }

    public static WorldLightBeam? Create(int index, WorldLightLamp lamp, WorldLightCatalogue catalogue, WorldLightEra era,
        WorldLightEra? placed = null) => CreateAll(index, lamp, catalogue, era, placed).FirstOrDefault();

    internal static IEnumerable<WorldLightBeam> CreateAll(int index, WorldLightLamp lamp, WorldLightCatalogue catalogue,
        WorldLightEra era, WorldLightEra? placed = null, bool loose = false)
    {
        var fixture = catalogue.Find(lamp.Fixture);
        if (fixture?.GetVariant(era) is not { } variant) yield break;
        float strength = catalogue.Settings.EffectiveStrength(lamp.Strength, fixture.Size, era, placed ?? era, lamp.FarLight);
        // worldLight currently creates just the first light for a building-mounted fixture.
        int heads = loose ? variant.Emitters.Count : Math.Min(1, variant.Emitters.Count);
        for (int head = 0; head < heads; ++head)
            yield return new(index, lamp, fixture.Shape, variant, strength, head);
    }

    // Use the same full angles for the renderer and overlay.
    internal static WorldLightAngle? Opening(WorldLightShape shape, WorldLightVariant variant, WorldLightAngle? requested,
        WorldLightEmitter? emitter = null)
    {
        if (shape == WorldLightShape.Point || (emitter?.HorizontalAngle ?? variant.HorizontalAngle) is not float width) return null;
        bool flood = shape == WorldLightShape.Flood;
        if (flood != (requested?.Vertical != null)) requested = null;
        static float Limit(float? value, float maximum) => value is > 0 ? Math.Min(value.Value, maximum) : maximum;
        return new(Limit(requested?.Horizontal, width), flood && (emitter?.VerticalAngle ?? variant.VerticalAngle) is float height
            ? Limit(requested?.Vertical, height) : null);
    }

    // Core applies beam gain only to falloff. The guide uses the era-adjusted strength directly.
    internal static float LightReach(float strength) => strength > .3f ? MathF.Sqrt(strength / .3f - 1f) : 0f;

    internal static Vector2 HeldTurn(WorldLightVariant variant, WorldLightLamp lamp)
    {
        // A nonzero swivel invalidates both operands of $TURN on a tilt-only mount.
        var asked = variant.Yaw == null && lamp.Turn.X != 0 ? Vector2.Zero : lamp.Turn;
        return new(variant.Yaw?.Hold(asked.X) ?? 0, variant.Pitch?.Hold(asked.Y) ?? 0);
    }

    internal static Matrix4x4 PartRotation(WorldLightMotion motion, Vector2 turn)
    {
        float angle = motion.Limit.Hold(motion.Axis == WorldLightTurnAxis.Yaw ? turn.X : turn.Y);
        var rotation = Matrix4x4.CreateFromAxisAngle(motion.AxisVector, angle * Radians);
        rotation.Translation = motion.Pivot - Vector3.TransformNormal(motion.Pivot, rotation);
        return rotation;
    }

    internal WorldLightBeam(int index, WorldLightLamp lamp, WorldLightShape shape, WorldLightVariant variant, float strength,
        int emitterIndex = 0)
    {
        Index = index;
        EmitterIndex = emitterIndex;
        Lamp = lamp;
        Shape = shape;
        _variant = variant;
        var emitter = variant.Emitters[emitterIndex];
        Turn = HeldTurn(variant, lamp);
        var angles = lamp.Rotation * Radians;
        _mount = Matrix4x4.CreateRotationZ(angles.Z) * Matrix4x4.CreateRotationX(angles.Y) * Matrix4x4.CreateRotationY(angles.X);
        // Walk from this lens to the mount. Sibling heads tilt about their own pivots and axes.
        var pose = Matrix4x4.Identity;
        string? node = emitter.Part;
        if (variant.Emitters.Count == 1 && !variant.Parts.Any(p => p.Node == node))
            node = variant.Parts.LastOrDefault()?.Node;
        for (int i = variant.Parts.Count - 1; i >= 0 && node != null; --i)
        {
            var part = variant.Parts[i];
            if (part.Node != node) continue;
            if (part.Motion is { } motion)
            {
                if (motion.Axis == WorldLightTurnAxis.Pitch) _pitchAxis = motion.AxisVector;
                else _yawAxis = motion.AxisVector;
                pose *= PartRotation(motion, Turn);
            }
            node = part.Parent;
        }
        pose *= _mount;
        Light = Vector3.Transform(emitter.Offset, pose) + lamp.Position;
        Direction = Vector3.TransformNormal(emitter.Direction ?? Vector3.UnitZ, pose);
        Up = Vector3.TransformNormal(emitter.Up ?? Vector3.UnitY, pose);
        var angle = Opening(shape, variant, lamp.Angle, emitter);
        Reach = LightReach(strength);
        if (shape == WorldLightShape.Point)
        {
            Scale = new(1.2f);
            DiscDiameter = 2f * MathF.Sqrt(Math.Max(0, Reach * Reach - Light.Y * Light.Y));
            return;
        }

        bool spot = shape == WorldLightShape.Spot;
        float across = MathF.Tan((angle?.Horizontal ?? 0) * Radians / 2);
        float upward = spot ? across : MathF.Tan((angle?.Vertical ?? 0) * Radians / 2);
        // End at the ground only if even the shallowest ray would pass through it.
        float side = Vector3.Cross(Up, Direction).Y;
        float spread = spot ? across * MathF.Sqrt(side * side + Up.Y * Up.Y)
            : across * MathF.Abs(side) + upward * MathF.Abs(Up.Y);
        float sinks = -(Direction.Y + spread);
        float length = sinks > 0 && Light.Y > 0 ? Math.Min(Reach, Light.Y / sinks) : Reach;
        AxisLength = length;
        Scale = new Vector3(across, upward, 1f) * length;

        if (variant.Pitch == null) return;
        float ground = Light.Y > 0 && Direction.Y < 0 ? Light.Y / -Direction.Y : 50f;
        float distance = Math.Min(Math.Clamp(Reach, 4f, 50f), ground);
        if (variant.Yaw != null) Aim = Light + Direction * distance;
        Tilt = Light + Direction * (Aim != null ? distance / 2f : distance);
    }

    // Both grip calculations return the requested angle before limits, so the caller can show a warning.
    public static Vector2 AimAt(WorldLightBeam beam, Vector3 target)
    {
        var way = target - beam.Light;
        if (way.LengthSquared() < 0.25f) return beam.Turn;
        var local = Vector3.TransformNormal(Vector3.Normalize(way), Matrix4x4.Transpose(beam._mount));
        var forward = beam._variant.Emitters[beam.EmitterIndex].Direction ?? Vector3.UnitZ;
        var yaw = beam._yawAxis;
        var pitch = beam._pitchAxis;
        // Swivel preserves height along its axis. Solve for the tilt that reaches that
        // height first, then swivel the tilted lens around to the pointer.
        float c = Vector3.Dot(pitch, forward) * Vector3.Dot(yaw, pitch);
        float a = Vector3.Dot(yaw, forward) - c;
        float b = Vector3.Dot(yaw, Vector3.Cross(pitch, forward));
        float radius = MathF.Sqrt(a * a + b * b);
        if (radius < .0001f) return beam.Turn;
        float tilt = MathF.Atan2(b, a) + MathF.Acos(Math.Clamp((Vector3.Dot(yaw, local) - c) / radius, -1, 1));
        var turned = Vector3.TransformNormal(forward, Matrix4x4.CreateFromAxisAngle(pitch, tilt));
        var level = local - yaw * Vector3.Dot(local, yaw);
        float swivel = level.LengthSquared() > .000001f
            ? MathF.Atan2(Vector3.Dot(yaw, Vector3.Cross(turned, level)), Vector3.Dot(turned, level)) / Radians
            : beam.Turn.X;
        return new(swivel, tilt / Radians);
    }

    public static float FitTilt(WorldLightBeam beam, Vector3 eye, Vector3 pointerDirection, float currentTilt)
    {
        if (beam.Tilt is not { } grip || beam._variant.Pitch is not { } pitch || pointerDirection == Vector3.Zero)
            return currentTilt;
        var yawMount = Matrix4x4.CreateFromAxisAngle(beam._yawAxis, beam.Turn.X * Radians) * beam._mount;
        var emitter = beam._variant.Emitters[beam.EmitterIndex];
        var offset = (emitter.Direction ?? Vector3.UnitZ) * Vector3.Distance(beam.Light, grip);
        float best = currentTilt, least = float.PositiveInfinity;
        void Sample(float tilt)
        {
            var rotation = Matrix4x4.CreateFromAxisAngle(beam._pitchAxis, tilt * Radians) * yawMount;
            var sight = beam.Light + Vector3.TransformNormal(offset, rotation) - eye;
            if (sight == Vector3.Zero) return;
            // Angular distance to the pointer ray, with worldLight's preference for the nearer pose.
            float error = MathF.Atan2(Vector3.Cross(sight, pointerDirection).Length(), Vector3.Dot(sight, pointerDirection))
                / Radians + 0.02f * MathF.Abs(tilt - currentTilt);
            if (error < least) (best, least) = (tilt, error);
        }
        Sample(currentTilt);
        // Look 40 degrees past either stop, bounded to one revolution for continuous joints.
        float start = Math.Max(pitch.Min - 40f, currentTilt - 180f);
        float end = Math.Min(pitch.Max + 40f, currentTilt + 180f);
        for (int i = 0; i <= 360 && start + i <= end; ++i) Sample(start + i);
        float coarse = best;
        for (int i = -20; i <= 20; ++i) Sample(coarse + i * 0.05f);
        return best;
    }

    private (Vector2 Turn, string? Warning) Hold(Vector2 requested)
    {
        string? warning = null;
        float HoldAxis(float value, WorldLightTurnLimit? limit, string action)
        {
            if (limit is not { } axis) return 0f;
            float held = axis.Hold(value);
            if (axis.Max - axis.Min < 360f && MathF.Abs(held - value) > 0.5f)
                warning = $"This light cannot {action} further than {MathF.Abs(held):0.#}°";
            return axis.Hold(MathF.Round(held * 10f, MidpointRounding.AwayFromZero) / 10f);
        }
        return (new(HoldAxis(requested.X, _variant.Yaw, "swivel"), HoldAxis(requested.Y, _variant.Pitch, "tilt")), warning);
    }

    /// <summary>Apply the leader's actual movement to the poses at the press, never to the previous drag frame.</summary>
    public static IReadOnlyDictionary<int, (Vector2 Turn, string? Warning)> Turns(
        IReadOnlyList<WorldLightBeam> beams, int leaderIndex, Vector2 requested)
    {
        var result = new Dictionary<int, (Vector2 Turn, string? Warning)>();
        var leader = beams.FirstOrDefault(b => b.Index == leaderIndex);
        if (leader?.Tilt == null) return result;
        var held = result[leaderIndex] = leader.Hold(requested);
        if (beams.Count == 1) return result;
        var delta = held.Turn - leader.Turn;

        // Divide the selection across its longest line, measured between mounts in plan view.
        var line = Vector3.Zero;
        float longest = 0f;
        for (int i = 0; i < beams.Count; ++i)
        for (int j = i + 1; j < beams.Count; ++j)
        {
            var span = beams[j].Lamp.Position - beams[i].Lamp.Position;
            span.Y = 0f;
            float length = span.Length();
            if (length <= longest + 0.001f) continue;
            longest = length;
            line = span / length;
        }
        float Along(WorldLightBeam beam) => Vector3.Dot(beam.Lamp.Position, line);
        float middle = (beams.Min(Along) + beams.Max(Along)) / 2f;
        int Side(WorldLightBeam beam)
        {
            float at = Along(beam) - middle;
            return longest < 0.1f || MathF.Abs(at) <= 0.05f * longest ? 0 : Math.Sign(at);
        }
        int leading = Side(leader);
        var up = Vector3.TransformNormal(Vector3.UnitY, leader._mount);
        foreach (var other in beams)
        {
            if (other.Index == leaderIndex || other.Tilt == null) continue;
            int own = Side(other);
            bool mirror = leading != 0 && own == -leading;
            var expected = mirror ? Vector3.Reflect(up, line) : up;
            float hangs = Vector3.Dot(expected, Vector3.TransformNormal(Vector3.UnitY, other._mount)) < -0.001f ? -1f : 1f;
            float swivel = leading != 0 && own == 0 ? 0f : mirror ? -hangs : hangs;
            result[other.Index] = other.Hold(other.Turn + delta * new Vector2(swivel, hangs));
        }
        return result;
    }
}
