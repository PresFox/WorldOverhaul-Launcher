using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// Offline, fixture-only verification of the surface catalogue backend. Everything is
// written under a new --output folder and the live installation is only read from. Run with:
//   worldOverhaul.exe --surface-library-test --output <new-dir> --runtime-root <dir>
internal static partial class SurfaceLibraryTests
{
    private const uint DdsMagic=0x20534444,Dxt1=0x31545844,Dxt3=0x33545844,Dxt5=0x35545844,Dx10=0x30315844;
    private const int HeaderBytes=128;
    private const string CostUnit="resources per metre of road length, per metre of lane width - multiply by the lane $WIDTH";
    // A small PNG stands in for a captured frame in tests that exercise disk publication.
    internal static readonly byte[] FramePng=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAMAAAACCAIAAAASFvFNAAAAFElEQVR4nGN0yqxhAAMmCMXAwAAAFMABKyPmMCkAAAAASUVORK5CYII=");

    private static void Check(bool ok,string message){ if(!ok) throw new IOException("Surface library: "+message); }

    private static void Throws<T>(Action action,string message) where T:Exception
    {
        try { action(); }
        catch(T) { return; }
        catch(Exception other) { throw new IOException("Surface library: "+message+" (threw "+other.GetType().Name+": "+other.Message+")"); }
        throw new IOException("Surface library: "+message+" (no exception was thrown)");
    }

    internal static void Run(string output,string runtimeRoot)
    {
        output=Path.GetFullPath(output);
        runtimeRoot=Path.GetFullPath(runtimeRoot);
        if(File.Exists(output)||Directory.Exists(output))throw new IOException("Use a new --output folder; "+output+" already exists.");
        string sourceGame=Directory.GetParent(runtimeRoot)?.FullName??"";
        if(IsAtOrUnder(output,runtimeRoot)||IsAtOrUnder(output,Path.Combine(sourceGame,"media_soviet"))||IsAtOrUnder(output,Path.Combine(sourceGame,"config")))
            throw new IOException("Use an --output folder outside the live runtime, media and config folders: "+output);
        Directory.CreateDirectory(output);
        string fixture=Path.Combine(output,"fixture");
        if(!IsAtOrUnder(Path.GetFullPath(fixture),output))throw new IOException("Refusing to prepare a fixture outside the output folder: "+fixture);
        Directory.CreateDirectory(fixture);
        string game=fixture,runtime=Path.Combine(fixture,"WorldOverhaul");
        string surfaces=Path.GetFullPath(Path.Combine(runtime,"vfx/infrastructure/content/surfaces"));
        string resources=Path.Combine(game,"media_soviet/resources");
        string buildings=Path.Combine(game,"media_soviet/buildings");
        string assets=Path.Combine(fixture,"assets");
        Directory.CreateDirectory(surfaces);Directory.CreateDirectory(resources);
        Directory.CreateDirectory(buildings);Directory.CreateDirectory(assets);

        WriteBlank(Path.Combine(buildings,"blankspecular.dds"),Path.Combine(sourceGame,"media_soviet/buildings/blankspecular.dds"));
        WriteBlank(Path.Combine(buildings,"blankbump.dds"),Path.Combine(sourceGame,"media_soviet/buildings/blankbump.dds"));
        File.WriteAllBytes(Path.Combine(resources,"workers.png"),new byte[]{137,80,78,71});
        File.WriteAllBytes(Path.Combine(resources,"gravel.png"),new byte[]{137,80,78,71});

        string diffuse512=Path.Combine(assets,"diffuse512.dds");File.WriteAllBytes(diffuse512,Dds(512,2048,Dxt5));
        string diffuse128=Path.Combine(assets,"diffuse128.dds");File.WriteAllBytes(diffuse128,Dds(128,1024,Dxt5));
        string spec512=Path.Combine(assets,"spec512.dds");File.WriteAllBytes(spec512,Dds(512,2048,Dxt1));
        string spec128=Path.Combine(assets,"spec128.dds");File.WriteAllBytes(spec128,Dds(128,512,Dxt1));
        string specLong=Path.Combine(assets,"spec-long.dds");File.WriteAllBytes(specLong,Dds(512,4096,Dxt1));

        SeedNative(surfaces);
        SeedRoadCatalogueMetadata(surfaces);

        var library=new SurfaceLibrary(runtime);
        var failures=new List<string>();
        void Section(string name,Action action)
        {
            try { action();Console.WriteLine("PASS surface library: "+name); }
            catch(Exception error) { failures.Add(name+": "+error.Message);Console.WriteLine("FAIL surface library: "+name+" -> "+error.Message); }
        }

        Section("installed surface preview roundtrip",()=>InstalledPreviewRoundtrip(output,runtimeRoot));
        Section("central catalogue migration",()=>CentralCatalogue(output,runtimeRoot));
        Section("material editing and road transactions",()=>MaterialAndRoadUpdates(library,runtime,runtimeRoot));
        Section("texture validation",()=>TextureValidation(library,assets,diffuse512,diffuse128,spec512));
        Section("draft defaults and map aspect ratios",()=>DraftDefaults(library,diffuse512,spec128,specLong));
        Section("retained legacy surface maps",()=>LegacyTextureRoundtrip(game));
        Section("native protection",()=>NativeProtection(library,surfaces));
        Section("create, discover and remove",()=>CreateDiscoverRemove(library,game,runtime,surfaces,diffuse512));
        Section("concurrent blank surface creation",()=>ConcurrentBlankCreates(game,diffuse128));
        Section("unregistered asset folder collision",()=>BlankFolderCollision(game,diffuse128));
        Section("edit preservation and external change",()=>EditPreservation(library,surfaces,diffuse512));
        Section("validation rejections",()=>ValidationRejections(library,diffuse512));
        Section("malformed selections",()=>Malformed(library,game,surfaces));
        Section("nested link rejection",()=>LinkRejection(library,surfaces,output));
        Section("preview encoding",()=>{ var png=library.Preview(diffuse512);Check(png.Length>8&&png[0]==137&&png[1]==80&&png[2]==78&&png[3]==71,"Preview did not return a PNG"); });

        if(failures.Count>0)throw new IOException("Surface library tests failed: "+string.Join("; ",failures));
        Console.WriteLine("Surface library backend tests passed under "+fixture+".");
    }

