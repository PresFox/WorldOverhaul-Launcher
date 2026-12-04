using System.Globalization;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class RoadCreation
{
    private static HashSet<string?> InstalledIdentities(string root)=>InfrastructureDefinitions.Families
        .SelectMany(f=>InfrastructureDefinitions.Read(root,f.Id))
        .Select(d=>RoadText.Get(d.Original,"INTERNAL_NAME")).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static (string Id,string Path) FirstSaveIdentity(string root,string name)
    {
        var slug=new StringBuilder();bool separator=false;
        // Keep identifiers portable even when the display name contains accents,
        // punctuation, path separators or characters Windows reserves in names.
        foreach(char c in name.Normalize(NormalizationForm.FormD).ToLowerInvariant()) {
            if(CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.NonSpacingMark)continue;
            if(c is >= 'a' and <= 'z' or >= '0' and <= '9') {
                if(separator&&slug.Length>0)slug.Append('_');
                slug.Append(c);separator=false;
            } else separator=true;
        }
        string stem=slug.Length==0?"road":slug.ToString();
        if(stem.Length>80)stem=stem[..80].TrimEnd('_');
        if(stem is "con" or "prn" or "aux" or "nul" ||
            stem.Length==4&&(stem.StartsWith("com",StringComparison.Ordinal)||stem.StartsWith("lpt",StringComparison.Ordinal))&&stem[3] is >= '1' and <= '9')
            stem="road_"+stem;
        var identities=InstalledIdentities(root);
        string parent=Configuration.Within(root,"roads/custom");
        for(int suffix=0;suffix<10000;suffix++) {
            string id=stem+(suffix==0?"":"_"+(suffix+1).ToString(CultureInfo.InvariantCulture));
            string folder=Configuration.Within(parent,id);
            if(!identities.Contains(id)&&!Path.Exists(folder))
                return (id,Configuration.Within(folder,"definition.ini"));
        }
        throw new IOException("No unused road identity is available for this name.");
    }

    internal static void CheckFirstSaveIdentity(string root,string id)
    {
        if(InstalledIdentities(root).Contains(id))
            throw new IOException("Another definition now uses this road identity. Save again to choose an available name.");
    }

    internal static DefinitionDraft Empty(string gameRoot)
    {
        string runtime=Configuration.Within(gameRoot,"WorldOverhaul");
        string root=Configuration.Within(runtime,"config/infrastructure");
        string parent=Configuration.Within(root,"roads/custom");
        // This temporary identity supports previews only. The first Save derives
        // the published identity and folder from the player's entered road name.
        var identities=InstalledIdentities(root);
        string id=Enumerable.Range(1,10000).Select(i=>"new_road_"+i.ToString("000"))
            .FirstOrDefault(value=>!identities.Contains(value)&&!Path.Exists(Configuration.Within(parent,value)))
            ??throw new IOException("No unused road identity is available.");
        var foundations=CatalogueFiles.Read(runtime,"surfaces").SelectMany(file=>file.Entries.EnumerateArray())
            .Where(entry=>entry.TryGetProperty("internal_name",out var name)&&name.GetString()=="road_foundation").ToArray();
        if(foundations.Length!=1)throw new IOException("The road foundation surface is missing or ambiguous.");
        string foundation=CatalogueIdentity.Reference(foundations[0]);
        string text=$"$INTERNAL_NAME {id}\n$CATEGORY_HIGHWAY\n$SUBCATEGORY_REGULAR\n$ICON bottomtab_roads.png\n$MAX_SLOPE_COMPONENT {DefinitionFieldContract.RoadSlopeDefault}\n$FOUNDATION_SURFACE {foundation}\n$ROAD_LAYOUT_START\n$ROAD_LAYOUT_END\n";
        string path=Configuration.Within(parent,Path.Combine(id,"definition.ini"));
        var source=(InfrastructureDefinitions.Parse(path,text,"roads")??throw new IOException("Cannot create a road draft.")) with {Name="New road"};
        var draft=new DefinitionDraft(root,"roads",source){NewDefinition=true};
        draft.Layout=new RoadLayoutDraft(draft,new RoadCatalogue(runtime));
        return draft;
    }
}
