using System.Globalization;
using System.Text;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Roads;

namespace WorldOverhaul.BuildingEditor.Graphs;

/// <summary>Reads the editable source records and projects changes back onto the original INI.
/// The same slot numbering is used for parsing, editing and checking a save.</summary>
public static class LegacyGraphIni
{
    const string Tram = "$SOVIET_BUILDING_CONNECTION_TRAM_SPECIAL";
    const string Road = "$CONNECTION_ROAD";
    const string Station = "$VEHICLE_STATION";
    const string Parking = "$VEHICLE_PARKING";
    const string NotBlock = "$STATION_NOT_BLOCK";
    const string NotFlip = "$ROADVEHICLE_NOTFLIP";

    // ini_reader.cpp counts these in the door index even though none appears in the road graph.
    static readonly HashSet<string> OtherConnections = new(StringComparer.Ordinal)
    {
        "$CONNECTION_RAIL", "$CONNECTION_RAIL_ALLOWPASS", "$CONNECTION_RAIL_ALLOWPASS_INPUT",
        "$CONNECTION_RAIL_ALLOWPASS_OUTPUT", "$CONNECTION_RAIL_BORDER", "$CONNECTION_RAIL_HEIGHT",
        "$CONNECTION_AIRROAD", "$CONNECTION_AIRPLANE", "$CONNECTION_PEDESTRIAN", "$CONNECTION_PEDESTRIAN_ALLOWPASS",
        "$CONNECTION_PEDESTRIAN_NOTPICK", "$CONNECTION_CONNECTION", "$CONNECTION_PIPE_INPUT", "$CONNECTION_PIPE_OUTPUT",
        "$CONNECTION_STEAM_INPUT", "$CONNECTION_STEAM_OUTPUT", "$CONNECTION_WATERPIPE_INPUT", "$CONNECTION_WATERPIPE_OUTPUT",
        "$CONNECTION_SEWAGE_INPUT", "$CONNECTION_SEWAGE_OUTPUT", "$CONNECTION_FENCE", "$CONNECTION_HEATING_SMALL",
        "$CONNECTION_HEATING_BIG", "$CONNECTION_ELETRIC_HIGH_INPUT", "$CONNECTION_ELETRIC_HIGH_OUTPUT",
        "$CONNECTION_ELETRIC_HIGH_INPUT_ONLY", "$CONNECTION_ELETRIC_HIGH_OUTPUT_ONLY", "$CONNECTION_ELETRIC_LOW_INPUT",
        "$CONNECTION_ELETRIC_LOW_OUTPUT", "$CONNECTION_ELETRIC_LOW_INPUT_ONLY", "$CONNECTION_ELETRIC_LOW_OUTPUT_ONLY",
        "$CONNECTION_CONVEYOR_INPUT", "$CONNECTION_CONVEYOR_OUTPUT", "$CONNECTION_BULK_INPUT", "$CONNECTION_BULK_OUTPUT",
        "$CONNECTION_CABLEWAY"
    };
    static readonly HashSet<string> NonIndexConnections = new(StringComparer.Ordinal)
    {
        "$CONNECTION_ADVANCED_POINT", "$CONNECTION_RAIL_DEADEND", "$CONNECTION_ROAD_DEAD", "$CONNECTION_RAIL_DEAD",
        "$CONNECTION_WATER_DEAD", "$CONNECTION_MUDROAD_DEAD", "$CONNECTION_PEDESTRIAN_DEAD", "$CONNECTION_AIRPORT_DEAD",
        "$CONNECTION_TRAMROAD_DEAD", "$CONNECTION_TRAMTROLLEYS_DEAD", "$CONNECTIONS_ROAD_DEAD_SQUARE",
        "$CONNECTIONS_PEDESTRIAN_DEAD_SQUARE", "$CONNECTIONS_WATER_DEAD_SQUARE", "$CONNECTIONS_AIRPORT_DEAD_SQUARE",
        "$CONNECTIONS_DEAD_MAKE_FROM_ROADS", "$CONNECTIONS_DEAD_MAKE_FROM_CONNECTIONS", "$CONNECTIONS_SPACE"
    };
    static readonly Dictionary<string, (string Use, bool AllowPass)> Doors = new(StringComparer.Ordinal)
    {
        [Road] = ("both", false), [Road + "_BORDER"] = ("both", false),
        [Road + "_HEIGHT"] = ("both", true), [Road + "_ALLOWPASS"] = ("both", true),
        [Road + "_INPUT"] = ("in", false), [Road + "_OUTPUT"] = ("out", false), [Tram] = ("both", false)
    };
    static readonly Dictionary<string, string> PointHeads = new(StringComparer.Ordinal)
    {
        ["advanced"] = "$VEHICLE_PARKING_ADVANCED_POINT", ["stationEntry"] = "$VEHICLE_STATION_NOT_BLOCK_ENTRY_POINT",
        ["stationDetour"] = "$STATION_NOT_BLOCK_DETOUR_POINT", ["parkingDetour"] = "$PARKING_NOT_BLOCK_DETOUR_POINT"
    };

