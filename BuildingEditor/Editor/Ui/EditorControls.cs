using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// Shared building blocks for the editor's panels, copied in look and spacing from the launcher's
/// <c>RoadLayoutEditor</c> but taking callbacks instead of mutating editor state. Every colour comes
/// from <see cref="EditorTheme"/>, so the panels read like the rest of the tool in both hosts.
/// </summary>
/// <remarks>
/// The Fluent control themes resolve their per-state brushes through <c>DynamicResource</c> keys that
/// are looked up from the control outwards, so shadowing a key in a control's own
/// <see cref="Control.Resources"/> (a single button) or in a card's (a whole subtree) wins over the
/// theme's grey defaults — the case a plain <c>Background</c>/<c>Foreground</c> cannot reach, since
/// the hover / pressed / selected states are set on the template's inner presenter.
/// <see cref="OverlayTheme"/> uses the same technique on the floating cards over the 3D view; the
/// overlay's own toggles therefore keep working, because <see cref="Toggle"/> deliberately shadows
/// nothing (a control's own resources would beat the overlay card's).
/// </remarks>
internal static class EditorControls
{
    public static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = EditorTheme.Text,
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Caption(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Foreground = EditorTheme.TextMuted,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>The launcher's standard button (RoadLayoutEditor.Button), with its hover and pressed
    /// states.</summary>
    public static Button Button(string text, Action onClick) =>
        Styled(text, onClick, EditorTheme.Button, EditorTheme.ButtonHover, EditorTheme.ButtonPressed,
            EditorTheme.ButtonText, EditorTheme.ButtonBorder);

    /// <summary>The accent button (the launcher's PLAY / Create new / Save): the action a panel or a
    /// dialog is there for.</summary>
    public static Button PrimaryButton(string text, Action onClick) =>
        Styled(text, onClick, EditorTheme.Accent, EditorTheme.AccentHover, EditorTheme.Accent,
            EditorTheme.AccentText, EditorTheme.Accent);

    /// <summary>The dark button (the launcher's Edit / + Add lane): a panel's main action.</summary>
    public static Button DarkButton(string text, Action onClick) =>
        Styled(text, onClick, EditorTheme.Dark, EditorTheme.DarkHover, EditorTheme.Dark,
            EditorTheme.DarkText, EditorTheme.Dark);

    /// <summary>The danger button (the launcher's Remove): a destructive action.</summary>
    public static Button DangerButton(string text, Action onClick) =>
        Styled(text, onClick, EditorTheme.Danger, EditorTheme.DangerHover, EditorTheme.Danger,
            EditorTheme.DangerText, EditorTheme.DangerBorder);

    static Button Styled(string text, Action onClick, IBrush background, IBrush hover, IBrush pressed,
        IBrush foreground, IBrush border)
    {
        var button = new Button
        {
            Content = text,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(9, 5),
            CornerRadius = new CornerRadius(2),
            Background = background,
            Foreground = foreground,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            MinHeight = 29,
        };
        Paint(button, background, hover, pressed, foreground, border);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Shadows the four Fluent <c>Button*</c> states in the button's own resources, so the
    /// launcher's colours survive hover, press and disable. Disabled keeps the same colours at 45 %
    /// alpha instead of the theme's grey.</summary>
    public static void Paint(Button button, IBrush background, IBrush hover, IBrush pressed,
        IBrush foreground, IBrush border)
    {
        var resources = button.Resources;
        void State(string suffix, IBrush fill, IBrush text, IBrush stroke)
        {
            resources["ButtonBackground" + suffix] = fill;
            resources["ButtonForeground" + suffix] = text;
            resources["ButtonBorderBrush" + suffix] = stroke;
        }
        State("", background, foreground, border);
        State("PointerOver", hover, foreground, border);
        State("Pressed", pressed, foreground, border);
        State("Disabled", EditorTheme.Fade(background, 0.45), EditorTheme.Fade(foreground, 0.45),
            EditorTheme.Fade(border, 0.45));
    }

    /// <summary>A plain toggle button. It shadows nothing, so the floating overlay cards can impose
    /// their own scheme on it (see the remarks on this class).</summary>
    public static ToggleButton Toggle(string text, bool initial, Action<bool> onChanged)
    {
        var toggle = new ToggleButton
        {
            Content = text,
            IsChecked = initial,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(9, 5),
            MinHeight = 29,
            VerticalAlignment = VerticalAlignment.Center,
        };
        toggle.IsCheckedChanged += (_, _) => onChanged(toggle.IsChecked == true);
        return toggle;
    }

    /// <summary>The launcher's choice toggle (InfrastructureEditorPage / RoadLayoutEditor): a
    /// full-width option that is dark while chosen and cream while not.</summary>
    public static ToggleButton ChoiceToggle(string text, bool initial, Action<bool> onChanged)
    {
        var toggle = new ToggleButton
        {
            Content = text,
            IsChecked = initial,
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(9, 5),
            CornerRadius = new CornerRadius(EditorTheme.CardRadius),
            BorderThickness = new Thickness(1),
            MinHeight = 29,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        PaintChoice(toggle);
        toggle.IsCheckedChanged += (_, _) => onChanged(toggle.IsChecked == true);
        return toggle;
    }

    /// <summary>Shadows the eight Fluent <c>ToggleButton*</c> states with the launcher's choice
    /// colours. Nothing is set locally, so the checked states reach the template's presenter.</summary>
    public static void PaintChoice(ToggleButton toggle)
    {
        var resources = toggle.Resources;
        void State(string suffix, IBrush fill, IBrush text, IBrush stroke)
        {
            resources["ToggleButtonBackground" + suffix] = fill;
            resources["ToggleButtonForeground" + suffix] = text;
            resources["ToggleButtonBorderBrush" + suffix] = stroke;
        }
        State("", EditorTheme.Choice, EditorTheme.ChoiceText, EditorTheme.ChoiceBorder);
        State("PointerOver", EditorTheme.ChoiceHover, EditorTheme.ChoiceText, EditorTheme.ChoiceBorder);
        State("Pressed", EditorTheme.ChoiceHover, EditorTheme.ChoiceText, EditorTheme.ChoiceBorder);
        State("Disabled", EditorTheme.Fade(EditorTheme.Choice, 0.45), EditorTheme.Fade(EditorTheme.ChoiceText, 0.45),
            EditorTheme.Fade(EditorTheme.ChoiceBorder, 0.45));
        State("Checked", EditorTheme.Dark, EditorTheme.DarkText, EditorTheme.Dark);
        State("CheckedPointerOver", EditorTheme.DarkHover, EditorTheme.DarkText, EditorTheme.Dark);
        State("CheckedPressed", EditorTheme.Dark, EditorTheme.DarkText, EditorTheme.Dark);
        State("CheckedDisabled", EditorTheme.Fade(EditorTheme.Dark, 0.45), EditorTheme.Fade(EditorTheme.DarkText, 0.45),
            EditorTheme.Fade(EditorTheme.Dark, 0.45));
    }

    /// <summary>The launcher's titled card: a dark title bar over a cream body.</summary>
    public static Border Card(Control content, string? title = null)
    {
        var body = new StackPanel();
        if (title != null)
        {
            body.Children.Add(new Border
            {
                Background = EditorTheme.Dark,
                Padding = new Thickness(9, 5),
                Child = new TextBlock
                {
                    Text = title,
                    Foreground = EditorTheme.DarkText,
                    FontSize = 12,
                    FontWeight = FontWeight.SemiBold,
                },
            });
        }
        body.Children.Add(new Border { Padding = new Thickness(EditorTheme.CardPadding), Child = content });
        var card = new Border
        {
            Child = body,
            VerticalAlignment = VerticalAlignment.Top,
            Background = EditorTheme.Panel,
            BorderBrush = EditorTheme.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(EditorTheme.CardRadius),
            ClipToBounds = true,
        };
        Restyle(card);
        return card;
    }

    /// <summary>The untitled card the side panel's mode panels and the Problems dock sit in: the
    /// launcher's <c>Border.panel</c> at the panel's own padding, stretched to fill its row.</summary>
    public static Border PanelCard(Control content)
    {
        var card = new Border
        {
            Child = content,
            Background = EditorTheme.Panel,
            BorderBrush = EditorTheme.PanelBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(EditorTheme.CardRadius),
            Padding = new Thickness(EditorTheme.CardPadding),
            ClipToBounds = true,
        };
        Restyle(card);
        return card;
    }

    public static StackPanel Horizontal(params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Vertical(params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Spacing = 6 };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static Slider Number(double min, double max, double value, Action<double> onChanged)
    {
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            VerticalAlignment = VerticalAlignment.Center,
        };
        slider.ValueChanged += (_, e) => onChanged(e.NewValue);
        return slider;
    }

    /// <summary>
    /// Gives every input in <paramref name="control"/>'s subtree the launcher's look: a cream field on
    /// a 1 px <see cref="EditorTheme.InputBorder"/> that turns <see cref="EditorTheme.InputFocus"/>
    /// while focused, and list rows that band on hover and go dark while selected. The keys live in
    /// this control's resources, so every TextBox, ComboBox, NumericUpDown, CheckBox, ListBox and
    /// ListBoxItem below it picks them up — including the states a local property cannot reach.
    /// </summary>
    public static void Restyle(Control control)
    {
        var r = control.Resources;

        // TextBox (and the ButtonSpinner a NumericUpDown wraps, which reads the same keys).
        void Text(string suffix, IBrush fill, IBrush stroke, IBrush text)
        {
            r["TextControlBackground" + suffix] = fill;
            r["TextControlBorderBrush" + suffix] = stroke;
            r["TextControlForeground" + suffix] = text;
            r["TextControlPlaceholderForeground" + suffix] = EditorTheme.TextMuted;
        }
        Text("", EditorTheme.Input, EditorTheme.InputBorder, EditorTheme.Text);
        Text("PointerOver", EditorTheme.Input, EditorTheme.InputBorder, EditorTheme.Text);
        Text("Focused", EditorTheme.Input, EditorTheme.InputFocus, EditorTheme.Text);
        Text("Disabled", EditorTheme.Fade(EditorTheme.Input, 0.45), EditorTheme.Fade(EditorTheme.InputBorder, 0.45),
            EditorTheme.Fade(EditorTheme.Text, 0.45));
        r["TextControlSelectionHighlightColor"] = EditorTheme.Fade(EditorTheme.Accent, 0.35);
        r["TextControlButtonForeground"] = EditorTheme.TextMuted;
        r["TextControlButtonForegroundPointerOver"] = EditorTheme.DangerText;
        r["TextControlButtonBackground"] = Brushes.Transparent;
        r["TextControlButtonBackgroundPointerOver"] = EditorTheme.ButtonHover;

        // ComboBox: the closed control plus its drop-down surface.
        void Combo(string suffix, IBrush fill, IBrush stroke, IBrush text)
        {
            r["ComboBoxBackground" + suffix] = fill;
            r["ComboBoxBorderBrush" + suffix] = stroke;
            r["ComboBoxForeground" + suffix] = text;
            r["ComboBoxDropDownGlyphForeground" + suffix] = text;
            r["ComboBoxPlaceHolderForeground" + suffix] = EditorTheme.TextMuted;
        }
        Combo("", EditorTheme.Input, EditorTheme.InputBorder, EditorTheme.Text);
        Combo("PointerOver", EditorTheme.Input, EditorTheme.InputBorder, EditorTheme.Text);
        Combo("Pressed", EditorTheme.Input, EditorTheme.InputFocus, EditorTheme.Text);
        Combo("Focused", EditorTheme.Input, EditorTheme.InputFocus, EditorTheme.Text);
        Combo("Disabled", EditorTheme.Fade(EditorTheme.Input, 0.45), EditorTheme.Fade(EditorTheme.InputBorder, 0.45),
            EditorTheme.Fade(EditorTheme.Text, 0.45));
        r["ComboBoxDropDownBackground"] = EditorTheme.Panel;
        r["ComboBoxDropDownBorderBrush"] = EditorTheme.PanelBorder;
        r["ComboBoxDropDownForeground"] = EditorTheme.Text;
        r["ComboBoxItemBackgroundPointerOver"] = EditorTheme.ButtonHover;
        r["ComboBoxItemBackgroundSelected"] = EditorTheme.TabSelected;
        r["ComboBoxItemBackgroundSelectedPointerOver"] = EditorTheme.TabSelected;
        r["ComboBoxItemForegroundSelected"] = EditorTheme.TabSelectedText;
        r["ComboBoxItemForegroundSelectedPointerOver"] = EditorTheme.TabSelectedText;

        // NumericUpDown's spinner buttons (no NumericUpDown in the editor today; kept so a panel that
        // gains one matches the launcher's road fields).
        foreach (var (suffix, fill) in new (string, IBrush)[]
        {
            ("", EditorTheme.Button), ("PointerOver", EditorTheme.ButtonHover), ("Pressed", EditorTheme.ButtonPressed),
        })
        {
            r["ButtonSpinnerButtonBackground" + suffix] = fill;
            r["ButtonSpinnerButtonForeground" + suffix] = EditorTheme.ButtonText;
            r["NumericUpDownBackground" + suffix] = EditorTheme.Input;
            r["NumericUpDownBorderBrush" + suffix] = EditorTheme.InputBorder;
        }

        // CheckBox: the box takes the dark fill while checked, the label stays readable on cream.
        void Check(string suffix, IBrush fill, IBrush stroke)
        {
            r["CheckBoxCheckBackgroundFill" + suffix] = fill;
            r["CheckBoxCheckBackgroundStroke" + suffix] = stroke;
        }
        Check("Unchecked", EditorTheme.Input, EditorTheme.InputBorder);
        Check("UncheckedPointerOver", EditorTheme.ButtonHover, EditorTheme.InputBorder);
        Check("UncheckedPressed", EditorTheme.ButtonPressed, EditorTheme.InputBorder);
        Check("UncheckedDisabled", EditorTheme.Fade(EditorTheme.Input, 0.45), EditorTheme.Fade(EditorTheme.InputBorder, 0.45));
        Check("Checked", EditorTheme.Dark, EditorTheme.Dark);
        Check("CheckedPointerOver", EditorTheme.DarkHover, EditorTheme.Dark);
        Check("CheckedPressed", EditorTheme.Dark, EditorTheme.Dark);
        Check("CheckedDisabled", EditorTheme.Fade(EditorTheme.Dark, 0.45), EditorTheme.Fade(EditorTheme.Dark, 0.45));
        foreach (string suffix in new[]
        {
            "Unchecked", "UncheckedPointerOver", "UncheckedPressed", "Checked", "CheckedPointerOver", "CheckedPressed",
        })
            r["CheckBoxForeground" + suffix] = EditorTheme.Text;
        r["CheckBoxForegroundUncheckedDisabled"] = EditorTheme.Fade(EditorTheme.Text, 0.45);
        r["CheckBoxForegroundCheckedDisabled"] = EditorTheme.Fade(EditorTheme.Text, 0.45);
        foreach (string suffix in new[] { "Checked", "CheckedPointerOver", "CheckedPressed", "CheckedDisabled" })
            r["CheckBoxCheckGlyphForeground" + suffix] = EditorTheme.DarkText;

        // ListBox and its rows: a cream list whose selected row takes the launcher's dark tab colour.
        r["ListBoxBackground"] = EditorTheme.Panel;
        r["ListBoxForeground"] = EditorTheme.Text;
        r["ListBoxBorderBrush"] = EditorTheme.PanelBorder;
        void Row(string suffix, IBrush fill, IBrush text)
        {
            r["ListBoxItemBackground" + suffix] = fill;
            r["ListBoxItemForeground" + suffix] = text;
        }
        Row("", Brushes.Transparent, EditorTheme.Text);
        Row("PointerOver", EditorTheme.ButtonHover, EditorTheme.Text);
        Row("Pressed", EditorTheme.ButtonPressed, EditorTheme.Text);
        Row("Selected", EditorTheme.TabSelected, EditorTheme.TabSelectedText);
        Row("SelectedPointerOver", EditorTheme.TabSelected, EditorTheme.TabSelectedText);
        Row("SelectedPressed", EditorTheme.TabSelected, EditorTheme.TabSelectedText);
        Row("SelectedDisabled", EditorTheme.TabSelected, EditorTheme.TabSelectedText);
        Row("Disabled", Brushes.Transparent, EditorTheme.Fade(EditorTheme.Text, 0.45));

        // The row's own padding is not a resource, so it travels as a style scoped to this subtree
        // (a row the caller pads itself — the Open dialog's — keeps its local value).
        control.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(6, 3)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(Layoutable.MinHeightProperty, 0d),
            },
        });
    }
}
