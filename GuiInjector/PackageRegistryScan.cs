using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal static class PackageRegistryScan
{
    private const int MaxRegistryBytes = 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private sealed record FileStamp(string Relative, long Size, DateTime WriteTime);

    // Preparation holds its installation lease across file installation and reconciliation.
    // Validate the candidate before publishing even when it would be a byte-for-byte no-op.
    internal static bool Reconcile(string runtimeRoot, CancellationToken token, Action<string>? validateProspective = null)
    {
        token.ThrowIfCancellationRequested();
        string path = Configuration.Within(runtimeRoot, ExperimentalPackages.FileName);
        byte[]? original = ReadRegistry(path);
        bool bom = original?.AsSpan().StartsWith(Encoding.UTF8.Preamble) == true;
        string originalText = original is null ? "" : Utf8.GetString(original.AsSpan(bom ? 3 : 0));
        var existing = ExperimentalPackages.Parse(originalText);
        var files = Snapshot(runtimeRoot, existing, token);
        var aliases = new Dictionary<string,string>(Names);
        var discovered = Discover(runtimeRoot, existing, files, aliases, token);
        string text = Compose(originalText, existing, discovered, aliases);
        ExperimentalPackages.Validate(text);
        byte[] output = Utf8.GetBytes(bom ? "\uFEFF" + text : text);
        if (output.Length > MaxRegistryBytes) throw new InvalidDataException("Generated wo_packages.ini exceeds 1 MiB.");
        token.ThrowIfCancellationRequested();
        validateProspective?.Invoke(text);
        token.ThrowIfCancellationRequested();
        if (!files.SequenceEqual(Snapshot(runtimeRoot, existing, token)))
            throw new IOException("Component DLLs changed during preparation. Retry the scan.");

        bool changed = original is null || !original.AsSpan().SequenceEqual(output);
        string? temporary = null;
        try
        {
            if (changed)
            {
                temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(output);
            }
            byte[]? current = ReadRegistry(Configuration.Within(runtimeRoot, ExperimentalPackages.FileName));
            if ((current is null) != (original is null) || (current is not null && !current.AsSpan().SequenceEqual(original)))
                throw new IOException("wo_packages.ini changed during preparation. Reload it before retrying.");
            token.ThrowIfCancellationRequested();
            if (changed) File.Move(temporary!, path, overwrite: original is not null);
            return changed;
        }
        finally { if (temporary != null && File.Exists(temporary)) File.Delete(temporary); }
    }

    private static byte[]? ReadRegistry(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxRegistryBytes) throw new InvalidDataException("wo_packages.ini exceeds 1 MiB.");
            byte[] bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
    }

    private static List<FileStamp> Snapshot(string root, IReadOnlyList<ExperimentalPackageEntry> existing, CancellationToken token)
    {
        var files = new List<FileStamp>();
        string bin = Configuration.Within(root, "bin");
        try
        {
            if ((File.GetAttributes(bin) & FileAttributes.ReparsePoint) != 0) throw new IOException("The component bin folder is linked.");
            foreach (string file in Directory.GetFiles(bin))
            {
                token.ThrowIfCancellationRequested();
                if (Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                    files.Add(Stamp(root, "bin/" + Path.GetFileName(file)));
            }
        }
        catch (FileNotFoundException) when (!Directory.Exists(bin)) { }
        catch (DirectoryNotFoundException) when (!Directory.Exists(bin)) { }
        // Only explicitly registered bin-exp files carry forward from older installations.
        foreach (var entry in existing.Where(e => e.Binary.StartsWith("bin-exp/", StringComparison.OrdinalIgnoreCase)))
        {
            token.ThrowIfCancellationRequested();
            try { files.Add(Stamp(root, entry.Binary)); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        files.Sort((left,right) => Names.Compare(left.Relative,right.Relative));
        return files;
    }

    private static FileStamp Stamp(string root, string relative)
    {
        string path = Configuration.Within(root, relative);
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Expected an ordinary component file: " + relative);
        var info = new FileInfo(path);
        return new(relative,info.Length,info.LastWriteTimeUtc);
    }

    private static Dictionary<string,string> Discover(string root, IReadOnlyList<ExperimentalPackageEntry> existing,
        List<FileStamp> files, Dictionary<string,string> aliases, CancellationToken token)
    {
        var result = new Dictionary<string,string>(Names);
        var byPath = existing.ToDictionary(entry => entry.Binary, Names);
        // Final bin candidates take precedence over a legacy registration with the same identity.
        foreach (var file in files.OrderBy(f => f.Relative.StartsWith("bin-exp/", StringComparison.OrdinalIgnoreCase)))
        {
            token.ThrowIfCancellationRequested();
            bool legacy = file.Relative.StartsWith("bin-exp/", StringComparison.OrdinalIgnoreCase);
            byPath.TryGetValue(file.Relative, out var previous);
            if (previous is null && Names.Equals(Path.GetFileName(file.Relative),"workshopManager.dll")) continue;
            if (legacy && previous != null && result.ContainsKey(previous.Id)) continue;
            var inspection = DllInspector.InspectComponent(Configuration.Within(root,file.Relative));
            string? id = inspection.ComponentId;
            if (!inspection.Valid)
            {
                if (previous is null)
                {
                    if (inspection.Status is "Missing file" or "File cannot be read" or "File changed while it was read")
                        throw new IOException($"Could not inspect {file.Relative}: {inspection.Status}. Retry preparation.");
                    continue; // An ordinary native dependency is not a Loader component.
                }
                if (previous.Enabled)
                    throw new InvalidDataException($"Enabled component '{previous.Id}' cannot be used at {file.Relative}: {inspection.Status}. Repair the DLL or disable the component.");
                id = previous.Id; // Keep a present disabled component and its choices even if the image is unreadable.
            }
            else if (id is null)
            {
                // A component may construct its descriptor at runtime. Only a known registration
                // gives us its identity without loading it. This also covers a move from bin-exp.
                id = previous?.Id ?? existing.SingleOrDefault(e => e.Binary.Equals(
                    "bin-exp/" + Path.GetFileName(file.Relative), StringComparison.OrdinalIgnoreCase))?.Id;
                if (id is null)
                    throw new InvalidDataException($"Cannot determine the component ID exported by {file.Relative}. Import it through DLL mods or supply its explicit [component.<id>] registration in wo_packages.ini.");
            }
            if (previous != null && !Names.Equals(previous.Id,id))
            {
                if (!Names.Equals(previous.Id,ThirdPartyDlls.ComponentId(Path.GetFileName(file.Relative))) || existing.Any(e => Names.Equals(e.Id,id)))
                    throw new InvalidDataException($"{file.Relative} is registered as '{previous.Id}' but describes '{id}'. Correct the conflicting registration.");
                aliases.Add(previous.Id,id);
            }
            if (!ComponentSwitches.ValidId(id) || id.Equals("workshopmanager",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Unsupported component ID '{id}' in {file.Relative}.");
            if (!result.TryAdd(id,file.Relative))
                throw new InvalidDataException($"Component '{id}' is present in both {result[id]} and {file.Relative}. Remove the ambiguous copy.");
        }
        foreach (string alias in aliases.Keys)
            if (result.ContainsKey(alias)) throw new InvalidDataException($"Another DLL describes former component ID '{alias}'. Resolve the ambiguous registration.");
        return result;
    }

    private static string Compose(string original, IReadOnlyList<ExperimentalPackageEntry> existing,
        Dictionary<string,string> discovered, Dictionary<string,string> aliases)
    {
        string nl = original.Contains("\r\n") || original.Length == 0 ? "\r\n" : "\n";
        var sections = ExperimentalPackages.Sections(original);
        var output = new StringBuilder(original[..(original.Length - sections.Sum(s => s.Text.Length))]);
        var oldIds = existing.ToDictionary(e => aliases.GetValueOrDefault(e.Id,e.Id), Names);
        if (original.Length == 0) output.Append("[loader]").Append(nl).Append("debugMode=0").Append(nl);
        foreach (var section in sections)
        {
            if (section.Name.Equals("loader", StringComparison.OrdinalIgnoreCase)) { output.Append(section.Text); continue; }
            string originalId = section.Name["component.".Length..];
            string id = aliases.GetValueOrDefault(originalId,originalId);
            if (!discovered.TryGetValue(id,out string? binary))
            {
                // Keep standalone comments and whitespace around a removed registration.
                output.Append(Regex.Replace(section.Text, @"(?m)^[\t ]*[^#\s][^\r\n]*(?:\r?\n|$)", ""));
                continue;
            }
            string block = section.Text;
            if (id != originalId)
                block = Regex.Replace(block, @"(?i)\A([\t ]*\[[\t ]*component\.)" + Regex.Escape(originalId) + @"(?=[\t ]*\])",
                    match => match.Groups[1].Value + id);
            if (!string.Equals(oldIds[id].Binary,binary,StringComparison.Ordinal))
                block = Regex.Replace(block, @"(?mi)^([\t ]*binary[\t ]*=[\t ]*)[^\r\n]*?(?=[\t ]*\r?$)",
                    match => match.Groups[1].Value + binary);
            output.Append(block);
        }

        long maxOrder = oldIds.Where(pair => discovered.ContainsKey(pair.Key)).Select(pair => pair.Value.LoadOrder).DefaultIfEmpty(-1).Max();
        var newIds = discovered.Keys.Where(id => !oldIds.ContainsKey(id))
            .OrderByDescending(id => Names.Equals(id,"core")).ThenBy(id => id,Names);
        foreach (string id in newIds)
        {
            long order = Names.Equals(id,"core") ? 0 : maxOrder == long.MaxValue ? maxOrder : maxOrder + 1;
            maxOrder = Math.Max(maxOrder,order);
            if (output.Length > 0 && output[^1] != '\n') output.Append(nl);
            output.Append(nl).Append("[component.").Append(id).Append(']').Append(nl)
                .Append("binary=").Append(discovered[id]).Append(nl).Append("delay=0").Append(nl)
                .Append("loadOrder=").Append(order.ToString(CultureInfo.InvariantCulture)).Append(nl)
                .Append("enabled=1").Append(nl);
        }
        return output.ToString();
    }
}