    public static uint NextDoorIndex(BuildingDocument document) => (uint)new Source(document).DoorSlots.Count;

    /// <summary>Reads the raw road-vehicle INI records into the editor document model. This deliberately
    /// does not project them into the lane/geometry graph used by buildingGraph.</summary>
    internal static LegacyGraphSnapshot ReadRecords(BuildingText text, string building)
    {
        var source = new Source(text);
        var doors = new List<LegacyGraphDoor>();
        var bayRecords = new List<(int Head, LegacyGraphBay Bay)>();
        var points = new List<LegacyGraphPoint>();
        var notes = new List<string>();

        foreach (var slot in source.DoorSlots.Select((value, index) => (value, index)))
        {
            var (entry, index) = slot;
            if (entry.Reserved) continue;
            var head = source.Words[entry.Head];
            string token = head.Text;
            var (use, allowPass) = Doors[token];
            int operand = entry.Head + 1;
            if (token == Tram) operand += 12;
            if (!TryPoint(source.Words, operand, out var center) || !TryPoint(source.Words, operand + 3, out var inner))
            {
                notes.Add($"line {head.NativeLine}: {token} has missing or bad operands; skipped");
                continue;
            }
            doors.Add(new((uint)index, use, center, inner, allowPass, SourceLabel(token, head.NativeLine)));
        }

        ReadBays(source.Stations, "service");
        ReadBays(source.ParkingSlots, "garage");
        var bays = bayRecords.OrderBy(record => record.Head).Select(record => record.Bay).ToList();

        void ReadBays(List<Slot> slots, string kind)
        {
            for (int index = 0; index < slots.Count; ++index)
            {
                var entry = slots[index];
                if (entry.Reserved) continue;
                var head = source.Words[entry.Head];
                if (!TryPoint(source.Words, entry.Head + 1, out var stop) || !TryPoint(source.Words, entry.Head + 4, out var turn))
                {
                    notes.Add($"line {head.NativeLine}: {head.Text} has missing or bad operands; skipped");
                    continue;
                }
                string type = head.Text == "$VEHICLE_PARKING_PERSONAL" ? "personal" : kind;
                bayRecords.Add((entry.Head, new(type, (uint)index, stop, turn, SourceLabel(head.Text, head.NativeLine))));
            }
        }

        foreach (int headIndex in source.Points)
        {
            var head = source.Words[headIndex];
            bool pid = head.Text.EndsWith("_PID", StringComparison.Ordinal);
            string token = pid ? head.Text[..^4] : head.Text;
            string kind = PointHeads.First(pair => pair.Value == token).Key;
            int bay = -1, operand = headIndex + 1;
            if (pid)
            {
                if (!TryInt(source.Words, operand, out int id))
                {
                    notes.Add($"line {head.NativeLine}: {head.Text} has missing or bad operands; skipped");
                    continue;
                }
                operand++;
                bay = id;
            }
            if (!TryPoint(source.Words, operand, out var position))
            {
                notes.Add($"line {head.NativeLine}: {head.Text} has missing or bad operands; skipped");
                continue;
            }
            points.Add(new(kind, bay, position, SourceLabel(head.Text, head.NativeLine)));
        }

        bool stationNotBlock = source.Rules.Any(i => source.Words[i].Text == NotBlock);
        bool notFlip = source.Rules.Any(i => source.Words[i].Text == NotFlip);
        foreach (var word in source.Words)
            if (word.Text.StartsWith("$CONNECTION", StringComparison.Ordinal) &&
                word.Text != Tram && !Doors.ContainsKey(word.Text) && !OtherConnections.Contains(word.Text) && !NonIndexConnections.Contains(word.Text))
                notes.Add($"line {word.NativeLine}: unknown connection word {word.Text} (not counted)");
        if (source.Stations.Count > 32) notes.Add("more than 32 stations: the game keeps 32");
        return new LegacyGraphSnapshot(building, stationNotBlock, notFlip, doors, bays, points)
        { IniReaderNotes = notes.Count == 0 ? null : string.Join("\n", notes) };

        static string SourceLabel(string token, int line) => token.TrimStart('$') + " line " + line.ToString(CultureInfo.InvariantCulture);
        static bool TryInt(List<Word> words, int first, out int value)
        {
            value = 0;
            if (first >= words.Count || !Number(words[first].Text, out var n) ||
                n != Math.Truncate(n) || n < 0 || n >= 100) return false;
            value = (int)n;
            return true;
        }
        static bool TryPoint(List<Word> words, int first, out GraphPoint point)
        {
            point = default;
            if (first < 0 || first + 2 >= words.Count) return false;
            if (!Number(words[first].Text, out double x) || !Number(words[first + 1].Text, out double y) || !Number(words[first + 2].Text, out double z)) return false;
            point = new(x, y, z);
            return true;
        }
        static bool Number(string value, out double number)
        {
            number = 0;
            return !value.StartsWith('$') && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
        }
    }

