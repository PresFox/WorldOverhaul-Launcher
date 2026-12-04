using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The overlay colour scheme for the two floating cards over the 3D view, restyled to the
/// launcher's beige-and-dark-red look (UI-R13b, 2026-09-23: "make the overall look of the
/// buildingeditor match the worldoverhaul gui"). The card itself keeps
/// <see cref="EditorTheme.OverlayCard"/> (the launcher's dark band at 90 % — unchanged since
/// UI-R13); its controls now read with the launcher's own button, input and accent tokens instead
/// of the old translucent-white-on-black scheme. The Fluent control themes resolve their state
/// brushes through <c>DynamicResource</c> keys, so shadowing those keys in the card's own
/// <see cref="Control.Resources"/> wins over the theme's light-grey defaults for the whole card
/// subtree — the disabled Underground toggle included, which is the case a plain
/// <c>Background</c>/<c>Foreground</c> on the control cannot reach. Every full-opacity colour below
/// comes from <see cref="EditorTheme"/>; only the 50 % "disabled" variants are new, since
/// EditorTheme defines no disabled tokens of its own.
/// </summary>
internal static class OverlayTheme
{
    static readonly IBrush Card = EditorTheme.OverlayCard;

    // 50 % "disabled" variants of the EditorTheme tokens used below (each hex is that token's own
    // colour with an 0x80 alpha prefix, e.g. Button #DFD8C6 -> #80DFD8C6).
    static readonly IBrush ButtonDisabledBg = Brush.Parse("#80DFD8C6");           // Button
    static readonly IBrush ButtonDisabledFg = Brush.Parse("#80353D30");          // ButtonText
    static readonly IBrush ButtonDisabledBorder = Brush.Parse("#80B4AD96");      // ButtonBorder
    static readonly IBrush AccentDisabledBg = Brush.Parse("#809C352A");          // Accent
    static readonly IBrush AccentDisabledFg = Brush.Parse("#80FFF0D6");          // AccentText
    static readonly IBrush AccentHoverDisabledStroke = Brush.Parse("#80B34334"); // AccentHover (CheckBox stroke only)
    static readonly IBrush InputDisabledBg = Brush.Parse("#80FFFCF5");           // Input
    static readonly IBrush InputDisabledBorder = Brush.Parse("#80AAA18C");       // InputBorder
    static readonly IBrush TextDisabled = Brush.Parse("#80302D26");              // Text
    static readonly IBrush BandTextBrightDisabled = Brush.Parse("#80F8EAD0");    // BandTextBright

