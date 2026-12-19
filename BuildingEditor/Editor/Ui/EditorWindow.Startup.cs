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
                var button = action == StartAction.Create
                    ? EditorControls.PrimaryButton(text, Choose)
                    : EditorControls.Button(text, Choose);
                button.Name = "Start" + action;
                button.IsEnabled = enabled;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalContentAlignment = VerticalAlignment.Center;
                button.Padding = new Thickness(roomy ? 9 : 11, compact ? 3 : 5, 15, compact ? 3 : 5);
                button.CornerRadius = new CornerRadius(4);
                button.MinHeight = roomy ? 72 : compact ? 48 : 60;
                button.FocusAdorner = new FuncTemplate<Control>(() => new Border
                {
                    Margin = new Thickness(-4), CornerRadius = new CornerRadius(6),
                    BorderBrush = EditorTheme.InputFocus, BorderThickness = new Thickness(2),
                    IsHitTestVisible = false,
                });
                // Keep the cream surface under disabled artwork. Only the contents fade.
                button.Resources["ButtonBackgroundDisabled"] = EditorTheme.Button;
                button.Resources["ButtonBorderBrushDisabled"] = EditorTheme.ButtonBorder;
                if (action == StartAction.Create)
                    button.Resources["ButtonBackgroundPressed"] = Brush.Parse("#8B2F26");
                if (enabled) button.Cursor = new Cursor(StandardCursorType.Hand);
                AutomationProperties.SetName(button, text);

                var labels = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = enabled ? 1 : .55,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = text, FontSize = compact ? 16 : 18, FontWeight = FontWeight.Normal,
                            Foreground = action == StartAction.Create ? EditorTheme.AccentText : EditorTheme.Text,
                        },
                    },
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
                    ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = roomy ? 14 : 16,
                    Children = { StartIllustration(action, enabled, iconSize), labels },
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
