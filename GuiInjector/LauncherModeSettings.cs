using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private void LauncherModeSetting()
    {
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = "Launcher mode", FontSize = 18, FontWeight = FontWeight.SemiBold });
        var choice = new ComboBox { Name = "LauncherModeChoice", ItemsSource = LauncherModePage.Labels,
            SelectedIndex = (int)(injectorConfig.Settings.UiMode ?? UiAudience.CurrentMode), MinWidth = 220,
            HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(choice);
        body.Children.Add(Text("Your mode determines which tools and settings the launcher shows.", true));
        bool restoring = false;
        choice.SelectionChanged += (_, _) => {
            if (restoring || choice.SelectedIndex < 0) return;
            try {
                var mode = (LauncherMode)choice.SelectedIndex;
                injectorConfig.SaveUiMode(mode); UiAudience.SetCurrentMode(mode);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
                restoring = true; choice.SelectedIndex = (int)(injectorConfig.Settings.UiMode ?? UiAudience.CurrentMode); restoring = false;
                log.WriteException("Could not save launcher mode", ex); SetStatus(ex.Message);
            }
        };
        var panel = Panel(body);
        UiAudience.SetMinimumMode(panel,LauncherMode.Player);
        page.Children.Add(panel);
    }
}
