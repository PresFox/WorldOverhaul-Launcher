using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// The Loader remains authoritative: change only enabled= in existing sections.
internal static class ComponentSwitches
{
    internal static bool ValidId(string id) => id.Length is > 0 and <= 128 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
    internal static string ReadFile(string root)
    {
        string path = Configuration.Within(root,"configuration.ini");
        if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) throw new IOException("Loader configuration.ini is missing or too large.");
        return File.ReadAllText(path,new UTF8Encoding(false,true));
    }
    internal static Dictionary<string,(int Offset,int Length,bool Enabled)> Read(string text, ComponentBinding binding, string source = "configuration.ini")
    {
        if (text.Contains('\0')) throw new InvalidDataException($"{source}: Loader configuration contains NUL bytes.");
        var wanted = binding.LoaderIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string,(int,int,bool)>(StringComparer.OrdinalIgnoreCase);
        string section = "";
        foreach (Match line in Regex.Matches(text,@"[^\r\n]+"))
        {
            string trimmed = line.Value.Trim().TrimStart('\uFEFF');
            if (trimmed.StartsWith('#')) continue;
            if (trimmed.StartsWith('['))
            {
                if (!trimmed.EndsWith(']')) throw Error("Invalid Loader configuration section.",line.Index);
                string header = trimmed[1..^1].Trim();
                section = header.StartsWith("component.",StringComparison.OrdinalIgnoreCase) ? header[10..] : "";
                if (wanted.Contains(section) && !sections.Add(section)) throw Error($"Duplicate [component.{section}] section.",line.Index);
                continue;
            }
            if (!wanted.Contains(section)) continue;
            var flag = Regex.Match(line.Value,@"^\s*enabled\s*=\s*(.*?)\s*$",RegexOptions.IgnoreCase);
            if (!flag.Success) continue;
            var value = flag.Groups[1];
            if (value.Value is not ("0" or "1") || !result.TryAdd(section,(line.Index+value.Index,value.Length,value.Value == "1")))
                throw Error($"[component.{section}]: invalid or duplicate enabled flag; expected one enabled=0 or enabled=1.",line.Index);
        }
        if (result.Count != wanted.Count)
        {
            var missing = wanted.Except(result.Keys,StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
                .Select(id => sections.Contains(id) ? $"[component.{id}] has no enabled=0 or enabled=1" : $"missing [component.{id}] section");
            throw new InvalidDataException($"{source}: {string.Join("; ",missing)}.");
        }
        return result;
        InvalidDataException Error(string message,int offset) => new($"{source}: line {text.Take(offset).Count(c => c == '\n') + 1}: {message}");
    }
    internal static string Rewrite(string text, ComponentBinding binding, IEnumerable<string> enabledIds)
    {
        var flags = Read(text,binding);
        var enabled = enabledIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (enabled.Except(binding.LoaderIds,StringComparer.OrdinalIgnoreCase).Any()) throw new InvalidDataException("Saved component selection does not match this group. Reload configuration.");
        foreach (var pair in flags.OrderByDescending(x => x.Value.Offset))
            text = text.Remove(pair.Value.Offset,pair.Value.Length).Insert(pair.Value.Offset,enabled.Contains(pair.Key) ? "1" : "0");
        return text;
    }
    internal static void Save(string root,string original,string updated)
    {
        string path = Configuration.Within(root,"configuration.ini");
        Configuration.SaveAtomic(path,updated,original);
    }

    // Optional bundled components use the same Loader flag as third-party DLLs,
    // but must not require third-party DLL support or weaken its protected-ID gate.
    internal static ExperimentalComponentSwitch OpenExperimental(string root,string branch,string id)
    {
        if (!branch.Equals("experimental",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Component switches are available on the Experimental branch.");
        if (!id.Equals("dronecam",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("This component cannot be switched here.");
        return new ExperimentalComponentSwitch(root,id);
    }

    internal sealed class ExperimentalComponentSwitch
    {
        private readonly string root, id, path;
        private byte[] baseline;
        private string original;
        private readonly bool bom;
        internal bool Enabled { get; private set; }
        internal ExperimentalComponentSwitch(string runtimeRoot,string componentId)
        {
            root=Path.GetFullPath(runtimeRoot);id=componentId;
            path=Configuration.Within(root,ExperimentalPackages.FileName);
            baseline=ReadBytes();
            bom=baseline.AsSpan().StartsWith(new byte[]{239,187,191});
            original=new UTF8Encoding(false,true).GetString(baseline).TrimStart('\uFEFF');
            Enabled=Registration(original).Enabled;
        }
        private byte[] ReadBytes()
        {
            Configuration.Within(root,ExperimentalPackages.FileName);
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length>1024*1024)throw new InvalidDataException("wo_packages.ini is too large.");
            var bytes=new byte[checked((int)stream.Length)];stream.ReadExactly(bytes);return bytes;
        }
        private ExperimentalPackageEntry Registration(string text)
        {
            ExperimentalPackages.Validate(text);
            var component=ExperimentalPackages.Parse(text).SingleOrDefault(x=>x.Id.Equals(id,StringComparison.OrdinalIgnoreCase))
                ??throw new InvalidDataException("This component is no longer registered. Refresh the component pages.");
            if(!File.Exists(Configuration.Within(root,component.Binary)))
                throw new IOException("The registered component DLL is missing: "+component.Binary);
            return component;
        }
        // The page owns the preparation lease and the selected-installation guard.
        internal void Save(bool enabled)
        {
            if(!ReadBytes().SequenceEqual(baseline))throw new IOException("The component registrations changed. Reopen this page before changing the switch.");
            Registration(original);
            string updated=ThirdPartyDlls.RewriteEnabled(original,id,enabled);
            if(Registration(updated).Enabled!=enabled)throw new InvalidDataException("The component switch could not be updated.");
            if(updated!=original)ThirdPartyDlls.SaveConfiguration(path,updated,original,bom);
            original=updated;baseline=Encoding.UTF8.GetBytes((bom?"\uFEFF":"")+updated);Enabled=enabled;
        }
    }
}
