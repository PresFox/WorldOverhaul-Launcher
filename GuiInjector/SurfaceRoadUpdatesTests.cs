using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

namespace WorldOverhaul.Injector;

internal static partial class SurfaceLibraryTests
{
    private static Dictionary<string,string> FolderHashes(string folder)=>Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories)
        .ToDictionary(p=>Path.GetRelativePath(folder,p),p=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
    private static bool SameHashes(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);

    private static void MaterialAndRoadUpdates(SurfaceLibrary library,string runtime,string installed)
    {
        var entry=library.Load().Single(e=>e.Id=="native_lane_1");
        var draft=library.Edit(entry);
        Check(draft.DiffuseColor.Zip(new[]{1.0,.75,.5,.75}).All(v=>Math.Abs(v.First-v.Second)<1e-12)&&draft.DiffuseStrength==.8&&draft.SpecularPower==24,"MTL values did not load");
        Check(draft.SpecularPath.EndsWith("native_lane_spec.dds")&&draft.BumpPath.EndsWith("native_lane_bump.dds"),"catalogue texture references did not take precedence");
        draft.DiffuseStrength=.5;draft.SpecularStrength=2;draft.AmbientStrength=0;draft.SpecularPower=64;
        library.Save(draft,false,FramePng);
        var reopened=library.Edit(library.Load().Single(e=>e.Id==entry.Id));
        Check(reopened.DiffuseColor.Zip(new[]{1.0,.75,.5,.75}).All(v=>Math.Abs(v.First-v.Second)<1e-12),"diffuse RGB strength or alpha did not persist");
        Check(reopened.SpecularColor.SequenceEqual(new[]{1.0,1,1,1})&&reopened.AmbientColor.SequenceEqual(new[]{1.0,1,1,1}),"specular/ambient strengths did not persist");
        Check(reopened.DiffuseStrength==.5&&reopened.SpecularStrength==2&&reopened.AmbientStrength==0&&reopened.SpecularPower==64,"reopening did not retain material intensity");
        Check(File.ReadAllText(Path.Combine(entry.Folder,draft.MaterialName)).Contains("# Preserve this material comment"),"unrelated MTL comment lost");
        var json=ReadFixtureEntry(entry.Folder);json["native"]=true;WriteFixtureEntry(entry.Folder,json);
        library.Save(library.Edit(entry),false,FramePng);
        Check((bool?)ReadFixtureEntry(entry.Folder)["native"]==true,"explicit native:true lost");
        // Restore missing-marker case for the independent native-protection section.
        json=ReadFixtureEntry(entry.Folder);json.Remove("native");WriteFixtureEntry(entry.Folder,json);

        string root=Path.Combine(runtime,"config/infrastructure");
        string source=Path.Combine(installed,"config/infrastructure/roads/native/road_onelane");
        if(!Directory.Exists(source))throw new IOException("Road-update fixture needs installed road_onelane.");
        foreach(string relative in new[]{"_profiles","rails/profiles"}) {
            string from=Path.Combine(installed,"config/infrastructure",relative);
            if(Directory.Exists(from))foreach(string file in Directory.EnumerateFiles(from,"*.ini",SearchOption.AllDirectories)) {
                string target=Configuration.Within(Path.Combine(root,relative),Path.GetRelativePath(from,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
            }
        }
        var targets=new List<string>();
        foreach(string family in new[]{"roads","footpaths","road_bridges"}) {
            string target=Path.Combine(root,family,"fixture");Directory.CreateDirectory(target);
            foreach(string file in Directory.EnumerateFiles(source))File.Copy(file,Path.Combine(target,Path.GetFileName(file)));
            string ini=Path.Combine(target,"road_onelane.ini");
            // Exercise legacy copied-material propagation explicitly. Current installed
            // roads use catalogue IDs, which resolve the edited catalogue directly.
            string text=System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(ini),@"(?m)^\$SURFACE[ \t]+[^\r\n]+","$$SURFACE_TEXTURE native_lane.mtl");
            text=System.Text.RegularExpressions.Regex.Replace(text,@"(?m)^\$FOUNDATION_SURFACE[ \t]+[^\r\n]+","$$FOUNDATION_TEXTURE native_lane.dds");
            // The installed one-lane road is a ramp. This fixture models a legacy
            // ordinary road so validators predating road ramps can parse it too.
            text=System.Text.RegularExpressions.Regex.Replace(text,@"(?m)^\$IS_RAMP[ \t]*\r?$","");
            // Discovery covers all three families; parser validation below uses the
            // real road family, keeping the fixture's original production grammar.
            File.WriteAllText(ini,text);targets.Add(ini);
        }
        Check(library.FindAffectedRoads(library.Edit(entry)).Count==3,"lane matching missed a supported family");
        foreach(string ini in targets.Skip(1))Directory.Move(Path.GetDirectoryName(ini)!,Path.GetDirectoryName(ini)!+"_unused");
        // Those folders still enumerate: turn their lane references into other surfaces.
        foreach(string family in new[]{"footpaths","road_bridges"}) {
            string ini=Path.Combine(root,family,"fixture_unused/road_onelane.ini");
            File.WriteAllText(ini,File.ReadAllText(ini).Replace("native_lane.mtl","asphalt_lane.mtl"));
            File.Copy(Path.Combine(entry.Folder,"native_lane.mtl"),Path.Combine(Path.GetDirectoryName(ini)!,"native_lane.mtl"));
        }
        Check(library.FindAffectedRoads(library.Edit(entry)).Select(Path.GetFullPath)
            .SequenceEqual(targets.Take(1).Select(Path.GetFullPath),StringComparer.OrdinalIgnoreCase),"filename presence matched an unrelated lane");
        string road=Path.GetDirectoryName(targets[0])!,mtl=Path.Combine(road,"native_lane.mtl");
        File.WriteAllText(mtl,"old copied material");
        var before=FolderHashes(road);draft=library.Edit(entry);draft.SpecularPower=47;library.Save(draft,false,FramePng);
        Check(SameHashes(before,FolderHashes(road)),"opt-out changed copied assets");
        byte[] iniBefore=File.ReadAllBytes(targets[0]);
        var otherBefore=FolderHashes(Path.Combine(root,"footpaths"));
        draft=library.Edit(entry);draft.SpecularPower=48;library.Save(draft,true,FramePng);
        Check(File.ReadAllText(mtl)==File.ReadAllText(Path.Combine(entry.Folder,"native_lane.mtl")),"opt-in did not copy material");
        Check(File.ReadAllBytes(targets[0]).SequenceEqual(iniBefore),"opt-in rewrote INI/layout/costs");
        Check(SameHashes(otherBefore,FolderHashes(Path.Combine(root,"footpaths"))),"opt-in modified unrelated definition");
        foreach(string suffix in new[]{".dds","_spec.dds","_bump.dds"})
            Check(File.ReadAllBytes(Path.Combine(road,"native_lane"+suffix)).SequenceEqual(File.ReadAllBytes(Path.Combine(entry.Folder,"native_lane"+suffix))),"texture copy mismatch");
        File.WriteAllText(targets[0],File.ReadAllText(targets[0]).Replace("$ICON icon.png","$ICON missing-test-icon.png"));
        before=FolderHashes(road);var libraryBefore=FolderHashes(entry.Folder);
        draft=library.Edit(entry);draft.SpecularPower=49;
        Throws<IOException>(()=>library.Save(draft,true,FramePng),"invalid affected definition passed launcher parser");
        Check(SameHashes(before,FolderHashes(road))&&SameHashes(libraryBefore,FolderHashes(entry.Folder)),"parser rejection changed originals");
        File.WriteAllBytes(targets[0],iniBefore);

        // Exercise a failure after the first publication using the exact directory
        // transaction used by Save: the second staged folder is intentionally missing.
        string txn=Path.Combine(runtime,"cache/transaction-fixture");Directory.CreateDirectory(txn);
        string a=Path.Combine(txn,"a"),b=Path.Combine(txn,"b"),staged=Path.Combine(txn,"staged");
        Directory.CreateDirectory(a);Directory.CreateDirectory(b);Directory.CreateDirectory(staged);
        File.WriteAllText(Path.Combine(a,"data"),"old a");File.WriteAllText(Path.Combine(b,"data"),"old b");File.WriteAllText(Path.Combine(staged,"data"),"new a");
        Throws<IOException>(()=>SurfaceLibrary.CommitFolders([
            new(a,staged,new(){{"data",Encoding.UTF8.GetBytes("old a")}}),
            new(b,Path.Combine(txn,"missing"),new(){{"data",Encoding.UTF8.GetBytes("old b")}})],Path.Combine(txn,"backup")),"mid-transaction failure was accepted");
        Check(File.ReadAllText(Path.Combine(a,"data"))=="old a"&&File.ReadAllText(Path.Combine(b,"data"))=="old b","partial publication did not roll back");
    }
}
