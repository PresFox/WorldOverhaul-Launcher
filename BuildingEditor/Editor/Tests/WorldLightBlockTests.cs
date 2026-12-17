using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class WorldLightBlockTests
{
    static BuildingDocument Parse(string text) => BuildingDocument.Parse(BuildingText.FromString(text), BuildingSchema.Load());

    internal static void Run()
    {
        RoundTrip();
        SafeBoundaries();
        ValidateEdits();
    }

    static void RoundTrip()
    {
        const string input = "$NAME Hall\r\n$worldlight.lamp\n  $fixture yard_spot\n" +
            "  $POSITION 1 -0.0 3\r\n  $STRENGTH 1150\r\n" +
            "  # Assembly reference\n  $FUTURE_FIELD keep these operands\n" +
            "  $MODE NIGHT\r\n  $GROUP workshop_2\r\n  $ANGLE 65\n  $ANGLE 72\r\n" +
            "$worldlight.lamp_add\r\n$TYPE_FACTORY\nend";
        var doc = Parse(input);
        var block = WorldLightBlocks.Read(doc).Single();
        Check.Require(block.CanEdit && block.HasRequiredFields, "closed lamp is editable");
        Check.Equal(1, block.StartLine, "case-insensitive open marker");
        Check.Equal<int?>(11, block.EndLine, "case-insensitive close marker");
        Check.Equal(WorldLightColor.White, block.Lamp.Color, "native default color");
        Check.Equal(WorldLightMode.Night, block.Lamp.Mode, "native default mode");
        Check.Equal(Vector2.Zero, block.Lamp.Turn, "native default turn");
        Check.Equal("WORKSHOP_2", block.Lamp.Group, "native canonical group name");
        Check.Equal<WorldLightAngle?>(new WorldLightAngle(65), block.Lamp.Angle, "first angle wins");
        Check.Require(block.Problems.Any(p => p.Contains("Duplicate $ANGLE")), "duplicate field is diagnosed");
        Check.Require(ReferenceEquals(doc, WorldLightBlocks.Update(doc, block, block.Lamp)), "no-op edit keeps the snapshot");

        var updated = WorldLightBlocks.Update(doc, block, block.Lamp with { Strength = 1200 });
        Check.Require(updated.Text.Encode().SequenceEqual(Parse(input.Replace("1150", "1200")).Text.Encode()),
            "updating strength preserves mixed endings, existing defaults, comments and other fields");
        var updatedBlock = WorldLightBlocks.Read(updated).Single();
        var cleared = WorldLightBlocks.Update(updated, updatedBlock, updatedBlock.Lamp with { Angle = null });
        Check.Require(!cleared.ToPlainText().Contains("$ANGLE"), "clearing a field removes its inactive duplicate too");
        Check.Equal<WorldLightAngle?>(null, WorldLightBlocks.Read(cleared).Single().Lamp.Angle, "absent angle uses the fixture default");

        var history = new EditHistory(doc);
        history.Push(cleared, "Edit WorldLight lamp");
        Check.Require(history.Undo().Text.Encode().SequenceEqual(doc.Text.Encode()), "undo restores every byte");
        Check.Require(history.Redo().Text.Encode().SequenceEqual(cleared.Text.Encode()), "redo restores the edited bytes");
        var deleted = WorldLightBlocks.Delete(cleared, WorldLightBlocks.Read(cleared).Single());
        Check.Equal("$NAME Hall\n  # Assembly reference\n$TYPE_FACTORY\nend", deleted.ToPlainText(), "delete removes the lamp and retains comments and building data");

        var inserted = WorldLightBlocks.Add(deleted, new WorldLightLamp("flood_yard_large", new Vector3(1, 2, 3), 1150)
        {
            Rotation = new Vector3(10, -5, 0), Turn = new Vector2(0, 25), Color = new WorldLightColor(226, 239, 255),
            Angle = new WorldLightAngle(95, 55), Mode = WorldLightMode.Always, Group = "YARD"
        });
        Check.Require(inserted.FileEndLine > WorldLightBlocks.Read(inserted).Single().EndLine, "add inserts before the file end");
        Check.Equal("end", inserted.Text.Lines[^1].Text, "original file end line survives");
        Check.Require(!Problems.Analyse(inserted, EditorMode.WorldOverhaul).Any(p =>
            p.Kind == "worldlight" || p.Kind == "unknown" && p.Line >= WorldLightBlocks.Read(inserted).Single().StartLine),
            "a valid component block produces no native token noise");
    }

    static void SafeBoundaries()
    {
        var damaged = Parse("$WORLDLIGHT.LAMP\n$FIXTURE yard_spot\n$TYPE_FACTORY\n$NAME Hall\n$WORLDLIGHT.LAMP_ADD\nend");
        var incomplete = WorldLightBlocks.Read(damaged);
        Check.Equal(2, incomplete.Count, "unclosed block stops before a native directive and reports the orphan close separately");
        Check.Require(incomplete.All(block => !block.CanEdit), "malformed structure is read-only");
        Check.Require(Problems.Analyse(damaged, EditorMode.WorldOverhaul).Any(p => p.Kind == "worldlight" &&
            p.Level == ProblemLevel.Error && p.Line == 0), "an unclosed lamp prevents saving a rejected building");
        Reject(() => WorldLightBlocks.Delete(damaged, incomplete[0]), "deleting an unclosed block");
        Reject(() => WorldLightBlocks.Add(damaged, new WorldLightLamp("yard_spot", Vector3.One, 10)), "adding beside a malformed block");

        var nested = Parse("$CORE.TYPE FACTORY\n$WORLDLIGHT.LAMP\n$FIXTURE yard_spot\n$POSITION 0 0 0\n$STRENGTH 40\n$WORLDLIGHT.LAMP_ADD\n$CORE.TYPE_ADD\nend");
        Check.Require(!WorldLightBlocks.Read(nested).Single().CanEdit, "a lamp nested in a Core block is read-only");
        var nestedLamps = Parse("$WORLDLIGHT.LAMP\n$WORLDLIGHT.LAMP\n$WORLDLIGHT.LAMP_ADD\nend");
        Check.Require(WorldLightBlocks.Read(nestedLamps).All(block => !block.CanEdit), "nested lamps are read-only");

        var malformedField = Parse("$WORLDLIGHT.LAMP\n$FIXTURE yard_spot\n$POSITION 0 0 0\n$STRENGTH bad # authored cap\n$WORLDLIGHT.LAMP_ADD\nend");
        var before = WorldLightBlocks.Read(malformedField).Single();
        Check.Require(Problems.Analyse(malformedField, EditorMode.WorldOverhaul)
            .Where(p => p.Kind == "worldlight").All(p => p.Level == ProblemLevel.Warning),
            "invalid fields only warn, matching the runtime");
        Check.Require(before.CanEdit && !before.HasRequiredFields, "invalid required field may be repaired");
        var repaired = WorldLightBlocks.Update(malformedField, before, before.Lamp);
        Check.Require(WorldLightBlocks.Read(repaired).Single().HasRequiredFields && repaired.ToPlainText().Contains("# authored cap\n$STRENGTH 0"),
            "repair moves the inline note to a full comment without losing it");
        Reject(() => WorldLightBlocks.Delete(repaired, before), "editing with a stale snapshot");
    }

    static void ValidateEdits()
    {
        var empty = Parse("$NAME Hall\nend");
        var first = new WorldLightLamp("yard_spot", new Vector3(0, 2000.0004f, -0.0004f), 100);
        var doc = WorldLightBlocks.Add(empty, first);
        var samePlacement = first with { Fixture = "YARD_SPOT", Position = new Vector3(-0.0003f, 2000.0003f, 0) };
        Reject(() => WorldLightBlocks.Add(doc, samePlacement), "adding a duplicate at native tag precision");
        var other = first with { Rotation = new Vector3(0.001f, 0, 0) };
        var both = WorldLightBlocks.Add(doc, other);
        var last = WorldLightBlocks.Read(both)[1];
        Reject(() => WorldLightBlocks.Update(both, last, samePlacement), "moving an existing lamp to a duplicate placement");
        var rawDuplicate = Parse(both.ToPlainText().Replace("$ROTATION 0.001 0 0\n", ""));
        Check.Require(WorldLightBlocks.Read(rawDuplicate)[1].Problems.Any(p => p.Contains("same position and rotation")),
            "the second raw duplicate is diagnosed");

        Reject(() => WorldLightBlocks.Add(doc, first with { Fixture = "bad\n$NAME", Strength = 12001 }), "unsafe fixture text");
        Reject(() => WorldLightBlocks.Add(doc, first with { Strength = float.NaN }), "non-finite strength");
        Reject(() => WorldLightBlocks.Add(doc, other with { Angle = new WorldLightAngle(180) }), "angle at the native upper bound");
        var many = empty;
        for (int i = 0; i < WorldLightBlocks.MaximumLamps; i++)
            many = WorldLightBlocks.Add(many, first with { Position = new Vector3(i, 0, 0) });
        Check.Equal(WorldLightBlocks.MaximumLamps, WorldLightBlocks.Read(many).Count, "a building can have sixty-four lamps");
        Reject(() => WorldLightBlocks.Add(many, first), "adding beyond the public lamp limit");
    }

    static void Reject(Action action, string operation)
    {
        try { action(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return; }
        throw new Exception($"Expected rejection when {operation}.");
    }
}
