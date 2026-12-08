using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record ExperimentalPackageEntry(string Id,string Binary,bool Enabled,ulong Delay,long LoadOrder);

// Reads and validates the Loader's standalone-component registry.
internal static class ExperimentalPackages
{
    internal const string FileName = "wo_packages.ini";
    // Legacy package receipts identify managed registrations on older installations.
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
    internal sealed record Section(string Name,string Text,Dictionary<string,string> Keys);
    internal static List<Section> Sections(string text)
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
}
