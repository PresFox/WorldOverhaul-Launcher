using System.Numerics;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class WorldLightBlockTests
{
    static BuildingDocument Parse(string text) => BuildingDocument.Parse(BuildingText.FromString(text), BuildingSchema.Load());

    internal static void Run()
    {
        RoundTrip();
        RotationAndShadows();
        SafeBoundaries();
        ValidateEdits();
        BatchEdits();
        BatchFormsAndRemoval();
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

    static void RotationAndShadows()
    {
        var empty = Parse("$NAME Hall\nend");
        var lamp = new WorldLightLamp("spot_service_large", Vector3.One, 1000)
            { TurnsPerMinute = -12.5f, NoShadows = true };
        var added = WorldLightBlocks.Add(empty, lamp);
        Check.Require(added.ToPlainText().Contains("$ROTATE -12.5\n$NO_SHADOWS\n$WORLDLIGHT.LAMP_ADD"),
            "rotation uses invariant decimals and no shadows is a bare flag");
        var block = WorldLightBlocks.Read(Parse(added.ToPlainText())).Single();
        Check.Require(block.Problems.Count == 0 && block.Lamp == lamp, "reopen a rotating lamp without shadows");
        const string start = "$WORLDLIGHT.LAMP\n  $FIXTURE spot_service_large\n  $POSITION 1 1 1\n  $STRENGTH 1000\n";
        const string end = "$WORLDLIGHT.LAMP_ADD\nend";
        var plain = Parse(start + end);
        var enabled = WorldLightBlocks.Update(plain, WorldLightBlocks.Read(plain).Single(), lamp);
        Check.Equal(start + "  $ROTATE -12.5\n  $NO_SHADOWS\n" + end, enabled.ToPlainText(), "adding optional lines keeps the indent");

        const string original = start + "  $rotate\t-120.00\r\n  $ROTATE 5\n  $no_shadows\n  $NO_SHADOWS\n" + end;
        var doc = Parse(original);
        block = WorldLightBlocks.Read(doc).Single();
        Check.Require(block.Lamp.TurnsPerMinute == -120 && block.Lamp.NoShadows && block.Problems.Count == 2,
            "first rotation and no-shadows entries win");
        var changed = WorldLightBlocks.Update(doc, block, block.Lamp with { Strength = 500 });
        Check.Require(changed.Text.Encode().SequenceEqual(Parse(original.Replace("1000", "500")).Text.Encode()),
            "unrelated edits preserve original spelling, spacing and inactive entries");
        var cleared = WorldLightBlocks.Update(doc, block, block.Lamp with { TurnsPerMinute = 0, NoShadows = false });
        Check.Equal(start + end, cleared.ToPlainText(), "restoring defaults also removes duplicate lines");

        var bad = Parse(start + "  $ROTATE 121\n  $NO_SHADOWS 1 # terrain only\n" + end);
        var invalid = WorldLightBlocks.Read(bad).Single();
        Check.Require(invalid.HasRequiredFields && invalid.Problems.Count == 2 &&
            invalid.Lamp.TurnsPerMinute == 0 && !invalid.Lamp.NoShadows, "invalid options keep a stationary lamp with shadows");
        var fixedLamp = WorldLightBlocks.Update(bad, invalid, lamp with { TurnsPerMinute = 120 });
        Check.Equal(start + "  $ROTATE 120\n  # terrain only\n  $NO_SHADOWS\n" + end, fixedLamp.ToPlainText(),
            "repairing a flag removes its operands and keeps the note");
        foreach (float speed in new[] { -120.01f, 120.01f, float.NaN, float.PositiveInfinity })
            Reject(() => WorldLightBlocks.Add(empty, lamp with { TurnsPerMinute = speed }), "invalid rotation speed");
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
        for (int i = 0; i < WorldLightBlocks.MaximumPartLamps; i++)
            many = WorldLightBlocks.Add(many, first with { Position = new Vector3(i, 0, 0) });
        Reject(() => WorldLightBlocks.Add(many, first), "adding a 65th fixture");
        var bulb = new WorldLightLamp("NONE", Vector3.Zero, 50);
        for (int i = WorldLightBlocks.MaximumPartLamps; i < WorldLightBlocks.MaximumLamps; i++)
            many = WorldLightBlocks.Add(many, bulb with { Position = new Vector3(i, 0, 0) });
        var lamps = WorldLightBlocks.Read(many);
        Check.Equal(256, lamps.Count, "a building can have 64 fixtures and 192 bulbs");
        Reject(() => WorldLightBlocks.Add(many, bulb), "adding beyond the public lamp limit");
        Reject(() => WorldLightBlocks.Update(many, lamps[^1], first), "changing a bulb into a 65th fixture");
    }

    static void BatchEdits()
    {
        const string left = "$WORLDLIGHT.LAMP\n  $FIXTURE spot\n  $POSITION -5.00 10 0\r\n  $STRENGTH 1000\n" +
            "  $ROTATION 0 0 180.000\n  $COLOR 255 255 255\n  # aim from here\n";
        const string end = "$WORLDLIGHT.LAMP_ADD\n";
        const string middle = "$WORLDLIGHT.LAMP\n$FIXTURE flood\n$POSITION 0 10 0\n$STRENGTH 1000\n" +
            "$COLOR 300 0 0\n$COLOR 255 200 200\n$GROUP Other\n" + end;
        const string right = "$WORLDLIGHT.LAMP\n$FIXTURE spot\n$POSITION 5 10 0\n$STRENGTH 1000\n" +
            "$turn\t10.0 -3  \r\n$TURN 12 3\n$group\told\n$GROUP ignored\n" + end;
        const string input = left + end + middle + right + "end";
        var doc = Parse(input);
        var blocks = WorldLightBlocks.Read(doc);
        Check.Require(blocks[0].HasColor && !blocks[1].HasColor && !blocks[2].HasColor,
            "only a valid first colour operand counts, including explicit white");
        var grouped = WorldLightBlocks.UpdateGroups(doc, [2, 0, 0], "Yard_2");
        const string groupLine = "  $GROUP YARD_2\n";
        string groupedRight = right.Replace("$group\told", "$group\tYARD_2");
        Check.Require(grouped.Text.Encode().SequenceEqual(Parse(left + groupLine + end + middle + groupedRight + "end").Text.Encode()),
            "grouping inserts once using the block indent and replaces only the active group operand");
        Check.Require(ReferenceEquals(grouped, WorldLightBlocks.UpdateGroups(grouped, [0, 2], "yard_2")),
            "grouping is case-insensitive and a no-op preserves the snapshot");

        var turns = new Dictionary<int, Vector2> { [0] = new(24.2f, -10.5f), [2] = new(335.8f, 10.5f) };
        var aimed = WorldLightBlocks.UpdateTurns(grouped, turns);
        const string turnLine = "  $TURN 24.2 -10.5\n";
        string aimedRight = groupedRight.Replace("10.0 -3", "335.8 10.5");
        Check.Require(aimed.Text.Encode().SequenceEqual(Parse(left + groupLine + turnLine + end + middle + aimedRight + "end").Text.Encode()),
            "a drag only edits selected turns and preserves mount identity, notes, inactive duplicates and line endings");
        Check.Require(ReferenceEquals(aimed, WorldLightBlocks.UpdateTurns(aimed, turns)), "repeating a drag creates no edit");

        var lead = WorldLightBlocks.Read(grouped)[0];
        var form = lead.Lamp with { Strength = 1900, Turn = new(34.5f, -20), Mode = WorldLightMode.Off };
        var edited = WorldLightBlocks.UpdateWithTurns(grouped, lead, form, turns);
        string editedLeft = left.Replace("$STRENGTH 1000", "$STRENGTH 1900") + groupLine + "  $TURN 34.5 -20\n  $MODE OFF\n" + end;
        Check.Require(edited.Text.Encode().SequenceEqual(Parse(editedLeft + middle + aimedRight + "end").Text.Encode()),
            "the form wins over the selection's turn for its own lamp, and followers change only their turn");
        var editedLead = WorldLightBlocks.Read(edited)[0];
        Check.Require(ReferenceEquals(edited, WorldLightBlocks.UpdateWithTurns(edited, editedLead, form, turns)),
            "reapplying grouped form changes preserves the snapshot");
        Reject(() => WorldLightBlocks.UpdateWithTurns(edited, lead, form, turns), "using a stale lead lamp");
        Reject(() => WorldLightBlocks.UpdateWithTurns(grouped, lead, form, new Dictionary<int, Vector2> { [3] = default }),
            "editing the lead with a stale follower index");
        Reject(() => WorldLightBlocks.UpdateWithTurns(grouped, lead, blocks[2].Lamp, turns),
            "moving the lead onto a follower's placement");

        var history = new EditHistory(doc);
        history.Push(grouped, "Group lamps");
        history.Push(edited, "Edit group aim");
        Check.Require(ReferenceEquals(grouped, history.Undo()), "one undo restores the form and follower turns together");
        history.Push(aimed, "Aim lamps");
        Check.Require(ReferenceEquals(grouped, history.Undo()) && ReferenceEquals(doc, history.Undo()),
            "one undo restores each multi-lamp operation");
        var ungrouped = WorldLightBlocks.UpdateGroups(aimed, [0, 2], "");
        var reset = WorldLightBlocks.UpdateTurns(ungrouped, new Dictionary<int, Vector2> { [0] = default, [2] = default });
        string originalMount = right[..right.IndexOf("$turn", StringComparison.Ordinal)];
        Check.Require(reset.Text.Encode().SequenceEqual(Parse(left + end + middle + originalMount + end + "end").Text.Encode()),
            "clearing turns and groups never activates ignored duplicates or touches an unselected group");
        var invalidGroup = Parse(left + "  $GROUP bad name # bay one\n  $GROUP ignored\n" + end + "end");
        var cleared = WorldLightBlocks.UpdateGroups(invalidGroup, [0], "");
        Check.Equal(left.Replace("\r\n", "\n") + "  # bay one\n" + end + "end", cleared.ToPlainText(),
            "ungrouping removes malformed and duplicate group lines but retains their notes");

        Reject(() => WorldLightBlocks.UpdateGroups(doc, [0], "Bad name"), "grouping with spaces");
        Reject(() => WorldLightBlocks.UpdateGroups(doc, [0], new string('A', 64)), "using a 64-character group");
        Reject(() => WorldLightBlocks.UpdateGroups(doc, [0, 3], "A"), "using a stale group index");
        Reject(() => WorldLightBlocks.UpdateTurns(doc, new Dictionary<int, Vector2> { [2] = new(float.NaN, 0) }),
            "writing a non-finite turn");
        var damaged = Parse(input.Replace("$POSITION 5 10 0", "$POSITION bad"));
        Reject(() => WorldLightBlocks.UpdateTurns(damaged, turns), "aiming a selection with incomplete mount data");
        var duplicate = Parse(left + end + left + end);
        Reject(() => WorldLightBlocks.UpdateGroups(duplicate, [0], "YARD"), "grouping an ambiguous duplicate placement");
    }

    static void BatchFormsAndRemoval()
    {
        const string left = "$WORLDLIGHT.LAMP\n  $FIXTURE spot\n  $POSITION -5 10 0\n  $STRENGTH 1000\n  # kept\n  $NO_SHADOWS\n$WORLDLIGHT.LAMP_ADD\n";
        const string middle = "$WORLDLIGHT.LAMP\r\n$FIXTURE spot\r\n$POSITION 0.000 10 0\r\n$STRENGTH 1000\r\n$WORLDLIGHT.LAMP_ADD\r\n";
        const string right = "$WORLDLIGHT.LAMP\n$FIXTURE spot\n$POSITION 5 10 0\n$STRENGTH 1000\n$ROTATE 12.50\n$WORLDLIGHT.LAMP_ADD\n";
        var doc = Parse(left + middle + right + "end");
        var lamps = WorldLightBlocks.Read(doc);
        var a = lamps[0].Lamp;
        var b = lamps[2].Lamp;
        var changes = new Dictionary<int, WorldLightLamp>
        {
            [2] = b with { Position = a.Position, Strength = 500, NoShadows = true },
            [0] = a with { Position = b.Position, Mode = WorldLightMode.Off, NoShadows = false }
        };
        var swapped = WorldLightBlocks.UpdateMany(doc, changes);
        string expected = left.Replace("-5", "5").Replace("$NO_SHADOWS", "$MODE OFF") + middle +
            right.Replace("5 10 0", "-5 10 0").Replace("1000", "500").Replace("12.50\n", "12.50\n$NO_SHADOWS\n") + "end";
        Check.Require(swapped.Text.Encode().SequenceEqual(Parse(expected).Text.Encode()),
            "arbitrary group edits allow simultaneous swaps, saving only changed fields");
        Check.Require(ReferenceEquals(swapped, WorldLightBlocks.UpdateMany(swapped, changes)),
            "repeated batch preserves the document snapshot");
        var removed = WorldLightBlocks.DeleteMany(swapped, [2, 0, 0]);
        Check.Require(removed.Text.Encode().SequenceEqual(Parse("  # kept\n" + middle + "end").Text.Encode()),
            "batch deletion keeps notes, mixed endings and unselected lamps");
        var history = new EditHistory(doc);
        history.Push(swapped, "Edit lamps");
        history.Push(removed, "Remove lamps");
        Check.Require(ReferenceEquals(swapped, history.Undo()) && ReferenceEquals(doc, history.Undo()),
            "one undo per whole selection");
        Reject(() => WorldLightBlocks.UpdateMany(doc, new Dictionary<int, WorldLightLamp> { [0] = b, [2] = b }),
            "moving two lamps onto the same final placement");
        Reject(() => WorldLightBlocks.UpdateMany(doc, new Dictionary<int, WorldLightLamp>
            { [0] = a with { Position = new(.0001f, 10, 0) } }), "overlapping an unselected lamp at tag precision");
        Reject(() => WorldLightBlocks.UpdateMany(doc, new Dictionary<int, WorldLightLamp> { [0] = a, [2] = b with { Strength = -1 } }),
            "one invalid value in a batch");
        Reject(() => WorldLightBlocks.UpdateMany(doc, new Dictionary<int, WorldLightLamp> { [3] = a }), "stale edit index");
        Reject(() => WorldLightBlocks.DeleteMany(doc, [0, -1]), "stale removal index");
        var broken = Parse(left + "$WORLDLIGHT.LAMP\n$FIXTURE spot\nend");
        Reject(() => WorldLightBlocks.DeleteMany(broken, [0, 1]), "removing a malformed block within a selection");
    }

    static void Reject(Action action, string operation)
    {
        try { action(); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return; }
        throw new Exception($"Expected rejection when {operation}.");
    }
}