    // The game consumes these fixed numeric operands across whitespace. The general INI editor
    // describes the customary line layout. Accept an alternative only when the complete native
    // record is present, leaving errors for missing, extra or malformed coordinates visible.
    internal static bool ValidAlternateLayout(BuildingDocument document, Directive record)
    {
        string token = record.Name;
        bool pid = token.EndsWith("_PID", StringComparison.Ordinal);
        bool point = PointHeads.ContainsValue(pid ? token[..^4] : token);
        int count = token switch
        {
            Tram => 18,
            Station or Parking or "$VEHICLE_PARKING_PERSONAL" or "$COST_WORK_VEHICLE_STATION" => 6,
            _ when Doors.ContainsKey(token) => 6,
            _ when point => pid ? 4 : 3,
            _ => 0
        };
        if (count == 0) return false;

        var words = document.Text.Lines.Skip(record.Line).Take(record.EndLine - record.Line + 1)
            .Select(line => line.Text.TrimStart())
            .Where(line => !line.StartsWith('#'))
            .SelectMany(line => line.Split([' ', '\t', '\v', '\f'], StringSplitOptions.RemoveEmptyEntries))
            .Skip(1).TakeWhile(w => !w.StartsWith('$') && !w.StartsWith('#') && !w.StartsWith("//", StringComparison.Ordinal) &&
                !w.Equals("end", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (words.Length != count && !(token == "$VEHICLE_STATION_NOT_BLOCK_ENTRY_POINT" && words.Length == count + 1))
            return false;
        for (int i = 0; i < words.Length; i++)
        {
            if (!double.TryParse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
                !double.IsFinite(value)) return false;
            if (pid && i == 0 && (value != Math.Truncate(value) || Math.Abs(value) > 1e6)) return false;
        }
        return true;
    }

    public static uint NextBayIndex(BuildingDocument document, string kind)
    {
        var source = new Source(document);
        return (uint)(kind == "service" ? source.Stations : source.ParkingSlots).Count;
    }

    public static LegacyGraphSnapshot WithoutDoor(LegacyGraphSnapshot graph, uint index)
    {
        var removed = graph.Doors.FirstOrDefault(d => d.Index == index)
            ?? throw new InvalidDataException($"Door {index} is missing.");
        if (KnownDoorVariant(removed) == Tram)
            throw new InvalidDataException("This door is part of a compound tram connection. Its two rail connections must be preserved.");
        if (graph.NotFlip && graph.Bays.Any(b => b.Index >= index && graph.Doors.Any(d => d.Index == b.Index)))
            throw new InvalidDataException("The no-flip rule links each bay to the matching door number. Removing this door changes those links.");
        var survivors = graph.Doors.Where(d => d.Index != index).ToArray();
        uint Renumber(uint n) => n > index ? n - 1 : n;
        var paired = graph.Doors.Where(d => d.AllowPass).ToDictionary(d => d.Index);
        var newPairs = survivors.Where(d => d.AllowPass).ToDictionary(d => Renumber(d.Index));
        foreach (var door in survivors.Where(d => d.AllowPass))
        {
            paired.TryGetValue(door.Index ^ 1u, out var previous);
            newPairs.TryGetValue(Renumber(door.Index) ^ 1u, out var next);
            if (previous != next && (next != null || previous?.Index != index))
                throw new InvalidDataException($"Removing door {index} would pair allow-pass door {door.Index} with a different connection.");
        }
        return graph with { Doors = survivors.Select(d => d with { Index = Renumber(d.Index) }).ToArray() };
    }

    public static LegacyGraphSnapshot WithoutBay(LegacyGraphSnapshot graph, string kind, uint index)
    {
        for (int i = 0; i < graph.Bays.Count; i++)
            if (graph.Bays[i].Kind == kind && graph.Bays[i].Index == index)
                return WithoutBays(graph, new HashSet<int> { i });
        throw new InvalidDataException($"The {kind} bay {index} is missing.");
    }

    /// <summary>Removes the selected rows in one edit. Service stations and parking bays each
    /// have their own native index sequence. Garage and personal bays share the parking sequence.</summary>
    public static LegacyGraphSnapshot WithoutBays(LegacyGraphSnapshot graph, IReadOnlySet<int> selectedOrdinals)
    {
        if (selectedOrdinals.Count == 0) return graph;
        if (selectedOrdinals.Any(i => i < 0 || i >= graph.Bays.Count))
            throw new InvalidDataException("The selected bay list has changed. Select the bays again before removing them.");
        var removed = selectedOrdinals.Select(i => graph.Bays[i]).ToDictionary(b => (b.Kind == "service", b.Index));
        var removedByPool = removed.Values.ToLookup(b => b.Kind == "service", b => b.Index);
        var renumbered = new Dictionary<(bool Service, uint Index), uint>();
        var bays = new List<LegacyGraphBay>(graph.Bays.Count - selectedOrdinals.Count);
        var doors = graph.Doors.Select(d => d.Index).ToHashSet();
        foreach (var bay in graph.Bays)
        {
            bool service = bay.Kind == "service";
            if (removed.ContainsKey((service, bay.Index))) continue;
            uint next = bay.Index - (uint)removedByPool[service].Count(index => index < bay.Index);
            if (next != bay.Index && graph.NotFlip && (doors.Contains(bay.Index) || doors.Contains(next)))
                throw new InvalidDataException($"Removing these bays would renumber {bay.Kind} bay {bay.Index} to {next} and change its door under the no-flip rule. Keep the earlier bays or change that rule first.");
            renumbered.Add((service, bay.Index), next);
            bays.Add(next == bay.Index ? bay : bay with { Index = next });
        }

        var points = graph.Points.ToArray();
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            if (point.Bay < 0) continue;
            bool service = point.Kind switch
            {
                "stationEntry" or "stationDetour" => true,
                "advanced" or "parkingDetour" => false,
                _ => throw new InvalidDataException($"Route point {i + 1} has unknown kind '{point.Kind}'. Correct its kind before removing bays.")
            };
            var key = (Service: service, Index: (uint)point.Bay);
            if (removed.TryGetValue(key, out var owner))
                throw new InvalidDataException($"Route point {i + 1} is assigned to {owner.Kind} bay {owner.Index}. Remove or reassign this point before removing its bay.");
            if (renumbered.TryGetValue(key, out uint next))
            {
                if (next != key.Index) points[i] = point with { Bay = (int)next };
            }
            else if (renumbered.Any(pair => pair.Key.Service == service && pair.Value == key.Index))
                throw new InvalidDataException($"Route point {i + 1} refers to unlisted bay {point.Bay}. Reassign it before renumbering a bay into that slot.");
        }
        return graph with { Bays = bays.ToArray(), Points = points };
    }

    public static BuildingDocument Apply(BuildingDocument document, LegacyGraphSnapshot original, LegacyGraphSnapshot desired)
    {
        var src = new Source(document);
        var edit = new Edits(document, src.Words);
        SetRule(NotBlock, desired.StationNotBlock);
        SetRule(NotFlip, desired.NotFlip);

        var oldDoors = ByIndex(original.Doors, d => d.Index, "door");
        var newDoors = ByIndex(desired.Doors, d => d.Index, "door");
        ProjectSlots(src.DoorSlots, oldDoors, newDoors, "door", d => d.Source, edit.End, WriteDoor, DeleteDoor);

        var addedBays = new Dictionary<LegacyGraphBay, int>();
        var retainedBays = new Dictionary<LegacyGraphBay, int>();
        foreach (bool service in new[] { true, false })
        {
            string pool = service ? "service bay" : "parking bay";
            var oldBays = ByIndex(original.Bays.Where(b => (b.Kind == "service") == service), b => b.Index, pool);
            var newBays = ByIndex(desired.Bays.Where(b => (b.Kind == "service") == service), b => b.Index, pool);
            ProjectSlots(service ? src.Stations : src.ParkingSlots, oldBays, newBays, pool, b => b.Source, edit.End, WriteBay,
                (head, bay) => { src.RequireSource(head, bay.Source); edit.Remove(head, 6); });
        }

        // A bay's slot number belongs to its own pool, but service and parking may be interleaved.
        // If a new bay precedes an existing one in the other pool, insert it there.
        int nextBay = edit.End;
        var bayInsertions = new List<(int At, string[] Lines)>();
        foreach (var bay in desired.Bays.Reverse())
        {
            if (addedBays.TryGetValue(bay, out int limit))
            {
                nextBay = Math.Min(nextBay, limit);
                bayInsertions.Add((nextBay, [$"{BayHead(bay.Kind)} {Coordinates(bay.Stop)} {Coordinates(bay.Turn)}"]));
            }
            else
                nextBay = retainedBays[bay];
        }
        foreach (var (at, lines) in bayInsertions.AsEnumerable().Reverse()) edit.Insert(at, lines);

        var oldPoints = src.LocatePoints(original.Points);
        int oldAt = 0, newAt = 0;
        // Retain original point lines and their comments across inserts/deletes. Unlabelled or
        // reordered XML can be projected too: replace the unmatched gaps in driving order.
        for (int n = 0; n < desired.Points.Count; n++)
        {
            string provenance = desired.Points[n].Source;
            if (string.IsNullOrEmpty(provenance)) continue;
            int match = oldAt;
            while (match < original.Points.Count && original.Points[match].Source != provenance) match++;
            if (match == original.Points.Count) continue;
            WritePointGap(match, n, oldPoints[match]);
            WritePoint(oldPoints[match], original.Points[match], desired.Points[n]);
            oldAt = match + 1;
            newAt = n + 1;
        }
        WritePointGap(original.Points.Count, desired.Points.Count, edit.End);

        var candidate = edit.Build();
        if (ReferenceEquals(candidate, document) && original.RoutingEquals(desired)) return document;
        var check = LegacyGraphCodec.FromIni(candidate.Text.Encode(), desired.Building);
        if (!check.RoutingEquals(desired))
            throw new InvalidDataException("This legacy graph cannot be written in that INI order or with those slot numbers. No changes were saved.");
        return candidate;

        void SetRule(string token, bool enabled)
        {
            var heads = src.Rules.Where(i => src.Words[i].Text == token).ToArray();
            if (enabled && heads.Length == 0) edit.Insert(edit.End, [token]);
            if (!enabled) foreach (int i in heads) edit.Remove(i, 0);
        }

        void WriteDoor(int? head, LegacyGraphDoor? before, LegacyGraphDoor after, int beforeWord)
        {
            string? existing = head.HasValue ? src.Words[head.Value].Text : null;
            string name = DoorHead(existing, after);
            if (!head.HasValue)
            {
                edit.Insert(beforeWord, [name, Coordinates(after.Center), Coordinates(after.Inner)]);
                return;
            }
            src.RequireSource(head.Value, before!.Source);
            edit.Set(head.Value, name);
            int first = head.Value + (name == Tram ? 13 : 1);
            edit.Vec(first, before!.Center, after.Center);
            edit.Vec(first + 3, before.Inner, after.Inner);
        }

        void DeleteDoor(int head, LegacyGraphDoor door)
        {
            src.RequireSource(head, door.Source);
            if (src.Words[head].Text == Tram)
                throw new InvalidDataException($"Door {door.Index} belongs to a compound tram connection. Its two rail connections must be preserved.");
            if (src.OwnsAdvancedPoints.Contains(head))
                throw new InvalidDataException($"Door {door.Index} owns $CONNECTION_ADVANCED_POINT records. Remove or reassign those connection points before removing its door.");
            edit.Remove(head, 6);
        }

        void WriteBay(int? head, LegacyGraphBay? before, LegacyGraphBay after, int beforeWord)
        {
            if (!head.HasValue) { addedBays.Add(after, beforeWord); return; }
            src.RequireSource(head.Value, before!.Source);
            retainedBays.Add(after, head.Value);
            edit.Set(head.Value, BayHead(after.Kind));
            edit.Vec(head.Value + 1, before!.Stop, after.Stop);
            edit.Vec(head.Value + 4, before.Turn, after.Turn);
        }

        void WritePointGap(int oldEnd, int newEnd, int insertAt)
        {
            while (oldAt < oldEnd && newAt < newEnd)
            {
                WritePoint(oldPoints[oldAt], original.Points[oldAt], desired.Points[newAt]);
                oldAt++;
                newAt++;
            }
            while (oldAt < oldEnd)
            {
                int head = oldPoints[oldAt++];
                edit.Remove(head, src.Words[head].Text.EndsWith("_PID", StringComparison.Ordinal) ? 4 : 3);
            }
            while (newAt < newEnd)
            {
                var p = desired.Points[newAt++];
                edit.Insert(insertAt, [$"{PointHead(p, includeBay: true)} {Coordinates(p.Position)}"]);
            }
        }

        void WritePoint(int head, LegacyGraphPoint before, LegacyGraphPoint after)
        {
            bool hadPid = src.Words[head].Text.EndsWith("_PID", StringComparison.Ordinal);
            if (before.Kind != after.Kind || before.Bay != after.Bay)
            {
                edit.Set(head, PointHead(after, includeBay: !hadPid));
                if (hadPid)
                    edit.Set(head + 1, after.Bay < 0 ? "" : after.Bay.ToString(CultureInfo.InvariantCulture));
            }
            edit.Vec(head + (hadPid ? 2 : 1), before.Position, after.Position);
        }
    }

    static Dictionary<uint, T> ByIndex<T>(IEnumerable<T> rows, Func<T, uint> index, string pool)
    {
        var result = new Dictionary<uint, T>();
        foreach (var row in rows)
            if (!result.TryAdd(index(row), row)) throw new InvalidDataException($"Duplicate {pool} index {index(row)}.");
        return result;
    }

    static void ProjectSlots<T>(List<Slot> slots, Dictionary<uint, T> original, Dictionary<uint, T> desired,
        string pool, Func<T, string> source, int end, Action<int?, T?, T, int> write, Action<int, T> remove) where T : class
    {
        // A missing road/service slot in legacy XML can be a pipe, rail, ship or air station in
        // the INI. Keep its absolute index: shifting it would change references outside this graph.
        int start = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            if (!slots[i].Reserved && original.ContainsKey((uint)i)) continue;
            if (original.ContainsKey((uint)i) || desired.ContainsKey((uint)i))
                throw new InvalidDataException($"Cannot change {pool} {i}. Its INI slot is reserved by another connection or station.");
            Segment(i, slots[i].Head, fixedCount: true);
            start = i + 1;
        }
        Segment(slots.Count, end, fixedCount: false);
        if (original.Keys.Any(index => index >= (uint)slots.Count))
            throw new InvalidDataException($"Cannot locate an original {pool} in the current INI.");

        void Segment(int stop, int appendBefore, bool fixedCount)
        {
            var target = desired.Where(kv => kv.Key >= start && (!fixedCount || kv.Key < stop)).OrderBy(kv => kv.Key).ToArray();
            if (fixedCount && target.Length != stop - start)
                throw new InvalidDataException($"Changing the number of records here would renumber the reserved {pool} slot {stop}.");
            for (int i = 0; i < target.Length; i++)
                if (target[i].Key != (uint)(start + i)) throw SlotGap(pool, target[i].Key);

            // In an equal-sized pool the XML indices identify the physical slots. Its source
            // line numbers may predate unrelated edits higher up in the building definition.
            if (target.Length == stop - start)
            {
                for (int i = start; i < stop; i++)
                    write(slots[i].Head, original[(uint)i], target[i - start].Value, slots[i].Head);
                return;
            }
            int oldAt = start, newAt = 0;
            // Deleting an earlier bay physically removes that bay's token. Surviving records
            // retain their spelling, comments and unprojected attributes at their own locations.
            for (int n = 0; n < target.Length; n++)
            {
                string provenance = source(target[n].Value);
                int match = oldAt;
                while (match < stop && !SameSourceLocation(source(original[(uint)match]), provenance)) match++;
                if (match == stop) continue;
                Gap(match, n, slots[match].Head);
                write(slots[match].Head, original[(uint)match], target[n].Value, slots[match].Head);
                oldAt = match + 1;
                newAt = n + 1;
            }
            Gap(stop, target.Length, appendBefore);

            void Gap(int oldEnd, int newEnd, int beforeWord)
            {
                while (oldAt < oldEnd && newAt < newEnd)
                {
                    write(slots[oldAt].Head, original[(uint)oldAt], target[newAt].Value, beforeWord);
                    oldAt++;
                    newAt++;
                }
                while (oldAt < oldEnd)
                {
                    remove(slots[oldAt].Head, original[(uint)oldAt]);
                    oldAt++;
                }
                while (newAt < newEnd) write(null, null, target[newAt++].Value, beforeWord);
            }
        }
    }

