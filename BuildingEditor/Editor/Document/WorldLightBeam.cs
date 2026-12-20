using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>One placed emitter in building space, also used as the immutable starting pose for a drag.</summary>
internal sealed record WorldLightBeam
{
    private const float Radians = MathF.PI / 180f;
    private readonly WorldLightVariant _variant;
    private readonly Matrix4x4 _mount;

    public int Index { get; }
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
        WorldLightEra? placed = null)
    {
        var fixture = catalogue.Find(lamp.Fixture);
        if (fixture?.GetVariant(era) is not { Emitter: not null } variant) return null;
        return new(index, lamp, fixture.Shape, variant,
            catalogue.Settings.EffectiveStrength(lamp.Strength, fixture.Size, era, placed ?? era, lamp.FarLight));
    }

    // Use the same full angles for the renderer, overlay and reach readout.
    internal static WorldLightAngle? Opening(WorldLightShape shape, WorldLightVariant variant, WorldLightAngle? requested)
    {
        if (shape == WorldLightShape.Point || variant.HorizontalAngle is not float width) return null;
        bool flood = shape == WorldLightShape.Flood;
        if (flood != (requested?.Vertical != null)) requested = null;
        static float Limit(float? value, float maximum) => value is > 0 ? Math.Min(value.Value, maximum) : maximum;
        return new(Limit(requested?.Horizontal, width), flood && variant.VerticalAngle is float height
            ? Limit(requested?.Vertical, height) : null);
    }

    // Core's BeamStrength, applied after era limits. Only NativeViewer applies
    // this gain to the light sent to the shader. Here it sizes the guide.
    internal static float BeamStrength(float strength, WorldLightAngle? opening, bool farLight = false)
    {
        if (opening is not { } angle) return strength;
        const double halfRadians = Math.PI / 360;
        double h = angle.Horizontal * halfRadians;
        double solidAngle = angle.Vertical is float v
            ? 4 * Math.Asin(Math.Sin(h) * Math.Sin(v * halfRadians))
            : 2 * Math.PI * (1 - Math.Cos(h));
        if (!(solidAngle > 0) || !double.IsFinite(solidAngle)) return strength;
        float cap = farLight ? WorldLightSettings.MaximumFarStrength : WorldLightSettings.MaximumAuthoredStrength;
        return (float)Math.Min(cap, strength * Math.Max(1, MathF.PI / solidAngle));
    }

    internal static float LightReach(float strength) => strength > .3f ? MathF.Sqrt(strength / .3f - 1f) : 0f;

    internal static Vector2 HeldTurn(WorldLightVariant variant, WorldLightLamp lamp)
    {
        // A nonzero swivel invalidates both operands of $TURN on a tilt-only mount.
        var asked = variant.Yaw == null && lamp.Turn.X != 0 ? Vector2.Zero : lamp.Turn;
        return new(variant.Yaw?.Hold(asked.X) ?? 0, variant.Pitch?.Hold(asked.Y) ?? 0);
    }

    internal static Matrix4x4 PartRotation(WorldLightMotion motion, Vector2 turn) =>
        motion.Axis == WorldLightTurnAxis.Yaw
            ? Matrix4x4.CreateRotationY(turn.X * Radians, motion.Pivot)
            : Matrix4x4.CreateRotationX(turn.Y * Radians, motion.Pivot);

    internal WorldLightBeam(int index, WorldLightLamp lamp, WorldLightShape shape, WorldLightVariant variant, float strength)
    {
        Index = index;
        Lamp = lamp;
        Shape = shape;
        _variant = variant;
        var emitter = variant.Emitter ?? throw new ArgumentException("Missing fixture emitter.", nameof(variant));
        Turn = HeldTurn(variant, lamp);
        var angles = lamp.Rotation * Radians;
        _mount = Matrix4x4.CreateRotationZ(angles.Z) * Matrix4x4.CreateRotationX(angles.Y) * Matrix4x4.CreateRotationY(angles.X);
        // Parts are in parent-first order. All moving parts carry the emitter.
        var pose = _mount;
        foreach (var part in variant.Parts)
            if (part.Motion is { } motion)
                pose = PartRotation(motion, Turn) * pose;
        Light = Vector3.Transform(emitter.Offset, pose) + lamp.Position;
        Direction = Vector3.TransformNormal(emitter.Direction ?? Vector3.UnitZ, pose);
        Up = Vector3.TransformNormal(emitter.Up ?? Vector3.UnitY, pose);
        var angle = Opening(shape, variant, lamp.Angle);
        Reach = LightReach(BeamStrength(strength, angle, lamp.FarLight));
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
        float level = MathF.Sqrt(local.X * local.X + local.Z * local.Z);
        return new(level > 0.001f ? MathF.Atan2(local.X, local.Z) / Radians : beam.Turn.X,
            MathF.Atan2(-local.Y, level) / Radians);
    }

    public static float FitTilt(WorldLightBeam beam, Vector3 eye, Vector3 pointerDirection, float currentTilt)
    {
        if (beam.Tilt is not { } grip || beam._variant.Pitch is not { } pitch || pointerDirection == Vector3.Zero)
            return currentTilt;
        var yawMount = Matrix4x4.CreateRotationY(beam.Turn.X * Radians) * beam._mount;
        var offset = (beam._variant.Emitter?.Direction ?? Vector3.UnitZ) * Vector3.Distance(beam.Light, grip);
        float best = currentTilt, least = float.PositiveInfinity;
        void Sample(float tilt)
        {
            var rotation = Matrix4x4.CreateRotationX(tilt * Radians) * yawMount;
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
