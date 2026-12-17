using System.Numerics;
using Avalonia;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>
/// The self-test suite behind <c>buildingEditor.exe --self-test</c>. Every check prints one line;
/// the last line is the tally. A check that throws is a failure, a check whose fixture file is
/// missing is a skip. The window contents are covered here too: the store load, the mesh summary
/// lines and the texture resolution all run through the same code the window uses.
/// </summary>
public static class BuildingEditorTests
{
    /// <summary>
    /// Set by the App host before <see cref="RunUi"/> so the headless session has Skia rendering
    /// and the Fluent theme. The Editor assembly itself references only Avalonia and
    /// Avalonia.Headless, so it cannot build a themed, Skia-backed <see cref="AppBuilder"/> on its own.
    /// </summary>
    public static Func<AppBuilder>? HeadlessAppBuilder { get; set; }

    public static int Run(string? gameRoot)
    {
        Fixtures.Initialise(gameRoot);
        var checks = new (string Name, Action Body)[]
        {
            ("nmf.synthetic", NmfTests.Synthetic),
            ("nmf.fixture", NmfTests.Fixture),
            ("nmf.samples", NmfTests.Samples),
            ("nmf.native", NmfTests.Native),
            ("dds.blocks", DdsTests.Blocks),
            ("dds.fixture", DdsTests.Fixture),
            ("mtl.parse", MaterialTests.Mtl),
            ("renderconfig.parse", MaterialTests.RenderConfig),
            ("store.load", StoreTests.Load),
            ("sources.natural", SourceTests.Natural),
            ("sources.listing", SourceTests.Listing),
            ("sources.native", SourceTests.Native),
            ("sources.native.disabled", SourceTests.NativeDisabled),
            ("sources.workshop", SourceTests.Workshop),
            ("sources.workshopconfig", SourceTests.WorkshopConfig),
            ("text.roundtrip", DocumentTests.Roundtrip),
            ("document.parse", DocumentTests.Parse),
            ("document.edit", DocumentTests.Edit),
            ("worldlight.catalogue", WorldLightCatalogueTests.InstalledCatalogue),
            ("worldlight.blocks", WorldLightBlockTests.Run),
            ("document.jsport", JavascriptPortTests.Ported),
            ("document.shipped", DocumentTests.Shipped),
            ("objects.spatial", ObjectSpatialTests.Spatial),
            ("objects.snap", ObjectSnapTests.Snap),
            ("objects.connections", ObjectConnectionTests.Connections),
            ("objects.assemblies", ObjectAssemblyTests.Assemblies),
            ("objects.markers", ObjectMarkerTests.Markers),
            ("objects.underground", ObjectUndergroundTests.Underground),
            ("objects.shipped", ObjectShippedTests.Shipped),
            ("schema.load", SchemaTests.Load),
            ("schema.defaults", SchemaTests.Defaults),
            ("values", ValuesTests.Values),
            ("history", HistoryTests.History),
            ("problems", ProblemsTests.Problems),
            ("atomic", AtomicTests.Atomic),
            ("pathguard", MaterialTests.PathGuard),
            ("roads.parse", RoadTests.Parse),
            ("roads.geometry", RoadTests.Geometry),
            ("roads.generate", RoadTests.Generate),
            ("roads.cut", RoadTests.Cut),
            ("roads.block", RoadTestsBlock.Block),
            ("roads.graph", RoadTestsBlock.Graph),
            ("roads.problems", RoadTestsBlock.Problems),
            ("routing.graph-overlay-ramp", BuildingRoutingOverlayTests.Ramp),
            ("routing.directional-road-surfaces", BuildingRoutingOverlayTests.DirectionalSurfaces),
            ("routing.paired-through-aisles", BuildingRoutingOverlayTests.PairedThroughAisles),
            ("routing.shared-roads-and-spot-access", BuildingGraphLaneUsageTests.SharedRoadsAndSpotAccess),
            ("routing.enhanced-discovery", BuildingGraphSidecarTests.Discovery),
            ("routing.before-sync", InfrastructureGraphTests.MissingLibrary),
            ("routing.infrastructure", () =>
            {
                if (string.IsNullOrWhiteSpace(gameRoot) || !File.Exists(BuildingGraphNative.LibraryPath(gameRoot)))
                    throw new SkipCheckException("Infrastructure is not installed.");
                InfrastructureGraphTests.NativeApi3(gameRoot);
            }),
            ("routing.legacy-format-and-numbering", LegacyGraphTests.FormatAndNumbering),
            ("routing.legacy-ini-edits", LegacyGraphTests.IniEdits),
            ("routing.legacy-delete-and-renumber", LegacyGraphTests.DeleteAndRenumber),
            ("routing.legacy-editor-save", LegacyGraphTests.EditorSave),
            ("geometry", ViewportTests.Geometry),
            ("camera", ViewportTests.Camera),
            ("viewport.scene", ViewportTests.Scene),
            ("viewport.grid", ViewportTests.Grid),
            ("viewport.pick", ViewportTests.PickRay),
            ("viewport.shader", ViewportTests.Shader),
            ("viewport.bindings", ViewportTests.Bindings),
            ("convert.obj", ConvertTests.Obj),
            ("convert.writer", ConvertTests.Writer),
            ("convert.python-identity", ConvertTests.PythonIdentity),
            ("convert.official-tolerance", ConvertTests.OfficialTolerance),
            ("convert.launcher", ConvertTests.Launcher),
            ("convert.dds", ConvertAssetTests.Dds),
            ("convert.mtl", ConvertAssetTests.Mtl),
            ("convert.renderconfig", ConvertAssetTests.RenderConfig),
            ("convert.flow", ConvertAssetTests.Flow),
            ("convert.gltf", GltfConvertTests.Gltf),
            ("convert.gltf-vs-obj", GltfConvertTests.GltfVsObj),
            ("transform.rotate", SceneTransformTests.Rotate),
            ("transform.scale", SceneTransformTests.Scale),
            ("transform.node", SceneTransformTests.Node),
            ("transform.writer", SceneTransformTests.Writer),
            ("transform.ranges", SceneTransformTests.Ranges),
            ("gizmo.math", GizmoMathTests.Rules),
            ("spatial.transform", SpatialTransformTests.Transform),
        };

        int passed = 0, failed = 0, skipped = 0;
        foreach (var (name, body) in checks)
        {
            try
            {
                body();
                Console.WriteLine($"PASS {name}");
                passed++;
            }
            catch (SkipCheckException skip)
            {
                Console.WriteLine($"SKIP {name}: {skip.Message}");
                skipped++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL {name}: {ex.Message}");
                EditorLog.WriteException($"FAIL {name}", ex);   // Full trace, to the log or stderr.
                failed++;
            }
        }
        Console.WriteLine($"{passed}/{checks.Length} checks, {failed} failed, {skipped} skipped");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// The headless UI smoke test behind <c>--ui-smoke-test &lt;dir&gt;</c>: opens the editor in a
    /// headless Avalonia session with real Skia drawing, runs six checks and writes two screenshots.
    /// Returns 0 only when every check passed.
    /// </summary>
    public static int RunUi(string outputDirectory) => UiSmokeTests.Run(outputDirectory);
}

/// <summary>The model transform controls: rotation about the origin, uniform scale, one node at a
/// time (the transform gizmo, UI-R19), and the writer round trip over the reader's model (with
/// per-range sub-groups and odd triangle counts).</summary>
internal static class SceneTransformTests
{
    public static void Rotate()
    {
        var model = Box();
        var src = model.Meshes[0];
        var rotated = SceneTransform.Rotate(model, SceneTransform.Axis.Y, 90);
        var dst = rotated.Meshes[0];
        for (int i = 0; i < src.Positions.Length; i++)
        {
            var p = src.Positions[i];
            Check.Equal(new Vector3(p.Z, p.Y, -p.X), dst.Positions[i], $"corner {i} after +90 Y");
            var n = src.Normals[i];
            Check.Near(new Vector3(n.Z, n.Y, -n.X), dst.Normals[i], 0.0001f, $"normal {i} after +90 Y");
        }

        var four = model;
        for (int t = 0; t < 4; t++) four = SceneTransform.Rotate(four, SceneTransform.Axis.Y, 90);
        for (int i = 0; i < src.Positions.Length; i++)
            Check.Equal(src.Positions[i], four.Meshes[0].Positions[i], $"four turns reproduce corner {i}");

        Check.Equal(new Vector3(model.Bounds.Min.Z, model.Bounds.Min.Y, -model.Bounds.Max.X), rotated.Bounds.Min, "rotated bounds min");
        Check.Equal(new Vector3(model.Bounds.Max.Z, model.Bounds.Max.Y, -model.Bounds.Min.X), rotated.Bounds.Max, "rotated bounds max");
    }

