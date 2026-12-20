using System.Security.Cryptography;

namespace WorldOverhaul.Injector;

internal sealed record ComponentPackage(string Folder, ComponentManifest Manifest);
internal sealed record InstallFile(string Operation,string Source,string Destination,string Sha256);

internal sealed class ComponentInstaller
{
    private readonly string root;
    private readonly List<InstallFile> files = [];
    private readonly Dictionary<InstallFile,ComponentSettings> comparedDefaults = [];
    private readonly List<string> directories = [], removals = [], resets = [];
    private readonly HashSet<string> directoryRemovals = new(StringComparer.OrdinalIgnoreCase);
    private ComponentInstaller(string root) { this.root = root; }

    public static ComponentInstaller Inspect(string runtimeRoot,IEnumerable<ComponentPackage> packages,IEnumerable<BranchDll>? branchDlls = null)
    {
        var plan = new ComponentInstaller(Path.GetFullPath(runtimeRoot));
        var destinations = new List<(ComponentPackage Owner, ManifestOperation Action)>();
        foreach (var package in packages)
        foreach (var op in package.Manifest.Operations)
        {
            // Older manifests could supply or retire the root registry as a single file.
            // The launcher now owns it. Their other operations still apply normally.
            if (op.Files == null && op.Operation is not ("create-dir" or "remove-dir" or "compare") &&
                op.Destination.Equals(ExperimentalPackages.FileName,StringComparison.OrdinalIgnoreCase))
                continue;
            bool directory = op.Files != null || op.Operation == "create-dir";
            foreach (var (owner,previous) in destinations)
            {
                if (!PackagePaths.Overlaps(previous.Destination,op.Destination)) continue;
                bool same = previous.Destination.Equals(op.Destination,StringComparison.OrdinalIgnoreCase);
                bool child = op.Destination.StartsWith(previous.Destination + "/",StringComparison.OrdinalIgnoreCase);
                // Only an earlier operation in this package may prepare a replacement.
                if (ReferenceEquals(owner,package) && op.Operation is not ("remove" or "remove-dir"))
                {
                    if (previous.Operation == "create-dir" && (child || (same && op.Files != null))) continue;
                    // A settings file can sit beside other files in a listed directory.
                    // Expanded file destinations must still be disjoint, in either order.
                    if ((op.Operation == "compare" || previous.Operation == "compare") &&
                        ((same && op.Files != null && previous.Files != null) ||
                         (child && previous.Files != null && op.Source != null) ||
                         (!child && !same && op.Files != null && previous.Source != null))) continue;
                    if (op.Operation == "compare" && previous.Operation is ("remove" or "remove-dir"))
                        throw new InvalidDataException("Cannot reset and compare the same settings: " + op.Destination);
                    if ((previous.Operation == "remove-dir" && (child || (same && directory))) ||
                        (previous.Operation == "remove" && same && op.Operation != "create-dir"))
                    {
                        if (plan.removals.Remove(previous.Destination)) plan.resets.Add(previous.Destination);
                        continue;
                    }
                }
                throw new InvalidDataException("Conflicting component operations at " + op.Destination);
            }
            destinations.Add((package,op));
            string destination = plan.TargetPath(op.Destination,directory,planning:true);
            if (op.Operation is "remove" or "remove-dir")
            {
                if (op.Operation == "remove-dir") plan.directoryRemovals.Add(op.Destination);
                plan.removals.Add(op.Destination);
                plan.CheckRemoval(destination,op.Operation == "remove-dir");
                continue;
            }
            if (directory)
            {
                if (!plan.IsResetFile(op.Destination) && File.Exists(destination)) throw new IOException("Expected a directory: " + destination);
                plan.directories.Add(op.Destination);
                if (op.Files == null) continue;
                var sourceDirectory = PackagePaths.Resolve(package.Folder,op.Source!);
                if (!Directory.Exists(sourceDirectory)) throw new IOException("Missing package directory: " + op.Source);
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
        foreach (var path in paths.Concat(plan.directories))
        {
            string parent = path;
            while (parent.LastIndexOf('/') is int slash && slash >= 0)
            {
                parent = parent[..slash];
                if (paths.Contains(parent)) throw new InvalidDataException("A manifest file is another file's parent.");
            }
        }
        if (plan.directories.Any(paths.Contains)) throw new InvalidDataException("A manifest file is also a directory.");
        return plan;
    }
    private string TargetPath(string relative,bool directory = false,bool planning = false)
    {
        PackagePaths.Destination(relative,directory);
        // A reset may change a file into a directory below the cleared tree.
        // Check the old tree at the removal, then resolve each actual write again.
        string target = planning && IsResetFile(relative) ? Configuration.Within(root,relative) : PackagePaths.Resolve(root,relative);
        // An expanded 8.3 alias could let a second operation overwrite a
        // compared file under another name. Recheck at write time too.
        if (OperatingSystem.IsWindows() && relative.Contains('~'))
        {
            string resolved = Path.GetRelativePath(root,target).Replace('\\','/');
            PackagePaths.Destination(resolved,directory);
            if (!relative.Equals(resolved,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use the full component destination name: " + relative);
        }
        return target;
    }
    private void AddFile(string operation,string source,string destination,string hash)
    {
        string target = TargetPath(destination,planning:true);
        if (operation == "compare" && (destination.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) ||
            destination.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Compare requires a settings file: " + destination);
        if (!File.Exists(source)) throw new IOException("Missing package file: " + source);
        if (!IsResetFile(destination) && Directory.Exists(target)) throw new IOException("Expected a file: " + target);
        files.Add(new(operation,source,destination,hash));
    }
    private static string Hash(string path) { using var stream = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read); return Convert.ToHexString(SHA256.HashData(stream)); }
    private static ComponentSettings VerifiedDefaults(InstallFile file, byte[] bytes)
    {
        if (Convert.ToHexString(SHA256.HashData(bytes)) != file.Sha256)
            throw new InvalidDataException("Package hash mismatch: " + file.Source);
        return new ComponentSettings(bytes, file.Destination, defaults:true);
    }
    private void CheckRemoval(string target,bool directoryOnly = false)
    {
        if (directoryOnly && File.Exists(target)) throw new IOException("Expected a directory: " + target);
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
    private void Remove(string relative)
    {
        string target = TargetPath(relative);
        bool directoryOnly = directoryRemovals.Contains(relative);
        CheckRemoval(target,directoryOnly);
        if (Directory.Exists(target)) Directory.Delete(target,true);
        else if (!directoryOnly && File.Exists(target)) File.Delete(target);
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
            var merges = new Dictionary<InstallFile,(byte[]? Original, byte[] Contents)>();
            comparedDefaults.Clear();
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                string target = TargetPath(file.Destination,planning:true);
                string temp = Configuration.Within(staging,(checkedFiles++).ToString());
                using (var source = File.Open(file.Source,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var output = File.Create(temp))
                {
                    byte[] buffer = new byte[1024 * 1024]; int count;
                    while ((count = source.Read(buffer)) != 0) { token.ThrowIfCancellationRequested(); output.Write(buffer,0,count); }
                }
                bool needed;
                if (file.Operation == "compare")
                {
                    // Always use the verified snapshot, even if Steam replaces the package mid-install.
                    byte[] source = File.ReadAllBytes(temp);
                    var defaults = VerifiedDefaults(file, source);
                    comparedDefaults.Add(file, defaults);
                    byte[]? original = File.Exists(target) ? File.ReadAllBytes(target) : null;
                    byte[]? merged = original == null ? source : new ComponentSettings(original, target).Merge(defaults);
                    needed = merged != null;
                    if (merged != null) merges.Add(file, (original, merged));
                }
                else
                {
                    if (Hash(temp) != file.Sha256) throw new InvalidDataException("Package hash mismatch: " + file.Source);
                    needed = IsResetFile(file.Destination) || !File.Exists(target) || ((file.Operation == "update" || overwriteCopyOnly) && Hash(target) != file.Sha256);
                }
                if (needed)
                {
                    if (File.Exists(target) && (file.Operation != "copy-only" || overwriteCopyOnly)) { using var check = File.Open(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None); }
                    staged.Add(file,temp);
                }
                report($"Verifying component files · {checkedFiles}/{files.Count}");
            }
            foreach (var relative in removals.Concat(resets)) CheckRemoval(TargetPath(relative),directoryRemovals.Contains(relative));
            // Replacement payloads have all been staged and verified before resetting directories.
            foreach (var relative in resets)
            {
                token.ThrowIfCancellationRequested();
                Remove(relative);
                report("Reset component directory · " + relative);
            }
            int done = 0;
            foreach (var directory in directories) { token.ThrowIfCancellationRequested(); Directory.CreateDirectory(TargetPath(directory,true)); }
            foreach (var (file,temp) in staged)
            {
                token.ThrowIfCancellationRequested(); string target = TargetPath(file.Destination);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (merges.TryGetValue(file, out var merge))
                    Configuration.SaveAtomicBytes(target, merge.Contents, overwrite:merge.Original != null, expectedContents:merge.Original);
                else if (file.Operation == "copy-only" && !overwriteCopyOnly && !IsResetFile(file.Destination))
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
                token.ThrowIfCancellationRequested(); Remove(relative);
                report("Removed obsolete component path · " + relative);
            }
            Verify(overwriteCopyOnly);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging,true); }
    }
    private bool IsResetFile(string path) => resets.Any(r => path.Equals(r,StringComparison.OrdinalIgnoreCase)||path.StartsWith(r + "/",StringComparison.OrdinalIgnoreCase));
    public void Verify(bool verifyCopyOnly = false)
    {
        foreach (var directory in directories) if (!Directory.Exists(TargetPath(directory,true))) throw new IOException("Missing installed directory: " + directory);
        foreach (var file in files)
        {
            string target = TargetPath(file.Destination);
            if (file.Operation == "compare")
            {
                if (!comparedDefaults.TryGetValue(file, out var defaults))
                    defaults = VerifiedDefaults(file, File.ReadAllBytes(file.Source));
                if (new ComponentSettings(File.ReadAllBytes(target), target).Merge(defaults) != null)
                    throw new IOException("Installed settings do not match the supported keys: " + file.Destination);
                continue;
            }
            if (!File.Exists(target) || ((file.Operation == "update" || verifyCopyOnly || IsResetFile(file.Destination)) && Hash(target) != file.Sha256)) throw new IOException("Installed component file is not ready: " + file.Destination);
        }
        foreach (var removal in removals)
        {
            string target = TargetPath(removal);
            if (File.Exists(target) || Directory.Exists(target)) throw new IOException("Obsolete component path remains: " + removal);
        }
    }
}
