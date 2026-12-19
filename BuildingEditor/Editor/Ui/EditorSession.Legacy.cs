using System.Runtime.CompilerServices;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Graphs;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorSession
{
    // History owns the lifetime of each immutable document. Keeping the sidecar creation
    // intent on that same snapshot makes Create, source selection and bay edits undoable.
    sealed class LegacyState
    {
        internal bool Synchronize, Parsed;
        internal LegacyGraphSnapshot? Graph;
        internal string? Error;
        internal LegacyOrigin? Origin, DisplayOrigin;
        internal LegacyGraphSnapshot? Display;
    }

    sealed record LegacyOrigin(BuildingDocument Document, LegacyGraphSnapshot Graph);

    readonly ConditionalWeakTable<BuildingDocument, LegacyState> legacyStates = new();
    BuildingDocument legacyBaseline = null!;
    byte[]? legacyXmlBytes;
    LegacyGraphSnapshot? legacyXml;
    LegacyOrigin? fileOrigin;
    string? legacyPath, legacyFileError;

    LegacyState LegacyStateOf(BuildingDocument doc) => legacyStates.GetValue(doc, _ => new LegacyState());
    static bool LegacyFailure(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException
        or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException;

    void LoadLegacySidecar()
    {
        legacyBaseline = History.Current;
        try
        {
            legacyPath = BuildingGraphSidecar.FindLegacy(Building.IniPath);
            if (legacyPath == null) return;
            legacyXmlBytes = File.ReadAllBytes(legacyPath);
            legacyXml = LegacyGraphCodec.Read(legacyXmlBytes);
            fileOrigin = new(legacyBaseline, legacyXml);
        }
        catch (Exception ex) when (LegacyFailure(ex)) { legacyFileError = ex.Message; }
    }

    /// <summary>Opening Routing explicitly makes the saved building's legacy graph available
    /// on disk. Existing files are read in place. This view action never commits the INI or
    /// staged routing edits and never advances the history's saved position.</summary>
    public void EnsureLegacyGraphFile()
    {
        string ini = Path.GetFullPath(Building.IniPath);
        bool changed = LegacySidecarSave.WithBuildingLock(ini, () =>
        {
            string? existing = FindExisting();
            if (existing != null) return AdoptExisting(existing);
            if (legacyPath != null && IsDirty)
                throw new IOException("The legacy routing file was removed while you were editing. Reload before opening Routing.");

            string directory = Path.GetDirectoryName(ini)!;
            string fixedPath = PathGuard.Within(directory, Path.GetFileName(BuildingGraphSidecar.CanonicalLegacyPath(ini)));
            void CheckVacant()
            {
                if (File.Exists(fixedPath) || Directory.Exists(fixedPath))
                    throw new IOException($"The legacy graph filename is occupied in this shared directory. It cannot be used for {Path.GetFileName(ini)}: {fixedPath}");
            }
            CheckVacant();
            if (Building.Location.IsNew) BuildingStore.EnsureDraftFolder(Building.Location);
            // Hold the persisted INI read-only through publication. A draft can have no
            // INI yet, or the importer may already have staged its unsaved text privately.
            using var iniGuard = !Building.Location.IsNew || File.Exists(ini) ? File.OpenRead(ini) : null;
            byte[] baseline = Building.Location.IsNew ? legacyBaseline.Text.Encode() : Building.IniBytes;
            if (!Building.Location.IsNew) LegacySidecarSave.Verify(ini, baseline);
            string name = Path.GetFileName(ini).Equals("building.ini", StringComparison.OrdinalIgnoreCase)
                ? (Building.Location.IsNew || Building.Location.IsWorkingCopy ? Building.Location.Name : Path.GetFileName(directory))
                : Path.GetFileNameWithoutExtension(ini);
            var graph = LegacyGraphCodec.FromIni(baseline, name);
            byte[] xml = LegacyGraphCodec.Write(graph);
            var written = LegacyGraphCodec.Read(xml);
            existing = FindExisting();
            if (existing != null) return AdoptExisting(existing);
            CheckVacant();
            try { LegacySidecarSave.StageFile(fixedPath, null, xml); }
            catch (IOException) when (File.Exists(fixedPath))
            {
                // Another producer won the no-replace rename. Read its graph as-is.
                existing = FindExisting();
                if (existing != null) return AdoptExisting(existing);
                CheckVacant();
                throw;
            }
            SetSource(fixedPath, xml, written);
            return true;
        });
        if (changed) Notify();

        string? FindExisting()
        {
            try { return BuildingGraphSidecar.FindLegacy(ini); }
            catch (Exception ex) when (LegacyFailure(ex))
            {
                legacyFileError = ex.Message;
                throw;
            }
        }

        bool AdoptExisting(string path)
        {
            byte[] bytes;
            LegacyGraphSnapshot graph;
            try
            {
                bytes = File.ReadAllBytes(path);
                if (string.Equals(path, legacyPath, StringComparison.OrdinalIgnoreCase) &&
                    legacyXml != null && bytes.AsSpan().SequenceEqual(legacyXmlBytes))
                {
                    bool recovered = legacyFileError != null;
                    legacyFileError = null;
                    return recovered;
                }
                graph = LegacyGraphCodec.Read(bytes);
            }
            catch (Exception ex) when (LegacyFailure(ex))
            {
                // Remember an unreadable graph discovered after loading too. Otherwise
                // a later routing edit could save the INI as though no companion existed.
                legacyFileError = $"Cannot open the existing legacy routing graph {path}: {ex.Message}";
                throw new InvalidDataException(legacyFileError, ex);
            }
            if (IsDirty && (legacyPath != null || LegacyStateOf(History.Current).Synchronize))
            {
                legacyFileError = $"The legacy graph changed on disk while you were editing. Reload before using {path}.";
                throw new IOException(legacyFileError);
            }
            SetSource(path, bytes, graph);
            return true;
        }

        void SetSource(string path, byte[] bytes, LegacyGraphSnapshot graph)
        {
            legacyPath = path;
            legacyXmlBytes = bytes;
            legacyXml = graph;
            fileOrigin = new(legacyBaseline, graph);
            if (!IsDirty) LegacyStateOf(History.Current).Origin = fileOrigin;
            legacyFileError = null;
        }
    }

    LegacyState ReadLegacy(BuildingDocument doc)
    {
        var state = LegacyStateOf(doc);
        if (state.Parsed)
        {
            // Publishing a draft supplies its permanent building identity. Undo may
            // restore a document whose routing snapshot was first read in the draft.
            if (state.Graph is { } cached && legacyXml != null && cached.Building != legacyXml.Building)
                state.Graph = cached with { Building = legacyXml.Building };
            return state;
        }
        try
        {
            string building = legacyXml?.Building ?? Building.Location.Name;
            state.Graph = LegacyGraphCodec.FromIni(doc.Text.Encode(), building);
        }
        catch (Exception ex) when (LegacyFailure(ex)) { state.Error = ex.Message; }
        state.Parsed = true;
        return state;
    }

    public bool HasLegacySidecar => legacyPath != null || LegacyStateOf(History.Current).Synchronize;
    public string? LegacyGraphFileName => Path.GetFileName(legacyPath);
    public string? LegacyGraphError => legacyFileError ?? ReadLegacy(History.Current).Error;
    public bool LegacyGraphConflict => legacyXml != null && !LegacyStateOf(History.Current).Synchronize &&
        ReadLegacy(legacyBaseline).Graph is { } baseline && !legacyXml.RoutingEquals(baseline);
    public LegacyGraphSnapshot? LegacyGraph
    {
        get
        {
            var doc = History.Current;
            var state = ReadLegacy(doc);
            if (LegacyGraphConflict) return legacyXml;
            var origin = state.Origin ?? fileOrigin;
            if (origin == null) return state.Graph;
            if (ReferenceEquals(state.DisplayOrigin, origin) &&
                (legacyXml == null || state.Display?.Building == legacyXml.Building)) return state.Display;
            var display = origin.Graph;
            if (!ReferenceEquals(doc, origin.Document) && state.Graph is { } current &&
                ReadLegacy(origin.Document).Graph is { } original)
                display = display.RoutingEquals(original) ? display.WithEditsFrom(original, current) : current;
            var building = legacyXml?.Building ?? display.Building;
            if (display.Building != building || display.IniReaderNotes != state.Graph?.IniReaderNotes)
                display = display with { Building = building, IniReaderNotes = state.Graph?.IniReaderNotes };
            state.DisplayOrigin = origin;
            return state.Display = display;
        }
    }

    void AdvanceLegacyState(BuildingDocument previous, BuildingDocument next)
    {
        var old = LegacyStateOf(previous);
        var changed = LegacyStateOf(next);
        old.Origin ??= fileOrigin;
        changed.Origin ??= old.Origin;
        if (old.Synchronize) changed.Synchronize = true;
    }

    void RequireLegacyWrite()
    {
        if (!IsWritable) throw new IOException("This building is read-only.");
        if (LegacyGraphError is { } problem) throw new InvalidDataException(problem);
    }

    public void CreateLegacyGraph()
    {
        RequireLegacyWrite();
        if (!HasLegacySidecar) StageLegacy(History.Current, ReadLegacy(History.Current).Graph!, "Create legacy routing XML");
    }

    public void UseLegacyIni()
    {
        RequireLegacyWrite();
        if (LegacyGraphConflict || !HasLegacySidecar)
            StageLegacy(History.Current, ReadLegacy(History.Current).Graph!, "Use building.ini routing");
    }

    public void UseLegacyXml()
    {
        RequireLegacyWrite();
        if (legacyXml != null && LegacyGraphConflict)
            StageLegacy(LegacyGraphIni.Apply(History.Current, ReadLegacy(History.Current).Graph!, legacyXml), legacyXml, "Use legacy XML routing");
    }

    public void EditLegacyGraph(LegacyGraphSnapshot desired, string label)
    {
        ArgumentNullException.ThrowIfNull(desired);
        RequireLegacyWrite();
        if (LegacyGraphConflict) throw new InvalidDataException("Choose the INI or XML routing before editing.");
        var displayed = LegacyGraph!;
        if (displayed.SameContent(desired)) return;
        var ini = ReadLegacy(History.Current).Graph!;
        var iniEdits = ini.WithEditsFrom(displayed, desired, fieldEdit: true);
        StageLegacy(LegacyGraphIni.Apply(History.Current, ini, iniEdits), desired, label);
    }

    void StageLegacy(BuildingDocument next, LegacyGraphSnapshot desired, string label)
    {
        // A graph-only action can leave the INI text untouched. Give it its own undo step.
        if (ReferenceEquals(next, History.Current)) next = BuildingDocument.Parse(next.Text, Schema);
        var state = LegacyStateOf(next);
        state.Synchronize = true;
        state.Origin = new(next, desired);
        Apply(next, label);
    }

    LegacySidecarSave? PrepareLegacySave()
    {
        bool sync = LegacyStateOf(History.Current).Synchronize;
        if (!HasLegacySidecar && legacyFileError == null) return null;
        var original = ReadLegacy(legacyBaseline);
        var current = ReadLegacy(History.Current);
        bool routingChanged = original.Graph == null || current.Graph == null || !original.Graph.RoutingEquals(current.Graph);
        if (!sync && !routingChanged && !(Building.Location.IsNew && HasLegacySidecar)) return null;
        RequireLegacyWrite();
        if (LegacyGraphConflict) throw new InvalidDataException("The legacy XML and building.ini disagree. Choose which routing to use before saving.");
        var desired = LegacyGraph!;
        string? found = BuildingGraphSidecar.FindLegacy(Building.IniPath);
        if (!string.Equals(legacyPath, found, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The legacy routing file changed on disk. Reload the building before saving.");
        string path = legacyPath ?? BuildingGraphSidecar.CanonicalLegacyPath(Building.IniPath);
        bool reuse = legacyXml != null && legacyXml.SameContent(desired);
        byte[] bytes = reuse ? legacyXmlBytes! :
            LegacySidecarSave.Encode(desired, legacyXmlBytes);
        return new(path, legacyXmlBytes, bytes, reuse ? legacyXml! : LegacyGraphCodec.Read(bytes));
    }

    void LegacySaved(LegacySidecarSave? sidecar)
    {
        if (sidecar != null)
        {
            legacyXmlBytes = sidecar.Bytes;
            legacyXml = sidecar.Graph;
            legacyPath = Path.Combine(Path.GetDirectoryName(Building.IniPath)!, Path.GetFileName(sidecar.Path));
        }
        legacyBaseline = History.Current;
        if (legacyXml != null)
        {
            fileOrigin = new(legacyBaseline, legacyXml);
            var saved = LegacyStateOf(legacyBaseline);
            saved.Origin = fileOrigin;
            saved.Synchronize = false;
        }
    }
}
