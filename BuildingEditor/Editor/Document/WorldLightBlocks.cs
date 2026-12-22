using System.Collections.Frozen;
using System.Globalization;
using System.Numerics;

namespace WorldOverhaul.BuildingEditor.Document;

public enum WorldLightMode { Night, Always, Off }

public readonly record struct WorldLightColor(byte R, byte G, byte B)
{
    public static WorldLightColor White { get; } = new(255, 255, 255);
}

/// <summary>One full angle for a spot, or horizontal and vertical full angles for a flood.</summary>
public readonly record struct WorldLightAngle(float Horizontal, float? Vertical = null);

/// <summary>All three values in a building.ini blink line are seconds on the shared lamp clock.</summary>
public readonly record struct WorldLightBlink(float Every, float LitFor, float Start = 0f)
{
    public WorldLightBlink(float every) : this(every, every / 2f, 0f) { }
}

/// <summary>Authored lamp values and the defaults used when optional tokens are absent.</summary>
public sealed record WorldLightLamp(string Fixture, Vector3 Position, float Strength)
{
    public bool IsBulb => string.Equals(Fixture, "NONE", StringComparison.OrdinalIgnoreCase);
    public Vector3 Rotation { get; init; }
    public Vector2 Turn { get; init; }
    public WorldLightColor Color { get; init; } = WorldLightColor.White;
    public WorldLightAngle? Angle { get; init; }
    public WorldLightMode Mode { get; init; } = WorldLightMode.Night;
    public string Group { get; init; } = "";
    public float TurnsPerMinute { get; init; }
    public bool NoShadows { get; init; }
    public bool FarLight { get; init; }
    public WorldLightBlink? Blink { get; init; }
}

/// <summary>A lamp block in a specific document snapshot. Line indices are zero-based.</summary>
public sealed class WorldLightBlock
{
    internal WorldLightBlock(BuildingDocument document, int startLine, int? endLine,
        WorldLightLamp lamp, IReadOnlyList<string> problems, bool canEdit, bool hasRequiredFields, bool hasColor)
    {
        Document = document;
        StartLine = startLine;
        EndLine = endLine;
        Lamp = lamp;
        Problems = problems;
        CanEdit = canEdit;
        HasRequiredFields = hasRequiredFields;
        HasColor = hasColor;
    }

    internal BuildingDocument Document { get; }
    public int StartLine { get; }
    public int? EndLine { get; }
    public WorldLightLamp Lamp { get; }
    public IReadOnlyList<string> Problems { get; }
    public bool CanEdit { get; }
    public bool HasRequiredFields { get; }
    /// <summary>True for an authored, valid first $COLOR, including explicit white.</summary>
    public bool HasColor { get; }
}

/// <summary>Reads and edits WorldLight's authored blocks without re-rendering the rest of the INI.</summary>
public static class WorldLightBlocks
{
    public const int MaximumLamps = 256;
    public const int MaximumPartLamps = 64;
    public const float MaximumStrength = WorldLightSettings.MaximumAuthoredStrength;

    const string Open = "$WORLDLIGHT.LAMP";
    const string Close = "$WORLDLIGHT.LAMP_ADD";
    const string EndSuffix = "_ADD";
    const string Fixture = "$FIXTURE", Position = "$POSITION", Strength = "$STRENGTH", Rotation = "$ROTATION",
        Turn = "$TURN", Color = "$COLOR", Angle = "$ANGLE", Mode = "$MODE", Group = "$GROUP",
        Rotate = "$ROTATE", NoShadows = "$NO_SHADOWS", FarLight = "$FARLIGHT", Blink = "$BLINK";
    static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static readonly char[] WordBlanks = [' ', '\t', '\r', '\n'];
    static readonly char[] CoreBlanks = [' ', '\t', '\r', '\n', '\v', '\f'];
    static readonly string[] Fields = [Fixture, Position, Strength, Rotation, Turn, Color, Angle, Mode, Group, Rotate, NoShadows, FarLight, Blink];

    public static IReadOnlyList<WorldLightBlock> Read(BuildingDocument document) => Scan(document).Blocks;

