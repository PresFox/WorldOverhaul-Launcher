using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace WorldOverhaul.Injector;

internal sealed record CoreCatalogueItem(string Kind,string Name,string Token,bool Native,string[] Skills,string Owner="core");
internal static class CoreCatalogueValidation
{
    internal static IReadOnlyList<CoreCatalogueItem> Parse(string skills,string phases,string? configRoot=null,string? nativeSkills=null,string? nativePhases=null)
    {
        string helper=Path.Combine(AppContext.BaseDirectory,"WorldOverhaul.CoreValidator.exe");
        if(!File.Exists(helper))throw new IOException("The Core configuration validator is missing. Reinstall or rebuild the launcher.");
        string temp=Path.Combine(Path.GetTempPath(),"WorldOverhaul-Core-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try {
            string s=Path.Combine(temp,"skills.ini"),p=Path.Combine(temp,"phases.ini"),report=Path.Combine(temp,"report.txt");
            File.WriteAllText(s,skills,new UTF8Encoding(false));File.WriteAllText(p,phases,new UTF8Encoding(false));
            var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};start.ArgumentList.Add(s);start.ArgumentList.Add(p);start.ArgumentList.Add(report);
            if(configRoot!=null){
                foreach(var input in new[]{("native_vehicle_skills.ini",nativeSkills),("native_construction_phases.ini",nativePhases),("construction_routines.ini",(string?)null)}){
                    string source=Configuration.Within(configRoot,"core/"+input.Item1),target=Path.Combine(temp,input.Item1);
                    File.WriteAllText(target,input.Item2??(File.Exists(source)?Read(configRoot,"core/"+input.Item1):""),new UTF8Encoding(false));start.ArgumentList.Add(target);
                }
                start.ArgumentList.Add(HasInfrastructureRegistration(configRoot)?"infrastructure":"none");
            }
            using var process=Process.Start(start)??throw new IOException("Could not start Core validator.");
            var error=process.StandardError.ReadToEndAsync();var output=process.StandardOutput.ReadToEndAsync();
            if(!process.WaitForExit(10000)){process.Kill(true);process.WaitForExit();throw new IOException("Core validation timed out.");}
            if(process.ExitCode!=0)throw new InvalidDataException(error.GetAwaiter().GetResult());
            var lines=File.ReadAllLines(report);if(lines.Length==0||lines[0] is not ("CORE_CATALOGUE_V1" or "CORE_CATALOGUE_V2"))throw new IOException("Invalid Core validation report.");
            return lines.Skip(1).Select(line=>{var parts=line.Split('|');if(parts.Length!=(lines[0]=="CORE_CATALOGUE_V2"?6:5))throw new IOException("Invalid Core catalogue row.");return new CoreCatalogueItem(parts[0],parts[1],parts[2],parts[3]=="1",parts[4].Split(',',StringSplitOptions.RemoveEmptyEntries),parts.Length==6?parts[5]:"core");}).ToArray();
        }finally {foreach(string file in Directory.EnumerateFiles(temp))File.Delete(file);Directory.Delete(temp);}
    }
    private static bool HasInfrastructureRegistration(string configRoot)
    {
        string runtime=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(configRoot))??throw new IOException("Missing runtime root.");
        string injector=InjectorConfiguration.SettingsPath(runtime);
        bool experimental=File.Exists(injector)&&InjectorConfiguration.Parse(Read(runtime,InjectorConfiguration.SettingsRelativePath)).ReleaseBranch=="experimental";
        string relative=experimental?ExperimentalPackages.FileName:"configuration.ini";
        if(!File.Exists(Configuration.Within(runtime,relative)))return false;
        string text=Read(runtime,relative);
        if(experimental)return ExperimentalPackages.Parse(text).Any(e=>e.Id.Equals("infrastructure",StringComparison.OrdinalIgnoreCase)&&e.Enabled);
        if(!Regex.IsMatch(text,@"(?im)^\s*\[component\.infrastructure\]\s*$"))return false;
        return ComponentSwitches.Read(text,new ComponentBinding(0,["infrastructure"],""),relative)["infrastructure"].Enabled;
    }
    internal static string SkillName(string value)
    {
        value=value.TrimStart('$').ToUpperInvariant();if(value.StartsWith("SKILL_"))value=value[6..];
        return value switch {"CONSTRUCTION_GRAVEL_MINING" or "GRAVELMINING"=>"GRAVEL_MINING","WOODCARRING"=>"WOOD_CARRYING","PERSONAL"=>"PERSONAL_CAR",_=>value};
    }
    internal static string Read(string configRoot,string relative)
    {
        string path=Configuration.Within(configRoot,relative);if(!File.Exists(path)||new FileInfo(path).Length>1024*1024)throw new IOException("Missing or oversized settings file: "+relative);
        return File.ReadAllText(path,new UTF8Encoding(false,true));
    }
    internal static Dictionary<string,string> RequiredPhases(string configRoot)
    {
        var required=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string root=Configuration.Within(configRoot,"infrastructure/rails/profiles");
        if(!Directory.Exists(root))throw new IOException("Rail class profiles are missing; dependencies cannot be checked.");
        foreach(string file in new[]{Configuration.Within(configRoot,"infrastructure/rails/profiles/rail_classes.ini")}) {
            string text=Read(configRoot,Path.GetRelativePath(configRoot,file));string? rail=null;
            foreach(var line in InfrastructureDefinitions.Directives(text)) {
                if(line.Key=="$RAIL_CLASS_PROFILE")rail=line.Value;
                if(line.Key=="$RAIL_CLASS_PROFILE_ADD")rail=null;
                if(line.Key=="$REQUIRED_PHASE"&&rail!=null)required[line.Value]=required.TryGetValue(line.Value,out var old)?old+", "+rail:rail;
            }
        }
        void Add(string phase,string source){if(string.IsNullOrWhiteSpace(phase))return;required[phase]=required.TryGetValue(phase,out var prior)?prior+", "+source:source;}
        var options=new EnumerationOptions {RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        string definitions=Configuration.Within(configRoot,"infrastructure");
        foreach(string file in Directory.EnumerateFiles(definitions,"*.ini",options)){
            if(file.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;
            string relative=Path.GetRelativePath(configRoot,file);
            foreach(var line in InfrastructureDefinitions.Directives(Read(configRoot,relative)))
                if(line.Key is "$PHASE" or "$REQUIRED_PHASE")Add(line.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??"",relative);
        }
        string runtime=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(configRoot))??throw new IOException("Missing runtime root.");
        string content=Configuration.Within(runtime,"vfx/infrastructure/content");
        if(Directory.Exists(content))foreach(string file in Directory.EnumerateFiles(content,"*.json",options)){
            using var json=System.Text.Json.JsonDocument.Parse(Read(runtime,Path.GetRelativePath(runtime,file)));
            void Visit(System.Text.Json.JsonElement element){
                if(element.ValueKind==System.Text.Json.JsonValueKind.Object)foreach(var property in element.EnumerateObject()){
                    if(property.NameEquals("construction_phases")&&property.Value.ValueKind==System.Text.Json.JsonValueKind.Array)
                        foreach(var recipe in property.Value.EnumerateArray())if(recipe.ValueKind==System.Text.Json.JsonValueKind.Object&&recipe.TryGetProperty("phase",out var phase)&&phase.ValueKind==System.Text.Json.JsonValueKind.String)Add(phase.GetString()!,Path.GetRelativePath(runtime,file));
                    Visit(property.Value);
                }
                else if(element.ValueKind==System.Text.Json.JsonValueKind.Array)foreach(var child in element.EnumerateArray())Visit(child);
            }
            Visit(json.RootElement);
        }
        return required;
    }
    internal static Dictionary<string,string> Protected(IReadOnlyList<CoreCatalogueItem> catalogue,Dictionary<string,string> required)
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var pair in required){
            var phase=catalogue.FirstOrDefault(i=>i.Kind=="PHASE"&&(i.Token.Equals(pair.Key,StringComparison.OrdinalIgnoreCase)||i.Name.Equals(pair.Key,StringComparison.OrdinalIgnoreCase)))??throw new InvalidDataException("Content requires a missing phase: "+pair.Key+" ("+pair.Value+")");
            result["PHASE:"+phase.Name]="Required by: "+pair.Value;
            foreach(string skill in phase.Skills)result["SKILL:"+skill]="Used by a required phase ("+pair.Value+")";
        }
        return result;
    }
    internal static void CheckProtection(IReadOnlyList<CoreCatalogueItem> original,IReadOnlyList<CoreCatalogueItem> candidate,Dictionary<string,string> required)
    {
        var protect=Protected(original,required);Protected(candidate,required);
        foreach(var item in original.Where(i=>protect.ContainsKey(i.Kind+":"+i.Name))){
            var replacement=candidate.SingleOrDefault(i=>i.Kind==item.Kind&&i.Name==item.Name&&i.Token==item.Token);
            if(replacement==null)throw new InvalidDataException(protect[item.Kind+":"+item.Name]);
            if(item.Kind=="PHASE"&&item.Skills.Except(replacement.Skills).Any())throw new InvalidDataException("Keep the skills used by a content-required phase.");
        }
    }
}