    static bool SameSourceLocation(string original, string requested)
    {
        int p = original.LastIndexOf(" line ", StringComparison.Ordinal);
        int q = requested.LastIndexOf(" line ", StringComparison.Ordinal);
        return p >= 0 && q >= 0 && original.AsSpan(p).SequenceEqual(requested.AsSpan(q));
    }

    static InvalidDataException SlotGap(string pool, uint index) =>
        new($"The INI assigns consecutive {pool} slots. It cannot give this record index {index} after an empty slot.");

    internal static string? KnownDoorVariant(LegacyGraphDoor door)
    {
        string name = "$" + (door.Source ?? "").Split(' ', 2)[0].TrimStart('$');
        return Doors.TryGetValue(name, out var flags) && flags == (door.Use, door.AllowPass) ? name : null;
    }

    static string DoorHead(string? existing, LegacyGraphDoor door)
    {
        string provenance = (door.Source ?? "").Split(' ', 2)[0].TrimStart('$');
        string requested = "$" + provenance;
        var shape = (door.Use, door.AllowPass);
        if (existing == Tram)
        {
            if (shape != Doors[Tram] || (Doors.ContainsKey(requested) && requested != Tram))
                throw new InvalidDataException($"Door {door.Index} is the road part of a compound tram connection. Only its positions can be edited.");
            return Tram;
        }
        if (requested == Tram)
            throw new InvalidDataException("Creating a compound tram connection requires two additional rail connections. Legacy road XML has no coordinates for them.");
        if (KnownDoorVariant(door) is { } which) return which;
        if (existing != null && Doors.TryGetValue(existing, out var variant) && variant == shape) return existing;
        return shape switch
        {
            ("both", false) => Road, ("both", true) => Road + "_ALLOWPASS",
            ("in", false) => Road + "_INPUT", ("out", false) => Road + "_OUTPUT",
            _ => throw new InvalidDataException($"Door {door.Index}: the INI supports allow-pass only on a two-way road.")
        };
    }

