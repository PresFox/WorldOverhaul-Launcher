using System.Globalization;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

// Lossless line edits: untouched tokens, comments, whitespace and line endings survive.
internal static class SettingsTokens
{
    internal static MatchCollection Entries(string text,string key)
    {
        var matches=Regex.Matches(text,
        @"^[\t ]*\$"+Regex.Escape(key)+@"(?=[\t \r\n]|$)[\t ]*((?:""[^""\r\n]*""|[^""\r\n#;/]|/(?!/))*?)(?<tail>[\t ]*(?:(?:#|;|//)[^\r\n]*)?)(?=\r?$)",RegexOptions.Multiline|RegexOptions.IgnoreCase);
        int count=Regex.Matches(text,@"^[\t ]*\$"+Regex.Escape(key)+@"(?=[\t \r\n]|$)",RegexOptions.Multiline|RegexOptions.IgnoreCase).Count;
        if(count!=matches.Count)throw new InvalidDataException("Malformed setting: "+key);
        return matches;
    }
    internal static int CommentStart(string line)
    {
        bool quoted=false;
        for(int i=0;i<line.Length;i++) {
            if(line[i]=='"')quoted=!quoted;
            if(!quoted&&(line[i] is '#' or ';'||line[i]=='/'&&i+1<line.Length&&line[i+1]=='/'))return i;
        }
        return -1;
    }
    internal static string? Read(string text,string key)
    {
        var entries=Entries(text,key);
        if(entries.Count>1)throw new InvalidDataException("Duplicate setting: "+key);
        return entries.Count==0?null:entries[0].Groups[1].Value;
    }
    internal static string Set(string text,string key,string value)
    {
        if(value.Any(c=>c is '\r' or '\n' or '\0'))throw new InvalidDataException("Setting values must be single-line.");
        var entries=Entries(text,key);
        if(entries.Count>1)throw new InvalidDataException("Duplicate setting: "+key);
        if(entries.Count==1){var group=entries[0].Groups[1];return text.Remove(group.Index,group.Length).Insert(group.Index,(value.Length>0&&group.Length==0&&group.Index>0&&!char.IsWhiteSpace(text[group.Index-1])?" ":"")+value);}
        string nl=text.Contains("\r\n")?"\r\n":"\n";
        return text+(text.Length==0||text.EndsWith('\n')?"":nl)+"$"+key+(value.Length>0?" "+value:"")+nl;
    }
    internal static string Remove(string text,string key)=>Regex.Replace(text,@"^[\t ]*\$"+Regex.Escape(key)+@"(?=[\t \r\n]|$)[^\r\n]*(?:\r?\n|$)",
        m=>{int comment=CommentStart(m.Value);return comment<0?"":m.Value[comment..];},RegexOptions.Multiline|RegexOptions.IgnoreCase);
}

