using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>The result of a save attempt: whether it wrote, and the message to show the user. A
/// clean session is a refused save: <see cref="Saved"/> is false with a "nothing to save" message,
/// not a successful no-op write.</summary>
public sealed record SaveResult(bool Saved, string Message);

/// <summary>
/// The editable state of one open building: the loaded building, its schema and mode, the undo
/// history over the parsed document, the current problem list and the selected directive. Every
/// mutation (an <see cref="Apply"/>, an undo/redo, a mode change or a save) recomputes the problems
/// and raises <see cref="Changed"/> on the UI thread, which is where all of these are called from.
/// </summary>
public sealed partial class EditorSession
{
    readonly BuildingSchema _schema;
    readonly string _gameRoot;
    EditorMode _mode = EditorMode.WorldOverhaul;
    IReadOnlyList<Problem> _problems = Array.Empty<Problem>();
    Directive? _selected;
    BuildingDocument? _preview;

    public EditorSession(LoadedBuilding building, BuildingSchema schema, string gameRoot)
    {
        ArgumentNullException.ThrowIfNull(building);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(gameRoot);
        Building = building;
        _schema = schema;
        _gameRoot = gameRoot;
        NodeNames = building.Model.Meshes.Select(m => m.Name).ToArray();
        IsWritable = building.Writable;
        History = new EditHistory(BuildingDocument.Parse(BuildingText.Decode(building.IniBytes), schema));
        LoadLegacySidecar();
        RecomputeProblems();
    }

    /// <summary>The building this session edits; replaced by <see cref="Save"/> with the fresh bytes.</summary>
    public LoadedBuilding Building { get; private set; }

    public BuildingSchema Schema => _schema;

