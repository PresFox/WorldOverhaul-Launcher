using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The launcher's design tokens, copied from <c>WorldOverhaul\src\GuiInjector</c> (InjectorApp.axaml,
/// MainWindow.cs, InfrastructurePage.cs, InfrastructureEditorPage.cs, RoadLayoutEditor.cs,
/// WorkshopPage.cs) so the editor reads like the rest of the tool in both hosts, standalone and
/// inside the launcher (UI-R13, the user's request of 2026-09-23: "make the overall look of the
/// buildingeditor match the worldoverhaul gui"). Every value is the launcher's own unless marked
/// "derived"; pick the nearest token instead of inventing a colour. The names are a contract
/// shared by the UI-R13a and UI-R13b briefs: members may be added, never renamed or removed.
/// </summary>
/// <remarks>Public rather than internal only so the App assembly's <c>EditorApp.Initialize</c> can
/// add <see cref="AppStyles"/>; the two projects are separate assemblies and there is no
/// <c>InternalsVisibleTo</c>. No member was renamed or removed for it (UI-R13a).</remarks>
public static class EditorTheme
{
    // Shell: the window, its text and the dark band (the launcher's sidebar colours).
    public static readonly IBrush WindowBackground = Brush.Parse("#EFE8D8");   // Window style
    public static readonly IBrush Text = Brush.Parse("#302D26");               // Window foreground
    public static readonly IBrush TextStrong = Brush.Parse("#302C23");         // card info lines, unselected tab text
    public static readonly IBrush TextMuted = Brush.Parse("#706855");          // TextBlock.muted, captions
    public static readonly IBrush Band = Brush.Parse("#272B28");               // sidebar background
    public static readonly IBrush BandText = Brush.Parse("#C4C7BC");           // Button.nav foreground
    public static readonly IBrush BandTextBright = Brush.Parse("#F8EAD0");     // nav hover / selected foreground
    public static readonly IBrush BandHover = Brush.Parse("#393E37");          // nav hover background
    public static readonly IBrush BandSelected = Brush.Parse("#45473C");       // nav selected background
    public static readonly IBrush BandMuted = Brush.Parse("#ACAFA3");          // sidebar foot text
    public static readonly IBrush BandFaint = Brush.Parse("#BFC0B3");          // sidebar status text
    public static readonly IBrush Gold = Brush.Parse("#C8AA70");               // selected nav left bar (3 px)
    public static readonly IBrush HeroText = Brush.Parse("#FFF2D4");           // Georgia heading on the dark hero
    public static readonly IBrush HeroLabel = Brush.Parse("#F0DAB3");          // small caps label on the hero
    public static readonly FontFamily BodyFont = new("Segoe UI");              // Window style, 14
    public static readonly FontFamily DisplayFont = new("Georgia");            // hero heading, 32
    public static readonly FontFamily MonoFont = new("Consolas");              // log / ini text boxes, 12
    public const double BodyFontSize = 14;

    // Panels and cards.
    public static readonly IBrush Panel = Brush.Parse("#F8F3E8");              // Border.panel, footer, cards
    public static readonly IBrush PanelBorder = Brush.Parse("#CEC4AD");        // Border.panel border, footer top line
    public static readonly IBrush CardBorder = Brush.Parse("#C9BFA4");         // RoadLayoutEditor cards, section borders
    public static readonly IBrush SectionHeader = Brush.Parse("#DFD7C0");      // collapsible section heading button
    public static readonly IBrush SectionBody = Brush.Parse("#F5EFE1");        // collapsible section body
    public static readonly IBrush Chip = Brush.Parse("#DED5BF");               // tag chips (radius 4, 8x4 padding)
    public static readonly IBrush ChipText = Brush.Parse("#393A2E");           // chip text, 12 Medium
    public static readonly IBrush Tab = Brush.Parse("#DDD3BE");                // unselected workshop tab, tab strip
    public static readonly IBrush TabBorder = Brush.Parse("#B9A984");          // tab strip / search area border
    public static readonly IBrush TabSelected = Brush.Parse("#43483C");        // selected tab, filter chips
    public static readonly IBrush TabSelectedText = Brush.Parse("#FFF4D8");    // text on TabSelected / Accent
    public static readonly IBrush Placeholder = Brush.Parse("#DED7C7");        // "No preview" box
    public static readonly IBrush RowSelected = Brush.Parse("#F6F0DF");        // selected lane card
    public static readonly IBrush RowSelectedBorder = Brush.Parse("#B49A58");
    public static readonly IBrush Row = Brush.Parse("#FFFCF5");                // unselected lane card
    public static readonly IBrush RowBorder = Brush.Parse("#D0C7B1");

