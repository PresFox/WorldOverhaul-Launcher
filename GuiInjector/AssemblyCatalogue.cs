using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorldOverhaul.Injector;

// Owners point into the detached draft so a shared MTL field (heating) stays shared,
// while independently authored role fields may be changed separately.
internal sealed record AssemblyPart(string Label, JsonObject? ModelOwner, string? ModelKey,
    JsonObject MaterialOwner, string MaterialKey)
{
    internal string? Model => ModelKey == null ? null : ModelOwner?[ModelKey]?.GetValue<string>();
    internal string Material => MaterialOwner[MaterialKey]?.GetValue<string>() ?? "";
    internal string Role(JsonObject appearance) =>
        MaterialOwner.GetPath()[appearance.GetPath().Length..].TrimStart('.') + "/" + MaterialKey;
}

internal sealed partial class AssemblyCatalogue
{
    internal static readonly Dictionary<string,string> Families = new()
    {
        ["fences"]="Fences", ["road_bridges"]="Road bridge types", ["rail_bridges"]="Rail bridge types", ["foot_bridges"]="Footbridge parts",
        ["heating"]="Heating", ["industrial_pipes"]="Industrial pipes", ["plumbing"]="Plumbing",
        ["conveyors"]="Conveyors", ["factory_connections"]="Factory connections", ["junctions"]="Junctions & traffic lights",
        ["rail_crossings"]="Railway crossings"
    };
    internal readonly string Family, Root, GameRoot, RuntimeRoot;
    internal bool IsBridgeType => Family is "road_bridges" or "rail_bridges";
    internal bool UsesModelEditor => Family is "road_bridges" or "rail_bridges" or "foot_bridges" or "fences" or "heating"
        or "industrial_pipes" or "plumbing" or "conveyors" or "junctions" or "rail_crossings";
    readonly string file, key, original;
    readonly JsonObject document;
    internal IEnumerable<JsonObject> Entries => document[key]!.AsArray().Select(node => node!.AsObject());

    internal AssemblyCatalogue(string runtimeRoot, string family)
    {
        if (!Families.ContainsKey(family)) throw new ArgumentOutOfRangeException(nameof(family));
        Family = family;
        RuntimeRoot = Path.GetFullPath(runtimeRoot);
        GameRoot = Directory.GetParent(RuntimeRoot)!.FullName;
        Root = Configuration.Within(runtimeRoot,"vfx/infrastructure/content/"+family);
        key = IsBridgeType ? "bridges" : family;
        file = Configuration.Within(Root,key+".json");
        original = RoadText.BoundedText(file);
        document = JsonNode.Parse(original,documentOptions:new() { AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip })!.AsObject();
        if (document[key] is not JsonArray) throw new IOException("Missing catalogue entries in "+Path.GetFileName(file));
    }

    internal string Id(JsonObject entry) => IsBridgeType ? entry["directory"]!.GetValue<string>() : CatalogueIdentity.Reference(entry);
    internal string Folder(JsonObject entry) => Configuration.Within(Root,(entry["asset_directory"] ?? entry["directory"])!.GetValue<string>());
    internal string Preview(JsonObject entry)
    {
        var view = entry["era"]?["mid"] ?? entry["era"]?["default"] ?? entry;
        string? path = (view["preview"] ?? entry["source_icon"])?.GetValue<string>();
        return string.IsNullOrEmpty(path) ? "" : Configuration.Within(Folder(entry),path);
    }
    internal AssemblyDraft Edit(JsonObject entry) => new(this,entry);
    internal AssemblyDraft Copy(JsonObject entry) => new(this,entry,copy:true);
    internal AssemblyDraft Blank(JsonObject blueprint) => new(this,blueprint,blank:true);

    internal IReadOnlyList<AssemblyPart> Parts(JsonObject appearance)
    {
        if (IsBridgeType || Family is "junctions" or "rail_crossings") return AssemblySpecialParts.Read(Family,appearance).ToArray();
        if (appearance["models"] is JsonObject models && models.Count>0)
        {
            return models.Select(pair => {
                var owner = appearance["materials"]?[pair.Key] as JsonObject ?? appearance;
                return new AssemblyPart(DefinitionDraft.Label(pair.Key),models,pair.Key,owner,"material");
            }).ToArray();
        }
        if (appearance["materials"] is JsonObject materials)
            return materials.Select(pair=>new AssemblyPart(DefinitionDraft.Label(pair.Key),null,null,pair.Value!.AsObject(),"material")).ToArray();
        return [new("Model",appearance,"model",appearance,"material")];
    }

    internal void Publish(AssemblyDraft draft, JsonObject data, IReadOnlyDictionary<string,byte[]> assets)
    {
        // Different entries share the same catalogue file. Serialize the final
        // compare+replace even when two launcher processes edit separate folders.
        using var writer=CatalogueIdentity.OpenWriter(Root);
        void CheckCatalogue()
        {
            if (RoadText.BoundedText(file)!=original) throw new IOException("The catalogue changed. Reopen the item before saving.");
        }
        CheckCatalogue();
        var copy = document.DeepClone().AsObject();
        var entries = copy[key]!.AsArray();
        string target = draft.Folder;
        if (draft.IsNew)
        {
            string reference=CatalogueIdentity.AssignNew(data,entries,data["name"]!.GetValue<string>());
            target=Configuration.Within(Root,reference);
            entries.Add(data);
        }
        else
        {
            var source=entries.OfType<JsonObject>().Single(row=>Id(row)==draft.OriginalId);
            if (Id(data)!=draft.OriginalId || Folder(data)!=target) throw new IOException("An existing catalogue identity cannot change.");
            if(assets.Count==draft.OriginalFiles.Count && assets.All(pair=>draft.OriginalFiles.TryGetValue(pair.Key,out var bytes)
                && bytes.AsSpan().SequenceEqual(pair.Value)))
            {
                draft.CheckOriginalFiles();
                if(JsonNode.DeepEquals(source,data)) return;
                entries[entries.IndexOf(source)]=data;
                Configuration.SaveAtomic(file,Serialize(copy),original);
                return;
            }
            entries[entries.IndexOf(source)]=data;
        }
        string staging=Configuration.Within(Root,".edit-"+Guid.NewGuid().ToString("N"));
        string staged=Configuration.Within(staging,"asset");
        string backup=Configuration.Within(staging,"backup");
        Directory.CreateDirectory(staged);
        try
        {
            foreach(var pair in assets)
            {
                string destination=Configuration.Within(staged,pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllBytes(destination,pair.Value);
            }
            if (draft.IsNew && !draft.IsBlank) draft.CheckOriginalFiles();
            string saved=Serialize(copy);
            bool published=false;
            SurfaceLibrary.CommitFolders([new(target,staged,draft.IsNew?null:draft.OriginalFiles)],backup,
                ()=>{ Configuration.SaveAtomic(file,saved,original); published=true; },
                ()=>{ if(published) Configuration.SaveAtomic(file,original,saved); });
            Directory.Delete(staging,true);
        }
        finally
        {
            // A failed rollback may leave the only surviving originals in backup.
            if (Directory.Exists(staging) && (!Directory.Exists(backup) || !Directory.EnumerateFileSystemEntries(backup).Any()))
                Directory.Delete(staging,true);
        }
    }

    static string Serialize(JsonObject document)=>
        document.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default){WriteIndented=true})+Environment.NewLine;
}
