using System.Numerics;
using System.Runtime.InteropServices;
using SharpGLTF.Memory;
using SharpGLTF.Schema2;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.Injector;

internal static partial class CatalogueModelImportTests
{
    sealed record Inputs(string Obj, string Mtl, string Glb, string Diffuse, string Specular, string Invalid, string Dds);

    static Inputs CreateInputs(string folder)
    {
        Directory.CreateDirectory(folder);
        string FileAt(string name) => Path.Combine(folder,name);
        string Image(string name, int width, int height, SKColor colour, SKEncodedImageFormat format)
        {
            using var bitmap = new SKBitmap(width,height);
            bitmap.Erase(colour);
            using var data = bitmap.Encode(format,100);
            string path = FileAt(name);
            File.WriteAllBytes(path,data.ToArray());
            return path;
        }
        string diffuse = Image("red.png",96,48,SKColors.Red,SKEncodedImageFormat.Png);
        string specular = Image("green.jpg",32,128,SKColors.Lime,SKEncodedImageFormat.Jpeg);
        string invalid = Image("unmatched.png",30,29,SKColors.Blue,SKEncodedImageFormat.Png);
        string dds = FileAt("normal.dds");
        byte[] normal = new byte[16*16*4];
        for (int i=0;i<normal.Length;i+=4) { normal[i]=128; normal[i+1]=128; normal[i+2]=255; normal[i+3]=255; }
        File.WriteAllBytes(dds,DdsWriter.EncodeDxt5(new RgbaImage(16,16,normal)));

        string obj = FileAt("two_parts.obj");
        File.WriteAllText(obj,"""
            mtllib materials.mtl
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 1
            vt 0 0
            vt 1 0
            vt 1 1
            vt 0 1
            usemtl pole
            f 1/1 2/2 3/3
            usemtl glass
            f 1/1 3/3 4/4
            """);
        string mtl = FileAt("materials.mtl");
        File.WriteAllText(mtl,"""
            newmtl pole
            Kd 1 1 1
            Ks 1 1 1
            map_Kd red.png
            map_Ks green.jpg
            newmtl glass
            Kd 0.1 0.4 0.5
            """);
        string glb = FileAt("embedded.glb");
        var root = ModelRoot.CreateModel();
        var mesh = root.CreateMesh("quad");
        var primitive = mesh.CreatePrimitive();
        var quad = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.One };
        var positions = root.CreateAccessor("POSITION");
        positions.SetVertexData(new MemoryAccessor(MemoryMarshal.AsBytes(quad.AsSpan()).ToArray(),
            new MemoryAccessInfo("POSITION",0,quad.Length,0,DimensionType.VEC3,EncodingType.FLOAT,false)));
        primitive.SetVertexAccessor("POSITION",positions);
        var indices = root.CreateAccessor("indices");
        ushort[] triangles = [0,1,2,2,1,3];
        indices.SetIndexData(new MemoryAccessor(MemoryMarshal.AsBytes(triangles.AsSpan()).ToArray(),
            new MemoryAccessInfo("indices",0,triangles.Length,0,DimensionType.SCALAR,EncodingType.UNSIGNED_SHORT,false)));
        primitive.SetIndexAccessor(indices);
        var gltfMaterial = root.CreateMaterial("glass");
        gltfMaterial.InitializePBRMetallicRoughness();
        var image = root.CreateImage("embedded-red");
        image.Content = new MemoryImage(File.ReadAllBytes(diffuse));
        gltfMaterial.FindChannel("BaseColor")!.Value.SetTexture(0,root.UseTexture(image));
        primitive.Material = gltfMaterial;
        root.UseScene("scene").CreateNode("fixture").Mesh = mesh;
        root.SaveGLB(glb);
        return new(obj,mtl,glb,diffuse,specular,invalid,dds);
    }

    static void CopyFiles(string from,string destination)
    {
        foreach (string file in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories))
        {
            string target = Path.Combine(destination,Path.GetRelativePath(from,file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file,target);
        }
    }
}
