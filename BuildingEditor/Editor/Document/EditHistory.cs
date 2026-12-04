using WorldOverhaul.BuildingEditor.Formats;

namespace WorldOverhaul.BuildingEditor.Document;

/// <summary>One step of the history: the document to show, and the model that goes with it (null
/// for an entry that never carried one — every ini-only edit).</summary>
public sealed record HistoryStep(BuildingDocument Document, SceneModel? Model);

/// <summary>
/// An undo stack over <see cref="BuildingDocument"/> snapshots. <see cref="Push"/> records the
/// previous state; consecutive pushes with the same non-null coalesce key collapse into one undo
/// step (a drag is one step; use a fresh key per drag), so the entry keeps the state before the
/// first of them. An Undo or Redo ends the run, so a later push with the same key starts a new
/// step. Undo/Redo throw when there is nothing to move; <see cref="IsDirty"/> is true while the
/// current document differs from the snapshot last marked clean by <see cref="MarkSaved"/>.
/// <para>
/// An entry may carry the model that goes with its document (UI-R20): <c>modelBefore</c> is the
/// model as it was before the edit — what <see cref="UndoStep"/> returns — and <c>modelAfter</c> the
/// model after it, which <see cref="RedoStep"/> returns. A coalesced run keeps the first push's
/// <c>modelBefore</c> and takes the latest <c>modelAfter</c>. A push whose document is the current
/// instance (a transform that only moved the model) is a normal entry: the document stays
/// reference-equal, so <see cref="IsDirty"/> does not change and the model's own dirty flag is the
/// window's business.
/// </para>
/// </summary>
public sealed class EditHistory
{
    sealed record Entry(BuildingDocument Doc, string Label, string? Key, SceneModel? Before, SceneModel? After);

    readonly int _capacity;
    readonly List<Entry> _undo = new();
    readonly List<Entry> _redo = new();
    BuildingDocument _current;
    BuildingDocument _saved;
    string? _lastKey;

    public EditHistory(BuildingDocument initial, int capacity = 200)
    {
        ArgumentNullException.ThrowIfNull(initial);
        _capacity = Math.Max(1, capacity);
        _current = initial;
        _saved = initial;
    }

    public BuildingDocument Current => _current;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool IsDirty => !ReferenceEquals(_current, _saved);

    /// <summary>The undo labels, most recent first (index 0 is what Undo would step back over).</summary>
    public IReadOnlyList<string> Labels => _undo.AsEnumerable().Reverse().Select(e => e.Label).ToArray();

    public void Push(BuildingDocument next, string label, string? coalesceKey = null,
                     SceneModel? modelBefore = null, SceneModel? modelAfter = null)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (coalesceKey != null && _undo.Count > 0 && _lastKey == coalesceKey)
            // One step for the whole run: it keeps the document and the model from before the first
            // push of the run, and takes this push's model as the one to come back to on Redo.
            _undo[^1] = _undo[^1] with { Label = label, Key = coalesceKey, After = modelAfter };
        else
        {
            _undo.Add(new Entry(_current, label, coalesceKey, modelBefore, modelAfter));
            if (_undo.Count > _capacity) _undo.RemoveAt(0);
        }
        _lastKey = coalesceKey;
        _current = next;
        _redo.Clear();
    }

    /// <summary>Steps back and returns the document that comes back with the model that goes with
    /// it — the entry's <c>modelBefore</c>, or null for an ini-only entry.</summary>
    public HistoryStep UndoStep()
    {
        if (_undo.Count == 0) throw new InvalidOperationException("Nothing to undo.");
        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        // The entry moves over unchanged but for the document it would step forward to.
        _redo.Add(entry with { Doc = _current });
        _current = entry.Doc;
        _lastKey = null;
        return new HistoryStep(_current, entry.Before);
    }

    /// <summary>Steps forward and returns the document with the entry's <c>modelAfter</c>, or null
    /// for an ini-only entry.</summary>
    public HistoryStep RedoStep()
    {
        if (_redo.Count == 0) throw new InvalidOperationException("Nothing to redo.");
        var entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(entry with { Doc = _current });
        _current = entry.Doc;
        _lastKey = null;
        return new HistoryStep(_current, entry.After);
    }

    public BuildingDocument Undo() => UndoStep().Document;

    public BuildingDocument Redo() => RedoStep().Document;

    public void MarkSaved() => _saved = _current;
}
