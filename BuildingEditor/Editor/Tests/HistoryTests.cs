using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Tests;

internal static class HistoryTests
{
    static BuildingDocument Doc(string text) => BuildingDocument.Parse(BuildingText.FromString(text), BuildingSchema.Load());

    /// <summary>A distinct empty model: the history only ever compares these by reference.</summary>
    static SceneModel Model() =>
        new(NmfReader.FromObjSignature, Array.Empty<string>(), Array.Empty<SceneMesh>(), Bounds3.Empty);

    public static void History()
    {
        var d0 = Doc("$NAME_STR \"A\"\nend");
        var h = new EditHistory(d0);
        Check.Require(!h.CanUndo && !h.CanRedo, "a fresh history has nothing to undo or redo");
        Check.Require(!h.IsDirty, "a fresh history is clean");

        var d1 = d0.Replace(d0.Find("$NAME_STR")[0], new DirectiveEdit("$NAME_STR", new[] { "\"B\"" }));
        h.Push(d1, "name B");
        Check.Require(h.CanUndo && !h.CanRedo, "one push enables undo");
        Check.Require(h.IsDirty, "a push dirties the history");
        Check.Equal(1, h.Labels.Count, "one undo label");
        Check.Equal("name B", h.Labels[0], "the undo label");

        var d2 = d1.Replace(d1.Find("$NAME_STR")[0], new DirectiveEdit("$NAME_STR", new[] { "\"C\"" }));
        h.Push(d2, "name C");
        Check.Equal(2, h.Labels.Count, "two undo labels");
        Check.Equal("name C", h.Labels[0], "the most recent label is first");

        Check.Require(ReferenceEquals(h.Undo(), d1), "undo steps back to the previous document");
        Check.Require(ReferenceEquals(h.Undo(), d0), "undo steps back to the original document");
        Check.Require(!h.CanUndo && h.CanRedo, "the stack is exhausted and redo is available");
        Check.Require(ReferenceEquals(h.Redo(), d1), "redo steps forward");
        Check.Require(ReferenceEquals(h.Redo(), d2), "redo steps forward again");
        Check.Require(!h.CanRedo, "nothing further to redo");
        try { h.Redo(); Check.Require(false, "redo must throw when exhausted"); } catch (InvalidOperationException) { }
        Check.Require(ReferenceEquals(h.Undo(), d1), "undo is available again after redo");
        Check.Require(ReferenceEquals(h.Undo(), d0), "undo back to the original again");
        try { h.Undo(); Check.Require(false, "undo must throw when exhausted"); } catch (InvalidOperationException) { }

        var drag = new EditHistory(d0);
        drag.Push(d1, "drag", "move");
        drag.Push(d2, "drag", "move");
        Check.Equal(1, drag.Labels.Count, "a drag with one coalesce key is one undo step");
        Check.Require(ReferenceEquals(drag.Undo(), d0), "undoing a coalesced drag returns to the pre-drag state");
        drag.MarkSaved();
        Check.Require(!drag.IsDirty, "MarkSaved marks the current snapshot clean");
        drag.Push(d1, "edit");
        Check.Require(drag.IsDirty, "an edit after MarkSaved is dirty");

        var again = new EditHistory(d0);
        again.Push(d1, "drag", "move");
        again.Undo();
        again.Redo();
        again.Push(d2, "drag", "move");
        Check.Equal(2, again.Labels.Count, "a drag after an undo/redo is its own step even with the same key");
        Check.Require(ReferenceEquals(again.Undo(), d1), "undoing the second drag returns to the first drag's result");

        var bounded = new EditHistory(d0, capacity: 2);
        var current = d0;
        for (int i = 1; i <= 5; i++)
        {
            var next = current.Replace(current.Find("$NAME_STR")[0], new DirectiveEdit("$NAME_STR", new[] { $"\"{i}\"" }));
            bounded.Push(next, $"edit {i}");
            current = next;
        }
        Check.Equal(2, bounded.Labels.Count, "the undo stack is bounded by capacity");
        Check.Equal("edit 5", bounded.Labels[0], "the newest label survives");
        bounded.Undo();
        bounded.Undo();
        Check.Require(!bounded.CanUndo, "the bounded stack is exhausted after capacity undos");

        // UI-R20: an entry may carry the model that goes with its document — the one to show after
        // an Undo of that edit, and the one to show after a Redo of it.
        var m0 = Model(); var m1 = Model(); var m2 = Model();
        var withModel = new EditHistory(d0);
        withModel.Push(d1, "move model", null, m0, m1);
        var stepBack = withModel.UndoStep();
        Check.Require(ReferenceEquals(stepBack.Document, d0), "UndoStep steps back to the previous document");
        Check.Require(ReferenceEquals(stepBack.Model, m0), "UndoStep returns the model from before the edit");
        var stepForward = withModel.RedoStep();
        Check.Require(ReferenceEquals(stepForward.Document, d1), "RedoStep steps forward to the edited document");
        Check.Require(ReferenceEquals(stepForward.Model, m1), "RedoStep returns the model from after the edit");
        Check.Require(ReferenceEquals(withModel.UndoStep().Model, m0), "the models survive a redo and a second undo");

        var coalesced = new EditHistory(d0);
        coalesced.Push(d1, "drag", "gizmo", m0, m1);
        coalesced.Push(d2, "drag", "gizmo", m1, m2);
        Check.Equal(1, coalesced.Labels.Count, "a coalesced drag with models is one undo step");
        var coalescedBack = coalesced.UndoStep();
        Check.Require(ReferenceEquals(coalescedBack.Document, d0), "a coalesced drag undoes to the pre-drag document");
        Check.Require(ReferenceEquals(coalescedBack.Model, m0), "a coalesced drag keeps the first push's model before");
        Check.Require(ReferenceEquals(coalesced.RedoStep().Model, m2), "a coalesced drag takes the last push's model after");

        var plain = new EditHistory(d0);
        plain.Push(d1, "edit");
        Check.Require(plain.UndoStep().Model == null, "an ini-only entry carries no model to undo to");
        Check.Require(plain.RedoStep().Model == null, "an ini-only entry carries no model to redo to");

        // A transform that only moved the model pushes the document it already has: a normal undo
        // step, with the document reference-equal, so the ini stays clean.
        var nodeOnly = new EditHistory(d0);
        nodeOnly.Push(d0, "move node", null, m0, m1);
        Check.Require(!nodeOnly.IsDirty, "a model-only edit leaves the document clean");
        Check.Equal(1, nodeOnly.Labels.Count, "a model-only edit is still one undo step");
        var nodeBack = nodeOnly.UndoStep();
        Check.Require(ReferenceEquals(nodeBack.Document, d0) && ReferenceEquals(nodeBack.Model, m0),
            "undoing a model-only edit brings back the model from before it");
        Check.Require(ReferenceEquals(nodeOnly.RedoStep().Model, m1), "and redoing it brings back the model after it");
    }
}
