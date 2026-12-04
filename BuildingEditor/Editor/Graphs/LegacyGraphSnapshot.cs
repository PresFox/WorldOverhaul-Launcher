namespace WorldOverhaul.BuildingEditor.Graphs;

public sealed record LegacyGraphDoor(uint Index, string Use, GraphPoint Center, GraphPoint Inner, bool AllowPass, string Source);
public sealed record LegacyGraphBay(string Kind, uint Index, GraphPoint Stop, GraphPoint Turn, string Source);
public sealed record LegacyGraphPoint(string Kind, int Bay, GraphPoint Position, string Source);

/// <summary>Road vehicle records in definition order. Point Bay = -1 applies to every bay.</summary>
public sealed record LegacyGraphSnapshot(string Building, bool StationNotBlock, bool NotFlip,
    IReadOnlyList<LegacyGraphDoor> Doors, IReadOnlyList<LegacyGraphBay> Bays, IReadOnlyList<LegacyGraphPoint> Points)
{
    internal string? IniReaderNotes { get; init; }

    internal bool SameContent(LegacyGraphSnapshot other) => Building == other.Building &&
        StationNotBlock == other.StationNotBlock && NotFlip == other.NotFlip &&
        Doors.SequenceEqual(other.Doors) && Bays.SequenceEqual(other.Bays) && Points.SequenceEqual(other.Points);

    // Both files represent the same original routing but can have different coordinate
    // precision and provenance. Transfer the edits onto the other file's representation.
    internal LegacyGraphSnapshot WithEditsFrom(LegacyGraphSnapshot before, LegacyGraphSnapshot after, bool fieldEdit = false)
    {
        return this with
        {
            StationNotBlock = after.StationNotBlock, NotFlip = after.NotFlip,
            Doors = Transfer(Doors, before.Doors, after.Doors, fieldEdit, indexed: true, d => d.Source,
                d => (d.Center, d.Inner), (a, b) => a.Index == b.Index,
                (basis, old, edit) => edit with { Center = Move(basis.Center, old.Center, edit.Center),
                    Inner = Move(basis.Inner, old.Inner, edit.Inner), Source = Source(basis.Source, old.Source, edit.Source) }),
            Bays = Transfer(Bays, before.Bays, after.Bays, fieldEdit, indexed: true, b => b.Source,
                b => (b.Stop, b.Turn), (a, b) => a.Index == b.Index && (a.Kind == "service") == (b.Kind == "service"),
                (basis, old, edit) => edit with { Stop = Move(basis.Stop, old.Stop, edit.Stop),
                    Turn = Move(basis.Turn, old.Turn, edit.Turn), Source = Source(basis.Source, old.Source, edit.Source) }),
            Points = Transfer(Points, before.Points, after.Points, fieldEdit, indexed: false, p => p.Source,
                p => (p.Kind, p.Bay, p.Position), (a, b) => a.Kind == b.Kind && a.Bay == b.Bay,
                (basis, old, edit) => edit with { Position = Move(basis.Position, old.Position, edit.Position),
                    Source = Source(basis.Source, old.Source, edit.Source) })
        };

        static GraphPoint Move(GraphPoint basis, GraphPoint old, GraphPoint edit) => new(
            old.X == edit.X ? basis.X : edit.X, old.Y == edit.Y ? basis.Y : edit.Y, old.Z == edit.Z ? basis.Z : edit.Z);

        // Moving an INI record to a different line does not edit the XML author's source label.
        static string Source(string basis, string old, string edit) =>
            old == edit || (old.Contains(" line ", StringComparison.Ordinal) &&
                edit.Contains(" line ", StringComparison.Ordinal) && old.Split(' ', 2)[0] == edit.Split(' ', 2)[0]) ? basis : edit;
    }

    static IReadOnlyList<T> Transfer<T, TLocation>(IReadOnlyList<T> basis, IReadOnlyList<T> before, IReadOnlyList<T> after,
        bool fieldEdit, bool indexed, Func<T, string> source, Func<T, TLocation> location, Func<T, T, bool> sameSlot,
        Func<T, T, T, T> transfer) where T : class where TLocation : notnull
    {
        if (basis.Count != before.Count)
            throw new InvalidDataException("The legacy records changed while they were being edited. Reload the building before applying the change.");
        if (ReferenceEquals(before, after)) return basis;
        int[] matches = Enumerable.Repeat(-1, after.Count).ToArray();
        var used = new bool[before.Count];
        // A newly placed point can share a position with an existing one. Reserve all
        // surviving editable rows before attempting to match any row by its position.
        if (fieldEdit)
        {
            MatchUnique<T>(row => row, ReferenceEqualityComparer.Instance);
            MatchUnique(source, accept: value => value.Length > 0);
        }
        if (indexed && before.Count == after.Count) AtSameIndex(sameSlot);
        AtSameIndex((a, b) => sameSlot(a, b) && EqualityComparer<TLocation>.Default.Equals(location(a), location(b)));
        MatchUnique(location);
        // INI sources contain absolute line numbers, which can move after a raw text edit.
        if (!fieldEdit) MatchUnique(source, accept: value => value.Length > 0);
        if (before.Count == after.Count) AtSameIndex(sameSlot);

        var result = after.ToArray();
        for (int i = 0; i < result.Length; i++)
        {
            int j = matches[i];
            if (j >= 0) result[i] = transfer(basis[j], before[j], after[i]);
        }
        return result;

        void AtSameIndex(Func<T, T, bool> compatible)
        {
            for (int i = 0; i < Math.Min(before.Count, after.Count); i++)
                if (!used[i] && matches[i] < 0 && compatible(before[i], after[i]))
                {
                    used[i] = true;
                    matches[i] = i;
                }
        }

        void MatchUnique<TKey>(Func<T, TKey> key, IEqualityComparer<TKey>? comparer = null, Func<TKey, bool>? accept = null)
            where TKey : notnull
        {
            var old = new Dictionary<TKey, int>(comparer);
            for (int i = 0; i < before.Count; i++)
                if (!used[i] && !old.TryAdd(key(before[i]), i)) old[key(before[i])] = -1;
            var pending = new Dictionary<TKey, int>(comparer);
            for (int i = 0; i < after.Count; i++)
                if (matches[i] < 0 && !pending.TryAdd(key(after[i]), i)) pending[key(after[i])] = -1;
            foreach (var (value, to) in pending)
                if (to >= 0 && (accept == null || accept(value)) && old.TryGetValue(value, out int from) && from >= 0)
                {
                    matches[to] = from;
                    used[from] = true;
                }
        }
    }

    // The native XML writer records coordinates to six decimals. Source line numbers can move
    // whenever unrelated INI text is edited. Some door directive variants do change game behaviour.
    public bool RoutingEquals(LegacyGraphSnapshot other)
    {
        if (StationNotBlock != other.StationNotBlock || NotFlip != other.NotFlip ||
            Doors.Count != other.Doors.Count || Bays.Count != other.Bays.Count || Points.Count != other.Points.Count)
            return false;
        return Doors.Zip(other.Doors).All(pair =>
            pair.First.Index == pair.Second.Index && pair.First.Use == pair.Second.Use &&
            pair.First.AllowPass == pair.Second.AllowPass && SamePoint(pair.First.Center, pair.Second.Center) &&
            SamePoint(pair.First.Inner, pair.Second.Inner) && SameDoorVariant(pair.First, pair.Second)) &&
            Bays.Zip(other.Bays).All(pair => pair.First.Kind == pair.Second.Kind && pair.First.Index == pair.Second.Index &&
                SamePoint(pair.First.Stop, pair.Second.Stop) && SamePoint(pair.First.Turn, pair.Second.Turn)) &&
            Points.Zip(other.Points).All(pair => pair.First.Kind == pair.Second.Kind && pair.First.Bay == pair.Second.Bay &&
                SamePoint(pair.First.Position, pair.Second.Position));
    }

    static bool SamePoint(GraphPoint a, GraphPoint b) => Math.Abs(a.X - b.X) <= .000000500001 &&
        Math.Abs(a.Y - b.Y) <= .000000500001 && Math.Abs(a.Z - b.Z) <= .000000500001;

    static bool SameDoorVariant(LegacyGraphDoor first, LegacyGraphDoor second)
    {
        string? a = LegacyGraphIni.KnownDoorVariant(first), b = LegacyGraphIni.KnownDoorVariant(second);
        return a == null || b == null || a == b;
    }
}
