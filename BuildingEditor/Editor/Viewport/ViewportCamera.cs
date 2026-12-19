using System.Numerics;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Viewport;

/// <summary>
/// Orbit camera for the 3D viewport. No Avalonia types: the viewport feeds it pixel deltas and
/// uploads <see cref="View"/> and <see cref="Projection"/> as they are (see Geometry.cs).
/// Ground rule: after every operation the target sits at or above y = 0 and the eye at or above
/// y = 0.3, so the camera can never end up under the building, unless
/// <see cref="AllowBelowGround"/> is set (the underground view).
/// </summary>
public sealed class ViewportCamera
{
    bool _allowBelowGround;
    // C3D's camera looks along positive view Z, with a fixed 45 degree vertical FOV
    // and a 1..6000 m clipping range for building landscapes (NativeViewer/TerrainScene::update_camera).
    internal bool UseGameProjection { get; set; }

    /// <summary>Suspends the ground rule so the camera can dive under the building (the underground
    /// view). Clearing it lifts the camera back above ground.</summary>
    public bool AllowBelowGround
    {
        get => _allowBelowGround;
        set { _allowBelowGround = value; Apply(); }
    }

    public const float MinEyeHeight = 0.3f;
    public const float MinPitch = 0.05f;
    public const float MaxPitch = 1.5f;
    public const float MinDistance = 1f;
    public const float MaxDistance = 935.5f;
    const float OrbitRadiansPerPixel = 0.008f;
    const float PanMetresPerPixelPerUnit = 0.0015f;
    const float MoveMetresPerSecondPerDistance = 0.6f;

    Vector3 _target = Vector3.Zero;
    float _yaw = 0.72f;
    float _pitch = 0.48f;
    float _distance = 60f;
    float _fovY = 50f * MathF.PI / 180f;

    /// <summary>Look-at point. Y is kept at or above 0 by <see cref="Apply"/>.</summary>
    public Vector3 Target
    {
        get => _target;
        set { _target = value; Apply(); }
    }

    public float Yaw
    {
        get => _yaw;
        set { _yaw = value; Apply(); }
    }

    /// <summary>Clamped to [0.05, 1.5] radians; the clamp keeps the up vector usable at 86 degrees.</summary>
    public float Pitch
    {
        get => _pitch;
        set { _pitch = Math.Clamp(value, MinPitch, MaxPitch); Apply(); }
    }

    /// <summary>Orbit radius in metres, from <see cref="MinDistance"/> to <see cref="MaxDistance"/>.</summary>
    public float Distance
    {
        get => _distance;
        set { _distance = value; Apply(); }
    }

    /// <summary>Vertical field of view; 50 degrees, clamped to something a projection matrix accepts.</summary>
    public float FovY
    {
        get => UseGameProjection ? MathF.PI / 4f : _fovY;
        set { _fovY = Math.Clamp(value, 0.05f, 3.0f); Apply(); }
    }

    public Vector3 Eye => new(
        _target.X + _distance * MathF.Cos(_pitch) * MathF.Sin(_yaw),
        _target.Y + _distance * MathF.Sin(_pitch),
        _target.Z + _distance * MathF.Cos(_pitch) * MathF.Cos(_yaw));

    /// <summary>Distance of the near plane; the viewport's depth buffer is 16 bit, so it stays generous.</summary>
    public float Near => UseGameProjection ? 1f : MathF.Max(0.05f, _distance / 200f);

    public float Far => UseGameProjection ? 6000f : MathF.Max(2000f, _distance * 20f);

    public Matrix4x4 View() => UseGameProjection
        ? Matrix4x4.CreateLookAtLeftHanded(Eye, _target, Vector3.UnitY)
        : Matrix4x4.CreateLookAt(Eye, _target, Vector3.UnitY);

    public Matrix4x4 Projection(float aspect)
    {
        if (aspect <= 0f) aspect = 1f;
        return UseGameProjection
            ? Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(FovY, aspect, Near, Far)
            : Matrix4x4.CreatePerspectiveFieldOfView(FovY, aspect, Near, Far);
    }

