using System.Numerics;
using SharpGLTF.Memory;
using SharpGLTF.Schema2;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.BuildingEditor.Tests;

/// <summary>The glTF/GLB reader and converter: synthetic GLBs built with SharpGLTF's own toolkit,
/// node-transform baking, multi-primitive nodes, the embedded-texture / base-colour DDS path, and
/// agreement with the OBJ conversion of the shared fixture scene.</summary>
internal static class GltfConvertTests
{
    public static void Gltf()
    {
        // Three nodes: A translated and rotated (one primitive), B with two primitives, C mirrored
        // and stretched (scale -1, 1, 2, with normals). No materials, so every primitive shares the
        // one default material and the NMF writer has a material to index. The quad indices
        // [0,1,2, 0,2,3] give two (even) triangles per primitive.
        string path = Path.Combine(Path.GetTempPath(), "be-gltf-" + Guid.NewGuid().ToString("N") + ".glb");
        BuildNodesGlb(path);
        try
        {
            var model = GltfReader.Read(path, out var warnings, out _);

            Check.Equal(4, model.Meshes.Count, "one mesh per primitive");
            Check.Equal("A", model.Meshes[0].Name, "node A name");
            Check.Equal("B", model.Meshes[1].Name, "node B first primitive");
            Check.Equal("B_2", model.Meshes[2].Name, "node B second primitive");
            Check.Equal("C", model.Meshes[3].Name, "node C name");
            Check.Require(warnings.Any(w => w.Contains("has 2 primitives")), "a multi-primitive node warns");

            // Node C: the mirror flips the winding so the baked triangles keep facing the way the
            // baked normals point, and the stretched normal comes back unit length.
            var c = model.Meshes[3];
            Near(-1, c.Positions[1].X, 1e-5, "node C corner 1 X is mirrored");
            Check.Equal((0, 2, 1), c.Triangles[0], "node C's first triangle winding is flipped");
            Check.Equal((0, 3, 2), c.Triangles[1], "node C's second triangle winding is flipped");
            Near(0, c.Normals[0].X, 1e-5, "node C normal X");
            Near(0, c.Normals[0].Y, 1e-5, "node C normal Y");
            Near(1, c.Normals[0].Z, 1e-5, "node C normal Z stays unit under the stretch");

            // Node A's quad rotated 90 degrees about Z then translated (2,3,4):
            //   (0,0,0)->(2,3,4)  (1,0,0)->(2,4,4)  (1,1,0)->(1,4,4)  (0,1,0)->(1,3,4)
            (double X, double Y, double Z)[] expected =
            {
                (2, 3, 4), (2, 4, 4), (1, 4, 4), (1, 3, 4),
            };
            var a = model.Meshes[0];
            Check.Equal(4, a.Positions.Count, "node A has four corners");
            for (int i = 0; i < expected.Length; i++)
            {
                Near(expected[i].X, a.Positions[i].X, 1e-5, $"node A corner {i} X");
                Near(expected[i].Y, a.Positions[i].Y, 1e-5, $"node A corner {i} Y");
                Near(expected[i].Z, a.Positions[i].Z, 1e-5, $"node A corner {i} Z");
            }

            foreach (var mesh in model.Meshes)
                Check.Equal(0, mesh.Triangles.Count % 2, $"{mesh.Name} has an even triangle count");

            var loaded = NmfReader.Read(NmfWriter.Write(model), "gltf-output.nmf");
            Check.Equal(4, loaded.Meshes.Count, "four meshes read back");
            Check.Equal("A", loaded.Meshes[0].Name, "node A reads back");
            Check.Equal("B_2", loaded.Meshes[2].Name, "the suffixed primitive reads back");
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }

        // A glTF whose material has an embedded PNG base-colour texture, plus a second material with
        // only a base-colour factor. Converting with a decodeBytes seam writes two DDS files beside
        // the NMF and an MTL naming both.
        string dir = Path.Combine(Path.GetTempPath(), "be-gltf-tex-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string glb = Path.Combine(dir, "texmodel.glb");
            BuildTextureGlb(glb);
            RgbaImage? DecodeBytes(byte[] _) => Solid(8, 8);
            var result = ModelConverter.ConvertGltf(glb, dir, Fixtures.MediaRoot, decodeBytes: DecodeBytes);

            Check.Require(File.Exists(result.NmfPath), "the NMF was written");
            Check.Require(File.Exists(result.MtlPath), "the MTL was written");
            Check.Equal(2, result.TexturePaths.Count, "two textures written");
            Check.Require(File.Exists(Path.Combine(dir, "texmodel_texmat.dds")), "the texture DDS beside the NMF");
            Check.Require(File.Exists(Path.Combine(dir, "texmodel_solid.dds")), "the solid base-colour DDS beside the NMF");

            string mtl = File.ReadAllText(result.MtlPath);
            Check.Require(mtl.Contains("$SUBMATERIAL texmat"), "the MTL names the textured material");
            Check.Require(mtl.Contains("$SUBMATERIAL solid"), "the MTL names the solid material");
            Check.Require(mtl.Contains("texmodel_texmat.dds"), "the MTL names the texture DDS");
            Check.Require(mtl.Contains("texmodel_solid.dds"), "the MTL names the solid DDS");

            // The linear factor (0.25, 0.5, 0.75) is stored sRGB-encoded, as a base-colour texture
            // would be: (137, 188, 225) before the DXT1 5-6-5 quantisation.
            var solidDds = DdsImage.Decode(File.ReadAllBytes(Path.Combine(dir, "texmodel_solid.dds")), "texmodel_solid.dds");
            Check.Equal(4, solidDds.Width, "the solid DDS is 4 wide");
            Check.Require(Math.Abs(solidDds.Rgba[0] - 137) <= 8 && Math.Abs(solidDds.Rgba[1] - 188) <= 8 && Math.Abs(solidDds.Rgba[2] - 225) <= 8,
                $"the solid DDS holds the sRGB-encoded factor: got ({solidDds.Rgba[0]}, {solidDds.Rgba[1]}, {solidDds.Rgba[2]})");
            Check.Equal("a_b_c", ModelConverter.SafeFileStem("a b/c"), "a material name becomes a safe file stem");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    public static void GltfVsObj()
    {
        string glb = Fixtures.File(Path.Combine(Fixtures.GameRoot, "WorldOverhaul", "src_launcher", "BuildingEditor",
            "Editor", "Tests", "fixtures", "two_floor_test_src.glb"));
        string obj = Fixtures.File(Path.Combine(Fixtures.GameRoot, "WorldOverhaul", "assets",
            "two_floor_test", "two_floor_test_src.obj"));

        var objModel = ObjReader.Read(obj);
        var gltfModel = GltfReader.Read(glb, out _, out _);

        Check.Equal(4, objModel.Meshes.Count, "the OBJ has four meshes");
        Check.Equal(4, gltfModel.Meshes.Count, "the glTF has four meshes");

        // The same four node names; the glTF exporter orders its nodes differently from the OBJ
        // object order, so the names are compared as a set and bounds are matched by name.
        var objNames = objModel.Meshes.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var gltfNames = gltfModel.Meshes.Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Check.Require(objNames.SequenceEqual(gltfNames),
            $"the four node names agree: glTF [{string.Join(", ", gltfNames)}] vs OBJ [{string.Join(", ", objNames)}]");

        var objScene = NmfReader.Read(NmfWriter.Write(objModel), "obj.nmf");
        var gltfScene = NmfReader.Read(NmfWriter.Write(gltfModel), "gltf.nmf");
        var objBounds = objScene.Meshes.ToDictionary(m => m.Name, m => m.Bounds, StringComparer.Ordinal);
        foreach (var mesh in gltfScene.Meshes)
        {
            var expected = objBounds[mesh.Name];
            Check.Near(expected.Min, mesh.Bounds.Min, 1e-4f, $"{mesh.Name} min");
            Check.Near(expected.Max, mesh.Bounds.Max, 1e-4f, $"{mesh.Name} max");
        }
    }

    static void Near(double expected, double actual, double tolerance, string what) =>
        Check.Require(Math.Abs(expected - actual) <= tolerance, $"{what}: expected {expected} +-{tolerance}, got {actual}");

    static RgbaImage Solid(int w, int h)
    {
        var rgba = new byte[w * h * RgbaImage.BytesPerPixel];
        for (int i = 0; i < w * h; i++)
        {
            rgba[i * 4] = 128; rgba[i * 4 + 1] = 128; rgba[i * 4 + 2] = 128; rgba[i * 4 + 3] = 255;
        }
        return new RgbaImage(w, h, rgba);
    }

    const string TinyPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    static void BuildNodesGlb(string path)
    {
        var model = ModelRoot.CreateModel();
        var scene = model.UseScene("scene");

        var a = scene.CreateNode("A");
        a.LocalMatrix = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(2, 3, 4);
        a.Mesh = Quad(model, "meshA");

        var b = scene.CreateNode("B");
        var meshB = model.CreateMesh("meshB");
        meshB.CreatePrimitive();
        meshB.CreatePrimitive();
        SetVec3(meshB.Primitives[0], model, "POSITION", UnitQuad());
        SetIndex(meshB.Primitives[0], model, QuadIndices());
        SetVec3(meshB.Primitives[1], model, "POSITION", UnitQuad());
        SetIndex(meshB.Primitives[1], model, QuadIndices());
        b.Mesh = meshB;

        var c = scene.CreateNode("C");
        c.LocalMatrix = Matrix4x4.CreateScale(-1, 1, 2);
        var meshC = model.CreateMesh("meshC");
        meshC.CreatePrimitive();
        SetVec3(meshC.Primitives[0], model, "POSITION", UnitQuad());
        SetVec3(meshC.Primitives[0], model, "NORMAL", new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ });
        SetIndex(meshC.Primitives[0], model, QuadIndices());
        c.Mesh = meshC;

        model.SaveGLB(path);
    }

    static void BuildTextureGlb(string path)
    {
        var model = ModelRoot.CreateModel();
        var scene = model.UseScene("scene");

        var node = scene.CreateNode("T");
        var mesh = model.CreateMesh("mT");
        mesh.CreatePrimitive();
        mesh.CreatePrimitive();
        SetVec3(mesh.Primitives[0], model, "POSITION", UnitQuad());
        SetIndex(mesh.Primitives[0], model, QuadIndices());
        SetVec3(mesh.Primitives[1], model, "POSITION", UnitQuad());
        SetIndex(mesh.Primitives[1], model, QuadIndices());
        node.Mesh = mesh;

        var texmat = model.CreateMaterial("texmat");
        texmat.InitializePBRMetallicRoughness();
        var texChannel = texmat.FindChannel("BaseColor").GetValueOrDefault();
        texChannel.Color = new Vector4(1, 0, 0, 1);
        var image = model.CreateImage("tex.png");
        image.Content = new MemoryImage(Convert.FromBase64String(TinyPng));
        texChannel.SetTexture(0, model.UseTexture(image));
        mesh.Primitives[0].Material = texmat;

        var solid = model.CreateMaterial("solid");
        solid.InitializePBRMetallicRoughness();
        var solidChannel = solid.FindChannel("BaseColor").GetValueOrDefault();
        solidChannel.Color = new Vector4(0.25f, 0.5f, 0.75f, 1f);
        mesh.Primitives[1].Material = solid;

        model.SaveGLB(path);
    }

    /// <summary>A mesh with one quad primitive (two triangles), for the node-level tests.</summary>
    static SharpGLTF.Schema2.Mesh Quad(ModelRoot model, string name)
    {
        var mesh = model.CreateMesh(name);
        mesh.CreatePrimitive();
        SetVec3(mesh.Primitives[0], model, "POSITION", UnitQuad());
        SetIndex(mesh.Primitives[0], model, QuadIndices());
        return mesh;
    }

    static Vector3[] UnitQuad() => new[]
    {
        new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0),
    };

    static uint[] QuadIndices() => new uint[] { 0, 1, 2, 0, 2, 3 };

    static void SetVec3(MeshPrimitive prim, ModelRoot model, string key, Vector3[] values)
    {
        var data = new byte[values.Length * 12];
        for (int i = 0; i < values.Length; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 12), values[i].X);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 12 + 4), values[i].Y);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 12 + 8), values[i].Z);
        }
        var accessor = model.CreateAccessor(key);
        accessor.SetVertexData(new MemoryAccessor(new ArraySegment<byte>(data),
            new MemoryAccessInfo(key, 0, values.Length, 0, DimensionType.VEC3, EncodingType.FLOAT, false)));
        prim.SetVertexAccessor(key, accessor);
    }

    static void SetIndex(MeshPrimitive prim, ModelRoot model, uint[] values)
    {
        var data = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * 2), (ushort)values[i]);
        var accessor = model.CreateAccessor("indices");
        accessor.SetIndexData(new MemoryAccessor(new ArraySegment<byte>(data),
            new MemoryAccessInfo("indices", 0, values.Length, 0, DimensionType.SCALAR, EncodingType.UNSIGNED_SHORT, false)));
        prim.SetIndexAccessor(accessor);
    }
}
