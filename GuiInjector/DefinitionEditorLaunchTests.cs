namespace WorldOverhaul.Injector;

internal static class DefinitionEditorLaunchTests
{
    internal static void Run()
    {
        string temp=Path.Combine(Path.GetTempPath(),"WorldOverhaul-editor-launch-"+Guid.NewGuid().ToString("N"));
        string game=Path.Combine(temp,"Game with spaces"),runtime=Path.Combine(game,"WorldOverhaul"),root=Path.GetFullPath(Path.Combine(runtime,"config/infrastructure"));
        Directory.CreateDirectory(root);
        string Definition(string relative,string text="$INTERNAL_NAME direct_test\n$NAME_STR \"Direct test road\"\n") {
            string path=Path.GetFullPath(Path.Combine(root,relative));Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,text);return path;
        }
        void Check(bool valid,string message){if(!valid)throw new IOException("Definition editor launch: "+message);}
        void Reject(string[] args,string message) {
            try {DefinitionEditorLaunch.Parse(args,temp);}catch(Exception ex) when(ex is IOException or InvalidDataException or ArgumentException){return;}
            throw new IOException("Definition editor launch accepted "+message);
        }
        try {
            string file=Definition("roads/native/test_road/definition.ini");
            string original=File.ReadAllText(file);
            Check(DefinitionEditorLaunch.Parse(["--game-root",game])==null,"ordinary startup changed");
            var launch=DefinitionEditorLaunch.Parse(["--edit-definition",file])!;
            Check(launch.GameRoot==game&&launch.Root==root&&launch.Family=="roads"&&launch.Source.Path==file&&launch.Source.Name=="Direct test road","absolute file inference");
            var relative=DefinitionEditorLaunch.Parse(["--edit-definition",Path.GetRelativePath(temp,file)],temp)!;
            Check(relative==launch,"relative current-directory path");
            foreach(string path in new[]{Path.GetRelativePath(game,file),Path.GetRelativePath(runtime,file),Path.GetRelativePath(root,file)})
                Check(DefinitionEditorLaunch.Parse(["--game-root",game,"--edit-definition",path],temp)==launch,"explicit-root relative path "+path);
            string rail=Definition("rails/custom/test_rail/definition.INI");
            Check(DefinitionEditorLaunch.Parse(["--edit-definition",rail])!.Family=="rails","other family or case-insensitive INI extension");
            string missing=Path.Combine(root,"roads/native/missing/definition.ini");
            Reject(["--edit-definition"],"missing argument");
            Reject(["--edit-definition","--game-root",game],"option as argument");
            Reject(["--edit-definition",file,"--edit-definition",file],"duplicate edit flag");
            Reject(["--edit-definition",file,"--game-root",game,"--game-root",game],"duplicate installation flag");
            Reject(["--edit-definition",file,"--game-root"],"missing installation argument");
            Reject(["--edit-definition",file,"--unexpected"],"unknown editor arguments");
            Reject(["--edit-definition",file,"--game-root",Path.Combine(temp,"Other game")],"mismatched installation");
            Reject(["--edit-definition",missing],"missing definition");
            string outside=Path.Combine(temp,"definition.ini");File.WriteAllText(outside,original);
            Reject(["--edit-definition",outside],"definition outside installation");
            string unsupported=Definition("unknown/native/test/definition.ini");
            Reject(["--edit-definition",unsupported],"unsupported category");
            string nonIni=Definition("roads/native/test_road/readme.txt");
            Reject(["--edit-definition",nonIni],"non-INI file");
            string profile=Definition("rails/profiles/rail_classes.ini","$RAIL_CLASS_PROFILE CONVENTIONAL_WOOD\n$RAIL_CLASS_PROFILE_ADD\n");
            Reject(["--edit-definition",profile],"rail profile");
            string settings=Definition("roads/settings.ini","$ENABLED 1\n");
            Reject(["--edit-definition",settings],"family settings");
            string malformed=Definition("roads/custom/bad/definition.ini",original+"$DISABLED 1\n");
            Reject(["--edit-definition",malformed],"invalid definition flag");
            string oversized=Definition("roads/custom/large/definition.ini",original+new string(' ',1024*1024));
            Reject(["--edit-definition",oversized],"oversized definition");
            Check(File.ReadAllText(file)==original,"parsing changed the supplied definition");
            CheckCatalogueLaunch(temp,game);
            Console.WriteLine("PASS: direct-definition CLI paths, installation inference, family parsing, validation and source preservation.");
        } finally {
            string ownedName=Path.GetRelativePath(Path.GetTempPath(),Path.GetFullPath(temp));
            if(Path.GetFileName(ownedName)!=ownedName||!ownedName.StartsWith("WorldOverhaul-editor-launch-",StringComparison.Ordinal))
                throw new IOException("Refusing to remove an unexpected test fixture path.");
            Directory.Delete(temp,true);
        }
    }

    private static void CheckCatalogueLaunch(string temp, string game)
    {
        static void Check(bool success, string message)
        {
            if (!success) throw new IOException("Catalogue editor launch: " + message);
        }
        static void Reject(Action operation, string description)
        {
            try { operation(); }
            catch (InvalidDataException) { return; }
            throw new IOException("Catalogue editor launch accepted " + description);
        }

        Check(CatalogueEditorLaunch.Parse(["--game-root", game], temp) == null, "normal launcher startup");
        Check(CatalogueEditorLaunch.Parse(["--new-road", "--game-root", game], temp) == null, "other editor modes");
        var launch = CatalogueEditorLaunch.Parse(["--edit-asset", "surfaces", "River brick", "--game-root", game], temp);
        Check(launch is { Catalogue: "surfaces", Asset: "River brick" } &&
            launch.GameRoot == InstallationPaths.ResolveDirectory(game), "asset name with spaces and explicit installation");
        var relative = CatalogueEditorLaunch.Parse(["--game-root", Path.GetRelativePath(temp, game),
            "--edit-asset", "surfaces", "River brick"], temp);
        Check(relative == launch, "relative installation before the asset option");
        string[][] invalid =
        [
            ["--edit-asset"], ["--edit-asset", "surfaces"], ["--edit-asset", "surfaces", " "],
            ["--edit-asset", "--game-root", game], ["--edit-asset", "surfaces", "--game-root", game],
            ["--edit-asset", "surfaces", "Brick", "--game-root"],
            ["--edit-asset", "surfaces", "Brick", "surplus"],
            ["--edit-asset", "surfaces", "Brick", "--new-road"],
            ["--edit-asset", "surfaces", "Brick", "--edit-asset", "lights", "Lamp"],
            ["--game-root", game, "--edit-asset", "surfaces", "Brick", "--game-root", game]
        ];
        foreach (var args in invalid)
            Reject(() => CatalogueEditorLaunch.Parse(args, temp), string.Join(" ", args));

        (string Id, string Name)[] entries =
            [("brick_1", "Brick"), ("brick_2", "Brick"), ("rough_3", "River brick"), ("wood_4", "brick_1")];
        string Resolve(string input) => CatalogueEditorTarget.Find(entries, "surfaces", input, e => e.Id, e => e.Name).Id;
        Check(Resolve("BRICK_1") == "brick_1", "reference wins over another item's display name");
        Check(Resolve("river BRICK") == "rough_3", "unique case-insensitive display name");
        Reject(() => Resolve("Brick"), "ambiguous display name");
        Reject(() => Resolve("Absent"), "missing asset");
        Console.WriteLine("PASS: direct catalogue editor command arguments and asset selection.");
    }
}