    public static void Scale()
    {
        var model = Box();
        var scaled = SceneTransform.Scale(model, 2);
        Check.Equal(new Vector3(model.Bounds.Min.X * 2, model.Bounds.Min.Y * 2, model.Bounds.Min.Z * 2), scaled.Bounds.Min, "scaled bounds min");
        Check.Equal(new Vector3(model.Bounds.Max.X * 2, model.Bounds.Max.Y * 2, model.Bounds.Max.Z * 2), scaled.Bounds.Max, "scaled bounds max");
        for (int i = 0; i < model.Meshes[0].Normals.Length; i++)
            Check.Equal(model.Meshes[0].Normals[i], scaled.Meshes[0].Normals[i], $"normal {i} unchanged by a uniform scale");

        Reject(() => SceneTransform.Scale(model, 0), "a zero scale factor");
        Reject(() => SceneTransform.Scale(model, -1), "a negative scale factor");
        Reject(() => SceneTransform.Scale(model, double.NaN), "a NaN scale factor");
        Reject(() => SceneTransform.Scale(model, double.PositiveInfinity), "an infinite scale factor");
    }

    /// <summary>One node at a time (UI-R19-D): only that mesh moves, the untouched ones pass through by
    /// reference, the model bounds follow, a rotation about a node's own centre keeps that centre and
    /// swaps its extents, a non-uniform scale keeps an axis-aligned box's normals unit axis vectors
    /// (the inverse-transpose rule), and a null index is the whole-model transform to the vertex.</summary>
    public static void Node()
    {
        var model = TwoBoxes();
        var mesh0 = model.Meshes[0];
        var mesh1 = model.Meshes[1];

        var moved = SceneTransform.Transform(model, Matrix4x4.CreateTranslation(1f, 0f, 0f), 1);
        Check.Require(ReferenceEquals(mesh0, moved.Meshes[0]), "a node that is not transformed passes through by reference");
        for (int i = 0; i < mesh1.Positions.Length; i++)
            Check.Equal(mesh1.Positions[i] + new Vector3(1f, 0f, 0f), moved.Meshes[1].Positions[i], $"node 1 position {i} after +1 X");
        Check.Equal(mesh1.Bounds.Min + new Vector3(1f, 0f, 0f), moved.Meshes[1].Bounds.Min, "node 1 bounds min after +1 X");
        Check.Equal(mesh1.Bounds.Max + new Vector3(1f, 0f, 0f), moved.Meshes[1].Bounds.Max, "node 1 bounds max after +1 X");
        Check.Equal(mesh0.Bounds, moved.Meshes[0].Bounds, "node 0's bounds are untouched");
        Check.Equal(model.Bounds.Max.X + 1f, moved.Bounds.Max.X, "the model bounds follow the moved node");
        Check.Equal(model.Bounds.Min.X, moved.Bounds.Min.X, "the model bounds keep the node that stayed");

        var centre1 = mesh1.Bounds.Center;
        var rotated = SceneTransform.Transform(model, GizmoMath.RotateMatrix(centre1, Vector3.UnitY, MathF.PI / 2f), 1);
        Check.Near(centre1, rotated.Meshes[1].Bounds.Center, 1e-4f, "rotating a node about its own centre keeps that centre");
        Check.Near(mesh1.Bounds.Extent.Z, rotated.Meshes[1].Bounds.Extent.X, 1e-4f, "the rotated node's X extent is its old Z extent");
        Check.Near(mesh1.Bounds.Extent.X, rotated.Meshes[1].Bounds.Extent.Z, 1e-4f, "the rotated node's Z extent is its old X extent");
        Check.Equal(mesh0.Bounds, rotated.Meshes[0].Bounds, "the other node is untouched by a node rotation");

        var centre0 = mesh0.Bounds.Center;
        var scaled = SceneTransform.Transform(model, GizmoMath.ScaleMatrix(centre0, new Vector3(2f, 1f, 1f)), 0);
        Check.Near(mesh0.Bounds.Extent.X * 2f, scaled.Meshes[0].Bounds.Extent.X, 1e-4f, "scaling a node by (2,1,1) doubles its X extent");
        Check.Near(mesh0.Bounds.Extent.Y, scaled.Meshes[0].Bounds.Extent.Y, 1e-4f, "a (2,1,1) scale leaves the node's Y extent");
        Check.Near(mesh0.Bounds.Extent.Z, scaled.Meshes[0].Bounds.Extent.Z, 1e-4f, "a (2,1,1) scale leaves the node's Z extent");
        Check.Near(centre0, scaled.Meshes[0].Bounds.Center, 1e-4f, "scaling about the node's centre keeps that centre");
        Check.Equal(mesh1.Bounds, scaled.Meshes[1].Bounds, "the other node is untouched by a node scale");
        foreach (var normal in scaled.Meshes[0].Normals)
            Check.Require(IsUnitAxis(normal), $"the inverse transpose keeps the box's normals unit axis vectors, got {normal}");

        var matrix = Matrix4x4.CreateScale(1.5f) * Matrix4x4.CreateTranslation(2f, 3f, 4f);
        var all = SceneTransform.Transform(model, matrix, null);
        var whole = SceneTransform.Transform(model, matrix);
        for (int m = 0; m < model.Meshes.Count; m++)
        {
            for (int i = 0; i < model.Meshes[m].Positions.Length; i++)
            {
                Check.Equal(whole.Meshes[m].Positions[i], all.Meshes[m].Positions[i], $"mesh {m} position {i} with a null index");
                Check.Equal(whole.Meshes[m].Normals[i], all.Meshes[m].Normals[i], $"mesh {m} normal {i} with a null index");
            }
            Check.Equal(whole.Meshes[m].Bounds, all.Meshes[m].Bounds, $"mesh {m} bounds with a null index");
        }
        Check.Equal(whole.Bounds, all.Bounds, "a null index is the whole-model transform");
    }

