using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class ObjectUndergroundTests
{
    static BuildingSchema Schema => BuildingSchema.Load();

    static BuildingDocument Doc(string[] lines) => BuildingDocument.Parse(BuildingText.FromString(string.Join("\n", lines)), Schema);

    public static void Underground()
    {
        // pathArguments splits quoted and bare tokens.
        var args = UndergroundMesh.PathArguments("\"foo bar\" 'baz qux' plain/with_under");
        Check.Equal(3, args.Count, "three arguments");
        Check.Equal("foo bar", args[0], "a double-quoted argument");
        Check.Equal("baz qux", args[1], "a single-quoted argument");
        Check.Equal("plain/with_under", args[2], "a bare argument");

        // References reads both paths on one line, then across a continuation line.
        var oneLine = UndergroundMesh.References(new[] { "$UNDERGROUND_MESH_WORKSHOP underground.nmf underground.mtl" });
        Check.Equal(1, oneLine.Count, "one reference");
        Check.Equal("underground.nmf", oneLine[0].NmfPath, "the NMF path");
        Check.Equal("underground.mtl", oneLine[0].MtlPath, "the MTL path");
        Check.Equal(0, oneLine[0].PathLine, "both paths on the directive line");
        var continued = UndergroundMesh.References(new[] { "$UNDERGROUND_MESH_WORKSHOP underground.nmf", "underground.mtl" });
        Check.Equal(1, continued.Count, "a continued reference parses");
        Check.Equal("underground.mtl", continued[0].MtlPath, "the continuation holds the second path");
        Check.Equal(1, continued[0].PathLine, "the continuation line is the path line");

        // References throws when fewer than two paths.
        Check.Reject(() => UndergroundMesh.References(new[] { "$UNDERGROUND_MESH_WORKSHOP only.nmf" }), "a declaration with one path is rejected", "NMF and MTL");

        // Declaration returns null without a directive, and empty paths for a bare one.
        Check.Require(UndergroundMesh.Declaration(new[] { "$NAME_STR \"x\"", "end" }) == null, "no declaration without a directive");
        var bare = UndergroundMesh.Declaration(new[] { "$UNDERGROUND_MESH_WORKSHOP" });
        Check.Require(bare != null, "a bare directive still declares");
        Check.Equal("", bare!.NmfPath, "a missing NMF path reads as empty");

        // ApplyPaths rewrites the existing declaration and drops its continuation.
        var rewrite = Doc(new[] { "$UNDERGROUND_MESH_WORKSHOP a.nmf", "a.mtl", "end" });
        var rewritten = UndergroundMesh.ApplyPaths(rewrite, "new.nmf", "new.mtl");
        Check.Equal("$UNDERGROUND_MESH_WORKSHOP new.nmf new.mtl", rewritten.Text.Texts[0], "the declaration is rewritten in place");
        Check.Equal(2, rewritten.Text.Texts.Count, "the continuation line is removed");
        Check.Equal("end", rewritten.Text.Texts[1], "the end line remains");

        // ApplyPaths inserts a declaration when there is none, quoting a path with a space.
        var insert = Doc(new[] { "$NAME_STR \"x\"", "end" });
        var inserted = UndergroundMesh.ApplyPaths(insert, "my folder\\model.nmf", "my folder\\model.mtl");
        var line = inserted.Text.Texts.First(l => l.StartsWith("$UNDERGROUND_MESH_WORKSHOP"));
        Check.Require(line.Contains("\"my folder\\model.nmf\""), "a path with a space is double-quoted");

        // A loaded building with no underground reference has none (and no error).
        var building = BuildingStore.Load(Fixtures.Building, Fixtures.GameRoot);
        var loaded = BuildingStore.LoadUnderground(building, out var error);
        Check.Require(loaded == null && error == null, "a building without an underground reference has none");

        // ImportModelFiles copies the two sources and refuses an in-folder source and an oversized one.
        var root = Path.Combine(Path.GetTempPath(), "wobe-" + Guid.NewGuid().ToString("N"));
        var sourceDir = Path.Combine(root, "source");
        var targetDir = Path.Combine(root, "target");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(targetDir);
        try
        {
            var nmfSrc = Path.Combine(sourceDir, "underground.nmf");
            var mtlSrc = Path.Combine(sourceDir, "underground.mtl");
            File.WriteAllText(nmfSrc, "nmf");
            File.WriteAllText(mtlSrc, "mtl");
            var (nmf, mtl) = BuildingStore.ImportModelFiles(targetDir, nmfSrc, mtlSrc);
            Check.Require(File.Exists(nmf) && File.Exists(mtl), "the two model files are copied into the folder");
            Check.Equal(Path.Combine(targetDir, "underground.nmf"), nmf, "the NMF keeps its basename");
            Check.Reject(() => BuildingStore.ImportModelFiles(targetDir, nmf, mtlSrc), "a source already inside the folder is refused", "already inside");
            Check.Reject(() => BuildingStore.ImportModelFiles(targetDir, nmfSrc, mtlSrc), "an existing destination is refused without overwrite", "already holds");
            Check.Equal("nmf", File.ReadAllText(nmf), "the refused import leaves the existing file alone");
            File.WriteAllText(nmfSrc, "nmf2");
            var (nmf2, _) = BuildingStore.ImportModelFiles(targetDir, nmfSrc, mtlSrc, overwrite: true);
            Check.Equal("nmf2", File.ReadAllText(nmf2), "overwrite replaces the existing destination");
            var bigSrc = Path.Combine(sourceDir, "big.nmf");
            using (var fs = new FileStream(bigSrc, FileMode.Create)) fs.SetLength(257L * 1024 * 1024);
            Check.Reject(() => BuildingStore.ImportModelFiles(targetDir, bigSrc, mtlSrc), "a source over 256 MiB is refused", "MiB limit");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
