using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WorldOverhaul.BuildingEditor.Document;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

/// <summary>
/// The Menu window (2026-09-23): the actions that used to live in the Menu flyout, laid out as
/// full-width buttons in three cards. The mode radios are checked from the editor's current mode and
/// switch it in place; every other enabled button closes the window first, then runs its action.
/// </summary>
public sealed class MenuWindow : Window
{
    readonly EditorWindow _owner;

    readonly Button _menuSave;
    readonly RadioButton _menuWorld;
    readonly RadioButton _menuNative;

    public MenuWindow(EditorWindow owner)
    {
        _owner = owner;

        Title = "Menu";
        Name = "MenuWindow";
        Width = 380;
        // The fixed 560 px height cut the Editor card's Quit button off at 143 % scaling; the window
        // takes the height of its three cards instead (UI-R9b-C), with OnOpened as the fallback for
        // a platform that reports a zero or stale height.
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        EditorTheme.Apply(this);

        var menuNew = ActionButton("MenuNew", "Start new building…", _owner.StartNewBuilding);
        var menuOpenSaved = ActionButton("MenuOpenSaved", "Open saved building…", () => _owner.OpenBuilding(BuildingSource.Editor));
        var menuOpenNative = ActionButton("MenuOpenNative", "Open native building…", () => _owner.OpenBuilding(BuildingSource.Native));
        var menuOpenWorkshop = ActionButton("MenuOpenWorkshop", "Open workshop building…", () => _owner.OpenBuilding(BuildingSource.Workshop));
        var buildingCard = EditorControls.Card(EditorControls.Vertical(menuNew, menuOpenSaved, menuOpenNative, menuOpenWorkshop), "Building");

        _menuSave = ActionButton("MenuSave", "Save building", () => _owner.SaveBuilding(), ButtonRole.Accent);
        var menuSaveAs = ActionButton("MenuSaveAs", "Save building as…", () => { });
        Disable(menuSaveAs);
        var menuUpload = ActionButton("MenuUpload", "Upload to workshop…", () => { });
        Disable(menuUpload);
        var saveCard = EditorControls.Card(EditorControls.Vertical(_menuSave, menuSaveAs, menuUpload), "Save");

        _menuWorld = StyledRadio("MenuWorld", "WorldOverhaul mode");
        _menuNative = StyledRadio("MenuNative", "Native mode");
        _menuWorld.IsChecked = owner.EditorMode == EditorMode.WorldOverhaul;
        _menuNative.IsChecked = owner.EditorMode == EditorMode.Native;
        _menuWorld.IsCheckedChanged += (_, _) =>
        {
            if (_menuWorld.IsChecked != true) return;
            _menuNative.IsChecked = false;
            _owner.SetEditorMode(EditorMode.WorldOverhaul);
        };
        _menuNative.IsCheckedChanged += (_, _) =>
        {
            if (_menuNative.IsChecked != true) return;
            _menuWorld.IsChecked = false;
            _owner.SetEditorMode(EditorMode.Native);
        };
        var menuReload = ActionButton("MenuReload", "Reload", () => _owner.BeginLoad());
        var menuFit = ActionButton("MenuFit", "Fit view", _owner.FitCurrentView);
        var menuQuit = ActionButton("MenuQuit", "Quit", () => _owner.Close());
        var editorCard = EditorControls.Card(EditorControls.Vertical(_menuWorld, _menuNative, menuReload, menuFit, menuQuit), "Editor");

        // Save enablement is fixed for the window's life; ShowMenu rebuilds it each time it opens.
        RefreshSaveState();

        var root = new StackPanel { Orientation = Orientation.Vertical, Spacing = 10, Margin = new Thickness(16) };
        root.Children.Add(buildingCard);
        root.Children.Add(saveCard);
        root.Children.Add(editorCard);
        EditorControls.Restyle(root);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    /// <summary>The fallback for <see cref="SizeToContent"/>: when the platform (the headless window
    /// among them) reports a client height that is zero or still shorter than the cards, the root
    /// panel is measured at the fixed width and the window takes that height plus the frame's
    /// chrome, so every button — "Quit" last of all — stays inside the window.</summary>
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (Content is not Layoutable root) return;
        root.Measure(new Size(Width, double.PositiveInfinity));
        double needed = root.DesiredSize.Height;
        if (needed <= 0 || ClientSize.Height >= needed - 0.5) return;
        double chrome = FrameSize is { } frame && frame.Height > ClientSize.Height ? frame.Height - ClientSize.Height : 0;
        Height = needed + chrome;
    }

    /// <summary>The role a menu entry's button takes: the launcher's standard cream button, or the
    /// accent one for the card's own action (UI-R13a-I).</summary>
    enum ButtonRole { Standard, Accent }

    /// <summary>An enabled full-width button that closes the menu first, then runs the action.</summary>
    Button ActionButton(string name, string text, Action run, ButtonRole role = ButtonRole.Standard)
    {
        var button = role == ButtonRole.Accent
            ? EditorControls.PrimaryButton(text, () => { })
            : EditorControls.Button(text, () => { });
        button.Name = name;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Click += (_, _) =>
        {
            if (!button.IsEnabled) return;
            Close();
            run();
        };
        return button;
    }

    /// <summary>A full-width radio in the shared mode group; the caller wires its checked state. It
    /// keeps every radio semantic (group, keyboard, automation) and the control name the smoke test
    /// looks for, but wears the launcher's choice toggle: dark while chosen, cream while not
    /// (UI-R13a-I, the template copied from the launcher's <c>RoadLayoutEditor.Toggle</c>).</summary>
    static RadioButton StyledRadio(string name, string text)
    {
        var radio = new RadioButton
        {
            Name = name,
            Content = text,
            GroupName = "MenuEditorMode",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Padding = new Thickness(9, 5),
            MinHeight = 29,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        radio.Template = new FuncControlTemplate<RadioButton>((control, _) =>
        {
            var mark = new TextBlock
            {
                Width = 14,
                FontSize = 13,
                FontWeight = FontWeight.Bold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var caption = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var border = new Border
            {
                CornerRadius = new CornerRadius(EditorTheme.CardRadius),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 5),
                MinHeight = 29,
                Child = EditorControls.Horizontal(mark, caption),
            };
            void State()
            {
                bool on = control.IsChecked == true;
                border.Background = on ? EditorTheme.Dark
                    : control.IsPointerOver ? EditorTheme.ChoiceHover
                    : EditorTheme.Choice;
                border.BorderBrush = control.IsKeyboardFocusWithin ? EditorTheme.InputFocus
                    : on ? EditorTheme.Dark
                    : EditorTheme.ChoiceBorder;
                mark.Text = on ? "✓" : "○";
                mark.Foreground = caption.Foreground = on ? EditorTheme.DarkText : EditorTheme.ChoiceText;
            }
            control.PropertyChanged += (_, e) =>
            {
                if (e.Property == ToggleButton.IsCheckedProperty
                    || e.Property == InputElement.IsPointerOverProperty
                    || e.Property == InputElement.IsKeyboardFocusWithinProperty) State();
            };
            State();
            return border;
        });
        return radio;
    }

    static void Disable(Button button)
    {
        button.IsEnabled = false;
        ToolTip.SetTip(button, "Not available yet");
    }

    void RefreshSaveState()
    {
        bool dirty = _owner.Session?.IsDirty == true || _owner.IsModelDirty;
        bool writable = _owner.Session?.IsWritable == true;
        _menuSave.IsEnabled = dirty && writable;
    }
}