    // Only the original shape-based format belongs to the viewer's INI reader.
    // Fixture blocks are resolved from the live document, even after the last
    // lamp has been deleted and the file on disk still contains it.
    internal static bool UsesLegacyLights(string ini)
    {
        if (!ini.Contains("$SHAPE", StringComparison.OrdinalIgnoreCase)) return false;
        using var lines = new StringReader(ini);
        bool inside = false, shape = false;
        while (lines.ReadLine() is { } line)
        {
            string token = Parts(line).Token;
            if (IgnoreCase.Equals(token, Open)) inside = true;
            else if (IgnoreCase.Equals(token, Close)) inside = false;
            else if (inside && IgnoreCase.Equals(token, Fixture)) return false;
            else if (inside && IgnoreCase.Equals(token, "$SHAPE")) shape = true;
        }
        return shape;
    }

    public static BuildingDocument Add(BuildingDocument document, WorldLightLamp lamp)
    {
        Validate(lamp);
        var (blocks, at, insideOtherBlock) = Scan(document);
        if (blocks.Any(block => !block.CanEdit) || insideOtherBlock)
            throw new InvalidOperationException("Repair the malformed component block in the Text tab before adding a lamp.");
        RequireUniquePlacement(blocks, lamp);

        var lines = new List<string> { Open };
        foreach (string field in Fields)
        {
            string? operands = Render(field, lamp);
            if (operands != null) lines.Add(FieldLine(field, operands));
        }
        lines.Add(Close);
        return document.InsertLines(at, lines);
    }

    public static BuildingDocument Update(BuildingDocument document, WorldLightBlock block, WorldLightLamp lamp) =>
        UpdateWithTurns(document, block, lamp, FrozenDictionary<int, Vector2>.Empty);

    internal static BuildingDocument UpdateWithTurns(BuildingDocument document, WorldLightBlock block, WorldLightLamp lamp,
        IReadOnlyDictionary<int, Vector2> followerTurns)
    {
        int end = RequireEditable(document, block);
        Validate(lamp);
        var blocks = Read(document);
        RequireUniquePlacement(blocks, lamp, block.StartLine);
        var edits = new Dictionary<int, IReadOnlyList<string>>();
        CollectEdits(document, block, end, lamp, edits);
        if (followerTurns.Count > 0)
            CollectSelected(document, blocks, followerTurns.Keys, Turn,
                (index, follower) => follower with { Turn = followerTurns[index] }, edits, block.StartLine);
        return Apply(document, edits);
    }

    internal static BuildingDocument UpdateGroups(BuildingDocument document, IReadOnlyCollection<int> indices, string group)
    {
        ValidateGroup(group);
        return UpdateSelected(document, indices, Group, (_, lamp) => lamp with { Group = group });
    }

    internal static BuildingDocument UpdateTurns(BuildingDocument document, IReadOnlyDictionary<int, Vector2> turns) =>
        UpdateSelected(document, turns.Keys, Turn, (index, lamp) => lamp with { Turn = turns[index] });

    internal static BuildingDocument UpdateMany(BuildingDocument document, IReadOnlyDictionary<int, WorldLightLamp> changes)
    {
        if (changes.Count == 0) return document;
        var blocks = Read(document);
        // Check the final placements. Two moving fixtures may exchange their old positions.
        var occupied = new Dictionary<PlacementKey, int>();
        for (int i = 0; i < blocks.Count; i++)
            if (!changes.ContainsKey(i) && blocks[i] is { CanEdit: true, HasRequiredFields: true } other)
                occupied.TryAdd(PlacementKey.From(other.Lamp), other.StartLine);

        var edits = new Dictionary<int, IReadOnlyList<string>>();
        int extraParts = 0;
        foreach (var (index, lamp) in changes)
        {
            var block = Selected(blocks, index);
            int end = RequireEditable(document, block);
            if (!block.HasRequiredFields)
                throw new InvalidOperationException($"Repair the required fields of lamp {index + 1} first.");
            Validate(lamp);
            var placement = PlacementKey.From(lamp);
            if (!occupied.TryAdd(placement, block.StartLine))
                throw new InvalidOperationException(DuplicatePlacement(occupied[placement]));
            if (lamp.IsBulb != block.Lamp.IsBulb) extraParts += lamp.IsBulb ? -1 : 1;
            CollectEdits(document, block, end, lamp, edits);
        }
        if (extraParts > 0 && blocks.Count(b => !b.Lamp.IsBulb) + extraParts > MaximumPartLamps)
            throw new InvalidOperationException(PartLimit);
        return Apply(document, edits);
    }

    static WorldLightBlock Selected(IReadOnlyList<WorldLightBlock> blocks, int index) =>
        index >= 0 && index < blocks.Count ? blocks[index] :
            throw new InvalidOperationException("The lamp selection is out of date. Select the lamps again.");