    public EditorMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            RecomputeProblems();
            Notify();
        }
    }

    /// <summary>The game installation root, for resolving the game's shared media.</summary>
    public string GameRoot => _gameRoot;

    public EditHistory History { get; }

    /// <summary>The current document — a running preview while one is set, else the top of the undo
    /// history.</summary>
    public BuildingDocument Document => _preview ?? History.Current;

    /// <summary>True while <see cref="Preview"/> is showing a transient document (a gizmo drag).</summary>
    public bool IsPreviewing => _preview != null;

    /// <summary>The problems of the current document and mode, recomputed after every change.</summary>
    public IReadOnlyList<Problem> Problems => _problems;

    /// <summary>Extra analyses later phases register (connection spacing, rail crossings, …). Their
    /// Errors block Save exactly like the built-in ones.</summary>
    public IList<Func<BuildingDocument, IReadOnlyList<Problem>>> Analyses { get; } =
        new List<Func<BuildingDocument, IReadOnlyList<Problem>>>();

    /// <summary>The model's mesh names, for <c>node</c> fields and <see cref="DirectiveValues.Default"/>.</summary>
    public IReadOnlyList<string> NodeNames { get; private set; }

    public bool IsDirty => History.IsDirty || Building.Location.IsNew &&
        (Building.Model.Meshes.Count > 0 || Building.IniText != BuildingStore.BlankDefinition);

    public bool IsWritable { get; }

    public Directive? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            _selected = value;
            Notify();
        }
    }

    /// <summary>Raised after any document, selection, mode or problems change (UI thread).</summary>
    public event Action? Changed;

    /// <summary>
    /// Shows <paramref name="document"/> instead of the history's current one — the ini a running
    /// gizmo drag would write. There is no history entry and <see cref="IsDirty"/> does not change;
    /// the problems are recomputed and <see cref="Changed"/> is raised, so the viewport and the
    /// panels follow the drag. The selection keeps pointing at the history's document, which is what
    /// <see cref="EndPreview"/> comes back to.
    /// </summary>
    public void Preview(BuildingDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _preview = document;
        RecomputeProblems();
        Notify();
    }

    /// <summary>Drops a running preview, so <see cref="Document"/> is the history's current document
    /// again. Does nothing when no preview is running.</summary>
    public void EndPreview()
    {
        if (_preview == null) return;
        _preview = null;
        RecomputeProblems();
        Notify();
    }

    /// <summary>Records a document edit, re-resolving the selection against the new document. The
    /// models are the ones to show after an Undo and after a Redo of this edit (UI-R20); an ini-only
    /// edit passes neither.</summary>
    public void Apply(BuildingDocument next, string label, string? coalesceKey = null,
                      SceneModel? modelBefore = null, SceneModel? modelAfter = null)
    {
        _preview = null;   // an edit replaces a running preview; the recompute below covers it
        AdvanceLegacyState(History.Current, next);
        History.Push(next, label, coalesceKey, modelBefore, modelAfter);
        ReResolveSelection(next);
        RecomputeProblems();
        Notify();
    }

    /// <summary>Steps back; returns the model to show with the document that came back, or null when
    /// the entry carried none.</summary>
    public SceneModel? Undo()
    {
        _preview = null;
        var step = History.UndoStep();
        ReResolveSelection(step.Document);
        RecomputeProblems();
        Notify();
        return step.Model;
    }

    /// <summary>Steps forward; returns the model to show with the document that came back, or null
    /// when the entry carried none.</summary>
    public SceneModel? Redo()
    {
        _preview = null;
        var step = History.RedoStep();
        ReResolveSelection(step.Document);
        RecomputeProblems();
        Notify();
        return step.Model;
    }

    /// <summary>Saves the current document to disk. Refused when there is nothing to save (a clean
    /// session), the folder is read-only or an Error is present; a conflict on disk becomes a failed
    /// result with the IOException's message.</summary>
    public SaveResult Save(string gameRoot)
    {
        EndPreview();   // a preview is never saved: the file is always the history's current document
        if (!IsDirty) return new SaveResult(false, "Nothing to save.");
        if (!IsWritable) return new SaveResult(false, $"This building is not writable: {Building.Folder}");
        if (_problems.Any(p => p.Level == ProblemLevel.Error)) return new SaveResult(false, "Correct the errors before saving.");
        try
        {
            var sidecar = PrepareLegacySave();
            Building = BuildingStore.Save(Building, Document.Text, gameRoot, sidecar);
            LegacySaved(sidecar);
            History.MarkSaved();
            Notify();
            return new SaveResult(true, $"Saved {Building.Location.DisplayName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new SaveResult(false, ex.Message);
        }
    }

    // The working folder is disposable. Only the owner of the publication transaction
    // can mark history saved, after all files have reached the destination together.
    internal void StageProject()
    {
        if (!Building.Location.IsWorkingCopy) throw new InvalidOperationException("No private workspace.");
        var sidecar = PrepareLegacySave();
        Building = BuildingStore.Save(Building, History.Current.Text, _gameRoot, sidecar);
        LegacySaved(sidecar);
    }

    /// <summary>Swaps the building for one whose model was transformed in memory (Mesh mode save),
    /// and raises <see cref="Changed"/>.</summary>
    internal void ReplaceBuilding(LoadedBuilding building)
    {
        Building = building;
        NodeNames = building.Model.Meshes.Select(m => m.Name).ToArray();
        Notify();
    }

    /// <summary>Re-parses the plain text of the Text tab, keeping the original encoding, BOM and
    /// per-index line endings; new lines take the dominant ending.</summary>
    public void ReplaceText(string plainText)
    {
        _preview = null;   // the Text tab edits the history's current document, never a preview
        var current = Document.Text;
        var parsed = BuildingText.FromString(plainText);
        string dominant = current.DominantEnding;
        var lines = new IniLine[parsed.Lines.Count];
        for (int i = 0; i < lines.Length; i++)
            lines[i] = new IniLine(parsed.Lines[i].Text, i < current.Lines.Count ? current.Lines[i].Ending : dominant);
        // Only a file's last line may lack an ending; a line that gained a successor needs one.
        for (int i = 0; i < lines.Length - 1; i++)
            if (lines[i].Ending.Length == 0) lines[i] = lines[i] with { Ending = dominant };
        var text = current.WithLines(lines);
        Apply(BuildingDocument.Parse(text, _schema), "Edit text", "text");
    }

    /// <summary>Re-runs the built-in and registered analyses over the current document, so a
    /// palette can register a new analysis after construction without an extra edit.</summary>
    public void RecomputeProblems()
    {
        var list = new List<Problem>(WorldOverhaul.BuildingEditor.Document.Problems.Analyse(Document, _mode));
        foreach (var analysis in Analyses) list.AddRange(analysis(Document));
        _problems = list;
    }

    void ReResolveSelection(BuildingDocument document)
    {
        if (_selected is not { } selected) return;
        var same = document.Directives.Where(d => d.UpperName == selected.UpperName).ToArray();
        if (same.Length > 0)
            _selected = same.OrderBy(d => Math.Abs(d.Index - selected.Index)).First();
        else if (document.Directives.Count > 0)
            _selected = document.Directives[Math.Min(selected.Index, document.Directives.Count - 1)];
        else
            _selected = null;
    }

    void Notify() => Changed?.Invoke();
}