    static string BayHead(string kind) => kind switch
    {
        "service" => Station, "garage" => Parking, "personal" => Parking + "_PERSONAL",
        _ => throw new InvalidDataException($"Unknown legacy bay kind '{kind}'.")
    };

    static string PointHead(LegacyGraphPoint point, bool includeBay)
    {
        if (!PointHeads.TryGetValue(point.Kind, out var token)) throw new InvalidDataException($"Unknown legacy point kind '{point.Kind}'.");
        if (point.Bay == -1) return token;
        if (point.Bay is < 0 or >= 100) throw new InvalidDataException("A legacy point must address all bays or a bay index from 0 to 99.");
        return token + "_PID" + (includeBay ? " " + point.Bay.ToString(CultureInfo.InvariantCulture) : "");
    }

    static string Number(double n) => double.IsFinite(n) ? n.ToString("R", CultureInfo.InvariantCulture)
        : throw new InvalidDataException("A legacy coordinate must be finite.");
    static string Coordinates(GraphPoint p) => $"{Number(p.X)} {Number(p.Y)} {Number(p.Z)}";

    readonly record struct Word(int Line, int NativeLine, int Start, string Text);
    readonly record struct Slot(int Head, bool Reserved);

    sealed class Source
    {
        public readonly List<Word> Words = [];
        public readonly List<Slot> DoorSlots = [], Stations = [], ParkingSlots = [];
        public readonly List<int> Rules = [], Points = [];
        public readonly HashSet<int> OwnsAdvancedPoints = [];

