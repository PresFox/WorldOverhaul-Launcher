using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class DevelopmentArtifacts
{
    internal const string BuildConfiguration="RelWithDebInfo";
    internal static IEnumerable<string> Binaries(string text) {
        bool binaries=false;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string raw in text.Split('\n')) {
            string line=raw.Trim();if(line.Length==0||line.StartsWith('#'))continue;
            if(line.StartsWith('[')&&line.EndsWith(']')) {
                string section=line[1..^1];binaries=section.StartsWith("component.",StringComparison.OrdinalIgnoreCase)||section.StartsWith("package.",StringComparison.OrdinalIgnoreCase);continue;
            }
            if(!binaries)continue;
            var match=Regex.Match(line,@"^binary\s*=\s*(.*)$",RegexOptions.IgnoreCase);
            if(!match.Success)continue;
            string path=match.Groups[1].Value.Trim().Replace('\\','/');
            if(path.Length==0)throw new IOException("Empty development component binary path.");
            if(seen.Add(path))yield return path;
        }
    }
    internal static string BuildRoot(string gameRoot,string branch = "stable") => Path.Combine(gameRoot,
        branch.Equals("experimental",StringComparison.OrdinalIgnoreCase) ? "WorldOverhaul_build_experimental/main" : "WorldOverhaul_build");
    internal static void Sync(string gameRoot,Action<string> report,string branch = "stable") {
        string runtime=Path.Combine(gameRoot,"WorldOverhaul"),build=BuildRoot(gameRoot,branch);
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Add(string source,string target,bool required) {
            if(!File.Exists(source)) {
                if(required)throw new IOException($"Required {BuildConfiguration} build artifact is missing: {source}. Build it before pressing Play.");
                report("No development build artifact; preserving installed file: "+target);return;
            }
            files[target]=source;
        }
        bool experimental=branch.Equals("experimental",StringComparison.OrdinalIgnoreCase);
        string configuration=File.ReadAllText(Path.Combine(runtime,experimental?ExperimentalPackages.FileName:"configuration.ini"));
        if(experimental)ExperimentalPackages.Validate(configuration);
        foreach(string name in experimental?new[]{"WorldOverhaulLoader"}:new[]{"WorldOverhaulLoader","WorldOverhaul"})foreach(string extension in new[]{".dll",".pdb"})
            Add(Configuration.Within(build,$"bin/{BuildConfiguration}/{name}{extension}"),Configuration.Within(runtime,(name=="WorldOverhaulLoader"?"":"bin/")+name+extension),true);
        string? coreBinary=experimental?ExperimentalPackages.Parse(configuration).Single(e=>e.Id.Equals("core",StringComparison.OrdinalIgnoreCase)).Binary:null;
        IEnumerable<string> binaries=experimental?ExperimentalPackages.Parse(configuration).Select(e=>e.Binary):Binaries(configuration);
        foreach(string binary in binaries) {
            string target=Configuration.Within(runtime,binary);
            string source=Configuration.Within(build,Path.Combine(experimental?"bin":Path.GetDirectoryName(binary)??"",BuildConfiguration,Path.GetFileName(binary)));
            if(experimental && binary.Equals(coreBinary,StringComparison.OrdinalIgnoreCase)) { Add(source,target,true); Add(Path.ChangeExtension(source,".pdb"),Path.ChangeExtension(target,".pdb"),true); continue; }
            if(!File.Exists(source)){report("No development build artifact; preserving installed file: "+target);continue;}
            Add(source,target,true);Add(Path.ChangeExtension(source,".pdb"),Path.ChangeExtension(target,".pdb"),experimental);
        }
        string Hash(string path){using var file=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(file));}
        var changes=files.Where(f=>!File.Exists(f.Key)||Hash(f.Key)!=Hash(f.Value)).ToArray();
        if(changes.Length==0){report($"Installed development DLLs and symbols match {BuildConfiguration} builds.");return;}
        // Stage and retain backups before replacing any runtime file. A locked
        // DLL or failed copy aborts launch and rolls back completed replacements.
        string staging=Path.Combine(build,"launcher-sync",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(staging);
        var completed=new List<(string Target,string? Backup)>();
        try {
            for(int i=0;i<changes.Length;i++)File.Copy(changes[i].Value,Path.Combine(staging,i+".new"));
            for(int i=0;i<changes.Length;i++) {
                string target=changes[i].Key;Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? backup=File.Exists(target)?Path.Combine(staging,i+".old"):null;
                if(backup!=null)File.Copy(target,backup);
                // Record before copying so even a partially failed overwrite is restored.
                completed.Add((target,backup));
                File.Copy(Path.Combine(staging,i+".new"),target,true);
                report($"Synchronized {BuildConfiguration}: {Path.GetRelativePath(runtime,target)}");
            }
        } catch(Exception failure) {
            var rollbackErrors=new List<Exception>();
            foreach(var item in completed.AsEnumerable().Reverse())try {
                if(item.Backup!=null)File.Copy(item.Backup,item.Target,true);else File.Delete(item.Target);
            }catch(Exception error){rollbackErrors.Add(error);}
            if(rollbackErrors.Count>0)throw new IOException("Development synchronization failed; backups retained at "+staging,new AggregateException(new[]{failure}.Concat(rollbackErrors)));
            throw;
        }
        // Successful copy or rollback leaves only task-owned staging artifacts.
        Directory.Delete(staging,true);
    }
}
