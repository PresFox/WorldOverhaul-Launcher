namespace WorldOverhaul.Injector;

internal sealed partial class SurfaceLibrary
{
    internal string GameRoot=>gameRoot;
    internal NativeAssetScene NativePreview(SurfaceDraft draft)
    {
        if(draft.Id.Length==0)draft=draft.WithId("surface_preview");
        string text = NativeAssetPreviewFiles.BindTexturePaths(MaterialText(draft),
            [draft.DiffusePath, draft.SpecularPath, draft.BumpPath]);
        string owner = draft.Existing?.Folder ?? draft.CopyFolder ?? Path.GetDirectoryName(draft.DiffusePath)!;
        string original = CatalogueNormalMap.SourceFor(draft);
        var adjustment = draft.BumpStrength == 1 && original == draft.BumpPath
            ? null : new CatalogueNormalAdjustment(original, draft.BumpStrength);
        return new([], RoadSurface: new(Path.Combine(owner, MaterialName(draft)), text, adjustment));
    }
}
