using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal sealed record RoadMarkingEntry(string Id,string Name,string Preview,bool IsCustom);
internal sealed class RoadMarkingDraft
{
    internal string Id="",Name="",Style="SOLID",ColourName="White",TexturePath="";
    internal string BlueprintColour="",BlueprintTexturePath="",BlueprintTextureName="";
    internal JsonObject? OriginalEntry;
    internal bool IsCopy;
    internal double Width=.15,StripeLength=3,GapLength=6;
    internal RoadMarkingEntry? Existing;
    internal string OriginalJson="",Profile="";
    internal Dictionary<string,byte[]> OriginalFiles=new(StringComparer.OrdinalIgnoreCase);
    internal string? OriginalFolder;
    internal string OriginalAppearance="";
}
internal sealed class RoadMarkingLibrary
{
    private readonly string runtime,folder,jsonPath,profilePath,vfx;
    private string cachedPath=""; private long cachedLength,cachedStamp; private byte[] cachedBytes=[]; private SKColor cachedColour;
    internal RoadMarkingLibrary(string runtime){this.runtime=Path.GetFullPath(runtime);vfx=Configuration.Within(this.runtime,"vfx/infrastructure");folder=Configuration.Within(vfx,"content/markings");jsonPath=Configuration.Within(folder,"markings.json");profilePath=Configuration.Within(this.runtime,"config/infrastructure/_profiles/line_profiles.ini");}
    internal IReadOnlyList<RoadMarkingEntry> Load()=>Items().OfType<JsonObject>().Where(j=>j["token"]!=null).Select(j=>new RoadMarkingEntry(CatalogueIdentity.Reference(j),j["name"]?.GetValue<string>()??CatalogueIdentity.Reference(j),RoadCatalogue.Local(EntryFolder(j),S(j,"preview")),j["source"] is JsonValue source?!string.Equals(source.GetValue<string>(),"Native",StringComparison.OrdinalIgnoreCase):j["native"]?.GetValue<bool>()==false)).ToList();
    internal string GameRoot=>Path.GetDirectoryName(runtime)!;
    internal NativeAssetScene NativePreview(RoadMarkingDraft d)
    {
        if(Validate(d) is {} error)throw new IOException(error);
        var vertices=new List<WorldOverhaul.BuildingEditor.Viewport.NativeViewer.NativeViewerSurfaceVertex>();
        var indices=new List<uint>();
        float width=(float)d.Width,length=24;
        void Stripe(float start,float end){uint first=(uint)vertices.Count;
            vertices.AddRange([new(-width/2,10.03f,start,0,0),new(width/2,10.03f,start,1,0),new(width/2,10.03f,end,1,1),new(-width/2,10.03f,end,0,1)]);
            indices.AddRange([first,first+2,first+1,first,first+3,first+2]);}
        if(d.Style=="SOLID")Stripe(-length/2,length/2);
        else for(float start=-length/2;start<length/2;start+=(float)(d.StripeLength+d.GapLength))Stripe(start,Math.Min(length/2,start+(float)d.StripeLength));
        return new([], [new(new("marking",d.TexturePath,vertices,indices,MaterialIsTexture:true))]);
    }
    private JsonArray Items(){var items=JsonNode.Parse(RoadText.BoundedText(jsonPath))!["markings"]!.AsArray();_=CatalogueIdentity.NextId(items);return items;}
    private static string S(JsonNode j,string key)=>j[key]?.GetValue<string>()??throw new IOException("Missing marking "+key);
    private string EntryFolder(JsonNode j)=>j["asset_directory"] is JsonValue?Configuration.Within(folder,S(j,"asset_directory")):folder;
    internal RoadMarkingDraft NewDraft(){var first=Items().OfType<JsonObject>().FirstOrDefault(j=>j["token"]!=null);return new(){TexturePath=first==null?"":RoadCatalogue.Local(EntryFolder(first),S(first,"texture")),OriginalJson=File.ReadAllText(jsonPath)};}
    private static string Appearance(RoadMarkingDraft d)=>string.Join("|",d.Style,RoadText.Number(d.Width),RoadText.Number(d.StripeLength),RoadText.Number(d.GapLength),d.TexturePath);
    internal RoadMarkingDraft Edit(RoadMarkingEntry entry)
    {
        var d=NewDraft();var j=Items().Single(j=>CatalogueIdentity.Reference(j!.AsObject())==entry.Id)!;d.Id=entry.Id;d.Name=entry.Name;d.Existing=entry;d.Profile=S(j,"token").Split(' ',StringSplitOptions.RemoveEmptyEntries).Last();
        d.Style=S(j,"style").ToUpperInvariant();d.Width=Number(j,"width_m");d.StripeLength=Number(j,"stripe_length_m");d.GapLength=Number(j,"gap_length_m");d.TexturePath=RoadCatalogue.Local(EntryFolder(j),S(j,"texture"));d.ColourName=j["color_name"]?.GetValue<string>()??entry.Id.Split('_')[0];d.OriginalFolder=EntryFolder(j);foreach(string file in Directory.EnumerateFiles(d.OriginalFolder,"*",SearchOption.AllDirectories)){Configuration.Within(d.OriginalFolder,Path.GetRelativePath(d.OriginalFolder,file));d.OriginalFiles[file]=File.ReadAllBytes(file);}d.OriginalEntry=(JsonObject)j.DeepClone();
        if(j["blueprint"] is JsonObject blueprint){d.BlueprintColour=(string?)blueprint["color"]??"";d.BlueprintTextureName=(string?)blueprint["texture"]??"";if(d.BlueprintTextureName.Length>0)d.BlueprintTexturePath=Configuration.Within(d.OriginalFolder!,d.BlueprintTextureName);}
        d.OriginalAppearance=Appearance(d);return d;
    }
    internal RoadMarkingDraft CopyDraft(RoadMarkingEntry entry){var d=Edit(entry);d.Existing=null;d.IsCopy=true;d.Name+=" - Copy";d.Id=CatalogueIdentity.NameSegment(d.Name);return d;}
    internal string? Validate(RoadMarkingDraft d)
    {
        if(!Regex.IsMatch(d.Id,@"^[a-z0-9][a-z0-9_-]{0,127}$"))return "Use an ID of 2–64 lowercase letters, numbers and underscores.";
        if(string.IsNullOrWhiteSpace(d.Name)||d.Name.Length>100||d.Name.Any(char.IsControl))return "Enter a name of up to 100 characters.";
        if(string.IsNullOrWhiteSpace(d.ColourName)||d.ColourName.Length>40||d.ColourName.Any(char.IsControl))return "Enter a colour name of up to 40 characters.";
        if(d.Style is not ("SOLID" or "DASHED"))return "Choose solid or dashed.";
        if(!double.IsFinite(d.Width)||d.Width<=0||d.Width>10||!double.IsFinite(d.StripeLength)||d.StripeLength<=0||d.StripeLength>1000||!double.IsFinite(d.GapLength)||d.GapLength<=0||d.GapLength>1000)return "Width must be 0–10 m; stripe and gap lengths must be 0–1000 m, all greater than zero.";
        if(d.BlueprintColour.Length>0&&!Regex.IsMatch(d.BlueprintColour,@"^rgb\(\s*(?:25[0-5]|2[0-4]\d|1?\d?\d)\s*,\s*(?:25[0-5]|2[0-4]\d|1?\d?\d)\s*,\s*(?:25[0-5]|2[0-4]\d|1?\d?\d)\s*\)$"))return "Blueprint colour must be rgb(red, green, blue), from 0 to 255.";
        try{if(d.BlueprintTexturePath.Length>0)Texture(d.BlueprintTexturePath);Texture(d.TexturePath);}catch(Exception e) when(e is IOException or ArgumentException){return e.Message;}return null;
    }
    private byte[] Texture(string path)
    {
        if(!Path.GetExtension(path).Equals(".dds",StringComparison.OrdinalIgnoreCase)||!File.Exists(path))throw new IOException("Choose a DDS texture.");
        string full=Path.GetFullPath(path);var info=new FileInfo(full);
        if(info.Length>16*1024*1024||info.Length<128)throw new IOException("DDS textures must be 128 bytes to 16 MiB.");
        if(cachedPath==full&&cachedLength==info.Length&&cachedStamp==info.LastWriteTimeUtc.Ticks)return cachedBytes;
        byte[] bytes=File.ReadAllBytes(full);uint height=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12)),width=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16));
        if(width==0||height==0||width>4096||height>4096||(long)width*height>4*1024*1024)throw new IOException("DDS textures must be at most 4096 pixels per side and four million pixels total.");
        var tex=DdsImage.Decode(bytes,full);long r=0,g=0,b=0;for(int i=0;i<tex.Rgba.Length;i+=4){r+=tex.Rgba[i];g+=tex.Rgba[i+1];b+=tex.Rgba[i+2];}int count=tex.Rgba.Length/4;
        cachedColour=new((byte)(r/count),(byte)(g/count),(byte)(b/count));cachedPath=full;cachedLength=info.Length;cachedStamp=info.LastWriteTimeUtc.Ticks;cachedBytes=bytes;return bytes;
    }
    internal byte[] Preview(RoadMarkingDraft d)
    {
        Texture(d.TexturePath);const float scale=512/4.6f;float lineWidth=(float)Math.Clamp(d.Width*scale,1,1200);int imageWidth=Math.Max(128,(int)Math.Ceiling(lineWidth)+16);
        using var bitmap=new SKBitmap(imageWidth,2048);using var canvas=new SKCanvas(bitmap);canvas.Clear(SKColors.Transparent);using var paint=new SKPaint{Color=cachedColour,IsAntialias=true};float left=(imageWidth-lineWidth)/2;
        if(d.Style=="SOLID")canvas.DrawRect(left,0,lineWidth,2048,paint);else {float stripe=(float)Math.Max(1,d.StripeLength*scale),gap=(float)Math.Max(1,d.GapLength*scale);for(float y=0;y<2048;y+=stripe+gap)canvas.DrawRect(left,y,lineWidth,stripe,paint);}
        using var image=SKImage.FromBitmap(bitmap);return image.Encode(SKEncodedImageFormat.Png,100).ToArray();
    }
    // Close-up for catalogue/editor UI only. Exported road-preview images retain their physical scale.
    internal byte[] DisplayPreview(RoadMarkingDraft d)
    {
        Texture(d.TexturePath);
        using var bitmap=new SKBitmap(360,360);using var canvas=new SKCanvas(bitmap);
        canvas.Clear(new SKColor(48,54,53));
        using var paint=new SKPaint{Color=cachedColour,IsAntialias=true};
        float width=(float)Math.Clamp(d.Width*120,8,280),left=(360-width)/2;
        if(d.Style=="SOLID")canvas.DrawRect(left,0,width,360,paint);
        else {
            float stripe=(float)(120*d.StripeLength/(d.StripeLength+d.GapLength));
            for(float y=0;y<360;y+=120)canvas.DrawRect(left,y+(120-stripe)/2,width,stripe,paint);
        }
        using var image=SKImage.FromBitmap(bitmap);return image.Encode(SKEncodedImageFormat.Png,100).ToArray();
    }
    internal void Save(RoadMarkingDraft d)
    {
        if(Validate(d) is {} problem)throw new IOException(problem);if(d.Existing!=null&&d.Id!=d.Existing.Id)throw new IOException("Existing marking IDs cannot change.");CheckOriginal(d);
        var root=JsonNode.Parse(d.OriginalJson)!;var items=root["markings"]!.AsArray();
        var existing=d.Existing==null?null:items.OfType<JsonObject>().Single(j=>CatalogueIdentity.Reference(j)==d.Id);
        var j=(JsonObject?)((existing??d.OriginalEntry)?.DeepClone())??new JsonObject();
        if(d.Existing==null)d.Id=CatalogueIdentity.AssignNew(j,items,CatalogueIdentity.NameSegment(d.Name));
        string targetFolder=EntryFolder(j);
        if(d.Existing==null&&Path.Exists(targetFolder))throw new IOException("The marking asset directory already exists.");
        string profile=d.Existing==null?d.Id:d.Profile;
        string textureName=(string?)j["texture"]??"line.dds",preview=(string?)j["preview"]??"preview.png";
        if(Configuration.Within(targetFolder,textureName).Equals(Configuration.Within(targetFolder,preview),StringComparison.OrdinalIgnoreCase))throw new IOException("Texture and preview must use different files.");
        if(d.BlueprintColour.Length>0||d.BlueprintTexturePath.Length>0){
            var blueprint=(JsonObject?)j["blueprint"]?.DeepClone()??new JsonObject();
            if(d.BlueprintColour.Length>0)blueprint["color"]=d.BlueprintColour;else blueprint.Remove("color");
            if(d.BlueprintTexturePath.Length>0){if(d.BlueprintTextureName.Length==0)d.BlueprintTextureName="blueprint.dds";blueprint["texture"]=d.BlueprintTextureName;}else blueprint.Remove("texture");
            j["blueprint"]=blueprint;
        }else j.Remove("blueprint");
        if(d.BlueprintTexturePath.Length>0&&new[]{textureName,preview}.Any(n=>Configuration.Within(targetFolder,n).Equals(Configuration.Within(targetFolder,d.BlueprintTextureName),StringComparison.OrdinalIgnoreCase)))throw new IOException("Blueprint, texture and preview must use separate files.");
        j["name"]=d.Name;j["token"]="$ADD_LINES "+profile;j["style"]=d.Style.ToLowerInvariant();j["color_name"]=d.ColourName;
        // Keep authored colour/preview metadata on identity-only edits.
        bool changed=d.OriginalAppearance!=Appearance(d);
        if(changed)j["color"]=$"rgb({cachedColour.Red}, {cachedColour.Green}, {cachedColour.Blue})";
        j["width_m"]=d.Width;j["stripe_length_m"]=d.StripeLength;j["gap_length_m"]=d.GapLength;j["texture"]=textureName;j["preview"]=preview;
        if(d.Existing==null){j["native"]=false;j["source"]="Custom";}
        if(existing!=null)items[items.IndexOf(existing)]=j;else items.Add(j);
        var changes=new Dictionary<string,byte[]?>{[jsonPath]=Encoding.UTF8.GetBytes(root.ToJsonString(new(){WriteIndented=true})),[profilePath]=Encoding.UTF8.GetBytes(Profiles(items)),[Configuration.Within(targetFolder,textureName)]=Texture(d.TexturePath)};
        if(d.IsCopy&&d.OriginalFolder!=null)foreach(var pair in d.OriginalFiles){string target=Configuration.Within(targetFolder,Path.GetRelativePath(d.OriginalFolder,pair.Key));changes.TryAdd(target,pair.Value);}
        if(d.BlueprintTexturePath.Length>0)changes[Configuration.Within(targetFolder,d.BlueprintTextureName)]=Texture(d.BlueprintTexturePath);
        if(changed||!File.Exists(Configuration.Within(targetFolder,preview)))changes[Configuration.Within(targetFolder,preview)]=Preview(d);
        Commit(changes,()=>{CheckOriginal(d);if(d.Existing==null&&Path.Exists(targetFolder))throw new IOException("The marking asset directory appeared while saving.");});
    }

    internal void Remove(RoadMarkingEntry entry)
    {
        var current=Load().Single(e=>e.Id==entry.Id);if(!current.IsCustom)throw new IOException("Native markings cannot be removed.");var d=Edit(current);
        string config=Configuration.Within(runtime,"config/infrastructure");foreach(string file in Directory.EnumerateFiles(config,"*.ini",SearchOption.AllDirectories)){Configuration.Within(config,Path.GetRelativePath(config,file));if(RoadText.Tokens(RoadText.BoundedText(file)).Any(t=>t.Key=="ADD_LINES"&&t.Value.Equals(d.Profile,StringComparison.OrdinalIgnoreCase)))throw new IOException("This marking is used by an infrastructure definition. Remove that use first.");}
        var root=JsonNode.Parse(d.OriginalJson)!;var items=root["markings"]!.AsArray();items.Remove(items.Single(j=>CatalogueIdentity.Reference(j!.AsObject())==entry.Id));string profiles=Profiles(items);
        var changes=new Dictionary<string,byte[]?>{[jsonPath]=Encoding.UTF8.GetBytes(root.ToJsonString(new(){WriteIndented=true})),[profilePath]=Encoding.UTF8.GetBytes(profiles)};
        if(d.OriginalFolder!=null&&!Path.GetFullPath(d.OriginalFolder).Equals(Path.GetFullPath(folder),StringComparison.OrdinalIgnoreCase)){
            string prefix=Path.TrimEndingDirectorySeparator(d.OriginalFolder)+Path.DirectorySeparatorChar;
            if(items.OfType<JsonObject>().Any(j=>EntryFolder(j).Equals(d.OriginalFolder,StringComparison.OrdinalIgnoreCase)||EntryFolder(j).StartsWith(prefix,StringComparison.OrdinalIgnoreCase)))throw new IOException("Marking assets are shared by another entry.");
            foreach(string file in d.OriginalFiles.Keys)changes[file]=null;
        }
        Commit(changes,()=>CheckOriginal(d));
    }
    private static double Number(JsonNode j,string key)=>j[key]?.GetValue<double>()??throw new IOException("Missing marking "+key);
    private string Profiles(JsonArray items)
    {
        var output=new StringBuilder("# Generated from vfx/infrastructure/content/markings/markings.json. Edit the catalogue.\n");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var j in items.OfType<JsonObject>().Where(j=>j["token"]!=null))
        {
            string token=S(j,"token");var parts=token.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length!=2||parts[0]!="$ADD_LINES"||!Regex.IsMatch(parts[1],@"^[A-Za-z0-9_-]+$")||!names.Add(parts[1]))throw new IOException("Invalid or duplicate marking profile: "+token);
            string style=S(j,"style").ToUpperInvariant();double width=Number(j,"width_m"),stripe=Number(j,"stripe_length_m"),gap=Number(j,"gap_length_m");
            if(style is not ("SOLID" or "DASHED")||!double.IsFinite(width)||width<=0||width>10||!double.IsFinite(stripe)||stripe<=0||stripe>1000||!double.IsFinite(gap)||gap<=0||gap>1000)throw new IOException("Invalid marking profile values: "+parts[1]);
            string texture=RoadCatalogue.Local(EntryFolder(j),S(j,"texture"));
            string relative=Path.GetRelativePath(vfx,texture).Replace('\\','/');
            if(relative.Any(char.IsWhiteSpace)||relative.Contains('"'))throw new IOException("Marking texture filenames cannot contain whitespace or quotes.");
            output.Append("\n$LINE_PROFILE ").Append(parts[1]).Append("\n$STYLE ").Append(style).Append("\n$WIDTH ").Append(RoadText.Number(width)).Append('\n');
            if(style=="DASHED")output.Append("$STRIPE_LENGTH ").Append(RoadText.Number(stripe)).Append("\n$GAP_LENGTH ").Append(RoadText.Number(gap)).Append('\n');
            output.Append("$TEXTURE ").Append(relative).Append("\n$LINE_PROFILE_ADD\n");
        }
        return output.ToString();
    }
    internal static void GenerateProfiles(string runtime)
    {
        var library=new RoadMarkingLibrary(runtime);
        if(!File.Exists(library.jsonPath))return;
        string text=library.Profiles(library.Items());
        if(File.Exists(library.profilePath)&&File.ReadAllText(library.profilePath)==text)return;
        Directory.CreateDirectory(Path.GetDirectoryName(library.profilePath)!);
        string temporary=library.profilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temporary,text,new UTF8Encoding(false));File.Move(temporary,library.profilePath,true);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    private void CheckOriginal(RoadMarkingDraft d){if(File.ReadAllText(jsonPath)!=d.OriginalJson)throw new IOException("The marking catalogue changed outside the editor. Reopen it before saving.");if(d.OriginalFolder!=null&&Directory.EnumerateFiles(d.OriginalFolder,"*",SearchOption.AllDirectories).Count()!=d.OriginalFiles.Count)throw new IOException("Marking assets changed outside the editor. Reopen it before saving.");foreach(var pair in d.OriginalFiles)if(!File.Exists(pair.Key)||!File.ReadAllBytes(pair.Key).AsSpan().SequenceEqual(pair.Value))throw new IOException("Marking assets changed outside the editor. Reopen it before saving.");}
    private void Commit(Dictionary<string,byte[]?> files,Action unchanged)
    {
        string backup=Configuration.Within(runtime,"backups/markings/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(backup);var old=new Dictionary<string,byte[]?>();foreach(var pair in files){Configuration.Within(runtime,Path.GetRelativePath(runtime,pair.Key));old[pair.Key]=File.Exists(pair.Key)?File.ReadAllBytes(pair.Key):null;}
        int index=0;foreach(var pair in old){if(pair.Value!=null)File.WriteAllBytes(Path.Combine(backup,index.ToString()+".bak"),pair.Value);index++;}
        File.WriteAllText(Path.Combine(backup,"files.json"),System.Text.Json.JsonSerializer.Serialize(old.Keys));unchanged();var written=new List<string>();
        try{foreach(var pair in files){if(pair.Value==null){File.Delete(pair.Key);written.Add(pair.Key);continue;}Directory.CreateDirectory(Path.GetDirectoryName(pair.Key)!);string temp=pair.Key+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(temp,pair.Value);File.Move(temp,pair.Key,true);written.Add(pair.Key);}finally{if(File.Exists(temp))File.Delete(temp);}}}
        catch{foreach(string path in written.AsEnumerable().Reverse()){if(old[path] is {} bytes)File.WriteAllBytes(path,bytes);else File.Delete(path);}throw;}
    }
}
