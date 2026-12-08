using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// One standalone Loader component registration that the launcher shows as a
// third-party DLL mod. This is configuration state, not a claim that the
// component is loaded or running.
internal sealed record DllModEntry(string Id, string Binary, bool Enabled, long? LoadOrder, string? AbsolutePath, string? PathError, DllInspection Inspection)
{
    internal string FileName
    {
        get
        {
            string normalized = Binary.Replace('\\','/');
            int slash = normalized.LastIndexOf('/');
            return slash < 0 ? normalized : normalized[(slash + 1)..];
        }
    }

    internal bool Usable => PathError == null && Inspection.Valid;

    internal string Detail => PathError
        ?? (Inspection.Valid
            ? DllInspector.NativeStatus + " · " + (Inspection.Version is { Length: > 0 } version ? "v" + version : "no version information")
            : Inspection.Status);
}

// Reads, imports and toggles third-party standalone component registrations in
// the Loader's wo_packages.ini.
//
// The launcher owns registration and activation; the Loader stays authoritative
// for loading. Files are inspected statically only: the launcher never maps,
// loads or executes a candidate DLL, so dependencies, ABI compatibility and
// runtime behaviour remain unverified.
internal static class ThirdPartyDlls
{
    internal const string PageId = "dll_mods";
    internal const string PageLabel = "DLL mods";

    // Loader-owned, packaged and reserved registrations are not third-party mods.
    // The same predicate gates listing, enabling and importing, so a stale row can
    // never switch a mapping that became feed-managed or packaged.
    // `workshopmanager` and `workshopManager.dll` stay reserved even though the
    // standalone DLL is retired: the Loader built-in filter owns that identity,
    // so a stale first-party registration or leftover binary is not re-admitted
    // or listed as a third-party mod.
    private static readonly HashSet<string> ProtectedIds = new(StringComparer.OrdinalIgnoreCase)
        { "loader","core","workshopmanager","world_overhaul","worldoverhaul" };
    private static readonly HashSet<string> ProtectedFileNames = new(StringComparer.OrdinalIgnoreCase)
        { "core.dll","wo_core.dll","WorldOverhaulLoader.dll","WorldOverhaul.dll","workshopManager.dll","easy_start.dll","WorldOverhaul.Injector.dll" };
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        { "CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9" };
    private const string LoaderFileName = "WorldOverhaulLoader.dll";
    private static readonly HashSet<string> ReservedBinaries = new(StringComparer.OrdinalIgnoreCase)
        { "core.dll","wo_core.dll","WorldOverhaul.dll","workshopManager.dll" };

    internal static (List<DllModEntry> Entries, string? Warning) Read(string runtimeRoot, InjectorSettings settings)
    {
        RequireAllowed(settings);
        Registry registry;
        try { registry = Load(runtimeRoot); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return ([], "Could not read the Loader configuration: " + ex.Message);
        }
        string? warning = null;
        if (registry.Errors.Count > 0)
        {
            warning = "Ignored invalid Loader registrations: " + registry.Errors[0];
            if (registry.Errors.Count > 1) warning += $" (+{registry.Errors.Count - 1} more)";
        }
        var entries = new List<DllModEntry>();
        foreach (var component in registry.Components)
        {
            if (component.Binary is null || registry.ManagedIds.Contains(component.Id) || IsManaged(component.Id,component.Binary,settings,registry.PackageBinaries)) continue;
            string? absolute = null, pathError = null;
            DllInspection inspection;
            try
            {
                absolute = Configuration.Within(runtimeRoot,component.Binary);
                inspection = DllInspector.InspectComponent(absolute);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                pathError = ex.Message;
                inspection = DllInspection.Broken(ex.Message);
            }
            entries.Add(new(component.Id,component.Binary,component.Enabled,component.LoadOrder,absolute,pathError,inspection));
        }
        return (entries,warning);
    }

