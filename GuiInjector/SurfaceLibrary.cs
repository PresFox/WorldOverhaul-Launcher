using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SkiaSharp;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

// Backend for the surface catalogue editor. Discovery, validation and the
// create/edit/remove transactions live here; the dialog and the overview page
// only render what this service returns. Every mutation is staged outside the
// catalogue and published with a single directory move, so a failure never
// leaves a half-written surface behind.
internal sealed partial class SurfaceLibrary
{
    private const int MaxJsonBytes=2*1024*1024;
    private const int MaxTextureBytes=64*1024*1024;
    private const int MaxSnapshotFileBytes=64*1024*1024;

    private const int TextureHeight=2048;
    private const int MaxIdLength=128;
    private const int MaxNameLength=120;
    private const int MaxTokenLength=64;


    private const uint DdsMagic=0x20534444;
    private const uint FourCcDxt1=0x31545844;
    private const uint FourCcDxt5=0x35545844;
    private const uint FourCcDx10=0x30315844;
    private const uint DdsdCaps=0x00000001,DdsdHeight=0x00000002,DdsdWidth=0x00000004,DdsdPitch=0x00000008,
        DdsdPixelFormat=0x00001000,DdsdMipMapCount=0x00020000,DdsdLinearSize=0x00080000,DdsdDepth=0x00800000;
    private const uint AllowedFlags=DdsdCaps|DdsdHeight|DdsdWidth|DdsdPitch|DdsdPixelFormat|DdsdMipMapCount|DdsdLinearSize;
    private const uint RequiredFlags=DdsdCaps|DdsdHeight|DdsdWidth|DdsdPixelFormat|DdsdMipMapCount;
    private const uint DdsCapsTexture=0x00001000,DdsCapsComplex=0x00000008,DdsCapsMipMap=0x00400000;
    private const uint DdsCapsExpected=DdsCapsTexture|DdsCapsComplex|DdsCapsMipMap;
    private const string CostUnitText="resources per metre of road length, per metre of lane width - multiply by the lane $WIDTH";

    private static readonly Regex IdPattern=new(@"^[a-z0-9][a-z0-9_-]*$",RegexOptions.CultureInvariant|RegexOptions.Compiled);
    private static readonly Regex TokenPattern=new(@"^[A-Za-z0-9_]+$",RegexOptions.CultureInvariant|RegexOptions.Compiled);
    private static readonly UTF8Encoding Utf8NoBom=new(false);
    private static readonly JsonSerializerOptions Indented=new(JsonSerializerOptions.Default){WriteIndented=true};

    private readonly string runtimeRoot,gameRoot,catalogueRoot,configRoot,resourcesRoot,buildingsRoot;
    private IReadOnlyList<SurfaceResource>? resources;
    private byte[]? blankSpecular,blankBump;
    private IReadOnlyList<SurfacePhaseOption>? phaseOptions;

    internal SurfaceLibrary(string runtimeRoot)
    {
        if(string.IsNullOrWhiteSpace(runtimeRoot))throw new ArgumentException("A WorldOverhaul runtime folder is required.",nameof(runtimeRoot));
        this.runtimeRoot=Path.TrimEndingDirectorySeparator(Path.GetFullPath(runtimeRoot));
        if(!Directory.Exists(this.runtimeRoot))throw new DirectoryNotFoundException("The WorldOverhaul runtime folder does not exist: "+this.runtimeRoot);
        gameRoot=Directory.GetParent(this.runtimeRoot)?.FullName??throw new IOException("The WorldOverhaul runtime folder has no game installation above it.");
        catalogueRoot=Configuration.Within(this.runtimeRoot,"vfx/infrastructure/content/surfaces");
        if(!Directory.Exists(catalogueRoot))throw new IOException("The road surface catalogue is not installed.");
        configRoot=Path.Combine(this.runtimeRoot,"config");
        resourcesRoot=Path.Combine(gameRoot,"media_soviet/resources");
        buildingsRoot=Path.Combine(gameRoot,"media_soviet/buildings");
    }

    private string BlankSpecularPath=>Path.Combine(buildingsRoot,"blankspecular.dds");
    private string BlankBumpPath=>Path.Combine(buildingsRoot,"blankbump.dds");    // Installed surfaces, ordered by name. A surface is custom only when its
    // source is not Native (legacy entries fall back to native:false).
    internal IReadOnlyList<SurfaceEntry> Load()=>LoadCentral();

    // Materials that a phase cost may reference. The installed resource icons are
    // the authoritative list; workers is always offered because every phase spends it.
    internal IReadOnlyList<SurfaceResource> Resources=>resources??=BuildResources();

