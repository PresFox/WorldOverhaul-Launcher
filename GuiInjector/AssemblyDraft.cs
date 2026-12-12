using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.Injector;

internal sealed partial class AssemblyDraft : IDisposable
{
    internal AssemblyCatalogue Catalogue { get; }
    internal JsonObject Data { get; }
    internal bool IsNew { get; }
    internal bool IsBlank { get; }
    internal string? SavedId { get; private set; }
    internal readonly string OriginalId, Folder;
    internal readonly Dictionary<string,byte[]> OriginalFiles;
    readonly JsonObject original;
    readonly HashSet<string> useMid = new(StringComparer.Ordinal);
    readonly string scratch=Path.Combine(Path.GetTempPath(),"wo-catalogue",Guid.NewGuid().ToString("N"));
    readonly Dictionary<string,byte[]> pending=new(StringComparer.OrdinalIgnoreCase);
    readonly CatalogueReplacementAssets replacements = new();
    string Media => Path.Combine(Catalogue.GameRoot,"media_soviet");

    internal AssemblyDraft(AssemblyCatalogue catalogue,JsonObject entry,bool copy=false,bool blank=false)
    {
        Catalogue=catalogue; IsBlank=blank; IsNew=copy||blank;
        if (IsNew && catalogue.IsBridgeType) throw new IOException("Bridge type creation requires a definition template.");
        OriginalId=blank?"":catalogue.Id(entry); Folder=blank?scratch:catalogue.Folder(entry);
        OriginalFiles=blank?new():SurfaceLibrary.Snapshot(Folder);
        original=entry.DeepClone().AsObject();
        Data=blank?catalogue.EmptyTemplate(entry):entry.DeepClone().AsObject();
        if (!blank && Data["era"] is JsonObject eras)
        {
            // Legacy catalogues can supply only Default. Give each visible era its
            // own draft so changing one never edits another through the fallback.
            if (eras["mid"] == null)
                eras["mid"] = (eras["default"] as JsonObject)?.DeepClone()
                    ?? throw new IOException("This catalogue item needs either a Mid or a Default appearance.");
            JsonObject? scaffold = null;
            foreach (string key in new[] { "old", "late" })
            {
                if (eras[key] != null) continue;
                var fallback = copy ? (scaffold ??= catalogue.EmptyTemplate(entry))["era"]?[key]
                    : eras["default"] ?? eras["mid"];
                eras[key] = fallback?.DeepClone() ?? throw new IOException("Cannot initialize the " + key + " appearance.");
            }
        }
        if (!copy) return;
        Data.Remove("id"); Data.Remove("asset_directory"); Data.Remove("internal_name");
        CatalogueIdentity.ApplyAssetMetadata(Data,null);
        Data["name"]=entry["name"]!.GetValue<string>()+" - Copy";
    }

    static IEnumerable<(string Era,JsonObject View)> Appearances(JsonObject data)
    {
        if(data["era"] is JsonObject eras)
        {
            foreach(var pair in eras)
                if(pair.Key!="default" && pair.Value is JsonObject view) yield return (pair.Key,view);
        }
        else yield return ("mid",data);
    }
    static JsonObject Appearance(JsonObject data,string era) =>
        data["era"] is JsonObject eras ? (eras[era=="default"?"mid":era] ?? eras["default"] ?? eras["mid"])!.AsObject() : data;
    internal JsonObject Appearance(string era)=>Appearance(Data,era);
    internal IReadOnlyList<AssemblyPart> Parts(string era)=>Catalogue.Parts(Appearance(era));
    internal void SetBridgeAlignment(bool curved)
    {
        if (!Catalogue.IsBridgeType) throw new InvalidOperationException("Only a bridge type has an alignment.");
        const string flag = "CURVED_ALIGNMENT";
        string? originalFlag = AssemblySpecialParts.EffectiveToken(OriginalBridgeTokens, flag, BridgeTemplate);
        // The chooser reads bridge_type. The created definition uses the effective presence flag.
        // Restore the authored spelling or absence when the user returns to the original alignment.
        Data["bridge_type"] = curved ? "curved" : "straight";
        SetBridgeToken(flag, JsonValue.Create(curved), curved ? originalFlag == "" : originalFlag == null);
    }
    internal bool UsesMid(string era) => useMid.Contains(era);
    internal bool HasMidChoice => useMid.Count > 0;
    internal bool UneditedLegacyFallback(string era) =>
        !IsNew && era is ("old" or "late") && original["era"] is JsonObject source && source[era] == null &&
        JsonNode.DeepEquals(Appearance(era), Appearance(original, era));
    internal string EffectiveEra(string era) => UsesMid(era) ? "mid" : era;