    internal static DllModEntry Import(string runtimeRoot, InjectorSettings settings, string sourcePath)
    {
        RequireAllowed(settings);
        string fileName = Path.GetFileName(sourcePath);
        ValidateFileName(fileName);
        string id = ComponentId(fileName);
        FileInfo source;
        try { source = new FileInfo(sourcePath); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException("The selected path is not a valid file path.",ex);
        }
        if (!source.Exists) throw new IOException("The selected file no longer exists.");
        if ((source.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked files cannot be imported. Select the real DLL.");
        if (source.Length == 0 || source.Length > DllInspector.MaxSize) throw new InvalidDataException("The selected DLL is empty or larger than the 64 MiB import limit.");

        // Admission validates the complete registry before anything is staged or
        // copied, so a broken or conflicting registration cannot be extended.
        var registry = RequireValid(Load(runtimeRoot));
        if (registry.Components.Any(c => c.Id.Equals(id,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"Component ID '{id}' is already registered in wo_packages.ini. Rename the DLL or remove the existing section first.");
        if (registry.ManagedIds.Contains(id))
            throw new InvalidDataException($"Component ID '{id}' belongs to an installed package.");
        string directoryName = "bin";
        if (settings.IsDev)
        {
            // Developer builds may use an isolated binary directory. The validated
            // Core registration identifies which directory the installation uses.
            string coreBinary = FindComponent(registry,"core").Binary!;
            directoryName = coreBinary.Split('/')[0];
        }
        string relative = directoryName + "/" + fileName;
        if (registry.Binaries.TryGetValue(relative,out var owner))
            throw new InvalidDataException($"{relative} is already registered to {owner}. Rename the DLL.");
        if (ManagedOwner(relative,settings,registry.PackageBinaries) is { } managedOwner)
            throw new InvalidDataException($"{relative} is reserved for {managedOwner}. Rename the DLL.");
        string target = Configuration.Within(runtimeRoot,relative);
        if (File.Exists(target) || Directory.Exists(target))
            throw new IOException($"{relative} already exists. Remove or rename it first; nothing was overwritten.");
        long loadOrder = NextLoadOrder(registry.Components);

        string staging = Configuration.Within(runtimeRoot,"cache/gui_injector/" + Guid.NewGuid().ToString("N") + ".tmp");
        string? stagingDirectory = Path.GetDirectoryName(staging);
        // Track only the directories this operation creates so cleanup never
        // removes a pre-existing cache directory.
        var created = new List<string>();
        if (stagingDirectory != null)
        {
            for (string? directory = stagingDirectory; directory != null && !Directory.Exists(directory); directory = Path.GetDirectoryName(directory))
                created.Add(directory);
            Directory.CreateDirectory(stagingDirectory);
        }
        DllInspection? inspection = null;
        try
        {
            // Inspect the staged bytes that will be installed, so a change to
            // the selected file after inspection cannot install different bytes.
            CopyBounded(sourcePath,staging);
            inspection = DllInspector.InspectComponent(staging);
            if (!inspection.Valid) throw new InvalidDataException($"Rejected {fileName}: {inspection.Status}.");
            string newline = registry.Text.Contains("\r\n") ? "\r\n" : "\n";
            string section = (registry.Text.Length == 0 || registry.Text.EndsWith('\n') ? "" : newline)
                + $"[component.{id}]{newline}binary={relative}{newline}delay=0{newline}loadOrder={loadOrder.ToString(CultureInfo.InvariantCulture)}{newline}enabled=0{newline}";
            string updated = registry.Text + section;
            RequireValid(Parse(updated,registry.Bom,registry.Path));
            ExperimentalPackages.Validate(updated);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(staging,target,false);
            try { SaveConfiguration(registry.Path,updated,registry.Text,registry.Bom); }
            catch { TryDelete(target); throw; }
        }
        finally
        {
            TryDelete(staging);
            foreach (string directory in created) TryDeleteEmptyDirectory(directory);
        }
        return Read(runtimeRoot,settings).Entries.FirstOrDefault(x => x.Id.Equals(id,StringComparison.OrdinalIgnoreCase))
            ?? new DllModEntry(id,relative,false,loadOrder,target,null,inspection ?? DllInspection.Broken("Not inspected"));
    }

    internal static DllModEntry SetEnabled(string runtimeRoot, InjectorSettings settings, string id, bool enabled)
    {
        RequireAllowed(settings);
        var registry = RequireValid(Load(runtimeRoot));
        var component = FindComponent(registry,id);
        if (component.Binary is null) throw new InvalidDataException($"[component.{component.Id}] is not a standalone DLL registration.");
        if (ProtectedIds.Contains(component.Id) || registry.ManagedIds.Contains(component.Id))
            throw new InvalidDataException($"[component.{component.Id}] is a reserved WorldOverhaul component and cannot be switched here.");
        if (ManagedOwner(component.Binary,settings,registry.PackageBinaries) is { } owner)
            throw new InvalidDataException($"{component.Binary} belongs to {owner} and cannot be switched here.");
        if (enabled)
        {
            // Enabling always revalidates the installed file instead of trusting
            // an earlier listing.
            string target = Configuration.Within(runtimeRoot,component.Binary);
            var inspection = DllInspector.InspectComponent(target);
            if (!inspection.Valid) throw new InvalidDataException($"{Path.GetFileName(component.Binary)} was not enabled: {inspection.Status}.");
        }
        string updated = RewriteEnabled(registry.Text,component.Id,enabled);
        var candidate = RequireValid(Parse(updated,registry.Bom,registry.Path));
        if (FindComponent(candidate,component.Id).Enabled != enabled)
            throw new InvalidDataException($"The enabled flag of [component.{component.Id}] could not be updated.");
        ExperimentalPackages.Validate(updated);
        SaveConfiguration(registry.Path,updated,registry.Text,registry.Bom);
        return Read(runtimeRoot,settings).Entries.FirstOrDefault(x => x.Id.Equals(component.Id,StringComparison.OrdinalIgnoreCase))
            ?? new DllModEntry(component.Id,component.Binary,enabled,component.LoadOrder,null,null,DllInspection.Broken("Not inspected"));
    }

    // Replaces only the value of one existing enabled= flag (case-insensitively,
    // matching the Loader's key handling), or appends one to that section. Every
    // other byte of the file is preserved.
    internal static string RewriteEnabled(string text, string id, bool enabled)
    {
        var span = FindComponentSpan(text,id);
        string body = text[span.Body..span.End];
        var matches = Regex.Matches(body,@"^[\t ]*enabled[\t ]*=[\t ]*(?<value>[^\s]*)",RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (matches.Count > 1) throw new InvalidDataException($"[component.{id}] has more than one enabled flag.");
        if (matches.Count == 1)
        {
            var value = matches[0].Groups["value"];
            if (value.Value is not ("0" or "1")) throw new InvalidDataException($"[component.{id}] enabled must be 0 or 1. Fix wo_packages.ini before changing this component.");
            long offset = span.Body + value.Index;
            return text.Remove((int)offset,value.Length).Insert((int)offset,enabled ? "1" : "0");
        }
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        int insert = span.End;
        string separator = insert > 0 && text[insert - 1] == '\n' ? "" : newline;
        return text.Insert(insert,separator + "enabled=" + (enabled ? "1" : "0") + newline);
    }

    internal static void ValidateFileName(string fileName)
    {
        if (fileName.Length == 0 || fileName.Length > 96) throw new InvalidDataException("Choose a DLL whose file name is 1 to 96 characters.");
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName != Path.GetFileName(fileName))
            throw new InvalidDataException("The selected file name must not contain a directory path.");
        if (!fileName.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose a .dll file.");
        if (fileName != fileName.Trim() || fileName.EndsWith('.') || fileName.Any(char.IsControl)
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("The selected file name contains unsupported characters.");
        if (ReservedNames.Contains(fileName[..^4])) throw new InvalidDataException("The selected file name is a reserved Windows device name.");
        if (ProtectedFileNames.Contains(fileName))
            throw new InvalidDataException(fileName + " is an official WorldOverhaul, Loader or injection binary. Rename the file and package the component differently.");
    }

    internal static string ComponentId(string fileName)
    {
        string stem = fileName.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) ? fileName[..^4] : fileName;
        var builder = new StringBuilder(stem.Length);
        foreach (char character in stem)
        {
            char lowered = char.ToLowerInvariant(character);
            if (lowered is (>= 'a' and <= 'z') or (>= '0' and <= '9')) builder.Append(lowered);
            else if (builder.Length > 0 && builder[^1] != '_') builder.Append('_');
        }
        string id = builder.ToString().Trim('_');
        if (id.Length == 0) throw new InvalidDataException("Cannot derive a component ID from " + fileName + ".");
        if (char.IsAsciiDigit(id[0])) id = "dll_" + id;
        if (id.Length > 64) id = id[..64].TrimEnd('_');
        if (id.Length == 0 || !ComponentSwitches.ValidId(id) || ProtectedIds.Contains(id))
            throw new InvalidDataException("Cannot derive a safe component ID from " + fileName + ". Rename the file.");
        return id;
    }

    private static void RequireAllowed(InjectorSettings settings)
    {
        if (!settings.DllAllowed) throw new InvalidDataException("Third-party DLL mods require DLL mod support enabled in Settings.");
    }

    private static Registry RequireValid(Registry registry)
    {
        if (registry.Errors.Count > 0)
            throw new InvalidDataException("wo_packages.ini has invalid Loader registrations: " + string.Join("; ",registry.Errors.Take(3))
                + (registry.Errors.Count > 3 ? $" (+{registry.Errors.Count - 3} more)" : "") + ".");
        return registry;
    }

    private static Registry Load(string runtimeRoot)
    {
        var (text,bom,path) = ReadConfiguration(runtimeRoot);
        ExperimentalPackages.Validate(text);
        var registry = Parse(text,bom,path);
        string baseline = Configuration.Within(runtimeRoot,ExperimentalPackages.BaselinePath);
        if(File.Exists(baseline))
            foreach(var entry in ExperimentalPackages.Parse(File.ReadAllText(baseline,new UTF8Encoding(false,true))))
            { registry.PackageBinaries.Add(entry.Binary); registry.ManagedIds.Add(entry.Id); }
        return registry;
    }

    // The single managed/reserved predicate used by listing, enabling and
    // importing. Returns the owner when the binary is not third-party owned.
    private static string? ManagedOwner(string binary, InjectorSettings settings, HashSet<string> packageBinaries)
    {
        string normalized = NormalizePath(binary);
        string fileName = Path.GetFileName(normalized);
        if (fileName.Equals(LoaderFileName,StringComparison.OrdinalIgnoreCase)) return "the WorldOverhaul Loader";
        if (ReservedBinaries.Contains(fileName)) return "a reserved WorldOverhaul runtime binary";
        if (settings.BranchDlls.Any(dll => NormalizePath(dll.Path).Equals(normalized,StringComparison.OrdinalIgnoreCase))) return "a feed-managed branch DLL";
        if (packageBinaries.Contains(binary)) return "a registered Loader package";
        return null;
    }

    private static bool IsManaged(string id, string binary, InjectorSettings settings, HashSet<string> packageBinaries)
        => ProtectedIds.Contains(id) || ManagedOwner(binary,settings,packageBinaries) != null;

    private static string NormalizePath(string path) => path.Replace('\\','/').TrimStart('/');

    private static long NextLoadOrder(List<Registration> components)
    {
        if (components.Count == 0) return 0;
        long maximum = components[0].LoadOrder;
        foreach (var component in components) if (component.LoadOrder > maximum) maximum = component.LoadOrder;
        if (maximum == long.MaxValue) throw new InvalidDataException("Component load orders reached the signed 64-bit limit; importing is not possible.");
        return maximum + 1;
    }

    private static Registration FindComponent(Registry registry, string id)
    {
        var matches = registry.Components.Where(x => x.Id.Equals(id,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) throw new InvalidDataException($"Component '{id}' is no longer registered in wo_packages.ini. Reopen the page.");
        if (matches.Length > 1) throw new InvalidDataException($"Component '{id}' is registered more than once in wo_packages.ini. Fix the file first.");
        return matches[0];
    }

    private static SectionSpan FindComponentSpan(string text, string id)
    {
        var matches = SectionSpans(text).Where(x => x.Component && x.Id.Equals(id,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) throw new InvalidDataException($"Component '{id}' is no longer registered in wo_packages.ini. Reopen the page.");
        if (matches.Length > 1) throw new InvalidDataException($"Component '{id}' is registered more than once in wo_packages.ini. Fix the file first.");
        return matches[0];
    }

    private static (string Text, bool Bom, string Path) ReadConfiguration(string runtimeRoot)
    {
        string path = Configuration.Within(runtimeRoot,"wo_packages.ini");
        if (!File.Exists(path)) throw new IOException("Loader wo_packages.ini is missing.");
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length > 1024 * 1024) throw new IOException("Loader wo_packages.ini is too large.");
        if (Array.IndexOf(bytes,(byte)0) >= 0) throw new InvalidDataException("Loader wo_packages.ini contains NUL bytes.");
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        int start = bom ? 3 : 0;
        return (new UTF8Encoding(false,true).GetString(bytes,start,bytes.Length - start),bom,path);
    }

    internal static void SaveConfiguration(string path, string updated, string original, bool bom)
        => Configuration.SaveAtomic(path,(bom ? "\uFEFF" : "") + updated,original);

    private static void CopyBounded(string source, string destination)
    {
        using var input = File.Open(source,FileMode.Open,FileAccess.Read,FileShare.Read);
        using var output = File.Create(destination);
        byte[] buffer = new byte[1024 * 1024];
        long copied = 0;
        int count;
        while ((count = input.Read(buffer,0,buffer.Length)) != 0)
        {
            copied += count;
            if (copied > DllInspector.MaxSize) throw new InvalidDataException("The selected DLL is larger than the 64 MiB import limit.");
            output.Write(buffer,0,count);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteEmptyDirectory(string directory)
    {
        try { if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private sealed record Registration(string Id, string? Binary, string? Package, bool Enabled, long LoadOrder, int Line, bool IsPackage);
    private sealed record Registry(string Text, bool Bom, string Path, List<Registration> Components, List<Registration> Packages, List<string> Errors, HashSet<string> PackageBinaries, Dictionary<string,string> Binaries)
    { internal HashSet<string> ManagedIds { get; } = new(StringComparer.OrdinalIgnoreCase); }
    private sealed record SectionSpan(bool Component, bool Package, bool WellFormed, string Id, int Start, int Body, int End, int Line);

    // Structural admission shared by listing and mutation. Only component and
    // package registrations are validated here: loader settings and unrelated
    // sections are preserved byte for byte and never rewritten.
    private static Registry Parse(string text, bool bom, string path)
    {
        var components = new List<Registration>();
        var packages = new List<Registration>();
        var errors = new List<string>();
        var packageBinaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var binaries = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var componentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var span in SectionSpans(text))
        {
            if (!span.WellFormed)
            {
                errors.Add($"line {span.Line}: unclosed section header");
                continue;
            }
            if (!span.Component && !span.Package) continue;
            string kind = span.Component ? "component" : "package";
            if (!ComponentSwitches.ValidId(span.Id))
            {
                errors.Add($"line {span.Line}: [{kind}.{span.Id}] has an invalid {kind} ID");
                continue;
            }
            if (span.Component ? !componentIds.Add(span.Id) : !packageIds.Add(span.Id))
                errors.Add($"line {span.Line}: duplicate {kind} ID {span.Id}");
            var keys = ReadKeys(text,span,kind,errors,out bool keysValid);
            string? binary = keys.GetValueOrDefault("binary")?.Replace('\\','/'), package = keys.GetValueOrDefault("package");
            bool enabled = false; long loadOrder = 0;
            string? error = keysValid ? null : $"[{kind}.{span.Id}] has an unreadable setting";
            if (span.Component)
            {
                if (binary != null && package != null) error = $"[component.{span.Id}] sets both binary and package";
                else if (binary == null && package == null) error = $"[component.{span.Id}] sets neither binary nor package";
                if (binary != null && !IsCanonicalBinary(binary,out string? binaryError)) error ??= $"[component.{span.Id}] {binaryError}";
                if (binary != null && Path.GetFileName(binary).Equals(LoaderFileName,StringComparison.OrdinalIgnoreCase))
                    error ??= $"[component.{span.Id}] maps the WorldOverhaul Loader binary";
                if (package != null && !ComponentSwitches.ValidId(package)) error ??= $"[component.{span.Id}] has an invalid package ID";
                switch (keys.GetValueOrDefault("enabled"))
                {
                    case null: break;
                    case "0": break;
                    case "1": enabled = true; break;
                    default: error ??= $"[component.{span.Id}] enabled must be 0 or 1"; break;
                }
                if (keys.GetValueOrDefault("delay") is { } delayText && !ulong.TryParse(delayText,NumberStyles.None,CultureInfo.InvariantCulture,out _))
                    error ??= $"[component.{span.Id}] delay must be a non-negative integer";
                if (keys.GetValueOrDefault("loadorder") is { } orderText && !long.TryParse(orderText,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out loadOrder))
                    error ??= $"[component.{span.Id}] loadOrder must be an integer";
            }
            else
            {
                if (package != null || keys.ContainsKey("delay") || keys.ContainsKey("loadorder") || keys.ContainsKey("enabled"))
                    error = $"[package.{span.Id}] only accepts one binary mapping";
                if (binary == null) error ??= $"[package.{span.Id}] has no binary value";
                else if (!IsCanonicalBinary(binary,out string? binaryError)) error ??= $"[package.{span.Id}] {binaryError}";
            }
            if (error != null) { errors.Add($"line {span.Line}: {error}"); continue; }
            var registration = new Registration(span.Id,binary,package,enabled,loadOrder,span.Line,!span.Component);
            if (registration.IsPackage) { packages.Add(registration); packageBinaries.Add(binary!); }
            else components.Add(registration);
            if (binary != null && binaries.TryGetValue(binary,out string? existing))
                errors.Add($"line {span.Line}: [{kind}.{span.Id}] shares the binary {binary} with {existing}");
            else if (binary != null) binaries[binary] = $"[{kind}.{span.Id}]";
        }
        foreach (var component in components.Where(c => c.Package != null))
            if (!packageIds.Contains(component.Package!))
                errors.Add($"line {component.Line}: [component.{component.Id}] references missing package {component.Package}");
        return new(text,bom,path,components,packages,errors,packageBinaries,binaries);
    }

    private static Dictionary<string,string> ReadKeys(string text, SectionSpan span, string kind, List<string> errors, out bool valid)
    {
        valid = true;
        var keys = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        int line = span.Line;
        foreach (Match match in Regex.Matches(text[span.Body..span.End],@"[^\r\n]+"))
        {
            line++;
            string value = match.Value.Trim();
            if (value.Length == 0 || value.StartsWith('#')) continue;
            int equals = value.IndexOf('=');
            if (equals <= 0) { errors.Add($"line {line}: [{kind}.{span.Id}] value is not key=value"); valid = false; continue; }
            string key = value[..equals].Trim().ToLowerInvariant();
            if (key.Length == 0) { errors.Add($"line {line}: [{kind}.{span.Id}] has an empty key"); valid = false; continue; }
            if (key is not ("binary" or "package" or "delay" or "loadorder" or "enabled"))
            {
                errors.Add($"line {line}: [{kind}.{span.Id}] has an unknown {kind} key {key}");
                valid = false;
                continue;
            }
            string setting = value[(equals + 1)..].Trim();
            if (setting.Length == 0) { errors.Add($"line {line}: [{kind}.{span.Id}] {key} cannot be empty"); valid = false; continue; }
            if (!keys.TryAdd(key,setting)) { errors.Add($"line {line}: [{kind}.{span.Id}] repeats {key}"); valid = false; }
        }
        return keys;
    }

    // The Loader accepts standalone DLLs directly in either component directory.
    private static bool IsCanonicalBinary(string value, out string? error)
    {
        error = null;
        if (value.Length > 240) { error = "binary path is too long"; return false; }
        if (Path.IsPathRooted(value)) { error = "binary path must be relative to the WorldOverhaul root"; return false; }
        if (value.Contains('\\')) { error = "binary path must use forward slashes"; return false; }
        if (value.Any(c => char.IsControl(c) || "<>:\"|?*".Contains(c))) { error = "binary path contains unsupported characters"; return false; }
        var parts = value.Split('/');
        if (parts.Length != 2 || !ExperimentalPackages.IsBinaryDirectory(parts[0])) { error = "binary path must be directly in bin/ or bin-exp/"; return false; }
        if (parts[1].Length == 0 || parts[1] is "." or ".." || parts[1].EndsWith('.') || parts[1].EndsWith(' '))
        {
            error = "binary path has an invalid segment";
            return false;
        }
        if (!value.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) { error = "binary path must name a .dll file"; return false; }
        return true;
    }

    private static List<SectionSpan> SectionSpans(string text)
    {
        var headers = new List<(bool Component, bool Package, bool WellFormed, string Id, int Start, int Body, int Line)>();
        int line = 0;
        foreach (Match match in Regex.Matches(text,@"[^\r\n]+"))
        {
            line++;
            string trimmed = match.Value.Trim().TrimStart('\uFEFF');
            if (!trimmed.StartsWith('[')) continue;
            if (!trimmed.EndsWith(']')) { headers.Add((false,false,false,"",match.Index,match.Index + match.Length,line)); continue; }
            string header = trimmed[1..^1].Trim();
            bool component = header.StartsWith("component.",StringComparison.OrdinalIgnoreCase);
            bool package = header.StartsWith("package.",StringComparison.OrdinalIgnoreCase);
            headers.Add((component,package,true,component ? header[10..].Trim() : package ? header[8..].Trim() : "",match.Index,match.Index + match.Length,line));
        }
        var spans = new List<SectionSpan>(headers.Count);
        for (int index = 0; index < headers.Count; index++)
        {
            var header = headers[index];
            int end = index + 1 < headers.Count ? headers[index + 1].Start : text.Length;
            spans.Add(new(header.Component,header.Package,header.WellFormed,header.Id,header.Start,header.Body,end,header.Line));
        }
        return spans;
    }
}