    // All indices refer to Read(document). Plan the complete gesture against one snapshot
    // so inserting or removing a line never shifts the other selected lamps.
    static BuildingDocument UpdateSelected(BuildingDocument document, IEnumerable<int> indices, string field,
        Func<int, WorldLightLamp, WorldLightLamp> change)
    {
        var edits = new Dictionary<int, IReadOnlyList<string>>();
        CollectSelected(document, Read(document), indices, field, change, edits);
        return Apply(document, edits);
    }

    static void CollectSelected(BuildingDocument document, IReadOnlyList<WorldLightBlock> blocks,
        IEnumerable<int> indices, string field, Func<int, WorldLightLamp, WorldLightLamp> change,
        Dictionary<int, IReadOnlyList<string>> edits, int? editedLine = null)
    {
        // The form already supplied the lead lamp's full edit and checked its new placement.
        var duplicates = blocks.Where(b => b.StartLine != editedLine && b.CanEdit && b.HasRequiredFields)
            .GroupBy(b => PlacementKey.From(b.Lamp)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (int index in indices.Distinct())
        {
            var block = Selected(blocks, index);
            if (block.StartLine == editedLine) continue;
            int end = RequireEditable(document, block);
            if (!block.HasRequiredFields)
                throw new InvalidOperationException($"Repair the required fields of lamp {index + 1} first.");
            if (duplicates.Contains(PlacementKey.From(block.Lamp)))
                throw new InvalidOperationException($"Lamp {index + 1} duplicates another fixture placement. Resolve the duplicate first.");
            var lamp = change(index, block.Lamp);
            Validate(lamp);
            CollectEdits(document, block, end, lamp, edits, field);
        }
    }

    static void CollectEdits(BuildingDocument document, WorldLightBlock block, int end, WorldLightLamp lamp,
        Dictionary<int, IReadOnlyList<string>> edits, string? onlyField = null)
    {
        var fields = FieldLines(document, block.StartLine, end);
        var added = new List<string>();
        foreach (string field in Fields)
        {
            if (onlyField != null && field != onlyField) continue;
            string? before = Render(field, block.Lamp);
            string? after = Render(field, lamp);
            fields.TryGetValue(field, out var matches);
            // A missing or invalid required field can have the same value as the UI's default.
            bool repair = !block.HasRequiredFields && Required(field) && (matches == null || !TryReadField(field,
                Parts(document.Text.Lines[matches[0]].Text).Operands, block.Lamp, out _));
            bool ungroup = onlyField == Group && after == null && matches != null;
            // A former bulb may have raw controls WorldLight ignored. Do not silently
            // reactivate those lines or its unclamped strength on a replacement model.
            bool replaceBulb = block.Lamp.IsBulb && !lamp.IsBulb && matches != null &&
                field is Strength or Turn or Rotate or Angle or FarLight;
            if (before == after && !repair && !ungroup && !replaceBulb) continue;

            if (after == null)
            {
                // Removing only the first line would make a formerly ignored duplicate active.
                if (matches != null)
                    foreach (int i in matches) edits[i] = KeepComment(document.Text.Lines[i].Text);
            }
            else if (matches == null)
            {
                added.Add(FieldIndent(document, fields, block.StartLine) + FieldLine(field, after));
            }
            else
            {
                int i = matches[0];
                string text = document.Text.Lines[i].Text;
                var part = Parts(text);
                var rewritten = new List<string> { after.Length == 0 ? text[..part.TokenEnd] : text[..part.OperandStart] +
                    (part.OperandStart == part.TokenEnd ? " " : "") + after + text[part.OperandEnd..] };
                rewritten.InsertRange(0, KeepComment(text));
                edits[i] = rewritten;
            }
        }
        if (added.Count > 0) edits[end] = [.. added, document.Text.Lines[end].Text];
    }

    public static BuildingDocument Delete(BuildingDocument document, WorldLightBlock block) =>
        DeleteBlocks(document, [block]);

    internal static BuildingDocument DeleteMany(BuildingDocument document, IReadOnlyCollection<int> indices)
    {
        if (indices.Count == 0) return document;
        var blocks = Read(document);
        return DeleteBlocks(document, indices.Distinct().Select(index => Selected(blocks, index)));
    }

    static BuildingDocument DeleteBlocks(BuildingDocument document, IEnumerable<WorldLightBlock> blocks)
    {
        var edits = new Dictionary<int, IReadOnlyList<string>>();
        foreach (var block in blocks)
        {
            int end = RequireEditable(document, block);
            for (int i = block.StartLine; i <= end; i++)
            {
                string text = document.Text.Lines[i].Text;
                if (string.IsNullOrWhiteSpace(text) || BuildingDocument.IsCommentLine(text)) continue;
                edits[i] = KeepComment(text);
            }
        }
        return Apply(document, edits);
    }

    static (IReadOnlyList<WorldLightBlock> Blocks, int InsertionLine, bool InsideOtherBlock) Scan(BuildingDocument document)
    {
        var source = document.Text.Lines;
        string[] tokens = source.Select(line => Parts(line.Text).Token).ToArray();
        var otherEnds = tokens.Where(token => IsComponent(token) && token.EndsWith(EndSuffix, StringComparison.OrdinalIgnoreCase))
            .ToHashSet(IgnoreCase);
        var blocks = new List<WorldLightBlock>();
        var placements = new PlacementList();
        string? otherEnd = null;
        int start = -1;
        bool brokenLampStillOpen = false;
        int insertionLine = source.Count;
        while (insertionLine > 0 && (string.IsNullOrWhiteSpace(source[insertionLine - 1].Text) ||
            BuildingDocument.IsCommentLine(source[insertionLine - 1].Text))) insertionLine--;
        if (insertionLine > 0 && IsEnd(source[insertionLine - 1].Text)) insertionLine--;
        bool insideOtherBlock = false;

        for (int i = 0; i < source.Count; i++)
        {
            if (i == insertionLine) insideOtherBlock = otherEnd != null;
            string token = tokens[i];
            if (start >= 0)
            {
                if (IgnoreCase.Equals(token, Close))
                {
                    string? problem = brokenLampStillOpen ? "The lamp starts inside another lamp." :
                        otherEnd != null ? "The lamp is inside another component block." : null;
                    blocks.Add(ReadBlock(document, start, i, i, problem, placements));
                    start = -1;
                    brokenLampStillOpen = false;
                    continue;
                }
                if (!IsBoundary(document, source[i].Text, token, otherEnds, otherEnd)) continue;
                blocks.Add(ReadBlock(document, start, i, null, $"The lamp has no {Close} before line {i + 1}.", placements));
                start = -1;
                brokenLampStillOpen = true;
            }

            if (IgnoreCase.Equals(token, Open)) start = i;
            else if (IgnoreCase.Equals(token, Close))
            {
                blocks.Add(ReadBlock(document, i, i, i, $"{Close} has no opening {Open}.", placements));
                brokenLampStillOpen = false;
            }
            else if (IgnoreCase.Equals(token, otherEnd)) otherEnd = null;
            else if (otherEnd == null && IsOtherOpen(token, otherEnds)) otherEnd = token + EndSuffix;
        }
        if (start >= 0)
            blocks.Add(ReadBlock(document, start, source.Count, null, $"The lamp has no closing {Close}.", placements));
        if (insertionLine == source.Count) insideOtherBlock = otherEnd != null;
        return (blocks, insertionLine, insideOtherBlock);
    }

    static bool IsBoundary(BuildingDocument document, string text, string token, HashSet<string> otherEnds, string? otherEnd) =>
        IgnoreCase.Equals(token, Open) || IsEnd(text) || IsOtherOpen(token, otherEnds) || otherEnds.Contains(token) ||
        IgnoreCase.Equals(token, otherEnd) ||
        (!Fields.Contains(token, IgnoreCase) && !IgnoreCase.Equals(token, "$SIZE") &&
            (document.Schema.Token(token)?.Recognized == true || BuildingSchema.IsTypeToken(token)));

    static bool IsEnd(string text) => IgnoreCase.Equals(text.Trim(), "end");

    static bool IsOtherOpen(string token, HashSet<string> ends) =>
        IgnoreCase.Equals(token, "$CORE.TYPE") || IgnoreCase.Equals(token, "$CORE.PURPOSE") ||
        (IsComponent(token) && ends.Contains(token + EndSuffix));

    static bool IsComponent(string token) => token.StartsWith('$') && token.Contains('.');

    static WorldLightBlock ReadBlock(BuildingDocument document, int start, int until, int? end, string? structureProblem,
        PlacementList placements)
    {
        var lamp = new WorldLightLamp("", Vector3.Zero, 0);
        var problems = new List<string>();
        if (structureProblem != null) problems.Add($"Line {start + 1}: {structureProblem}");
        var seen = new HashSet<string>(IgnoreCase);
        var valid = new HashSet<string>(IgnoreCase);
        (int Line, string Operands)? strength = null;
        void ReadField(int line, string field, string operands)
        {
            if (!TryReadField(field, operands, lamp, out var read))
                problems.Add($"Line {line + 1}: Invalid {field}.");
            else
            {
                lamp = read;
                valid.Add(field);
            }
        }

        for (int i = start + 1; i < until; i++)
        {
            var part = Parts(document.Text.Lines[i].Text);
            string field = part.Token.ToUpperInvariant();
            if (!Fields.Contains(field))
            {
                if (field.StartsWith('$')) problems.Add($"Line {i + 1}: WorldLight ignores {field}.");
                continue;
            }
            if (!seen.Add(field))
                problems.Add($"Line {i + 1}: Duplicate {field}. The first one is used.");
            else if (field == Strength) strength = (i, part.Operands);
            else ReadField(i, field, part.Operands);
        }
        // The first $FARLIGHT may follow $STRENGTH. A malformed first flag still counts as seen.
        if (strength is { } row) ReadField(row.Line, Strength, row.Operands);
        if (lamp.IsBulb)
        {
            // WorldLight checks the authored strength first, then ignores fixture-only controls.
            if (lamp.FarLight) problems.Add($"Line {start + 1}: A bulb cannot be a far light. WorldLight ignores {FarLight}.");
            if (lamp.Turn != Vector2.Zero) problems.Add($"Line {start + 1}: A bulb cannot turn. WorldLight ignores {Turn}.");
            if (lamp.TurnsPerMinute != 0) problems.Add($"Line {start + 1}: A bulb cannot rotate. WorldLight ignores {Rotate}.");
            if (lamp.Angle != null) problems.Add($"Line {start + 1}: A bulb shines in all directions. WorldLight ignores {Angle}.");
            lamp = lamp with
            {
                Fixture = "NONE", FarLight = false, Turn = Vector2.Zero, TurnsPerMinute = 0, Angle = null,
                Strength = Math.Min(lamp.Strength, WorldLightSettings.MaximumBulbStrength),
            };
        }
        string[] missing = Fields.Where(field => Required(field) && !valid.Contains(field)).ToArray();
        foreach (string field in missing)
            problems.Add($"Line {start + 1}: The lamp needs a valid {field}.");
        if (structureProblem == null && missing.Length == 0 && placements.TryAdd(lamp, start) is { } problem)
            problems.Add($"Line {start + 1}: {problem}");
        return new WorldLightBlock(document, start, end, lamp, problems.AsReadOnly(), structureProblem == null,
            missing.Length == 0, valid.Contains(Color));
    }

    static bool Required(string field) => field is Fixture or Position or Strength;
    static float StrengthLimit(WorldLightLamp lamp) => lamp.FarLight ? WorldLightSettings.MaximumFarStrength : MaximumStrength;

    static bool TryReadField(string field, string operands, WorldLightLamp current, out WorldLightLamp lamp)
    {
        string[] words = operands.Split(WordBlanks, StringSplitOptions.RemoveEmptyEntries);
        lamp = current;
        switch (field)
        {
            case Fixture when words.Length == 1 && IsName(words[0]):
                lamp = current with { Fixture = words[0] };
                return true;
            case Position when TryNumbers(words, 3, out var position):
                lamp = current with { Position = new Vector3(position[0], position[1], position[2]) };
                return true;
            case Strength when TryNumbers(words, 1, out var strength) && strength[0] >= 0 && strength[0] <= StrengthLimit(current):
                lamp = current with { Strength = strength[0] };
                return true;
            case Rotation when TryNumbers(words, 3, out var rotation):
                lamp = current with { Rotation = new Vector3(rotation[0], rotation[1], rotation[2]) };
                return true;
            case Turn when TryNumbers(words, 2, out var turn):
                lamp = current with { Turn = new Vector2(turn[0], turn[1]) };
                return true;
            case Color when words.Length == 3 &&
                byte.TryParse(words[0], NumberStyles.None, Invariant, out var r) &&
                byte.TryParse(words[1], NumberStyles.None, Invariant, out var g) &&
                byte.TryParse(words[2], NumberStyles.None, Invariant, out var b):
                lamp = current with { Color = new WorldLightColor(r, g, b) };
                return true;
            case Angle when words.Length is 1 or 2 && TryNumbers(words, words.Length, out var angles) && angles.All(ValidAngle):
                lamp = current with { Angle = new WorldLightAngle(angles[0], angles.Length == 2 ? angles[1] : null) };
                return true;
            case Mode when words.Length == 1:
                switch (words[0].ToUpperInvariant())
                {
                    case "NIGHT": lamp = current with { Mode = WorldLightMode.Night }; return true;
                    case "ALWAYS": lamp = current with { Mode = WorldLightMode.Always }; return true;
                    case "OFF": lamp = current with { Mode = WorldLightMode.Off }; return true;
                    default: return false;
                }
            case Group when words.Length == 1 && IsName(words[0]):
                lamp = current with { Group = words[0].ToUpperInvariant() };
                return true;
            case Rotate when TryNumbers(words, 1, out var speed) && ValidSpeed(speed[0]):
                lamp = current with { TurnsPerMinute = speed[0] };
                return true;
            case NoShadows when words.Length == 0:
                lamp = current with { NoShadows = true };
                return true;
            case FarLight when words.Length == 0:
                lamp = current with { FarLight = true };
                return true;
            case Blink when words.Length is >= 1 and <= 3 && TryNumbers(words, words.Length, out var cycle):
                var blink = cycle.Length switch
                {
                    1 => new WorldLightBlink(cycle[0]),
                    2 => new WorldLightBlink(cycle[0], cycle[1]),
                    _ => new WorldLightBlink(cycle[0], cycle[1], cycle[2]),
                };
                if (!ValidBlink(blink)) return false;
                lamp = current with { Blink = blink };
                return true;
            default:
                return false;
        }
    }

    static bool TryNumbers(string[] words, int count, out float[] values)
    {
        values = new float[count];
        if (words.Length != count) return false;
        for (int i = 0; i < count; i++)
            if (words[i].StartsWith('+') || !float.TryParse(words[i], NumberStyles.Float, Invariant, out values[i]) ||
                !float.IsFinite(values[i])) return false;
        return true;
    }

    internal static void Validate(WorldLightLamp lamp)
    {
        ArgumentNullException.ThrowIfNull(lamp);
        if (!IsName(lamp.Fixture)) throw new ArgumentException("Choose a fixture ID of up to 63 letters, digits or underscores.", nameof(lamp));
        if (lamp.IsBulb && (lamp.FarLight || lamp.Turn != Vector2.Zero || lamp.TurnsPerMinute != 0 || lamp.Angle != null))
            throw new ArgumentException("A bulb cannot use far light, aiming, rotation speed or beam angles.", nameof(lamp));
        if (!float.IsFinite(lamp.Strength) || lamp.Strength < 0 || lamp.Strength > StrengthLimit(lamp))
            throw new ArgumentException($"Strength must be between 0 and {StrengthLimit(lamp)}.", nameof(lamp));
        if (!Finite(lamp.Position) || !Finite(lamp.Rotation) || !float.IsFinite(lamp.Turn.X) || !float.IsFinite(lamp.Turn.Y))
            throw new ArgumentException("Position, rotation and turn must contain finite values.", nameof(lamp));
        if (lamp.Angle is { } angle && (!ValidAngle(angle.Horizontal) || (angle.Vertical is float v && !ValidAngle(v))))
            throw new ArgumentException("Each beam angle must be greater than 0 and less than 180 degrees.", nameof(lamp));
        if (!Enum.IsDefined(lamp.Mode)) throw new ArgumentException("Choose Night, Always or Off.", nameof(lamp));
        if (!ValidSpeed(lamp.TurnsPerMinute))
            throw new ArgumentException("Rotation speed must be between -120 and 120 turns per minute.", nameof(lamp));
        if (lamp.Blink is { } blink && !ValidBlink(blink))
            throw new ArgumentException("Every must be 0.05 to 3600 seconds. Lit for must be positive and at most one cycle. Start must be zero or more and less than one cycle.", nameof(lamp));
        ValidateGroup(lamp.Group);
    }

    internal static void ValidateGroup(string group)
    {
        if (group != "" && !IsName(group))
            throw new ArgumentException("Group names can have up to 63 letters, digits or underscores.", nameof(group));
    }

    static bool IsName(string? name) => name is { Length: > 0 and <= 63 } &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
    static bool ValidAngle(float number) => number is > 0 and < 180;
    static bool ValidSpeed(float number) => number is >= -120 and <= 120;
    static bool ValidBlink(WorldLightBlink blink) => blink.Every is >= 0.05f and <= 3600 &&
        blink.LitFor > 0 && blink.LitFor <= blink.Every && blink.Start >= 0 && blink.Start < blink.Every;
    static bool Finite(Vector3 vector) => float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);
    static string Numbers(params float[] values) => string.Join(" ", values.Select(value => value == 0 ? "0" : value.ToString("R", Invariant)));

