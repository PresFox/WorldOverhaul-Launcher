using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>A category header row in the Outline list.</summary>
public sealed record OutlineHeader(string Category, string Label);

/// <summary>One directive row in the Outline list.</summary>
public sealed record OutlineRow(Directive Directive, string Label, string Summary, bool Recognized, bool Error, bool Required, bool Typical);

public sealed partial class EditorWindow
{
    TextBox _outlineSearch = null!;
    ListBox _outlineList = null!;
    Button _outlineAdd = null!;
    Button _outlineRemove = null!;
    List<object>? _outlineItems;
    bool _suppressOutline;

    Control BuildOutlineTab()
    {
        _outlineSearch = new TextBox
        {
            Name = "OutlineSearch",
            Watermark = "Search directives",
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 4),
        };
        _outlineSearch.TextChanged += (_, _) => RefreshOutline();

        _outlineList = new ListBox
        {
            Name = "OutlineList",
            Background = EditorTheme.Panel,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 4),
        };
        _outlineList.ItemTemplate = new FuncDataTemplate<object>((item, _) =>
            item is OutlineHeader header ? BuildHeader(header)
            : item is OutlineRow row ? BuildRow(row)
            : new TextBlock());
        _outlineList.SelectionChanged += (_, _) => OnOutlineSelectionChanged();

        _outlineAdd = EditorControls.DarkButton("Add…", ShowPicker);
        _outlineAdd.Name = "AddButton";
        _outlineRemove = EditorControls.DangerButton("Remove", RemoveSelected);
        _outlineRemove.Name = "RemoveButton";
        _outlineRemove.IsEnabled = false;
        var buttons = EditorControls.Horizontal(_outlineAdd, _outlineRemove);

        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(_outlineSearch, 0);
        Grid.SetRow(_outlineList, 1);
        Grid.SetRow(buttons, 2);
        panel.Children.Add(_outlineSearch);
        panel.Children.Add(_outlineList);
        panel.Children.Add(buttons);
        return panel;
    }

    void OnOutlineSelectionChanged()
    {
        if (_suppressOutline || _session == null) return;
        if (_outlineList.SelectedItem is OutlineRow row)
        {
            if (_toolState == null || !_toolState.SelectByLine(row.Directive.Line))
                _session.Selected = row.Directive;
            MoveTextCaretTo(row.Directive.Line);
        }
    }

    void RefreshOutline()
    {
        if (_session is not { } session) return;
        string query = _outlineSearch.Text?.Trim() ?? "";
        string? type = session.Document.Directives.FirstOrDefault(d => BuildingSchema.IsTypeToken(d.Name))?.UpperName;
        var requirements = type != null && session.Schema.Requirements.TryGetValue(type, out var r) ? r : null;

        var items = new List<object>();
        foreach (string categoryId in session.Schema.CategoryOrder)
        {
            string label = session.Schema.Categories.FirstOrDefault(c => c.Id == categoryId)?.Label ?? categoryId;
            bool headerAdded = false;
            foreach (var directive in session.Document.Directives)
            {
                if (session.Schema.CategoryOf(directive.Name, session.Mode) != categoryId) continue;
                if (!Matches(directive, session.Schema.Token(directive.Name), query)) continue;
                if (!headerAdded) { items.Add(new OutlineHeader(categoryId, label)); headerAdded = true; }
                items.Add(MakeRow(session, directive, requirements));
            }
        }

        _suppressOutline = true;
        try
        {
            _outlineItems = items;
            _outlineList.ItemsSource = items;
            if (session.Selected is { } selected)
                _outlineList.SelectedItem = items.OfType<OutlineRow>().FirstOrDefault(r => ReferenceEquals(r.Directive, selected));
        }
        finally
        {
            _suppressOutline = false;
        }

        if (session.Selected is { } sel)
        {
            // A TextBlock, not a string: a string Content goes through AccessText, which would eat
            // the underscore of "$NAME_STR" as an access-key marker.
            _outlineRemove.Content = new TextBlock { Text = $"Remove {sel.Name}" };
            _outlineRemove.IsEnabled = true;
        }
        else
        {
            _outlineRemove.Content = "Remove";
            _outlineRemove.IsEnabled = false;
        }
    }

    /// <summary>Scrolls the Outline list so the first header of the given category sits at the TOP of
    /// the visible list, when the current document has one; does nothing otherwise. Used by
    /// <c>SetMode(Construction)</c> to land the user on the construction section.</summary>
    /// <remarks><c>ScrollIntoView</c> on its own scrolls the shortest way, which leaves the header as
    /// the last visible row. Scrolling to the end first puts the viewport below the header, so the
    /// second <c>ScrollIntoView</c> pulls it up to the first visible row; when too few rows follow it
    /// the list simply stays at its end (UI-R9b-D).</remarks>
    void ScrollOutlineToCategory(string category)
    {
        if (_outlineItems is not { Count: > 0 } items) return;
        var header = items.OfType<OutlineHeader>().FirstOrDefault(h => h.Category == category);
        if (header == null) return;
        try
        {
            _outlineList.ScrollIntoView(items[^1]);
            _outlineList.UpdateLayout();
            _outlineList.ScrollIntoView(header);
            _outlineList.UpdateLayout();
        }
        catch (Exception) { /* the list is not realised yet; the tab switch scrolls when it is */ }
    }

    static OutlineRow MakeRow(EditorSession session, Directive directive, TypeRequirements? requirements)
    {
        var spec = session.Schema.Token(directive.Name);
        bool recognized = spec != null && spec.Recognized;
        string label = recognized && spec!.Label.Length > 0 ? spec.Label : directive.Name;
        string summary = Summarize(directive);
        bool error = session.Problems.Any(p => p.Level == ProblemLevel.Error
            && string.Equals(p.Token, directive.Name, StringComparison.OrdinalIgnoreCase));
        bool required = requirements != null && requirements.Required.Any(x => string.Equals(x, directive.UpperName, StringComparison.OrdinalIgnoreCase));
        bool typical = requirements != null && requirements.Typical.Any(x => string.Equals(x, directive.UpperName, StringComparison.OrdinalIgnoreCase));
        return new OutlineRow(directive, label, summary, recognized, error, required, typical);
    }

    static bool Matches(Directive directive, TokenSpec? spec, string query)
    {
        if (query.Length == 0) return true;
        if (directive.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (spec is { Label: { Length: > 0 } } && spec.Label.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        return directive.Args.Any(a => a.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    static string Summarize(Directive directive)
    {
        string args = string.Join(" ", directive.Args);
        if (directive.Block.Count > 0)
            return args.Length > 0 ? $"{args} · {directive.Block.Count} rows" : $"{directive.Block.Count} rows";
        return args;
    }

    /// <summary>A category row: the launcher's collapsible-section band across the whole row
    /// (UI-R13a-D). The window's ListBoxItem style stretches the row's content, so the band spans it.</summary>
    static Control BuildHeader(OutlineHeader header) => new Border
    {
        Background = EditorTheme.SectionHeader,
        Margin = new Thickness(0, 4, 0, 2),
        Padding = new Thickness(6, 3),
        Child = new TextBlock
        {
            Text = header.Label,
            FontWeight = FontWeight.SemiBold,
            FontSize = 13,
            Foreground = EditorTheme.TextStrong,
            TextWrapping = TextWrapping.Wrap,
        },
    };

    static Control BuildRow(OutlineRow row)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var spans = new List<(TextBlock Block, IBrush Resting)>();
        void Add(string text, IBrush resting)
        {
            var block = Span(text, resting);
            spans.Add((block, resting));
            panel.Children.Add(block);
        }
        if (row.Required) Add("★ ", EditorTheme.Accent);
        else if (row.Typical) Add("· ", EditorTheme.TextMuted);
        Add(row.Label, row.Recognized ? EditorTheme.Text : EditorTheme.TextFaint);
        if (row.Summary.Length > 0) Add("  " + row.Summary, EditorTheme.TextMuted);
        if (row.Error) Add(" ✖", EditorTheme.Accent);
        TrackSelection(panel, spans);
        return panel;
    }

    /// <summary>Keeps a row readable once it is selected: the row's dark
    /// <see cref="EditorTheme.TabSelected"/> band would swallow the resting cream-on-dark colours, so
    /// every span switches to <see cref="EditorTheme.TabSelectedText"/> while its container is
    /// selected and back to its own colour afterwards (UI-R13a-D).</summary>
    static void TrackSelection(StackPanel panel, List<(TextBlock Block, IBrush Resting)> spans)
    {
        ListBoxItem? tracked = null;

        void Apply(bool selected)
        {
            foreach (var (block, resting) in spans)
                block.Foreground = selected ? EditorTheme.TabSelectedText : resting;
        }

        void OnItemPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == ListBoxItem.IsSelectedProperty) Apply(tracked?.IsSelected == true);
        }

        panel.AttachedToVisualTree += (_, _) =>
        {
            tracked = panel.GetVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
            if (tracked != null) tracked.PropertyChanged += OnItemPropertyChanged;
            Apply(tracked?.IsSelected == true);
        };
        panel.DetachedFromVisualTree += (_, _) =>
        {
            if (tracked != null) tracked.PropertyChanged -= OnItemPropertyChanged;
            tracked = null;
        };
    }

    static TextBlock Span(string text, IBrush? foreground = null)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 13,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (foreground != null) block.Foreground = foreground;
        return block;
    }

    void RemoveSelected()
    {
        if (_session is not { Selected: { } selected }) return;
        _session.Apply(_session.Document.Remove(selected), "Remove " + selected.Name);
    }

    /// <summary>The tokens the add picker offers, ranked Required-absent, Typical-absent, then the
    /// rest alphabetically; non-repeatable tokens already present are hidden.</summary>
    public IReadOnlyList<TokenSpec> AddableTokens()
    {
        if (_session is not { } session) return Array.Empty<TokenSpec>();
        string? type = session.Document.Directives.FirstOrDefault(d => BuildingSchema.IsTypeToken(d.Name))?.UpperName;
        var requirements = type != null && session.Schema.Requirements.TryGetValue(type, out var r) ? r : null;
        var present = session.Document.Directives.Select(d => d.UpperName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidates = new List<TokenSpec>();
        foreach (var (name, spec) in session.Schema.Tokens)
        {
            if (!spec.Recognized) continue;
            if (BuildingSchema.IsTypeToken(name) || BuildingSchema.IsSubtypeToken(name) || BuildingSchema.IsCategoryToken(name)) continue;
            if (!spec.Repeatable && present.Contains(name)) continue;
            candidates.Add(spec);
        }
        return candidates
            .OrderBy(s => requirements != null && requirements.Required.Any(x => string.Equals(x, s.Token, StringComparison.OrdinalIgnoreCase)) ? 0
                : requirements != null && requirements.Typical.Any(x => string.Equals(x, s.Token, StringComparison.OrdinalIgnoreCase)) ? 1 : 2)
            .ThenBy(s => s.Token, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Inserts a new default directive for the token at its category's insertion index and
    /// selects it. The add picker's "choose" action.</summary>
    public Directive AddDirective(string token)
    {
        var session = _session ?? throw new InvalidOperationException("No building is loaded.");
        var spec = session.Schema.Token(token) ?? throw new InvalidOperationException($"Unknown token {token}.");
        int at = session.Document.InsertionIndex(session.Schema.CategoryOf(spec.Token, session.Mode), session.Mode);
        var next = session.Document.Insert(at, DirectiveValues.Default(spec, session.Schema, session.NodeNames));
        session.Apply(next, "Add " + spec.Token);
        var added = next.Directives
            .Where(d => d.UpperName == spec.Token.ToUpperInvariant())
            .OrderBy(d => Math.Abs(d.Line - at))
            .First();
        session.Selected = added;
        return added;
    }

    async void ShowPicker()
    {
        if (_session is not { } session) return;
        var tokens = AddableTokens();
        var window = new Window
        {
            Title = "Add directive",
            Width = 460,
            Height = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        EditorTheme.Apply(window);
        var search = new TextBox { Watermark = "Search tokens", FontSize = 12, Margin = new Thickness(12, 10, 12, 6) };
        var list = new ListBox
        {
            Background = EditorTheme.Panel,
            BorderBrush = EditorTheme.PanelBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(12, 0, 12, 6),
        };
        list.ItemTemplate = new FuncDataTemplate<TokenSpec>((spec, _) => spec is null ? new TextBlock() : BuildPickerRow(spec));
        void Filter()
        {
            string query = search.Text?.Trim() ?? "";
            list.ItemsSource = tokens.Where(t =>
                t.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                || t.Token.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        search.TextChanged += (_, _) => Filter();
        Filter();

        var add = EditorControls.PrimaryButton("Add", () =>
        {
            if (list.SelectedItem is TokenSpec spec) { AddDirective(spec.Token); window.Close(); }
        });
        var cancel = EditorControls.Button("Cancel", () => window.Close());
        var buttons = EditorControls.Horizontal(add, cancel);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(12, 0, 12, 10);

        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        Grid.SetRow(search, 0);
        Grid.SetRow(list, 1);
        Grid.SetRow(buttons, 2);
        panel.Children.Add(search);
        panel.Children.Add(list);
        panel.Children.Add(buttons);
        EditorControls.Restyle(panel);
        window.Content = panel;
        await window.ShowDialog(this);
    }

    static Control BuildPickerRow(TokenSpec spec)
    {
        var panel = new StackPanel();
        var first = new StackPanel { Orientation = Orientation.Horizontal };
        first.Children.Add(new TextBlock
        {
            Text = spec.Label.Length > 0 ? spec.Label : spec.Token,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
        });
        first.Children.Add(new TextBlock { Text = "  " + spec.Token, FontSize = 12, Foreground = EditorTheme.TextMuted });
        panel.Children.Add(first);
        if (spec.Description is { Length: > 0 } description)
            panel.Children.Add(new TextBlock
            {
                Text = description,
                FontSize = 12,
                Foreground = EditorTheme.TextFaint,
                TextWrapping = TextWrapping.Wrap,
            });
        return panel;
    }
}
