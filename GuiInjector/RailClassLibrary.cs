using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

internal class RailClassEntry
{
    internal string Id {get;set;}="";
    internal string Name {get;set;}="";
    internal bool IsCustom {get;set;}
    internal double Gauge {get;set;}=1.435;
    internal double TrackWidth {get;set;}=3;
    internal double MinimumRadius {get;set;}=40;
    internal double MaximumGrade {get;set;}=8;
    internal double BridgeMinimumRadius {get;set;}=40;
    internal double BridgeMaximumGrade {get;set;}=8;
    internal string VehicleGroup {get;set;}="CONVENTIONAL";
    internal string ServiceGroup {get;set;}="RAIL_SERVICE";
    internal string PlacementMode {get;set;}="STANDARD";
    internal List<string> RequiredPhases {get;set;}=[];
    internal Dictionary<string,string> Settings {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    internal string Block="",Snapshot="";
    internal bool? SnapshotHasBom;
}
internal sealed class RailClassDraft:RailClassEntry, IDisposable
{
    internal RailClassEntry? Existing {get;set;}
    internal RailClassAssets Assets {get;set;} = null!;
    public void Dispose() => Assets?.Dispose();
}
internal sealed partial class RailClassLibrary(string runtimeRoot)
{
    private const string ProfilePath="config/infrastructure/rails/profiles/rail_classes.ini";
    private readonly string path=Configuration.Within(runtimeRoot,ProfilePath);
    internal string ProfileTexturePath(string file) => Configuration.Within(Path.GetDirectoryName(path)!, file);
    private static readonly Regex Blocks=new(@"(?ms)^[\t ]*\$RAIL_CLASS_PROFILE[\t ]+([^\r\n]+)\r?\n.*?^[\t ]*\$RAIL_CLASS_PROFILE_ADD[\t ]*(?:\r?\n|$)");
    private static readonly Regex Token=new(@"\A[A-Za-z0-9_]+\z");
    private static readonly Regex ProfileEnd=new(@"(?m)^[\t ]*\$RAIL_CLASS_PROFILE_ADD[\t ]*(?<ending>\r?\n|$)");
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    private static ReadOnlySpan<byte> Utf8Bom => [0xef,0xbb,0xbf];
    private static readonly string[] BasicNumericSettings=
        ["MAX_TRACK_SPEED","MIN_BRIDGE_HEIGHT","CATANARY_DISTANCE","CATENARY_OFFSET","SIGNAL_POST_LATERAL","SLEEPER_DISTANCE",
            "INITIAL_CURVE_RADIUS","MAXIMUM_SELECTABLE_RADIUS"];
    private static readonly string[] BasicBooleanSettings=["BRIDGE_CAN_CROSS_BUILDINGS"];
    private static readonly string[] BasicReferenceSettings=
        ["SLEEPER_MODEL","RAIL_MATERIAL","BALLAST_MATERIAL","RAIL_TEXTURE","SLEEPER_MATERIAL","CATANARY_SET","SIGNAL_MODEL","WIRE_MATERIAL"];
    private static readonly Regex CatalogueReference=new(@"\A[A-Za-z0-9_-]+\z");
    private static readonly Regex ProfileTextureReference=new(@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]*\.dds\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static readonly string[] NumericSettings=["SLEEPER_DISTANCE","BALLAST_HEIGHT","BALLAST_EDGE_HEIGHT","SLEEPER_HEIGHT","RAIL_BASE_HEIGHT","RAIL_PROFILE_HEIGHT","RAIL_PROFILE_HALF_WIDTH","MIN_BRIDGE_HEIGHT","BRIDGE_BUILDING_SIDE_CLEARANCE","CATANARY_DISTANCE","CATENARY_OFFSET","SAMPLE_DISTANCE","MAX_SAMPLE_TURN_ANGLE","INITIAL_CURVE_RADIUS","MAXIMUM_SELECTABLE_RADIUS","METRO_STRIP_INNER_OFFSET","METRO_STRIP_LOWER_HEIGHT","METRO_STRIP_OUTER_OFFSET","METRO_STRIP_UPPER_HEIGHT","METRO_WALL_HEIGHT","METRO_WALL_OFFSET","METRO_WALL_VERTICAL_OFFSET"];
    internal static readonly string[] BooleanSettings=["ALLOW_SPLIT_AND_MERGE","CONSTRUCTION_WITHOUT_TRACK_BUILDER","BRIDGE_CAN_CROSS_BUILDINGS"];
    internal static readonly string[] AssetSettings=["RAIL_TEXTURE","BALLAST_MATERIAL","RAIL_MATERIAL","SLEEPER_MODEL","SLEEPER_MATERIAL","CATANARY_SET","WIRE_MATERIAL","SIGNAL_MODEL","BADGE","UPGRADE_CATEGORY","FORM_SUPPORT","COMPATIBLE_CONNECTION"];
    internal IReadOnlyList<string> Choices(string key)
    {
        if(key is "RAIL_TEXTURE" or "BADGE")return Directory.EnumerateFiles(Path.GetDirectoryName(path)!,key=="BADGE"?"*.png":"*.dds").Select(Path.GetFileName).OfType<string>().Order().ToArray();
        if(key=="UPGRADE_CATEGORY")return Load().Select(e=>e.Settings.GetValueOrDefault(key,"")).Where(x=>x.Length>0).Distinct().ToArray();
        if(key=="FORM_SUPPORT")return ["SURFACE","BRIDGE","TUNNEL","SURFACE BRIDGE","SURFACE TUNNEL","BRIDGE TUNNEL","SURFACE BRIDGE TUNNEL"];
        if(!RailClassAssets.IsAsset(key))return [];
        using var draft=new RailClassDraft();
        using var assets=new RailClassAssets(runtimeRoot,draft);
        return assets.Options(key).Select(option=>option.Reference).ToArray();
    }

