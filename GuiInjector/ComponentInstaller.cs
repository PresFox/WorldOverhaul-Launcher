using System.Security.Cryptography;

namespace WorldOverhaul.Injector;

internal sealed record ComponentPackage(string Folder, ComponentManifest Manifest);
internal sealed record InstallFile(string Operation,string Source,string Destination,string Sha256);

internal sealed class ComponentInstaller
{
    private readonly string root;
    private readonly List<InstallFile> files = [];
    private readonly List<string> directories = [], removals = [], resets = [];
    private ComponentInstaller(string root) { this.root = root; }

    public static ComponentInstaller Inspect(string runtimeRoot,IEnumerable<ComponentPackage> packages,IEnumerable<BranchDll>? branchDlls = null)
    {
        var plan = new ComponentInstaller(Path.GetFullPath(runtimeRoot));
        var destinations = new List<string>();
        foreach (var package in packages)
        foreach (var op in package.Manifest.Operations)
        {
            // Older manifests could supply or retire the root registry as a single file.
            // The launcher now owns it. Their other operations still apply normally.
            if (op.Files == null && op.Destination.Equals(ExperimentalPackages.FileName,StringComparison.OrdinalIgnoreCase))
                continue;
            PackagePaths.Destination(op.Destination);
            var replacements=package.Manifest.Operations.Where(x=>x.Destination.Equals(op.Destination,StringComparison.OrdinalIgnoreCase)).ToArray();
            if (op.Operation == "remove" && replacements.Length==2 && ReferenceEquals(replacements[0],op) && replacements[1].Operation is ("copy-only" or "update"))
            {
                if (destinations.Any(d => PackagePaths.Overlaps(d,op.Destination))) throw new InvalidDataException("Conflicting directory reset.");
                plan.resets.Add(op.Destination);
                plan.CheckRemoval(plan.TargetPath(op.Destination));
                continue;
            }
            if (destinations.Any(d => PackagePaths.Overlaps(d,op.Destination))) throw new InvalidDataException("Conflicting component operations at " + op.Destination);
            destinations.Add(op.Destination);
            string destination = plan.TargetPath(op.Destination);
            if (op.Operation == "remove") { plan.removals.Add(op.Destination); plan.CheckRemoval(destination); continue; }
            if (op.Files != null)
            {
                if (File.Exists(destination)) throw new IOException("Expected a directory: " + destination);
                var sourceDirectory = PackagePaths.Resolve(package.Folder,op.Source!);
                if (!Directory.Exists(sourceDirectory)) throw new IOException("Missing package directory: " + op.Source);
                plan.directories.Add(op.Destination);
                foreach (var file in op.Files)
                    plan.AddFile(op.Operation,PackagePaths.Resolve(sourceDirectory,file.Path),op.Destination + "/" + file.Path,file.Sha256);
            }
            else plan.AddFile(op.Operation,PackagePaths.Resolve(package.Folder,op.Source!),op.Destination,op.Sha256!);
        }
        if(branchDlls != null) {
            var dllPaths=branchDlls.Select(d=>d.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<plan.files.Count;i++)if(dllPaths.Contains(plan.files[i].Destination))plan.files[i]=plan.files[i] with { Operation="update" };
        }
        // A file cannot also be another file's parent, including inside one directory operation.
        if (plan.files.Count > 10000) throw new InvalidDataException("Preparation exceeds 10,000 files.");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in plan.files) if (!paths.Add(file.Destination)) throw new InvalidDataException("Duplicate manifest destination.");
        foreach (var file in plan.files)
        {
            string parent = file.Destination;
            while (parent.LastIndexOf('/') is int slash && slash >= 0)
            {
                parent = parent[..slash];
                if (paths.Contains(parent)) throw new InvalidDataException("A manifest file is another file's parent.");
            }
        }
        return plan;
    }
    private string TargetPath(string relative)
    {
        string target = PackagePaths.Resolve(root,relative);
        // Windows expands an existing 8.3 alias in GetFullPath. Check the
        // resulting destination too, including when a plan is applied later.
        if (OperatingSystem.IsWindows() && relative.Contains('~'))
            PackagePaths.Destination(Path.GetRelativePath(root,target).Replace('\\','/'));
        return target;
    }
    private void AddFile(string operation,string source,string destination,string hash)
    {
        PackagePaths.Destination(destination);
        string target = TargetPath(destination);
        if (!File.Exists(source)) throw new IOException("Missing package file: " + source);
        if (Directory.Exists(target)) throw new IOException("Expected a file: " + target);
        files.Add(new(operation,source,destination,hash));
    }
    private static string Hash(string path) { using var stream = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read); return Convert.ToHexString(SHA256.HashData(stream)); }
    private void CheckRemoval(string target)
    {
        if (File.Exists(target)) { using var check = File.Open(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None); }
        else if (Directory.Exists(target))
        {
            foreach (var child in Directory.EnumerateFileSystemEntries(target))
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) throw new IOException("Removal contains a linked path.");
                CheckRemoval(child);
            }
        }
    }
    public void Apply(Action<string> report,CancellationToken token,bool overwriteCopyOnly = false)
    {
        token.ThrowIfCancellationRequested();
        string settingsPath=InjectorConfiguration.SettingsPath(root);
        if(File.Exists(settingsPath) && InjectorConfiguration.Parse(File.ReadAllText(settingsPath)).IsDev) {
            report("Development mode: Workshop file copying, updates and removals are disabled.");
            return;
        }
        // Stage and hash every source before making any runtime changes. Workshop may update concurrently.
        string staging = Path.Combine(Path.GetTempPath(),"WorldOverhaul-preparation-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var staged = new Dictionary<InstallFile,string>(); int checkedFiles = 0;
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                string target = TargetPath(file.Destination);
                bool needed = IsResetFile(file.Destination) || !File.Exists(target) || ((file.Operation == "update" || overwriteCopyOnly) && Hash(target) != file.Sha256);
                string temp = Configuration.Within(staging,(checkedFiles++).ToString());
                using (var source = File.Open(file.Source,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var output = File.Create(temp))
                {
                    byte[] buffer = new byte[1024 * 1024]; int count;
                    while ((count = source.Read(buffer)) != 0) { token.ThrowIfCancellationRequested(); output.Write(buffer,0,count); }
                }
                if (Hash(temp) != file.Sha256) throw new InvalidDataException("Package hash mismatch: " + file.Source);
                if (needed)
                {
                    if (File.Exists(target) && (file.Operation == "update" || overwriteCopyOnly)) { using var check = File.Open(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None); }
                    staged.Add(file,temp);
                }
                report($"Verifying component files · {checkedFiles}/{files.Count}");
            }
            foreach (var relative in removals.Concat(resets)) CheckRemoval(TargetPath(relative));
            // Replacement payloads have all been staged and verified before resetting directories.
            foreach (var relative in resets)
            {
                token.ThrowIfCancellationRequested();
                string target = TargetPath(relative);
                CheckRemoval(target);
                if (Directory.Exists(target)) Directory.Delete(target,true);
                else if (File.Exists(target)) File.Delete(target);
                report("Reset component directory · " + relative);
            }
            int done = 0;
            foreach (var directory in directories) { token.ThrowIfCancellationRequested(); Directory.CreateDirectory(TargetPath(directory)); }
            foreach (var (file,temp) in staged)
            {
                token.ThrowIfCancellationRequested(); string target = TargetPath(file.Destination);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (file.Operation == "copy-only" && !overwriteCopyOnly && !IsResetFile(file.Destination))
                {
                    try { File.Move(temp,target,false); }
                    catch (IOException) when (File.Exists(target)) { /* Preserve a local file created concurrently. */ }
                }
                else File.Move(temp,target,true);
                report($"Installing component files · {++done}/{staged.Count}");
            }
            // Explicit removals follow verified copies; absent targets are already complete.
            foreach (var relative in removals)
            {
                token.ThrowIfCancellationRequested(); string target = TargetPath(relative); CheckRemoval(target);
                if (Directory.Exists(target)) Directory.Delete(target,true); else if (File.Exists(target)) File.Delete(target);
                report("Removed obsolete component path · " + relative);
            }
            Verify(overwriteCopyOnly);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging,true); }
    }
    private bool IsResetFile(string path) => resets.Any(r => path.Equals(r,StringComparison.OrdinalIgnoreCase)||path.StartsWith(r + "/",StringComparison.OrdinalIgnoreCase));
    public void Verify(bool verifyCopyOnly = false)
    {
        foreach (var directory in directories) if (!Directory.Exists(TargetPath(directory))) throw new IOException("Missing installed directory: " + directory);
        foreach (var file in files)
        {
            string target = TargetPath(file.Destination);
            if (!File.Exists(target) || ((file.Operation == "update" || verifyCopyOnly || IsResetFile(file.Destination)) && Hash(target) != file.Sha256)) throw new IOException("Installed component file is not ready: " + file.Destination);
        }
        foreach (var removal in removals)
        {
            string target = TargetPath(removal);
            if (File.Exists(target) || Directory.Exists(target)) throw new IOException("Obsolete component path remains: " + removal);
        }
    }
}