    // WorldLight hashes the canonical catalogue ID and the six coordinates in fixed notation
    // with three decimal places. Positive and negative zero get the same tag.
    internal readonly record struct PlacementKey(string Fixture, string Position, string Rotation)
    {
        public static PlacementKey From(WorldLightLamp lamp) => new(lamp.Fixture.ToUpperInvariant(), VectorKey(lamp.Position), VectorKey(lamp.Rotation));

        static string VectorKey(Vector3 vector) => string.Join(" ", Coordinate(vector.X), Coordinate(vector.Y), Coordinate(vector.Z));

        static string Coordinate(float value)
        {
            string formatted = value.ToString("F3", Invariant);
            return formatted == "-0.000" ? "0.000" : formatted;
        }
    }

    static string DuplicatePlacement(int first) => $"This fixture already has the same position and rotation on line {first + 1}.";
    static readonly string LampLimit = $"A building can have at most {MaximumLamps} WorldLight lamps.";
    static readonly string PartLimit = $"Only {MaximumPartLamps} lights can have fixtures on one building. Bulbs use no building parts.";

    // Both the document and the live preview admit lamps in file order. A dropped
    // duplicate or over-budget fixture must not consume a slot for a later bulb.
    internal sealed class PlacementList
    {
        readonly Dictionary<PlacementKey, int> _placements = [];
        int _parts;

