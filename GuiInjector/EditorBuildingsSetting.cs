using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;

namespace WorldOverhaul.Injector;

internal static class EditorBuildingsConfiguration
{
    private static MatchCollection Entries(string text) => Regex.Matches(text,
        @"^[\t \uFEFF]*loadEditorBuildings[\t ]*=[\t ]*([^\r\n]*?)[\t ]*(?=\r?$)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase);

    internal static bool Read(string text)
    {
        var entries = Entries(text);
        if (text.Contains('\0') || entries.Count > 1) throw new InvalidDataException("Invalid or duplicate loadEditorBuildings setting.");
        if (entries.Count == 0) return false; // Core's default for older configuration files.
        string value = entries[0].Groups[1].Value;
        if (value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"')) value = value[1..^1];
        return value.ToLowerInvariant() switch {
            "1" or "true" => true,
            "0" or "false" => false,
            _ => throw new InvalidDataException("loadEditorBuildings requires 0, 1, false or true.")
        };
    }

    internal static string Rewrite(string text, bool enabled)
    {
        Read(text);
        string value = enabled ? "1" : "0";
        var entries = Entries(text);
        if (entries.Count == 1) {
            var previous = entries[0].Groups[1];
            return text.Remove(previous.Index,previous.Length).Insert(previous.Index,value);
        }
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        return text + (text.Length == 0 || text.EndsWith('\n') ? "" : newline) + "loadEditorBuildings=" + value + newline;
    }
}

public sealed partial class MainWindow
{
    private void EditorBuildingsSetting()
    {
        string path = Configuration.Within(ConfigRoot,"core/settings.ini");
        var toggle = new CheckBox { Content = "Load local editor buildings" };
        Avalonia.Automation.AutomationProperties.SetName(toggle,"Load local editor buildings");
        page.Children.Add(toggle);
        string original;
        bool enabled;
        try {
            if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) throw new IOException($"Core settings.ini is missing or too large: {path}. Prepare the installation first.");
            original = File.ReadAllText(path,new UTF8Encoding(false,true));
            enabled = EditorBuildingsConfiguration.Read(original);
            toggle.IsChecked = enabled;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) {
            log.WriteException($"HANDLED Editor buildings setting unavailable: path={path}; preparationBusy={busy}; installationReady={installationReady}; toggle disabled",ex);
            toggle.IsEnabled = false; page.Children.Add(Text(ex.Message,true)); return;
        }
        toggle.IsCheckedChanged += (_,_) => {
            bool next = toggle.IsChecked == true;
            if (next == enabled) return;
            try {
                if (busy) throw new IOException("Wait for preparation to finish before changing editor building loading.");
                using var lease = RequiredPreparation.Acquire(RuntimeRoot);
                Configuration.Within(ConfigRoot,"core/settings.ini");
                string updated = EditorBuildingsConfiguration.Rewrite(original,next);
                bool bom=File.ReadAllBytes(path).AsSpan().StartsWith(new byte[]{239,187,191});
                Configuration.SaveAtomic(path,(bom?"\uFEFF":"")+updated,original);
                original = updated; enabled = next;
                SetStatus("Local editor buildings " + (next ? "enabled" : "disabled") + ". Saved for the next game launch.");
            }
            catch (Exception ex) {
                toggle.IsChecked = enabled; log.WriteException($"HANDLED Editor building setting not saved: path={path}; requestedEnabled={next}; existing setting retained",ex); SetStatus(ex.Message);
            }
        };
    }
}