    internal IReadOnlyList<string> RailConnections()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RAIL" };
        string root = Configuration.Within(runtimeRoot, "config/infrastructure/connections");
        if (!Directory.Exists(root)) return ["RAIL"];
        foreach (string directory in Directory.EnumerateDirectories(root))
        {
            var files = Directory.EnumerateFiles(directory).Where(file =>
                Path.GetExtension(file).Equals(".ini", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if (files.Length != 1) continue;
            string file = Configuration.Within(runtimeRoot, Path.GetRelativePath(runtimeRoot, files[0]));
            try
            {
                string definition = File.ReadAllText(file, StrictUtf8);
                string? name = SettingsTokens.Read(definition, "INTERNAL_NAME")?.Replace("\"", "");
                string? manager = SettingsTokens.Read(definition, "MANAGER_ID")?.Replace("\"", "");
                if (name != null && Token.IsMatch(name) && !char.IsDigit(name[0]) &&
                    int.TryParse(manager, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int id) && id == 1)
                    names.Add(name.ToUpperInvariant());
            }
            catch (InvalidDataException) { }
            catch (DecoderFallbackException) { }
        }
        return names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal IReadOnlyList<RailClassEntry> Load(bool forListing = false)
    {
        var (bytes,text,hasBom)=ReadBytes();
        if(forListing && DefinitionListing.IsExcluded(text))return [];
        var entries=Parse(text);
        foreach(var entry in entries)entry.SnapshotHasBom=hasBom;
        return entries;
    }
    private (byte[] Bytes,string Text,bool HasBom) ReadBytes()
    {
        if(new FileInfo(path).Length>1024*1024)throw new IOException("Rail class catalogue exceeds 1 MiB.");
        byte[] bytes=File.ReadAllBytes(path);
        if(bytes.Length>1024*1024)throw new IOException("Rail class catalogue exceeds 1 MiB.");
        bool hasBom=bytes.AsSpan().StartsWith(Utf8Bom);
        return (bytes,StrictUtf8.GetString(bytes.AsSpan(hasBom?Utf8Bom.Length:0)),hasBom);
    }
    private string Read()
    {
        if(new FileInfo(path).Length>1024*1024)throw new IOException("Rail class catalogue exceeds 1 MiB.");
        return File.ReadAllText(path,new UTF8Encoding(false,true));
    }
    private static string? AuthoredName(string block)
    {
        string? raw=SettingsTokens.Read(block,"NAME");
        if(raw==null)return null;
        var match=Regex.Match(raw.Trim(),"^(?:\"([^\"]*)\"|([^\\s\"]+))$");
        if(!match.Success)throw new InvalidDataException("NAME expects one label; quote names containing spaces.");
        string name=(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value).Trim();
        if(name.Length==0)throw new InvalidDataException("NAME cannot be empty.");
        return name;
    }
    internal static IReadOnlyList<RailClassEntry> Parse(string text)
    {
        var result=new List<RailClassEntry>();
        foreach(Match m in Blocks.Matches(text)) {
            string b=m.Value;string id=m.Groups[1].Value.Trim();
            double Number(string key,double fallback=double.NaN) { var s=SettingsTokens.Read(b,key);return s==null?fallback:double.Parse(s,CultureInfo.InvariantCulture); }
            string? Setting(string key)=>key=="COMPATIBLE_CONNECTION" ? (SettingsTokens.Entries(b,key).Count==0?null:string.Join(" ",SettingsTokens.Entries(b,key).Select(m=>m.Groups[1].Value.Trim()))) : SettingsTokens.Read(b,key);
            string Value(string key)=>SettingsTokens.Read(b,key)??throw new InvalidDataException("Missing "+key+" in "+id);
            string name=AuthoredName(b)??Regex.Match(b,@"(?m)^# LAUNCHER_NAME: (.*)$").Groups[1].Value.Trim();
            result.Add(new RailClassEntry{Id=id,Name=name.Length>0?name:id.Equals("HSR",StringComparison.OrdinalIgnoreCase)?"High-speed rail":CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id.ToLowerInvariant().Replace('_',' ')),IsCustom=Regex.IsMatch(b,@"(?m)^# LAUNCHER_CUSTOM: true\r?$"),
                Gauge=Number("GAUGE"),TrackWidth=Number("TRACK_WIDTH"),MinimumRadius=Number("MINIMUM_RADIUS"),MaximumGrade=Number("MAXIMUM_GRADE"),BridgeMinimumRadius=Number("BRIDGE_MINIMUM_RADIUS",Number("MINIMUM_RADIUS")),BridgeMaximumGrade=Number("BRIDGE_MAXIMUM_GRADE",Number("MAXIMUM_GRADE")),VehicleGroup=Value("VEHICLE_GROUP"),ServiceGroup=Value("SERVICE_GROUP"),PlacementMode=Value("PLACEMENT_MODE"),RequiredPhases=SettingsTokens.Entries(b,"REQUIRED_PHASE").Select(x=>x.Groups[1].Value.Trim()).ToList(),Settings=NumericSettings.Concat(BooleanSettings).Concat(AssetSettings).Where(k=>Setting(k)!=null).ToDictionary(k=>k,k=>Setting(k)!,StringComparer.OrdinalIgnoreCase),Block=b,Snapshot=text});
        }
        if(result.Count==0||result.Select(e=>e.Id.ToUpperInvariant()).Distinct().Count()!=result.Count)throw new InvalidDataException("Missing or duplicate rail classes.");
        return result;
    }
    internal RailClassDraft NewDraft()
    {
        // A blank class keeps intrinsic dimension defaults, but inherits no
        // named profile, asset selection or required construction phases.
        return WithAssets(new RailClassDraft {Snapshot=Read(),IsCustom=true});
    }
    internal RailClassDraft Edit(RailClassEntry e)=>WithAssets(Clone(e,true));
    internal RailClassDraft EditBasic(RailClassEntry entry) => BasicDraft(entry);

    private static RailClassDraft BasicDraft(RailClassEntry entry)
    {
        var draft=Clone(entry,true);
        foreach(string key in BasicNumericSettings.Concat(AdvancedDynamicsSettings))
            if(SettingsTokens.Read(entry.Block,key) is { } value)draft.Settings[key]=value;
        return draft;
    }
    internal RailClassDraft CopyDraft(RailClassEntry e) {var d=Clone(e,false);d.Id="";d.Name=e.Name+" - Copy";d.IsCustom=true;return WithAssets(d);}
    private RailClassDraft WithAssets(RailClassDraft draft)
    {
        draft.Assets=new RailClassAssets(runtimeRoot,draft);
        return draft;
    }
    private static RailClassDraft Clone(RailClassEntry e,bool existing)=>new(){Existing=existing?e:null,Id=e.Id,Name=e.Name,IsCustom=e.IsCustom,Gauge=e.Gauge,TrackWidth=e.TrackWidth,MinimumRadius=e.MinimumRadius,MaximumGrade=e.MaximumGrade,BridgeMinimumRadius=e.BridgeMinimumRadius,BridgeMaximumGrade=e.BridgeMaximumGrade,VehicleGroup=e.VehicleGroup,ServiceGroup=e.ServiceGroup,PlacementMode=e.PlacementMode,RequiredPhases=[..e.RequiredPhases],Settings=new(e.Settings,StringComparer.OrdinalIgnoreCase),Block=e.Block,Snapshot=e.Snapshot};
    internal static void Validate(RailClassDraft d) => Validate(d,d.Name);

    private static void Validate(RailClassDraft d,string name)
    {
        foreach(var pair in d.Settings) {
            if(pair.Value.Any(c=>c is '\r' or '\n' or '\0'))throw new InvalidDataException("Invalid value for "+pair.Key);
            if(NumericSettings.Contains(pair.Key)&&(!double.TryParse(pair.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out var n)||!double.IsFinite(n)||Math.Abs(n)>float.MaxValue))throw new InvalidDataException("Enter a finite number for "+pair.Key);
            if(pair.Key=="BRIDGE_BUILDING_SIDE_CLEARANCE"&&double.Parse(pair.Value,CultureInfo.InvariantCulture)<0)throw new InvalidDataException("Bridge building side clearance must be zero or greater.");
            if(BooleanSettings.Contains(pair.Key)&&pair.Value is not ("0" or "1"))throw new InvalidDataException("Choose on or off for "+pair.Key);
        }
        if(string.IsNullOrWhiteSpace(name)||name.Length>120||name.Any(char.IsControl)||name.Contains('"'))throw new InvalidDataException("Enter a name of up to 120 characters without double quotes.");
        foreach(double n in new[]{d.Gauge,d.TrackWidth,d.MinimumRadius,d.MaximumGrade,d.BridgeMinimumRadius})if(!double.IsFinite(n)||n<=0||n>float.MaxValue)throw new InvalidDataException("Gauge, width, radius and track grade must be positive finite values.");
        if(!double.IsFinite(d.BridgeMaximumGrade)||d.BridgeMaximumGrade<0||d.BridgeMaximumGrade>float.MaxValue)throw new InvalidDataException("Bridge grade must be zero or greater.");
        ValidateNames(d.VehicleGroup,"Vehicle groups"); ValidateNames(d.ServiceGroup,"Service groups"); if(d.Settings.TryGetValue("COMPATIBLE_CONNECTION",out var connections))ValidateNames(connections,"Compatible connections");
        if(d.PlacementMode is not ("STANDARD" or "METRO"))throw new InvalidDataException("Choose Standard or Metro placement.");
        if(d.RequiredPhases.Any(p=>!Token.IsMatch(p))||d.RequiredPhases.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=d.RequiredPhases.Count)throw new InvalidDataException("Required phases must be unique valid tokens.");
    }
    private static void ValidateNames(string value,string label)
    {
        var names=ProfileArguments(value,label);
        if(names.Length==0||names.Any(n=>!Token.IsMatch(n))||names.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=names.Length)
            throw new InvalidDataException(label+" must contain distinct names separated by spaces (letters, numbers and underscores only).");
    }

    internal static string BasicProfileText(RailClassDraft draft)
    {
        var original=Parse(draft.Snapshot).SingleOrDefault(entry=>entry.Id==draft.Existing?.Id)
            ??throw new InvalidDataException("Choose an existing rail class.");
        if(IsReadOnly(original))return original.Block;
        using var candidate=BasicDraft(original);
        string block=original.Block;
        void Set(string key,string value)
        {
            if(SettingsTokens.Read(block,key)!=null)
            {
                block=SettingsTokens.Set(block,key,value);
                return;
            }
            block=AppendProfileValues(block,key,[value]);
        }
        void Number(string key,double oldValue,double newValue)
        {
            if(!newValue.Equals(oldValue))Set(key,newValue.ToString("R",CultureInfo.InvariantCulture));
        }

        candidate.MinimumRadius=draft.MinimumRadius;
        candidate.MaximumGrade=draft.MaximumGrade;
        candidate.BridgeMinimumRadius=draft.BridgeMinimumRadius;
        candidate.BridgeMaximumGrade=draft.BridgeMaximumGrade;
        foreach(string key in BasicNumericSettings.Concat(BasicBooleanSettings))
        {
            string? before=candidate.Settings.GetValueOrDefault(key);
            string? after=draft.Settings.GetValueOrDefault(key)?.Trim();
            if(string.IsNullOrEmpty(after))
            {
                if(before!=null)throw new InvalidDataException("Enter a value for "+key+".");
                continue;
            }
            if(after==before)continue;
            if(BasicNumericSettings.Contains(key))
            {
                if(!double.TryParse(after,NumberStyles.Float,CultureInfo.InvariantCulture,out double value)||
                    !double.IsFinite(value)||Math.Abs(value)>float.MaxValue)
                    throw new InvalidDataException("Enter a finite number for "+key+".");
                if((key is "MAX_TRACK_SPEED" or "CATANARY_DISTANCE" or "SLEEPER_DISTANCE" or
                    "INITIAL_CURVE_RADIUS" or "MAXIMUM_SELECTABLE_RADIUS") && (float)value<=0)
                    throw new InvalidDataException(key+" must be greater than zero.");
                if((key is "MIN_BRIDGE_HEIGHT" or "SIGNAL_POST_LATERAL") && value<0)
                    throw new InvalidDataException(key+" must be zero or greater.");
                if(double.TryParse(before,NumberStyles.Float,CultureInfo.InvariantCulture,out double previous) && previous==value)
                    continue;
                after=value.ToString("R",CultureInfo.InvariantCulture);
            }
            candidate.Settings[key]=after;
        }
        Number("MINIMUM_RADIUS",original.MinimumRadius,candidate.MinimumRadius);
        Number("MAXIMUM_GRADE",original.MaximumGrade,candidate.MaximumGrade);
        Number("BRIDGE_MINIMUM_RADIUS",original.BridgeMinimumRadius,candidate.BridgeMinimumRadius);
        Number("BRIDGE_MAXIMUM_GRADE",original.BridgeMaximumGrade,candidate.BridgeMaximumGrade);
        foreach(string key in BasicNumericSettings.Concat(BasicBooleanSettings))
            if(candidate.Settings.TryGetValue(key,out var value) && SettingsTokens.Read(original.Block,key)!=value)
                Set(key,value);
        foreach(string key in BasicReferenceSettings)
        {
            string? before=SettingsTokens.Read(original.Block,key);
            if(!draft.Settings.TryGetValue(key,out string? after))
            {
                if(key=="SIGNAL_MODEL" && before!=null)
                    block=RemoveProfileValue(block,SettingsTokens.Entries(block,key)[0]);
                continue;
            }
            if(after==before)continue;
            var safeReference=key=="RAIL_TEXTURE"?ProfileTextureReference:CatalogueReference;
            if(!safeReference.IsMatch(after))throw new InvalidDataException("Choose a valid reference for "+key+".");
            Set(key,after);
        }
        block=ApplyBasicAdvanced(block,draft,candidate);
        Validate(candidate);
        // The native reader uses these defaults only when the directive is absent.
        // It permits an initial radius below the minimum for a particular form.
        float initial = float.Parse(candidate.Settings.GetValueOrDefault("INITIAL_CURVE_RADIUS", "50"), CultureInfo.InvariantCulture);
        float maximum = float.Parse(candidate.Settings.GetValueOrDefault("MAXIMUM_SELECTABLE_RADIUS", "2500"), CultureInfo.InvariantCulture);
        if (initial > maximum || (float)candidate.MinimumRadius > maximum)
            throw new InvalidDataException("The maximum selectable radius must be at least the minimum and initial curve radii.");
        return block;
    }

    private static string RemoveProfileValue(string block,Match token)
    {
        string tail=token.Groups["tail"].Value;
        if(!string.IsNullOrWhiteSpace(tail))
        {
            int indentation=token.Value.IndexOf('$');
            return block.Remove(token.Index,token.Length).Insert(token.Index,token.Value[..indentation]+tail);
        }
        int end=token.Index+token.Length;
        if(end<block.Length && block[end]=='\r')end++;
        if(end<block.Length && block[end]=='\n')end++;
        return block.Remove(token.Index,end-token.Index);
    }

    private void ValidateBasicReferences(string previous,string candidate)
    {
        foreach(string key in BasicReferenceSettings)
        {
            string? reference=SettingsTokens.Read(candidate,key);
            if(reference==null || reference==SettingsTokens.Read(previous,key))continue;
            bool exists=key=="RAIL_TEXTURE"
                ?File.Exists(ProfileTexturePath(reference))
                :Choices(key).Contains(reference,StringComparer.OrdinalIgnoreCase);
            if(!exists)throw new InvalidDataException("Reference for "+key+" is unavailable: "+reference);
        }
    }

    internal Task SaveBasicAsync(RailClassDraft draft) => Task.Run(() =>
    {
        RequireEditable(draft.Existing);
        using var lease=RequiredPreparation.Acquire(runtimeRoot);
        Configuration.Within(runtimeRoot,ProfilePath);
        var (original,text,hasBom)=ReadBytes();
        if(text!=draft.Snapshot || (draft.Existing?.SnapshotHasBom is { } expectedBom && expectedBom!=hasBom))
            throw new IOException("Rail classes changed outside this editor. Reopen and try again.");
        string block=BasicProfileText(draft);
        string id=draft.Existing!.Id;
        var match=Blocks.Matches(text).Cast<Match>().Single(item=>item.Groups[1].Value.Trim()==id);
        if(block==match.Value)return;

        string candidate=text.Remove(match.Index,match.Length).Insert(match.Index,block);
        var profiles=Parse(candidate);
        var dependencies=DependencySnapshot();
        ValidateBasicNetwork(Parse(match.Value).Single(),profiles);
        ValidateBasicReferences(match.Value,block);
        ValidateBasicConnections(match.Value,block);
        ValidatePhases(profiles);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp,candidate,new UTF8Encoding(hasBom,true));
            RequireDependencies(dependencies);
            ValidateNative(temp,id,[],[]);
            RequireDependencies(dependencies);
            ValidateBasicReferences(match.Value,block);
            ValidateBasicConnections(match.Value,block);
            Configuration.Within(runtimeRoot,ProfilePath);
            if(!ReadBytes().Bytes.AsSpan().SequenceEqual(original))
                throw new IOException("Rail classes changed while saving. Reopen and try again.");
            File.Replace(temp,path,null);
        }
        finally
        {
            if(File.Exists(temp))File.Delete(temp);
        }
    });