    internal NativeViewerCamera ToNativeCamera(float siteElevation) => ToNativeCamera(new Vector3(0, siteElevation, 0));

    internal NativeViewerCamera ToNativeCamera(Vector3 origin)
    {
        var eye = Eye + origin;
        // Orbit yaw and pitch describe the eye as seen from its target. C3D
        // describes the opposite vector, looking from that eye to the target.
        return new NativeViewerCamera(eye.X, eye.Y, eye.Z,
            MathF.IEEERemainder(_yaw + MathF.PI, 2f * MathF.PI), -_pitch);
    }

    // C3D constructs screen rays in camera axes. Inverting a translated 6 km view
    // projection in float loses up to a metre on the islands, even at exact pixels.
    internal static Ray GamePickRay(NativeViewerCamera localEye, Vector2 uv, float aspect)
    {
        var (sinYaw, cosYaw) = MathF.SinCos(localEye.Yaw);
        var (sinPitch, cosPitch) = MathF.SinCos(localEye.Pitch);
        var forward = new Vector3(sinYaw * cosPitch, sinPitch, cosYaw * cosPitch);
        var right = new Vector3(cosYaw, 0, -sinYaw);
        var up = Vector3.Cross(forward, right);
        float halfHeight = MathF.Tan(MathF.PI / 8f);
        var nearOffset = forward + (2 * uv.X - 1) * halfHeight * aspect * right + (1 - 2 * uv.Y) * halfHeight * up;
        // Picking starts on the same one-metre near plane that clips the native models.
        return Ray.Create(new Vector3(localEye.X, localEye.Y, localEye.Z) + nearOffset, nearOffset);
    }

    // Level front elevation: eye at ground height, +X to the right, model top aligned
    // with a small upper margin. Off-centre projection avoids tilting tall lamp posts.
    public static Matrix4x4 FrontPreview(Bounds3 bounds,float aspect)
    {
        aspect=MathF.Max(.1f,aspect);
        float margin=MathF.Max(.02f,bounds.Extent.Y*.025f);
        float height=MathF.Max(bounds.Extent.Y+2*margin,(bounds.Extent.X+2*margin)/aspect);
        float width=height*aspect,top=bounds.Max.Y+margin;
        var eye=new Vector3(bounds.Center.X,0,bounds.Max.Z+MathF.Max(10,bounds.Extent.Z+1));
        return Matrix4x4.CreateLookAt(eye,eye-Vector3.UnitZ,Vector3.UnitY)*
            Matrix4x4.CreateOrthographicOffCenter(-width/2,width/2,top-height,top,.01f,MathF.Max(100,2*bounds.Extent.Z+20));
    }

    public static Matrix4x4 TopPreview(Bounds3 bounds,float aspect)
    {
        aspect=MathF.Max(.1f,aspect);
        float height=MathF.Max(.01f,MathF.Max(bounds.Extent.Z,bounds.Extent.X/aspect))*1.02f;
        var eye=new Vector3(bounds.Center.X,bounds.Max.Y+10,bounds.Center.Z);
        // +X is screen-right and -Z is screen-up, along the road.
        return Matrix4x4.CreateLookAt(eye,eye-Vector3.UnitY,-Vector3.UnitZ)*
            Matrix4x4.CreateOrthographic(height*aspect,height,.01f,MathF.Max(100,bounds.Extent.Y+20));
    }

    public Matrix4x4 ViewProjection(float aspect) => View() * Projection(aspect);

    /// <summary>The view direction, from the eye towards the target.</summary>
    public Vector3 Forward => ForwardAxis();

    /// <summary>The camera's right axis, the one <see cref="Pan(float, float)"/> slides along.</summary>
    public Vector3 Right => ScreenAxes().Right;

    public Vector3 Up => ScreenAxes().Up;

