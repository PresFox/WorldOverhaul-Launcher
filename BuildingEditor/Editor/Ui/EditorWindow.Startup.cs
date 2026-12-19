using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using WorldOverhaul.BuildingEditor.Sources;

namespace WorldOverhaul.BuildingEditor.Ui;

public sealed partial class EditorWindow
{
    enum StartAction { Exit, Create, Open }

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
                ShowStartActions();
            }, DispatcherPriority.Background);
        }
    }

    async void ShowStartActions()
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
            var exit = ActionButton("StartExit", "Exit", StartAction.Exit);
            exit.IsCancel = true;
            dialog.Content = new StackPanel
            {
                Margin = new Thickness(20), Spacing = 10,
                Children = { create, open, exit },
            };
            dialog.Opened += (_, _) => create.Focus();
            var action = await dialog.ShowDialog<StartAction>(this);
            if (IsClosed || _stoppingRenderer) return;
            if (action == StartAction.Exit) { Close(); return; }
            if (action == StartAction.Create) return;
            // Cancelling the catalogue returns here without changing the map or draft.
            if (await ChooseBuildingAsync(BuildingSource.Editor)) return;
        }
    }
}