internal sealed class TrafficSettingsDraft
{
    internal const double DesiredSpeedBaseline=13.8888889, PedestrianSpeedBaseline=1.4;
    private const string SnowSpeedEffectKey="SNOW_SPEED_EFFECT";
    private const double DefaultSnowSpeedEffectPercent=100;
    private static readonly Regex AudienceSections=new(
        @"^(?:[\t ]*\r?\n)*(?:[\t ]*#[\t ]*=+[\t ]*\r?\n)?[\t ]*#[\t ]*(?<level>PLAYER|EDITOR|CREATOR|DEVELOPER)[\t ]+SETTINGS\b",
        RegexOptions.Multiline|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);
    internal static readonly Dictionary<string,double> Defaults=new(StringComparer.OrdinalIgnoreCase) {
        ["DESIRED_SPEED"]=DesiredSpeedBaseline,["PEDESTRIAN_SPEED"]=PedestrianSpeedBaseline,
        ["ACCELERATION"]=1.4,["COMFORTABLE_BRAKING"]=2,["EMERGENCY_BRAKING"]=8,["TIME_HEADWAY"]=1.5,["MINIMUM_GAP"]=2,
        ["POLITENESS"]=.3,["SAFE_LANE_CHANGE_BRAKING"]=4,["LANE_CHANGE_THRESHOLD"]=.2,["KEEP_RIGHT_BIAS"]=.3,["KEEP_LEFT_BIAS"]=.3,["KEEP_RIGHT_CLEAR_DISTANCE"]=40,["KEEP_RIGHT_CLEAR_HEADWAY"]=4,["LANE_CHANGE_SECONDS"]=3,["LANE_CHANGE_COOLDOWN"]=4,
        ["VEHICLE_ACCELERATION_PER_KW_PER_TON"]=.1,["VEHICLE_ACCELERATION_MINIMUM"]=.3,
        ["SIGNAL_MIN_GREEN"]=7,["SIGNAL_MAX_GREEN"]=45,["SIGNAL_GAP"]=3,["SIGNAL_DETECTOR_DISTANCE"]=40,
        ["OVERTAKE_SLOW_RATIO"]=.5,["OVERTAKE_DELAY"]=3,["OVERTAKE_MIN_GAP"]=2,["OVERTAKE_FRONT_HEADWAY"]=1,["OVERTAKE_REAR_HEADWAY"]=1.8,
        ["STUCK_WARNING_SECONDS"]=180,["STUCK_VEHICLE_SECONDS"]=600,
        ["FLEET_SPEED_CAP"]=0,["WALKING_TIME_BUDGET"]=342.857,["MAX_APPROACH_DISTANCE"]=120
    };
    internal static readonly string[] VehicleKeys=["VEHICLE_DESTINATIONS","VEHICLE_MOVEMENT","VEHICLE_LIFECYCLE"];
    internal static readonly string[] MotorcycleKeys=MotorcycleTrafficSettings.Fields.Select(field=>field.Key).ToArray();
    internal string? Motorcycle(string key)=>SettingsTokens.Read(Text,key);
    internal static void ValidateMotorcycle(string value)=>MotorcycleAdjustment.FromToken(value,requireSign:true);
    internal void Motorcycle(string key,string? value)
    {
        if(!MotorcycleKeys.Contains(key))throw new InvalidDataException("Unknown motorcycle setting.");
        string? current=Motorcycle(key);
        if(string.IsNullOrWhiteSpace(value)){
            if(current!=null)Text=SettingsTokens.Remove(Text,key);
            return;
        }

        var adjustment=MotorcycleAdjustment.FromToken(value,requireSign:true);
        if(adjustment==MotorcycleAdjustment.FromToken(current))return;
        string? initial=SettingsTokens.Read(original,key);
        if(adjustment==MotorcycleAdjustment.FromToken(initial)){
            if(current!=null)RestoreToken(key);
            else SetVisibleToken(key,initial!);
            return;
        }
        SetVisibleToken(key,value);
    }
    private readonly string original;
    internal string Text {get;private set;}
    internal TrafficSettingsDraft(string text){original=text;Text=text;Validate();}
    private static string ReadMode(string text,string key)=>
        SettingsTokens.Read(text,key)?.ToUpperInvariant()??(key=="SIGNAL_MODE"?"ACTUATED":key=="SIGNAL_SKIP_EMPTY_PHASES"?"ON":"OFF");
    internal string Mode(string key)=>ReadMode(Text,key);
    internal void SignalMode(string value)=>SetVisibleMode("SIGNAL_MODE",value);

    // The runtime falls back to 100% for a bad saved percentage. Leave that line intact until edited.
    private static bool TryReadSnowSpeedEffect(string? value,out double percent)
    {
        percent=0;
        return value is {Length:>1}&&value[^1]=='%'&&value[0]!='+'&&
            double.TryParse(value.AsSpan(0,value.Length-1),NumberStyles.Float,CultureInfo.InvariantCulture,out percent)&&
            percent is >=10 and <=190;
    }
    internal double SnowSpeedEffectPercent=>TryReadSnowSpeedEffect(SettingsTokens.Read(Text,SnowSpeedEffectKey),out double percent)
        ?percent:DefaultSnowSpeedEffectPercent;
    internal void SetSnowSpeedEffectPercent(double percent)
    {
        if(!double.IsFinite(percent)||percent is <10 or >190)throw new InvalidDataException("Snow speed effect must be 10% to 190%.");
        string? saved=SettingsTokens.Read(original,SnowSpeedEffectKey);
        if((saved==null&&percent==DefaultSnowSpeedEffectPercent)||
            (TryReadSnowSpeedEffect(saved,out double savedPercent)&&percent==savedPercent)){
            RestoreToken(SnowSpeedEffectKey);
            return;
        }
        SetVisibleToken(SnowSpeedEffectKey,percent.ToString("R",CultureInfo.InvariantCulture)+"%");
    }

