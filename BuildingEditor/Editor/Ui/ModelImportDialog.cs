using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WorldOverhaul.BuildingEditor.Formats.Convert;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>Shared, reviewed model conversion. The caller owns the returned temporary files.</summary>
public sealed class ModelImportDialog : Window
{
    readonly string _sourcePath;
    readonly string? _wavefrontMaterialPath;
    readonly bool _allowAnimations;
    readonly CancellationTokenSource _cancellation = new();
    readonly StackPanel _details = new() { Spacing = 12 };
    readonly TextBlock _status = Text("Reading model and materials…", EditorTheme.TextMuted);
    readonly ProgressBar _progress = new() { IsIndeterminate = true, Height = 3 };
    readonly Button _import;
    readonly Button _withoutAnimations;
    readonly List<(int Index, CheckBox Choice)> _choices = new();
    ModelImportSession? _session;
    bool _working;
    bool _closed;

    ModelImportDialog(string sourcePath, bool allowAnimations, string? wavefrontMaterialPath)
    {
        _sourcePath = sourcePath;
        _wavefrontMaterialPath = wavefrontMaterialPath;
        _allowAnimations = allowAnimations;
        Title = "Import model";
        Width = 760;
        Height = 600;
        MinWidth = 620;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        EditorTheme.Apply(this);

        var heading = new StackPanel { Spacing = 6 };
        heading.Children.Add(new TextBlock { Text = "Import model", FontSize = 24, FontWeight = FontWeight.SemiBold });
        heading.Children.Add(Text(Path.GetFileName(sourcePath), EditorTheme.TextStrong));
        if (wavefrontMaterialPath is not null)
            heading.Children.Add(Text("Materials: " + Path.GetFileName(wavefrontMaterialPath), EditorTheme.TextStrong));
        heading.Children.Add(Text(sourcePath, EditorTheme.TextMuted, 11));

        _import = EditorControls.PrimaryButton("Import model", () => _ = ExportAsync(false));
        _import.IsDefault = true;
        _import.IsEnabled = false;
        _withoutAnimations = EditorControls.Button("Import model without animations", () => _ = ExportAsync(true));
        _withoutAnimations.IsVisible = false;
        var cancel = EditorControls.Button("Cancel", () => Close());
        cancel.IsCancel = true;
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in new[] { _withoutAnimations, _import, cancel })
        {
            button.MinWidth = 90;
            button.MinHeight = 36;
            button.Margin = new Thickness(4);
            button.Padding = new Thickness(12, 8);
            buttons.Children.Add(button);
        }
        var footer = new StackPanel { Spacing = 8 };
        footer.Children.Add(_progress);
        footer.Children.Add(_status);
        footer.Children.Add(buttons);
        var scroll = new ScrollViewer
        {
            Content = _details,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 18),
        };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(22) };
        layout.Children.Add(heading);
        Grid.SetRow(scroll, 1);
        layout.Children.Add(scroll);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        EditorControls.Restyle(layout);
        Content = layout;
        Opened += async (_, _) => await AnalyzeAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _cancellation.Cancel();
            if (!_working) _cancellation.Dispose();
        };
    }

    public static async Task<ModelImportFiles?> PickAsync(Window owner, bool allowAnimations = true)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import model",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Models (NMF / OBJ + MTL / GLB)") { Patterns = new[] { "*.nmf", "*.obj", "*.glb" } },
            },
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        return path is null ? null : await ShowAsync(owner, path, allowAnimations);
    }

    public static async Task<ModelImportFiles?> ShowAsync(Window owner, string sourcePath, bool allowAnimations = true)
    {
        var extension = Path.GetExtension(sourcePath);
        if (extension.Equals(".nmf", StringComparison.OrdinalIgnoreCase))
            return ModelImportFiles.ForExisting(sourcePath);
        string? materialPath = null;
        if (extension.Equals(".obj", StringComparison.OrdinalIgnoreCase))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose the OBJ material file (MTL)",
                AllowMultiple = false,
                SuggestedStartLocation = directory is null ? null : await owner.StorageProvider.TryGetFolderFromPathAsync(directory),
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Wavefront materials (MTL)") { Patterns = new[] { "*.mtl" } },
                },
            });
            materialPath = files.FirstOrDefault()?.TryGetLocalPath();
            if (materialPath is null) return null;
        }
        return await new ModelImportDialog(sourcePath, allowAnimations, materialPath).ShowDialog<ModelImportFiles?>(owner);
    }

    async Task AnalyzeAsync()
    {
        _working = true;
        try
        {
            var session = await Task.Run(() => ModelImportSession.Open(_sourcePath,
                ModelImportImageDecoder.DecodeImage, ModelImportImageDecoder.DecodeBytes,
                wavefrontMaterialPath: _wavefrontMaterialPath), _cancellation.Token);
            if (_closed) return;
            _session = session;
            var geometry = new StackPanel { Spacing = 6 };
            geometry.Children.Add(Text(session.Name, EditorTheme.TextStrong, 16));
            geometry.Children.Add(Text($"{session.MeshCount:N0} meshes  ·  {session.VertexCount:N0} vertices  ·  {session.TriangleCount:N0} triangles", EditorTheme.TextMuted));
            _details.Children.Add(Card(geometry));

            var materials = new StackPanel { Spacing = 6 };
            materials.Children.Add(Text("Geometry and materials", EditorTheme.TextStrong, 15));
            if (session.Warnings.Count == 0)
                materials.Children.Add(Text("No import warnings reported.", EditorTheme.TextMuted));
            foreach (var warning in session.Warnings)
                materials.Children.Add(Text("• " + warning, EditorTheme.ErrorText));
            _details.Children.Add(Card(materials));

            var animations = new StackPanel { Spacing = 8 };
            animations.Children.Add(Text($"Animations ({session.Animations.Count})", EditorTheme.TextStrong, 15));
            if (!_allowAnimations)
                animations.Children.Add(Text("This target does not use animations. Only the model and materials will be imported.", EditorTheme.TextMuted));
            else if (session.Animations.Count > 0)
                animations.Children.Add(Text("Select the clips to import. Unavailable clips are omitted in full; their reasons are listed below. Selected clips are sampled at 30 frames per second.", EditorTheme.TextMuted));
            if (session.Animations.Count == 0)
                animations.Children.Add(Text("No animation clips in this file.", EditorTheme.TextMuted));
            foreach (var clip in session.Animations)
            {
                var row = new StackPanel { Spacing = 4 };
                var choice = new CheckBox
                {
                    Content = Text($"{clip.Name}  ·  {clip.DurationSeconds:0.##} s", EditorTheme.TextStrong),
                    IsChecked = _allowAnimations && clip.IsSupported,
                    IsEnabled = _allowAnimations && clip.IsSupported,
                };
                row.Children.Add(choice);
                if (!clip.IsSupported)
                {
                    row.Children.Add(Text("Unavailable — this whole clip will be omitted.", EditorTheme.ErrorText));
                    foreach (var reason in clip.UnsupportedReasons)
                        row.Children.Add(Text("• " + reason, EditorTheme.ErrorText));
                }
                else if (!_allowAnimations)
                    row.Children.Add(Text("Supported clip; omitted for this target.", EditorTheme.TextMuted));
                _choices.Add((clip.Index, choice));
                choice.IsCheckedChanged += (_, _) => UpdateActions();
                animations.Children.Add(Card(row));
            }
            _details.Children.Add(animations);
            EditorControls.Restyle(_details);
            _status.Text = "Review the model details and any omissions before importing.";
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception ex)
        {
            if (!_closed)
            {
                _status.Text = "Could not read this model: " + ex.Message;
                _status.Foreground = EditorTheme.ErrorText;
            }
        }
        finally
        {
            _working = false;
            if (_closed) _cancellation.Dispose();
            else { _progress.IsVisible = false; UpdateActions(); }
        }
    }

    void UpdateActions()
    {
        var selected = _choices.Count(x => x.Choice.IsChecked == true);
        var hasClips = _session?.Animations.Count > 0;
        _import.Content = selected > 0 ? $"Import model + {selected} animation{(selected == 1 ? "" : "s")}" :
            hasClips || !_allowAnimations ? "Import model without animations" : "Import model";
        _import.IsEnabled = _session is not null && !_working;
        _withoutAnimations.IsVisible = _allowAnimations && selected > 0;
        _withoutAnimations.IsEnabled = !_working;
    }

    async Task ExportAsync(bool withoutAnimations)
    {
        if (_session is null || _working || _closed) return;
        var selected = withoutAnimations || !_allowAnimations ? Array.Empty<int>() :
            _choices.Where(x => x.Choice.IsChecked == true).Select(x => x.Index).ToArray();
        _working = true;
        _details.IsEnabled = false;
        _progress.IsVisible = true;
        _status.Text = "Importing model and materials…";
        _status.Foreground = EditorTheme.TextMuted;
        UpdateActions();
        ModelImportFiles? result = null;
        try
        {
            result = await Task.Run(() => _session.Export(selected, cancellationToken: _cancellation.Token));
            if (_closed || _cancellation.IsCancellationRequested) return;
            Close(result);
            result = null; // Ownership transfers only after the dialog successfully returns it.
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception ex)
        {
            if (!_closed)
            {
                _status.Text = "Import failed: " + ex.Message;
                _status.Foreground = EditorTheme.ErrorText;
            }
        }
        finally
        {
            result?.Dispose();
            _working = false;
            if (_closed) _cancellation.Dispose();
            else
            {
                _details.IsEnabled = true;
                _progress.IsVisible = false;
                UpdateActions();
            }
        }
    }

    static TextBlock Text(string text, IBrush foreground, double size = 13) => new()
    {
        Text = text, Foreground = foreground, FontSize = size, TextWrapping = TextWrapping.Wrap,
    };

    static Border Card(Control content) => new()
    {
        Background = EditorTheme.Panel,
        BorderBrush = EditorTheme.PanelBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(12),
        Child = content,
    };
}