        internal string? TryAdd(WorldLightLamp lamp, int line)
        {
            var placement = PlacementKey.From(lamp);
            if (_placements.TryGetValue(placement, out int first)) return DuplicatePlacement(first);
            if (_placements.Count >= MaximumLamps) return LampLimit;
            if (!lamp.IsBulb && _parts >= MaximumPartLamps) return PartLimit;
            _placements.Add(placement, line);
            if (!lamp.IsBulb) _parts++;
            return null;
        }
    }

    static void RequireUniquePlacement(IReadOnlyList<WorldLightBlock> blocks, WorldLightLamp lamp, int? current = null)
    {
        if (PlacementConflict(blocks, lamp, current) is { } reason) throw new InvalidOperationException(reason);
    }

    internal static string? PlacementConflict(IReadOnlyList<WorldLightBlock> blocks, WorldLightLamp lamp, int? current)
    {
        if (current == null && blocks.Count >= MaximumLamps) return LampLimit;
        if (!lamp.IsBulb && (current == null || blocks.Any(b => b.StartLine == current && b.Lamp.IsBulb)) &&
            blocks.Count(b => !b.Lamp.IsBulb) >= MaximumPartLamps) return PartLimit;
        var placement = PlacementKey.From(lamp);
        var duplicate = blocks.FirstOrDefault(block => block.StartLine != current && block.CanEdit &&
            block.HasRequiredFields && IgnoreCase.Equals(block.Lamp.Fixture, lamp.Fixture) &&
            Vector3.DistanceSquared(block.Lamp.Position, lamp.Position) <= .002f * .002f &&
            PlacementKey.From(block.Lamp) == placement);
        return duplicate == null ? null : DuplicatePlacement(duplicate.StartLine);
    }

