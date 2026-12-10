using System.Text.Json;

namespace WorldOverhaul.Injector;

// Completeness can be checked while typing. The save transaction still validates the
// NMF, DDS, material, PNG bytes, and source snapshots before publishing anything.
internal static class RoadContentRequirements
{
    internal static string? Name(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().Length>120 || value.Any(char.IsControl)
            ? "Enter a name of up to 120 characters." : null;

    static string? Asset(string path,string extension,string message,bool required=true)
    {
        if(string.IsNullOrEmpty(path)&&!required)return null;
        return File.Exists(path)&&string.Equals(Path.GetExtension(path),extension,StringComparison.OrdinalIgnoreCase)?null:message;
    }

    internal static string? Model(RoadContentDraft appearance) =>
        Asset(appearance.ModelPath,".nmf","Choose a model.");

    internal static string? Material(RoadContentDraft appearance)
    {
        if(appearance.SeasonalMaterials.Count==0)
            return Asset(appearance.MaterialPath,".mtl","Choose an MTL material.");
        foreach(var season in new[]{"grow","harvest","winter"}){
            var path=appearance.SelectedSeason==season?appearance.MaterialPath:appearance.SeasonalMaterials.GetValueOrDefault(season)?.Path;
            if(Asset(path??"",".mtl",$"Choose the {season} material.") is {} issue)return issue;
        }
        return null;
    }

    internal static bool RequiresImages(RoadContentKind kind) =>
        RoadContentLibrary.IsPole(kind)||kind is RoadContentKind.Barriers or RoadContentKind.Props;
    internal static string? Preview(RoadContentDraft appearance) =>
        Asset(appearance.PreviewPath,".png","Generate or choose a preview image.",RequiresImages(appearance.Kind));
    internal static string? Top(RoadContentDraft appearance) =>
        Asset(appearance.PreviewTopPath,".png","Choose a calibrated top preview image.",RequiresImages(appearance.Kind));
    internal static string? Recipe(RoadContentDraft appearance)
    {
        try{CatalogueRecipeEditor.Validate(appearance.Data);return null;}
        catch(Exception ex)when(ex is IOException or InvalidOperationException or FormatException){return ex.Message;}
    }
    internal static string? WireHeight(RoadContentDraft appearance)
    {
        if(!RoadContentLibrary.IsPole(appearance.Kind))return null;
        var height=appearance.Data["wire_height"]?.Deserialize<double>();
        return height is >=.01 and <=1000?null:"Enter an overhead wire height from 0.01 to 1,000 metres.";
    }
    internal static string? Appearance(RoadContentDraft appearance) =>
        Model(appearance)??Material(appearance)??(appearance.Kind==RoadContentKind.Lights?null:Preview(appearance)??Top(appearance))??WireHeight(appearance)??Recipe(appearance);

    internal static string? Era(RoadContentDraft draft,string era)
    {
        var appearance=draft.Eras[era];
        if(era=="mid")return Appearance(appearance);
        if(appearance.UseMid)return Appearance(draft.Eras["mid"]) is {} missing?$"Complete Mid first. {missing}":null;
        return Appearance(appearance) is {} issue?issue+" You can also use the Mid appearance.":null;
    }
}
