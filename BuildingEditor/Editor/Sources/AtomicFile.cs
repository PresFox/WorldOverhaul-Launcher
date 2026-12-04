namespace WorldOverhaul.BuildingEditor.Sources;

/// <summary>
/// Writes a file through a same-folder temp file and a move, so a crash never leaves a half-written
/// file. When <paramref name="expectedCurrentBytes"/> is given it must equal the file's current
/// bytes; a mismatch means someone else changed the file since it was loaded and the save is
/// refused. Mirrors GuiInjector's Configuration.SaveAtomic.
/// </summary>
public static class AtomicFile
{
    public static void Save(string path, byte[] bytes, byte[]? expectedCurrentBytes)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(bytes);
        if (expectedCurrentBytes != null && (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(expectedCurrentBytes)))
            throw new IOException($"The file changed on disk since it was loaded. Reload it before saving: {path}");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
