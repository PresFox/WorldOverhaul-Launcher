using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace WorldOverhaul.Injector;

/// <summary>Shows the draft's validation messages beside the controls that resolve them.</summary>
internal sealed class CatalogueCompletion
{
    readonly List<(CatalogueIssueIcon Icon, Action Refresh)> fields = [];
    internal string? FirstIssue { get; private set; }
    internal bool HasIssues => FirstIssue != null;

    internal Control Field(string label, Control content, Func<string?> issue)
    {
        var icon = new CatalogueIssueIcon(label);
        var row = new Grid { ColumnDefinitions = new("*,Auto"), HorizontalAlignment = HorizontalAlignment.Stretch };
        row.Children.Add(content);
        Grid.SetColumn(icon, 1);
        row.Children.Add(icon);

        string? existingHelp = AutomationProperties.GetHelpText(content);
        void RefreshField()
        {
            icon.ShowIssue(issue());
            content.SetCurrentValue(AutomationProperties.HelpTextProperty, icon.Issue ?? existingHelp ?? "");
        }
        var entry = (icon, (Action)RefreshField);
        fields.Add(entry);
        // Editors rebuild some role-specific controls. Drop their old validators
        // when they leave the tree and register again if a cached panel returns.
        row.DetachedFromVisualTree += (_, _) => fields.Remove(entry);
        row.AttachedToVisualTree += (_, _) => { if (!fields.Contains(entry)) fields.Add(entry); };
        return row;
    }

    internal void Refresh()
    {
        FirstIssue = null;
        foreach (var (icon, refresh) in fields)
        {
            refresh();
            if (icon.IsVisible) FirstIssue ??= icon.Issue;
        }
    }
}

internal sealed class CatalogueIssueIcon : Border
{
    internal string? Issue { get; private set; }

    internal CatalogueIssueIcon(string label)
    {
        Classes.Add("catalogueIssue");
        IsVisible = false;
        Width = Height = 18;
        Margin = new Thickness(5, 0, 0, 0);
        VerticalAlignment = VerticalAlignment.Center;
        CornerRadius = new CornerRadius(9);
        Background = Brush.Parse("#FFDA86");
        BorderBrush = Brush.Parse("#8B5816");
        BorderThickness = new Thickness(1);
        Child = new TextBlock { Text = "!", Foreground = Brush.Parse("#503009"),
            FontSize = 12, FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(this, label);
    }

    internal void ShowIssue(string? message)
    {
        message = string.IsNullOrWhiteSpace(message) ? null : message;
        if (Issue == message) return;
        Issue = message;
        ToolTip.SetTip(this, message);
        AutomationProperties.SetHelpText(this, message ?? "");
        IsVisible = message != null;
        // A hidden tab's ScrollViewer may not have created its presenter yet.
        (this.FindLogicalAncestorOfType<CatalogueEditorLayout>() ??
            this.FindAncestorOfType<CatalogueEditorLayout>())?.QueueNavigationUpdate();
    }

    internal static StackPanel Caption(string label, CatalogueIssueIcon icon) => new()
    {
        Orientation = Orientation.Horizontal,
        Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, icon }
    };
}