    // Null omits a field. Empty operands write a bare flag.
    static string FieldLine(string field, string operands) => operands.Length == 0 ? field : field + " " + operands;

    static string? Render(string field, WorldLightLamp lamp) => field switch
    {
        Fixture => lamp.IsBulb ? "NONE" : lamp.Fixture,
        Position => Numbers(lamp.Position.X, lamp.Position.Y, lamp.Position.Z),
        Strength => Numbers(lamp.IsBulb ? Math.Min(lamp.Strength, WorldLightSettings.MaximumBulbStrength) : lamp.Strength),
        Rotation when lamp.Rotation != Vector3.Zero => Numbers(lamp.Rotation.X, lamp.Rotation.Y, lamp.Rotation.Z),
        Turn when lamp.Turn != Vector2.Zero => Numbers(lamp.Turn.X, lamp.Turn.Y),
        Color when lamp.Color != WorldLightColor.White => FormattableString.Invariant($"{lamp.Color.R} {lamp.Color.G} {lamp.Color.B}"),
        Angle when lamp.Angle is { } angle => angle.Vertical is float vertical ? Numbers(angle.Horizontal, vertical) : Numbers(angle.Horizontal),
        Mode when lamp.Mode != WorldLightMode.Night => lamp.Mode.ToString().ToUpperInvariant(),
        Group when lamp.Group.Length > 0 => lamp.Group.ToUpperInvariant(),
        Rotate when lamp.TurnsPerMinute != 0 => Numbers(lamp.TurnsPerMinute),
        NoShadows when lamp.NoShadows => "",
        FarLight when lamp.FarLight => "",
        Blink when lamp.Blink is { } blink => blink.Start != 0 ? Numbers(blink.Every, blink.LitFor, blink.Start) :
            blink.LitFor != blink.Every / 2f ? Numbers(blink.Every, blink.LitFor) : Numbers(blink.Every),
        _ => null
    };