    /// <summary>
    /// Centres the box and fits its bounding sphere within the available zoom range.
    /// The 10 percent margin assumes a viewport aspect ratio of at least 1.
    /// </summary>
    public void Fit(Bounds3 bounds)
    {
        if (bounds.IsEmpty) return;
        _target = bounds.Center;
        Distance = bounds.Radius / MathF.Sin(FovY * 0.5f) * 1.1f;
    }

    /// <summary>
    /// Drag to orbit. Dragging the pointer down (dy &gt; 0) raises the camera, as Blender and
    /// three.js do; the pitch is clamped to [MinPitch, MaxPitch].
    /// </summary>
    public void Orbit(float dxPixels, float dyPixels)
    {
        _yaw += (UseGameProjection ? -dxPixels : dxPixels) * OrbitRadiansPerPixel;
        _pitch = Math.Clamp(_pitch + dyPixels * OrbitRadiansPerPixel, MinPitch, MaxPitch);
        Apply();
    }

    /// <summary>Wheel steps; each step multiplies the distance by 0.9.</summary>
    public void Zoom(float steps)
    {
        Distance *= MathF.Pow(0.9f, steps);
    }

    /// <summary>
    /// Drag to pan, scaled by the distance: the world follows the pointer, so dragging right moves
    /// the target along -right and dragging down moves it along +up (screen y grows downwards).
    /// </summary>
    public void Pan(float dxPixels, float dyPixels)
    {
        float scale = _distance * PanMetresPerPixelPerUnit;
        var (right, up) = ScreenAxes();
        _target += right * (-dxPixels * scale) + up * (dyPixels * scale);
        Apply();
    }

    /// <summary>
    /// WASD/QE in metres: forward is the view direction flattened onto the ground plane and
    /// normalised, right is cross(forward, +Y) and up is world +Y. Never leaves the ground rule,
    /// so walking forward over a building keeps the target's height.
    /// </summary>
    public void Move(float forward, float right, float up, float seconds)
    {
        var forwardAxis = GroundForward();
        var rightAxis = Right;
        float metres = _distance * MoveMetresPerSecondPerDistance * seconds;
        _target += (forwardAxis * forward + rightAxis * right + Vector3.UnitY * up) * metres;
        Apply();
    }

    (Vector3 Right, Vector3 Up) ScreenAxes()
    {
        var forward = ForwardAxis();
        var right = Vector3.Cross(forward, Vector3.UnitY);
        right = right.LengthSquared() < 1e-12f ? Vector3.UnitX : Vector3.Normalize(right);
        var up = Vector3.Cross(right, forward);
        return (UseGameProjection ? -right : right, up);
    }

    Vector3 ForwardAxis() => Pick.Normalised(_target - Eye);

    /// <summary>The view direction on the ground plane; +Z when the camera looks straight down.</summary>
    Vector3 GroundForward()
    {
        var eye = Eye;
        var flat = new Vector3(_target.X - eye.X, 0f, _target.Z - eye.Z);
        return flat.LengthSquared() < 1e-12f ? Vector3.UnitZ : Vector3.Normalize(flat);
    }

    /// <summary>Re-applies every invariant. Called after every state change.</summary>
    void Apply()
    {
        _distance = Math.Clamp(_distance, MinDistance, MaxDistance);
        _pitch = Math.Clamp(_pitch, MinPitch, MaxPitch);
        if (!_allowBelowGround)
        {
            float floor = MinEyeHeight - _distance * MathF.Sin(_pitch);   // eye.Y = target.Y + distance * sin(pitch)
            if (_target.Y < floor) _target = new Vector3(_target.X, floor, _target.Z);
            if (_target.Y < 0f) _target = new Vector3(_target.X, 0f, _target.Z);
        }
        if (!float.IsFinite(_target.X) || !float.IsFinite(_target.Y) || !float.IsFinite(_target.Z)) _target = Vector3.Zero;
    }
}