    private void RestoreToken(string key)
    {
        var source=SettingsTokens.Entries(original,key);
        var current=SettingsTokens.Entries(Text,key);
        if(source.Count==0)Text=SettingsTokens.Remove(Text,key);
        else if(current.Count==1)Text=Text.Remove(current[0].Index,current[0].Length).Insert(current[0].Index,source[0].Value);
    }
    private void SetVisibleMode(string key,string value)
    {
        if(value==ReadMode(original,key))RestoreToken(key);
        else SetVisibleToken(key,value);
    }
    private void SetVisibleToken(string key,string value)
    {
        string? level=key switch {
            "STUCK_WARNING_SECONDS" or "STUCK_VEHICLE_SECONDS" or SnowSpeedEffectKey or
                "PEDESTRIAN_SURFACE_SPEED" or "PEDESTRIAN_SPEED" or "WALKING_TIME_BUDGET"=>"PLAYER",
            "FLEET_SPEED_CAP"=>"CREATOR",
            "DESIRED_SPEED" or "MAX_APPROACH_DISTANCE"=>null,
            "SIGNAL_MODE" or "SIGNAL_SKIP_EMPTY_PHASES"=>"EDITOR",
            _ when Defaults.ContainsKey(key)||MotorcycleKeys.Contains(key)=>"EDITOR",
            _=>null
        };
        if(level!=null&&SettingsTokens.Read(Text,key)==null){
            var sections=AudienceSections.Matches(Text);
            for(int i=0;i<sections.Count;i++){
                if(!sections[i].Groups["level"].Value.Equals(level,StringComparison.OrdinalIgnoreCase))continue;
                int end=i+1<sections.Count?sections[i+1].Index:Text.Length;
                Text=SettingsTokens.Set(Text[..end],key,value)+Text[end..];
                return;
            }
        }
        Text=SettingsTokens.Set(Text,key,value);
    }
    private string NumberKey(string key)=>key=="KEEP_RIGHT_BIAS"&&SettingsTokens.Read(original,"KEEP_LEFT_BIAS")!=null?"KEEP_LEFT_BIAS":key;
    internal double Number(string key) => SettingsTokens.Read(Text,NumberKey(key)) is string value ? double.Parse(value,NumberStyles.Float,CultureInfo.InvariantCulture):Defaults[key];
    internal void Number(string key,double value)
    {
        key=NumberKey(key);
        string? initial=SettingsTokens.Read(original,key);
        double originalValue=initial==null?Defaults[key]:double.Parse(initial,NumberStyles.Float,CultureInfo.InvariantCulture);
        if(value==originalValue)RestoreToken(key);
        else SetVisibleToken(key,value.ToString("R",CultureInfo.InvariantCulture));
    }
    internal void Toggle(string key,bool on)
    {
        if(key is "PEDESTRIAN_SURFACE_SPEED" or "SIGNAL_SKIP_EMPTY_PHASES"){
            SetVisibleMode(key,on?"ON":"OFF");
            return;
        }
        if(key=="VEHICLES")foreach(string item in VehicleKeys)Text=SettingsTokens.Set(Text,item,on?"CONTROL":"OFF");
        else Text=SettingsTokens.Set(Text,key,on?(key=="PEDESTRIANS"?"CONTROL":"ON"):"OFF");
        if(VehicleKeys.Any(k=>Mode(k)=="CONTROL")||Mode("PEDESTRIANS")=="CONTROL")Text=SettingsTokens.Set(Text,"SIMULATION_CLOCK","ON");
    }
    internal void Validate()
    {
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string raw in Text.Split('\n')) {
            int comment=SettingsTokens.CommentStart(raw);
            string line=(comment<0?raw:raw[..comment]).Trim();if(line.Length==0)continue;
            var parts=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(!parts[0].StartsWith('$'))throw new InvalidDataException("Invalid traffic setting: "+line);
            string key=parts[0][1..].ToUpperInvariant();
            // Future directives belong to the runtime. Preserve their bytes without assuming their argument grammar.
            bool known=MotorcycleKeys.Contains(key)||Defaults.ContainsKey(key)||VehicleKeys.Contains(key)||key is SnowSpeedEffectKey or "ENABLED" or "SIMULATION_CLOCK" or "PEDESTRIAN_SURFACE_SPEED" or "GRAPH_CENSUS" or "SIGNAL_SKIP_EMPTY_PHASES" or "SIGNAL_MODE" or "PEDESTRIANS";
            if(!known)continue;
            if(parts.Length!=2||!keys.Add(key=="KEEP_LEFT_BIAS"?"KEEP_RIGHT_BIAS":key))throw new InvalidDataException("Invalid or duplicate traffic setting: "+line);
            string value=parts[1].ToUpperInvariant();
            if(MotorcycleKeys.Contains(key)) MotorcycleAdjustment.FromToken(value);
            else if(Defaults.ContainsKey(key)) {if(!double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)||!double.IsFinite(n)||n<0)throw new InvalidDataException("Invalid number for "+key);}
            else if(key is "ENABLED" or "SIMULATION_CLOCK" or "PEDESTRIAN_SURFACE_SPEED" or "GRAPH_CENSUS" or "SIGNAL_SKIP_EMPTY_PHASES") {if(value is not ("ON" or "OFF"))throw new InvalidDataException(key+" requires ON or OFF.");}
            else if(key=="SIGNAL_MODE") {if(value is not ("FIXED" or "ACTUATED"))throw new InvalidDataException("Signal mode requires FIXED or ACTUATED.");}
            else if(VehicleKeys.Contains(key)||key=="PEDESTRIANS") {if(value is not ("OFF" or "OBSERVE" or "CONTROL"))throw new InvalidDataException("Invalid traffic control mode.");}
        }
        foreach(string key in new[]{"VEHICLE_ACCELERATION_MINIMUM","SIGNAL_MIN_GREEN","SIGNAL_GAP","SIGNAL_DETECTOR_DISTANCE","DESIRED_SPEED","PEDESTRIAN_SPEED","ACCELERATION","COMFORTABLE_BRAKING","TIME_HEADWAY","SAFE_LANE_CHANGE_BRAKING","LANE_CHANGE_SECONDS","WALKING_TIME_BUDGET","MAX_APPROACH_DISTANCE"})
            if(Number(key)<=0)throw new InvalidDataException(key.Replace('_',' ')+" must be greater than zero.");
        if(Number("OVERTAKE_SLOW_RATIO")>1)throw new InvalidDataException("Overtaking speed ratio must be between zero and one.");
        if(Number("SIGNAL_MAX_GREEN")<Number("SIGNAL_MIN_GREEN"))throw new InvalidDataException("Maximum green must be at least minimum green.");
        if(Number("EMERGENCY_BRAKING")<Number("COMFORTABLE_BRAKING"))throw new InvalidDataException("Emergency braking must be at least comfortable braking.");
        if(Number("SAFE_LANE_CHANGE_BRAKING")>=Number("EMERGENCY_BRAKING"))throw new InvalidDataException("Safe lane-change braking must be lower than emergency braking.");
        if(Mode("ENABLED")=="ON") {
            bool any=VehicleKeys.Any(k=>Mode(k)=="CONTROL");
            if(any&&!VehicleKeys.All(k=>Mode(k)=="CONTROL"))throw new InvalidDataException("Vehicle control needs all three vehicle systems enabled together.");
            if((any||Mode("PEDESTRIANS")=="CONTROL")&&Mode("SIMULATION_CLOCK")!="ON")throw new InvalidDataException("Managed traffic requires the simulation clock.");
        }
    }
}