        public Source(BuildingDocument document) : this(document.Text) { }

        public Source(BuildingText text)
        {
            // Same word-stream rules as buildingGraph, including directives sharing a physical
            // line and full-line '#' comments. Only positions in the original text are recorded.
            bool first = true, comment = false;
            int nativeLine = 1;
            for (int line = 0; line < text.Lines.Count; line++)
            {
                string lineText = text.Lines[line].Text;
                for (int i = 0; !comment && i < lineText.Length;)
                {
                    if (lineText[i] is ' ' or '\t' or '\v' or '\f') { i++; continue; }
                    if (first && lineText[i] == '#') { comment = true; break; }
                    int start = i++;
                    while (i < lineText.Length && lineText[i] is not (' ' or '\t' or '\v' or '\f')) i++;
                    first = false;
                    var word = new Word(line, nativeLine, start, lineText[start..i]);
                    int head = Words.Count;
                    Words.Add(word);
                    if (!word.Text.StartsWith('$')) continue;
                    if (word.Text == Tram) { DoorSlots.Add(new(head, true)); DoorSlots.Add(new(head, true)); }
                    if (Doors.ContainsKey(word.Text)) DoorSlots.Add(new(head, false));
                    else if (OtherConnections.Contains(word.Text)) DoorSlots.Add(new(head, true));
                    else if (word.Text == Station) Stations.Add(new(head, false));
                    else if (word.Text is "$SHIP_STATION" or "$AIRPLANE_STATION_30M" or "$AIRPLANE_STATION_40M"
                        or "$AIRPLANE_STATION_50M" or "$AIRPLANE_STATION_75M" or "$HELIPORT_STATION") Stations.Add(new(head, true));
                    else if (word.Text is Parking or "$VEHICLE_PARKING_PERSONAL") ParkingSlots.Add(new(head, false));
                    else if (word.Text is NotBlock or NotFlip) Rules.Add(head);
                    else if (word.Text == "$CONNECTION_ADVANCED_POINT" && DoorSlots.Count != 0)
                        OwnsAdvancedPoints.Add(DoorSlots[^1].Head);
                    else if (PointHeads.ContainsValue(word.Text.EndsWith("_PID", StringComparison.Ordinal) ? word.Text[..^4] : word.Text))
                        Points.Add(head);
                }
                // Native std::getline ends on LF. A lone CR is whitespace within that same line.
                if (text.Lines[line].Ending.EndsWith('\n')) { nativeLine++; first = true; comment = false; }
            }
        }