    /// <summary>True when a vector is one of the six unit axis directions (within 1e-4).</summary>
    static bool IsUnitAxis(Vector3 v)
    {
        float x = MathF.Abs(v.X), y = MathF.Abs(v.Y), z = MathF.Abs(v.Z);
        float sum = x + y + z;
        float largest = MathF.Max(x, MathF.Max(y, z));
        return MathF.Abs(largest - 1f) <= 1e-4f && MathF.Abs(sum - 1f) <= 1e-4f;
    }

    public static void Writer()
    {
        string python = Fixtures.SamplesDirectory(Path.Combine(Fixtures.SamplesRoot, "python"));
        RoundTrip(NmfReader.Read(Fixtures.File(Path.Combine(python, "cube.py.nmf"))), "cube.py.nmf");

        string fixture = Path.Combine(Fixtures.Building, "two_floor_test.nmf");
        if (File.Exists(fixture))
            RoundTrip(NmfReader.Read(fixture), "two_floor_test.nmf");
    }

    static void RoundTrip(SceneModel model, string name)
    {
        var rotated = SceneTransform.Rotate(model, SceneTransform.Axis.Y, 90);
        var readBack = NmfReader.Read(NmfWriter.Write(rotated), name + "-rotated.nmf");
        Check.Near(rotated.Bounds.Min, readBack.Bounds.Min, 0.001f, $"{name} rotated bounds min");
        Check.Near(rotated.Bounds.Max, readBack.Bounds.Max, 0.001f, $"{name} rotated bounds max");
        Check.Equal(model.Meshes.Count, readBack.Meshes.Count, $"{name} mesh count");
        for (int i = 0; i < model.Meshes.Count; i++)
        {
            Check.Equal(model.Meshes[i].Name, readBack.Meshes[i].Name, $"{name} mesh {i} name");
            Check.Equal(model.Meshes[i].VertexCount, readBack.Meshes[i].VertexCount, $"{name} mesh {i} vertex count");
            Check.Equal(model.Meshes[i].TriangleCount, readBack.Meshes[i].TriangleCount, $"{name} mesh {i} triangle count");
        }
    }

