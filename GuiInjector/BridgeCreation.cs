using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class BridgeCreation
{
    internal static bool ValidName(string? name)=>!string.IsNullOrWhiteSpace(name)&&name.Trim().Length<=150&&!name.Any(c=>char.IsControl(c)||c=='"');
    internal static DefinitionDraft New(string root,RoadCatalogue catalogue,RoadBridgePreset type,string name)
    {
        if(!string.IsNullOrWhiteSpace(name)&&!ValidName(name))throw new IOException("Enter a bridge name of up to 150 characters, without quotes or line breaks.");
        string libraryFile=type.DefinitionFile??throw new IOException("This bridge type has no library definition.");
        string original=RoadText.BoundedText(libraryFile);
        if(original!=type.DefinitionOriginal)throw new IOException("The bridge template changed. Reopen the bridge selection.");
        if(type.CatalogueSource is {} catalogueSource&&RoadText.BoundedText(catalogueSource.Path)!=catalogueSource.Original)
            throw new IOException("The bridge catalogue changed. Reopen the bridge selection.");
        // A blank template deliberately has no identity or lane layout. Keep its
        // exact bytes as the library source for the existing save-conflict guard.
        var library=new InfrastructureDefinition(libraryFile,type.Name,type.Icon,"",false,original);
        if(!Regex.IsMatch(type.Id,@"^[A-Za-z0-9_-]+$"))throw new IOException("Invalid bridge type identity.");
        var existing=InfrastructureDefinitions.Families.SelectMany(f=>InfrastructureDefinitions.Read(root,f.Id)).Select(d=>RoadText.Get(d.Original,"INTERNAL_NAME")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string parent=Configuration.Within(root,"road_bridges/custom");
        int[] suffixes=Enumerable.Range(0,1000).ToArray();Random.Shared.Shuffle(suffixes);
        string id=suffixes.Select(i=>type.Id+"_"+i.ToString("000")).FirstOrDefault(n=>!existing.Contains(n)&&!Path.Exists(Configuration.Within(parent,n)))??throw new IOException("No unused bridge identity is available.");
        string text=type.DefinitionText;
        foreach(var token in RoadText.Tokens(text).Where(t=>string.IsNullOrWhiteSpace(t.Value)&&
            (t.Key is "INTERNAL_NAME" or "NAME_STR" or "ICON" or "SIDE_OFFSETS"||DefinitionDraft.Scalars.Contains(t.Key))))
            text=BridgeStructure.Remove(text,token.Key);
        text=InfrastructureEdit.Set(text,"INTERNAL_NAME",id);
        text=BridgeStructure.Remove(BridgeStructure.Remove(text,"NAME_STR"),"NAME");
        if(!string.IsNullOrWhiteSpace(name))text=InfrastructureEdit.Set(text,"NAME_STR","\""+name.Trim()+"\"");
        text=InfrastructureEdit.Set(text,"ICON",Path.GetFileName(type.Icon));
        if(RoadText.Get(text,"MAX_DRIVING_SPEED")==null)text=InfrastructureEdit.Set(text,"MAX_DRIVING_SPEED",RoadText.Number(Math.Min(90,type.MaxSpeedKmh??90)));
        if(RoadText.Get(text,"MAX_WALKING_SPEED")==null)text=InfrastructureEdit.Set(text,"MAX_WALKING_SPEED","100");
        foreach(var geometry in type.Geometry) {
            if(geometry.Value.Length==0)continue;
            text=geometry.Key=="SIDE_OFFSETS"?BridgeStructure.WithOffsets(text,geometry.Value):InfrastructureEdit.Set(text,geometry.Key,geometry.Value);
        }
        if(!RoadText.Tokens(text).Any(t=>t.Key.StartsWith("CATEGORY_")))text=DefinitionDraft.WithFlag(text,"CATEGORY_","CATEGORY_ROAD_BRIDGE_TWOWAY_SMALL");
        if(!RoadText.Tokens(text).Any(t=>t.Key.StartsWith("SUBCATEGORY_")))text=DefinitionDraft.WithFlag(text,"SUBCATEGORY_","SUBCATEGORY_REGULAR");
        foreach(string key in new[]{"MAINTYPE","SUBTYPE"})text=BridgeStructure.Remove(text,key);
        string path=Configuration.Within(parent,Path.Combine(id,"definition.ini"));
        var source=InfrastructureDefinitions.Parse(path,text,"road_bridges")! with {Icon=library.Icon,Name=string.IsNullOrWhiteSpace(name)?type.Name:name.Trim()};
        var draft=new DefinitionDraft(root,"road_bridges",source){LibrarySource=library,BridgeCatalogueSource=type.CatalogueSource,NewDefinition=true};
        draft.Layout=new RoadLayoutDraft(draft,catalogue);
        draft.Layout.Apply();
        if(draft.Layout.Lanes.Count>0)using(var renderer=new RoadLayoutRenderer())draft.Layout.GenerateIcon(renderer);
        return draft;
    }
}
