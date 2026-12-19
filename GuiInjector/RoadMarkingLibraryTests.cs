using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

internal static class RoadMarkingLibraryTests
{
    internal static void Run(string output,string runtime)
    {
        if(Directory.Exists(output))throw new IOException("Choose a new marking test output folder.");Directory.CreateDirectory(output);
        string fixture=Path.Combine(output,"runtime"),vfx=Path.Combine(fixture,"vfx/infrastructure"),surfaces=Path.Combine(vfx,"content/markings"),profiles=Path.Combine(fixture,"config/infrastructure/_profiles");Directory.CreateDirectory(surfaces);
        string installed=Path.Combine(runtime,"vfx/infrastructure/content/markings");
        foreach(string file in Directory.EnumerateFiles(installed,"*",SearchOption.AllDirectories)){string target=Path.Combine(surfaces,Path.GetRelativePath(installed,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);}
        // No profile INI is needed to read or edit the authoritative catalogue.
        var library=new RoadMarkingLibrary(fixture);void Check(bool ok,string message){if(!ok)throw new IOException("Marking test: "+message);}void Reject(Action action){try{action();}catch(IOException){return;}throw new IOException("Marking test expected rejection.");}
        var native=library.Load().First(e=>e.Id=="white_solid_1");Reject(()=>library.Remove(native));var draft=library.Edit(native);draft.Width=.27;library.Save(draft);var reopened=library.Edit(library.Load().Single(e=>e.Id==native.Id));Check(Math.Abs(reopened.Width-.27)<.00001&&!reopened.Existing!.IsCustom,"native edit/round-trip");
        Check(!Directory.Exists(profiles),"saving a marking created a profile directory");
        Directory.CreateDirectory(profiles);
        string legacy=Path.Combine(profiles,"line_profiles.ini");
        byte[] originalIni="stale external profile data"u8.ToArray();
        File.WriteAllBytes(legacy,originalIni);
        File.SetLastWriteTimeUtc(legacy,new DateTime(2001,1,1,0,0,0,DateTimeKind.Utc));
        var stamp=File.GetLastWriteTimeUtc(legacy);
        void CheckLegacyIni()=>Check(File.ReadAllBytes(legacy).SequenceEqual(originalIni)&&File.GetLastWriteTimeUtc(legacy)==stamp,"existing line profile INI was modified");
        Check(Math.Abs(library.Edit(native).Width-.27)<.00001,"editor read legacy INI instead of JSON");
        var custom=library.NewDraft();custom.Id="test_white";custom.Name="Wide white dashed";custom.ColourName="white";custom.Style="DASHED";custom.Width=.3;custom.StripeLength=2;custom.GapLength=4;library.Save(custom);var entry=library.Load().Single(e=>e.Id==custom.Id);Check(entry.IsCustom&&File.Exists(entry.Preview),"custom metadata/preview");
        var imported=library.Edit(entry);Check(imported.Profile==custom.Id&&imported.Style=="DASHED"&&imported.StripeLength==2&&imported.GapLength==4,"profile round trip");Check(File.Exists(imported.TexturePath),"runtime texture copied");
        string definition=Path.Combine(fixture,"config/infrastructure/uses.ini");File.WriteAllText(definition,"$ADD_LINES "+custom.Id+"\n");Reject(()=>library.Remove(entry));File.Delete(definition);
        var stale=library.Edit(entry);var changed=library.Edit(entry);changed.Name="Changed";library.Save(changed);Reject(()=>library.Save(stale));
        string original=File.ReadAllText(Path.Combine(surfaces,"markings.json"));var invalid=library.NewDraft();invalid.Id="../escape";invalid.Name="Invalid";Reject(()=>library.Save(invalid));Check(File.ReadAllText(Path.Combine(surfaces,"markings.json"))==original,"invalid writes changed catalogue");
        var collision=library.NewDraft();collision.Id="collision";collision.Name="Collision";string collisionDirectory=Path.Combine(surfaces,"collision_"+CatalogueIdentity.NextId(JsonNode.Parse(File.ReadAllText(Path.Combine(surfaces,"markings.json")))!["markings"]!.AsArray()));Directory.CreateDirectory(collisionDirectory);string collisionFile=Path.Combine(collisionDirectory,"line.dds");File.WriteAllBytes(collisionFile,[1,2,3]);Reject(()=>library.Save(collision));Check(File.ReadAllBytes(collisionFile).SequenceEqual(new byte[]{1,2,3}),"unrelated asset overwritten");
        var enormous=library.NewDraft();enormous.Id="large_texture";enormous.Name="Large";byte[] oversized=File.ReadAllBytes(enormous.TexturePath);System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(oversized.AsSpan(12),100000);string huge=Path.Combine(output,"large.dds");File.WriteAllBytes(huge,oversized);enormous.TexturePath=huge;Reject(()=>library.Save(enormous));
        CheckLegacyIni();
        library.Remove(entry);Check(!library.Load().Any(e=>e.Id==entry.Id),"custom remove");Check(JsonNode.Parse(File.ReadAllText(Path.Combine(surfaces,"markings.json")))!["markings"]!.AsArray().Any(j=>j!["internal_name"]!.GetValue<string>()=="direction_arrow"),"direction arrow lost");
        CheckLegacyIni();
        Console.WriteLine("PASS markings: native edit, custom profile/texture/preview round trip, used/native removal protection, stale-save and invalid-ID rejection, existing INI preserved.");
    }
}
