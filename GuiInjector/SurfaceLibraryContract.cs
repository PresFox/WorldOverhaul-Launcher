namespace WorldOverhaul.Injector;

internal sealed record SurfaceEntry(string Folder,string Id,string Name,string PreviewPath,bool IsCustom) { internal string Source {get;init;}="Native"; }
internal sealed record SurfaceResource(string Id,string Name,string IconPath);
internal sealed record SurfacePhaseOption(string Token,string Name,int ShowChannel=2);
internal sealed class SurfacePhaseDraft
{
    internal string Token="";
    internal System.Text.Json.Nodes.JsonObject? OriginalMetadata;
    internal int ShowChannel=2;
    internal Dictionary<string,double> Cost=new(StringComparer.OrdinalIgnoreCase);
}
internal sealed class SurfaceDraft
{
    // Saving and previewing may need a filename before a new identity is
    // published. Textures, colours and recipe collections are only read here.
    internal SurfaceDraft WithId(string id)
    {
        var copy=(SurfaceDraft)MemberwiseClone();
        copy.Id=id;
        return copy;
    }
    internal string Id="",Name="",Source="Custom",DiffusePath="",SpecularPath="",BumpPath="";
    internal string Description="",Set="";
    internal string[] Tags=[];
    internal double BumpStrength=1;
    internal string OriginalNormalSource="";
    internal string BlueprintPath="",BlueprintName="";
    internal uint OriginalTextureWidth,OriginalTextureHeight;
    internal string MaterialName="",DiffuseName="",SpecularName="",BumpName="",PreviewName="preview.png";
    internal byte[]? OriginalCatalogue,OriginalEntry;
    internal byte[]? MaterialTemplate;
    internal SurfaceDraft? OriginalAppearance;
    internal int RenderChannel=2;
    internal double[] DiffuseColor=[1,1,1,1],SpecularColor=[1,1,1,1],AmbientColor=[1,1,1,1];
    internal double DiffuseStrength=1,SpecularStrength=.4,AmbientStrength=1,SpecularPower=18;
    internal List<SurfacePhaseDraft> Phases=[];
    internal SurfaceEntry? Existing;
    internal string? CopyFolder;
    // Service owns this conflict/preservation snapshot, UI must not alter it.
    internal Dictionary<string,byte[]> OriginalFiles=new(StringComparer.OrdinalIgnoreCase);
}
// Backend contract implemented in SurfaceLibrary.cs:
// SurfaceLibrary(string runtimeRoot)
// IReadOnlyList<SurfaceEntry> Load()
// IReadOnlyList<SurfaceResource> Resources {get;}
// IReadOnlyList<SurfacePhaseOption> PhaseOptions {get;}
// string TextureRequirements {get;}
// SurfaceDraft NewDraft(); SurfaceDraft Edit(SurfaceEntry entry); SurfaceDraft CopyDraft(SurfaceEntry entry)
// string? Validate(SurfaceDraft draft)  // null means all fields valid, includes texture validation
// string? ValidateTexture(string path,bool allowBlank=false)
// byte[] Preview(string diffusePath) // PNG, uses existing DdsImage decoder
// SurfaceEntry Save(SurfaceDraft draft,bool updateExistingRoads,byte[] nativePreviewPng)
// Validates the draft and native PNG before publishing the entry and any updated road assets together.
// void Remove(SurfaceEntry entry) // custom only, safe rollback/archive, rejects conflicts/native

// IReadOnlyList<string> FindAffectedRoads(SurfaceDraft draft): referencing roads/footpaths/road_bridges INI paths.
