using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>The road viewport's editor action. Catalogue edit buttons reuse its blue palette.</summary>
public sealed class EditorPrimaryButton : Button
{
    public static IBrush ActionBackground { get; } = Brush.Parse("#0078D4");
    public static IBrush ActionBorder { get; } = Brush.Parse("#66B9F6");
    public static IBrush ActionHover { get; } = Brush.Parse("#168DE8");
    public static IBrush ActionPressed { get; } = Brush.Parse("#005A9E");

    protected override Type StyleKeyOverride => typeof(Button);
    readonly TextBlock caption = new() {
        Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeight.SemiBold,
        VerticalAlignment = VerticalAlignment.Center
    };

    public string Caption
    {
        get => caption.Text ?? "";
        set { caption.Text = value; AutomationProperties.SetName(this, value); }
    }

    public EditorPrimaryButton(string label)
    {
        Classes.Add("editorPrimary");
        Caption = label;
        Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = {
            new TextBlock { Text = "☭", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 36,
                Foreground = Brush.Parse("#FFD65C"), VerticalAlignment = VerticalAlignment.Center },
            caption
        } };
        MinHeight = 44;
        Padding = new Thickness(16, 7);
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        HorizontalContentAlignment = HorizontalAlignment.Center;
        Cursor = new Cursor(StandardCursorType.Hand);

        foreach (bool editing in new[] { false, true })
        {
            var border = editing ? Brush.Parse("#F07B7B") : ActionBorder;
            Selector Action(Selector? s)
            {
                var button = s.OfType<Button>().Class("editorPrimary");
                return editing ? button.Class("editing") : button;
            }
            Styles.Add(new Style(Action) { Setters = {
                new Setter(BackgroundProperty, editing ? Brush.Parse("#B83232") : ActionBackground),
                new Setter(BorderBrushProperty, border),
                new Setter(ForegroundProperty, Brushes.White)
            } });
            foreach (var (state, color) in new[] {
                (":pointerover", editing ? Brush.Parse("#D84040") : ActionHover),
                (":pressed", editing ? Brush.Parse("#912626") : ActionPressed) })
                Styles.Add(new Style(s => Action(s).Class(state).Template()
                    .OfType<ContentPresenter>().Name("PART_ContentPresenter")) { Setters = {
                    new Setter(ContentPresenter.BackgroundProperty, color),
                    new Setter(ContentPresenter.BorderBrushProperty, border)
                } });
        }
        Styles.Add(new Style(s => s.OfType<Button>().Class("editorPrimary").Class(":disabled")) {
            Setters = { new Setter(OpacityProperty, .55) }
        });
    }
}