    /// <summary>Applies the card background and the overlay control scheme to <paramref name="card"/>
    /// and every control it holds.</summary>
    public static void Apply(Border card)
    {
        card.Background = Card;
        card.CornerRadius = new CornerRadius(4);

        var r = card.Resources;

        // ToggleButton: background / foreground / border across the eight Fluent states. Unchecked
        // reads as a launcher Button; checked reads as the launcher's dark-red accent.
        void Toggle(string suffix, IBrush background, IBrush foreground, IBrush border)
        {
            r[$"ToggleButtonBackground{suffix}"] = background;
            r[$"ToggleButtonForeground{suffix}"] = foreground;
            r[$"ToggleButtonBorderBrush{suffix}"] = border;
        }
        Toggle("", EditorTheme.Button, EditorTheme.ButtonText, EditorTheme.ButtonBorder);
        Toggle("PointerOver", EditorTheme.ButtonHover, EditorTheme.ButtonText, EditorTheme.ButtonBorder);
        Toggle("Pressed", EditorTheme.ButtonPressed, EditorTheme.ButtonText, EditorTheme.ButtonBorder);
        Toggle("Disabled", ButtonDisabledBg, ButtonDisabledFg, ButtonDisabledBorder);
        Toggle("Checked", EditorTheme.Accent, EditorTheme.AccentText, EditorTheme.AccentHover);
        Toggle("CheckedPointerOver", EditorTheme.AccentHover, EditorTheme.AccentText, EditorTheme.AccentHover);
        Toggle("CheckedPressed", EditorTheme.Accent, EditorTheme.AccentText, EditorTheme.AccentHover);
        // Border stays the full-opacity AccentHover the Checked state already uses; only the fill
        // and text fade, so a checked-and-disabled toggle (e.g. Underground) still reads as "on".
        Toggle("CheckedDisabled", AccentDisabledBg, AccentDisabledFg, EditorTheme.AccentHover);

        // CheckBox: the label stays EditorTheme.BandTextBright in every enabled state (it sits on
        // the same dark card as the toggles); the box swaps between the unchecked Input fill and
        // the checked Accent fill with its AccentText glyph.
        void CheckForeground(string suffix, IBrush foreground) => r[$"CheckBoxForeground{suffix}"] = foreground;
        CheckForeground("Unchecked", EditorTheme.BandTextBright);
        CheckForeground("UncheckedPointerOver", EditorTheme.BandTextBright);
        CheckForeground("UncheckedPressed", EditorTheme.BandTextBright);
        CheckForeground("UncheckedDisabled", BandTextBrightDisabled);
        CheckForeground("Checked", EditorTheme.BandTextBright);
        CheckForeground("CheckedPointerOver", EditorTheme.BandTextBright);
        CheckForeground("CheckedPressed", EditorTheme.BandTextBright);
        CheckForeground("CheckedDisabled", BandTextBrightDisabled);

        void CheckFill(string suffix, IBrush fill, IBrush stroke)
        {
            r[$"CheckBoxCheckBackgroundFill{suffix}"] = fill;
            r[$"CheckBoxCheckBackgroundStroke{suffix}"] = stroke;
        }
        CheckFill("Unchecked", EditorTheme.Input, EditorTheme.InputBorder);
        CheckFill("UncheckedPointerOver", EditorTheme.ButtonHover, EditorTheme.InputBorder);
        CheckFill("UncheckedPressed", EditorTheme.Input, EditorTheme.InputBorder);
        CheckFill("UncheckedDisabled", InputDisabledBg, InputDisabledBorder);
        CheckFill("Checked", EditorTheme.Accent, EditorTheme.AccentHover);
        CheckFill("CheckedPointerOver", EditorTheme.Accent, EditorTheme.AccentHover);
        CheckFill("CheckedPressed", EditorTheme.Accent, EditorTheme.AccentHover);
        CheckFill("CheckedDisabled", AccentDisabledBg, AccentHoverDisabledStroke);

        void CheckGlyph(string suffix, IBrush glyph) => r[$"CheckBoxCheckGlyphForeground{suffix}"] = glyph;
        CheckGlyph("Checked", EditorTheme.AccentText);
        CheckGlyph("CheckedPointerOver", EditorTheme.AccentText);
        CheckGlyph("CheckedPressed", EditorTheme.AccentText);
        CheckGlyph("CheckedDisabled", AccentDisabledFg);

        // ComboBox: only the closed control is restyled; the opened popup keeps the theme look.
        void Combo(string suffix, IBrush background, IBrush foreground, IBrush border, IBrush glyph)
        {
            r[$"ComboBoxBackground{suffix}"] = background;
            r[$"ComboBoxForeground{suffix}"] = foreground;
            r[$"ComboBoxBorderBrush{suffix}"] = border;
            r[$"ComboBoxDropDownGlyphForeground{suffix}"] = glyph;
        }
        Combo("", EditorTheme.Input, EditorTheme.Text, EditorTheme.InputBorder, EditorTheme.Text);
        Combo("PointerOver", EditorTheme.ButtonHover, EditorTheme.Text, EditorTheme.InputBorder, EditorTheme.Text);
        Combo("Pressed", EditorTheme.ButtonPressed, EditorTheme.Text, EditorTheme.InputBorder, EditorTheme.Text);
        Combo("Disabled", InputDisabledBg, TextDisabled, InputDisabledBorder, TextDisabled);

        // Slider: shadow the same keys the launcher shadows for its own cost slider so the Cut
        // slider's thumb and filled track show the red accent instead of the Fluent theme's blue.
        r["SliderThumbBackground"] = EditorTheme.Accent;
        r["SliderThumbBackgroundPointerOver"] = EditorTheme.Accent;
        r["SliderThumbBackgroundPressed"] = EditorTheme.Accent;
        r["SliderTrackValueFill"] = EditorTheme.Accent;
        r["SliderTrackValueFillPointerOver"] = EditorTheme.Accent;
        r["SliderTrackValueFillPressed"] = EditorTheme.Accent;
        r["SystemAccentColor"] = EditorTheme.AccentColor;
        r["SystemAccentColorDark1"] = EditorTheme.AccentColor;
        r["SystemAccentColorLight1"] = EditorTheme.AccentColor;
    }
}