    // Buttons: standard (RoadLayoutEditor.Button), dark (Edit / + Add lane / card title bars),
    // accent (PLAY, Create new, Save) and danger (Remove).
    public static readonly IBrush Button = Brush.Parse("#DFD8C6");
    public static readonly IBrush ButtonHover = Brush.Parse("#EAE1CC");        // the launcher's checkbox hover
    public static readonly IBrush ButtonPressed = Brush.Parse("#D5CDB8");      // derived
    public static readonly IBrush ButtonText = Brush.Parse("#353D30");
    public static readonly IBrush ButtonBorder = Brush.Parse("#B4AD96");
    public static readonly IBrush Dark = Brush.Parse("#454C3C");
    public static readonly IBrush DarkHover = Brush.Parse("#586050");          // derived
    public static readonly IBrush DarkText = Brush.Parse("#FFFFFF");
    public static readonly IBrush Accent = Brush.Parse("#9C352A");
    public static readonly IBrush AccentHover = Brush.Parse("#B34334");        // Button.play hover
    public static readonly IBrush AccentText = Brush.Parse("#FFF0D6");         // Button.play foreground
    public static readonly Color AccentColor = Color.Parse("#9C352A");         // SystemAccentColor for sliders
    public static readonly IBrush Danger = Brush.Parse("#F4E4DA");
    public static readonly IBrush DangerHover = Brush.Parse("#EFD6C9");        // derived
    public static readonly IBrush DangerText = Brush.Parse("#9C352A");
    public static readonly IBrush DangerBorder = Brush.Parse("#D0A293");
    public static readonly IBrush Choice = Brush.Parse("#F8F3E8");             // inactive choice toggle
    public static readonly IBrush ChoiceHover = Brush.Parse("#EAE1CC");
    public static readonly IBrush ChoiceText = Brush.Parse("#454C3C");
    public static readonly IBrush ChoiceBorder = Brush.Parse("#B4AD96");       // active choice: Dark / DarkText / Dark

    // Inputs (RoadLayoutEditor.Choice combo boxes; focus ring = the checkbox focus border).
    public static readonly IBrush Input = Brush.Parse("#FFFCF5");
    public static readonly IBrush InputBorder = Brush.Parse("#AAA18C");
    public static readonly IBrush InputFocus = Brush.Parse("#9C352A");

    // Messages.
    public static readonly IBrush Warning = Brush.Parse("#F5E2D8");            // warning box
    public static readonly IBrush WarningBorder = Brush.Parse("#C99580");
    public static readonly IBrush WarningGlyph = Brush.Parse("#E9B44C");       // the ⚠ badge on the charcoal band (2026-09-24)
    public static readonly IBrush ErrorText = Brush.Parse("#B02018");          // red warning text; #9C352A for inline errors

    // The translucent cards over the 3D view: the band colour at 90 % (derived).
    public static readonly IBrush OverlayCard = Brush.Parse("#E6272B28");

    // Derived: the same band colour at 50 % alpha — the "transparant background" the transform panel
    // over the 3D view asks for (UI-R20, the user's request of 2026-09-24). Same RGB as
    // OverlayCard (#272B28), alpha 0x80 instead of 0xE6.
    public static readonly IBrush OverlayCardTranslucent = Brush.Parse("#80272B28");