    static int RequireEditable(BuildingDocument document, WorldLightBlock block)
    {
        if (!ReferenceEquals(document, block.Document))
            throw new InvalidOperationException("The lamp selection is out of date. Select it again in the current document.");
        if (!block.CanEdit || block.EndLine is not int end)
            throw new InvalidOperationException("Repair the malformed lamp block in the Text tab before editing it here.");
        return end;
    }

    static Dictionary<string, List<int>> FieldLines(BuildingDocument document, int start, int end)
    {
        var fields = new Dictionary<string, List<int>>(IgnoreCase);
        for (int i = start + 1; i < end; i++)
        {
            string token = Parts(document.Text.Lines[i].Text).Token;
            if (!Fields.Contains(token, IgnoreCase)) continue;
            if (!fields.TryGetValue(token, out var lines)) fields[token] = lines = new List<int>();
            lines.Add(i);
        }
        return fields;
    }

    static string FieldIndent(BuildingDocument document, Dictionary<string, List<int>> fields, int start)
    {
        int i = fields.Count > 0 ? fields.Values.Min(lines => lines[0]) : start;
        string line = document.Text.Lines[i].Text;
        return line[..(line.Length - line.TrimStart(CoreBlanks).Length)];
    }

    static (string Token, string Operands, int TokenEnd, int OperandStart, int OperandEnd) Parts(string text)
    {
        int start = text.Length - text.TrimStart(CoreBlanks).Length;
        int tokenEnd = start;
        while (tokenEnd < text.Length && !CoreBlanks.Contains(text[tokenEnd])) tokenEnd++;
        int operandStart = tokenEnd;
        while (operandStart < text.Length && CoreBlanks.Contains(text[operandStart])) operandStart++;
        int operandEnd = text.Length;
        while (operandEnd > operandStart && CoreBlanks.Contains(text[operandEnd - 1])) operandEnd--;
        return (text[start..tokenEnd], text[operandStart..operandEnd], tokenEnd, operandStart, operandEnd);
    }