    internal void SetUseMid(string era, bool enabled)
    {
        if (!IsNew || Data["era"] is not JsonObject || era is not ("old" or "late"))
            throw new InvalidOperationException("Mid can be used for Old or Late when creating a catalogue item.");
        if (enabled) useMid.Add(era);
        else useMid.Remove(era);
    }

    internal bool Exists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        // Both stores were populated from checked paths. The actual files are checked
        // again during Save; the UI can inspect every part without rescanning the disk.
        return pending.ContainsKey(path) || OriginalFiles.ContainsKey(path.Replace('/', Path.DirectorySeparatorChar));
    }

    internal string? NameIssue()
    {
        string name = Data["name"]?.GetValue<string>()?.Trim() ?? "";
        return name.Length == 0 ? "Enter the item name." : name.Length > 120 || name.Any(char.IsControl)
            ? "Use up to 120 characters without control characters." : null;
    }

    internal string? PartIssue(string era, AssemblyPart part)
    {
        bool model = part.ModelKey != null && !Exists(part.Model);
        bool material = !Exists(part.Material);
        if (model || material) return model && material ? "Choose a model and material."
            : model ? "Choose the model." : "Choose the material.";
        return Catalogue.Family switch
        {
            "junctions" => JunctionSignalsEditor.PartIssue(Appearance(EffectiveEra(era)), part, Exists),
            "rail_crossings" => RailCrossingControls.PartIssue(Appearance(EffectiveEra(era)), part, Exists),
            _ => null
        };
    }

    internal string? RecipeIssue(string era)
    {
        try { CatalogueRecipeEditor.Validate(Appearance(EffectiveEra(era))); return null; }
        catch (IOException e) { return e.Message; }
    }

    internal string? EraIssue(string era)
    {
        if (UsesMid(era))
            return EraIssue("mid") == null ? null : "Complete Mid to use its appearance here.";
        return PartsIssue(era) ?? RecipeIssue(era);
    }

    internal string? PartsIssue(string era)
    {
        foreach (var part in Parts(era))
            if (PartIssue(era, part) is {} problem) return part.Label + " · " + problem;
        return null;
    }
    internal string NewPhaseBasis(string era,string phase)
    {
        var authored=Appearance(original,era)["construction_phases"] as JsonArray;
        var matching=authored?.OfType<JsonObject>().FirstOrDefault(p=>(string?)p["phase"]==phase);
        if((matching?["amount_basis"]??matching?["basis"]) is JsonValue value) return value.GetValue<string>();
        return Catalogue.Family switch
        {
            "fences"=>"FENCE_MESH_QUANTITY",
            "foot_bridges" when (string?)Data["category"]=="pillar"=>"BRIDGE_PILLAR_QUANTITY",
            "foot_bridges" when (string?)Data["category"]=="primary"=>"BRIDGE_SUPPORT_QUANTITY",
            "industrial_pipes"=>"RAW_TAG0_COUNT",
            _=>"SEGMENT_LENGTH"
        };
    }
    internal string Resolve(string relative)=>Configuration.Within(pending.ContainsKey(relative)?scratch:Folder,relative);

    internal CatalogueMaterialSelection? Selection(string era,AssemblyPart part)
    {
        if(string.IsNullOrEmpty(part.Material)) return null;
        var view=Appearance(era);
        string path=Resolve(part.Material);
        return new(view,part.Role(view),path,RoadText.BoundedText(path));
    }
    internal NativeAssetScene? Scene(string era,AssemblyPart part)
    {
        if (Catalogue.IsBridgeType) return BridgeScene(era);
        if (Catalogue.Family == "junctions") return JunctionScene(era);
        if (Catalogue.Family == FactoryConnectionFamily) return FactoryConnectionScene(era, part);
        if (Catalogue.Family == "foot_bridges" && FootbridgeScene(era) is {} footbridge) return footbridge;
        if (SupportedSpanScene(era) is {} span) return span;
        if(Selection(era,part) is not {} selection) return null;
        var records=CatalogueMaterialTuning.Records(selection.Appearance,selection.Role);
        string mtl=CatalogueMaterialBlocks.ApplyColours(selection.Material,records);
        var normals=CatalogueMaterialTuning.NormalMaps(records,selection.Material,selection.Path,Folder,Media);
        if(part.ModelKey==null)
            return new([],RoadSurface:new(selection.Path,mtl,normals?.Values.FirstOrDefault()));
        if(string.IsNullOrEmpty(part.Model)) return null;
        string model = Resolve(part.Model);
        float y = CatalogueModelInfo.PreviewGroundElevation;
        if (Catalogue.UsesModelEditor) y = CatalogueModelInfo.GroundedPreviewY(model) ?? y;
        return new([new("part",model,selection.Path,mtl,Position:new(0,y,0),NormalMaps:normals)]);
    }

    static byte[] ReadAsset(string path,string extension)
    {
        if (!Path.GetExtension(path).Equals(extension,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a "+extension+" file.");
        var info=new FileInfo(Configuration.Within(Path.GetDirectoryName(Path.GetFullPath(path))!,Path.GetFileName(path)));
        if(!info.Exists || info.Length is <=0 or >64*1024*1024) throw new IOException("Missing or oversized asset: "+info.Name);
        return File.ReadAllBytes(info.FullName);
    }
    static string AssetName(byte[] bytes,string extension)=>
        "a_"+Convert.ToHexString(SHA256.HashData(bytes))[..20].ToLowerInvariant()+extension;

    void WriteStaged(string relative,byte[] bytes)
    {
        if(pending.TryGetValue(relative,out var existing) && existing.AsSpan().SequenceEqual(bytes)) return;
        var path=Configuration.Within(scratch,relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path,bytes);
    }

    void Stage(string relative,byte[] bytes)
    {
        WriteStaged(relative,bytes);
        pending[relative]=bytes;
    }

    static (byte[] Bytes,System.Numerics.Vector3 Size) ReadModel(AssemblyPart part,string path)
    {
        if(part.ModelKey==null || part.ModelOwner==null) throw new IOException("This part has procedural geometry.");
        var bytes=ReadAsset(path,".nmf");
        var bounds=NmfReader.Read(bytes,path).Bounds;
        var size=bounds.Extent;
        if(bounds.IsEmpty || !float.IsFinite(size.X)||!float.IsFinite(size.Y)||!float.IsFinite(size.Z))
            throw new IOException("The model has invalid bounds.");
        return (bytes,size);
    }

    static void SetModel(JsonObject view,AssemblyPart part,string name,System.Numerics.Vector3 size)
    {
        part.ModelOwner![part.ModelKey!]=name;
        var dimensions=new JsonObject{["width_m"]=size.X,["height_m"]=size.Y,["length_m"]=size.Z};
        if(ReferenceEquals(view["models"],part.ModelOwner))
        {
            if(view["model_dimensions"] is not JsonObject) view["model_dimensions"]=new JsonObject();
            view["model_dimensions"]![part.ModelKey!]=dimensions;
        }
        else if(part.ModelKey=="model" && ReferenceEquals(view,part.ModelOwner)) view["dimensions"]=dimensions;
    }

    internal void ImportModel(string era,AssemblyPart part,string path)
    {
        var model=ReadModel(part,path);
        string name=AssetName(model.Bytes,".nmf");
        Stage(name,model.Bytes);
        SetModel(Appearance(era),part,name,model.Size);
    }

    // Models, MTL and DDS files enter the draft together after every dependency has
    // been read and every scratch write has completed. Each pair gets two bare,
    // matching filenames, including in bridge catalogues that forbid subfolders.
    internal void ImportReplacement(string era,AssemblyPart part,string modelPath,string materialPath,JsonObject? newCrossing=null)
    {
        var model=ReadModel(part,modelPath);
        var assets=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        var material=ReadMaterial(materialPath,assets);
        string stem=Path.GetFileNameWithoutExtension(modelPath);
        bool InUse(string name) => pending.ContainsKey(name) || OriginalFiles.ContainsKey(name);
        string candidate=stem;
        for(int suffix=2;InUse(candidate+".nmf")||InUse(candidate+".mtl");suffix++)
            candidate=stem+"_"+suffix;
        assets[candidate+".nmf"]=model.Bytes;
        assets[candidate+".mtl"]=material.Bytes;
        foreach(var asset in assets) WriteStaged(asset.Key,asset.Value);
        foreach(var asset in assets) pending[asset.Key]=asset.Value;
        replacements.Track(assets.Keys);
        replacements.Pair(candidate+".mtl");
        var view=Appearance(era);
        if (newCrossing != null) view["pedestrian_crossing"] = newCrossing;
        SetModel(view,part,candidate+".nmf",model.Size);
        BindMaterial(view,part,candidate+".mtl",material);
        CatalogueMaterialTuning.Clear(view,part.Role(view));
    }

    internal void ImportMaterial(string era,AssemblyPart part,string path,bool preserveTuning = false)
    {
        var view=Appearance(era);
        var assets=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        var material=ReadMaterial(path,assets);
        string name=preserveTuning && replacements.IsPaired(part.Material) ? part.Material : AssetName(material.Bytes,".mtl");
        foreach(var asset in assets) WriteStaged(asset.Key,asset.Value);
        string role = part.Role(view);
        // A newly imported NMF owns a same-name MTL. Compare its old maps before
        // replacing that MTL, and publish its new tuning only after the write succeeds.
        var tuning = new JsonObject();
        if (preserveTuning && view[CatalogueMaterialTuning.Key] is {} previous)
        {
            tuning[CatalogueMaterialTuning.Key] = previous.DeepClone();
            CatalogueMaterialTuning.RetainForTextureEdit(tuning,role,Resolve(part.Material),path,Media);
        }
        Configuration.SaveAtomicBytes(Configuration.Within(scratch,name),material.Bytes);
        if (preserveTuning)
        {
            if (tuning.Remove(CatalogueMaterialTuning.Key, out var retained)) view[CatalogueMaterialTuning.Key] = retained;
            else view.Remove(CatalogueMaterialTuning.Key);
        }
        else CatalogueMaterialTuning.Clear(view,role);
        assets[name]=material.Bytes;
        foreach(var asset in assets) pending[asset.Key]=asset.Value;
        replacements.Track(assets.Keys);
        BindMaterial(view,part,name,material);
    }

    MaterialPackage ReadMaterial(string path,Dictionary<string,byte[]> assets)
    {
        string text=Encoding.UTF8.GetString(ReadAsset(path,".mtl")).TrimStart('\uFEFF');
        ElectricityContentLibrary.ValidateMaterialText(text);
        return Package(path,text,null,(name,bytes)=>assets[name]=bytes);
    }

    internal void SetPreview(string era,byte[] bytes)
    {
        if(bytes.Length<24 || !bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
            throw new IOException("The viewer did not return a PNG.");
        var view = Appearance(era);
        string name = AssetName(bytes,".png");
        if (Catalogue.IsBridgeType)
        {
            // Reuse our published thumbnail on subsequent saves, but never overwrite an
            // existing user file, source icon or stamp that happens to have the same name.
            string? current = (string?)view["preview"];
            for (int i = 1; ; i++)
            {
                name = i == 1 ? "bridge_preview.png" : $"bridge_preview_{i}.png";
                bool Same(string? file) => string.Equals(name,file,StringComparison.OrdinalIgnoreCase);
                if (Same((string?)Data["source_icon"]) || Same((string?)Data["icon_stamp"])) continue;
                if (Same(current) || (!OriginalFiles.ContainsKey(name) && !pending.ContainsKey(name))) break;
            }
        }
        Stage(name,bytes); view["preview"]=name;
    }
    internal string ImportTexture(string path)
    {
        byte[] bytes=ReadAsset(path,".dds");
        ElectricityContentLibrary.ValidateTexture(bytes,path);
        string name=AssetName(bytes,".dds");
        Stage(name,bytes);
        if (Catalogue.Family == "rail_crossings") replacements.Track([name]);
        return name;
    }

    // Keep imported/tuned files local and give each distinct material its own path.
    // Some bridge definitions only accept bare filenames; DDS references stay portable too.
    sealed record MaterialPackage(string Text,byte[] Bytes,HashSet<string> Textures);

    MaterialPackage Package(string path,string text,JsonObject? settings,Action<string,byte[]> store)
    {
        var textures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        text=CatalogueMaterialBlocks.Map(CatalogueMaterialBlocks.ApplyColours(text,settings),(name,body)=>
            CatalogueMaterialTuning.TextureLine.Replace(body,line=>{
                string source=CatalogueMaterialTuning.TexturePath(line,path,Media);
                byte[] bytes=line.Groups["slot"].Value=="2" && settings?[name] is JsonObject record
                    ? CatalogueMaterialTuning.PackNormal(record,Folder,source,store) ?? ReadAsset(source,".dds")
                    : ReadAsset(source,".dds");
                ElectricityContentLibrary.ValidateTexture(bytes,source);
                string file=AssetName(bytes,".dds"); store(file,bytes); textures.Add(file);
                string token=line.Groups["kind"].Value.Contains("NOMIP",StringComparison.OrdinalIgnoreCase)?"$TEXTURE_NOMIP_MTL":"$TEXTURE_MTL";
                return line.Groups["indent"].Value+token+" "+line.Groups["slot"].Value+" "+file+line.Groups["tail"].Value;
            }));
        return new(text,new UTF8Encoding(false).GetBytes(text),textures);
    }

    static void BindMaterial(JsonObject view,AssemblyPart part,string materialName,MaterialPackage material)
    {
        part.MaterialOwner[part.MaterialKey]=materialName;
        if(part.MaterialOwner.ContainsKey("material_definition")) CatalogueMaterial.Set(part.MaterialOwner,material.Text);
        foreach(var all in new[]{part.MaterialOwner["textures"],view["textures"]}.OfType<JsonArray>().Distinct())
            foreach(string file in material.Textures) if(!all.Any(node=>node?.ToString()==file)) all.Add(file);
    }

    internal void CheckOriginalFiles()
    {
        var now=SurfaceLibrary.Snapshot(Folder);
        if(now.Count!=OriginalFiles.Count||OriginalFiles.Any(kv=>!now.TryGetValue(kv.Key,out var value)||!value.AsSpan().SequenceEqual(kv.Value)))
            throw new IOException("The source assets changed. Reopen this item before saving.");
    }
    internal void Save()
    {
        var data=Data.DeepClone().AsObject();
        CatalogueIdentity.ApplyAssetMetadata(data,IsNew?null:original);
        string name=data["name"]?.GetValue<string>()?.Trim()??"";
        if(NameIssue() is {} nameIssue) throw new IOException(nameIssue);
        data["name"]=name;
        var assets=new Dictionary<string,byte[]>(OriginalFiles,StringComparer.OrdinalIgnoreCase);
        foreach(var pair in pending) assets[pair.Key.Replace('/',Path.DirectorySeparatorChar)]=pair.Value;
        void Keep(string path,byte[] bytes)=>assets[path.Replace('/',Path.DirectorySeparatorChar)]=bytes;
        foreach(var (era,view) in Appearances(data).ToArray())
        {
            if (UsesMid(era)) continue;
            if (UneditedLegacyFallback(era))
            {
                var savedEras = data["era"]!.AsObject();
                if (original["era"]!.AsObject().ContainsKey(era)) savedEras[era] = null;
                else savedEras.Remove(era);
                continue;
            }
            if (IsNew && EraIssue(era) is {} issue) throw new IOException(DefinitionDraft.Label(era) + " · " + issue);
            var before=Appearance(original,era);
            var parts=Catalogue.Parts(view);
            if(Catalogue.Family=="junctions")
                JunctionSignalsEditor.Validate(view,relative=>File.Exists(Resolve(relative)));
            if (Catalogue.Family == "rail_crossings")
                RailCrossingControls.Validate(view, relative => File.Exists(Resolve(relative)));
            if(IsNew || !JsonNode.DeepEquals(before["construction_phases"],view["construction_phases"])) CatalogueRecipeEditor.Validate(view);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var part in parts)
            {
                if(part.ModelKey!=null && (string.IsNullOrEmpty(part.Model)||!File.Exists(Resolve(part.Model))))
                    throw new IOException("Choose the assets for "+part.Label+" ("+era+").");
                var role=part.Role(view);
                if(!seen.Add(role)) continue;
                if(part.Material.Length==0 || !File.Exists(Resolve(part.Material)))
                    throw new IOException("Choose the material for "+part.Label+" ("+era+").");
                var settings=CatalogueMaterialTuning.Records(view,role);
                if(settings!=null && (pending.ContainsKey(part.Material) || !JsonNode.DeepEquals(settings,CatalogueMaterialTuning.Records(before,role))))
                {
                    string path=Resolve(part.Material);
                    var material=Package(path,RoadText.BoundedText(path),settings,Keep);
                    string materialName=replacements.IsPaired(part.Material) ? part.Material : AssetName(material.Bytes,".mtl");
                    Keep(materialName,material.Bytes);
                    BindMaterial(view,part,materialName,material);
                }
            }
        }
        if(data["era"] is JsonObject eras)
        {
            foreach(string era in useMid) eras[era]=eras["mid"]!.DeepClone();
            // An installed crossing may have its own Default models, lights and
            // hinge calibration for games with eras disabled.
            bool authoredCrossingDefault = Catalogue.Family == "rail_crossings"
                && original["era"] is JsonObject source
                && source["default"] is JsonObject && source["mid"] is JsonObject
                && !JsonNode.DeepEquals(source["default"], source["mid"]);
            if (!authoredCrossingDefault) eras["default"]=eras["mid"]!.DeepClone();
        }
        replacements.RemoveUnused(data,assets,OriginalFiles.Keys);
        if(Catalogue.IsBridgeType) AssemblySpecialParts.ValidateBridge(data,Folder,assets,railBridge:Catalogue.Family=="rail_bridges");
        Catalogue.Publish(this,data,assets);
        SavedId = Catalogue.Id(data);
    }
    public void Dispose()
    {
        if(Directory.Exists(scratch)) Directory.Delete(scratch,true);
    }
}