    // Derived: the faint grey of a token the schema does not know (Outline rows, Inspector header).
    public static readonly IBrush TextFaint = Brush.Parse("#9A9488");

    // Derived: the accent at 45 % alpha, for a disabled accent button (UI-R13a-A).
    public static readonly IBrush AccentDisabled = Fade(Accent, 0.45);
    public static readonly IBrush AccentTextDisabled = Fade(AccentText, 0.45);

    /// <summary>The launcher's brand assets, included by the csproj as Avalonia resources.</summary>
    public const string LogoUri = "avares://WorldOverhaul.BuildingEditor/assets/icons/brand/worldoverhaullogo.png";
    public const string IconUri = "avares://WorldOverhaul.BuildingEditor/assets/icons/brand/world-overhaul-icon.ico";

    /// <summary>The tool-bar band's height and the panel cards' radius / inner padding (UI-R13a).</summary>
    public const double ToolBarHeight = 52;
    public const double CardRadius = 3;
    public const double CardPadding = 8;
    public const double CardGap = 8;

    /// <summary>The same colour at a fraction of its alpha — how a disabled button keeps its hue
    /// instead of falling back to the Fluent theme's grey.</summary>
    public static IBrush Fade(IBrush brush, double opacity)
    {
        if (brush is not ISolidColorBrush solid) return brush;
        var colour = solid.Color;
        byte alpha = (byte)Math.Clamp(Math.Round(colour.A * opacity), 0, 255);
        return new SolidColorBrush(Color.FromArgb(alpha, colour.R, colour.G, colour.B));
    }

    static Bitmap? _logo;
    static bool _logoTried;
    static WindowIcon? _icon;
    static bool _iconTried;

    /// <summary>The WorldOverhaul logo for the tool-bar band, loaded once; null when the asset is
    /// unavailable (the band then shows the title alone).</summary>
    public static Bitmap? Logo()
    {
        if (_logoTried) return _logo;
        _logoTried = true;
        try
        {
            using var stream = AssetLoader.Open(new Uri(LogoUri));
            _logo = new Bitmap(stream);
        }
        catch (Exception ex)
        {
            EditorLog.Write("brand logo unavailable: " + ex.Message);
            _logo = null;
        }
        return _logo;
    }

    /// <summary>The window icon, loaded once; null when the asset or the platform icon loader is
    /// unavailable (the headless platform among them).</summary>
    public static WindowIcon? Icon()
    {
        if (_iconTried) return _icon;
        _iconTried = true;
        try
        {
            using var stream = AssetLoader.Open(new Uri(IconUri));
            _icon = new WindowIcon(stream);
        }
        catch (Exception ex)
        {
            EditorLog.Write("window icon unavailable: " + ex.Message);
            _icon = null;
        }
        return _icon;
    }

    /// <summary>
    /// Puts the launcher's look on one editor window: the shell colours, the body font and the brand
    /// icon as LOCAL values (so they win over whatever app styles the host supplies — the launcher's
    /// own <c>InjectorApp.axaml</c> inside the launcher, <see cref="AppStyles"/> standalone), plus the
    /// window-level styles the editor's own controls opt into. Every editor window calls it, so both
    /// hosts render the same (UI-R13a, "Two hosts, one look").
    /// </summary>
    public static void Apply(Window window)
    {
        window.Background = WindowBackground;
        window.Foreground = Text;
        window.FontFamily = BodyFont;
        window.FontSize = BodyFontSize;
        if (Icon() is { } icon) window.Icon = icon;
        foreach (var style in WindowStyles()) window.Styles.Add(style);
    }