    private IReadOnlyList<SurfaceResource> BuildResources()
    {
        var found=new Dictionary<string,SurfaceResource>(StringComparer.OrdinalIgnoreCase);
        if(Directory.Exists(resourcesRoot))
            foreach(string file in Directory.EnumerateFiles(resourcesRoot,"*.png",SearchOption.TopDirectoryOnly).Order(StringComparer.OrdinalIgnoreCase))
            {
                string id=Path.GetFileNameWithoutExtension(file);
                if(id.Length==0)continue;
                found[id]=new SurfaceResource(id,Friendly(id),file);
            }
        if(!found.ContainsKey("workers"))
        {
            string icon=Path.Combine(resourcesRoot,"workers.png");
            found["workers"]=new SurfaceResource("workers",Friendly("workers"),File.Exists(icon)?icon:"");
        }
        return found.Values.OrderBy(resource=>resource.Id,StringComparer.OrdinalIgnoreCase).ToArray();
    }

    // Construction phases the editor may assign: the Core catalogue first, then
    // any token already used by an installed surface. The Core helper is optional;
    // when it is unavailable the catalogue still supplies its own tokens.
    internal IReadOnlyList<SurfacePhaseOption> PhaseOptions=>phaseOptions??=BuildPhaseOptions();

    private IReadOnlyList<SurfacePhaseOption> BuildPhaseOptions()
    {
        var options=new List<SurfacePhaseOption>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string token,string name)
        {
            token=(token??"").Trim();
            if(token.Length==0||!seen.Add(token))return;
            name=(name??"").Trim();
            options.Add(new SurfacePhaseOption(token,name.Length>0?name:token));
        }
        try
        {
            string skills=CoreCatalogueValidation.Read(configRoot,"core/vehicle_skills.ini");
            string phases=CoreCatalogueValidation.Read(configRoot,"core/construction_phases.ini");
            foreach(var item in CoreCatalogueValidation.Parse(skills,phases,configRoot))
                if(item.Kind=="PHASE")Add(item.Token,item.Name);
        }
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception or NotSupportedException)
        {
            // The Core validator is not installed beside the launcher. Surface
            // tokens already in the catalogue remain available to the editor.
        }
        try
        {
            foreach(var entry in Load())
            {
                using var document=ReadEntry(entry);
                foreach(var phase in ReadPhases(document.RootElement)){
                    Add(phase.Token,"");
                    int index=options.FindIndex(o=>o.Token.Equals(phase.Token,StringComparison.OrdinalIgnoreCase));
                    if(index>=0)options[index]=options[index] with {ShowChannel=phase.ShowChannel};
                }
            }
        }
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // A malformed catalogue entry must not hide the phases already collected.
        }
        return options;
    }

    internal string TextureRequirements=>string.Join(" ",new[]
    {
        "Textures are legacy DDS files: DXT5 (BC3) for the diffuse map and DXT1 or DXT5 for the optional specular and bump maps.",
        "Replacement maps use the existing surface dimensions, with a complete mip chain and no DX10 header. New surfaces use a power-of-two width from 128 to 1024 and height 2048.",
        "The specular and bump maps default to the installed blank maps; a custom map must have the same width as the diffuse map.",
        "If you have a PNG or JPG, ask the AI chat to convert it to a DDS with these requirements."
    });

    internal SurfaceDraft CopyDraft(SurfaceEntry entry)
    {
        // Edit reads fresh, independent settings and assets without publishing anything.
        var draft=Edit(entry);
        var ids=Load().Select(e=>e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string stem=entry.Id[..Math.Min(entry.Id.Length,48)]+"_copy",id=stem;
        for(int suffix=2;ids.Contains(id)||Path.Exists(Configuration.Within(catalogueRoot,id));suffix++)id=stem+"_"+suffix;
        draft.Id=id;draft.Name=entry.Name[..Math.Min(entry.Name.Length,113)]+" - Copy";
        draft.Source="Custom";draft.CopyFolder=entry.Folder;draft.Existing=null;
        // Distinct asset names prevent road-update matching from confusing a copy with its template.
        draft.MaterialName="";draft.DiffuseName="";draft.SpecularName="";draft.BumpName="";draft.PreviewName="preview.png";
        if(draft.OriginalEntry!=null){var metadata=ParseObject(draft.OriginalEntry);metadata["native"]=false;draft.OriginalEntry=Utf8NoBom.GetBytes(metadata.ToJsonString());}
        return draft;
    }

    internal SurfaceDraft NewDraft()=>new()
    {
        Id="",Name="",DiffusePath="",SpecularPath=BlankSpecularPath,BumpPath=BlankBumpPath,
        RenderChannel=2,Phases=[],Existing=null,OriginalCatalogue=ReadCentralBytes()
    };    // Builds a draft for a surface and snapshots the folder so Save can
    // detect edits made outside the launcher and preserve unrelated files.
    internal SurfaceDraft Edit(SurfaceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ResolveFolder(entry.Folder);
        return EditCentral(entry);
    }

    internal enum Field { General, Name, Diffuse, Specular, Bump, Blueprint, Construction }
    internal sealed record Issue(Field Field, string Message);

    internal string? Validate(SurfaceDraft draft) => Issues(draft).FirstOrDefault()?.Message;

    internal IEnumerable<Issue> Issues(SurfaceDraft draft)
    {
        if(draft==null){yield return new(Field.General,"No surface was provided.");yield break;}
        string id=(draft.Id??"").Trim();
        // A new draft gets its numeric identity from the catalogue at publication.
        if((draft.Existing!=null||id.Length>0)&&!IsValidId(id))yield return new(Field.General,"The identifier must use lowercase letters, digits, hyphens or underscores (at most 128 characters).");
        if(string.IsNullOrWhiteSpace(draft.Source)||draft.Source.Length>120||draft.Source.Any(char.IsControl))yield return new(Field.General,"Enter a source of at most 120 characters.");
        string? materialProblem=ValidateMaterial(draft);
        if(materialProblem!=null)yield return new(Field.General,materialProblem);
        if(!double.IsFinite(draft.BumpStrength)||draft.BumpStrength<0||draft.BumpStrength>2)yield return new(Field.Bump,"Bump strength must be between 0 and 2.");
        if(NameIssue(draft.Name) is {} nameIssue)yield return new(Field.Name,nameIssue);
        if(draft.RenderChannel<0||draft.RenderChannel>255)yield return new(Field.General,"The render channel must be between 0 and 255.");

        if(ValidateBlueprint(draft.BlueprintPath) is {} blueprintProblem)yield return new(Field.Blueprint,"Blueprint: "+blueprintProblem);
        string? diffuse=string.IsNullOrWhiteSpace(draft.DiffusePath)?"Choose a diffuse texture.":ValidateDraftTexture(draft,draft.DiffusePath,false);
        if(diffuse!=null)yield return new(Field.Diffuse,diffuse);
        string? specular=ValidateDraftTexture(draft,draft.SpecularPath,true);
        if(specular!=null)yield return new(Field.Specular,"Specular map: "+specular);
        string? bump=ValidateDraftTexture(draft,draft.BumpPath,true);
        if(bump!=null)yield return new(Field.Bump,"Bump map: "+bump);

        if(diffuse==null&&ReadTextureFile(draft.DiffusePath,out byte[] diffuseBytes,out _)==null&&TryTextureWidth(diffuseBytes,out uint diffuseWidth))
        {
            if(specular==null&&ReadTextureFile(draft.SpecularPath,out byte[] specularBytes,out _)==null&&!IsBlank(specularBytes)
                &&!RetainedTexturePair(draft,draft.SpecularPath,draft.OriginalAppearance?.SpecularPath)
                &&(!TryTextureWidth(specularBytes,out uint specularWidth)||specularWidth!=diffuseWidth))
                yield return new(Field.Specular,"The custom specular map must have the same width as the diffuse map.");
            if(bump==null&&ReadTextureFile(draft.BumpPath,out byte[] bumpBytes,out _)==null&&!IsBlank(bumpBytes)
                &&!RetainedTexturePair(draft,draft.BumpPath,draft.OriginalAppearance?.BumpPath)
                &&(!TryTextureWidth(bumpBytes,out uint bumpWidth)||bumpWidth!=diffuseWidth))
                yield return new(Field.Bump,"The custom bump map must have the same width as the diffuse map.");
        }

        if(RecipeIssue(draft) is {} recipeIssue)yield return new(Field.Construction,recipeIssue);
    }

    private static string? NameIssue(string? displayName)
    {
        string name=(displayName??"").Trim();
        if(name.Length==0)return "Enter a name.";
        if(name.Length>MaxNameLength)return "The name must be at most 120 characters.";
        return name.Any(char.IsControl)?"The name cannot contain line breaks or control characters.":null;
    }

    private string? RecipeIssue(SurfaceDraft draft)
    {
        if(draft.Phases==null)return "The construction recipe is missing.";
        if(draft.Phases.Count==0)return null;
        var knownPhases=new HashSet<string>(PhaseOptions.Select(option=>option.Token),StringComparer.OrdinalIgnoreCase);
        var knownResources=new HashSet<string>(Resources.Select(resource=>resource.Id),StringComparer.OrdinalIgnoreCase);
        for(int index=0;index<draft.Phases.Count;index++)
        {
            var phase=draft.Phases[index];
            string label="phase "+(index+1);
            if(phase==null)return "Construction "+label+" is empty.";
            string token=(phase.Token??"").Trim();
            if(token.Length==0)return "Choose a construction phase for "+label+".";
            if(!IsValidToken(token))return "The construction phase token in "+label+" is invalid.";
            if(knownPhases.Count>0&&!knownPhases.Contains(token))return "Unknown construction phase in "+label+": "+token;
            if(phase.ShowChannel<0||phase.ShowChannel>255)return "The visible-from channel in "+label+" must be between 0 and 255.";
            if(phase.Cost==null||phase.Cost.Count==0)return "Add at least one material to "+label+".";
            foreach(var cost in phase.Cost)
            {
                string resource=(cost.Key??"").Trim();
                if(resource.Length==0)return "A material in "+label+" has no name.";
                if(knownResources.Count>0&&!knownResources.Contains(resource))return "Unknown material in "+label+": "+resource;
                if(!double.IsFinite(cost.Value)||cost.Value<=0)return "The amount for "+resource+" in "+label+" must be a positive number.";
            }
        }
        return draft.Phases.Any(phase=>phase.Cost.Keys.Contains("workers",StringComparer.OrdinalIgnoreCase))?null:"Add a positive workers amount before saving.";
    }
    private bool RetainedTexturePair(SurfaceDraft draft,string optionalPath,string? originalOptionalPath)
        =>draft.OriginalAppearance is {} original
            &&string.Equals(optionalPath,originalOptionalPath,StringComparison.OrdinalIgnoreCase)
            &&IsRetainedTexture(draft,optionalPath)
            &&ReadTextureFile(draft.DiffusePath,out var bytes,out _)==null
            &&DescribeDds(bytes,out uint width,out uint height,out _)==null
            &&width==draft.OriginalTextureWidth&&height==draft.OriginalTextureHeight;

    private bool IsRetainedTexture(SurfaceDraft draft,string path)
    {
        string? folder=draft.Existing?.Folder??draft.CopyFolder;
        if(folder==null||string.IsNullOrWhiteSpace(path))return false;
        string relative=Path.GetRelativePath(folder,Path.GetFullPath(path));
        if(!draft.OriginalFiles.TryGetValue(relative,out var original))return false;
        return File.Exists(path)&&File.ReadAllBytes(path).AsSpan().SequenceEqual(original);
    }
    internal string? ValidateDraftTexture(SurfaceDraft draft,string path,bool allowBlank)
    {
        if(IsRetainedTexture(draft,path))return ValidateTexture(path,allowBlank,true);
        if(draft.OriginalTextureWidth==0)return ValidateTexture(path,allowBlank,false);
        string? problem=ValidateTexture(path,allowBlank,true);
        if(problem!=null)return problem;
        if(ReadTextureFile(path,out byte[] bytes,out _)!=null)return "The texture is unreadable.";
        if(allowBlank&&IsBlank(bytes))return null;
        DescribeDds(bytes,out uint width,out uint height,out _);
        return width==draft.OriginalTextureWidth&&height==draft.OriginalTextureHeight?null:
            $"Replacement maps must match this surface's {draft.OriginalTextureWidth} x {draft.OriginalTextureHeight} pixel dimensions.";
    }
    internal string? ValidateBlueprint(string path)=>string.IsNullOrWhiteSpace(path)?null:ValidateTexture(path,true,true);
    internal string TextureRequirementsFor(SurfaceDraft draft)=>draft.OriginalTextureWidth>0?
        $"DDS: {draft.OriginalTextureWidth} x {draft.OriginalTextureHeight} px. Diffuse: DXT5 with complete mipmaps. Optional maps may use native blanks.":TextureRequirements;

    // Registered airport/foundation maps have other dimensions; retain their
    // authored sizes. Replacement validation uses that entry's dimensions.
    // Strict legacy DDS check. allowBlank additionally accepts the installed
    // blank map, and permits DXT1; the diffuse map must stay DXT5.
    internal string? ValidateTexture(string path,bool allowBlank=false)
        =>ValidateTexture(path,allowBlank,false);
    private string? ValidateTexture(string path,bool allowBlank,bool retained)
    {
        string? problem=ReadTextureFile(path,out byte[] bytes,out _);
        if(problem!=null)return problem;
        if(allowBlank&&IsBlank(bytes))return null;
        problem=DescribeDds(bytes,out uint width,out uint height,out uint fourCc);
        if(problem!=null)return problem;
        if(!allowBlank&&fourCc!=FourCcDxt5)return "The diffuse map must use DXT5 (BC3) compression.";
        if(allowBlank&&fourCc!=FourCcDxt1&&fourCc!=FourCcDxt5)return "The optional map must use DXT1 or DXT5 compression.";
        if(retained){if(width>4096||height>4096)return "The texture must be at most 4096 pixels per side.";return null;}
        if(height!=TextureHeight)return "The texture height must be exactly 2048 pixels.";
        if(width!=128&&width!=256&&width!=512&&width!=1024)return "The texture width must be 128, 256, 512 or 1024 pixels.";
        return null;
    }

    // PNG preview for the diffuse map, decoded through the shared DdsImage reader.
    internal byte[] Preview(string diffusePath)
    {
        string? problem=ReadTextureFile(diffusePath,out byte[] bytes,out _);
        if(problem!=null)throw new InvalidDataException(problem);
        RgbaImage image;
        try { image=DdsImage.Decode(bytes,Path.GetFileName(diffusePath)); }
        catch(Exception error) when(error is InvalidDataException or ArgumentException) { throw new InvalidDataException("The preview could not be decoded: "+error.Message,error); }
        return EncodePng(image);
    }

    // Validates independently, then writes a complete surface folder through a
    // staging directory. Creating never overwrites an existing identifier; editing
    // requires the surface to remain unchanged since Edit.
    internal IReadOnlyList<string> FindAffectedRoads(SurfaceDraft draft)=>FindSurfaceRoads(MaterialName(draft),draft.Id);

    internal SurfaceEntry Save(SurfaceDraft draft,bool updateExistingRoads,byte[] nativePreviewPng)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if(nativePreviewPng==null||nativePreviewPng.Length==0||nativePreviewPng.Length>MaxSnapshotFileBytes)
            throw new InvalidDataException("A native viewer PNG of up to 64 MiB is required to save the surface.");
        // Skia can decode all rows before the capture has finished writing the IEND chunk.
        ReadOnlySpan<byte> pngEnd=[0,0,0,0,0x49,0x45,0x4e,0x44,0xae,0x42,0x60,0x82];
        if(!nativePreviewPng.AsSpan().EndsWith(pngEnd))
            throw new InvalidDataException("The native viewer returned an incomplete preview image. Capture it again before saving.");
        using(var stream=new SKMemoryStream(nativePreviewPng))
        using(var codec=SKCodec.Create(stream)){
            if(codec==null||codec.EncodedFormat!=SKEncodedImageFormat.Png||
               codec.Info.Width is <1 or >4096||codec.Info.Height is <1 or >4096)
                throw new InvalidDataException("The native viewer preview must be a PNG no larger than 4096 pixels per side.");
            using var image=new SKBitmap(codec.Info.Width,codec.Info.Height,SKColorType.Rgba8888,SKAlphaType.Premul);
            if(codec.GetPixels(image.Info,image.GetPixels())!=SKCodecResult.Success)
                throw new InvalidDataException("The native viewer returned an incomplete preview image. Capture it again before saving.");
        }
        return SaveCentral(draft,updateExistingRoads,nativePreviewPng);
    }

    internal void Remove(SurfaceEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ResolveFolder(entry.Folder);
        RemoveCentral(entry);
    }

    // The staged copy must itself be a valid texture and must still match the chosen source,
    // so a source edited between validation and publication is refused before any move.
    private void RequireStaged(string staged,string source,bool allowBlank,string label,bool retained=false)
    {
        string? problem=ValidateTexture(staged,allowBlank,retained);
        if(problem!=null)throw new IOException("The staged "+label+" is invalid: "+problem);
        if(ReadTextureFile(source,out byte[] sourceBytes,out _)!=null)throw new IOException("The "+label+" source changed before publication. Reopen the surface and try again.");
        if(!File.ReadAllBytes(staged).AsSpan().SequenceEqual(sourceBytes))throw new IOException("The staged "+label+" does not match the chosen file. Reopen the surface and try again.");
    }

    // Enumerates a surface folder without traversing links, so a junction cannot smuggle
    // outside data into a snapshot or a staged publication.
    private static IEnumerable<string> EnumerateTree(string root)
    {
        RejectLink(root);
        var pending=new Stack<string>();
        pending.Push(root);
        while(pending.Count>0)
        {
            string current=pending.Pop();
            foreach(string entry in Directory.EnumerateFileSystemEntries(current))
            {
                var attributes=File.GetAttributes(entry);
                if((attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked files and folders are not supported inside a surface.");
                if((attributes&FileAttributes.Directory)!=0)pending.Push(entry);
                else yield return entry;
            }
        }
    }

    private static void CopyUnrelated(string from,string to,HashSet<string> managed)
    {
        foreach(string file in EnumerateTree(from))
        {
            string relative=Path.GetRelativePath(from,file);
            if(managed.Contains(relative.Replace('\\','/')))continue;
            string target=Configuration.Within(to,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file,target,true);
        }
    }

    internal static Dictionary<string,byte[]> Snapshot(string folder)
    {
        var result=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in EnumerateTree(folder))
        {
            var info=new FileInfo(file);
            if(info.Length>MaxSnapshotFileBytes)throw new IOException("A file in this surface folder is larger than 64 MiB: "+Path.GetFileName(file));
            result[Path.GetRelativePath(folder,file)]=File.ReadAllBytes(file);
        }
        return result;
    }

    private static void RequireUnchanged(SurfaceDraft draft,string folder)
    {
        if(draft.OriginalFiles.Count==0)throw new IOException("Reopen this surface before saving.");
        var actual=Snapshot(folder);
        if(actual.Count!=draft.OriginalFiles.Count)throw new IOException("This surface changed outside the editor. Reopen it before saving.");
        foreach(var pair in draft.OriginalFiles)
            if(!actual.TryGetValue(pair.Key,out byte[]? bytes)||!bytes.AsSpan().SequenceEqual(pair.Value))
                throw new IOException("This surface changed outside the editor. Reopen it before saving.");
    }

    private static string BuildSurfaceJson(SurfaceDraft draft,byte[]? original)
    {
        JsonObject root=original==null?new JsonObject():ParseObject(original);
        var phases=new JsonArray();
        for(int index=0;index<draft.Phases.Count;index++)
        {
            var phase=draft.Phases[index];
            JsonObject node=phase.OriginalMetadata==null?new JsonObject():CloneObject(phase.OriginalMetadata);
            node["phase"]=JsonValue.Create(phase.Token.Trim());
            node["show_channel"]=JsonValue.Create(phase.ShowChannel);
            var cost=new JsonObject();
            foreach(var pair in phase.Cost.OrderBy(pair=>pair.Key,StringComparer.OrdinalIgnoreCase))
                cost[pair.Key]=JsonValue.Create(pair.Value);
            node["cost"]=cost;
            phases.Add(node);
        }
        var aggregate=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        foreach(var phase in draft.Phases)
            foreach(var pair in phase.Cost)
                aggregate[pair.Key]=aggregate.GetValueOrDefault(pair.Key)+pair.Value;
        var totals=new JsonObject();
        foreach(var pair in aggregate.OrderBy(pair=>pair.Key,StringComparer.OrdinalIgnoreCase))
            totals[pair.Key]=JsonValue.Create(pair.Value);
        root["source"]=JsonValue.Create(draft.Source.Trim());
        root["name"]=JsonValue.Create(draft.Name.Trim());
        if(draft.Description.Length>0||root["description"]!=null)root["description"]=draft.Description;
        if(draft.Set.Length>0||root["set"]!=null)root["set"]=draft.Set;
        if(draft.Tags.Length>0||root["tags"]!=null)root["tags"]=JsonSerializer.SerializeToNode(draft.Tags);
        if(original==null)root["internal_name"]=CatalogueIdentity.NameSegment(draft.Name);
        root["render_channel"]=JsonValue.Create(draft.RenderChannel);
        root["construction_phases"]=phases;
        if(root.ContainsKey("construction_cost"))root["construction_cost"]=totals;
        if(original==null)root["cost_unit"]=JsonValue.Create(CostUnitText);
        if(original==null)root["native"]=JsonValue.Create(false);
        return root.ToJsonString(Indented)+"\n";
    }

    private static JsonObject ParseObject(byte[] json)
    {
        try
        {
            if(JsonNode.Parse(json) is JsonObject obj)return obj;
        }
        catch(JsonException) { }
        return new JsonObject();
    }

    private static JsonObject CloneObject(JsonObject source)
        =>JsonNode.Parse(source.ToJsonString()) as JsonObject??new JsonObject();

    private static string DefaultMaterialText(string id)=>
        "\n$SUBMATERIAL road1\n\n$TEXTURE_MTL 0 "+id+".dds\n$TEXTURE_MTL 1 "+id+"_spec.dds\n$TEXTURE_MTL 2 "+id+"_bump.dds\n\n"
        +"$DIFFUSECOLOR 1 1 1 1\n$SPECULARCOLOR 0.4 0.4 0.4 1\n$AMBIENTCOLOR 1 1 1 1\n$SPECULARPOWER 18\n\n\n$END\n";

    private static string OperationId()=>DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N");

    private void Cleanup(string stagingRoot,string operation)
    {
        try
        {
            string staging=Configuration.Within(stagingRoot,operation);
            if(Directory.Exists(staging)&&Path.GetFullPath(staging)==staging)Directory.Delete(staging,true);
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }

    private string ResolveFolder(string folder)
    {
        if(string.IsNullOrWhiteSpace(folder))throw new InvalidDataException("The surface folder is missing.");
        return Configuration.Within(catalogueRoot,Path.GetRelativePath(catalogueRoot,folder));
    }

    private static void RejectLink(string path)
    {
        if(Directory.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked surface folders are not supported.");
        if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked files are not supported.");
    }

    private static string? String(JsonElement root,string key)
        =>root.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;

    private static int Int(JsonElement root,string key,int fallback)
        =>root.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out int number)?number:fallback;

    private static List<SurfacePhaseDraft> ReadPhases(JsonElement root)
    {
        var phases=new List<SurfacePhaseDraft>();
        if(!root.TryGetProperty("construction_phases",out var array)||array.ValueKind!=JsonValueKind.Array)return phases;
        foreach(var item in array.EnumerateArray())
        {
            var phase=new SurfacePhaseDraft{OriginalMetadata=item.ValueKind==JsonValueKind.Object?JsonNode.Parse(item.GetRawText())!.AsObject():null};
            if(item.ValueKind==JsonValueKind.Object)
            {
                if(item.TryGetProperty("phase",out var token)&&token.ValueKind==JsonValueKind.String)phase.Token=token.GetString()??"";
                if(item.TryGetProperty("show_channel",out var show)&&show.ValueKind==JsonValueKind.Number&&show.TryGetInt32(out int channel))phase.ShowChannel=channel;
                if(item.TryGetProperty("cost",out var cost)&&cost.ValueKind==JsonValueKind.Object)
                    foreach(var pair in cost.EnumerateObject())
                        if(pair.Value.ValueKind==JsonValueKind.Number&&pair.Value.TryGetDouble(out double amount)&&double.IsFinite(amount))
                            phase.Cost[pair.Name]=amount;
            }
            phases.Add(phase);
        }
        return phases;
    }
    // Reads a texture with the size and link guards shared by validation and preview.
    private static string? ReadTextureFile(string path,out byte[] bytes,out long length)
    {
        bytes=Array.Empty<byte>();
        length=0;
        if(string.IsNullOrWhiteSpace(path))return "Choose a DDS file.";
        string full;
        try { full=Path.GetFullPath(path); }
        catch(Exception error) when(error is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return "The texture path is not valid."; }
        if(!File.Exists(full))return "The texture file does not exist.";
        var info=new FileInfo(full);
        if(info.LinkTarget!=null||(info.Attributes&FileAttributes.ReparsePoint)!=0)return "Linked texture files are not supported.";
        if(info.Length==0)return "The texture file is empty.";
        if(info.Length>MaxTextureBytes)return "The texture is larger than 64 MiB.";
        try { bytes=File.ReadAllBytes(full); }
        catch(IOException error) { return "The texture could not be read: "+error.Message; }
        catch(UnauthorizedAccessException) { return "The texture could not be read because access was denied."; }
        length=bytes.Length;
        return null;
    }

    // A blank optional map is recognised only when its bytes are exactly the installed
    // blank map, copied anywhere. The standard path is never trusted on its own and a
    // same-sized look-alike is not blank.
    private bool IsBlank(byte[] bytes)
        =>MatchesKnownBlank(bytes,ref blankSpecular,BlankSpecularPath)||MatchesKnownBlank(bytes,ref blankBump,BlankBumpPath);

    private static bool MatchesKnownBlank(byte[] bytes,ref byte[]? cache,string path)
    {
        byte[]? known=KnownBlank(ref cache,path);
        return known!=null&&known.AsSpan().SequenceEqual(bytes);
    }

    private static byte[]? KnownBlank(ref byte[]? cache,string path)
    {
        if(cache!=null)return cache;
        try
        {
            if(!File.Exists(path))return null;
            var info=new FileInfo(path);
            if(info.Length==0||info.Length>MaxTextureBytes)return null;
            if(info.LinkTarget!=null||(info.Attributes&FileAttributes.ReparsePoint)!=0)return null;
            return cache=File.ReadAllBytes(path);
        }
        catch(IOException) { return null; }
        catch(UnauthorizedAccessException) { return null; }
    }

    private static bool TryTextureWidth(byte[] bytes,out uint width)
        =>DescribeDds(bytes,out width,out _,out _)==null;

    // Strict legacy DDS validation: a plain 2D, mipmapped, fourCC DXT1/DXT5 surface with a
    // complete mip chain and no DX10 header. The shared decoder only looks at mip 0, so the
    // header, mip count and total payload are re-derived here for save-time validation.
    private static string? DescribeDds(byte[] bytes,out uint width,out uint height,out uint fourCc)
    {
        width=0;height=0;fourCc=0;
        if(bytes.Length<128)return "The file is shorter than the 128 byte DDS header.";
        var span=bytes.AsSpan();
        if(BinaryPrimitives.ReadUInt32LittleEndian(span)!=DdsMagic)return "The file does not start with the DDS magic.";
        if(BinaryPrimitives.ReadUInt32LittleEndian(span[4..])!=124)return "The DDS header size is not 124.";
        uint flags=BinaryPrimitives.ReadUInt32LittleEndian(span[8..]);
        height=BinaryPrimitives.ReadUInt32LittleEndian(span[12..]);
        width=BinaryPrimitives.ReadUInt32LittleEndian(span[16..]);
        uint pitchOrLinear=BinaryPrimitives.ReadUInt32LittleEndian(span[20..]);
        uint depth=BinaryPrimitives.ReadUInt32LittleEndian(span[24..]);
        uint mipCount=BinaryPrimitives.ReadUInt32LittleEndian(span[28..]);
        uint caps=BinaryPrimitives.ReadUInt32LittleEndian(span[108..]);
        uint caps2=BinaryPrimitives.ReadUInt32LittleEndian(span[112..]);
        if(width==0||height==0)return "The DDS header declares an empty surface.";
        if((flags&RequiredFlags)!=RequiredFlags||(flags&~AllowedFlags)!=0)return "The DDS header flags are not a plain mipmapped 2D texture.";
        if(caps!=DdsCapsExpected)return "The DDS caps are not a plain mipmapped 2D texture.";
        // Some native 2D writers fill the unused depth field with 1. A
        // single slice is still 2D; DDSD_DEPTH/volume flags remain rejected.
        if(caps2!=0||depth>1)return "Cubemap, volume and array DDS files are not supported.";
        if(BinaryPrimitives.ReadUInt32LittleEndian(span[76..])!=32)return "The DDS pixel format is not 32 bytes.";
        if(BinaryPrimitives.ReadUInt32LittleEndian(span[80..])!=4)return "The DDS pixel format is not a compressed fourCC format.";
        fourCc=BinaryPrimitives.ReadUInt32LittleEndian(span[84..]);
        uint bitCount=BinaryPrimitives.ReadUInt32LittleEndian(span[88..]);
        uint masks=BinaryPrimitives.ReadUInt32LittleEndian(span[92..])|BinaryPrimitives.ReadUInt32LittleEndian(span[96..])
            |BinaryPrimitives.ReadUInt32LittleEndian(span[100..])|BinaryPrimitives.ReadUInt32LittleEndian(span[104..]);
        if(fourCc==FourCcDx10)return "The DX10 extended DDS header is not supported.";
        if(fourCc!=FourCcDxt1&&fourCc!=FourCcDxt5)return "Only DXT1 and DXT5 (BC1/BC3) textures are supported.";
        if(bitCount!=0||masks!=0)return "The DDS pixel format mixes a fourCC with an RGB layout.";
        int blockBytes=fourCc==FourCcDxt1?8:16;
        long mipZero=Math.Max(1,(width+3)/4)*Math.Max(1,(height+3)/4)*blockBytes;
        if((flags&(DdsdPitch|DdsdLinearSize))!=0&&pitchOrLinear!=mipZero)return "The DDS pitch or linear size does not match the first mip level.";
        int expectedMips=FullMipCount(width,height);
        if(mipCount!=expectedMips)return "The DDS has "+mipCount.ToString(CultureInfo.InvariantCulture)+" mip levels but a full "+expectedMips.ToString(CultureInfo.InvariantCulture)+" level chain is required.";
        long expected=128+MipChainBytes(width,height,blockBytes);
        return bytes.LongLength==expected?null:"The DDS payload is "+bytes.LongLength.ToString(CultureInfo.InvariantCulture)+" bytes but a full mip chain needs "+expected.ToString(CultureInfo.InvariantCulture)+".";
    }

    private static long MipChainBytes(uint width,uint height,int blockBytes)
    {
        long total=0;uint w=width,h=height;
        while(true)
        {
            total+=Math.Max(1,(w+3)/4)*Math.Max(1,(h+3)/4)*blockBytes;
            if(w==1&&h==1)break;
            w=Math.Max(1,w/2);h=Math.Max(1,h/2);
        }
        return total;
    }

    private static int FullMipCount(uint width,uint height)
    {
        uint max=Math.Max(width,height);int count=0;
        while(max>1){max>>=1;count++;}
        return count+1;
    }



    private static bool IsValidId(string id)=>id.Length>0&&id.Length<=MaxIdLength&&IdPattern.IsMatch(id);
    private static bool IsValidToken(string token)=>token.Length>0&&token.Length<=MaxTokenLength&&TokenPattern.IsMatch(token);

    private static string Friendly(string id)
    {
        string text=Regex.Replace((id??"").Trim().Replace('_',' ').Replace('-',' '),@"\s+"," ").Trim();
        return text.Length==0?"":char.ToUpperInvariant(text[0])+text[1..];
    }

    // Encodes the decoded diffuse map as a PNG for the catalogue preview and the dialog.
    private static byte[] EncodePng(RgbaImage image)
    {
        if(image.Width<=0||image.Height<=0)throw new InvalidDataException("The decoded texture is empty.");
        var info=new SKImageInfo(image.Width,image.Height,SKColorType.Rgba8888,SKAlphaType.Unpremul);
        using var bitmap=new SKBitmap(info);
        var handle=GCHandle.Alloc(image.Rgba,GCHandleType.Pinned);
        try
        {
            bitmap.InstallPixels(info,handle.AddrOfPinnedObject(),info.RowBytes);
            using var picture=SKImage.FromBitmap(bitmap);
            using var encoded=picture.Encode(SKEncodedImageFormat.Png,100);
            return encoded.ToArray();
        }
        finally { handle.Free(); }
    }
}