    public static void Ranges()
    {
        // Mesh 1: two ranges over six triangles (even count).
        var p1 = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 0, 3), new Vector3(0, 0, 3) };
        var n1 = new[] { Vector3.UnitY, Vector3.UnitY, Vector3.UnitY, Vector3.UnitY };
        var u1 = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        var i1 = new ushort[] { 0, 1, 2, 0, 2, 3, 0, 1, 2, 0, 2, 3, 0, 1, 2, 0, 2, 3 };
        var r1 = new[] { new SceneRange(0, 9, 0), new SceneRange(9, 9, 1) };
        var mesh1 = new SceneMesh("two_range", p1, n1, null, null, u1, i1, r1, Bounds3.FromPoints(p1));

        // Mesh 2: an odd triangle count (one triangle).
        var p2 = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1) };
        var n2 = new[] { Vector3.UnitY, Vector3.UnitY, Vector3.UnitY };
        var i2 = new ushort[] { 0, 1, 2 };
        var mesh2 = new SceneMesh("odd", p2, n2, null, null, null, i2, new[] { new SceneRange(0, 3, 0) }, Bounds3.FromPoints(p2));

        var model = new SceneModel(NmfReader.NativeSignature, new[] { "a", "b" }, new[] { mesh1, mesh2 }, Bounds3.FromPoints(p1).Union(Bounds3.FromPoints(p2)));
        var readBack = NmfReader.Read(NmfWriter.Write(model), "ranges.nmf");

        Check.Equal(NmfReader.FromObjSignature, readBack.Signature, "the writer always emits fromObj");
        Check.Equal(2, readBack.Meshes.Count, "two meshes read back");
        Check.Equal(model.MaterialNames.Count, readBack.MaterialNames.Count, "material name count round-trips");
        for (int m = 0; m < model.MaterialNames.Count; m++)
            Check.Equal(model.MaterialNames[m], readBack.MaterialNames[m], $"material {m} name");

        var rb1 = readBack.Meshes[0];
        Check.Equal(p1.Length, rb1.Positions.Length, "mesh 1 vertex count");
        for (int i = 0; i < p1.Length; i++)
            Check.Equal(p1[i], rb1.Positions[i], $"mesh 1 position {i}");
        Check.Equal(i1.Length, rb1.Indices.Length, "mesh 1 index count");
        for (int i = 0; i < i1.Length; i++)
            Check.Equal(i1[i], rb1.Indices[i], $"mesh 1 index {i}");
        Check.Equal(2, rb1.Ranges.Length, "mesh 1 has two ranges");
        for (int r = 0; r < r1.Length; r++)
        {
            Check.Equal(r1[r].FirstIndex, rb1.Ranges[r].FirstIndex, $"mesh 1 range {r} first index");
            Check.Equal(r1[r].IndexCount, rb1.Ranges[r].IndexCount, $"mesh 1 range {r} index count");
            Check.Equal(r1[r].MaterialIndex, rb1.Ranges[r].MaterialIndex, $"mesh 1 range {r} material index");
        }

        var rb2 = readBack.Meshes[1];
        Check.Equal(p2.Length, rb2.Positions.Length, "mesh 2 vertex count");
        Check.Equal(i2.Length, rb2.Indices.Length, "mesh 2 index count (odd triangle)");
        Check.Equal(1, rb2.Ranges.Length, "mesh 2 has one range");
        Check.Equal(0, rb2.Ranges[0].MaterialIndex, "mesh 2 range material index");

        // A single-range even-count mesh writes the same bytes as the OBJ path (round-trip identity).
        var obj = ObjReader.Parse("v 0 0 0\nv 2 0 0\nv 2 0 3\nv 0 0 3\nf 1 2 3 4\n", "single.obj");
        byte[] viaObj = NmfWriter.Write(obj);
        byte[] viaScene = NmfWriter.Write(NmfReader.Read(viaObj, "single.nmf"));
        Check.Require(viaObj.AsSpan().SequenceEqual(viaScene), "a single-range mesh writes the same bytes via Write(SceneModel)");
    }

    static SceneModel Box()
    {
        var positions = new[]
        {
            new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 0, 3), new Vector3(0, 0, 3),
            new Vector3(0, 2, 0), new Vector3(2, 2, 0), new Vector3(2, 2, 3), new Vector3(0, 2, 3),
        };
        var normals = new[]
        {
            new Vector3(0, 0, -1), new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(-1, 0, 0),
            new Vector3(0, 1, 0), new Vector3(0, -1, 0), new Vector3(0, 1, 0), new Vector3(0, 0, -1),
        };
        var indices = new ushort[] { 0, 1, 2, 0, 2, 3 };
        var mesh = new SceneMesh("box", positions, normals, null, null, null, indices,
            new[] { new SceneRange(0, indices.Length, 0) }, Bounds3.FromPoints(positions));
        return new SceneModel(NmfReader.FromObjSignature, new[] { "mat" }, new[] { mesh }, Bounds3.FromPoints(positions));
    }

    /// <summary>Two axis-aligned boxes as two nodes (node 0 at x 0..2, node 1 at x 4..6, so the model
    /// bounds tell the two apart), each with one unit axis normal per corner.</summary>
    static SceneModel TwoBoxes()
    {
        var first = BoxMesh("first", new Vector3(0f, 0f, 0f), new Vector3(2f, 2f, 3f));
        var second = BoxMesh("second", new Vector3(4f, 0f, 1f), new Vector3(6f, 3f, 5f));
        return new SceneModel(NmfReader.FromObjSignature, new[] { "mat" }, new[] { first, second },
            first.Bounds.Union(second.Bounds));
    }

    static SceneMesh BoxMesh(string name, Vector3 min, Vector3 max)
    {
        var positions = new[]
        {
            new Vector3(min.X, min.Y, min.Z), new Vector3(max.X, min.Y, min.Z),
            new Vector3(max.X, min.Y, max.Z), new Vector3(min.X, min.Y, max.Z),
            new Vector3(min.X, max.Y, min.Z), new Vector3(max.X, max.Y, min.Z),
            new Vector3(max.X, max.Y, max.Z), new Vector3(min.X, max.Y, max.Z),
        };
        var normals = new[]
        {
            new Vector3(0, 0, -1), new Vector3(1, 0, 0), new Vector3(0, 0, 1), new Vector3(-1, 0, 0),
            new Vector3(0, 1, 0), new Vector3(0, -1, 0), new Vector3(0, 1, 0), new Vector3(0, 0, -1),
        };
        var indices = new ushort[] { 0, 1, 2, 0, 2, 3 };
        return new SceneMesh(name, positions, normals, null, null, null, indices,
            new[] { new SceneRange(0, indices.Length, 0) }, Bounds3.FromPoints(positions));
    }

    static void Reject(Action action, string what)
    {
        try { action(); }
        catch (ArgumentOutOfRangeException) { return; }
        catch (Exception ex) { throw new Exception($"{what}: threw {ex.GetType().Name} instead of ArgumentOutOfRangeException: {ex.Message}"); }
        throw new Exception("Accepted invalid input: " + what);
    }
}

