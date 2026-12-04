using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The Open dialog: four source buttons (editor, WIP, native, workshop), a debounced search box, a
/// paged list of buildings and an Open button. Listing runs on a background task per request; a new
/// request cancels the previous one so a stale result can never win. <see cref="ShowAsync"/> returns
/// the chosen <see cref="BuildingLocation"/>, or null when the dialog is cancelled.
/// </summary>
public sealed class OpenBuildingDialog : Window
{
    const int PageSize = 60;
    static readonly IBrush Muted = EditorTheme.TextMuted;
    static readonly IBrush TagBack = EditorTheme.Chip;
    static readonly IBrush TagFore = EditorTheme.ChipText;
    // The four source buttons read as the launcher's tab strip (UI-R13a-J): the chosen one takes the
    // dark selected-tab colours, the others the strip's own cream.
    static readonly IBrush ActiveBack = EditorTheme.TabSelected;
    static readonly IBrush ActiveText = EditorTheme.TabSelectedText;
    static readonly IBrush IdleBack = EditorTheme.Tab;
    static readonly IBrush IdleText = EditorTheme.TextStrong;
    static readonly IBrush TabEdge = EditorTheme.TabBorder;

    readonly BuildingSources _sources;
    readonly Dictionary<BuildingSource, Button> _sourceButtons = new();
    readonly TextBox _search;
    readonly TextBlock _count;
    readonly ListBox _list;
    readonly TextBlock _placeholder;
    readonly Button _showMore;
    readonly Button _openButton;

    BuildingSource _source;
    readonly List<BuildingLocation> _entries = new();
    int _total;
    CancellationTokenSource? _cts;
    DispatcherTimer? _debounce;

    public OpenBuildingDialog(string gameRoot, string? workshopCachePath = null, BuildingSource initialSource = BuildingSource.Editor)
        : this(new BuildingSources(gameRoot, workshopCachePath), initialSource)
    {
    }

    public OpenBuildingDialog(EditorEnvironment environment, BuildingSource initialSource = BuildingSource.Editor)
        : this(new BuildingSources(environment), initialSource)
    {
    }