    /// <summary>The code-built equivalent of the launcher's <c>InjectorApp.axaml</c> app styles, for
    /// the standalone host: the same <c>Window</c> and <c>Button</c> defaults plus the class styles,
    /// so Fluent-default surfaces (popups, flyouts, tool tips, the file dialogs' owner) read like the
    /// launcher too. Inside the launcher these already exist; adding them twice is harmless.</summary>
    public static IEnumerable<Style> AppStyles()
    {
        yield return new Style(x => x.OfType<Window>())
        {
            Setters =
            {
                new Setter(TemplatedControl.FontFamilyProperty, BodyFont),
                new Setter(TemplatedControl.FontSizeProperty, BodyFontSize),
                new Setter(TemplatedControl.BackgroundProperty, WindowBackground),
                new Setter(TemplatedControl.ForegroundProperty, Text),
            },
        };
        yield return new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(2)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 9)),
            },
        };
        foreach (var style in WindowStyles()) yield return style;
    }

    /// <summary>The window-level styles: the launcher's class styles (<c>muted</c>, <c>heading</c>,
    /// <c>panel</c>, <c>nav</c>, <c>play</c>) plus the one type style the editor's lists need — a
    /// compact <see cref="ListBoxItem"/> whose content stretches, so an Outline category band spans
    /// the whole row (UI-R13a-D). Class selectors cannot reach a control that does not ask for them,
    /// so the floating cards over the 3D view are untouched.</summary>
    static IEnumerable<Style> WindowStyles()
    {
        yield return new Style(x => x.OfType<TextBlock>().Class("muted"))
        {
            Setters =
            {
                new Setter(TextBlock.ForegroundProperty, TextMuted),
                new Setter(TextBlock.FontSizeProperty, 12d),
                new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap),
            },
        };
        yield return new Style(x => x.OfType<TextBlock>().Class("heading"))
        {
            Setters =
            {
                new Setter(TextBlock.FontSizeProperty, 26d),
                new Setter(TextBlock.MarginProperty, new Thickness(0, 0, 0, 18)),
            },
        };
        yield return new Style(x => x.OfType<Border>().Class("panel"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Panel),
                new Setter(Border.BorderBrushProperty, PanelBorder),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.PaddingProperty, new Thickness(20)),
                new Setter(Border.MarginProperty, new Thickness(0, 0, 0, 16)),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("nav"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.ForegroundProperty, BandText),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Left),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("play"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Accent),
                new Setter(TemplatedControl.ForegroundProperty, AccentText),
                new Setter(TemplatedControl.FontSizeProperty, 21d),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(36, 15)),
            },
        };
        yield return new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(6, 3)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(Layoutable.MinHeightProperty, 0d),
            },
        };
        // A hovered or selected row is painted on the template's presenter, and the Fluent theme
        // reads resource keys for it that shadowing does not reach (the WinUI names change nothing
        // here — the ui.theme pixel check caught it), so the two states the editor needs are set on
        // that presenter directly. The item-level setters underneath are the fallback for a theme
        // whose template binds the presenter's background instead (UI-R13a-D).
        foreach (var style in RowState(ButtonHover, Text, ":pointerover")) yield return style;
        foreach (var style in RowState(TabSelected, TabSelectedText, ":selected")) yield return style;
        foreach (var style in RowState(TabSelected, TabSelectedText, ":selected", ":pointerover")) yield return style;
    }

    /// <summary>One list-row state: the presenter that paints the row, then the row itself.</summary>
    static IEnumerable<Style> RowState(IBrush background, IBrush foreground, params string[] pseudoClasses)
    {
        yield return new Style(x =>
        {
            var selector = x.OfType<ListBoxItem>();
            foreach (string pseudo in pseudoClasses) selector = selector.Class(pseudo);
            return selector.Template().OfType<ContentPresenter>();
        })
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, background),
                new Setter(TextElement.ForegroundProperty, foreground),
            },
        };
        yield return new Style(x =>
        {
            var selector = x.OfType<ListBoxItem>();
            foreach (string pseudo in pseudoClasses) selector = selector.Class(pseudo);
            return selector;
        })
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, background),
                new Setter(TemplatedControl.ForegroundProperty, foreground),
            },
        };
    }
}
