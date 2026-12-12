using System.Text;
using System.Text.Json.Nodes;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
namespace WorldOverhaul.Injector;
internal static class RailClassLibraryTests
{
    private static void Check(bool condition,string message){if(!condition)throw new Exception("Rail class editor: "+message);}
    private static void Reject(Action action,string message){try{action();}catch(InvalidDataException){return;}throw new Exception("Rail class editor accepted "+message);}
    internal static void Run(string? runtimeRoot=null)
    {
        DefinitionCatalogueCostTests.Run();
        string text="# retained header\r\n$RAIL_CLASS_PROFILE TEST\r\n# retained note\r\n$GAUGE 1.435\r\n$TRACK_WIDTH 3\r\n$MINIMUM_RADIUS 40\r\n$MAXIMUM_GRADE 8\r\n$VEHICLE_GROUP CONVENTIONAL\r\n$SERVICE_GROUP RAIL_SERVICE\r\n$PLACEMENT_MODE STANDARD\r\n$REQUIRED_PHASE SOVIET_CONSTRUCTION_RAILWAY_LAYING\r\n$RAIL_CLASS_PROFILE_ADD\r\n";
        text=text.Replace("$RAIL_CLASS_PROFILE_ADD", "$BALLAST_MATERIAL ballast_1\r\n$RAIL_TEXTURE rail.dds\r\n$MIN_BRIDGE_HEIGHT 3\r\n$ALLOW_SPLIT_AND_MERGE 1\r\n$FUTURE_SETTING keep_me\r\n$RAIL_CLASS_PROFILE_ADD");
        var entry=RailClassLibrary.Parse(text).Single();Check(entry.BridgeMinimumRadius==40&&entry.BridgeMaximumGrade==8,"bridge defaults");
        string root=Path.Combine(Path.GetTempPath(),"WorldOverhaul-RailClassTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,"config/infrastructure/rails/profiles"));
        string file=Path.GetFullPath(Path.Combine(root,"config/infrastructure/rails/profiles/rail_classes.ini"));File.WriteAllText(file,text,new UTF8Encoding(true));
        try {
            var library=new RailClassLibrary(root);var draft=library.Edit(entry);draft.Name="Custom display name";draft.Gauge=.76;
            CheckBasicDraft(library,file,text);
            string named=text.Replace("# retained note\r\n","# retained note\r\n# LAUNCHER_NAME: stale label\r\n$NAME \"Shared network\" # authored name note\r\n");
            var namedEntry=RailClassLibrary.Parse(named).Single();Check(namedEntry.Name=="Shared network","NAME must take precedence over legacy launcher metadata");
            var namedDraft=library.Edit(namedEntry);namedDraft.Gauge=.9;
            string namedExport=RailClassLibrary.Export(namedDraft,namedEntry.Id);
            Check(namedExport.Contains("$NAME \"Shared network\" # authored name note\r\n"),"Unrelated edit rewrote the authored label");
            namedDraft.Name="Renamed network";namedExport=RailClassLibrary.Export(namedDraft,namedEntry.Id);
            Check(SettingsTokens.Entries(namedExport,"NAME").Count==1&&RailClassLibrary.Parse(namedExport).Single().Name=="Renamed network"&&namedExport.Contains("# authored name note"),"NAME rename did not roundtrip once with its comment");
            var sameLabels=RailClassLibrary.Parse(named+named.Replace("$RAIL_CLASS_PROFILE TEST","$RAIL_CLASS_PROFILE SECOND"));
            Check(sameLabels.Count==2&&sameLabels.All(e=>e.Name=="Shared network")&&sameLabels.Select(e=>e.Id).Distinct().Count()==2,"Shared builder labels collapsed class identities");
            foreach(string suffix in new[]{"# authored note", "; authored note", "// authored note"}) {
                string withComment=named.Replace("\"Shared network\" # authored name note","\"Network #1; // local\" "+suffix);
                var commented=RailClassLibrary.Parse(withComment).Single();
                Check(commented.Name=="Network #1; // local","Comment markers inside a quoted NAME were lost");
                var commentDraft=library.Edit(commented);commentDraft.Name="Renamed #1; // local";
                string commentExport=RailClassLibrary.Export(commentDraft,commented.Id);
                Check(commentExport.Contains("$NAME \"Renamed #1; // local\" "+suffix)&&RailClassLibrary.Parse(commentExport).Single().Name==commentDraft.Name,"Inline NAME comment did not survive rename");
            }
            foreach(string badName in new[]{"", "\"\"", "\"   \"", "two words", "\"one\" \"two\""})
                Reject(()=>RailClassLibrary.Parse(text.Replace("$GAUGE","$NAME "+badName+"\r\n$GAUGE")),"malformed NAME "+badName);
            Reject(()=>RailClassLibrary.Parse(named.Replace("$GAUGE","$NAME duplicate\r\n$GAUGE")),"duplicate NAME");
            namedDraft.Name="bad\"label";Reject(()=>RailClassLibrary.Export(namedDraft,namedEntry.Id),"unrepresentable name quote");
            string exported=RailClassLibrary.Export(draft,entry.Id);var edited=RailClassLibrary.Parse(exported).Single();Check(edited.Id=="TEST"&&edited.Name==draft.Name&&edited.Gauge==.76,"edit round trip");Check(exported.Contains("# retained header\r\n")&&exported.Contains("# retained note\r\n"),"comment preservation");Check(!edited.IsCustom,"native status preservation");
            Check(exported.Contains("$NAME \"Custom display name\"")&&!exported.Contains("# LAUNCHER_NAME:"),"Legacy profile did not export the supported NAME token");
            var copy=library.CopyDraft(entry);Check(copy.Id==""&&copy.IsCustom&&copy.Existing==null,"copy remains unsaved");var copied=RailClassLibrary.Parse(RailClassLibrary.Export(copy,"TEST_COPY_123"));Check(copied.Count==2&&copied[1].IsCustom&&copied[0].Block==entry.Block,"copy preserves original block");
            Check(copied[1].Settings.GetValueOrDefault("BALLAST_MATERIAL")=="ballast_1" && copied[1].Block.Contains("$FUTURE_SETTING keep_me"),
                "copy must preserve the selected profile's assets and unknown directives");
            var newDraft=library.NewDraft();
            Check(newDraft.Settings.Count==0 && newDraft.Block.Length==0 && newDraft.RequiredPhases.Count==0 && newDraft.Gauge==1.435,
                "blank rail class must start with intrinsic dimensions and no template settings or phases");
            Check(RailClassLibrary.Parse(RailClassLibrary.ExportPreview(newDraft,"PREVIEW")).Count==2,
                "blank draft did not export a detached preview profile");
            CheckAssetDraft(entry,Path.Combine(root,"asset-draft"));
            draft.Settings["MIN_BRIDGE_HEIGHT"]="7";draft.Settings.Remove("ALLOW_SPLIT_AND_MERGE");
            var settingsExport=RailClassLibrary.Export(draft,entry.Id);Check(settingsExport.Contains("$MIN_BRIDGE_HEIGHT 7")&&!settingsExport.Contains("$ALLOW_SPLIT_AND_MERGE")&&settingsExport.Contains("$FUTURE_SETTING keep_me"),"new settings edits and unknown-token preservation");
            draft.VehicleGroup="CONVENTIONAL METRO";draft.ServiceGroup="RAIL_SERVICE MAINTENANCE";
            draft.Settings["COMPATIBLE_CONNECTION"]="RAIL METRO";draft.Settings["CATANARY_SET"]="rail_catenary_native_3";
            draft.RequiredPhases.Add("SOVIET_CONSTRUCTION_WIRE_LAYING");
            var multi=RailClassLibrary.Parse(RailClassLibrary.Export(draft,entry.Id)).Single();
            Check(multi.VehicleGroup=="CONVENTIONAL METRO"&&multi.ServiceGroup=="RAIL_SERVICE MAINTENANCE"&&multi.Settings["COMPATIBLE_CONNECTION"]=="RAIL METRO"&&multi.Settings["CATANARY_SET"]=="rail_catenary_native_3"&&multi.RequiredPhases.Count==2,"multi-value compatibility and repeated phases round trip");
            draft.VehicleGroup="CONVENTIONAL conventional";Reject(()=>RailClassLibrary.Validate(draft),"duplicate vehicle groups");draft.VehicleGroup="CONVENTIONAL METRO";            draft.Settings["MIN_BRIDGE_HEIGHT"]="NaN";Reject(()=>RailClassLibrary.Validate(draft),"non-finite geometry");draft.Settings["MIN_BRIDGE_HEIGHT"]="7";
            draft.Gauge=double.NaN;Reject(()=>RailClassLibrary.Validate(draft),"non-finite gauge");draft.Gauge=1;draft.RequiredPhases.Add(draft.RequiredPhases[0]);Reject(()=>RailClassLibrary.Validate(draft),"duplicate phases");draft.RequiredPhases.Clear();RailClassLibrary.Validate(draft);
            File.AppendAllText(file,"# external edit\r\n");try{library.SaveAsync(draft).GetAwaiter().GetResult();throw new Exception("External edit not rejected");}catch(IOException){}
            Check(File.ReadAllText(file).EndsWith("# external edit\r\n"),"external changes overwritten");
            if(runtimeRoot==null)return; // The standalone suite has no installed catalogue dependency.
            var actual=new RailClassLibrary(runtimeRoot);
            foreach(string selector in new[]{"BALLAST_MATERIAL","RAIL_MATERIAL","SLEEPER_MODEL","SLEEPER_MATERIAL","WIRE_MATERIAL","CATANARY_SET"})
                Check(actual.Choices(selector).Count>0,"empty current catalogue selector "+selector);
            foreach(var selection in new[]{("heating","HEATING_MODEL"),("electricity","ELECTRICITY_MODEL"),("fences","FENCE_MODEL"),("conveyors","CONVEYOR_MODEL"),("industrial_pipes","INDUSTRIAL_PIPE_MODEL"),("factory_connections","FACTORY_CONNECTION_MODEL"),("roads","SURFACE"),("roads","BARRIER_MODEL"),("roads","PROP_MODEL"),("roads","LIGHT_MODEL"),("rails","CATANARY_SET")})
                Check(DefinitionCatalogueReferences.Read(runtimeRoot,selection.Item1,selection.Item2).Count>0,"empty definition selector "+selection.Item2);
            foreach(string kind in new[]{"water","sewage"})foreach(var selection in DefinitionCatalogueReferences.Read(runtimeRoot,"pipes","PRIMARY_MODEL",kind))
                Check(selection.Id.StartsWith(kind+"_",StringComparison.Ordinal),"plumbing crossed network category");            // Save validation uses a complete copied current profile and its real catalogue assets.
            // The synthetic unknown-token fixture above is exclusively a managed rendering test.
            void CopyTree(string relative) {
                string source=Configuration.Within(runtimeRoot,relative),destination=Path.Combine(root,relative);
                foreach(string sourceFile in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories)) {
                    string target=Path.Combine(destination,Path.GetRelativePath(source,sourceFile));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(sourceFile,target,true);
                }
            }
            CopyTree("config/infrastructure/rails/profiles");
            CopyTree("vfx/infrastructure/content/rails");
            CopyTree("vfx/infrastructure/content/poles");
            CopyTree("vfx/infrastructure/content/rail_signals");
            Directory.CreateDirectory(Path.Combine(root,"config/core"));
            foreach(string coreFile in new[]{"vehicle_skills.ini","construction_phases.ini","construction_routines.ini","native_vehicle_skills.ini","native_construction_phases.ini"}) {
                string sourceFile=Path.Combine(runtimeRoot,"config/core",coreFile);
                if(File.Exists(sourceFile))File.Copy(sourceFile,Path.Combine(root,"config/core",coreFile),true);
            }
            foreach(string metadata in new[]{"config/launcher/settings.ini","configuration.ini",ExperimentalPackages.FileName})
                if(File.Exists(Path.Combine(runtimeRoot,metadata))) {
                    string target=Path.Combine(root,metadata);Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(Path.Combine(runtimeRoot,metadata),target,true);
                }
            File.WriteAllText(file,File.ReadAllText(file),new UTF8Encoding(true));
            var profiles=library.Load();
            foreach(var profile in profiles)
            {
                using var unchanged=library.EditBasic(profile);
                Check(RailClassLibrary.BasicProfileText(unchanged)==profile.Block,
                    "unchanged basic preview changed "+profile.Id);
            }
            using(var basic=library.EditBasic(profiles[0]))
            {
                var untouched=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
                    .Where(other=>other!=file).ToDictionary(other=>other,File.ReadAllBytes);
                basic.Name="Edited basic profile";
                string originalDds=basic.Settings["RAIL_TEXTURE"];
                string nextDds=library.Choices("RAIL_TEXTURE").First(texture=>texture!=originalDds);
                string basicSignal=library.Choices("SIGNAL_MODEL").First(reference=>reference!=basic.Settings.GetValueOrDefault("SIGNAL_MODEL"));
                basic.Settings["SIGNAL_MODEL"]=basicSignal;
                basic.Settings["RAIL_TEXTURE"]="missing_basic_editor_test.dds";
                byte[] originalBytes=File.ReadAllBytes(file);
                Reject(()=>library.SaveBasicAsync(basic).GetAwaiter().GetResult(),"missing profile DDS");
                basic.Settings["RAIL_TEXTURE"]=nextDds;
                basic.Settings["BALLAST_MATERIAL"]="missing_basic_editor_test";
                Reject(()=>library.SaveBasicAsync(basic).GetAwaiter().GetResult(),"missing catalogue reference");
                Check(File.ReadAllBytes(file).SequenceEqual(originalBytes),"rejected reference changed the profile catalogue");
                basic.Settings["BALLAST_MATERIAL"]=profiles[0].Settings["BALLAST_MATERIAL"];
                basic.Settings["WIRE_MATERIAL"]="missing_basic_editor_test";
                Reject(()=>library.SaveBasicAsync(basic).GetAwaiter().GetResult(),"missing wire material");
                basic.Settings["WIRE_MATERIAL"]=profiles[0].Settings["WIRE_MATERIAL"];
                basic.Settings["INITIAL_CURVE_RADIUS"]="60";
                basic.Settings["MAXIMUM_SELECTABLE_RADIUS"]="2700";
                double oldSpeed=double.Parse(basic.Settings.GetValueOrDefault("MAX_TRACK_SPEED","100"),System.Globalization.CultureInfo.InvariantCulture);
                basic.Settings["MAX_TRACK_SPEED"]=(oldSpeed+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                string expected=profiles[0].Snapshot.Replace(profiles[0].Block,RailClassLibrary.BasicProfileText(basic));
                library.SaveBasicAsync(basic).GetAwaiter().GetResult();
                var reopened=library.Load()[0];
                Check(File.ReadAllBytes(file).SequenceEqual(new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(expected))) &&
                    reopened.Name==profiles[0].Name && reopened.Settings["RAIL_TEXTURE"]==nextDds && reopened.Settings["SIGNAL_MODEL"]==basicSignal &&
                    reopened.Settings["INITIAL_CURVE_RADIUS"]=="60" && reopened.Settings["MAXIMUM_SELECTABLE_RADIUS"]=="2700",
                    "basic profile save and byte preservation");
                using var inherited=library.EditBasic(reopened);
                inherited.Settings.Remove("SIGNAL_MODEL");
                library.SaveBasicAsync(inherited).GetAwaiter().GetResult();
                Check(!library.Load()[0].Settings.ContainsKey("SIGNAL_MODEL"),"inherited signal override remained after save");
                var extra=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories).Except(untouched.Keys.Append(file)).ToArray();
                var changed=untouched.Where(pair=>!File.Exists(pair.Key) || !File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)).Select(pair=>pair.Key).ToArray();
                Check(extra.Length==0 && changed.Length==0,
                    "basic Save created or changed files outside the selected profile catalogue: "+string.Join(", ",extra.Concat(changed)));
                File.WriteAllText(file,profiles[0].Snapshot,new UTF8Encoding(true));
            }
            int originalCount=profiles.Count;
            var fresh=library.NewDraft();
            fresh.Name="Extra rail";
            fresh.RequiredPhases=["SOVIET_CONSTRUCTION_RAILWAY_LAYING"];
            // Supply the class-local DDS and catalogue selections a player chooses for a blank class.
            foreach (string key in new[]{"RAIL_TEXTURE","BALLAST_MATERIAL","RAIL_MATERIAL","SLEEPER_MODEL","SLEEPER_MATERIAL","WIRE_MATERIAL","CATANARY_SET"})
                fresh.Settings[key]=profiles[0].Settings[key];
            library.SaveAsync(fresh).GetAwaiter().GetResult();
            Check(System.Text.RegularExpressions.Regex.IsMatch(fresh.Id,@"^EXTRA_RAIL_\d{3}$"),"generated identity");Check(library.Load().Count==originalCount+1&&File.ReadAllBytes(file).AsSpan().StartsWith(new byte[]{239,187,191}),"atomic save or BOM preservation");
            var signal = fresh.Assets.Targets("SIGNAL_MODEL", "", "old").First();
            fresh.Assets.UpdateMetadata(signal,new() { ["glow"]=6.5 });
            var ballast = fresh.Assets.Targets("BALLAST_MATERIAL",fresh.Settings["BALLAST_MATERIAL"],"default").Single();
            string ballastText = RoadContentLibrary.ReadAuthoredMaterial(ballast.MaterialPath!);
            var diffuse = CatalogueMaterialTuning.TextureLine.Matches(ballastText).First(match=>match.Groups["slot"].Value=="0");
            string diffusePath = CatalogueMaterialTuning.TexturePath(diffuse,ballast.MaterialPath!,Path.Combine(root,"media_soviet"));
            fresh.Assets.ReplaceTexture(ballast,CatalogueMaterialBlocks.Read(ballastText).Keys.First(),SurfaceTextureKind.Diffuse,diffusePath);
            var tram = fresh.Assets.Targets("TRAM_POLES","","late").Single();
            fresh.Assets.UpdateMetadata(tram,new() { ["wire_height"]=7.25 });
            library.SaveAsync(fresh).GetAwaiter().GetResult();
            using var reopenedAssets = library.Edit(library.Load().Single(e=>e.Id==fresh.Id));
            string customSignal = reopenedAssets.Settings["SIGNAL_MODEL"];
            Check(customSignal!=signal.Reference &&
                reopenedAssets.Assets.Targets("SIGNAL_MODEL",customSignal,"old").First().Metadata["glow"]!.GetValue<double>()==6.5 &&
                reopenedAssets.Assets.Targets("SIGNAL_MODEL",signal.Reference,"old").First().Metadata["glow"]!.GetValue<double>()!=6.5,
                "native-validated signal edit did not reopen as an isolated class override");
            Check(reopenedAssets.Settings["BALLAST_MATERIAL"]!=ballast.Reference &&
                File.ReadAllText(reopenedAssets.Assets.Targets("BALLAST_MATERIAL",ballast.Reference,"default").Single().MaterialPath!)==ballastText,
                "native-validated ballast edit changed the original material");
            Check(!reopenedAssets.Settings.ContainsKey("TRAM_POLES") &&
                reopenedAssets.Assets.Targets("TRAM_POLES",tram.Reference,"late").Single().Metadata["wire_height"]!.GetValue<double>()==7.25 &&
                reopenedAssets.Assets.Targets("TRAM_POLES",tram.Reference,"mid").Single().Metadata["wire_height"]!.GetValue<double>()!=7.25,
                "tram edit affected the class or another era");
            fresh.Name="Renamed rail";library.SaveAsync(fresh).GetAwaiter().GetResult();Check(library.Load().Count==originalCount+1&&library.Load().Single(e=>e.Id==fresh.Id).Name=="Renamed rail","repeat save changed identity or duplicated entry");
            foreach(string suffix in new[]{"# authored note", "; authored note", "// authored note"}) {
                var saved=library.Load().Single(e=>e.Id==fresh.Id);
                string namedBlock=SettingsTokens.Set(saved.Block,"NAME","\"Network #1; // local\"");
                namedBlock=namedBlock.Replace("$NAME \"Network #1; // local\"","$NAME \"Network #1; // local\" "+suffix);
                File.WriteAllText(file,saved.Snapshot.Replace(saved.Block,namedBlock),new UTF8Encoding(true));
                var commentedDraft=library.Edit(library.Load().Single(e=>e.Id==fresh.Id));
                commentedDraft.Name="Renamed #1; // local";
                library.SaveAsync(commentedDraft).GetAwaiter().GetResult();
                var reopened=library.Load().Single(e=>e.Id==fresh.Id);
                Check(reopened.Name==commentedDraft.Name&&reopened.Block.Contains(suffix),"Native-validated NAME save/reopen lost its quoted label or inline comment");
            }
            var invalid=library.Edit(library.Load().First());invalid.RequiredPhases=["MISSING_PHASE"];Reject(()=>library.SaveAsync(invalid).GetAwaiter().GetResult(),"missing Core phase");
        }finally {Directory.Delete(root,true);}
    }

    private static void CheckBasicDraft(RailClassLibrary library,string file,string text)
    {
        string selected=text.Replace("$GAUGE 1.435\r\n","\t$GAUGE\t1.435  ; keep gauge\n")
            .Replace("$RAIL_TEXTURE rail.dds","$RAIL_TEXTURE rail.dds\r\n$WIRE_MATERIAL original_wire # retain\r\n$BADGE test.png\r\n$TUTORIAL_NAME intro")
            .Replace("$ALLOW_SPLIT_AND_MERGE 1", "$ALLOW_SPLIT_AND_MERGE 1\r\n$BRIDGE_BUILDING_SIDE_CLEARANCE 1.50 # keep\r\n$BRIDGE_CAN_CROSS_BUILDINGS 0")
            .Replace("$MIN_BRIDGE_HEIGHT 3\r\n","$MIN_BRIDGE_HEIGHT 3.000\t// keep clearance\r\n")
            .Replace("# retained note\r\n","# retained note\r\n$NAME \"Rail #1\" # name note\n")
            .Replace("$FUTURE_SETTING keep_me\r\n","$MAX_TRACK_SPEED 120\n$CONSTRUCTION_WITHOUT_TRACK_BUILDER 0\r\n\t$SIGNAL_MODEL native_2  # signal note\n$FUTURE_SETTING keep_me\r\n");
        string combined=selected+text.Replace("$RAIL_CLASS_PROFILE TEST","$RAIL_CLASS_PROFILE SECOND").TrimEnd('\r','\n');
        File.WriteAllText(file,combined,new UTF8Encoding(true));
        using var draft=library.EditBasic(library.Load()[0]);
        byte[] source=File.ReadAllBytes(file);
        Check(draft.Assets==null && draft.Settings["MAX_TRACK_SPEED"]=="120",
            "basic draft created asset editing state or omitted an authored speed");
        Check(RailClassLibrary.BasicProfileText(draft)==draft.Block,"basic unchanged draft rewrote the profile");
        library.SaveBasicAsync(draft).GetAwaiter().GetResult();
        Check(source.SequenceEqual(File.ReadAllBytes(file)),"basic unchanged save rewrote the catalogue");

        draft.Id="SECOND";
        draft.Name="Rail #2; // local";
        draft.Gauge=.760;
        draft.TrackWidth=5;
        draft.MinimumRadius=45;
        draft.VehicleGroup="ALTERED";
        draft.RequiredPhases.Clear();
        draft.Settings["CONSTRUCTION_WITHOUT_TRACK_BUILDER"]="1";
        draft.Settings["ALLOW_SPLIT_AND_MERGE"]="0";
        draft.Settings["BRIDGE_BUILDING_SIDE_CLEARANCE"]="3";
        draft.Settings["BRIDGE_CAN_CROSS_BUILDINGS"]="1";
        draft.Settings["BADGE"]="disallowed_edit.png";
        draft.Settings["TUTORIAL_NAME"]="disallowed_edit";
        draft.Settings["WIRE_MATERIAL"]="existing_wire";
        draft.Settings["BALLAST_MATERIAL"]="existing_ballast-2";
        draft.Settings["SLEEPER_MATERIAL"]="existing_sleeper";
        draft.Settings.Remove("SIGNAL_MODEL");
        draft.Settings["MIN_BRIDGE_HEIGHT"]="3";
        draft.Settings["SIGNAL_POST_LATERAL"]="2.25";
        string expected=draft.Block.Replace("$MINIMUM_RADIUS 40","$MINIMUM_RADIUS 45")
            .Replace("$WIRE_MATERIAL original_wire","$WIRE_MATERIAL existing_wire")
            .Replace("$BRIDGE_CAN_CROSS_BUILDINGS 0","$BRIDGE_CAN_CROSS_BUILDINGS 1")
            .Replace("$BALLAST_MATERIAL ballast_1","$BALLAST_MATERIAL existing_ballast-2")
            .Replace("\t$SIGNAL_MODEL native_2  # signal note","\t  # signal note")
            .Replace("$RAIL_CLASS_PROFILE_ADD","$SIGNAL_POST_LATERAL 2.25\r\n$SLEEPER_MATERIAL existing_sleeper\r\n$RAIL_CLASS_PROFILE_ADD");
        Check(RailClassLibrary.BasicProfileText(draft)==expected && source.SequenceEqual(File.ReadAllBytes(file)),
            "basic draft changed formatting, altered unsupported fields or wrote its preview");
        draft.Settings["INITIAL_CURVE_RADIUS"]="0";
        Reject(()=>RailClassLibrary.BasicProfileText(draft),"zero initial radius");
        draft.Settings["INITIAL_CURVE_RADIUS"]="2501";
        Reject(()=>RailClassLibrary.BasicProfileText(draft),"initial radius above the default maximum");
        draft.Settings["INITIAL_CURVE_RADIUS"]="40";
        draft.Settings["MAXIMUM_SELECTABLE_RADIUS"]="42";
        Reject(()=>RailClassLibrary.BasicProfileText(draft),"maximum selectable radius below the class minimum");
        draft.Settings.Remove("INITIAL_CURVE_RADIUS");
        draft.Settings.Remove("MAXIMUM_SELECTABLE_RADIUS");
        draft.Settings["RAIL_TEXTURE"]="../rail.dds";
        Reject(()=>RailClassLibrary.BasicProfileText(draft),"profile DDS path traversal");
        draft.Settings["RAIL_TEXTURE"]="rail.dds";
        draft.Settings["CATANARY_SET"]="native_2 # comment injection";
        Reject(()=>RailClassLibrary.BasicProfileText(draft),"catalogue reference containing a comment");
        draft.Settings.Remove("CATANARY_SET");
        draft.Settings["SIGNAL_POST_LATERAL"]="-1";
        Reject(()=>RailClassLibrary.BasicProfileText(draft),"negative signal post offset");
        draft.Settings["SIGNAL_POST_LATERAL"]="";
        draft.Settings["CATENARY_OFFSET"]="-1.5";
        Check(RailClassLibrary.BasicProfileText(draft).Contains("$CATENARY_OFFSET -1.5\r\n") &&
            !RailClassLibrary.BasicProfileText(draft).Contains("$SIGNAL_POST_LATERAL"),
            "signed catenary offset or missing optional value");
        draft.Settings["MAX_TRACK_SPEED"]="";
        Reject(()=>RailClassLibrary.BasicProfileText(draft),"empty authored track speed");
        draft.Settings["MAX_TRACK_SPEED"]="120";
        File.WriteAllText(file,combined,new UTF8Encoding(false));
        try
        {
            library.SaveBasicAsync(draft).GetAwaiter().GetResult();
            throw new Exception("Basic Save did not reject the changed catalogue encoding.");
        }
        catch(IOException){}
        Check(File.ReadAllBytes(file).SequenceEqual(Encoding.UTF8.GetBytes(combined)),
            "basic Save replaced a concurrently changed catalogue");
        File.WriteAllText(file,text,new UTF8Encoding(true));
    }

    private static void CheckAssetDraft(RailClassEntry entry, string root)
    {
        string rails = Path.Combine(root,"vfx/infrastructure/content/rails");
        string asset = Path.Combine(rails,"ballast_material_1");
        Directory.CreateDirectory(asset);
        string document = Path.Combine(rails,"ballast.json");
        const string catalogue = """
            {"eraSupported":0,"fallback":"ballast_material_1","ballast":[
              {"id":1,"internal_name":"material","category":"ballast","type":"material","name":"Gravel",
               "asset_directory":"ballast_material_1","material":"ballast.mtl","textures":["old.dds"]}]}
            """;
        File.WriteAllText(document,catalogue,new UTF8Encoding(true));
        byte[] original = File.ReadAllBytes(document);
        string mtl = Path.Combine(asset,"ballast.mtl");
        const string material = "$SUBMATERIAL ballast\n$TEXTURE_MTL 0 old.dds\n$END\n";
        File.WriteAllText(mtl,material);
        string replacement = Path.Combine(root,"new texture.dds");
        byte[] makeTexture(byte color) => DdsWriter.EncodeDxt5(new RgbaImage(16,16,
            Enumerable.Repeat(color,16*16*4).ToArray()));
        File.WriteAllBytes(Path.Combine(asset,"old.dds"),makeTexture(80));
        File.WriteAllBytes(replacement,makeTexture(155));

        using var draft = new RailClassLibrary(root).Edit(entry);
        var assets = draft.Assets;
        var part = assets.Targets("BALLAST_MATERIAL","","default").Single();
        Reject(()=>assets.ReplaceTexture(part,"missing",SurfaceTextureKind.Diffuse,replacement),"unknown material block");
        Check(!assets.IsDirty,"invalid edit staged a catalogue item");
        assets.ReplaceTexture(part,"ballast",SurfaceTextureKind.Diffuse,replacement);
        string reference = draft.Settings["BALLAST_MATERIAL"];
        var edited = assets.Targets("BALLAST_MATERIAL",reference,"default").Single();
        string editedTexture = Path.Combine(Path.GetDirectoryName(edited.MaterialPath!)!,"new_texture.dds");
        Check(File.Exists(editedTexture) && File.ReadAllBytes(editedTexture).SequenceEqual(File.ReadAllBytes(replacement)) &&
            File.ReadAllText(edited.MaterialPath!).Contains("$TEXTURE_MTL 0 new_texture.dds"),"staged MTL lost its installed texture path");
        Check(File.ReadAllBytes(document).SequenceEqual(original) && File.ReadAllText(mtl)==material,
            "draft mutated a shared catalogue or asset");
        var preview = assets.PreviewFiles(Path.Combine(root,"preview")).Single();
        Check(preview.Source==Path.GetFullPath(document) && JsonNode.Parse(File.ReadAllText(preview.Draft))!["ballast"]!.AsArray().Count==2,
            "detached preview did not mirror the published catalogue");
        int rollbacks = 0;
        try
        {
            assets.Publish(()=>{},()=>throw new IOException("injected fixture save failure"),()=>rollbacks++);
            throw new Exception("Fixture save unexpectedly succeeded.");
        }
        catch(IOException error) when (error.Message.Contains("injected fixture save failure")) {}
        Check(rollbacks==1 && File.ReadAllBytes(document).SequenceEqual(original) &&
            !Directory.Exists(Path.Combine(rails,reference)) && assets.IsDirty,"failed publish did not roll back and retain the draft");
        assets.Publish(()=>{},()=>{},()=>throw new Exception("Unexpected rollback."));
        Check(!assets.IsDirty && File.ReadAllText(mtl)==material && Directory.Exists(Path.Combine(rails,reference)) &&
            File.ReadAllBytes(document).AsSpan().StartsWith(Encoding.UTF8.Preamble),"publish changed the shared material or catalogue encoding");
    }
}