    private static void InstalledPreviewRoundtrip(string output,string installed)
    {
        var source=new SurfaceLibrary(installed);
        var candidate=source.Load().First(e=>File.Exists(e.PreviewPath)&&source.Validate(source.Edit(e))==null);
        string runtime=Path.Combine(output,"installed-preview/WorldOverhaul");
        string catalogue=Path.Combine(runtime,"vfx/infrastructure/content/surfaces");
        string folder=Path.Combine(catalogue,candidate.Id);Directory.CreateDirectory(folder);
        foreach(string file in Directory.EnumerateFiles(candidate.Folder,"*",SearchOption.AllDirectories)){
            string target=Path.Combine(folder,Path.GetRelativePath(candidate.Folder,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
        }
        var original=source.Edit(candidate);
        var entry=JsonNode.Parse(original.OriginalEntry!)!.AsObject();entry["asset_directory"]=candidate.Id;
        File.WriteAllText(Path.Combine(catalogue,"surfaces.json"),new JsonObject{["surfaces"]=new JsonArray(entry)}.ToJsonString());
        string buildings=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet/buildings");Directory.CreateDirectory(buildings);
        foreach(string name in new[]{"blankbump.dds","blankspecular.dds"})WriteBlank(Path.Combine(buildings,name),Path.Combine(Directory.GetParent(installed)!.FullName,"media_soviet/buildings",name));
        string resources=Path.Combine(Directory.GetParent(runtime)!.FullName,"media_soviet/resources");Directory.CreateDirectory(resources);
        foreach(string key in original.Phases.SelectMany(p=>p.Cost.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            File.WriteAllBytes(Path.Combine(resources,key+".png"),new byte[]{137,80,78,71});
        var library=new SurfaceLibrary(runtime);var draft=library.Edit(library.Load().Single());
        byte[] originalCatalogue=File.ReadAllBytes(Path.Combine(catalogue,"surfaces.json"));
        byte[] before=File.ReadAllBytes(draft.Existing!.PreviewPath);
        draft.Name+=" test rename";
        Throws<InvalidDataException>(()=>library.Save(draft,true,FramePng[..^10]),"a native frame with an incomplete PNG trailer was accepted");
        Throws<InvalidDataException>(()=>library.Save(draft,true,[..FramePng[..35],..FramePng[^12..]]),"a native frame without image data was accepted");
        Check(originalCatalogue.SequenceEqual(File.ReadAllBytes(Path.Combine(catalogue,"surfaces.json")))&&before.SequenceEqual(File.ReadAllBytes(draft.Existing.PreviewPath)),"invalid native frame changed the catalogue or preview");
        library.Save(draft,false,FramePng);
        Check(FramePng.SequenceEqual(File.ReadAllBytes(draft.Existing.PreviewPath)),"confirmed rename did not save the supplied native frame");
        draft=library.Edit(library.Load().Single());draft.AmbientStrength=Math.Min(2,draft.AmbientStrength+.1);
        draft.Description="Updated description";draft.Tags=["brick","historic","road"];
        library.Save(draft,false,before);
        Check(before.SequenceEqual(File.ReadAllBytes(draft.Existing!.PreviewPath)),"appearance edit did not save the new frame verbatim");
        var reopened=library.Edit(library.Load().Single());
        Check(reopened.Description==draft.Description&&reopened.Tags.SequenceEqual(draft.Tags),"general settings changed after reopening");
    }

    private static bool IsAtOrUnder(string path,string parent)=>
        path.Equals(parent,StringComparison.OrdinalIgnoreCase)
        ||path.StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);

    // Synthesises a legacy DDS with the exact header the backend expects: a plain 2D,
    // mipmapped DXT1/DXT5 surface. payloadDelta and mipCount build the negative cases.
    private static byte[] Dds(uint width,uint height,uint fourCc,int? mipCount=null,int payloadDelta=0,uint pfFlags=4,uint flags=0x000A1007)
    {
        int block=fourCc==Dxt1?8:16;
        uint w=width,h=height,mips=(uint)(mipCount??FullMipCount(width,height));
        long payload=0;
        for(uint level=0;level<mips;level++)
        {
            payload+=Math.Max(1,(w+3)/4)*Math.Max(1,(h+3)/4)*block;
            if(w==1&&h==1)break;
            w=Math.Max(1,w/2);h=Math.Max(1,h/2);
        }
        long total=HeaderBytes+payload+payloadDelta;
        if(total<HeaderBytes)total=HeaderBytes;
        var bytes=new byte[total];
        void Put(int offset,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset),value);
        long mipZero=Math.Max(1,(width+3)/4)*Math.Max(1,(height+3)/4)*block;
        Put(0,DdsMagic);Put(4,124);Put(8,flags);Put(12,height);Put(16,width);
        Put(20,(uint)mipZero);Put(24,0);Put(28,mips);
        Put(76,32);Put(80,pfFlags);Put(84,fourCc);Put(88,0);Put(92,0);Put(96,0);Put(100,0);Put(104,0);
        Put(108,0x00401008);Put(112,0);Put(116,0);Put(120,0);Put(124,0);
        return bytes;
    }

    private static int FullMipCount(uint width,uint height)
    {
        uint max=Math.Max(width,height);int count=0;
        while(max>1){max>>=1;count++;}
        return count+1;
    }

    // The blank maps are copied from the installation when present; otherwise an
    // identical 32x32 DXT1 six-mip placeholder is written so the defaults validate.
    private static void WriteBlank(string target,string source)
    {
        if(File.Exists(source))File.Copy(source,target,true);
        else File.WriteAllBytes(target,Dds(32,32,Dxt1));
    }

    // A protected surface: no "native" property means native, so it must stay read-only.
    private static JsonObject ReadFixtureEntry(string folder)
    {
        var root=JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(folder)!,"surfaces.json")))!.AsObject();
        return root["surfaces"]!.AsArray().OfType<JsonObject>().Single(n=>(string?)n["asset_directory"]==Path.GetFileName(folder));
    }
    private static void WriteFixtureEntry(string folder,JsonObject entry)
    {
        string path=Path.Combine(Path.GetDirectoryName(folder)!,"surfaces.json");
        var root=File.Exists(path)?JsonNode.Parse(File.ReadAllText(path))!.AsObject():new JsonObject{["surfaces"]=new JsonArray()};
        var array=root["surfaces"]!.AsArray();string id=Path.GetFileName(folder);
        entry=(JsonObject)entry.DeepClone();
        var old=array.OfType<JsonObject>().SingleOrDefault(n=>(string?)n["asset_directory"]==id);
        entry["id"]=old?["id"]?.DeepClone()??JsonValue.Create(CatalogueIdentity.NextId(array));
        entry["internal_name"]??=id;
        entry["asset_directory"]=Path.GetFileName(folder);entry["material"]=id+".mtl";entry["diffuse"]=id+".dds";
        entry["spec"]=id+"_spec.dds";entry["bump"]=id+"_bump.dds";entry["preview"]="preview.png";entry["source"]??=(bool?)entry["native"]==false?"Custom":"Native";
        if(old!=null)array[array.IndexOf(old)]=entry;else array.Add(entry);
        File.WriteAllText(path,root.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default){WriteIndented=true}));
    }

    private static void SeedNative(string surfaces)
    {
        string id="native_lane",folder=Path.Combine(surfaces,id);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder,id+".dds"),Dds(512,2048,Dxt5));
        File.WriteAllBytes(Path.Combine(folder,id+"_spec.dds"),Dds(512,2048,Dxt1));
        File.WriteAllBytes(Path.Combine(folder,id+"_bump.dds"),Dds(512,2048,Dxt1));
        File.WriteAllText(Path.Combine(folder,id+".mtl"),"$SUBMATERIAL road1\n$TEXTURE_MTL 0 native_lane.dds\n$TEXTURE 1 buildings/blankspecular.dds\n$TEXTURE 2 buildings/blankbump.dds\n$DIFFUSECOLOR 0.8 0.6 0.4 0.75\n$SPECULARCOLOR 0.4 0.4 0.4 1\n$AMBIENTCOLOR 1 1 1 1\n$SPECULARPOWER 24\n# Preserve this material comment\n$END\n");
        File.WriteAllBytes(Path.Combine(folder,"preview.png"),new byte[]{137,80,78,71,13,10,26,10});
        var json=new JsonObject
        {
            ["name"]="Native lane",
            ["id"]=id,
            ["render_channel"]=2,
            ["construction_phases"]=new JsonArray(new JsonObject
            {
                ["phase"]="PHASE_ROAD",
                ["show_channel"]=2,
                ["cost"]=new JsonObject{{"workers",0.2}}
            }),
            ["construction_cost"]=new JsonObject{{"workers",0.2}},
            ["cost_unit"]=CostUnit
        };
        WriteFixtureEntry(folder,json);
    }

    // Supply each independent category catalogue required by the road editor.
    private static void SeedRoadCatalogueMetadata(string surfaces)
    {
        string content=Path.GetDirectoryName(surfaces)!;
        foreach(var (folder,key) in new[]{("barriers","barriers"),("lights","lights"),("overlays","overlays"),("poles","tram_poles"),("poles","trolley_poles")}){
            string directory=Path.Combine(content,folder);Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,key+".json"),new JsonObject{[key]=new JsonArray()}.ToJsonString());
        }
        string markings=Path.Combine(content,"markings");string arrow=Path.Combine(markings,"direction_arrow_1");Directory.CreateDirectory(arrow);
        File.WriteAllBytes(Path.Combine(arrow,"direction_arrow.png"),FramePng);
        File.WriteAllText(Path.Combine(markings,"markings.json"),"{\"markings\":[{\"id\":1,\"internal_name\":\"direction_arrow\",\"asset_directory\":\"direction_arrow_1\",\"preview\":\"direction_arrow.png\"}]}");
    }
    private static void TextureValidation(SurfaceLibrary library,string assets,string diffuse512,string diffuse128,string spec512)
    {
        Check(library.ValidateTexture(diffuse512)==null,"a valid 512x2048 DXT5 diffuse was rejected: "+library.ValidateTexture(diffuse512));
        Check(library.ValidateTexture(diffuse128)==null,"a low-resolution 1:8 DXT5 diffuse was rejected: "+library.ValidateTexture(diffuse128));
        Check(library.ValidateTexture(spec512,true)==null,"a valid DXT1 optional map was rejected: "+library.ValidateTexture(spec512,true));
        Check(library.ValidateTexture(spec512,false)!=null,"a DXT1 diffuse was accepted");
        string empty=Path.Combine(assets,"empty.dds");File.WriteAllBytes(empty,Array.Empty<byte>());
        Check(library.ValidateTexture(empty)!=null,"an empty texture was accepted");
        string text=Path.Combine(assets,"text.dds");File.WriteAllText(text,"definitely not a dds");
        Check(library.ValidateTexture(text)!=null,"a non-DDS file was accepted");
        Check(library.ValidateTexture(Path.Combine(assets,"missing.dds"))!=null,"a missing texture was accepted");
        string narrow=Path.Combine(assets,"narrow.dds");File.WriteAllBytes(narrow,Dds(64,2048,Dxt5));
        Check(library.ValidateTexture(narrow)!=null,"a fresh 1:32 map was accepted");
        string wide=Path.Combine(assets,"wide.dds");File.WriteAllBytes(wide,Dds(2048,2048,Dxt5));
        Check(library.ValidateTexture(wide)!=null,"a square map was accepted");
        string oversized=Path.Combine(assets,"oversized.dds");File.WriteAllBytes(oversized,Dds(1024,8192,Dxt5));
        Check(library.ValidateTexture(oversized)!=null,"a 1:8 DDS exceeding 4096 pixels per side was accepted");
        string npot=Path.Combine(assets,"npot.dds");File.WriteAllBytes(npot,Dds(192,768,Dxt5));
        Check(library.ValidateTexture(npot)!=null,"non-power-of-two dimensions at 1:4 were accepted as a prepared DDS");
        string shortHeight=Path.Combine(assets,"shortheight.dds");File.WriteAllBytes(shortHeight,Dds(512,1024,Dxt5));
        Check(library.ValidateTexture(shortHeight)!=null,"a fresh 1:2 map was accepted");
        string truncated=Path.Combine(assets,"truncated.dds");File.WriteAllBytes(truncated,Dds(512,2048,Dxt5,payloadDelta:-512));
        Check(library.ValidateTexture(truncated)!=null,"a truncated mip chain was accepted");
        string shortMips=Path.Combine(assets,"shortmips.dds");File.WriteAllBytes(shortMips,Dds(512,2048,Dxt5,mipCount:11));
        Check(library.ValidateTexture(shortMips)!=null,"a partial mip chain was accepted");
        string dx10=Path.Combine(assets,"dx10.dds");File.WriteAllBytes(dx10,Dds(512,2048,Dx10));
        Check(library.ValidateTexture(dx10)!=null,"a DX10 texture was accepted");
        string dxt3=Path.Combine(assets,"dxt3.dds");File.WriteAllBytes(dxt3,Dds(512,2048,Dxt3));
        Check(library.ValidateTexture(dxt3)!=null,"a DXT3 texture was accepted");
        string rgb=Path.Combine(assets,"rgb.dds");File.WriteAllBytes(rgb,Dds(512,2048,Dxt5,pfFlags:0x40));
        Check(library.ValidateTexture(rgb)!=null,"an uncompressed texture was accepted");
        string blankSource=library.NewDraft().SpecularPath;
        Check(File.Exists(blankSource),"the installed blank optional map is missing: "+blankSource);
        string blank=Path.Combine(assets,"blank.dds");File.Copy(blankSource,blank,true);
        Check(library.ValidateTexture(blank,true)==null,"a copy of the installed blank map was rejected as an optional map");
        Check(library.ValidateTexture(blank,false)!=null,"the blank map was accepted as a diffuse map");
        string lookalike=Path.Combine(assets,"blank-lookalike.dds");byte[] altered=File.ReadAllBytes(blank);altered[altered.Length-1]^=0xFF;File.WriteAllBytes(lookalike,altered);
        Check(library.ValidateTexture(lookalike,true)!=null,"a same-sized look-alike of the blank map was accepted as an optional map");
        Check(library.ValidateTexture(lookalike,false)!=null,"a same-sized look-alike of the blank map was accepted as a diffuse map");
    }

    private static void DraftDefaults(SurfaceLibrary library,string diffuse512,string spec128,string specLong)
    {
        var draft=library.NewDraft();
        Check(draft.Phases.Count==0,"a new draft should start with no construction phases");
        Check(draft.DiffusePath.Length==0,"a new draft should start without a diffuse map");
        Check(File.Exists(draft.SpecularPath)&&File.Exists(draft.BumpPath),"the default blank maps are missing");
        draft.Id="fixture_draft_lane";draft.Name="Fixture draft lane";draft.DiffusePath=diffuse512;
        draft.Phases.Add(new SurfacePhaseDraft{Token="PHASE_ROAD",ShowChannel=2,Cost=new(){{"workers",0.2}}});
        Check(library.Validate(draft)==null,"a complete draft with the blank optional maps was rejected: "+library.Validate(draft));
        draft.Id="fixture-draft-lane";
        Check(library.Validate(draft)==null,"a valid hyphenated identifier was rejected");
        draft.Id="fixture_draft_lane";draft.RenderChannel=999;
        Check(library.Validate(draft)!=null,"an out of range render channel was accepted");
        draft.RenderChannel=2;draft.Name="";
        Check(library.Validate(draft)!=null,"an empty name was accepted");
        draft.Name="Fixture draft lane";draft.SpecularPath=spec128;draft.BumpPath=spec128;
        Check(library.Validate(draft)==null,"1:4 optional maps at a different resolution were rejected: "+library.Validate(draft));
        Check(library.ValidateTexture(specLong,true)==null,"the prepared 1:8 optional map itself is invalid");
        draft.SpecularPath=specLong;
        Check(library.Issues(draft).Any(issue=>issue.Field==SurfaceLibrary.Field.Specular&&issue.Message.Contains("aspect ratio",StringComparison.OrdinalIgnoreCase)),
            "a 1:8 specular map with the same width as the 1:4 diffuse has no specular ratio issue");
        draft.SpecularPath=spec128;draft.BumpPath=specLong;
        Check(library.Issues(draft).Any(issue=>issue.Field==SurfaceLibrary.Field.Bump&&issue.Message.Contains("aspect ratio",StringComparison.OrdinalIgnoreCase)),
            "a 1:8 bump map with the same width as the 1:4 diffuse has no bump ratio issue");
    }

    private static void NativeProtection(SurfaceLibrary library,string surfaces)
    {
        var native=library.Load().Single(entry=>entry.Id=="native_lane_1");
        Check(!native.IsCustom,"the seeded native surface was reported as custom");
        var draft=library.Edit(native);draft.SpecularStrength=1.5;
        var savedEntry=library.Save(draft,false,FramePng);
        Check(!savedEntry.IsCustom,"native edit changed removal eligibility");
        Check(!ReadFixtureEntry(native.Folder).ContainsKey("native"),"missing native flag was not preserved");
        Throws<InvalidDataException>(()=>library.Remove(native),"removing a native surface must be refused");
        var duplicate=library.NewDraft();
        duplicate.Id="native_lane";duplicate.Name="Duplicate native";
        Check(library.Validate(duplicate)!=null,"a duplicate native identifier was accepted for creation");
        var stale=native with { IsCustom=true };
        Throws<InvalidDataException>(()=>library.Remove(stale),"removing a native surface through a stale custom selection must be refused");
        var staleDraft=library.Edit(stale);library.Save(staleDraft,false,FramePng);
        Check(!library.Load().Single(e=>e.Id==native.Id).IsCustom,"stale selection converted native to custom");
    }

    private static void LegacyTextureRoundtrip(string game)
    {
        foreach (var (width, isCustom) in new[] { (128u, false), (1024u, true) })
        {
            var (runtime, shelf, _) = EmptySurfaceShelf(game, "legacy-width-" + width);
            SeedNative(shelf);
            var folder = Path.Combine(shelf, "native_lane");
            var row = ReadFixtureEntry(folder);
            row["source"] = isCustom ? "Custom" : "Native";
            row["native"] = !isCustom;
            WriteFixtureEntry(folder, row);
            // These are registered catalogue maps, including an independently sized specular.
            byte[] diffuse = Dds(width, 2048, Dxt5), specular = Dds(512, 2048, Dxt1), bump = Dds(width, 2048, Dxt1);
            File.WriteAllBytes(Path.Combine(folder, "native_lane.dds"), diffuse);
            File.WriteAllBytes(Path.Combine(folder, "native_lane_spec.dds"), specular);
            File.WriteAllBytes(Path.Combine(folder, "native_lane_bump.dds"), bump);
            File.WriteAllText(Path.Combine(folder, "native_lane.mtl"),
                "$SUBMATERIAL road1\n$TEXTURE_MTL 0 native_lane.dds\n$TEXTURE_MTL 1 native_lane_spec.dds\n$TEXTURE_MTL 2 native_lane_bump.dds\n$END\n");
            var library = new SurfaceLibrary(runtime);
            var original = library.Load().Single();
            var edit = library.Edit(original);
            void CheckMaps(SurfaceDraft draft)
            {
                Check(library.Validate(draft) == null, "registered legacy maps could not reopen: " + library.Validate(draft));
                Check(File.ReadAllBytes(draft.DiffusePath).SequenceEqual(diffuse) &&
                    File.ReadAllBytes(draft.SpecularPath).SequenceEqual(specular) &&
                    File.ReadAllBytes(draft.BumpPath).SequenceEqual(bump), "legacy map contents changed");
            }
            CheckMaps(edit);
            Check(library.ValidateTexture(edit.DiffusePath) != null, "a legacy map was accepted as a fresh texture");
            string retained = edit.DiffusePath;
            string replacement = Path.Combine(runtime, "replacement.dds");
            var changedPixels = (byte[])diffuse.Clone();
            changedPixels[HeaderBytes] ^= 0x80;
            File.WriteAllBytes(replacement, changedPixels);
            edit.DiffusePath = replacement;
            Check(library.Issues(edit).Any(issue => issue.Field == SurfaceLibrary.Field.Diffuse),
                "replacing legacy pixels was incorrectly treated as retaining the registered map");
            edit.DiffusePath = retained;
            edit.Description = "Metadata edit with legacy maps";
            var saved = library.Save(edit, false, FramePng);
            var reopened = library.Edit(library.Load().Single());
            Check(reopened.Description == edit.Description && saved.IsCustom == isCustom, "metadata or ownership changed on reopen");
            CheckMaps(reopened);
            var copy = library.CopyDraft(saved);
            CheckMaps(copy);
            var copied = library.Save(copy, false, FramePng);
            Check(copied.IsCustom && copied.Folder != saved.Folder && copied.Id != saved.Id, "legacy copy did not get independent assets");
            CheckMaps(library.Edit(library.Load().Single(item => item.Id == copied.Id)));
            CheckMaps(library.Edit(library.Load().Single(item => item.Id == saved.Id)));
        }
    }
    private static void CreateDiscoverRemove(SurfaceLibrary library,string game,string runtime,string surfaces,string diffuse512)
    {
        string id="fixture_created_lane";
        var draft=library.NewDraft();
        draft.Id=id;draft.Name="Fixture created lane";draft.DiffusePath=diffuse512;
        draft.Phases.Add(new SurfacePhaseDraft{Token="PHASE_ROAD",ShowChannel=2,Cost=new(){{"workers",0.2}}});
        var entry=library.Save(draft,false,FramePng);
        Check(entry.IsCustom&&entry.Id.StartsWith(id+"_",StringComparison.Ordinal)&&entry.Id==draft.Id,"the created entry has no allocated numeric identity");
        id=entry.Id;
        Check(entry.Folder.Equals(Path.Combine(surfaces,id),StringComparison.OrdinalIgnoreCase),"the created folder is wrong");
        Check(File.Exists(Path.Combine(entry.Folder,id+".mtl")),"the material file was not written");
        Check(File.Exists(Path.Combine(entry.Folder,id+".dds")),"the diffuse map was not written");
        Check(File.Exists(Path.Combine(entry.Folder,id+"_spec.dds")),"the specular map was not written");
        Check(File.Exists(Path.Combine(entry.Folder,id+"_bump.dds")),"the bump map was not written");
        Check(File.ReadAllBytes(entry.PreviewPath).SequenceEqual(FramePng),"the created entry did not publish the captured PNG");
        string material=File.ReadAllText(Path.Combine(entry.Folder,id+".mtl"));
        Check(material.StartsWith("\n$SUBMATERIAL road1\n",StringComparison.Ordinal)&&material.EndsWith("$END\n",StringComparison.Ordinal),"the material file does not match the expected layout");
        var json=ReadFixtureEntry(entry.Folder);
        Check((bool?)json["native"]==false,"the created surface is not marked native:false");
        Check(json["cost_unit"]!.GetValue<string>()==CostUnit,"the created cost unit text is wrong");
        Check(Math.Abs(json["construction_phases"]![0]!["cost"]!["workers"]!.GetValue<double>()-0.2)<1e-9,"the new phase's workers amount is wrong");

        var catalogue=new RoadCatalogue(runtime);
        Check(catalogue.Surfaces.Any(s=>s.Id==id),"RoadCatalogue did not discover the created surface");

        string roadDir=Path.Combine(game,"roads",id);Directory.CreateDirectory(roadDir);
        File.WriteAllBytes(Path.Combine(roadDir,id+".dds"),File.ReadAllBytes(diffuse512));
        File.WriteAllBytes(Path.Combine(roadDir,id+".mtl"),Encoding.UTF8.GetBytes("definition copy"));
        library.Remove(entry);
        Check(!library.Load().Any(e=>e.Id==id),"the removed surface stayed in the catalogue");
        Check(File.Exists(Path.Combine(roadDir,id+".dds")),"removing the catalogue surface deleted the road definition's DDS copy");
        Check(File.Exists(Path.Combine(roadDir,id+".mtl")),"removing the catalogue surface deleted the road definition's material copy");
        string archive=Path.Combine(runtime,"backups/surfaces");
        Check(Directory.Exists(archive)&&Directory.EnumerateDirectories(archive,"*",SearchOption.AllDirectories).Any(dir=>Path.GetFileName(dir)==id),"the removed surface was not archived outside the catalogue");
    }

    // Each shelf is private. Its runtime shares only the fixture game's blank DDS inputs.
    private static (string Runtime,string Shelf,string Catalogue) EmptySurfaceShelf(string game,string name)
    {
        string runtime=Path.Combine(game,name);
        string shelf=Path.GetFullPath(Path.Combine(runtime,"vfx/infrastructure/content/surfaces"));
        Directory.CreateDirectory(shelf);
        string catalogue=Path.Combine(shelf,"surfaces.json");
        File.WriteAllText(catalogue,"""{"eraSupported":0,"owner_note":"keep","surfaces":[]}""");
        return (runtime,shelf,catalogue);
    }

    private static void ConcurrentBlankCreates(string game,string diffuse)
    {
        var (runtime,shelf,catalogue)=EmptySurfaceShelf(game,"concurrent-creates");
        var firstLibrary=new SurfaceLibrary(runtime);
        var secondLibrary=new SurfaceLibrary(runtime);
        var first=firstLibrary.NewDraft();
        var second=secondLibrary.NewDraft();
        first.Name="First contender";
        second.Name="Second contender";
        first.DiffusePath=second.DiffusePath=diffuse;
        var inputs=new[]{diffuse,first.SpecularPath,first.BumpPath}.ToDictionary(path=>path,File.ReadAllBytes);

        using var start=new Barrier(2);
        SurfaceEntry? TrySave(SurfaceLibrary library,SurfaceDraft draft)
        {
            if(!start.SignalAndWait(TimeSpan.FromSeconds(15)))throw new TimeoutException("The other surface writer did not start.");
            try { return library.Save(draft,true,FramePng); }
            catch(IOException) { return null; }
        }
        var results=Task.WhenAll(Task.Run(()=>TrySave(firstLibrary,first)),Task.Run(()=>TrySave(secondLibrary,second))).GetAwaiter().GetResult();
        Check(results.Count(result=>result!=null)==1,"competing surface saves did not publish exactly one entry");
        var winner=results.OfType<SurfaceEntry>().Single();
        var winnerDraft=results[0]!=null?first:second;
        var loserDraft=results[0]==null?first:second;
        var loserLibrary=results[0]==null?firstLibrary:secondLibrary;
        Check(winnerDraft.Id==winner.Id&&loserDraft.Id.Length==0,"a refused create received an identity, or the successful draft did not");
        Check(winner.Id==CatalogueIdentity.NameSegment(winnerDraft.Name)+"_1","the first publication did not receive numeric identity 1");
        var reopened=new SurfaceLibrary(runtime).Load().Single();
        Check(reopened==winner&&File.ReadAllBytes(reopened.PreviewPath).SequenceEqual(FramePng),"the committed entry or captured preview does not match the winning save");
        byte[] published=File.ReadAllBytes(catalogue);
        var root=JsonNode.Parse(published)!.AsObject();
        Check((int?)root["eraSupported"]==0&&(string?)root["owner_note"]=="keep","blank publication changed existing catalogue metadata");

        Throws<IOException>(()=>loserLibrary.Save(loserDraft,true,FramePng),"retrying a stale losing draft");
        Check(loserDraft.Id.Length==0&&published.SequenceEqual(File.ReadAllBytes(catalogue)),"retrying a stale draft altered its identity or the published catalogue");
        Check(Directory.EnumerateDirectories(shelf).Single()==winner.Folder&&Directory.EnumerateFiles(shelf).Single()==catalogue,"a failed save left a folder or file in the catalogue");
        Check(inputs.All(pair=>File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),"creating surfaces altered a source texture");
    }

    private static void BlankFolderCollision(string game,string diffuse)
    {
        var (runtime,shelf,catalogue)=EmptySurfaceShelf(game,"colliding-create");
        var library=new SurfaceLibrary(runtime);
        var draft=library.NewDraft();
        draft.Name="Occupied";
        draft.DiffusePath=diffuse;
        string occupied=Path.Combine(shelf,"occupied_1");
        Directory.CreateDirectory(occupied);
        string sentinel=Path.Combine(occupied,"artist-notes.txt");
        File.WriteAllText(sentinel,"Existing work");
        byte[] original=File.ReadAllBytes(catalogue);
        Throws<IOException>(()=>library.Save(draft,true,FramePng),"creating in an occupied unregistered asset folder");
        Check(draft.Id.Length==0&&File.ReadAllBytes(catalogue).SequenceEqual(original),"a folder collision claimed an identity or rewrote the catalogue");
        Check(Directory.EnumerateFileSystemEntries(occupied).Single()==sentinel&&File.ReadAllText(sentinel)=="Existing work","a folder collision touched an existing asset");
        Check(Directory.EnumerateDirectories(shelf).Single()==occupied&&Directory.EnumerateFiles(shelf).Single()==catalogue,"a folder collision left a new catalogue file or directory");

        draft.Name="Available";
        var saved=library.Save(draft,true,FramePng);
        Check(saved.Id=="available_1"&&draft.Id==saved.Id,"the occupied folder consumed an identity or prevented retry with another name");
    }

    private static void EditPreservation(SurfaceLibrary library,string surfaces,string diffuse512)
    {
        string id="fixture_edit_lane",folder=Path.Combine(surfaces,id);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder,id+".dds"),File.ReadAllBytes(diffuse512));
        var blankMaps=library.NewDraft();
        File.Copy(blankMaps.SpecularPath,Path.Combine(folder,id+"_spec.dds"),true);
        File.Copy(blankMaps.BumpPath,Path.Combine(folder,id+"_bump.dds"),true);
        File.WriteAllText(Path.Combine(folder,id+".mtl"),"placeholder material");
        File.WriteAllBytes(Path.Combine(folder,"preview.png"),new byte[]{137,80,78,71,13,10,26,10});
        File.WriteAllText(Path.Combine(folder,"notes.txt"),"keep this user file");
        var json=new JsonObject
        {
            ["name"]="Fixture edit lane",
            ["id"]=id,
            ["render_channel"]=2,
            ["custom_root_flag"]="keep-me",
            ["extra_threshold"]=7,
            ["construction_phases"]=new JsonArray(new JsonObject
            {
                ["phase"]="PHASE_ROAD",
                ["show_channel"]=2,
                ["amount_basis"]="SEGMENT_LENGTH",
                ["role"]="base",
                ["cost"]=new JsonObject{{"workers",0.2}}
            }),
            ["construction_cost"]=new JsonObject{{"workers",0.2}},
            ["cost_unit"]="stale unit text",
            ["native"]=false
        };
        WriteFixtureEntry(folder,json);

        var entry=library.Load().Single(item=>item.Folder==folder);
        Check(entry.IsCustom,"the seeded custom surface was reported native");
        var draft=library.Edit(entry);
        draft.Name="Fixture edit lane edited";
        draft.Phases[0].Cost["workers"]=0.35;
        library.Save(draft,false,FramePng);

        var saved=ReadFixtureEntry(folder);
        Check(saved["custom_root_flag"]!.GetValue<string>()=="keep-me","an unknown root key was lost on edit");
        Check(saved["extra_threshold"]!.GetValue<int>()==7,"an unknown numeric root key was lost on edit");
        Check(saved["name"]!.GetValue<string>()=="Fixture edit lane edited","the name was not updated");
        var phase=saved["construction_phases"]!.AsArray()[0]!.AsObject();
        Check(phase["amount_basis"]!.GetValue<string>()=="SEGMENT_LENGTH","per-phase amount_basis was lost on edit");
        Check(phase["role"]!.GetValue<string>()=="base","per-phase role was lost on edit");
        Check(Math.Abs(phase["cost"]!.AsObject()["workers"]!.GetValue<double>()-0.35)<1e-9,"the per-phase cost was not updated");
        Check(Math.Abs(saved["construction_cost"]!.AsObject()["workers"]!.GetValue<double>()-0.35)<1e-9,"construction_cost was not aggregated on edit");
        Check(saved["cost_unit"]!.GetValue<string>()=="stale unit text","the authored cost unit was overwritten");
        Check(File.Exists(Path.Combine(folder,"notes.txt"))&&File.ReadAllText(Path.Combine(folder,"notes.txt"))=="keep this user file","an unrelated user file was lost on edit");

        Check(File.ReadAllBytes(Path.Combine(folder,"preview.png")).SequenceEqual(FramePng),"confirmed metadata edit did not publish its frame");
        // Same-token phases must carry their own metadata through removal/reordering.
        var first=saved["construction_phases"]!.AsArray()[0]!.DeepClone().AsObject();
        var second=first.DeepClone().AsObject();second["role"]="second";
        var third=first.DeepClone().AsObject();third["role"]="third";
        saved["construction_phases"]=new JsonArray(first,second,third);WriteFixtureEntry(folder,saved);
        var reordered=library.Edit(library.Load().Single(item=>item.Id==entry.Id));
        reordered.Phases.RemoveAt(0);reordered.Phases.Reverse();library.Save(reordered,false,FramePng);
        var resulting=ReadFixtureEntry(folder)["construction_phases"]!.AsArray();
        Check((string?)resulting[0]!["role"]=="third"&&(string?)resulting[1]!["role"]=="second","phase metadata moved to another phase");
        // A previous thumbnail is replaced by the captured frame without blending.
        File.WriteAllBytes(Path.Combine(folder,"preview.png"),library.Preview(Path.Combine(folder,id+".dds")));
        var adjusted=library.Edit(library.Load().Single(item=>item.Id==entry.Id));
        adjusted.DiffuseStrength=.5;
        library.Save(adjusted,false,FramePng);
        Check(File.ReadAllBytes(Path.Combine(folder,"preview.png")).SequenceEqual(FramePng),"appearance edit saved different pixels from the supplied frame");

        var entry2=library.Load().Single(item=>item.Id==entry.Id);
        var draft2=library.Edit(entry2);
        var changed=ReadFixtureEntry(folder);
        changed["changed_outside"]=true;
        WriteFixtureEntry(folder,changed);
        Throws<IOException>(()=>library.Save(draft2,false,FramePng),"saving after the surface changed outside the editor must be refused");
    }
    private static void ValidationRejections(SurfaceLibrary library,string diffuse512)
    {
        var draft=library.NewDraft();
        draft.Id="fixture_invalid_lane";draft.Name="Fixture invalid lane";draft.DiffusePath=diffuse512;
        Check(library.Validate(draft)==null,"a surface with an empty construction recipe was rejected");
        draft.Phases.Add(new SurfacePhaseDraft{Token="PHASE_ROAD",ShowChannel=2,Cost=new()});
        Check(library.Validate(draft)!=null,"a phase with no materials was accepted");
        draft.Phases[0].Cost["workers"]=0;
        Check(library.Validate(draft)!=null,"a zero material amount was accepted");
        draft.Phases[0].Cost["workers"]=-1;
        Check(library.Validate(draft)!=null,"a negative material amount was accepted");
        draft.Phases[0].Cost.Clear();draft.Phases[0].Cost["not_a_resource"]=0.2;
        Check(library.Validate(draft)!=null,"an unknown material was accepted");
        draft.Phases[0].Cost.Clear();draft.Phases[0].Cost["workers"]=0.2;
        draft.Phases[0].Token="NOT_A_PHASE";
        Check(library.Validate(draft)!=null,"an unknown construction phase was accepted");
        draft.Phases[0].Token="PHASE_ROAD";draft.Phases[0].ShowChannel=999;
        Check(library.Validate(draft)!=null,"an out of range show channel was accepted");
        draft.Phases[0].ShowChannel=2;
        Check(library.Validate(draft)==null,"a valid draft was rejected: "+library.Validate(draft));
    }

    private static void Malformed(SurfaceLibrary library,string game,string surfaces)
    {
        Check(library.Validate(null!)!=null,"a null draft was accepted");
        Check(library.Validate(new SurfaceDraft())!=null,"an empty draft was accepted");
        Throws<InvalidDataException>(()=>library.Edit(new SurfaceEntry(Path.Combine(game,"WorldOverhaul"),"escape","Escape","",true)),"editing a folder outside the catalogue");
        Throws<InvalidDataException>(()=>library.Remove(new SurfaceEntry(Path.Combine(game,"outside"),"escape","Escape","",true)),"removing a folder outside the catalogue");
        string traversing=Path.Combine(surfaces,"..","escape");
        Throws<InvalidDataException>(()=>library.Remove(new SurfaceEntry(traversing,"escape","Escape","",true)),"removing a traversing folder");
        var draft=library.NewDraft();draft.Id="../escape";draft.Name="Escape";
        Check(library.Validate(draft)!=null,"a traversal identifier passed validation");
        Throws<InvalidDataException>(()=>library.Save(draft,false,FramePng),"saving a traversal identifier");
        string malformed=Path.Combine(surfaces,"fixture_malformed_lane");
        Directory.CreateDirectory(malformed);
        string catalogue=Path.Combine(surfaces,"surfaces.json");
        string before=File.ReadAllText(catalogue);File.WriteAllText(catalogue,"{ this is not json");
        Throws<System.Text.Json.JsonException>(()=>library.Edit(new SurfaceEntry(malformed,"fixture_malformed_lane","Malformed","",true)),"editing a malformed surface definition");
        Throws<System.Text.Json.JsonException>(()=>library.Remove(new SurfaceEntry(malformed,"fixture_malformed_lane","Malformed","",true)),"removing a malformed surface definition");
        File.WriteAllText(catalogue,before);
    }

    // A junction or symlink inside a surface folder must never be followed. Remove archives
    // the folder verbatim, so only Edit (which snapshots the tree) is asserted here. When the
    // host cannot create a link without elevation the check is skipped and reported.
    private static void LinkRejection(SurfaceLibrary library,string surfaces,string output)
    {
        string id="fixture_link_lane",folder=Path.Combine(surfaces,id);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder,id+".dds"),Dds(128,2048,Dxt5));
        File.WriteAllBytes(Path.Combine(folder,id+"_spec.dds"),Dds(128,2048,Dxt1));
        File.WriteAllBytes(Path.Combine(folder,id+"_bump.dds"),Dds(128,2048,Dxt1));
        File.WriteAllText(Path.Combine(folder,id+".mtl"),"\n$SUBMATERIAL road1\n\n$END\n");
        File.WriteAllBytes(Path.Combine(folder,"preview.png"),new byte[]{137,80,78,71,13,10,26,10});
        var json=new JsonObject
        {
            ["name"]="Fixture link lane",["id"]=id,["render_channel"]=2,["native"]=false,
            ["construction_phases"]=new JsonArray(new JsonObject{["phase"]="PHASE_ROAD",["show_channel"]=2,["cost"]=new JsonObject{{"workers",0.2}}}),
            ["construction_cost"]=new JsonObject{{"workers",0.2}},["cost_unit"]=CostUnit
        };
        WriteFixtureEntry(folder,json);
        string link=Path.Combine(folder,"linked");
        try { Directory.CreateSymbolicLink(link,output); }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Console.WriteLine("SKIP surface library: nested link rejection (could not create a link: "+error.GetType().Name+")");
            Directory.Delete(folder,true);
            return;
        }
        try
        {
            var entry=library.Load().Single(item=>item.Folder==folder);
            Throws<IOException>(()=>library.Edit(entry),"editing a surface that contains a nested link must be refused");
        }
        finally
        {
            if(Directory.Exists(link))Directory.Delete(link);
            if(Directory.Exists(folder))Directory.Delete(folder,true);
        }
    }
}
