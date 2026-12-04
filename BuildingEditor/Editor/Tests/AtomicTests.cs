using System.Text;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class AtomicTests
{
    static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);

    public static void Atomic()
    {
        string temp = Path.Combine(Path.GetTempPath(), "building-editor-atomic", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string path = Path.Combine(temp, "building.ini");

            var created = Bytes("hello\n");
            AtomicFile.Save(path, created, null);
            Check.Require(File.Exists(path), "Save creates the file");
            Check.Require(created.SequenceEqual(File.ReadAllBytes(path)), "the created file holds the bytes");

            var replaced = Bytes("world\n");
            AtomicFile.Save(path, replaced, created);
            Check.Require(replaced.SequenceEqual(File.ReadAllBytes(path)), "matching expected bytes replaces the file");
            Check.Require(!Directory.GetFiles(temp, "*.tmp").Any(), "no temp file is left behind");

            Check.Reject(() => AtomicFile.Save(path, Bytes("stale\n"), Bytes("stale-expected\n")), "stale expected bytes", "changed on disk");
            Check.Require(replaced.SequenceEqual(File.ReadAllBytes(path)), "a refused save leaves the file untouched");
            Check.Require(!Directory.GetFiles(temp, "*.tmp").Any(), "a refused save leaves no temp file");
        }
        finally
        {
            Directory.Delete(temp, true);
        }

        Check.Equal(SaveTarget.Writable, BuildingStore.TargetOf(Fixtures.Building, Fixtures.GameRoot), "the fixture folder is writable");
        Check.Equal(SaveTarget.NativeReadOnly, BuildingStore.TargetOf(Path.Combine(Fixtures.MediaRoot, "buildings_types"), Fixtures.GameRoot), "buildings_types is read-only");
    }
}
