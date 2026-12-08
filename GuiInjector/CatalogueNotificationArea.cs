using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

internal sealed class CatalogueNotificationArea : Border
{
    sealed record Appearance(string Label, IBrush Tint, IBrush Edge, IBrush Ink, Geometry Symbol);
    static readonly Appearance Good = new("Success", Brush.Parse("#E8F2E8"), Brush.Parse("#8EAE94"), Brush.Parse("#275237"),
        Geometry.Parse("M2 8 L6 12 L14 3 L16 5 L6 16 L0 10 Z"));
    static readonly Appearance Caution = new("Warning", Brush.Parse("#FBF0D8"), Brush.Parse("#C6A15D"), Brush.Parse("#684700"),
        Geometry.Parse("F0 M12 1 L24 23 H0 Z M11 8 H13 V16 H11 Z M11 18 H13 V20 H11 Z"));
    static readonly Appearance Failure = new("Error", Brush.Parse("#F8E8E3"), Brush.Parse("#C58F81"), Brush.Parse("#812F27"),
        Geometry.Parse("M3 1 L8 6 L13 1 L15 3 L10 8 L15 13 L13 15 L8 10 L3 15 L1 13 L6 8 L1 3 Z"));

    readonly PathIcon icon = new() { Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 2, 0, 0) };
    readonly TextBlock severity = new() { Name = "CatalogueNotificationSeverity", FontSize = 14, FontWeight = FontWeight.SemiBold };
    readonly TextBlock message = new() { Name = "CatalogueNotificationMessage", FontSize = 14, TextWrapping = TextWrapping.Wrap };
    (Appearance Style, string Text)? action, displayed;
    string? validationWarning, previewError;

    internal CatalogueNotificationArea()
    {
        Name = "CatalogueNotifications";
        IsVisible = false;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(10, 7);
        var row = new Grid { ColumnDefinitions = new("Auto,Auto,*"), ColumnSpacing = 8 };
        row.Children.Add(icon);
        Grid.SetColumn(severity, 1); row.Children.Add(severity);
        Grid.SetColumn(message, 2); row.Children.Add(message);
        Child = row;
        // The live region announces the whole sentence, including its severity.
        foreach (var child in row.Children) AutomationProperties.SetAccessibilityView(child, AccessibilityView.Raw);
    }

    internal void Success(string text) => SetAction(Good, text);
    internal void Warning(string text) => SetAction(Caution, text);
    internal void Error(string text) => SetAction(Failure, text);
    internal void Clear() { action = null; Refresh(); }

    internal void SetValidationWarning(string? text)
    {
        text = Nonempty(text);
        if (validationWarning == text) return;
        validationWarning = text;
        if (text != null && action?.Style == Good) action = null;
        Refresh();
    }

    internal void SetPreviewError(string? text)
    {
        previewError = Nonempty(text);
        Refresh();
    }

    static string? Nonempty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    void SetAction(Appearance style, string text)
    {
        action = Nonempty(text) is {} detail ? (style, detail) : null;
        Refresh();
    }

    void Refresh()
    {
        var next = action;
        if (previewError != null && action?.Style != Failure) next = (Failure, previewError);
        else if (next == null && validationWarning != null) next = (Caution, validationWarning);
        if (next == displayed) return;
        displayed = next;
        if (next is not {} notice)
        {
            IsVisible = false;
            message.Text = severity.Text = "";
            AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Off);
            AutomationProperties.SetName(this, "");
            return;
        }
        var (style, text) = notice;
        Background = style.Tint;
        BorderBrush = style.Edge;
        icon.Foreground = severity.Foreground = message.Foreground = style.Ink;
        icon.Data = style.Symbol;
        severity.Text = style.Label;
        message.Text = text;
        AutomationProperties.SetLiveSetting(this, style == Failure ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        IsVisible = true;
        AutomationProperties.SetName(this, style.Label + ". " + text);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new StatusPeer(this);
    sealed class StatusPeer(CatalogueNotificationArea owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.StatusBar;
    }
}