internal sealed class ToolSettingsDraft
{
    // A reserved comment prefix permits reversible disable without inventing a runtime token.
    private const string DisabledPrefix="# WO_TOOL_DISABLED ";
    private readonly List<string> segments=[];
    internal readonly List<ToolEntry> Tools=[];
    internal ToolSettingsDraft(string text)
    {
        int cursor=0;
        var matches=Regex.Matches(text,@"^(?:# WO_TOOL_DISABLED )?[\t ]*\$TOOL[\t ]+ACTIVE[\t ]*\r?$",RegexOptions.Multiline|RegexOptions.IgnoreCase);
        foreach(Match start in matches) {
            if(start.Index<cursor)throw new InvalidDataException("Nested tool blocks.");
            var end=Regex.Match(text[(start.Index+start.Length)..],@"^(?:# WO_TOOL_DISABLED )?[\t ]*\$TOOL_ADD[\t ]*(?:\r?\n|$)",RegexOptions.Multiline|RegexOptions.IgnoreCase);
            if(!end.Success)throw new InvalidDataException("Unterminated tool block.");
            int finish=start.Index+start.Length+end.Index+end.Length;
            segments.Add(text[cursor..start.Index]);
            string block=text[start.Index..finish];bool enabled=!block.StartsWith(DisabledPrefix,StringComparison.Ordinal);
            if(!enabled)block=Regex.Replace(block,"^"+Regex.Escape(DisabledPrefix),"",RegexOptions.Multiline);
            Tools.Add(new(block,enabled));cursor=finish;
        }
        segments.Add(text[cursor..]);Validate();
    }
    internal bool NativeOneWayEnabled => !segments.Any(s=>Regex.IsMatch(s,@"^[\t ]*\$TOOL_DISABLE[\t ]+road_oneway[\t ]*\r?$",RegexOptions.Multiline|RegexOptions.IgnoreCase));
    internal void NativeOneWay(bool enabled)
    {
        if(enabled==NativeOneWayEnabled)return;
        for(int i=0;i<segments.Count;i++)segments[i]=Regex.Replace(segments[i],@"^[\t ]*\$TOOL_DISABLE[\t ]+road_oneway[\t ]*(?:\r?\n|$)","",RegexOptions.Multiline|RegexOptions.IgnoreCase);
        if(!enabled)segments[0]="$TOOL_DISABLE road_oneway"+(Export().Contains("\r\n")?"\r\n":"\n")+segments[0];
    }
    internal string Export()
    {
        var result=new System.Text.StringBuilder();
        for(int i=0;i<Tools.Count;i++){
            result.Append(segments[i]);string block=Tools[i].Block;
            result.Append(Tools[i].Enabled?block:Regex.Replace(block,@"^(?=.)",DisabledPrefix,RegexOptions.Multiline));
        }
        return result.Append(segments[^1]).ToString();
    }
    internal void Validate()
    {
        var identities=new HashSet<string>();
        foreach(var tool in Tools){tool.Validate();if(tool.Enabled&&!identities.Add(string.Join(":",new[]{"MANAGER","MAINTYPE","SUBTYPE"}.Select(k=>SettingsTokens.Read(tool.Block,k)))))throw new InvalidDataException("Duplicate tool identity.");}
        // Reject unsupported structures rather than accidentally hiding an unparsed active tool.
        foreach(string segment in segments)foreach(string raw in segment.Split('\n')){
            int comment=SettingsTokens.CommentStart(raw);
            string line=(comment<0?raw:raw[..comment]).Trim();if(line.Length==0)continue;
            if(!Regex.IsMatch(line,@"^\$TOOL_DISABLE\s+\S+$",RegexOptions.IgnoreCase))throw new InvalidDataException("Unsupported tool setting: "+line);
        }
    }
    internal sealed class ToolEntry(string block,bool enabled)
    {
        internal string Block=block;
        internal bool Enabled=enabled;
        internal string Read(string key)=>SettingsTokens.Read(Block,key)?.Trim('"')??"";
        internal string Classification(string key)
        {
            string? direct=SettingsTokens.Read(Block,key);if(direct!=null)return direct.Trim('"');
            var match=Regex.Match(Block,@"^[\t ]*\$"+key+@"_([A-Za-z0-9_]+)[\t ]*\r?$",RegexOptions.Multiline|RegexOptions.IgnoreCase);return match.Groups[1].Value;
        }
        internal void Customize(string name,string icon,string category,string subcategory)
        {
            if(string.IsNullOrWhiteSpace(name)||name.Any(c=>c=='"'||char.IsControl(c)))throw new InvalidDataException("Enter a name without quotes or line breaks.");
            if(!ValidIcon(icon))throw new InvalidDataException("Choose a PNG or DDS icon filename from the icon library.");
            if(!Regex.IsMatch(category,@"^[A-Za-z0-9_]+$")||!Regex.IsMatch(subcategory,@"^[A-Za-z0-9_]+$"))throw new InvalidDataException("Choose a category and subcategory.");
            if(name==Read("NAME_STR")&&icon==Read("ICON")&&category==Classification("CATEGORY")&&subcategory==Classification("SUBCATEGORY"))return;
            Block=SettingsTokens.Set(Block,"NAME_STR","\""+name+"\"");Block=SettingsTokens.Set(Block,"ICON",icon);
            foreach(var pair in new[]{("CATEGORY",category),("SUBCATEGORY",subcategory)}) {
                Block=Regex.Replace(Block,@"^[\t ]*\$"+pair.Item1+@"(?:_[A-Za-z0-9_]+|[\t ]+[^\r\n]+)[\t ]*(?=\r?$)","$"+pair.Item1+"_"+pair.Item2.ToUpperInvariant(),RegexOptions.Multiline|RegexOptions.IgnoreCase);
                if(Classification(pair.Item1).Length==0)Block=SettingsTokens.Set(Block,pair.Item1,pair.Item2.ToUpperInvariant());
            }
        }
        internal static bool ValidIcon(string name)=>name.Length>0&&!name.Contains("..")&&!name.Any(c=>c is '/' or '\\' or ':' or '"'||char.IsWhiteSpace(c))&&(name.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".dds",StringComparison.OrdinalIgnoreCase));
        internal void Validate()
        {
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string raw in Block.Split('\n')) {
                int comment=SettingsTokens.CommentStart(raw);
            string line=(comment<0?raw:raw[..comment]).Trim();if(line.Length==0)continue;
                var directive=Regex.Match(line,@"^\$([A-Za-z0-9_]+)(?:[\t ]+(.*))?$");
                if(!directive.Success)throw new InvalidDataException("Malformed tool setting.");
                string key=directive.Groups[1].Value.ToUpperInvariant(),argument=directive.Groups[2].Value;
                string canonical=key.StartsWith("CATEGORY_")?"CATEGORY":key.StartsWith("SUBCATEGORY_")?"SUBCATEGORY":key;
                if(!new[]{"TOOL","TOOL_ADD","NAME_STR","CATEGORY","SUBCATEGORY","MANAGER","MAINTYPE","SUBTYPE","ICON","INTERNAL_NAME"}.Contains(canonical))throw new InvalidDataException("Unsupported tool setting: "+key);
                if(!seen.Add(canonical))throw new InvalidDataException("Duplicate tool setting: "+canonical);
                if((canonical!=key||key=="TOOL_ADD")&&argument.Length!=0)throw new InvalidDataException("Unexpected tool setting arguments.");
                if(key=="TOOL"&&!argument.Equals("ACTIVE",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unsupported tool activation mode.");
                if(key is "CATEGORY" or "SUBCATEGORY" && !Regex.IsMatch(argument,@"^\S+$"))throw new InvalidDataException("Invalid tool classification.");
            }
            foreach(string key in new[]{"MANAGER","MAINTYPE","SUBTYPE"})if(!int.TryParse(Read(key),out int value)||value<0)throw new InvalidDataException("Tool has an invalid internal identity.");
            if(!ValidIcon(Read("ICON"))||Read("INTERNAL_NAME").Length==0)throw new InvalidDataException("Tool icon or identity is missing.");
            foreach(string key in new[]{"NAME_STR","CATEGORY","SUBCATEGORY"})SettingsTokens.Read(Block,key);
        }
    }
}
