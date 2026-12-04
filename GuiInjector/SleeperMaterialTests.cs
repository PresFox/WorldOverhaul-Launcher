using System.Text;

namespace WorldOverhaul.Injector;

internal static class SleeperMaterialTests
{
    internal static void Run(string root)
    {
        string folder=Path.Combine(root,"sleeper-material");Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"sleepers.mtl");
        string source="$SUBMATERIAL sleeper\r\n$TEXTURE_NOMIP_MTL 0 diffuse.dds\r\n$TEXTURE 1 blank.dds\r\n$DIFFUSECOLOR 0.8 0.4 0.2 0.5 # tint\r\n$DIFFUSECOLOR 0.8 0.4 0.2 0.5\r\n$SPECULARCOLOR 0.5 0.5 0.5 1\r\n$END\r\n";
        File.WriteAllText(path,source,new UTF8Encoding(true));
        var material=new SleeperMaterial(path,root);
        void Check(bool condition,string message){if(!condition)throw new Exception(message);}
        Check(!material.Changed&&material.Serialize().SequenceEqual(File.ReadAllBytes(path)),"Sleeper no-op preserves bytes/BOM");
        Check(material.Appearance.DiffusePath==Path.Combine(folder,"diffuse.dds")&&material.Appearance.SpecularPath==Path.Combine(root,"media_soviet","blank.dds"),"Sleeper local/native texture binding");
        material.Appearance.DiffuseStrength=1;material.Appearance.SpecularPower=64;
        var output=material.Serialize();var text=Encoding.UTF8.GetString(output);
        Check(text.Contains("$DIFFUSECOLOR 1 0.5 0.25 0.5 # tint")&&text.Contains("$SPECULARPOWER 64"),"Sleeper tint and alpha retained");
        Check(text.Contains("$TEXTURE_NOMIP_MTL 0 diffuse.dds")&&File.ReadAllText(path)==source,"Sleeper staging preserves live file and texture tokens");
        File.WriteAllBytes(path,output);var reopened=new SleeperMaterial(path,root);
        Check(reopened.Appearance.SpecularPower==64&&reopened.Appearance.DiffuseStrength==1,"Sleeper round trip updates duplicate lines consistently");
        material.Appearance.DiffuseStrength=.8;material.Appearance.SpecularPower=18;
        Check(!material.Changed,"Sleeper slider reset returns to clean state");
        File.WriteAllText(path,source.Replace("$END","$SUBMATERIAL second\n$END"));
        bool rejected=false;try{_=new SleeperMaterial(path,root);}catch(IOException){rejected=true;}
        Check(rejected,"Sleeper multi-material ambiguity rejected");
        Console.WriteLine("Sleeper material: no-op, texture paths, tint/alpha, staging, round trip, reset and ambiguous material checks passed.");
    }
}
