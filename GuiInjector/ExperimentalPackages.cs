using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record ExperimentalPackageEntry(string Id,string Binary,bool Enabled,ulong Delay,long LoadOrder);

// Matches the Loader's standalone-component registry. Pure text
// merge; the installer owns atomic commit, baseline storage and rollback.
internal static class ExperimentalPackages
{
    internal const string FileName = "wo_packages.ini";
    // Existing installations use this receipt to preserve user registrations across updates.
    internal const string BaselinePath = "state/gui_injector/experimental-packages.state";
    internal static string ReadText(string root)
    {
        using var stream = File.OpenRead(Configuration.Within(root, FileName));
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("wo_packages.ini exceeds the 1 MiB limit.");
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
    }
    internal static bool IsBinaryDirectory(string name) =>
        name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("bin-exp", StringComparison.OrdinalIgnoreCase);
    private sealed record Section(string Name,string Text,Dictionary<string,string> Keys);
    private static List<Section> Sections(string text)
    {
        if (text.Length > 1024*1024 || text.Contains('\0')) throw new InvalidDataException("wo_packages.ini is too large or contains NUL bytes.");
        text=text.TrimStart('\uFEFF');
        var sections = new List<Section>();
        var headers=Regex.Matches(text,@"(?m)^[\t ]*\[(?<name>[^\]\r\n]+)\][\t ]*\r?$");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string preamble=headers.Count==0?text:text[..headers[0].Index];
        CheckComments(preamble);
        for(int i=0;i<headers.Count;i++)
        {
            var h=headers[i]; string name=h.Groups["name"].Value.Trim();
            if(!names.Add(name)) throw new InvalidDataException("Duplicate registry section: "+name);
            string body=text[(h.Index+h.Length)..(i+1<headers.Count?headers[i+1].Index:text.Length)];
            var keys=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string raw in body.Split('\n'))
            {
                string line=raw.Trim(); if(line.Length==0||line.StartsWith('#'))continue;
                int eq=line.IndexOf('=');
                if(eq<=0||!keys.TryAdd(line[..eq].Trim(),line[(eq+1)..].Trim()))throw new InvalidDataException("Invalid or duplicate setting in "+name);
            }
            sections.Add(new(name,text[h.Index..(i+1<headers.Count?headers[i+1].Index:text.Length)],keys));
        }
        return sections;
    }
    private static void CheckComments(string text)
    {
        foreach(var line in text.TrimStart('\uFEFF').Split('\n'))
            if(line.Trim().Length>0&&!line.TrimStart().StartsWith('#'))throw new InvalidDataException("Registry value outside a section.");
    }
    internal static IReadOnlyList<ExperimentalPackageEntry> Parse(string text)
    {
        var result=new List<ExperimentalPackageEntry>(); var binaries=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var s in Sections(text))
        {
            if(s.Name.Equals("loader",StringComparison.OrdinalIgnoreCase))
            {
                if(s.Keys.Any(k=>!k.Key.Equals("debugMode",StringComparison.OrdinalIgnoreCase)||k.Value is not("0" or "1")))throw new InvalidDataException("Invalid Loader setting.");
                continue;
            }
            if(!s.Name.StartsWith("component.",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unsupported wo_packages.ini section: "+s.Name);
            string id=s.Name[10..]; if(!ComponentSwitches.ValidId(id))throw new InvalidDataException("Invalid component ID: "+id);
            if(id.Equals("workshopmanager",StringComparison.OrdinalIgnoreCase))continue;
            if(s.Keys.Keys.Any(k=>!new[]{"binary","delay","loadOrder","enabled"}.Contains(k,StringComparer.OrdinalIgnoreCase)))throw new InvalidDataException("Unsupported key in "+s.Name);
            string binary=s.Keys.GetValueOrDefault("binary","").Replace('\\','/');
            PackagePaths.Validate(binary);
            var parts=binary.Split('/');
            if (parts.Length != 2 || !IsBinaryDirectory(parts[0]) ||
                !parts[1].EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || !binaries.Add(binary))
                throw new InvalidDataException("Component binaries must be unique DLLs directly in bin or bin-exp: " + binary);
            string enabled=s.Keys.GetValueOrDefault("enabled","0");
            if(enabled is not("0" or "1")||!ulong.TryParse(s.Keys.GetValueOrDefault("delay","0"),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out ulong delay)||!long.TryParse(s.Keys.GetValueOrDefault("loadOrder","0"),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long order))throw new InvalidDataException("Invalid component flags: "+id);
            result.Add(new(id,binary,enabled=="1",delay,order));
        }
        return result;
    }
    internal static IReadOnlyList<ExperimentalPackageEntry> Validate(string text)
    {
        var entries=Parse(text);
        if(!entries.Any(e=>e.Id.Equals("core",StringComparison.OrdinalIgnoreCase)&&e.Enabled))throw new InvalidDataException("The Loader requires enabled [component.core] with a binary directly in bin or bin-exp.");
        return entries;
    }
    internal static void ValidateSupplied(string text,IEnumerable<BranchDll> dlls)
    {
        var entries=Validate(text); var paths=dlls.Select(d=>d.Path.Replace('\\','/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var e in entries)if(!paths.Contains(e.Binary))throw new InvalidDataException("Supplied registry DLL is absent from the selected release: "+e.Binary);
    }
    internal static string Merge(string? existingText,string? previousSuppliedText,string incomingText)
    {
        Validate(incomingText); if(existingText==null)return incomingText;
        Validate(existingText);
        HashSet<string> old=previousSuppliedText==null?new(StringComparer.OrdinalIgnoreCase):Parse(previousSuppliedText).Select(e=>e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var current=Sections(existingText); var incoming=Sections(incomingText);
        var incomingIds=Parse(incomingText).Select(e=>e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var output=new List<string>();
        foreach(var s in incoming)
        {
            var local=current.FirstOrDefault(c=>c.Name.Equals(s.Name,StringComparison.OrdinalIgnoreCase));
            string block=s.Text;
            if(s.Name.Equals("loader",StringComparison.OrdinalIgnoreCase)) { output.Add(local?.Text??block);continue; }
            string id=s.Name[10..];
            if(local!=null)
            {
                if(!old.Contains(id))throw new InvalidDataException("Component update conflicts with an unowned registration: "+id);
                foreach(string key in new[]{"enabled","delay","loadOrder"})
                    if(local.Keys.TryGetValue(key,out var value)&&!(id.Equals("core",StringComparison.OrdinalIgnoreCase)&&key=="enabled"))block=Set(block,key,value);
            }
            output.Add(block);
        }
        if(!incoming.Any(s=>s.Name.Equals("loader",StringComparison.OrdinalIgnoreCase)))
            { var loader=current.FirstOrDefault(s=>s.Name.Equals("loader",StringComparison.OrdinalIgnoreCase)); if(loader!=null)output.Insert(0,loader.Text); }
        foreach(var s in current)
            if(s.Name.StartsWith("component.",StringComparison.OrdinalIgnoreCase)&&!old.Contains(s.Name[10..])&&!incomingIds.Contains(s.Name[10..]))output.Add(s.Text);
        var firstHeader=Regex.Match(existingText,@"(?m)^[\t ]*\[");
        string prefix=firstHeader.Success?existingText[..firstHeader.Index]:"";
        string merged=prefix+string.Join("\n",output.Select(s=>s.TrimEnd()))+"\n"; Validate(merged); return merged;
    }
    private static string Set(string text,string key,string value)
    {
        string pattern=@"(?im)^[\t ]*"+Regex.Escape(key)+@"[\t ]*=.*$";
        return Regex.IsMatch(text,pattern)?Regex.Replace(text,pattern,key+"="+value):text.TrimEnd()+"\n"+key+"="+value+"\n";
    }
}