    internal IReadOnlyList<CoreCatalogueItem> ConstructionPhases()
    {
        string config=Path.Combine(runtimeRoot,"config");
        return CoreCatalogueValidation.Parse(CoreCatalogueValidation.Read(config,"core/vehicle_skills.ini"),
            CoreCatalogueValidation.Read(config,"core/construction_phases.ini"),config).Where(item=>item.Kind=="PHASE").ToArray();
    }

    private void ValidatePhases(IReadOnlyList<RailClassEntry> profiles)
    {
        var phases=ConstructionPhases().Select(item=>item.Token.TrimStart('$')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in profiles)
            foreach(string phase in entry.RequiredPhases)
                if(!phases.Contains(phase))
                    throw new InvalidDataException("Unknown construction phase: "+phase);
    }
    internal static string ExportPreview(RailClassDraft draft,string id) =>
        Export(draft,id,preview:true);

    internal static string Export(RailClassDraft d,string id) => Export(d,id,preview:false);

    private static string Export(RailClassDraft d,string id,bool preview)
    {
        string name=preview&&string.IsNullOrWhiteSpace(d.Name)?"Preview":d.Name.Trim();
        Validate(d,name);string nl=d.Snapshot.Contains("\r\n")?"\r\n":"\n";
        string block=d.Block.Length>0?d.Block:"$RAIL_CLASS_PROFILE "+id+nl+"$RAIL_CLASS_PROFILE_ADD"+nl;
        block=SettingsTokens.Set(block,"RAIL_CLASS_PROFILE",id);
        block=Regex.Replace(block,@"(?m)^# LAUNCHER_(?:NAME|CUSTOM):[^\r\n]*(?:\r?\n|$)","");
        var lines=new List<string>();if(d.IsCustom)lines.Add("# LAUNCHER_CUSTOM: true");
        if(AuthoredName(block)!=name) {
            if(SettingsTokens.Read(block,"NAME")!=null)block=SettingsTokens.Set(block,"NAME","\""+name+"\"");
            else lines.Add("$NAME \""+name+"\"");
        }
        var values=new Dictionary<string,string>{{"GAUGE",d.Gauge.ToString("R",CultureInfo.InvariantCulture)},{"TRACK_WIDTH",d.TrackWidth.ToString("R",CultureInfo.InvariantCulture)},{"MINIMUM_RADIUS",d.MinimumRadius.ToString("R",CultureInfo.InvariantCulture)},{"MAXIMUM_GRADE",d.MaximumGrade.ToString("R",CultureInfo.InvariantCulture)},{"BRIDGE_MINIMUM_RADIUS",d.BridgeMinimumRadius.ToString("R",CultureInfo.InvariantCulture)},{"BRIDGE_MAXIMUM_GRADE",d.BridgeMaximumGrade.ToString("R",CultureInfo.InvariantCulture)},{"VEHICLE_GROUP",d.VehicleGroup.ToUpperInvariant()},{"SERVICE_GROUP",d.ServiceGroup.ToUpperInvariant()},{"PLACEMENT_MODE",d.PlacementMode}};
        foreach(string key in NumericSettings.Concat(BooleanSettings).Concat(AssetSettings))if(!d.Settings.ContainsKey(key))block=SettingsTokens.Remove(block,key);
        foreach(var pair in d.Settings)values[pair.Key]=pair.Value;
        foreach(var pair in values) { if(pair.Key=="COMPATIBLE_CONNECTION"&&SettingsTokens.Entries(block,pair.Key).Count>1) { var previous=string.Join(" ",SettingsTokens.Entries(block,pair.Key).Select(m=>m.Groups[1].Value.Trim()));if(previous==pair.Value)continue;block=SettingsTokens.Remove(block,pair.Key); } if(SettingsTokens.Read(block,pair.Key)!=null)block=SettingsTokens.Set(block,pair.Key,pair.Value);else lines.Add("$"+pair.Key+" "+pair.Value); }
        block=SettingsTokens.Remove(block,"REQUIRED_PHASE");lines.AddRange(d.RequiredPhases.Select(p=>"$REQUIRED_PHASE "+p.ToUpperInvariant()));
        block=Regex.Replace(block,@"(?m)^(?=[\t ]*\$RAIL_CLASS_PROFILE_ADD\b)",_=>string.Join(nl,lines)+nl);
        if(d.Existing==null)return d.Snapshot+(d.Snapshot.EndsWith('\n')?nl:nl+nl)+block;
        var match=Blocks.Matches(d.Snapshot).Cast<Match>().Single(m=>m.Groups[1].Value.Trim()==d.Existing.Id);
        return d.Snapshot.Remove(match.Index,match.Length).Insert(match.Index,block);
    }
    internal Task SaveAsync(RailClassDraft d)=>Task.Run(()=>Save(d));
    private void Save(RailClassDraft d)
    {
        RequireEditable(d.Existing);
        using var lease=RequiredPreparation.Acquire(runtimeRoot);
        if(Configuration.Within(runtimeRoot,ProfilePath)!=path)throw new IOException("The rail class path changed.");
        Validate(d);if(Read()!=d.Snapshot)throw new IOException("Rail classes changed outside this editor. Reopen and try again.");
        var ids=Parse(d.Snapshot).Select(e=>e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);string id=d.Existing?.Id??"";
        if(d.Existing==null) {
            string slug=Regex.Replace(d.Name.ToUpperInvariant(),@"[^A-Z0-9]+","_").Trim('_');if(slug.Length==0)slug="RAIL_CLASS";if(slug.Length>48)slug=slug[..48];
            int start=RandomNumberGenerator.GetInt32(1000);for(int i=0;i<1000;i++){string candidate=slug+"_"+((start+i)%1000).ToString("D3");if(!ids.Contains(candidate)){id=candidate;break;}}
            if(id.Length==0)throw new IOException("No available identifier for this name.");
        }
        string candidateText=Export(d,id);
        var dependencies=DependencySnapshot();
        ValidatePhases(Parse(candidateText));
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        byte[] original=File.ReadAllBytes(path);
        bool bom=original.AsSpan().StartsWith(new byte[]{239,187,191});
        bool profileWritten=false;
        try {
            File.WriteAllText(temp,candidateText,new UTF8Encoding(bom));
            string scratch=Path.Combine(Path.GetTempPath(),"wo-rail-validate",Guid.NewGuid().ToString("N"));
            string[] stagedCatalogues=[];
            void ValidateCandidate()
            {
                RequireDependencies(dependencies);
                try
                {
                    var aliases=d.Assets?.PreviewFiles(scratch) ?? [];
                    stagedCatalogues=aliases.Select(alias=>alias.Source).ToArray();
                    ValidateNative(temp,id,aliases,d.Assets?.ValidationTargets() ?? []);
                }
                finally
                {
                    if(Directory.Exists(scratch))Directory.Delete(scratch,true);
                }
                RequireDependencies(dependencies);
            }
            void SaveProfile()
            {
                RequireDependencies(dependencies,stagedCatalogues);
                if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(original)||Read()!=d.Snapshot)
                    throw new IOException("Rail classes changed while saving. Reopen and try again.");
                Configuration.Within(runtimeRoot,ProfilePath);
                File.Replace(temp,path,null);
                profileWritten=true;
            }
            void Rollback()
            {
                if(!profileWritten)return;
                if(Read()!=candidateText)throw new IOException("Cannot restore the rail classes because the file changed during Save.");
                Configuration.SaveAtomicBytes(path,original);
            }
            if(d.Assets==null)
            {
                ValidateCandidate();
                SaveProfile();
            }
            else d.Assets.Publish(ValidateCandidate,SaveProfile,Rollback);
            d.Id=id;
            d.Snapshot=candidateText;
            d.Existing=Parse(candidateText).Single(e=>e.Id==id);
            d.Block=d.Existing.Block;
        }finally {if(File.Exists(temp))File.Delete(temp);}
    }

    private void RequireDependencies(Dictionary<string,string> expected, IReadOnlyList<string>? published=null)
    {
        var current=DependencySnapshot();
        if(expected.Count!=current.Count||expected.Any(pair=>!current.TryGetValue(pair.Key,out var hash) ||
            hash!=pair.Value && published?.Contains(pair.Key,StringComparer.OrdinalIgnoreCase)!=true))
            throw new IOException("A railway recipe or catalogue changed during validation. Try saving again.");
    }
    private Dictionary<string,string> DependencySnapshot()
    {
        var files=new List<string>{Configuration.Within(runtimeRoot,"config/core/vehicle_skills.ini"),Configuration.Within(runtimeRoot,"config/core/construction_phases.ini")};
        foreach(var family in new[]{"rails","rail_bridges"})foreach(var tier in new[]{"native","custom"}) {
            string root=Configuration.Within(runtimeRoot,"config/infrastructure/"+family+"/"+tier);
            if(Directory.Exists(root))files.AddRange(Directory.EnumerateFiles(root,"*.ini",SearchOption.AllDirectories));
        }
        foreach(string group in new[]{"rails","poles","rail_signals"}) {
            string root=Configuration.Within(runtimeRoot,"vfx/infrastructure/content/"+group);
            if(Directory.Exists(root))files.AddRange(Directory.EnumerateFiles(root,"*.json"));
        }
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var file in files) {Configuration.Within(runtimeRoot,Path.GetRelativePath(runtimeRoot,file));result[file]=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));}
        return result;
    }
    private void ValidateNative(string candidate,string id,IReadOnlyList<RailClassCatalogueAlias> aliases,
        IReadOnlyList<RailClassAssetValidation> assets)
    {
        string helper=Path.Combine(AppContext.BaseDirectory,"WorldOverhaul.DefinitionValidator.exe");if(!File.Exists(helper))throw new IOException("The production definition validator is missing.");
        var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(var arg in new[]{"--rail-classes",candidate,Path.Combine(runtimeRoot,"config/infrastructure"),id})start.ArgumentList.Add(arg);
        foreach(var alias in aliases)foreach(var arg in new[]{"--draft",alias.Source,alias.Draft})start.ArgumentList.Add(arg);
        foreach(var asset in assets)foreach(var arg in new[]{"--asset",asset.Family,asset.Reference,asset.Era})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)??throw new IOException("Could not start rail class validation.");
        var error=process.StandardError.ReadToEndAsync();
        _=process.StandardOutput.ReadToEndAsync();
        if(!process.WaitForExit(60000)){process.Kill(true);process.WaitForExit();throw new IOException("Rail class validation timed out.");}
        if(process.ExitCode!=0)throw new InvalidDataException(error.GetAwaiter().GetResult());
    }
}