/// <summary>
/// The transform gizmo's maths (UI-R19-D): the axis and plane drags, the screen-angle rule with its
/// sign convention, the scale ratio and the three snapping rules. The sentence the signs are written
/// from: a counter-clockwise drag while looking down an axis that points towards the viewer is a
/// positive right-handed rotation about it.
/// </summary>
internal static class GizmoMathTests
{
    public static void Rules()
    {
        // An axis move: a ray along -Z that passes 1 m above the X axis at x = 3.
        var beside = Ray.Create(new Vector3(3f, 1f, 5f), new Vector3(0f, 0f, -1f));
        Check.Near(3f, GizmoMath.AxisParameter(beside, Vector3.Zero, Vector3.UnitX), 1e-4f,
            "the axis parameter of a ray 1 m to the side of the X axis at x = 3");
        var along = Ray.Create(new Vector3(-5f, 0f, 0f), Vector3.UnitX);
        Check.Equal(7f, GizmoMath.AxisParameter(along, Vector3.Zero, Vector3.UnitX, 7f),
            "a ray that looks along the axis keeps the drag's last parameter");

        // A plane move on y = 0: straight down from (2, 4, -1).
        var down = Ray.Create(new Vector3(2f, 4f, -1f), new Vector3(0f, -1f, 0f));
        var hit = GizmoMath.PlaneHit(down, Vector3.Zero, Vector3.UnitY)
            ?? throw new Exception("a ray straight down must meet the ground plane");
        Check.Near(new Vector3(2f, 0f, -1f), hit, 1e-4f, "the plane hit under the pointer");
        Check.Require(GizmoMath.PlaneHit(Ray.Create(new Vector3(0f, 4f, 0f), Vector3.UnitX), Vector3.Zero, Vector3.UnitY) == null,
            "a ray parallel to the plane has no hit, so the drag keeps its delta");

        // Screen angles: y grows downwards, so a point above the centre is a quarter turn
        // counter-clockwise, which is positive.
        var centre = new Vector2(100f, 100f);
        Check.Near(MathF.PI / 2f, GizmoMath.ScreenAngle(new Vector2(100f, 40f), centre), 1e-5f, "a point above the centre is +90 degrees");
        Check.Near(0f, GizmoMath.ScreenAngle(new Vector2(160f, 100f), centre), 1e-5f, "a point to the right is 0 degrees");
        Check.Near(-MathF.PI / 2f, GizmoMath.ScreenAngle(new Vector2(100f, 160f), centre), 1e-5f, "a point below the centre is -90 degrees");

        // The wrap keeps an accumulating drag continuous across the -x axis; the interval is (-pi, pi].
        Check.Near(0.2f, GizmoMath.Wrap(0.2f), 1e-6f, "a small difference is left alone");
        Check.Near(-0.2f, GizmoMath.Wrap(MathF.PI * 2f - 0.2f), 1e-5f, "a difference just under a full turn wraps to a small negative one");
        Check.Near(MathF.PI, GizmoMath.Wrap(MathF.PI), 1e-6f, "+pi stays +pi");
        Check.Near(MathF.PI, GizmoMath.Wrap(-MathF.PI), 1e-6f, "-pi wraps to +pi");

        // The sign rule: the camera looks along -Z, so +Z points towards the viewer.
        var forward = new Vector3(0f, 0f, -1f);
        Check.Near(0.5f, GizmoMath.RotationAngle(0.5f, Vector3.UnitZ, forward), 1e-6f,
            "an axis towards the viewer takes the screen angle as it is");
        Check.Near(-0.5f, GizmoMath.RotationAngle(0.5f, -Vector3.UnitZ, forward), 1e-6f,
            "an axis pointing away from the viewer negates it");
        // ... and that positive rotation really does turn the model counter-clockwise on screen: with
        // +X to the right and +Y up, a quarter turn takes (1,0,0) to (0,1,0).
        var quarter = GizmoMath.RotateMatrix(Vector3.Zero, Vector3.UnitZ,
            GizmoMath.RotationAngle(MathF.PI / 2f, Vector3.UnitZ, forward));
        Check.Near(new Vector3(0f, 1f, 0f), Vector3.Transform(Vector3.UnitX, quarter), 1e-5f,
            "a counter-clockwise quarter drag turns +X onto +Y");
        // The pivot is kept: a rotation about (5, 0, 0) leaves that point where it is.
        var aboutPivot = GizmoMath.RotateMatrix(new Vector3(5f, 0f, 0f), Vector3.UnitY, MathF.PI / 2f);
        Check.Near(new Vector3(5f, 0f, 0f), Vector3.Transform(new Vector3(5f, 0f, 0f), aboutPivot), 1e-5f,
            "a rotation about a pivot leaves the pivot alone");
        var aboutPivotScale = GizmoMath.ScaleMatrix(new Vector3(5f, 0f, 0f), new Vector3(2f, 1f, 1f));
        Check.Near(new Vector3(5f, 0f, 0f), Vector3.Transform(new Vector3(5f, 0f, 0f), aboutPivotScale), 1e-5f,
            "a scale about a pivot leaves the pivot alone");
        Check.Near(new Vector3(7f, 0f, 0f), Vector3.Transform(new Vector3(6f, 0f, 0f), aboutPivotScale), 1e-5f,
            "a 2x scale about (5,0,0) takes (6,0,0) to (7,0,0)");

        // The scale ratio and its clamp.
        Check.Near(2f, GizmoMath.ScaleRatio(50f, 100f), 1e-5f, "twice the press radius is a ratio of 2");
        Check.Near(0.5f, GizmoMath.ScaleRatio(100f, 50f), 1e-5f, "half the press radius is a ratio of 0.5");
        Check.Near(GizmoMath.MaxScaleRatio, GizmoMath.ScaleRatio(1f, 1e6f), 1e-3f, "the ratio is clamped at 100");
        Check.Near(GizmoMath.MinScaleRatio, GizmoMath.ScaleRatio(1e6f, 1f), 1e-6f, "the ratio is clamped at 0.01");
        Check.Equal(1f, GizmoMath.ScaleRatio(0f, 80f), "a press on the pivot itself scales by 1");

        // Snapping: 0.5 m per axis, 5 degrees, 0.1 of a ratio, and free with a step of 0.
        Check.Equal(new Vector3(1.5f, 0f, -2f), GizmoMath.SnapMove(new Vector3(1.6f, 0.2f, -1.9f), 0.5f),
            "a move delta snaps to 0.5 m per axis");
        Check.Equal(new Vector3(1.6f, 0.2f, -1.9f), GizmoMath.SnapMove(new Vector3(1.6f, 0.2f, -1.9f), 0f),
            "a step of 0 moves freely");
        Check.Near(90f, GizmoMath.SnapRotation(88f * MathF.PI / 180f) * 180f / MathF.PI, 1e-3f,
            "88 degrees snaps to 90");
        Check.Near(-5f, GizmoMath.SnapRotation(-4f * MathF.PI / 180f) * 180f / MathF.PI, 1e-3f,
            "-4 degrees snaps to -5");
        Check.Near(2f, GizmoMath.SnapScale(1.97f), 1e-5f, "a scale ratio snaps to 0.1 steps");
        Check.Near(GizmoMath.ScaleSnapStep, GizmoMath.SnapScale(0.02f), 1e-5f,
            "a snapped ratio never collapses the model to nothing");

        // The gizmo's constant screen size: the world length of one pixel at the pivot's depth.
        Check.Near(60f * 2f * MathF.Tan(25f * MathF.PI / 180f) / 800f,
            GizmoMath.UnitsPerPixel(60f, 50f * MathF.PI / 180f, 800f), 1e-6f,
            "one pixel at 60 m under a 50 degree field of view over 800 px");
        Check.Equal(0f, GizmoMath.UnitsPerPixel(60f, 1f, 0f), "a viewport with no height has no scale yet");

        // The hit-test distances the gizmo's handles are picked with.
        Check.Near(4f, GizmoMath.PointSegmentPx(new Vector2(50f, 4f), new Vector2(0f, 0f), new Vector2(100f, 0f)), 1e-4f,
            "the distance from a point to the segment under it");
        Check.Near(10f, GizmoMath.PointSegmentPx(new Vector2(110f, 0f), new Vector2(0f, 0f), new Vector2(100f, 0f)), 1e-4f,
            "a point past the end of a segment measures to its end");
        var ring = new[] { new Vector2(10f, 0f), new Vector2(0f, 10f), new Vector2(-10f, 0f), new Vector2(0f, -10f) };
        Check.Near(5f, GizmoMath.PolylineDistancePx(new Vector2(15f, 0f), ring), 1e-4f,
            "the distance from a point to a closed polyline");
    }
}
