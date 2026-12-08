namespace WorldOverhaul.Injector;

// A direct editor request identifies its owning installation from the definition
// itself, before any launcher preparation or game-start configuration is read.
internal sealed record DefinitionEditorLaunch(string GameRoot,string Root,string Family,InfrastructureDefinition Source,DefinitionDraft? Draft=null)
{
    internal static DefinitionEditorLaunch? Parse(string[] args,string? workingDirectory=null)
    {
        if(args.Contains("--matching-bridge")) {
            var roadArgs=new List<string>();string? bridgeId=null;bool suppliedRoad=false;
            for(int i=0;i<args.Length;i++) {
                string key=args[i];
                if(key is not ("--matching-bridge" or "--bridge-type" or "--game-root")||i+1>=args.Length||args[i+1].StartsWith("--",StringComparison.Ordinal))
                    throw new InvalidDataException("Use --matching-bridge <road.ini> --bridge-type <type> and optional --game-root <installation>.");
                string value=args[++i];
                if(key=="--bridge-type") {
                    if(bridgeId!=null)throw new InvalidDataException("--bridge-type may only be provided once.");
                    bridgeId=value;
                }else {
                    if(key=="--matching-bridge") {
                        if(suppliedRoad)throw new InvalidDataException("--matching-bridge may only be provided once.");
                        suppliedRoad=true;key="--edit-definition";
                    }
                    roadArgs.Add(key);roadArgs.Add(value);
                }
            }
            if(string.IsNullOrWhiteSpace(bridgeId))throw new InvalidDataException("Choose a bridge type with --bridge-type.");
            var road=Parse(roadArgs.ToArray(),workingDirectory)!;
            if(road.Family!="roads")throw new InvalidDataException("A matching bridge must start from a road definition.");
            var catalogue=new RoadCatalogue(Path.Combine(road.GameRoot,"WorldOverhaul"));
            var type=catalogue.Bridges.FirstOrDefault(b=>b.Id==bridgeId)??throw new InvalidDataException("Unknown bridge type: "+bridgeId);
            var draft=MatchingBridge.EditableDraft(MatchingBridge.Open(road.Root,road.Source.Path,catalogue),type);
            return road with {Family="road_bridges",Source=draft.Source,Draft=draft};
        }
        if(args.Contains("--new-road")) {
            string newGameRoot=NewGameRoot(args,"--new-road",workingDirectory);
            var draft=RoadCreation.Empty(newGameRoot);
            return new(newGameRoot,draft.Root,draft.Family,draft.Source,draft);
        }
        if(!args.Contains("--edit-definition"))return null;
        string cwd=Path.GetFullPath(workingDirectory??Environment.CurrentDirectory);
        var values=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int index=0;index<args.Length;index++) {
            string key=args[index];
            if(key is not ("--edit-definition" or "--game-root"))
                throw new InvalidDataException("Editor mode accepts --edit-definition <definition.ini> and optional --game-root <installation>.");
            if(values.ContainsKey(key))throw new InvalidDataException(key+" may only be provided once.");
            if(index+1>=args.Length||string.IsNullOrWhiteSpace(args[index+1])||args[index+1].StartsWith("--",StringComparison.Ordinal))
                throw new InvalidDataException(key+" requires a path.");
            values.Add(key,args[++index]);
        }
        string? requestedGame=values.TryGetValue("--game-root",out string? game)?InstallationPaths.ResolveDirectory(FullPath(game,cwd)):null;
        string supplied=values["--edit-definition"];
        string file=FullPath(supplied,cwd);
        if(!Path.IsPathRooted(supplied)&&!File.Exists(file)&&requestedGame!=null) {
            file=new[] {
                FullPath(supplied,requestedGame),
                FullPath(supplied,Path.Combine(requestedGame,"WorldOverhaul")),
                FullPath(supplied,Path.Combine(requestedGame,"WorldOverhaul/config/infrastructure"))
            }.FirstOrDefault(File.Exists)??file;
        }
        if(!File.Exists(file))throw new FileNotFoundException("Definition file not found: "+file,file);
        if(!Path.GetExtension(file).Equals(".ini",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose an infrastructure definition INI file.");

        DirectoryInfo? infrastructure=new FileInfo(file).Directory;
        while(infrastructure!=null&&!(infrastructure.Name.Equals("infrastructure",StringComparison.OrdinalIgnoreCase)
            &&infrastructure.Parent?.Name.Equals("config",StringComparison.OrdinalIgnoreCase)==true
            &&infrastructure.Parent?.Parent?.Name.Equals("WorldOverhaul",StringComparison.OrdinalIgnoreCase)==true))
            infrastructure=infrastructure.Parent;
        if(infrastructure==null||infrastructure.Parent?.Parent?.Parent is not {} installation)
            throw new InvalidDataException("The definition must be inside WorldOverhaul/config/infrastructure in its game installation.");
        string gameRoot=InstallationPaths.ResolveDirectory(installation.FullName);
        // Resolve the installation alias only, then validate every descendant.
        // Resolving the definition itself would hide an escaping content link.
        file=Configuration.Within(gameRoot,Path.GetRelativePath(installation.FullName,file));
        string root=Configuration.Within(gameRoot,"WorldOverhaul/config/infrastructure");
        string relative=Path.GetRelativePath(root,file);
        string[] parts=relative.Split([Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar],StringSplitOptions.RemoveEmptyEntries);
        string? family=parts.Length>1?InfrastructureDefinitions.Families.FirstOrDefault(f=>f.Id.Equals(parts[0],StringComparison.OrdinalIgnoreCase)).Id:null;
        if(string.IsNullOrEmpty(family))throw new InvalidDataException("The file is not inside a supported infrastructure definition category.");
        var comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        if(requestedGame!=null&&!Path.TrimEndingDirectorySeparator(requestedGame).Equals(Path.TrimEndingDirectorySeparator(gameRoot),comparison))
            throw new InvalidDataException("--game-root does not match the installation containing the definition.");
        if(new FileInfo(file).Length>1024*1024)throw new IOException("Definition exceeds 1 MiB.");
        var source=InfrastructureDefinitions.Parse(file,RoadText.BoundedText(file),family)
            ??throw new InvalidDataException("The file has no $INTERNAL_NAME. Profiles and settings are not infrastructure definitions.");
        if(source.Error!=null)throw new InvalidDataException("Cannot edit this definition: "+source.Error);
        return new(gameRoot,root,family,source);
    }

    internal static string NewGameRoot(string[] args,string mode,string? workingDirectory=null)
    {
        string? suppliedRoot=null;bool seen=false;
        for(int i=0;i<args.Length;i++) {
            if(args[i]==mode&&!seen){seen=true;continue;}
            if(args[i]=="--game-root"&&suppliedRoot==null&&i+1<args.Length&&!args[i+1].StartsWith("--",StringComparison.Ordinal)){suppliedRoot=args[++i];continue;}
            throw new InvalidDataException("This editor mode accepts "+mode+" and optional --game-root <installation>.");
        }
        if(!seen)throw new InvalidDataException("Missing editor mode: "+mode);
        return EditorGameRoot(suppliedRoot,workingDirectory);
    }

    internal static string EditorGameRoot(string? suppliedRoot, string? workingDirectory) =>
        suppliedRoot == null ? Configuration.DiscoverGameRoot() :
        InstallationPaths.ResolveDirectory(FullPath(suppliedRoot, Path.GetFullPath(workingDirectory ?? Environment.CurrentDirectory)));

    private static string FullPath(string path,string basis)
    {
        if(Path.IsPathRooted(path)&&!Path.IsPathFullyQualified(path))
            throw new InvalidDataException("Use a full path or a path relative to the current directory.");
        return Path.GetFullPath(path,basis);
    }
}
