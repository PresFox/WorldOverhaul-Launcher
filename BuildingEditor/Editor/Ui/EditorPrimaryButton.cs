using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>The blue editor action shared by the road viewport and catalogue texture pickers.</summary>
public sealed class EditorPrimaryButton : Button
{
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
            var border = Brush.Parse(editing ? "#F07B7B" : "#66B9F6");
            Selector Action(Selector? s)
            {
                var button = s.OfType<Button>().Class("editorPrimary");
                return editing ? button.Class("editing") : button;
            }
            Styles.Add(new Style(Action) { Setters = {
                new Setter(BackgroundProperty, Brush.Parse(editing ? "#B83232" : "#0078D4")),
                new Setter(BorderBrushProperty, border),
                new Setter(ForegroundProperty, Brushes.White)
            } });
            foreach (var (state, color) in new[] {
                (":pointerover", editing ? "#D84040" : "#168DE8"),
                (":pressed", editing ? "#912626" : "#005A9E") })
                Styles.Add(new Style(s => Action(s).Class(state).Template()
                    .OfType<ContentPresenter>().Name("PART_ContentPresenter")) { Setters = {
                    new Setter(ContentPresenter.BackgroundProperty, Brush.Parse(color)),
                    new Setter(ContentPresenter.BorderBrushProperty, border)
                } });
        }
        Styles.Add(new Style(s => s.OfType<Button>().Class("editorPrimary").Class(":disabled")) {
            Setters = { new Setter(OpacityProperty, .55) }
        });
    }
}
