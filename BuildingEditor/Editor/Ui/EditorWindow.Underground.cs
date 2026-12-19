using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WorldOverhaul.BuildingEditor.Formats;
using WorldOverhaul.BuildingEditor.Formats.Convert;
using WorldOverhaul.BuildingEditor.Objects;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    string? _undergroundNmf;
    string? _undergroundMtl;
    int _undergroundGeneration;

    /// <summary>The declared underground NMF's file name, or null without a declaration.</summary>
    string? _undergroundDeclaredName;

    /// <summary>The numbers read from the declared underground NMF, or null when it could not be read
    /// at all (the card then says "not found" with no sizes, UI-R16-C).</summary>
    ModelStats? _undergroundStats;

    /// <summary>True while the declared underground model is being read (the card shows nothing yet).</summary>
    bool _undergroundReading;

    /// <summary>The model files the underground import accepts (UI-R15-D: the NMF pair as before, plus
    /// the three formats the converter reads).</summary>
    static readonly string[] UndergroundModelPatterns = { "*.nmf", "*.obj", "*.gltf", "*.glb" };

    /// <summary>Set by the smoke test to answer the underground import's file picks without a dialog:
    /// it is called once for the model and, for an NMF, a second time for the MTL beside it. Returns
    /// null to cancel.</summary>
    public Func<Task<string?>>? PickUndergroundFile { get; set; }

    void ResetUndergroundScene()
    {
        ++_undergroundGeneration;
        _undergroundNmf = null;
        _undergroundMtl = null;
        Host.Viewport.UndergroundScene = null;
    }

    /// <summary>
    /// Decides the underground-model state from the document: the view toggle is enabled whenever a
    /// session exists; a <c>$UNDERGROUND_MESH_WORKSHOP</c> declaration loads the model on a worker
    /// thread and either swaps it into the viewport or shows the load error in the status bar, while
    /// its absence just clears the model (the toggle and its checked state stay). The Underground
    /// model card in the Meshes panel follows the declaration either way (UI-R15 / UI-R16).
    /// </summary>
    void UpdateUnderground()
    {
        var session = _session;
        if (session == null) { DisableUnderground(); return; }
        _undergroundToggle.IsEnabled = true;
        var declaration = UndergroundMesh.Declaration(session.Document.Text.Texts);
        if (declaration == null)
        {
            if (_undergroundNmf != null) ResetUndergroundScene();
            ToolTip.SetTip(_undergroundToggle, "Underground view: see-through soil, camera below ground (no $UNDERGROUND_MESH_WORKSHOP model declared) (F3)");
            _statusUnderground.Text = "";
            SetUndergroundModel(null, null, reading: false);
            return;
        }

        ToolTip.SetTip(_undergroundToggle, "Underground view: see-through soil, camera below ground, and the declared underground model (F3)");
        if (_undergroundNmf == declaration.NmfPath && _undergroundMtl == declaration.MtlPath) return;
        _undergroundNmf = declaration.NmfPath;
        _undergroundMtl = declaration.MtlPath;
        Host.Viewport.UndergroundScene = null;
        // The card names the declaration at once; its numbers follow when the read comes back.
        SetUndergroundModel(Path.GetFileName(declaration.NmfPath), null, reading: true);
        int generation = ++_undergroundGeneration;
        _ = LoadUndergroundAsync(session, declaration.NmfPath, generation);
    }

    /// <summary>Turns the underground view on or off through its toggle (the <c>--screenshot
    /// --underground</c> path and tests).</summary>
    public void ShowUndergroundView(bool on) => _undergroundToggle.IsChecked = on;

    void DisableUnderground()
    {
        if (_undergroundToggle.IsChecked == true) _undergroundToggle.IsChecked = false;
        _undergroundToggle.IsEnabled = false;
        ToolTip.SetTip(_undergroundToggle, "Underground view: see-through soil, camera below ground (F3)");
        _statusUnderground.Text = "";
        SetUndergroundModel(null, null, reading: false);
    }

    /// <summary>Records what the Underground model card shows and refreshes it (and the total line).</summary>
    void SetUndergroundModel(string? declaredName, ModelStats? stats, bool reading)
    {
        _undergroundDeclaredName = declaredName is { Length: > 0 } ? declaredName : null;
        _undergroundStats = stats;
        _undergroundReading = reading;
        RefreshUndergroundRow();
    }

    async Task LoadUndergroundAsync(EditorSession session, string nmfPath, int generation)
    {
        // The session's building snapshot still holds the text as it was when the file was loaded,
        // but UpdateUnderground runs against the live document (a declaration can be applied, undone
        // or imported without a save). Read the current document text so a freshly applied
        // $UNDERGROUND_MESH_WORKSHOP directive is seen here instead of the stale snapshot.
        var building = session.Building with { IniText = session.Document.Text.ToPlainText() };
        var (model, error, stats) = await Task.Run(() =>
        {
            var result = BuildingStore.LoadUnderground(building, out var loadError);
            // The card's numbers come from the model the view accepted, or — when it refused it — from
            // a direct read of the declared file. Either way they describe the same NMF (UI-R16-C).
            var read = result != null
                ? (ModelStats?)ModelStats.From(result.Model)
                : DeclaredModelStats(building.Folder, nmfPath);
            return (result, loadError, read);
        });
        if (generation != _undergroundGeneration) return;
        if (model != null)
        {
            Host.Viewport.UndergroundScene = BuildingScene.LoadModel(model.Model, model.Bounds, model);
            _statusUnderground.Text = "";
        }
        else
        {
            Host.Viewport.UndergroundScene = null;
            _statusUnderground.Text = error ?? "";
        }
        SetUndergroundModel(Path.GetFileName(nmfPath), stats, reading: false);
    }

    /// <summary>The nodes, sizes and polygons of the declared underground NMF, read straight off the
    /// file for the Underground model card, or null when the file cannot be read. It is deliberately
    /// independent of the underground *view*: a model the view refuses (its coordinates are not
    /// underground, its MTL is missing) still has numbers to report, and the status bar keeps the
    /// view's own verdict.</summary>
    static ModelStats? DeclaredModelStats(string folder, string nmfPath)
    {
        if (string.IsNullOrEmpty(nmfPath)) return null;
        try
        {
            return ModelStats.From(NmfReader.Read(PathGuard.Within(folder, nmfPath)));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException
            or UnauthorizedAccessException or ArgumentException)
        {
            EditorLog.Write($"underground model {nmfPath}: {ex.Message}; the Underground model card shows \"not found\"");
            return null;
        }
    }

    /// <summary>
    /// The Underground model card's "Import model…" / "Replace model…" action: picks the model — an
    /// NMF (which continues with its MTL and a copy into the building folder, as before) or a
    /// convertible <c>.obj</c> / <c>.gltf</c> / <c>.glb</c> (which is converted into the building
    /// folder first, UI-R15-D) — and rewrites the <c>$UNDERGROUND_MESH_WORKSHOP</c> line to it.
    /// </summary>
    internal async void ImportUndergroundAsync()
    {
        // An exception escaping an async void handler takes the process down, so the pickers stay
        // inside the try as well; every failure ends up in the status bar and the log.
        try
        {
            var session = _session;
            if (session is not { IsWritable: true }) return;
            string? modelPath = await PickUndergroundPathAsync(
                "Choose the underground model", "Model files", UndergroundModelPatterns);
            if (string.IsNullOrEmpty(modelPath)) return;

            if (ModelConverter.IsConvertible(modelPath))
            {
                await ConvertUndergroundAsync(session, modelPath);
                return;
            }
            if (!Path.GetExtension(modelPath).Equals(".nmf", StringComparison.OrdinalIgnoreCase))
            {
                _statusUnderground.Text = "The underground model must be a .nmf, .obj, .gltf or .glb file.";
                return;
            }

            string? mtlPath = await PickUndergroundPathAsync(
                "Choose the underground MTL material", "MTL material", new[] { "*.mtl" });
            if (string.IsNullOrEmpty(mtlPath)) return;

            bool overwrite = false;
            while (true)
            {
                try
                {
                    ImportUndergroundFiles(session, modelPath, mtlPath, overwrite);
                    break;
                }
                catch (IOException ex) when (!overwrite && ex.Message.Contains("already holds", StringComparison.Ordinal))
                {
                    string fileName = FileNameFromAlreadyHolds(ex.Message) ?? Path.GetFileName(modelPath);
                    if (!await ConfirmReplaceAsync(fileName)) return;
                    overwrite = true;
                }
            }
        }
        catch (Exception ex)
        {
            EditorLog.WriteException("Importing the underground model failed", ex);
            _statusUnderground.Text = ex.Message;
        }
    }

    void ImportUndergroundFiles(EditorSession session, string nmfPath, string mtlPath, bool overwrite)
    {
        if (!ReferenceEquals(_session, session) || IsClosed) return;
        if (session.Building.Location.Source == BuildingSource.Native)
        {
            using var staged = ReplacementModelImport.Stage(nmfPath, mtlPath);
            InstallNativeUnderground(session, staged);
            return;
        }
        if (session.Building.Location.IsNew) BuildingStore.StageDraft(session.Building.Location, session.Document.Text);
        var (nmf, mtl) = BuildingStore.ImportModelFiles(session.Building.Folder, nmfPath, mtlPath, overwrite);
        // The declaration holds paths relative to the folder, so write the copied basenames back.
        var next = UndergroundMesh.ApplyPaths(session.Document, Path.GetFileName(nmf), Path.GetFileName(mtl));
        ResetUndergroundScene();
        session.Apply(next, "Import underground model");
    }

    void InstallNativeUnderground(EditorSession session, ModelImportFiles imported)
    {
        string relative = BuildingStore.NativeImportFolder(session.Building.Location);
        string folder = Path.GetDirectoryName(PathGuard.Within(session.Building.Folder, relative + "/" + Path.GetFileName(imported.ModelPath)))!;
        var files = imported.CopyTo(folder);
        var next = UndergroundMesh.ApplyPaths(session.Document, relative + "/" + Path.GetFileName(files.NmfPath),
            relative + "/" + Path.GetFileName(files.MtlPath));
        ResetUndergroundScene();
        session.Apply(next, "Import underground model");
    }

    /// <summary>
    /// Uses the shared import flow, installing only its model/material/texture files.
    /// The underground declaration is independent of the main model's renderconfig.
    /// </summary>
    async Task ConvertUndergroundAsync(EditorSession session, string modelPath)
    {
        using var imported = await ModelImportDialog.ShowAsync(this, modelPath, allowAnimations: false);
        if (imported == null || !ReferenceEquals(_session, session)) return;
        if (session.Building.Location.Source == BuildingSource.Native)
        {
            InstallNativeUnderground(session, imported);
            return;
        }
        string folder = session.Building.Folder;
        if (File.Exists(Path.Combine(folder, Path.GetFileName(imported.ModelPath)))
            && !await ConfirmReplaceAsync(Path.GetFileName(imported.ModelPath))) return;
        await WithDraftWorkspaceAsync(session, async () =>
        {
            var result = await Task.Run(() => imported.CopyTo(folder, overwrite: true));
            if (!ReferenceEquals(_session, session) || IsClosed) return;
            var next = UndergroundMesh.ApplyPaths(session.Document,
                Path.GetFileName(result.NmfPath), Path.GetFileName(result.MtlPath));
            ResetUndergroundScene();
            session.Apply(next, "Import underground model");
        });
    }

    /// <summary>One file pick for the underground import: <see cref="PickUndergroundFile"/> in tests,
    /// the storage picker otherwise. A file that is not on the local disk is reported and refused.</summary>
    async Task<string?> PickUndergroundPathAsync(string title, string name, string[] patterns)
    {
        if (PickUndergroundFile != null) return await PickUndergroundFile();
        var file = await PickStorageFileAsync(title, name, patterns);
        if (file == null) return null;
        string? path = file.TryGetLocalPath();
        if (path == null) _statusUnderground.Text = "The chosen file is not on the local disk.";
        return path;
    }

    async Task<IStorageFile?> PickStorageFileAsync(string title, string name, string[] patterns)
    {
        var provider = StorageProvider;
        if (provider == null) return null;
        var type = new FilePickerFileType(name) { Patterns = patterns };
        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { type },
        });
        return files.Count > 0 ? files[0] : null;
    }

    Task<bool> ConfirmReplaceAsync(string fileName, string title = "Replace underground model?")
    {
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            Height = 180,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        EditorTheme.Apply(dialog);
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 16 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Replace {fileName}?",
            Foreground = EditorTheme.Text,
            TextWrapping = TextWrapping.Wrap,
        });
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var replace = EditorControls.DangerButton("Replace", () => dialog.Close(true));
        var cancel = EditorControls.Button("Cancel", () => dialog.Close(false));
        row.Children.Add(replace);
        row.Children.Add(cancel);
        panel.Children.Add(row);
        EditorControls.Restyle(panel);
        dialog.Content = panel;
        return dialog.ShowDialog<bool>(this);
    }

    static string? FileNameFromAlreadyHolds(string message)
    {
        const string marker = "already holds ";
        int at = message.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return null;
        int start = at + marker.Length;
        int end = message.IndexOf(';', start);
        if (end < 0) end = message.Length;
        return message[start..end].Trim();
    }
}
