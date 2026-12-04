using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using WorldOverhaul.BuildingEditor.Graphs;

namespace WorldOverhaul.BuildingEditor.Sources;

internal sealed class LegacySidecarSave(string path, byte[]? expected, byte[] bytes, LegacyGraphSnapshot graph)
{
    internal string Path { get; } = path;
    internal byte[]? Expected { get; } = expected;
    internal byte[] Bytes { get; private set; } = bytes;
    internal LegacyGraphSnapshot Graph { get; private set; } = graph;

    internal void NameNewBuilding(string name)
    {
        if (Graph.Building == name) return;
        Graph = Graph with { Building = name };
        Bytes = Encode(Graph, Expected);
        Graph = LegacyGraphCodec.Read(Bytes);
    }

    internal void StageInDraft(byte[]? alreadyStaged) => StageFile(Path, alreadyStaged, Bytes);

    // A provisional file can already belong to an imported asset or to the earlier Routing
    // click. Check the actual replaced bytes as well as the preflight, just as on a paired save.
    internal static void StageFile(string path, byte[]? expected, byte[] bytes)
    {
        Verify(path, expected);
        if (expected != null && expected.AsSpan().SequenceEqual(bytes)) return;
        string token = Guid.NewGuid().ToString("N");
        string temp = path + "." + token + ".tmp", backup = path + "." + token + ".bak";
        try
        {
            File.WriteAllBytes(temp, bytes);
            if (expected == null) { File.Move(temp, path); return; }
            File.Replace(temp, path, backup);
            try { Verify(backup, expected); }
            catch
            {
                Verify(path, bytes);
                File.Replace(backup, path, null);
                throw;
            }
            RemoveStaging(backup);
        }
        finally { RemoveStaging(temp); }
    }

    internal static byte[] Encode(LegacyGraphSnapshot graph, byte[]? original)
    {
        byte[] generated = LegacyGraphCodec.Write(graph);
        if (original == null) return generated;
        // The native serializer describes routing data. Carry the author's XML comments
        // along with their element, or its surviving parent if that record was removed.
        using var oldStream = new MemoryStream(original);
        var old = XDocument.Load(oldStream, LoadOptions.PreserveWhitespace);
        var comments = old.DescendantNodes().OfType<XComment>().ToArray();
        if (comments.Length == 0) return generated;
        using var newStream = new MemoryStream(generated);
        var updated = XDocument.Load(newStream, LoadOptions.PreserveWhitespace);
        static bool SameRecord(XElement a, XElement b) => a.Name == b.Name &&
            (string?)a.Attribute("index") == (string?)b.Attribute("index") &&
            (string?)a.Attribute("kind") == (string?)b.Attribute("kind") &&
            (string?)a.Attribute("bay") == (string?)b.Attribute("bay");
        var matches = new Dictionary<XElement, XElement>();
        foreach (var item in old.Descendants())
        {
            if (item.Parent == null) { matches[item] = updated.Root!; continue; }
            if (!matches.TryGetValue(item.Parent, out var parent)) continue;
            int position = item.ElementsBeforeSelf().Count(other => SameRecord(item, other));
            if (parent.Elements().Where(other => SameRecord(item, other)).ElementAtOrDefault(position) is { } match)
                matches[item] = match;
        }
        foreach (var comment in comments)
        {
            var next = comment.NodesAfterSelf().OfType<XElement>().FirstOrDefault(matches.ContainsKey);
            if (next != null) matches[next].AddBeforeSelf(new XComment(comment.Value));
            else if (comment.Ancestors().FirstOrDefault(matches.ContainsKey) is { } parent)
                matches[parent].Add(new XComment(comment.Value));
            else updated.Add(new XComment(comment.Value));
        }
        using var output = new MemoryStream();
        updated.Save(output, SaveOptions.DisableFormatting);
        return output.ToArray();
    }

    // Both editor saves for a building use the INI's name for their interprocess lock.
    // Individual replacements are atomic. If the second cannot commit, restore the first.
    internal static T WithBuildingLock<T>(string ini, Func<T> save)
    {
        var key = Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(ini).ToUpperInvariant());
        using var mutex = new Mutex(false, "WorldOverhaul.BuildingEditor.Save." + Convert.ToHexString(SHA256.HashData(key)));
        try { if (!mutex.WaitOne(TimeSpan.FromSeconds(5))) throw new IOException("Another editor is saving this building."); }
        catch (AbandonedMutexException) { }
        try { return save(); }
        finally { mutex.ReleaseMutex(); }
    }

    internal static void Verify(string path, byte[]? expected)
    {
        if (Directory.Exists(path) || (expected == null ? File.Exists(path) :
            !File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(expected)))
            throw new IOException("The file changed on disk. Reload the building before saving: " + path);
    }

    internal void SavePair(string ini, byte[] expectedIni, byte[] updatedIni)
    {
        string directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(ini))!;
        string xml = PathGuard.Within(directory, System.IO.Path.GetFileName(Path));
        if (!string.Equals(System.IO.Path.GetFullPath(Path), xml, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The legacy XML must be beside the building definition.");
        ini = PathGuard.Within(directory, System.IO.Path.GetFileName(ini));
        if (!string.Equals(BuildingGraphSidecar.FindLegacy(ini), Expected == null ? null : xml, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The legacy graph selected for this building changed on disk. Reload before saving.");
        Verify(ini, expectedIni);
        Verify(xml, Expected);
        bool xmlChanged = Expected == null || !Expected.AsSpan().SequenceEqual(Bytes);
        bool iniChanged = !expectedIni.AsSpan().SequenceEqual(updatedIni);
        if (!xmlChanged && !iniChanged) return;
        string token = Guid.NewGuid().ToString("N");
        string iniTemp = ini + "." + token + ".tmp", xmlTemp = xml + "." + token + ".tmp";
        string backup = xml + "." + token + ".bak", iniBackup = ini + "." + token + ".bak";
        bool xmlInstalled = false, iniInstalled = false;
        try
        {
            if (iniChanged) File.WriteAllBytes(iniTemp, updatedIni);
            if (xmlChanged) File.WriteAllBytes(xmlTemp, Bytes);
            Verify(xml, Expected);
            if (xmlChanged)
            {
                if (Expected == null) File.Move(xmlTemp, xml);
                else File.Replace(xmlTemp, xml, backup);
                xmlInstalled = true;
                if (Expected != null) Verify(backup, Expected);
            }
            Verify(ini, expectedIni);
            if (iniChanged)
            {
                File.Replace(iniTemp, ini, iniBackup);
                iniInstalled = true;
                Verify(iniBackup, expectedIni);
            }
        }
        catch
        {
            if (iniInstalled)
            {
                Verify(ini, updatedIni);
                File.Replace(iniBackup, ini, null);
            }
            if (xmlInstalled)
            {
                // A third-party writer may have changed the XML since the replacement.
                // Do not roll back over its work. Keep the backup if rollback itself fails.
                Verify(xml, Bytes);
                if (Expected == null) File.Delete(xml);
                else File.Replace(backup, xml, null);
            }
            throw;
        }
        finally
        {
            RemoveStaging(iniTemp);
            RemoveStaging(xmlTemp);
        }
        RemoveStaging(iniBackup);
        RemoveStaging(backup);
    }

    static void RemoveStaging(string file)
    {
        try { File.Delete(file); }
        catch (IOException ex) { EditorLog.WriteException("Cleaning up the building save", ex); }
        catch (UnauthorizedAccessException ex) { EditorLog.WriteException("Cleaning up the building save", ex); }
    }
}
