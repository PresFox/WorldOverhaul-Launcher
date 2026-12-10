using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.Injector;
internal static class TreeContentLibraryTests
{
    internal static void Run(string output)
    {
        if(Path.Exists(output))throw new IOException("Use a new isolated tree-test directory.");
        string runtime=Path.Combine(output,"WorldOverhaul"),root=Path.Combine(runtime,"vfx/core/trees"),native=Path.Combine(output,"media_soviet/trees"),cache=Path.Combine(runtime,"cache/core/trees");
        Directory.CreateDirectory(root);Directory.CreateDirectory(native);Directory.CreateDirectory(cache);
        void Put(string path,string text){Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,text);}
        File.WriteAllBytes(Path.Combine(native,"pine1.nmf"),Mesh(2));File.WriteAllBytes(Path.Combine(native,"pine2.nmf"),Mesh(3));
        foreach(string season in new[]{"","_fall","_winter"}){
            string bumpLine=season=="_fall"?"$TEXTURE_NOMIP 1 trees/leaves_fall.dds\r\n":"";
            Put(Path.Combine(native,"pine"+season+".mtl"),"; preserve comment\r\n$SUBMATERIAL leaves\r\n$TEXTURE 0 trees/leaves"+season+".dds\r\n"+bumpLine+"$CUSTOM_TOKEN keep\r\n$END\r\n");
            File.WriteAllBytes(Path.Combine(native,"leaves"+season+".dds"),Dds(40,120,30));
        }
        File.WriteAllBytes(Path.Combine(native,"pine1_diffuse_winter.dds"),Dds(35,95,45));
        File.WriteAllBytes(Path.Combine(native,"pine1_top.dds"),Dds(45,105,55));
        File.WriteAllBytes(Path.Combine(native,"pine1_light.dds"),Dds(55,115,65));
        var library=new TreeContentLibrary(runtime);
        JsonObject Tree(long id,string name,string type="tree"){
            var data=Defaults();data["id"]=id;data["internal_name"]=name;data["name"]=name;data["type"]=type;data["location"]="native";
            data["model"]="trees/"+(name=="pine2"?"pine2":"pine1")+".nmf";data["material"]="trees/pine.mtl";
            data["seasons"]=new JsonObject{["seasons"]=true,["material_fall"]="trees/pine_fall.mtl",["material_winter"]="trees/pine_winter.mtl"};
            data["unknown"]=new JsonObject{["keep"]="unchanged"};data["preview"]=name+"_"+id+"/preview.png";data["preview_top"]=name+"_"+id+"/top.png";
            byte[] png=System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            string folder=Path.Combine(root,name+"_"+id);Directory.CreateDirectory(folder);File.WriteAllBytes(Path.Combine(folder,"preview.png"),png);File.WriteAllBytes(Path.Combine(folder,"top.png"),png);return data;
        }
        var document=new JsonObject{["eraSupported"]=0,["future_metadata"]="keep",["trees"]=new JsonArray(Tree(1,"pine1"),Tree(2,"pine2"),Tree(3,"bush1","bush"),Tree(4,"pine99"))};
        string catalogue=Path.Combine(root,"trees.json");File.WriteAllText(catalogue,document.ToJsonString());
        Check(library.Load().Count==3,"bushes excluded");Check(library.Families().Count==2,"only known native variants group");
        Check(library.Resolve("pine2")!.Id==2&&library.Resolve("pine2_2")!.Id==2,"exact variant resolution");
        byte[] original=File.ReadAllBytes(catalogue);var source=Directory.GetFiles(native).ToDictionary(p=>p,File.ReadAllBytes);
        var draft=library.Edit(library.Resolve("pine1")!);Check(draft.IsNew,"native edit copies");
        Check(File.ReadAllBytes(catalogue).SequenceEqual(original),"open/cancel no write");draft.Name="My pine";
        var saved=library.Save(draft);Check(saved.Id==5&&saved.Location=="local"&&saved.InternalName=="my_pine","fresh numeric and internal identity");
        var originalTree=library.Resolve("pine1")!;
        Check(originalTree.Location=="native"&&!originalTree.Data.ContainsKey("source"),"copy preserves the source tree's legacy metadata");
        Check(saved.Data["unknown"]!["keep"]!.GetValue<string>()=="unchanged"&&(string?)saved.Data["source"]=="Custom","copy preserves unknown metadata and records Custom as its source");
        Check(File.Exists(saved.ModelPath)&&File.Exists(saved.PreviewPath)&&File.Exists(saved.TopPreviewPath),"copied model/previews");
        string material=File.ReadAllText(saved.MaterialPath);Check(material.Contains("$TEXTURE_MTL 0 leaves.dds")&&material.Contains("$CUSTOM_TOKEN keep")&&material.Contains("; preserve comment"),"native texture localization retains directives/comments");
        Check(File.Exists(Path.Combine(saved.Folder,"pine_fall.mtl"))&&File.Exists(Path.Combine(saved.Folder,"leaves_winter.dds")),"seasonal material and texture copy");
        Check(File.Exists(Path.Combine(saved.Folder,"my_pine_diffuse_winter.dds")),"native billboard copied under new type name");
        Check(source.All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),"native assets unchanged");

        string[] SeedBillboards(TreeContentEntry entry){
            var paths=new List<string>();
            foreach(string folder in new[]{entry.Folder,cache})foreach(string suffix in new[]{"_diffuse.dds","_diffuse_winter.dds","_diffuse4_winter.dds","_alpha2_fall.dds","_bump_winter.dds"}){
                string path=Path.Combine(folder,entry.InternalName+suffix);File.WriteAllBytes(path,Dds(70,135,65));paths.Add(path);
            }
            foreach(string folder in new[]{entry.Folder,cache})foreach(string name in new[]{entry.InternalName+"_top.dds",entry.InternalName+"_light3.dds",entry.InternalName+"_diffuse_backup.dds","other_tree_diffuse.dds","authored.dds"})File.WriteAllBytes(Path.Combine(folder,name),Dds(75,140,70));
            return paths.ToArray();
        }
        Dictionary<string,byte[]> Preserved(TreeContentEntry entry)=>new[]{entry.PreviewPath,entry.TopPreviewPath}.Concat(new[]{entry.Folder,cache}.SelectMany(folder=>new[]{entry.InternalName+"_top.dds",entry.InternalName+"_light3.dds",entry.InternalName+"_diffuse_backup.dds","other_tree_diffuse.dds","authored.dds"}.Select(name=>Path.Combine(folder,name)))).ToDictionary(p=>p,File.ReadAllBytes);
        void CheckPreserved(Dictionary<string,byte[]> files,string label)=>Check(files.All(p=>File.Exists(p.Key)&&File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),label+" preserves authored previews, top/light inputs and unrelated owners");
        string[] generated=SeedBillboards(saved);var preserved=Preserved(saved);
        var local=library.Edit(saved);Check(!local.IsNew,"local edits in place");local.Name="Renamed tree";var renamed=library.Save(local);
        Check(renamed.Id==saved.Id&&renamed.InternalName==saved.InternalName&&renamed.Folder==saved.Folder,"local rename stable identity");
        Check(generated.All(File.Exists),"rename preserves generated billboards in both locations");CheckPreserved(preserved,"rename");
        var unchanged=library.Edit(renamed);var noOp=Snapshot(root,cache);library.Save(unchanged);CheckSnapshot(noOp,root,cache,"unchanged save retains exact files");
        var conflict=library.Edit(renamed);File.AppendAllText(catalogue," ");Reject(()=>library.Save(conflict),"external catalogue edit");
        var changedAsset=library.Edit(library.Resolve(renamed.InternalName)!);byte[] modelBefore=File.ReadAllBytes(renamed.ModelPath);File.AppendAllText(renamed.ModelPath,"changed");Reject(()=>library.Save(changedAsset),"external asset edit");File.WriteAllBytes(renamed.ModelPath,modelBefore);

        var fresh=library.NewDraft();fresh.Name="Imported tree";library.ImportAsset(fresh,"model",Path.Combine(native,"pine2.nmf"));library.ImportAsset(fresh,"material",Path.Combine(native,"pine.mtl"));
        var imported=library.Save(fresh);Check(imported.Id==6&&File.Exists(imported.ModelPath)&&(string?)imported.Data["source"]=="Custom","create from valid chosen assets with Custom source");
        var legacy=library.EditShared(library.Resolve("pine99")!);
        legacy.Name="Renamed legacy pine";legacy.Data["source"]="Custom";
        var savedLegacy=library.Save(legacy);
        Check(savedLegacy.Name==legacy.Name&&!library.Resolve(savedLegacy.Reference)!.Data.ContainsKey("source"),"editing a legacy tree must leave its missing source untouched");
        var invalid=library.Edit(imported);invalid.Data["scale"]=new JsonArray(2,1);Reject(()=>library.Save(invalid),"invalid scale range");
        foreach(var (key,value) in new (string,JsonNode)[]{("billboard_variations",JsonValue.Create(2.5)!), ("billboard_variations",JsonValue.Create(6)!), ("color",new JsonArray(2,1)), ("color_variation",new JsonArray(1,1)), ("clip_offset_high",JsonValue.Create("NaN")!)}){
            var badRendering=library.Edit(imported);badRendering.Data[key]=value;var before=Snapshot(root,cache);
            Reject(()=>library.Save(badRendering),"invalid rendering field "+key);CheckSnapshot(before,root,cache,"invalid rendering field remains unpublished");
        }
        var rendering=library.Edit(imported);rendering.Data["color"]=new JsonArray(.8,1.3);rendering.Data["color_variation"]=new JsonArray(.9,1.1,.7);
        rendering.Data["billboard_variations"]=5;rendering.Data["clip_offset_high"]=-.15;rendering.Data["clip_offset_billboard"]=-.25;
        rendering.Data["optimization_clip_x"]=-.5;rendering.Data["optimization_clip_y"]=.75;rendering.Data["clip_offset_shot_diff"]=-.3;rendering.Data["clip_offset_shot_bump"]=-.4;
        var renderedSaved=library.Save(rendering);var reopenedRendering=library.Edit(library.Resolve(renderedSaved.Reference)!);
        foreach(string key in new[]{"color","color_variation","billboard_variations","clip_offset_high","clip_offset_billboard","optimization_clip_x","optimization_clip_y","clip_offset_shot_diff","clip_offset_shot_bump"})
            Check(JsonNode.DeepEquals(reopenedRendering.Data[key],rendering.Data[key]),"rendering field roundtrip: "+key);
        string imports=Path.Combine(output,"imports");Directory.CreateDirectory(imports);File.WriteAllBytes(Path.Combine(imports,"leaves.dds"),Dds(65,155,80));
        string twoSlotModel=Path.Combine(imports,"two_slots.nmf"),changedModel=Path.Combine(imports,"changed.nmf");File.WriteAllBytes(twoSlotModel,Mesh(2,1));File.WriteAllBytes(changedModel,Mesh(4));
        string oneMaterial="$SUBMATERIAL leaves\n$TEXTURE_MTL 0 leaves.dds\n",twoMaterials=oneMaterial+"$SUBMATERIAL bark\n$TEXTURE_MTL 0 leaves.dds\n";
        string replacementMaterial=Path.Combine(imports,"replacement.mtl");Put(replacementMaterial,oneMaterial+"$DIFFUSECOLOR 0.7 0.8 0.6 1\n$END\n");
        void RejectUnpublished(Action action,string label){var before=Snapshot(root,cache);Reject(action,label);CheckSnapshot(before,root,cache,label+" changed published files");}
        TreeContentDraft ImportDraft(){var d=library.NewDraft();d.Name="Validation candidate";library.ImportAsset(d,"model",Path.Combine(native,"pine1.nmf"));library.ImportAsset(d,"material",Path.Combine(native,"pine.mtl"));return d;}
        string badModel=Path.Combine(imports,"broken.nmf");Put(badModel,"test mesh");
        RejectUnpublished(()=>{var d=ImportDraft();library.ImportAsset(d,"model",badModel);library.Save(d);},"malformed NMF");
        string badTexture=Path.Combine(imports,"broken.dds"),badMaterial=Path.Combine(imports,"broken.mtl");Put(badTexture,"test texture");Put(badMaterial,"$SUBMATERIAL leaves\n$TEXTURE_MTL 0 broken.dds\n$END\n");
        RejectUnpublished(()=>{var d=ImportDraft();library.ImportAsset(d,"material",badMaterial);library.Save(d);},"malformed DDS");
        byte[] truncated=Dds(1,2,3)[..128];File.WriteAllBytes(Path.Combine(imports,"truncated.dds"),truncated);Put(Path.Combine(imports,"truncated.mtl"),"$SUBMATERIAL leaves\n$TEXTURE_MTL 0 truncated.dds\n$END\n");
        RejectUnpublished(()=>{var d=ImportDraft();library.ImportAsset(d,"material",Path.Combine(imports,"truncated.mtl"));library.Save(d);},"truncated DDS payload");
        RejectUnpublished(()=>{var d=ImportDraft();library.ImportAsset(d,"model",twoSlotModel);library.Save(d);},"model material index lacks base submaterial");
        string complete=Path.Combine(imports,"complete.mtl");Put(complete,twoMaterials+"$END\n");
        foreach(string missing in new[]{"material_fall","material_winter"})RejectUnpublished(()=>{
            var d=ImportDraft();library.ImportAsset(d,"model",twoSlotModel);library.ImportAsset(d,"material",complete);d.Seasonal=true;
            library.ImportAsset(d,"material_fall",missing=="material_fall"?replacementMaterial:complete);library.ImportAsset(d,"material_winter",missing=="material_winter"?replacementMaterial:complete);library.Save(d);
        },missing+" lacks model submaterial");
        string afterEnd=Path.Combine(imports,"after_end.mtl");Put(afterEnd,oneMaterial+"$END\n$SUBMATERIAL bark\n$TEXTURE_MTL 0 leaves.dds\n$END\n");
        RejectUnpublished(()=>{var d=ImportDraft();library.ImportAsset(d,"model",twoSlotModel);library.ImportAsset(d,"material",afterEnd);library.Save(d);},"submaterial after first END does not satisfy model");
        foreach(var (name,text) in new[]{("cube",oneMaterial+"$TEXTURECUBE 3 leaves.dds\n$END\n"),("inline","$SUBMATERIAL leaves $TEXTURE_MTL 0 leaves.dds\n$TEXTURE_MTL 0 leaves.dds\n$END\n")}){
            string path=Path.Combine(imports,name+".mtl");Put(path,text);RejectUnpublished(()=>{var d=ImportDraft();library.ImportAsset(d,"material",path);library.Save(d);},"unsupported "+name+" dependency form");
        }
        string ignoredTail=Path.Combine(imports,"ignored_tail.mtl");Put(ignoredTail,oneMaterial+"$END\n$SUBMATERIAL ignored\n$TEXTURE_MTL 0 absent_after_end.dds\n");
        var tail=ImportDraft();library.ImportAsset(tail,"material",ignoredTail);var tailSaved=library.Save(tail);Check(File.ReadAllText(tailSaved.MaterialPath).Contains("absent_after_end.dds"),"ignored material tail preserved without requiring inactive dependency");

        TreeContentEntry current=library.Resolve(renamed.InternalName)!;
        var seasonDraft=library.Edit(current);
        string previousFall=seasonDraft.Assets["material_fall"];
        int snapshotCount=seasonDraft.OriginalAssets.Count;
        Reject(()=>library.ImportSeasonMaterial(seasonDraft,"material_fall",badMaterial),"invalid texture edit");
        Check(seasonDraft.Assets["material_fall"]==previousFall&&seasonDraft.OriginalAssets.Count==snapshotCount&&seasonDraft.EditedMaterials.Count==0,
            "an invalid texture edit left changes in the draft");
        string seasonEdit=Path.Combine(imports,"season_edit.mtl"),bump=Path.Combine(imports,"original_bump.dds");
        File.Copy(Path.Combine(current.Folder,"leaves.dds"),bump);
        Put(seasonEdit,oneMaterial+"$TEXTURE_NOMIP_MTL 1 original_bump.dds\n$END\n");
        var incomplete=ImportDraft();incomplete.Seasonal=true;
        library.ImportSeasonMaterial(incomplete,"material",seasonEdit);
        var missingSeasons=library.RequiredAssetIssues(incomplete);
        Check(incomplete.Assets["material"]==Path.GetFullPath(seasonEdit)&&missingSeasons.Keys.ToHashSet()
            .SetEquals(["material_fall","material_winter"]),"Grow can be edited before Fall and Winter are assigned. Remaining issues: "+
            string.Join(", ",missingSeasons.Select(pair=>pair.Key+" "+pair.Value)));
        var beforeEdit=Snapshot(root,cache);
        library.ImportSeasonMaterial(seasonDraft,"material_fall",seasonEdit);
        CheckSnapshot(beforeEdit,root,cache,"opening and accepting a texture edit published files before Save");
        using(var locked=new FileStream(catalogue,FileMode.Open,FileAccess.Read,FileShare.Read))
            Reject(()=>library.Save(seasonDraft),"failed season material publication",accessDenied:true);
        CheckSnapshot(beforeEdit,root,cache,"failed season material transaction changed the catalogue, assets or billboards");
        var previousData=current.Data.DeepClone().AsObject();
        var filesBefore=Directory.GetFiles(current.Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        current=library.Save(seasonDraft);
        var editedSeason=library.Edit(library.Resolve(current.Reference)!);
        var fallPath=editedSeason.Assets["material_fall"];
        var newFiles=Directory.GetFiles(current.Folder).Where(p=>!filesBefore.Contains(p)).ToArray();
        previousData["seasons"]!["material_fall"]=current.Data["seasons"]!["material_fall"]!.DeepClone();
        Check(JsonNode.DeepEquals(previousData,current.Data)&&fallPath!=previousFall&&newFiles.Length==2&&newFiles.Contains(fallPath),
            "local texture edit must publish only its season MTL and new DDS, preserving every other catalogue field");
        string editedText=File.ReadAllText(fallPath);
        var textures=CatalogueMaterialTuning.TextureLine.Matches(editedText).ToArray();
        Check(textures.Length==2&&textures[1].Groups["slot"].Value=="1"&&textures[1].Groups["kind"].Value.Contains("NOMIP")&&
            File.ReadAllBytes(Path.Combine(current.Folder,textures[0].Groups["file"].Value)).SequenceEqual(File.ReadAllBytes(Path.Combine(imports,"leaves.dds")))&&
            filesBefore.Contains(Path.Combine(current.Folder,textures[1].Groups["file"].Value)),
            "the edited diffuse or the reused slot 1 bump texture did not reopen correctly");
        Check(generated.All(path=>!File.Exists(path)),"texture edit retained outdated tree billboards");
        void ChangeAppearance(Action<TreeContentDraft> change,string label){
            string[] stale=SeedBillboards(current);var keep=Preserved(current);var d=library.Edit(current);change(d);current=library.Save(d);
            Check(stale.All(path=>!File.Exists(path)),label+" invalidates owned and cached generated billboards");CheckPreserved(keep,label);
        }
        ChangeAppearance(d=>library.ImportAsset(d,"model",changedModel),"model import");
        ChangeAppearance(d=>library.ImportAsset(d,"material",replacementMaterial),"material import");
        ChangeAppearance(d=>library.ImportAsset(d,"material_fall",replacementMaterial),"enabled seasonal material import");
        ChangeAppearance(d=>d.Seasonal=false,"seasonal mode change");
        ChangeAppearance(d=>d.Data["clip_offset_shot_diff"]=.55,"billboard capture threshold change");
        ChangeAppearance(d=>d.Data["billboard_variations"]=2,"billboard variation count change");
        SeedBillboards(current);var runtimeOnly=Snapshot(root,cache);var runtimeDraft=library.Edit(current);runtimeDraft.Data["wind_factor"]=.5;runtimeDraft.Data["scale"]=new JsonArray(.9,1.3);runtimeDraft.Data["color"]=new JsonArray(.9,1.1);current=library.Save(runtimeDraft);
        runtimeOnly.Remove(catalogue);var runtimeAfter=Snapshot(root,cache);runtimeAfter.Remove(catalogue);Check(Equal(runtimeOnly,runtimeAfter),"runtime scale, color and wind preserve billboards");

        SeedBillboards(current);var rollback=library.Edit(current);library.ImportAsset(rollback,"model",Path.Combine(native,"pine1.nmf"));var rollbackBefore=Snapshot(root,cache);
        using(var locked=new FileStream(catalogue,FileMode.Open,FileAccess.Read,FileShare.Read))Reject(()=>library.Save(rollback),"locked catalogue prevents transaction publication",accessDenied:true);
        CheckSnapshot(rollbackBefore,root,cache,"failed publication restores billboards and removes staged assets");
        var changedCopy=library.NewDraft(library.Resolve("pine1")!);changedCopy.Name="Different capture";changedCopy.Data["clip_offset_shot_bump"]=.6;var changedCopySaved=library.Save(changedCopy);
        Check(!File.Exists(Path.Combine(changedCopySaved.Folder,changedCopySaved.InternalName+"_diffuse_winter.dds")),"native copy with changed capture settings does not reuse stale billboard");
        Check(File.Exists(Path.Combine(changedCopySaved.Folder,changedCopySaved.InternalName+"_top.dds"))&&File.Exists(Path.Combine(changedCopySaved.Folder,changedCopySaved.InternalName+"_light.dds")),"changed native copy retains authored top and light inputs");
        // The editor UI tests reuse this catalogue's native entries after this suite.
        string nativeFixture=Path.Combine(output,"shared-native-edit");
        CopyTree(root,Path.Combine(nativeFixture,"WorldOverhaul/vfx/core/trees"));
        CopyTree(native,Path.Combine(nativeFixture,"media_soviet/trees"));
        var nativeLibrary=new TreeContentLibrary(Path.Combine(nativeFixture,"WorldOverhaul"));
        var nativeEntry=nativeLibrary.Resolve("pine1")!;
        var nativeEdit=nativeLibrary.EditShared(nativeEntry);
        nativeLibrary.ImportSeasonMaterial(nativeEdit,"material_fall",seasonEdit);
        var nativeSaved=nativeLibrary.Save(nativeEdit);
        var localized=nativeLibrary.EditShared(nativeLibrary.Resolve(nativeSaved.Reference)!);
        Check(!nativeSaved.IsNative&&nativeSaved.Reference==nativeEntry.Reference&&nativeSaved.PreviewPath==nativeEntry.PreviewPath&&
            nativeSaved.TopPreviewPath==nativeEntry.TopPreviewPath&&nativeSaved.Data["unknown"]!["keep"]!.GetValue<string>()=="unchanged",
            "shared native texture edit must retain identity, previews and metadata when localizing the billboard source");
        Check(File.ReadAllBytes(nativeSaved.ModelPath).SequenceEqual(File.ReadAllBytes(nativeEntry.ModelPath))&&
            File.ReadAllText(localized.Assets["material_winter"]).Contains("$CUSTOM_TOKEN keep")&&
            !File.Exists(Path.Combine(nativeSaved.Folder,nativeSaved.InternalName+"_diffuse_winter.dds"))&&
            File.Exists(Path.Combine(nativeSaved.Folder,nativeSaved.InternalName+"_light.dds")),
            "localization must preserve native geometry and seasonal tuning and omit the stale prepared billboard");
        Check(source.All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),"all edits preserve original native assets");
        Check(Parse(catalogue)["future_metadata"]!.GetValue<string>()=="keep"&&Parse(catalogue)["trees"]!.AsArray().OfType<JsonObject>().Any(n=>n["type"]!.GetValue<string>()=="bush"),"root and excluded entries preserved");
        Console.WriteLine("PASS trees: valid NMF/DDS copies, native grouping and identity, dependency/material validation, first-END boundary, seasonal coverage, targeted billboard invalidation and transactional rollback.");
    }
    internal static void RunCurrent(string runtime,string output)
    {
        string sourceRuntime=Path.GetFullPath(runtime),destination=Path.GetFullPath(output);
        string sourceTrees=Configuration.Within(sourceRuntime,"vfx/core/trees"),sourceNative=Path.Combine(Path.GetDirectoryName(sourceRuntime)!,"media_soviet/trees");
        if(Path.Exists(destination))throw new IOException("Use a new isolated current-tree test directory.");
        foreach(string source in new[]{sourceRuntime,sourceNative})if(destination.StartsWith(Path.GetFullPath(source)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Current-tree test output must be outside the source installation.");
        var sourceEntries=new TreeContentLibrary(sourceRuntime).Load();
        Check(sourceEntries.Count>0&&sourceEntries.Any(e=>e.IsNative)&&sourceEntries.Any(e=>!e.IsNative),"current fixture has native and local trees");
        var sourceBefore=Fingerprints(sourceTrees,sourceNative);
        string isolated=Path.Combine(destination,"WorldOverhaul"),trees=Path.Combine(isolated,"vfx/core/trees"),native=Path.Combine(destination,"media_soviet/trees");
        CopyTree(sourceTrees,trees);CopyTree(sourceNative,native);
        var nativeBefore=Fingerprints(native);int copied=0,renamed=0;
        try{
            var library=new TreeContentLibrary(isolated);var entries=library.Load();
            Check(entries.Select(e=>e.Reference).SequenceEqual(sourceEntries.Select(e=>e.Reference)),"isolated copy contains every current tree identity");
            foreach(var entry in entries){
                try{
                    if(entry.IsNative){
                        var draft=library.Edit(entry);draft.Name="Checked "+entry.InternalName;var saved=library.Save(draft);
                        Check(!saved.IsNative&&saved.Id!=entry.Id&&saved.InternalName!=entry.InternalName,"current native tree receives an independent identity: "+entry.Reference);
                        var reopened=library.Edit(library.Resolve(saved.Reference)!);
                        string owner=Path.GetFullPath(saved.Folder)+Path.DirectorySeparatorChar;
                        Check(reopened.OriginalAssets.Count>0&&reopened.OriginalAssets.Keys.All(path=>Path.GetFullPath(path).StartsWith(owner,StringComparison.OrdinalIgnoreCase)),"reopened current copy has complete owned dependencies: "+entry.Reference);
                        var beforeNoOp=Fingerprints(saved.Folder);byte[] catalogueBefore=File.ReadAllBytes(Path.Combine(trees,"trees.json"));
                        library.Save(reopened);
                        Check(Equal(beforeNoOp,Fingerprints(saved.Folder))&&File.ReadAllBytes(Path.Combine(trees,"trees.json")).SequenceEqual(catalogueBefore),"reopened current copy validates without writes: "+entry.Reference);
                        copied++;
                    }else{
                        // Retain the fixture's actual authored assets and billboard
                        // presence (currently no generated outputs for Berlin linden).
                        var before=Fingerprints(entry.Folder);var draft=library.Edit(entry);draft.Name=entry.Name+" checked";var saved=library.Save(draft);
                        Check(saved.Id==entry.Id&&saved.InternalName==entry.InternalName&&saved.Folder==entry.Folder,"current local rename retains identity: "+entry.Reference);
                        Check(Equal(before,Fingerprints(entry.Folder)),"current local rename preserves every existing asset: "+entry.Reference);
                        var reopened=library.Edit(library.Resolve(saved.Reference)!);byte[] catalogueBefore=File.ReadAllBytes(Path.Combine(trees,"trees.json"));library.Save(reopened);
                        Check(Equal(before,Fingerprints(entry.Folder))&&File.ReadAllBytes(Path.Combine(trees,"trees.json")).SequenceEqual(catalogueBefore),"reopened current local tree validates without writes: "+entry.Reference);
                        renamed++;
                    }
                    Console.WriteLine("PASS current tree "+entry.Reference+": "+(entry.IsNative?"copied, reopened and validated":"renamed, reopened and assets preserved"));
                }catch(Exception error){throw new IOException("Current tree compatibility failed for "+entry.Reference+" ("+entry.Location+").",error);}
            }
            Check(copied==sourceEntries.Count(e=>e.IsNative)&&renamed==sourceEntries.Count(e=>!e.IsNative),"every current native and local tree was validated");
            Check(library.Load().Count==entries.Count+copied,"current validation preserves original entries and adds only independent native copies");
        }finally{
            Check(Equal(sourceBefore,Fingerprints(sourceTrees,sourceNative)),"current source fixture trees and native media remain byte-identical");
            Check(Equal(nativeBefore,Fingerprints(native)),"current validation leaves isolated native media unchanged");
        }
        Console.WriteLine("PASS current trees: "+copied+" native copies and "+renamed+" local renames; all reopened dependencies validated in an isolated installation; source trees/media unchanged.");
    }
    static void CopyTree(string source,string destination)
    {
        Directory.CreateDirectory(destination);
        foreach(string directory in Directory.GetDirectories(source,"*",SearchOption.AllDirectories))Directory.CreateDirectory(Configuration.Within(destination,Path.GetRelativePath(source,directory)));
        foreach(string path in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){
            string relative=Path.GetRelativePath(source,path);
            File.Copy(Configuration.Within(source,relative),Configuration.Within(destination,relative));
        }
    }
    static Dictionary<string,string> Fingerprints(params string[] roots)
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string root in roots){
            foreach(string directory in Directory.GetDirectories(root,"*",SearchOption.AllDirectories))result[directory+Path.DirectorySeparatorChar]="directory";
            foreach(string path in Directory.GetFiles(root,"*",SearchOption.AllDirectories)){
                using var stream=File.OpenRead(Configuration.Within(root,Path.GetRelativePath(root,path)));
                result[path]=System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
            }
        }
        return result;
    }
    static byte[] Mesh(float width,int materialIndex=0)
    {
        Vector3[] positions=[new(-width/2,0,-1),new(width/2,0,-1),new(0,4,1)];
        var bounds=Bounds3.FromPoints(positions);var mesh=new SceneMesh("tree",positions,[Vector3.UnitY,Vector3.UnitY,Vector3.UnitY],null,null,[new(0,0),new(1,0),new(.5f,1)],[0,1,2],[new(0,3,materialIndex)],bounds);
        return NmfWriter.Write(new SceneModel("fromObj",materialIndex==0?["leaves"]:["leaves","bark"],[mesh],bounds));
    }
    static byte[] Dds(byte red,byte green,byte blue)
    {
        byte[] bytes=new byte[192];void U(int at,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at),value);
        U(0,0x20534444);U(4,124);U(8,0x100f);U(12,4);U(16,4);U(20,16);U(76,32);U(80,0x41);U(88,32);U(92,0xff);U(96,0xff00);U(100,0xff0000);U(104,0xff000000);U(108,0x1000);
        for(int i=128;i<bytes.Length;i+=4){bytes[i]=red;bytes[i+1]=green;bytes[i+2]=blue;bytes[i+3]=255;}return bytes;
    }
    static Dictionary<string,string> Snapshot(params string[] roots)
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string root in roots){foreach(string folder in Directory.GetDirectories(root,"*",SearchOption.AllDirectories))result[folder+Path.DirectorySeparatorChar]="directory";foreach(string file in Directory.GetFiles(root,"*",SearchOption.AllDirectories))result[file]=System.Convert.ToBase64String(File.ReadAllBytes(file));}return result;
    }
    static bool Equal(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.TryGetValue(p.Key,out string? value)&&value==p.Value);
    static void CheckSnapshot(Dictionary<string,string> before,string root,string cache,string message)=>Check(Equal(before,Snapshot(root,cache)),message);
    static JsonObject Defaults()=>new(){["scale"]=new JsonArray(.85,1.2),["mature_height_m"]=12,["color"]=new JsonArray(.95,1.15),["billboard_distance"]=200,["clip_offset_high"]=.25,["clip_offset_billboard"]=.7,["clip_offset_shot_diff"]=.42,["clip_offset_shot_bump"]=.42,["optimization_clip_x"]=1,["optimization_clip_y"]=1,["billboard_variations"]=1,["color_variation"]=new JsonArray(1,1,1),["wind_factor"]=.85};
    static JsonObject Parse(string path)=>JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    static void Check(bool condition,string message){if(!condition)throw new IOException("Tree test failed: "+message);}
    static void Reject(Action action,string message,bool accessDenied=false){try{action();}catch(Exception error)when(error is IOException or InvalidDataException || accessDenied && error is UnauthorizedAccessException){return;}throw new IOException("Expected rejection: "+message);}
}