        public void RequireSource(int head, string source)
        {
            var word = Words[head];
            if (source != $"{word.Text[1..]} line {word.NativeLine}")
                throw new InvalidDataException("A legacy record no longer matches the current INI. Refresh the graph before editing.");
        }

        public int[] LocatePoints(IReadOnlyList<LegacyGraphPoint> original)
        {
            var result = new int[original.Count];
            int next = 0;
            for (int i = 0; i < original.Count; i++)
            {
                while (next < Points.Count)
                {
                    var word = Words[Points[next]];
                    if (original[i].Source == $"{word.Text[1..]} line {word.NativeLine}" && ValidPoint(Points[next], original[i])) break;
                    next++;
                }
                if (next == Points.Count)
                    throw new InvalidDataException("A legacy point cannot be located in the current INI. Refresh the graph before editing.");
                result[i] = Points[next++];
            }
            return result;
        }

        bool ValidPoint(int head, LegacyGraphPoint point)
        {
            // A malformed point and a valid one can have the same head on the very same line.
            // Match the native row before touching its three words.
            int first = head + 1;
            bool pid = Words[head].Text.EndsWith("_PID", StringComparison.Ordinal);
            if (pid) first++;
            if (first + 2 >= Words.Count) return false;
            if (pid && (!ReadNumber(head + 1, out double index) || index != point.Bay)) return false;
            return ReadNumber(first, out double x) && ReadNumber(first + 1, out double y) && ReadNumber(first + 2, out double z)
                && new GraphPoint(x, y, z) == point.Position;

            bool ReadNumber(int i, out double value) =>
                double.TryParse(Words[i].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }
    }

