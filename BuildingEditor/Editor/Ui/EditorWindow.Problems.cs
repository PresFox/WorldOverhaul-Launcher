using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    TextBlock _problemsHeader = null!;
    ListBox _problemsList = null!;
    StackPanel _problemsBadge = null!;
    TextBlock _problemsCount = null!;

    /// <summary>The warning badge beside Save: a warning glyph with the number of problems (the
    /// user's request of 2026-09-24: "Add a warning icon with a number (4) for problems next to the
    /// save button", after the Problems dock was removed). Hidden while there are no problems.</summary>
    Control BuildProblemsBadge()
    {
        var glyph = new TextBlock
        {
            Name = "ProblemsGlyph",
            Text = "⚠",
            FontSize = 18,
            Foreground = EditorTheme.WarningGlyph,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _problemsCount = new TextBlock
        {
            Name = "ProblemsCount",
            Text = "0",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = EditorTheme.BandTextBright,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _problemsBadge = EditorControls.Horizontal(glyph, _problemsCount);
        _problemsBadge.Name = "ProblemsBadge";
        _problemsBadge.Spacing = 4;
        _problemsBadge.Margin = new Thickness(0, 0, 14, 0);
        _problemsBadge.VerticalAlignment = VerticalAlignment.Center;
        _problemsBadge.IsVisible = false;
        return _problemsBadge;
    }

    /// <summary>The former Problems dock (a header over the list); no longer placed on the side panel
    /// since 2026-09-24, kept for when the user wants the list back.</summary>
    Control BuildProblemsTab()
    {
        _problemsHeader = new TextBlock
        {
            Name = "ProblemsHeader",
            Text = "Problems",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = EditorTheme.TextStrong,
            Margin = new Thickness(0, 0, 0, 4),
        };
        _problemsList = new ListBox
        {
            Name = "ProblemsList",
            Background = EditorTheme.Panel,
            BorderThickness = new Thickness(0),
        };
        // An error row sits in the launcher's warning box; a warning reads as plain text on the card
        // and an info line stays muted (UI-R13a-F).
        _problemsList.ItemTemplate = new FuncDataTemplate<Problem>((problem, _) =>
        {
            if (problem is null) return new TextBlock();
            var row = new TextBlock
            {
                Text = $"{Glyph(problem.Level)} {LineLabel(problem.Line)}: {problem.Message}",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = problem.Level switch
                {
                    ProblemLevel.Error => EditorTheme.DangerText,
                    ProblemLevel.Warning => EditorTheme.Text,
                    _ => EditorTheme.TextMuted,
                },
            };
            if (problem.Level != ProblemLevel.Error) return row;
            return new Border
            {
                Background = EditorTheme.Warning,
                BorderBrush = EditorTheme.WarningBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(5, 2),
                Child = row,
            };
        });
        _problemsList.SelectionChanged += (_, _) => OnProblemSelected();

        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(_problemsHeader, 0);
        Grid.SetRow(_problemsList, 1);
        panel.Children.Add(_problemsHeader);
        panel.Children.Add(_problemsList);
        return panel;
    }

    void OnProblemSelected()
    {
        if (_session == null || _problemsList.SelectedItem is not Problem problem) return;
        var directive = problem.Line >= 0 ? _session.Document.At(problem.Line) : null;
        _session.Selected = directive;
        if (directive != null) MoveTextCaretTo(directive.Line);
    }

    static string LineLabel(int line) => line < 0 ? "file" : $"L{line + 1}";

    void RefreshProblems()
    {
        if (_session is not { } session) return;
        int Level(ProblemLevel level) => level switch { ProblemLevel.Error => 0, ProblemLevel.Warning => 1, _ => 2 };
        var problems = session.Problems.OrderBy(p => Level(p.Level)).ThenBy(p => p.Line).ToList();
        if (_problemsList != null)
        {
            _problemsList.ItemsSource = problems;
            _problemsHeader.Text = $"Problems ({problems.Count})";
        }
        if (_problemsBadge != null)
        {
            _problemsCount.Text = problems.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _problemsBadge.IsVisible = problems.Count > 0;
        }
    }

    static string Glyph(ProblemLevel level) => level switch
    {
        ProblemLevel.Error => "✖",
        ProblemLevel.Warning => "⚠",
        _ => "ℹ",
    };
}