    // Core accepts full-line # comments only. If a deliberately edited line contained an inline
    // note, move the note to a full-line comment so the newly written field reaches WorldLight.
    static IReadOnlyList<string> KeepComment(string text)
    {
        var part = Parts(text);
        for (int i = part.OperandStart; i < part.OperandEnd; i++)
        {
            if (i > part.OperandStart && !WordBlanks.Contains(text[i - 1])) continue;
            bool slash = text.AsSpan(i).StartsWith("//", StringComparison.Ordinal);
            if (text[i] != '#' && !slash) continue;
            string indent = text[..(text.Length - text.TrimStart(CoreBlanks).Length)];
            return [indent + (slash ? "# " : "") + text[i..]];
        }
        return [];
    }

    static BuildingDocument Apply(BuildingDocument document, Dictionary<int, IReadOnlyList<string>> edits)
    {
        if (edits.Count == 0) return document;
        string ending = document.Text.DominantEnding;
        var lines = new List<IniLine>();
        for (int i = 0; i < document.Text.Lines.Count; i++)
        {
            var original = document.Text.Lines[i];
            if (!edits.TryGetValue(i, out var replacement)) lines.Add(original);
            else
                for (int j = 0; j < replacement.Count; j++)
                    lines.Add(new IniLine(replacement[j], j == replacement.Count - 1 ? original.Ending : ending));
        }
        return document.WithLines(lines);
    }
}
