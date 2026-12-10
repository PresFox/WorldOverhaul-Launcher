using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
namespace WorldOverhaul.Injector;
internal static class ElectricityContentLibraryTests
{
    internal static int Run(string runtime)
    {
        string fixture = Path.Combine(Path.GetTempPath(), "wo-electricity-" + Guid.NewGuid().ToString("N"), "WorldOverhaul");
        string target = Path.Combine(fixture, "vfx/infrastructure/content/electricity"); Directory.CreateDirectory(target);
        string original = Path.Combine(runtime, "vfx/infrastructure/content/electricity/electricity.json");
        string catalogue = Path.Combine(target, "electricity.json");
        string sourceFolder = Path.GetDirectoryName(original)!;
        foreach (string path in Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories)) {
            string destination = Configuration.Within(target, Path.GetRelativePath(sourceFolder, path));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.Copy(path, destination);
        }
        var library = new ElectricityContentLibrary(fixture);
        var entries = library.Load();
        Require(entries.Any(e => e.Category == "overhead") && entries.Any(e => e.Category == "underground"), "Both categories");
        foreach (var e in entries) {
            var draft = library.Edit(e);
            Require(JsonNode.DeepEquals(e.Data, draft.Prepared()), "No-op data preservation " + e.Id);
            foreach (string role in draft.Roles) { _ = draft.Asset(role); _ = draft.MaterialPath(role); _ = draft.MaterialText(role); }
        }
        byte[] beforeNoOp = File.ReadAllBytes(catalogue);
        library.Save(library.Edit(entries[0]));
        Require(File.ReadAllBytes(catalogue).AsSpan().SequenceEqual(beforeNoOp), "Unchanged save preserves bytes");
        Require(entries.Where(e => e.Source.Equals("Native", StringComparison.OrdinalIgnoreCase)).All(e => e.IsNative), "Native classification");
        Require(entries.Where(e => !e.Source.Equals("Native", StringComparison.OrdinalIgnoreCase)).All(e => !e.IsNative), "Third-party source classification");
        foreach (var e in entries) library.Edit(e).ValidateAssets();
        foreach(string id in new[]{"overhead_pylon_15","overhead_pylon_16"}) {
            var fallback = library.Edit(library.Load().Single(e=>e.Id==id));
            fallback.Name += " - fallback test";
            var savedFallback=library.Save(fallback);
            var reopenedFallback=library.Edit(savedFallback);
            Require(reopenedFallback.Name==fallback.Name,"Native first-material fallback save/reopen "+id);
            Require(reopenedFallback.Data["materials"]!.ToJsonString()==fallback.Entry.Data["materials"]!.ToJsonString(),"Fallback keeps authored material "+id);
        }
        var native = entries.First(e => e.IsNative);
        int countBefore = library.Load().Count;
        byte[] cancelledBytes = File.ReadAllBytes(catalogue);
        var cancelledCopy = library.CopyDraft(native);
        Require(cancelledCopy.IsNew && !cancelledCopy.RequiresSharedSaveConfirmation && cancelledCopy.Data["id"] == null, "Copy stays unsaved and needs no shared warning");
        Require(File.ReadAllBytes(catalogue).AsSpan().SequenceEqual(cancelledBytes) && library.Load().Count == countBefore, "Cancelled copy creates nothing");
        var copy = library.CopyDraft(native); copy.Name = "Independent fixture";
        var copyResult = library.Save(copy);
        Require(copyResult.Id != native.Id && !copyResult.IsNative && copyResult.Folder != native.Folder, "Fresh copy identity and assets");
        foreach (var asset in copy.OriginalAssets.Keys) Require(File.ReadAllBytes(copy.Local(asset)).AsSpan().SequenceEqual(File.ReadAllBytes(Configuration.Within(copyResult.Folder, asset))), "Independent asset bytes " + asset);
        Require(library.Load().Single(e => e.Id == native.Id).Data.ToJsonString() == native.Data.ToJsonString(), "Native source unchanged");
        Require(JsonNode.Parse(File.ReadAllText(catalogue))!["eraSupported"]!.GetValue<int>() == 0 && copyResult.Data["era"] == null, "Flat copy stays flat");
        Reject(() => library.Save(cancelledCopy), "Concurrent copy detects catalogue conflict");
        var collision = library.CopyDraft(library.Load().First()); collision.Name = "Collision fixture";
        var projected = (JsonObject)collision.Data.DeepClone();
        var currentItems = JsonNode.Parse(File.ReadAllText(catalogue))!["electricity"]!.AsArray();
        string collisionFolder = Configuration.Within(target, CatalogueIdentity.AssignNew(projected, currentItems, collision.Name, collision.Entry.Category));
        Directory.CreateDirectory(collisionFolder);
        Reject(() => library.Save(collision), "Destination collision rejects");
        Require(library.Load().Count == countBefore + 1, "Rejected copy leaves catalogue unchanged");
        Directory.Delete(collisionFolder);
        var variantSource = library.Load().First(e => e.Data["variants"] is JsonArray);
        var variantDraft = library.Edit(variantSource);
        string variantId = variantDraft.Data["variants"]![0]!["id"]!.GetValue<string>();
        string variantRole = variantDraft.Roles.First();
        string defaultMaterial = variantDraft.Data["materials"]!.ToJsonString();
        string otherVariant = variantDraft.Data["variants"]![1]!.ToJsonString();
        string otherModels=string.Join("|",variantDraft.Roles.Where(r=>r!=variantRole).Select(r=>variantDraft.Asset(r)));
        library.ImportReplacement(variantDraft, variantRole, variantDraft.Asset(variantRole),
            variantDraft.MaterialPath(variantRole, variantId), variantId);
        CheckPreviewReferences(variantDraft,variantRole,Path.Combine(Path.GetDirectoryName(fixture)!,"media_soviet"),variantId);
        const string materialName = "cable";
        var adjustments = CatalogueMaterialTuning.Edit(variantDraft.Owner(variantId), variantRole, materialName);
        adjustments["diffuse"] = new JsonObject { ["strength"] = .65, ["tint"] = new JsonArray(1.0, .5, .25, 1.0) };
        adjustments["normal_strength"] = .5;
        string originalNormal = CatalogueMaterialTuning.TexturePath(
            CatalogueMaterialTuning.TextureLine.Matches(CatalogueMaterialBlocks.Read(variantDraft.MaterialText(variantRole,variantId))[materialName]).First(line=>line.Groups["slot"].Value=="2"),
            variantDraft.MaterialPath(variantRole,variantId),Path.Combine(Path.GetDirectoryName(fixture)!,"media_soviet"));
        byte[] sourceNormal = File.ReadAllBytes(originalNormal);
        variantDraft.Data["diameter_m"] = .75;
        variantDraft.Owner(variantId)["construction_phases"]!.AsArray().Add(new JsonObject{["phase"]="SOVIET_CONSTRUCTION_WIRE_LAYING",["cost"]=new JsonObject{["workers"]=2.5},["amount_basis"]="length",["unknown_fixture"]=true});
        var variantSaved = library.Save(variantDraft); var variantRead = library.Edit(variantSaved);
        string tunedBody = CatalogueMaterialBlocks.Read(variantRead.MaterialText(variantRole,variantId))[materialName];
        Require(CatalogueMaterialBlocks.ReadColour(tunedBody,"diffuse").SequenceEqual(new[]{.65,.325,.1625,1.0}),"Selected variant game MTL contains edited diffuse colour");
        var normalLine = CatalogueMaterialTuning.TextureLine.Matches(tunedBody).First(line=>line.Groups["slot"].Value=="2");
        string tunedNormal = CatalogueMaterialTuning.TexturePath(normalLine,variantRead.MaterialPath(variantRole,variantId),Path.Combine(Path.GetDirectoryName(fixture)!,"media_soviet"));
        Require(File.ReadAllBytes(tunedNormal).AsSpan().SequenceEqual(CatalogueNormalMap.Bake(sourceNormal,.5)), "Selected variant uses the edited normal DDS");
        string savedNormal = CatalogueMaterialTuning.Records(variantRead.Owner(variantId),variantRole)![materialName]!["normal_source"]!.GetValue<string>();
        Require(File.ReadAllBytes(variantRead.Local(savedNormal)).AsSpan().SequenceEqual(sourceNormal), "Original normal retained for further edits");
        Require(variantRead.Data["materials"]!.ToJsonString() == defaultMaterial, "Variant edit preserves default");
        Require(variantRead.Data["variants"]![1]!.ToJsonString() == otherVariant, "Variant edit preserves other variant");
        Require(Path.ChangeExtension(variantRead.Asset(variantRole),".mtl")==variantRead.MaterialPath(variantRole,variantId),
            "The selected variant owns the material paired with the replacement model");
        Require(string.Join("|",variantRead.Roles.Where(r=>r!=variantRole).Select(r=>variantRead.Asset(r)))==otherModels,
            "Replacing one electricity model preserves the other model roles");
        Require(variantRead.Owner(variantId)["construction_phases"]!.AsArray().Last()!["unknown_fixture"]!.GetValue<bool>(), "Recipe unknown metadata roundtrip");
        Require(variantRead.Data["diameter_m"]!.GetValue<double>() == .75 && variantRead.Data["era"] == null, "Diameter roundtrip without era expansion");
        CatalogueMaterialTuning.Records(variantRead.Owner(variantId),variantRole)![materialName]!["normal_strength"]=1.0;
        variantRead.Owner(variantId)["construction_phases"] = new JsonArray();
        var emptySaved = library.Save(variantRead);
        Require(library.Edit(emptySaved).Owner(variantId)["construction_phases"]!.AsArray().Count == 0, "Empty construction recipe roundtrip");
        var restored=library.Edit(emptySaved);
        var restoredBody=CatalogueMaterialBlocks.Read(restored.MaterialText(variantRole,variantId))[materialName];
        string restoredNormal=CatalogueMaterialTuning.TexturePath(CatalogueMaterialTuning.TextureLine.Matches(restoredBody).First(line=>line.Groups["slot"].Value=="2"),
            restored.MaterialPath(variantRole,variantId),Path.Combine(Path.GetDirectoryName(fixture)!,"media_soviet"));
        Require(File.ReadAllBytes(restoredNormal).AsSpan().SequenceEqual(sourceNormal),"Reopened bump slider restores original DDS exactly");
        CheckTextureEdit(library, restored, variantId, variantRole, materialName);
        var slotCandidate = library.Load().SelectMany(e => library.Edit(e).Roles.Select(r => (Entry:e, Role:r)))
            .First(candidate => WorldOverhaul.BuildingEditor.Formats.NmfReader.Read(File.ReadAllBytes(library.Edit(candidate.Entry).Asset(candidate.Role)), "fixture").Meshes.SelectMany(m=>m.Ranges).Any(r=>r.MaterialIndex>0));
        var fallbackDraft=library.Edit(library.Load().Single(e=>e.Id==native.Id));
        string fallbackMaterial=fallbackDraft.MaterialText(fallbackDraft.Roles.First());
        library.ImportModel(fallbackDraft,fallbackDraft.Roles.First(),library.Edit(slotCandidate.Entry).Asset(slotCandidate.Role));
        var fallbackSaved=library.Save(fallbackDraft);
        var fallbackReopened=library.Edit(fallbackSaved);
        Require(fallbackReopened.MaterialText(fallbackReopened.Roles.First())==fallbackMaterial,"Fewer MTL definitions than NMF names remains valid");
        Require(File.Exists(fallbackReopened.Asset(fallbackReopened.Roles.First())),"Fallback imported model published");
        var invalid = library.Edit(library.Load().First()); invalid.Data["model_extent_factor"] = -1;
        Reject(() => library.Save(invalid), "Invalid extent rejects");
        Reject(() => ElectricityContentLibrary.ValidateTexture(new byte[128], "invalid.dds"), "Invalid DDS rejects");
        var entry = library.Load().First(e => e.Data["wire_endpoint_order"] is JsonArray);
        var changed = library.Edit(entry); var untouched = library.Load().Where(e => e.Id != entry.Id).ToDictionary(e => e.Id, e => e.Data.ToJsonString());
        var originalCosts = changed.Data["construction_phases"]?.ToJsonString();
        string originalIdentity = changed.Data["id"]!.ToJsonString();
        string originalPreview = changed.Data["preview"]!.ToJsonString();
        var first = changed.Attachments[0]; changed.MovePoint(0, changed.Attachments.Count - 1);
        Require(changed.Attachments[^1] == first, "Point moved");
        var order = changed.Data["wire_endpoint_order"]!.AsArray().Select(n => n!.GetValue<int>()).ToArray();
        Require(order.Distinct().Count() == changed.Attachments.Count, "Order maintained after move");
        changed.RemovePoint(0); changed.AddPoint(new(1, 2, 3)); changed.SetPoint(0, new(4, 5, 6)); changed.WireReference = new(7, 8, 9); changed.Name = "Changed fixture";
        library.Save(changed);
        var reopened = library.Edit(library.Load().Single(e => e.Id == entry.Id));
        Require(reopened.Name == changed.Name && reopened.Attachments.SequenceEqual(changed.Attachments) && reopened.WireReference == changed.WireReference, "Roundtrip points/name/reference");
        Require(reopened.Data["construction_phases"]?.ToJsonString() == originalCosts, "Preserved construction");
        Require(reopened.Data["id"]!.ToJsonString() == originalIdentity && reopened.Entry.Id == entry.Id, "Numeric identity preserved");
        Require(reopened.Data["preview"]!.ToJsonString() == originalPreview, "Authored preview preserved");
        foreach (var e in library.Load().Where(e => e.Id != entry.Id)) Require(e.Data.ToJsonString() == untouched[e.Id], "Preserved other entry " + e.Id);
        try { library.Save(changed); throw new Exception("Expected stale conflict"); } catch (IOException) { }
        reopened.SetPoint(0, new(float.NaN, 0, 0));
        try { library.Save(reopened); throw new Exception("Expected finite validation"); } catch (IOException) { }
        try { reopened.Local("../escaped.nmf"); throw new Exception("Expected path rejection"); } catch (InvalidDataException) { }
        var sourceLibrary = new ElectricityContentLibrary(runtime);
        var source = sourceLibrary.Edit(sourceLibrary.Load().First(e => e.Category == "overhead"));
        var imported = library.Edit(library.Load().Single(e => e.Id == source.Entry.Id));
        string importRole = source.Roles.First();
        var beforeReplacement=imported.Data.DeepClone();
        Reject(()=>library.ImportReplacement(imported,importRole,source.Asset(importRole),Path.Combine(fixture,"missing.mtl"),null),
            "Accepted a replacement missing its material");
        Require(JsonNode.DeepEquals(beforeReplacement,imported.Data) && imported.PendingAssets.Count==0,
            "An invalid replacement changed the draft or its files");
        library.ImportReplacement(imported,importRole,source.Asset(importRole),source.MaterialPath(importRole),null);
        string previousDirectory=Path.GetDirectoryName((string)imported.Data["models"]![importRole]!)!;
        string privateMedia=Path.Combine(Path.GetDirectoryName(fixture)!,"media_soviet");Directory.CreateDirectory(privateMedia);
        string sourceMedia=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(runtime))!,"media_soviet");
        File.Copy(Path.Combine(sourceMedia,"blankbump.dds"),Path.Combine(privateMedia,"blankbump.dds"));
        string importFolder=Path.Combine(Path.GetDirectoryName(fixture)!,"external-mtl");Directory.CreateDirectory(importFolder);
        File.Copy(Path.Combine(sourceMedia,"blankspecular.dds"),Path.Combine(importFolder,"blankbump.dds"));
        byte[] nativeTexture=File.ReadAllBytes(Path.Combine(privateMedia,"blankbump.dds"));
        byte[] localTexture=File.ReadAllBytes(Path.Combine(importFolder,"blankbump.dds"));
        Require(!nativeTexture.AsSpan().SequenceEqual(localTexture),"Texture-root fixture distinguishes native/local");
        string mixedMaterial=Path.Combine(importFolder,"mixed.mtl");
        File.WriteAllText(mixedMaterial,"; preserve comment\n$SUBMATERIAL first\n$TEXTURE_MTL 0 blankbump.dds\n$TEXTURE 2 blankbump.dds\n$SPECULARPOWER 7\n$END\n");
        byte[] mixedSourceBefore=File.ReadAllBytes(mixedMaterial);
        library.ImportReplacement(imported,importRole,source.Asset(importRole),mixedMaterial,null);
        CheckPreviewReferences(imported,importRole,privateMedia);
        Require(File.ReadAllBytes(mixedMaterial).AsSpan().SequenceEqual(mixedSourceBefore),"Preview import never rewrites source MTL");
        Require(File.ReadAllBytes(Path.Combine(privateMedia,"blankbump.dds")).AsSpan().SequenceEqual(nativeTexture)&&File.ReadAllBytes(Path.Combine(importFolder,"blankbump.dds")).AsSpan().SequenceEqual(localTexture),"Preview import never rewrites source textures");
        Require(imported.MaterialText(importRole).Contains("$TEXTURE 2 blankbump.dds"),"Draft preview retains native-root semantics");
        string storedMaterial=imported.Data["materials"]![importRole]!["material"]!.GetValue<string>();
        string storedDirectory=Path.GetDirectoryName(storedMaterial)!.Replace('\\','/');
        Require(imported.PendingAssets[storedDirectory+"/texture_0.dds"].AsSpan().SequenceEqual(localTexture),"MTL texture resolved beside selected material");
        Require(imported.PendingAssets[storedDirectory+"/texture_1.dds"].AsSpan().SequenceEqual(nativeTexture),"Native texture resolved from selected installation");
        var savedImport = library.Save(imported); var loadedImport = library.Edit(savedImport);
        Require(!Directory.Exists(loadedImport.Local(previousDirectory)) && !loadedImport.Data.ToJsonString().Contains(previousDirectory,StringComparison.Ordinal),
            "Unused model, material or textures from an earlier replacement were published");
        Require(Path.ChangeExtension(loadedImport.Asset(importRole),".mtl")==loadedImport.MaterialPath(importRole),
            "Replacement did not save its MTL beside the NMF with the same basename");
        CheckPreviewReferences(loadedImport,importRole,privateMedia);
        Require(File.Exists(loadedImport.Asset(importRole)) && File.Exists(loadedImport.MaterialPath(importRole)), "Imported assets committed");
        Require(loadedImport.MaterialText(importRole).Contains("_MTL"), "Imported material uses local textures");
        Require(loadedImport.MaterialText(importRole).Contains("; preserve comment")&&loadedImport.MaterialText(importRole).Contains("$SPECULARPOWER 7"),"Imported material preserves comments/directives");
        Require(loadedImport.Data["materials"]![importRole]!["material_definition"] == null, "MTL remains authoritative");
        Require(loadedImport.Data["variants"]?.ToJsonString() == imported.Entry.Data["variants"]?.ToJsonString(), "Preserved variants");
        string changedMaterial = loadedImport.MaterialPath(importRole);
        File.AppendAllText(changedMaterial, "\n; changed externally\n");
        try { library.Save(loadedImport); throw new Exception("Expected external MTL conflict"); } catch (IOException) { }
        var missing = library.Edit(library.Load().Single(e => e.Id == savedImport.Id));
        File.Delete(missing.Asset(importRole));
        try { library.Save(missing); throw new Exception("Expected missing asset rejection"); } catch (IOException) { }
        Console.WriteLine($"Electricity catalogue data tests passed: {entries.Count} entries; fixture {fixture}");
        return 0;
    }
    static void CheckTextureEdit(ElectricityContentLibrary library, ElectricityContentDraft draft, string variant, string role, string submaterial)
    {
        string model = draft.Asset(role), oldMaterial = draft.MaterialPath(role, variant);
        byte[] oldBytes = File.ReadAllBytes(oldMaterial);
        var oldModels = draft.Data["models"]!.DeepClone();
        var defaultMaterials = draft.Data["materials"]!.DeepClone();
        var otherVariant = draft.Data["variants"]![1]!.DeepClone();
        var record = CatalogueMaterialTuning.Records(draft.Owner(variant), role)![submaterial]!.AsObject();
        var diffuse = record["diffuse"]!.DeepClone();
        record["normal_strength"] = .75;
        using var session = new CatalogueModelImportSession(library.GameRoot);
        session.PreloadNative(model, oldMaterial);
        string input = Path.Combine(library.GameRoot, "replacement-normal.dds");
        byte[] bytes = DdsWriter.Encode(new RgbaImage(4,4,Enumerable.Range(0,16).SelectMany(_=>new byte[]{178,191,211,255}).ToArray()));
        File.WriteAllBytes(input, bytes);
        session.SetTexture(submaterial, SurfaceTextureKind.Normal, input);
        using var edited = session.CompleteTextureEdit() ?? throw new Exception("Changed normal produced no texture edit");
        library.ImportTextureEdit(draft, role, edited.MaterialPath!, variant);
        Require(draft.ImportedModels.Count == 0 && draft.PendingAssets.Keys.All(path => !path.EndsWith(".nmf", StringComparison.OrdinalIgnoreCase)),
            "Texture edits only stage the selected material and its textures");
        var reopened = library.Edit(library.Save(draft));
        Require(JsonNode.DeepEquals(reopened.Data["models"], oldModels) && reopened.Asset(role) == model &&
            JsonNode.DeepEquals(reopened.Data["materials"], defaultMaterials) && JsonNode.DeepEquals(reopened.Data["variants"]![1], otherVariant),
            "Texture edit preserves models and other appearances");
        var saved = CatalogueMaterialTuning.Records(reopened.Owner(variant), role)![submaterial]!;
        Require(JsonNode.DeepEquals(saved["diffuse"], diffuse) && saved["normal_strength"]!.GetValue<double>() == .75 &&
            File.ReadAllBytes(reopened.Local(saved["normal_source"]!.GetValue<string>())).AsSpan().SequenceEqual(bytes),
            "Texture edit retains slider strengths and stores the replacement normal as the source");
        string body = CatalogueMaterialBlocks.Read(reopened.MaterialText(role, variant))[submaterial];
        var line = CatalogueMaterialTuning.TextureLine.Matches(body).Single(match => match.Groups["slot"].Value == "2");
        string map = CatalogueMaterialTuning.TexturePath(line, reopened.MaterialPath(role, variant), Path.Combine(library.GameRoot, "media_soviet"));
        Require(File.ReadAllBytes(map).AsSpan().SequenceEqual(CatalogueNormalMap.Bake(bytes,.75)) &&
            File.ReadAllBytes(oldMaterial).AsSpan().SequenceEqual(oldBytes), "Saved game MTL uses the retuned replacement and preserves its authored source");
    }

    static void CheckPreviewReferences(ElectricityContentDraft draft,string role,string media,string? variant=null)
    {
        string materialPath=draft.MaterialPath(role,variant);
        string text=draft.MaterialText(role,variant);
        int references=0;
        foreach(System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text,@"(?im)^\s*\$(TEXTURE_MTL|TEXTURE_NOMIP_MTL|TEXTURE_MTL_NOMIP|TEXTURE|TEXTURE_NOMIP)\s+\d+\s+([^\r\n]+)")){
            string token=match.Groups[1].Value;
            string relative=match.Groups[2].Value.Trim().Trim('"');
            string path=Configuration.Within(token.Contains("MTL",StringComparison.OrdinalIgnoreCase)?Path.GetDirectoryName(materialPath)!:media,relative);
            Require(File.Exists(path),"Preview material reference resolves from matching root: "+path);
            ElectricityContentLibrary.ValidateTexture(File.ReadAllBytes(path),path);references++;
        }
        Require(references>0,"Preview material has texture references");
    }
    static void Reject(Action action, string message) { try { action(); } catch (IOException) { return; } throw new Exception(message); }
    static void Require(bool value, string message) { if (!value) throw new Exception(message); }
}
