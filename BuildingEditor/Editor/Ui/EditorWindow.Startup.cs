using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Sources;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    enum StartAction { Resume, Create, Open, Settings, Exit }

    void PromptWhenMapOpens()
    {
        // The empty draft has no files. Keep it untouched while the selected island loads.
        var root = (Control)Content!;
        root.IsEnabled = false;
        Host.Viewport.FrameRendered += FirstMapFrame;

        void FirstMapFrame()
        {
            if (Host.Viewport.GameRenderer?.Bitmap == null) return;
            Host.Viewport.FrameRendered -= FirstMapFrame;
            Dispatcher.UIThread.Post(() =>
            {
                root.IsEnabled = true;
                ShowStartActions(startup: true);
            }, DispatcherPriority.Background);
        }
    }

    async void ShowStartActions(bool startup = false)
    {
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
            Button ActionButton(string name, string text, StartAction action)
            {
                void Choose() => dialog.Close(action);
                var button = action == StartAction.Create
                    ? EditorControls.PrimaryButton(text, Choose)
                    : EditorControls.Button(text, Choose);
                button.Name = name;
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Center;
                button.MinHeight = 42;
                button.FontSize = 15;
                return button;
            }

            var create = ActionButton("StartCreate", "Create new building", StartAction.Create);
            var open = ActionButton("StartOpen", "Open building", StartAction.Open);
            var settings = ActionButton("StartSettings", "Settings", StartAction.Settings);
            var exit = ActionButton("StartExit", "Exit", StartAction.Exit);
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                dialog.Close(StartAction.Resume);
            };
            dialog.Content = new StackPanel
            {
                Margin = new Thickness(20), Spacing = 10,
                Children = { create, open, settings, exit },
            };
            dialog.Opened += (_, _) => create.Focus();
            var action = await dialog.ShowDialog<StartAction>(this);
            if (IsClosed || _stoppingRenderer) return;
            if (action == StartAction.Resume) return;
            if (action == StartAction.Exit) { Close(); return; }
            if (action == StartAction.Settings)
            {
                await ShowEditorSettingsAsync();
                continue;
            }
            if (action == StartAction.Create)
            {
                if (startup) return;
                if (_terrainSelector.SelectedItem is ComboBoxItem { Tag: NativeViewerTerrainPreset terrain })
                    await OpenLocationAsync(BuildingStore.NewLocation(_gameRoot), terrain);
                return;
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