    private OpenBuildingDialog(BuildingSources buildingSources, BuildingSource initialSource)
    {
        _sources = buildingSources;
        _source = initialSource;

        Title = "Open building";
        Width = 900;
        Height = 640;
        MinWidth = 700;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        EditorTheme.Apply(this);

        var sourceGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 6 };
        var sources = new[] { BuildingSource.Editor, BuildingSource.Wip, BuildingSource.Native, BuildingSource.Workshop };
        for (int i = 0; i < sources.Length; i++)
        {
            var button = SourceButton(sources[i]);
            _sourceButtons[sources[i]] = button;
            Grid.SetColumn(button, i);
            sourceGrid.Children.Add(button);
        }
        HighlightSource();
        var sourceStrip = new Border
        {
            Name = "OpenSourceStrip",
            Background = EditorTheme.Tab,
            BorderBrush = TabEdge,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6),
            Child = sourceGrid,
        };

        _search = new TextBox { Name = "OpenSearch", Watermark = "Search name or detail", FontSize = 13, Margin = new Thickness(0, 12, 0, 4) };
        _search.TextChanged += (_, _) => OnSearchChanged();

        _count = new TextBlock { Name = "OpenCount", FontSize = 12, Foreground = Muted, Margin = new Thickness(0, 0, 0, 6) };

        _list = new ListBox
        {
            Name = "OpenList",
            Background = EditorTheme.Panel,
            BorderBrush = EditorTheme.PanelBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 8),
        };
        _list.SelectionChanged += (_, _) => OnSelectionChanged();
        _list.DoubleTapped += (_, _) => OpenSelected();

        _placeholder = new TextBlock
        {
            Name = "OpenPlaceholder",
            Text = "Loading buildings…",
            FontSize = 13,
            Foreground = Muted,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _showMore = EditorControls.Button("Show more", ShowMore);
        _showMore.Name = "OpenShowMore";
        _showMore.HorizontalAlignment = HorizontalAlignment.Center;
        _showMore.Margin = new Thickness(0, 0, 0, 12);
        _showMore.IsVisible = false;

        _openButton = EditorControls.PrimaryButton("Open", OpenSelected);
        _openButton.Name = "DialogOpen";
        _openButton.IsEnabled = false;
        _openButton.IsDefault = true;
        var cancel = EditorControls.Button("Cancel", () => Close());
        cancel.Name = "DialogCancel";
        var buttonsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttonsRow.Children.Add(_openButton);
        buttonsRow.Children.Add(cancel);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto"),
            Margin = new Thickness(16),
        };
        Grid.SetRow(sourceStrip, 0);
        Grid.SetRow(_search, 1);
        Grid.SetRow(_count, 2);
        Grid.SetRow(_list, 3);
        Grid.SetRow(_placeholder, 3);
        Grid.SetRow(_showMore, 4);
        Grid.SetRow(buttonsRow, 5);
        root.Children.Add(sourceStrip);
        root.Children.Add(_search);
        root.Children.Add(_count);
        root.Children.Add(_list);
        root.Children.Add(_placeholder);
        root.Children.Add(_showMore);
        root.Children.Add(buttonsRow);
        EditorControls.Restyle(root);
        Content = root;

        Load(_source, "", 0, append: false);
    }

    /// <summary>Shows the dialog centred on <paramref name="owner"/> and returns the chosen
    /// building, or null when cancelled.</summary>
    public Task<BuildingLocation?> ShowAsync(Window owner) => ShowDialog<BuildingLocation?>(owner);

    /// <summary>Loads one page of a source on a background task. The optional token cancels the
    /// <see cref="Task.Run"/> before it starts, which the stale-request discard uses.</summary>
    public Task<BuildingPage> LoadPageAsync(BuildingSource source, string query, int offset, CancellationToken token = default) =>
        Task.Run(() => _sources.List(source, query, offset, PageSize), token);

    Button SourceButton(BuildingSource source)
    {
        var hint = _sources.SourceHint(source);
        var lines = hint.Split('\n');
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 1 };
        panel.Children.Add(new TextBlock { Text = lines[0], FontWeight = FontWeight.SemiBold, FontSize = 11 });
        if (lines.Length > 1)
            panel.Children.Add(new TextBlock { Text = string.Join("\n", lines.Skip(1)), FontSize = 10, TextWrapping = TextWrapping.Wrap });
        var button = new Button
        {
            Name = "Source" + source,
            Content = panel,
            Padding = new Thickness(8, 6),
            CornerRadius = new CornerRadius(2),
            BorderBrush = TabEdge,
            BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            FontSize = 11,
        };
        button.Click += (_, _) => SelectSource(source);
        return button;
    }

    void SelectSource(BuildingSource source)
    {
        if (_source == source) return;
        _source = source;
        HighlightSource();
        Reload();
    }

    /// <summary>The chosen source's tab stands out; the smoke test reads it back as
    /// <see cref="CurrentSource"/>. The button's own two text lines are recoloured too, so the
    /// second line stays readable on the dark selected tab.</summary>
    void HighlightSource()
    {
        foreach (var (source, button) in _sourceButtons)
        {
            bool active = source == _source;
            var background = active ? ActiveBack : IdleBack;
            var foreground = active ? ActiveText : IdleText;
            button.Background = background;
            button.Foreground = foreground;
            EditorControls.Paint(button, background, active ? ActiveBack : EditorTheme.ButtonHover,
                background, foreground, TabEdge);
            if (button.Content is not StackPanel panel) continue;
            var lines = panel.Children.OfType<TextBlock>().ToList();
            for (int i = 0; i < lines.Count; i++)
                lines[i].Foreground = active ? ActiveText : i == 0 ? IdleText : Muted;
        }
    }

    /// <summary>The source whose list is shown.</summary>
    public BuildingSource CurrentSource => _source;

    void OnSearchChanged()
    {
        _debounce?.Stop();
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _debounce.Tick += (_, _) => { _debounce?.Stop(); Reload(); };
        _debounce.Start();
    }

    void Reload() => Load(_source, _search.Text ?? "", 0, append: false);

    void ShowMore()
    {
        if (_entries.Count >= _total) return;
        Load(_source, _search.Text ?? "", _entries.Count, append: true);
    }

    async void Load(BuildingSource source, string query, int offset, bool append)
    {
        var cts = new CancellationTokenSource();
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = cts;
        if (!append)
        {
            _placeholder.Text = "Loading buildings…";
            _placeholder.IsVisible = true;
            _list.IsVisible = false;
            _openButton.IsEnabled = false;
        }
        try
        {
            var page = await LoadPageAsync(source, query, offset, cts.Token);
            if (cts.Token.IsCancellationRequested) return;
            _total = page.Total;
            if (!append)
            {
                _entries.Clear();
                _list.Items.Clear();
            }
            foreach (var location in page.Entries)
            {
                _entries.Add(location);
                _list.Items.Add(Row(location));
            }
            UpdateCount();
            bool empty = _entries.Count == 0;
            _list.IsVisible = !empty;
            _placeholder.IsVisible = empty;
            _placeholder.Text = empty ? "No matching buildings." : "";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts.Token.IsCancellationRequested) return;
            _placeholder.Text = "Listing failed: " + ex.Message;
            _placeholder.IsVisible = true;
            _list.IsVisible = false;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _cts = null;
            cts.Dispose();
        }
    }

    void UpdateCount()
    {
        _count.Text = $"{_entries.Count} of {_total} building(s)";
        _showMore.IsVisible = _entries.Count < _total;
        int remaining = _total - _entries.Count;
        _showMore.Content = $"Show {Math.Min(PageSize, remaining)} more";
    }

    ListBoxItem Row(BuildingLocation location)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 2 };
        panel.Children.Add(new TextBlock
        {
            Text = location.Name,
            FontWeight = FontWeight.SemiBold,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrEmpty(location.Detail))
            panel.Children.Add(new TextBlock { Text = location.Detail, Foreground = Muted, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!location.Writable)
            panel.Children.Add(MakeTag("read-only"));
        if (location.Disabled is { } reason)
            panel.Children.Add(MakeTag("no model — " + reason));
        return new ListBoxItem { Content = panel, Tag = location, IsEnabled = location.Openable, Padding = new Thickness(8, 4) };
    }

    static Border MakeTag(string text) => new()
    {
        Background = TagBack,
        Padding = new Thickness(5, 1),
        CornerRadius = new CornerRadius(2),
        HorizontalAlignment = HorizontalAlignment.Left,
        Margin = new Thickness(0, 1, 0, 0),
        Child = new TextBlock { Text = text, FontSize = 10, Foreground = TagFore },
    };

    BuildingLocation? SelectedLocation() =>
        _list.SelectedItem is ListBoxItem { Tag: BuildingLocation location } ? location : null;

    void OnSelectionChanged() => _openButton.IsEnabled = SelectedLocation() != null;

    void OpenSelected()
    {
        if (SelectedLocation() is { } location) Close(location);
    }
}