    sealed class Edits(BuildingDocument document, List<Word> words)
    {
        readonly Dictionary<int, string> replacements = [];
        readonly Dictionary<int, List<string>> insertions = [];
        public int End => words.Count;

        public void Set(int index, string text)
        {
            if (index >= words.Count) throw new InvalidDataException("A legacy INI record is missing operands.");
            if (words[index].Text != text) replacements[index] = text;
        }

        public void Remove(int head, int arguments)
        {
            for (int i = head; i <= head + arguments; i++) Set(i, "");
        }

        public void Vec(int index, GraphPoint previous, GraphPoint value)
        {
            Update(index, previous.X, value.X);
            Update(index + 1, previous.Y, value.Y);
            Update(index + 2, previous.Z, value.Z);

            void Update(int at, double old, double requested)
            {
                // Native legacy XML exports six decimal places. Loading that sidecar must not
                // round off an untouched higher-precision coordinate in the actual game file.
                if (old != requested && Math.Round(old, 6) != requested) Set(at, Number(requested));
            }
        }

        public void Insert(int beforeWord, string[] lines)
        {
            // Some token-stream definitions put their final 'end' after a directive's operands
            // on the same line. A new directive must go before that word as well.
            if (beforeWord == End && words.Count != 0 && document.FileEndLine < 0 &&
                words[^1].Text.Equals("end", StringComparison.OrdinalIgnoreCase)) beforeWord = words.Count - 1;
            if (!insertions.TryGetValue(beforeWord, out var list)) insertions[beforeWord] = list = [];
            list.AddRange(lines);
        }

        public BuildingDocument Build()
        {
            if (replacements.Count == 0 && insertions.Count == 0) return document;
            string ending = document.Text.DominantEnding;
            var editsByLine = replacements.GroupBy(kv => words[kv.Key].Line).ToDictionary(g => g.Key, g => g.ToArray());
            var insertByLine = insertions.Where(kv => kv.Key != End).GroupBy(kv => words[kv.Key].Line)
                .ToDictionary(g => g.Key, g => g.ToArray());
            int endLine = GraphModel.AppendIndex(document);
            var result = new List<IniLine>();
            for (int i = 0; i <= document.Text.Lines.Count; i++)
            {
                if (i == endLine && insertions.TryGetValue(End, out var appended))
                    result.AddRange(appended.Select(t => new IniLine(t, ending)));
                if (i == document.Text.Lines.Count) break;
                var line = document.Text.Lines[i];
                if (!editsByLine.ContainsKey(i) && !insertByLine.ContainsKey(i)) { result.Add(line); continue; }

                var changes = new List<(int Start, int Length, string Text)>();
                if (editsByLine.TryGetValue(i, out var edits))
                    foreach (var (index, text) in edits) changes.Add((words[index].Start, words[index].Text.Length, text));
                if (insertByLine.TryGetValue(i, out var inserts))
                {
                    foreach (var (index, rows) in inserts)
                    {
                        int start = words[index].Start;
                        if (string.IsNullOrWhiteSpace(line.Text[..start])) start = 0;
                        string prefix = start == 0 ? "" : ending;
                        changes.Add((start, 0, prefix + string.Join(ending, rows) + ending));
                    }
                }
                // At the same position replace the old word first, then insert before it.
                var textLine = new StringBuilder(line.Text);
                foreach (var change in changes.OrderByDescending(c => c.Start).ThenByDescending(c => c.Length))
                    textLine.Remove(change.Start, change.Length).Insert(change.Start, change.Text);
                string changed = textLine.ToString();
                if (!string.IsNullOrWhiteSpace(changed))
                {
                    var parts = changed.Split(ending);
                    for (int j = 0; j < parts.Length; j++) result.Add(new(parts[j], j == parts.Length - 1 ? line.Ending : ending));
                }
            }
            return document.WithLines(result);
        }
    }
}
