using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private async Task PromptForBugReportUsernameAsync()
    {
        if (!string.IsNullOrWhiteSpace(injectorConfig.Settings.DiscordUsername)) return;
        var dialog = new Window { Name = "BugReportUsernamePrompt", Title = "Your name for bug reports", Width = 490,
            SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new Thickness(24), Spacing = 14 };
        content.Children.Add(Text("Enter your Discord username so we can identify your bug reports and follow up with you."));
        var input = new TextBox { Name = "BugReportStartupUsername", MaxLength = 80, Watermark = "Discord username" };
        content.Children.Add(input);
        content.Children.Add(Text("This is saved in Settings. In-game bug reporting is available once you have entered a name."));
        var error = Text(""); content.Children.Add(error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(StyleLauncherAction(ActionButton("Later",dialog.Close)));
        var save = StyleLauncherAction(ActionButton("Save name",() => {
            try {
                string name = InjectorConfiguration.ValidateDiscordUsername(input.Text ?? "");
                if (name.Length == 0) { error.Text = "Enter a Discord username."; return; }
                injectorConfig.SaveDiscordUsername(name);
                bugUsername = name;
                dialog.Close();
            } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { error.Text = ex.Message; }
        }), "launcherSave");
        actions.Children.Add(save); content.Children.Add(actions); dialog.Content = content;
        dialog.Opened += (_,_) => input.Focus();
        await dialog.ShowDialog(this);
    }
}
