using System.Text;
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
        string file=Path.Combine(root,"config/infrastructure/rails/profiles/rail_classes.ini");File.WriteAllText(file,text,new UTF8Encoding(true));
        try {
            var library=new RailClassLibrary(root);var draft=library.Edit(entry);draft.Name="Custom display name";draft.Gauge=.76;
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
            int originalCount=profiles.Count;
            var fresh=library.NewDraft();
            fresh.Name="Extra rail";
            fresh.RequiredPhases=["SOVIET_CONSTRUCTION_RAILWAY_LAYING"];
            // Supply the class-local DDS and catalogue selections a player chooses for a blank class.
            foreach (string key in new[]{"RAIL_TEXTURE","BALLAST_MATERIAL","RAIL_MATERIAL","SLEEPER_MODEL","SLEEPER_MATERIAL","WIRE_MATERIAL","CATANARY_SET"})
                fresh.Settings[key]=profiles[0].Settings[key];
            library.SaveAsync(fresh).GetAwaiter().GetResult();
            Check(System.Text.RegularExpressions.Regex.IsMatch(fresh.Id,@"^EXTRA_RAIL_\d{3}$"),"generated identity");Check(library.Load().Count==originalCount+1&&File.ReadAllBytes(file).AsSpan().StartsWith(new byte[]{239,187,191}),"atomic save or BOM preservation");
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
}
