using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    enum StartAction { Resume, Create, Open, Save, SaveAs, Share, Settings, Exit }

    // The start and Escape menus share the same seven illustrations. Keep labels
    // and button states live, including when a screen reader announces a command.
    static readonly Dictionary<StartAction, Bitmap> StartArt = new();
    static readonly IBrush StartHover = Brush.Parse("#F2CD7B");
    static readonly IBrush StartPressed = Brush.Parse("#D9A54E");
    static readonly IBrush StartGoldEdge = Brush.Parse("#89632D");

    static Image StartIllustration(StartAction action, bool enabled, double size)
    {
        if (!StartArt.TryGetValue(action, out var bitmap))
        {
            var uri = new Uri($"avares://WorldOverhaul.BuildingEditor/assets/icons/building-menu/{action}.png");
            if (AssetLoader.Exists(uri))
            {
                using var stream = AssetLoader.Open(uri);
                StartArt[action] = bitmap = new Bitmap(stream);
            }
        }
        var image = new Image
        {
            Source = bitmap, Width = size, Height = size, Stretch = Stretch.Uniform,
            Opacity = enabled ? 1 : .45, IsHitTestVisible = false,
        };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        return image;
    }

    /// <summary>Start the standalone editor with its menu while the default map renders behind it.</summary>
    public EditorWindow(EditorEnvironment environment)
        : this(environment, BuildingStore.NewLocation(environment.GameRoot), startGameRenderer: true, menuOnly: true)
    {
        Opened += (_, _) => Dispatcher.UIThread.Post(ShowStartActions, DispatcherPriority.Loaded);
    }

    async void ShowStartActions()
    {
        FlushPendingText();
        while (IsVisible && !IsClosed && !_stoppingRenderer)
        {
            var dialog = new Window
            {
                Name = "BuildingStartActions",
                Title = "Building Editor",
                Width = 340,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            EditorTheme.Apply(dialog);
            // Leave room for the title bar on short screens at high Windows scaling.
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            double available = screen == null ? ClientSize.Height : screen.WorkingArea.Height / screen.Scaling;
            bool roomy = available >= 650;
            bool compact = available < 560;
            double iconSize = roomy ? 60 : compact ? 40 : 48;
            Button ActionButton(StartAction action, string text, bool enabled = true, string? detail = null)
            {
                void Choose() => dialog.Close(action);
                var button = EditorControls.DarkButton(text, Choose);
                button.Name = "Start" + action;
                button.IsEnabled = enabled;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalContentAlignment = VerticalAlignment.Stretch;
                button.Padding = new Thickness(0);
                button.CornerRadius = new CornerRadius(4);
                button.BorderThickness = new Thickness(1, 1, 1, enabled ? 3 : 1);
                button.BorderBrush = EditorTheme.Band;
                button.MinHeight = roomy ? 72 : compact ? 48 : 60;
                button.FocusAdorner = new FuncTemplate<Control>(() => new Border
                {
                    Margin = new Thickness(-4), CornerRadius = new CornerRadius(6),
                    BorderBrush = EditorTheme.Dark, BorderThickness = new Thickness(2),
                    IsHitTestVisible = false,
                });
                // Keep every available action equal. Gold follows the pointer across the whole row.
                button.Resources["ButtonBackgroundPointerOver"] = StartHover;
                button.Resources["ButtonBorderBrushPointerOver"] = StartGoldEdge;
                button.Resources["ButtonBackgroundPressed"] = StartPressed;
                button.Resources["ButtonBorderBrushPressed"] = EditorTheme.TextMuted;
                button.Resources["ButtonBackgroundDisabled"] = EditorTheme.Button;
                button.Resources["ButtonBorderBrushDisabled"] = EditorTheme.ButtonBorder;
                if (enabled) button.Cursor = new Cursor(StandardCursorType.Hand);
                AutomationProperties.SetName(button, text);

                var artwork = new Border
                {
                    Width = iconSize + (roomy ? 18 : 20), CornerRadius = new CornerRadius(3, 0, 0, 3),
                    Background = enabled ? EditorTheme.SectionBody : EditorTheme.Button,
                    BorderBrush = enabled ? EditorTheme.Gold : EditorTheme.CardBorder,
                    BorderThickness = new Thickness(0, 0, 1, 0),
                    Child = StartIllustration(action, enabled, iconSize),
                };
                var label = new TextBlock
                {
                    Text = text, FontSize = compact ? 16 : 18,
                    FontWeight = enabled ? FontWeight.SemiBold : FontWeight.Normal,
                    Foreground = enabled ? EditorTheme.TabSelectedText : EditorTheme.TextMuted,
                };
                if (enabled)
                {
                    button.PropertyChanged += (_, e) =>
                    {
                        if (e.Property != Button.IsPressedProperty && e.Property != InputElement.IsPointerOverProperty) return;
                        bool highlighted = button.IsPointerOver || button.IsPressed;
                        label.Foreground = highlighted ? EditorTheme.TextStrong : EditorTheme.TabSelectedText;
                        artwork.Background = highlighted ? EditorTheme.Row : EditorTheme.SectionBody;
                    };
                }
                var labels = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0),
                    Children = { label },
                };
                if (detail != null)
                {
                    labels.Children.Add(new TextBlock
                    {
                        Text = detail, FontSize = compact ? 12 : 14, FontWeight = FontWeight.Normal,
                        Foreground = EditorTheme.TextMuted,
                    });
                    AutomationProperties.SetHelpText(button, detail);
                }
                Grid.SetColumn(labels, 1);
                button.Content = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14,
                    Children = { artwork, labels },
                };
                return button;
            }

            var create = ActionButton(StartAction.Create, "Create new building");
            var open = ActionButton(StartAction.Open, "Open building");
            var save = ActionButton(StartAction.Save, "Save building", CanSaveBuilding);
            var saveAs = ActionButton(StartAction.SaveAs, "Save as…", CanSaveBuildingAs);
            var share = ActionButton(StartAction.Share, "Share building", false, "Coming soon");
            var settings = ActionButton(StartAction.Settings, "Settings");
            var exit = ActionButton(StartAction.Exit, "Exit");
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                dialog.Close(StartAction.Resume);
            };
            dialog.Content = new StackPanel
            {
                Margin = new Thickness(20, compact ? 14 : 20), Spacing = compact ? 6 : 8,
                Children = { create, open, save, saveAs, share, settings, exit },
            };
            dialog.Opened += (_, _) => create.Focus();
            var action = await dialog.ShowDialog<StartAction>(this);
            if (IsClosed || _stoppingRenderer) return;
            if (action == StartAction.Resume) return;
            if (action == StartAction.Exit) { Close(); return; }
            if (action is StartAction.Save or StartAction.SaveAs)
            {
                if (await SaveBuildingAsync(action == StartAction.SaveAs)) return;
                continue;
            }
            if (action == StartAction.Settings)
            {
                await ShowEditorSettingsAsync();
                continue;
            }
            if (action == StartAction.Create)
            {
                if (await ChooseNewBuildingAsync()) return;
                continue;
            }
            // Cancelling the catalogue returns here without changing the map or draft.
            if (await ChooseBuildingAsync(BuildingSource.Editor)) return;
        }
    }

    Task ShowEditorSettingsAsync()
    {
        var dialog = new Window
        {
            Name = "EditorSettings", Title = "Settings", Width = 340,
            SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        EditorTheme.Apply(dialog);
        static CheckBox Switch(string label, ToggleButton control)
        {
            var check = new CheckBox { Content = label, IsChecked = control.IsChecked };
            check.IsCheckedChanged += (_, _) => control.IsChecked = check.IsChecked;
            return check;
        }
        var step = new ComboBox
        {
            ItemsSource = SnapLabels, SelectedIndex = _snapBox.SelectedIndex,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        step.SelectionChanged += (_, _) => _snapBox.SelectedIndex = step.SelectedIndex;
        var done = EditorControls.PrimaryButton("Done", dialog.Close);
        done.IsCancel = true;
        done.HorizontalAlignment = HorizontalAlignment.Stretch;
        done.HorizontalContentAlignment = HorizontalAlignment.Center;
        done.MinHeight = 38;
        var body = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 10,
            Children =
            {
                EditorControls.Card(EditorControls.Vertical(Switch("Show grid", _gridToggle),
                    Switch("Show node labels", _labelsToggle), Switch("Show effects", _effectsToggle),
                    Switch("Wireframe", _wireToggle)), "Viewport"),
                EditorControls.Card(EditorControls.Vertical(Switch("Snap to grid", _snapEnabled), step), "Placement"),
                done,
            },
        };
        EditorControls.Restyle(body);
        dialog.Content = body;
        return dialog.ShowDialog(this);
    }
}
