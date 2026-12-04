using System.Numerics;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;

internal static class NativeAssetMaterialBindingTests
{
    internal static void Run()
    {
        var bounds = new Bounds3(Vector3.Zero, Vector3.One);
        var mesh = new SceneMesh("two ranges",[Vector3.Zero,Vector3.UnitX,Vector3.UnitZ],
            [Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],null,null,null,[0,1,2,0,2,1],
            [new(0,3,0),new(3,3,1)],bounds);
        var model = new SceneModel("test",["B","A","missing","a"],[mesh],bounds);
        var red = new Vector4(1,0,0,1); var green = new Vector4(0,1,0,1);
        LoadedBuilding Building(IReadOnlyList<MaterialDefinition> materials) => new("","",[],"",RenderConfig.Empty,"test.nmf","test.mtl",model,materials,[],null!,false);
        var scene = BuildingScene.Load(Building([new("A",null,true,red),new("B",null,true,green)]));
        Check(scene.Materials.Select(m=>m.Color).SequenceEqual(new[]{green,red,red,red}),"name match, missing name and case-sensitive fallback");
        var one = BuildingScene.Load(Building([new("unrelated",null,true,green)]));
        Check(one.Materials.Count==4 && one.Materials.All(m=>m.Color==green && m.Problem==null),"single material applies to all NMF names");
        Check(scene.Meshes[0].Mesh.Ranges.SequenceEqual(mesh.Ranges),"per-range offsets and material-name indices retained for draw");
        var empty = BuildingScene.Load(Building([]));
        Check(empty.Materials.All(m=>m.Problem!=null),"missing material still diagnosed");
    }

    internal static void CheckTester(string gameRoot)
    {
        foreach(int id in new[]{15,16}) {
            string folder=Path.Combine(gameRoot,"WorldOverhaul/vfx/infrastructure/content/electricity/overhead_pylon_"+id);
            var model=NmfReader.Read(Path.Combine(folder,"pylon.nmf"));
            var definitions=MtlMaterials.Parse(File.ReadAllText(Path.Combine(folder,"pylon.mtl")));
            var scene=BuildingScene.Load(new("","",[],"",RenderConfig.Empty,"",Path.Combine(folder,"pylon.mtl"),model,definitions,[],null!,false));
            Check(scene.Materials.Count==model.MaterialNames.Count && scene.Materials.All(m=>m.Name==definitions[0].Name && m.Problem==null),"tester pylon "+id+" first-material fallback");
        }
    }
    static void Check(bool okay,string label) { if(!okay)throw new InvalidOperationException("Native material binding: "+label); }
}
