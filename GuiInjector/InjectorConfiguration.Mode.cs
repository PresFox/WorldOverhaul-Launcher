using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed partial class InjectorConfiguration
{
    private static LauncherMode ParseUiMode(string value) => value switch
    {
        "player" => LauncherMode.Player,
        // Keep earlier installations at their original visibility tier.
        "content_editor" or "content_creator" => LauncherMode.ContentEditor,
        "asset_creator" or "advanced_modder" => LauncherMode.ContentCreator,
        _ => throw new InvalidDataException("UI mode must be player, content_editor or asset_creator.")
    };

    public void SaveUiMode(LauncherMode mode)
    {
        string value = mode switch
        {
            LauncherMode.Player => "player",
            LauncherMode.ContentEditor => "content_editor",
            LauncherMode.ContentCreator => "asset_creator",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        if (Settings.UiMode == mode && Regex.IsMatch(original,
            @"^[\t ]*ui_mode[\t ]*=[\t ]*" + value + @"[\t ]*(?=\r?$)",RegexOptions.Multiline | RegexOptions.IgnoreCase)) return;
        SaveText(ReplaceSetting(original,"ui_mode",value));
    }
}
