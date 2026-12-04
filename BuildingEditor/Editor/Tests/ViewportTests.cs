using System.Numerics;
using Avalonia.OpenGL;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ViewportTests
{
    public static void Geometry()
    {
        var a = new Vector3(0f, 0f, 0f);
        var b = new Vector3(1f, 0f, 0f);
        var c = new Vector3(0f, 0f, 1f);
        var down = new Ray(new Vector3(0.25f, 1f, 0.25f), -Vector3.UnitY);
        Check.Require(Pick.Triangle(down, a, b, c, out float hit), "the ray must hit the triangle");
        Check.Near(1f, hit, 0.0001f, "hit distance");
        Check.Require(!Pick.Triangle(new Ray(new Vector3(0.9f, 1f, 0.9f), -Vector3.UnitY), a, b, c, out _), "the ray must miss the triangle");
        Check.Require(!Pick.Triangle(new Ray(new Vector3(0.25f, 1f, 0.25f), Vector3.UnitY), a, b, c, out _), "a triangle behind the ray must not hit");

        // Both faces: from below the same triangle still reports a hit.
        Check.Require(Pick.Triangle(new Ray(new Vector3(0.25f, -1f, 0.25f), Vector3.UnitY), a, b, c, out float below), "the back face must hit");
        Check.Near(1f, below, 0.0001f, "back face distance");

        Check.Require(Pick.Plane(down, 0f, out float plane), "the ray must hit the ground plane");
        Check.Near(1f, plane, 0.0001f, "plane distance");
        Check.Require(!Pick.Plane(new Ray(new Vector3(0f, 1f, 0f), Vector3.UnitX), 0f, out _), "a parallel ray must not hit the plane");
        Check.Require(!Pick.Plane(new Ray(new Vector3(0f, 1f, 0f), Vector3.UnitY), 0f, out _), "a plane behind the ray must not hit");

        var mesh = new SceneMesh("tri", [a, b, c], [Vector3.UnitY, Vector3.UnitY, Vector3.UnitY], null, null, null,
            [0, 1, 2], [new SceneRange(0, 3, 0)], Bounds3.FromPoints([a, b, c]));
        Check.Require(Pick.Mesh(down, mesh, float.PositiveInfinity, out float meshHit, out int triangle), "the mesh ray must hit");
        Check.Equal(0, triangle, "triangle index");
        Check.Near(1f, meshHit, 0.0001f, "mesh hit distance");
        Check.Require(!Pick.Mesh(down, mesh, -0.5f, out _, out _), "a cut below the triangle must skip it");
        Check.Require(!Pick.Mesh(new Ray(new Vector3(9f, 1f, 9f), -Vector3.UnitY), mesh, float.PositiveInfinity, out _, out _), "the mesh ray must miss");

        // Project then unproject a point on the ground plane.
        var camera = new ViewportCamera();
        const float width = 1600f, height = 900f;
        var viewProjection = camera.ViewProjection(width / height);
        var target = new Vector3(4f, 0f, -6f);
        var screen = Project.ToScreen(target, viewProjection, width, height);
        Check.Require(screen != null, "a point in front of the camera must project");
        Check.Require(Project.ToScreen(camera.Eye * 2f, viewProjection, width, height) == null, "a point behind the camera must not project");
        Check.Require(Matrix4x4.Invert(viewProjection, out var inverse), "the view projection must be invertible");
        var ray = Project.Unproject(screen!.Value, width, height, inverse);
        Check.Require(Pick.Plane(ray, target.Y, out float ground), "the unprojected ray must reach the ground plane");
        Check.Near(target, ray.At(ground), 0.001f, "project then unproject");

        // Compare an off-centre pick against C3D's camera basis, without deriving
        // the expected pixel from the managed projection being checked.
        var gameCamera = new ViewportCamera { UseGameProjection = true, AllowBelowGround = true,
            Target = new Vector3(6f, -4f, 11f), Distance = 3f };
        const float plainElevation = 50f, coastElevation = 4f;
        var native = gameCamera.ToNativeCamera(coastElevation);
        var plain = gameCamera.ToNativeCamera(plainElevation);
        Check.Near(plainElevation - coastElevation, plain.Y - native.Y, .0001f,
            "changing site elevation must translate the C3D eye by the same amount as the building");
        var eye = new Vector3(native.X, native.Y - coastElevation, native.Z);
        var forward = new Vector3(MathF.Sin(native.Yaw) * MathF.Cos(native.Pitch),
            MathF.Sin(native.Pitch), MathF.Cos(native.Yaw) * MathF.Cos(native.Pitch));
        var right = new Vector3(MathF.Cos(native.Yaw), 0f, -MathF.Sin(native.Yaw));
        var up = Vector3.Cross(forward, right);
        const float depth = 8f;
        float halfHeight = depth * MathF.Tan(MathF.PI / 8f);
        var sample = eye + depth * forward + .5f * halfHeight * (width / height) * right + .5f * halfHeight * up;
        var gameProjection = gameCamera.ViewProjection(width / height);
        var pixel = Project.ToScreen(sample, gameProjection, width, height)!.Value;
        Check.Near(width * .75f, pixel.X, .001f, "C3D screen-right projects right");
        Check.Near(height * .25f, pixel.Y, .001f, "C3D screen-up projects up");
        var gameRay = ViewportCamera.GamePickRay(gameCamera.ToNativeCamera(0), new(pixel.X / width, pixel.Y / height), width / height);
        Check.Near(Vector3.Normalize(sample - eye), gameRay.Direction, .0001f, "C3D pick follows rendered ray");
        Check.Near(1, Vector3.Dot(gameRay.Origin - eye, forward), .001f, "C3D picks start at the near clip plane");
        Check.Require(Project.ToScreen(eye + .5f * forward, gameProjection, width, height, clipDepth: true) == null,
            "a C3D label behind the near plane must be clipped");

        // At maximum zoom-out the 500 m building site remains visible and pickable.
        var site = new Bounds3(new(-250, 0, -250), new(250, 0, 250));
        gameCamera.Fit(new Bounds3(new(-2000, 0, -2000), new(2000, 0, 2000)));
        Check.Equal(ViewportCamera.MaxDistance, gameCamera.Distance, "Fit respects the zoom-out limit");
        var islandProjection = gameCamera.ViewProjection(width / height);
        var islandEye = gameCamera.ToNativeCamera(0);
        Check.Require(Project.ToScreen(gameCamera.Eye + (gameCamera.Far + 80) * gameCamera.Forward,
            islandProjection, width, height, clipDepth: true) == null, "a C3D label beyond the far plane must be clipped");
        foreach (float x in new[] { site.Min.X, site.Max.X })
        foreach (float z in new[] { site.Min.Z, site.Max.Z })
        {
            var corner = new Vector3(x, 0, z);
            var clip = Vector4.Transform(new Vector4(corner, 1), islandProjection);
            Check.Require(Math.Abs(clip.X) <= clip.W && Math.Abs(clip.Y) <= clip.W && clip.Z > 0 && clip.Z < clip.W,
                "the building site must fit inside the building camera frustum");
            var screenCorner = Project.ToScreen(corner, islandProjection, width, height)!.Value;
            var cornerRay = ViewportCamera.GamePickRay(islandEye, new(screenCorner.X / width, screenCorner.Y / height), width / height);
            Check.Require(Pick.Plane(cornerRay, 0, out float reach), "the island pick must reach the sea");
            Check.Near(corner, cornerRay.At(reach), .01f, "island picks align within a centimetre");
        }

        var bounds = Bounds3.FromPoints([a, b, c]);
        Check.Near(a, bounds.Min, 0f, "bounds min");
        Check.Near(new Vector3(1f, 0f, 1f), bounds.Max, 0f, "bounds max");
        Check.Require(Bounds3.FromPoints(Array.Empty<Vector3>()).IsEmpty, "no points is an empty box");
        Check.Require(!bounds.IsEmpty, "a box with points is not empty");
        Check.Near(new Vector3(-1f, -1f, -1f), bounds.Expand(1f).Min, 0f, "expand min");
        Check.Near(new Vector3(2f, 1f, 2f), bounds.Expand(1f).Max, 0f, "expand max");
        var union = bounds.Union(new Bounds3(new Vector3(-2f, 0f, 0f), new Vector3(-1f, 1f, 1f)));
        Check.Near(new Vector3(-2f, 0f, 0f), union.Min, 0f, "union min");
        Check.Near(new Vector3(1f, 1f, 1f), union.Max, 0f, "union max");
        Check.Require(bounds.Union(Bounds3.Empty).Equals(bounds), "an empty box does not change a union");

        // The clip correction maps the Direct3D depth range onto OpenGL's: a point on the near
        // plane (clip z = 0) gets z' = -w and a point on the far plane (clip z = w) gets z' = +w.
        var near = Vector4.Transform(new Vector4(0f, 0f, 0f, 1f), WorldOverhaul.BuildingEditor.Viewport.Geometry.GlClipCorrection);
        Check.Near(-near.W, near.Z, 0.0001f, "the near plane maps to z' = -w");
        var far = Vector4.Transform(new Vector4(0f, 0f, 1f, 1f), WorldOverhaul.BuildingEditor.Viewport.Geometry.GlClipCorrection);
        Check.Near(far.W, far.Z, 0.0001f, "the far plane maps to z' = +w");
    }

    public static void Camera()
    {
        var camera = new ViewportCamera();
        Check.Equal(0.72f, camera.Yaw, "initial yaw");
        Check.Equal(0.48f, camera.Pitch, "initial pitch");
        Check.Equal(60f, camera.Distance, "initial distance");
        Check.Near(50f * MathF.PI / 180f, camera.FovY, 0.0001f, "field of view");

        float yaw = camera.Yaw;
        camera.Orbit(50f, 0f);
        Check.Require(camera.Yaw != yaw, "Orbit must change the yaw");
        Check.Near(yaw + 50f * 0.008f, camera.Yaw, 0.0001f, "the yaw step");

        camera.Pitch = 9f;
        Check.Equal(1.5f, camera.Pitch, "the pitch ceiling");
        camera.Pitch = -9f;
        Check.Equal(0.05f, camera.Pitch, "the pitch floor");
        camera.Orbit(0f, 10000f);
        Check.Equal(1.5f, camera.Pitch, "dragging the pointer down raises the camera to the ceiling");
        camera.Orbit(0f, -10000f);
        Check.Equal(0.05f, camera.Pitch, "dragging the pointer up lowers it to the floor");

        var low = new ViewportCamera { Distance = 1f, Pitch = 0.05f, Target = Vector3.Zero };
        Check.Require(low.Eye.Y >= 0.3f, $"the eye must stay above the ground, got {low.Eye.Y}");
        Check.Require(low.Target.Y >= 0f, $"the target must stay above the ground, got {low.Target.Y}");
        low.Distance = 100000f; low.Pitch = 0.05f; low.Target = Vector3.Zero;
        Check.Equal(ViewportCamera.MaxDistance, low.Distance, "direct distance assignment respects the zoom-out limit");
        Check.Require(low.Target.Y >= 0f && low.Eye.Y >= 0.3f, "the ground rule holds at any distance");

        camera = new ViewportCamera { Distance = 60f };
        Check.Near(0.3f, camera.Near, 0.0001f, "the near plane at distance 60");
        camera.Distance = 5f;
        Check.Near(0.05f, camera.Near, 0.0001f, "the near plane floor");
        Check.Require(camera.Far >= 2000f, "the far plane floor");
        camera.Distance = 200f;
        Check.Near(4000f, camera.Far, 0.001f, "the far plane follows the distance");
        Check.Require(camera.Far > camera.Near, "the far plane must be beyond the near plane");

        camera.Zoom(-5f);
        Check.Require(camera.Distance > 200f, "zooming out must increase the distance");
        camera.Zoom(-1000f);
        Check.Equal(ViewportCamera.MaxDistance, camera.Distance, "scrolling out stops at the maximum");
        camera.Zoom(1f);
        Check.Near(ViewportCamera.MaxDistance * .9f, camera.Distance, .001f, "scrolling in works immediately at the limit");
        camera.Zoom(100f);
        Check.Require(camera.Distance >= 1f, $"the distance floor, got {camera.Distance}");
        Check.Near(camera.Near, MathF.Max(0.05f, camera.Distance / 200f), 0.0001f, "the near plane follows the distance");

        // Pan: the world follows the pointer.
        var panned = new ViewportCamera();
        var right = panned.Right;
        var origin = panned.Target;
        panned.Pan(10f, 0f);
        Check.Require(Vector3.Dot(panned.Target, right) < Vector3.Dot(origin, right), "dragging right must move the target along -right");
        float height = panned.Target.Y;
        panned.Pan(0f, 10f);
        Check.Require(panned.Target.Y > height, "dragging down must move the target along +up");
        Check.Require(Vector3.Dot(panned.Right, right) > 0.99f, "panning must not turn the camera");

        // Move: forward slides along the ground, up is world +Y.
        var moved = new ViewportCamera();
        float speed = moved.Distance * 0.6f;
        var flat = Vector3.Normalize(new Vector3(moved.Forward.X, 0f, moved.Forward.Z));
        origin = moved.Target;
        moved.Move(1f, 0f, 0f, 1f);
        Check.Near(origin.Y, moved.Target.Y, 0.0001f, "moving forward must not change the target's height");
        var step = moved.Target - origin;
        Check.Near(speed, step.Length(), 0.001f, "the forward step at distance 60");
        Check.Require(Vector3.Dot(step, flat) > 0f, "moving forward must follow the horizontal view direction");
        origin = moved.Target;
        moved.Move(0f, 0f, 1f, 1f);
        Check.Near(origin.Y + speed, moved.Target.Y, 0.001f, "moving up must raise the target by the speed");
        origin = moved.Target;
        moved.Move(0f, 1f, 0f, 1f);
        Check.Require(Vector3.Dot(moved.Target - origin, Vector3.Cross(flat, Vector3.UnitY)) > 0f, "moving right must follow cross(forward, +Y)");

        // The ground rule is suspended in the underground view and re-applied when it ends.
        var diving = new ViewportCamera();
        diving.Move(0f, 0f, -1f, 1f);
        Check.Require(diving.Target.Y >= 0f, "above ground, moving down must stop at the ground");
        diving.AllowBelowGround = true;
        diving.Move(0f, 0f, -1f, 1f);
        Check.Require(diving.Target.Y < -1f, $"in the underground view, moving down must go below ground, got {diving.Target.Y}");
        diving.Target = new Vector3(3f, -20f, 4f);
        Check.Near(-20f, diving.Target.Y, 0.0001f, "in the underground view the target may sit far below ground");
        diving.AllowBelowGround = false;
        Check.Require(diving.Target.Y >= 0f && diving.Eye.Y >= ViewportCamera.MinEyeHeight - 0.0001f, "leaving the underground view lifts the camera back above ground");
        Check.Near(new Vector3(3f, diving.Target.Y, 4f), diving.Target, 0.0001f, "lifting the camera keeps its ground position");

        // Fit on the fixture bounds keeps all eight corners inside the clip volume.
        var model = NmfReader.Read(Fixtures.BuildingFile("two_floor_test.nmf"));
        var fitted = new ViewportCamera();
        fitted.Fit(model.Bounds);
        Check.Near(model.Bounds.Center, fitted.Target, 0.001f, "Fit centres the target");
        const float aspect = 1100f / 700f;
        var viewProjection = fitted.ViewProjection(aspect);
        for (int corner = 0; corner < 8; corner++)
        {
            var point = new Vector3(
                (corner & 1) == 0 ? model.Bounds.Min.X : model.Bounds.Max.X,
                (corner & 2) == 0 ? model.Bounds.Min.Y : model.Bounds.Max.Y,
                (corner & 4) == 0 ? model.Bounds.Min.Z : model.Bounds.Max.Z);
            var clip = Vector4.Transform(new Vector4(point, 1f), viewProjection);
            Check.Require(clip.W > 0f, $"corner {corner} is behind the camera: {clip}");
            Check.Require(MathF.Abs(clip.X) <= clip.W && MathF.Abs(clip.Y) <= clip.W, $"corner {corner} is outside the frustum: {clip}");
            Check.Require(clip.Z >= 0f && clip.Z <= clip.W, $"corner {corner} is outside the depth range: {clip}");
        }
    }

    public static void Scene()
    {
        string gameRoot = Fixtures.GameRoot;
        var building = BuildingStore.Load(Fixtures.Building, gameRoot);
        var scene = BuildingScene.Load(building);

        Check.Equal(4, scene.Meshes.Count, "mesh count");
        foreach (var mesh in scene.Meshes)
        {
            Check.Equal(mesh.Mesh.VertexCount * 8, mesh.Interleaved.Length, $"{mesh.Mesh.Name} interleaved length");
            Check.Equal(mesh.Mesh.Indices.Length, mesh.Indices.Length, $"{mesh.Mesh.Name} index count unchanged");
        }
        var ground = scene.Meshes[0];
        Check.Equal("ground_slab", ground.Mesh.Name, "the first mesh is ground_slab");
        Check.Equal(36, ground.Mesh.Indices.Length, "ground_slab index count");
        Check.Equal(12, ground.Mesh.TriangleCount, "ground_slab triangle count");
        Check.Equal(18, ground.EdgeIndices.Length / 2, "ground_slab unique edge count");

        // The edge builder on a single quad yields its four sides plus one diagonal = 5 edges.
        var quad = new SceneMesh("quad",
            [new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(1f, 0f, 1f), new Vector3(0f, 0f, 1f)],
            [Vector3.UnitY, Vector3.UnitY, Vector3.UnitY, Vector3.UnitY],
            null, null,
            [new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f)],
            [0, 1, 2, 0, 2, 3], [new SceneRange(0, 6, 0)], Bounds3.FromPoints([new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 1f)]));
        Check.Equal(5, BuildingScene.BuildEdges(quad).Length / 2, "a quad has 5 unique edges");

        Check.Equal(1, scene.Materials.Count, "material count");
        var material = scene.Materials[0];
        Check.Equal("two_floor_test", material.Name, "material 0 name");
        Check.Require(material.Diffuse != null, "material 0 has a decoded diffuse texture");
        Check.Equal(1024, material.Diffuse!.Width, "texture width");
        Check.Equal(1024, material.Diffuse.Height, "texture height");
        Check.Require(material.Problem == null, "material 0 has no problem");

        // A texture that resolves to a file that does not exist becomes a grey fallback, not an exception.
        var model = NmfReader.Read(Fixtures.BuildingFile("two_floor_test.nmf"));
        var definition = new MaterialDefinition("mat", "missing.dds", false, null);
        var brokenTexture = new TextureRef("mat", "missing.dds",
            Path.Combine(Path.GetTempPath(), "building-editor-absent-" + Guid.NewGuid().ToString("N") + ".dds"), null);
        var syntheticLocation = new BuildingLocation(BuildingSource.Wip, "synthetic", "", "(synthetic)", "(synthetic)", null, null, "(synthetic)", null, true, true, 0, null);
        var broken = new LoadedBuilding("(synthetic)", "(synthetic)", [], "", RenderConfig.Empty, "(synthetic)", null, model, [definition], [brokenTexture], syntheticLocation, true);
        var brokenMaterial = BuildingScene.Load(broken).Materials[0];
        Check.Require(brokenMaterial.Diffuse == null, "a missing texture file decodes to null");
        Check.Require(brokenMaterial.Problem != null, "a missing texture file reports a problem");
        Check.Near(new Vector4(0.75f, 0.75f, 0.75f, 1f), brokenMaterial.Color, 0.0001f, "the fallback colour is light grey");
    }

    public static void Grid()
    {
        var model = NmfReader.Read(Fixtures.BuildingFile("two_floor_test.nmf"));
        var lines = BuildingScene.GridLines(model.Bounds, out int minorCount);
        Check.Equal(0, lines.Length % 6, "the grid is a multiple of 6 floats");
        Check.Require(minorCount > 0, "the grid has minor lines");
        Check.Require(minorCount % 2 == 0, "minor line vertices come in pairs");
        Check.Require(minorCount < lines.Length / 3, "the grid has major lines too");

        bool majorX0 = false, majorZ0 = false;
        for (int at = minorCount; at + 5 < lines.Length; at += 6)
        {
            float x0 = lines[at], y0 = lines[at + 1], z0 = lines[at + 2];
            float x1 = lines[at + 3], y1 = lines[at + 4], z1 = lines[at + 5];
            bool atGround = MathF.Abs(y0) < 1e-4f && MathF.Abs(y1) < 1e-4f;
            if (atGround && MathF.Abs(x0 - x1) < 1e-4f && MathF.Abs(x0) < 1e-4f) majorX0 = true;
            if (atGround && MathF.Abs(z0 - z1) < 1e-4f && MathF.Abs(z0) < 1e-4f) majorZ0 = true;
        }
        Check.Require(majorX0, "a major line at x = 0");
        Check.Require(majorZ0, "a major line at z = 0");
    }

    public static void PickRay()
    {
        var building = BuildingStore.Load(Fixtures.Building, Fixtures.GameRoot);
        var scene = BuildingScene.Load(building);
        var upper = building.Model.Meshes.First(m => m.Name == "upper_slab");
        var centre = upper.Bounds.Center;
        var down = Ray.Create(new Vector3(centre.X, upper.Bounds.Max.Y + 1f, centre.Z), -Vector3.UnitY);

        Check.Require(scene.Pick(down, float.PositiveInfinity, out var hit, out int triangle, out float distance), "a downward ray hits something");
        Check.Equal("upper_slab", hit.Mesh.Name, "the ray hits upper_slab first");

        if (scene.Pick(down, 1f, out var cut, out _, out _))
            Check.Require(cut.Mesh.Name != "upper_slab", "with the cut at 1 the hit is not upper_slab");
    }

    public static void Shader()
    {
        var es = new GlVersion(GlProfileType.OpenGLES, 3, 0);
        var desktop = new GlVersion(GlProfileType.OpenGL, 3, 2);

        var esVertex = ShaderDialect.Adapt(Shaders.MeshVertex, es, fragmentStage: false);
        Check.Require(esVertex.StartsWith("#version 100\n", StringComparison.Ordinal), "the ES vertex shader starts with #version 100");
        Check.Require(esVertex.Contains("attribute", StringComparison.Ordinal), "the ES shader keeps attribute");
        Check.Require(esVertex.Contains("varying", StringComparison.Ordinal), "the ES shader keeps varying");

        var desktopFragment = ShaderDialect.Adapt(Shaders.MeshFragment, desktop, fragmentStage: true);
        Check.Require(desktopFragment.StartsWith("#version 150\n", StringComparison.Ordinal), "the desktop fragment shader starts with #version 150");
        Check.Require(!desktopFragment.Contains("attribute", StringComparison.Ordinal), "no attribute token remains");
        Check.Require(!desktopFragment.Contains("varying", StringComparison.Ordinal), "no varying token remains");
        Check.Require(!desktopFragment.Contains("gl_FragColor", StringComparison.Ordinal), "no gl_FragColor remains");
        Check.Require(!desktopFragment.Contains("texture2D(", StringComparison.Ordinal), "no texture2D( remains");
        Check.Equal(1, Count(desktopFragment, "out vec4 fragColor"), "exactly one out vec4 fragColor");
    }

    public static void Bindings()
    {
        Check.Equal(0x0BE2, GlBindings.GL_BLEND, "GL_BLEND");
        Check.Equal(1, GlBindings.GL_LINES, "GL_LINES");
        Check.Equal(0x2901, GlBindings.GL_REPEAT, "GL_REPEAT");
        Check.Equal(0x0CF5, GlBindings.GL_UNPACK_ALIGNMENT, "GL_UNPACK_ALIGNMENT");
    }

    static int Count(string text, string token)
    {
        int count = 0;
        for (int i = 0; (i = text.IndexOf(token, i, StringComparison.Ordinal)) >= 0; i += token.Length) count++;
        return count;
    }
}