internal sealed class CoreSettingsDraft
{
    internal sealed class Entry(string text){internal string Text=text;internal bool Removed;internal string Value(string key)=>SettingsTokens.Read(Text,key)?.Trim('"')??"";}
    private readonly List<string> separators=[];
    internal List<Entry> Entries {get;}=[];
    internal bool Phases {get;}
    private readonly string newline;
    internal CoreSettingsDraft(string text,bool phases)
    {
        Phases=phases;newline=text.Contains("\r\n")?"\r\n":"\n";int cursor=0;
        string start=phases?"PHASE":"SKILL",end=phases?"ADD_PHASE":"SKILL_ADD";
        foreach(Match match in Regex.Matches(text,@"^[\t ]*\$"+start+@"[\t ]+[^\r\n]+\r?$",RegexOptions.Multiline|RegexOptions.IgnoreCase)){
            if(match.Index<cursor)continue;
            var finish=Regex.Match(text[(match.Index+match.Length)..],@"^[\t ]*\$"+end+@"[\t ]*(?:\r?\n|$)",RegexOptions.Multiline|RegexOptions.IgnoreCase);
            if(!finish.Success)throw new InvalidDataException("Unterminated Core definition.");
            int stop=match.Index+match.Length+finish.Index+finish.Length;
            separators.Add(text[cursor..match.Index]);Entries.Add(new(text[match.Index..stop]));cursor=stop;
        }
        separators.Add(text[cursor..]);
    }
    internal string Export(){var result=new StringBuilder();for(int i=0;i<Entries.Count;i++){result.Append(separators[i]);if(!Entries[i].Removed)result.Append(Entries[i].Text);}return result.Append(separators[^1]).ToString();}
    internal void Add(string text){string tail=separators[^1];separators[^1]=tail+(tail.EndsWith('\n')?"":newline);Entries.Add(new(text));separators.Add(newline);}
    internal string Behavior(Entry? entry)=>entry?.Value(Phases?"PHASE_LIKE":"COPY_SKILL") is {Length:>0} current?current:entry?.Value("NATIVE_BEHAVIOR")??"";
    // Only changed fields are rewritten. Repeated rows stay ordered, and untouched
    // directives (including future fields and inline comments) remain byte-for-byte.
    internal string SetFields(string text,IReadOnlyDictionary<string,string[]> changes)
    {
        foreach(var pair in changes){
            string key=pair.Key.ToUpperInvariant();
            if(key is "NAME" or "PHASE" or "SKILL_ADD" or "ADD_PHASE" || (!Phases&&key=="SKILL"))throw new InvalidDataException("Entry identities cannot be edited.");
            var values=pair.Value.Select(v=>v.Trim()).Where(v=>v.Length>0).ToArray();
            if(values.Any(v=>v.Contains('\r')||v.Contains('\n')))throw new InvalidDataException("A field value must fit on one line.");
            var old=InfrastructureDefinitions.Directives(text).Where(d=>d.Key=="$"+key).Select(d=>d.Value).ToArray();
            if(old.SequenceEqual(values,StringComparer.Ordinal))continue;
            text=SettingsTokens.Remove(text,key);
            foreach(string value in values)text=Insert(text,"$"+key+" "+value);
        }
        return text;
    }
    internal string Make(string id,string token,string label,string behavior,IEnumerable<(string Skill,decimal Multiplier,bool Conditional)> rules,Entry? existing=null)
    {
        id=id.Trim().ToUpperInvariant();token=token.Trim().TrimStart('$').ToUpperInvariant();
        if(!Regex.IsMatch(id,@"^[A-Z0-9_]+$")||!Regex.IsMatch(token,@"^[A-Z0-9_]+$"))throw new InvalidDataException("Identifiers use letters, numbers and underscores only.");
        if(!Phases&&!token.StartsWith("SKILL_"))throw new InvalidDataException("A skill token must start with SKILL_.");
        if(label.Contains('"')||label.Any(char.IsControl))throw new InvalidDataException("Use a display name without quotes or line breaks.");
        var ruleList=rules.ToArray();
        bool sameRules=!Phases;
        if(existing!=null&&Phases) {
            var oldRules=InfrastructureDefinitions.Directives(existing.Text).Where(d=>d.Key=="$SKILL").Select(d=>d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)).ToArray();
            var conditions=InfrastructureDefinitions.Directives(existing.Text).Where(d=>d.Key=="$SKILL_CONDITION").Select(d=>CoreCatalogueValidation.SkillName(d.Value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)[0])).ToHashSet();
            sameRules=oldRules.Length==ruleList.Length && oldRules.Select((r,i)=>CoreCatalogueValidation.SkillName(r[0])==CoreCatalogueValidation.SkillName(ruleList[i].Skill) && decimal.Parse(r[1],System.Globalization.NumberStyles.Float,CultureInfo.InvariantCulture)==ruleList[i].Multiplier && conditions.Contains(CoreCatalogueValidation.SkillName(r[0]))==ruleList[i].Conditional).All(x=>x);
        }
        if(existing!=null&&sameRules&&label==existing.Value("NAME_STR")&&behavior.Equals(Behavior(existing),StringComparison.OrdinalIgnoreCase))return existing.Text;
        string text=existing?.Text??"$"+(Phases?"PHASE":"SKILL")+" "+id+newline+"$NAME "+token+newline+"$"+(Phases?"ADD_PHASE":"SKILL_ADD")+newline;
        // Existing keys and script tokens are stable identities, never rewritten by the editor.
        if(Phases){
            if(label!=(existing?.Value("NAME_STR")??"")){text=SettingsTokens.Remove(text,"NAME_STR");if(!string.IsNullOrWhiteSpace(label))text=Insert(text,"$NAME_STR \""+label+"\"");}
            if(!sameRules){
              text=SettingsTokens.Remove(SettingsTokens.Remove(text,"SKILL"),"SKILL_CONDITION");
              foreach(var rule in ruleList){
                if(rule.Multiplier<=0)throw new InvalidDataException("Work multipliers must be greater than zero.");
                text=Insert(text,"$SKILL "+rule.Skill+" "+rule.Multiplier.ToString(CultureInfo.InvariantCulture));
                if(rule.Conditional)text=Insert(text,"$SKILL_CONDITION "+rule.Skill+" TARGET_ALLOWS_RAIL_CRANE_TUNNELING");
              }
            }
        }
        if(!behavior.Equals(Behavior(existing),StringComparison.OrdinalIgnoreCase)){
            string currentKey=Phases?"PHASE_LIKE":"COPY_SKILL";
            text=SettingsTokens.Remove(SettingsTokens.Remove(text,"NATIVE_BEHAVIOR"),currentKey);
            if(behavior.Length>0)text=Insert(text,"$"+currentKey+" "+behavior);
        }
        return text;
    }
    private string Insert(string text,string directive)=>Regex.Replace(text,@"^(?=[\t ]*\$"+(Phases?"ADD_PHASE":"SKILL_ADD")+@"\b)",_=>directive+newline,RegexOptions.Multiline);
}
