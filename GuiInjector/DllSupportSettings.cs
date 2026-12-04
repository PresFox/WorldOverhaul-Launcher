using Avalonia.Controls;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    // The Settings checkbox is the only write path for the zero-argument
    // dll_allowed opt-in in config/launcher/settings.ini gates the DLL mods page;
    // individual registrations keep their own enable state.
    private void DllSupportSetting()
    {
        var allow = new CheckBox { Content = "Enable third-party DLL support", IsChecked = injectorConfig.Settings.DllAllowed };
        Avalonia.Automation.AutomationProperties.SetName(allow,"Enable third-party DLL support");
        page.Children.Add(allow);
        page.Children.Add(Text("Manage third-party DLL mods from the DLL mods page. Individual mod settings are unchanged; changes to loaded mods take effect next game launch.",true));
        bool reverting = false;
        allow.IsCheckedChanged += (_,_) =>
        {
            if (reverting) return;
            bool next = allow.IsChecked == true;
            if (next == injectorConfig.Settings.DllAllowed) return;
            if (busy || Volatile.Read(ref dllModOperation) != 0)
            {
                reverting = true; allow.IsChecked = injectorConfig.Settings.DllAllowed; reverting = false;
                SetStatus(Volatile.Read(ref dllModOperation) != 0 ? "Finish the DLL change before changing DLL support." : "Wait for the current operation before changing DLL support.");
                return;
            }
            try
            {
                injectorConfig.SaveDllAllowed(next);
                // The page gate reads the loaded settings, so refresh the catalogue
                // and sidebar immediately instead of requiring a reload.
                LoadMenu(); BuildNavigation();
                if (!menu.Any(x => x.Id == currentPage)) currentPage = "home";
                SetStatus(next ? "Third-party DLL support enabled. Manage third-party DLL mods from the DLL mods page." : "Third-party DLL support disabled. Individual DLL mod settings are unchanged.");
            }
            catch (Exception ex)
            {
                reverting = true; allow.IsChecked = injectorConfig.Settings.DllAllowed; reverting = false;
                log.WriteException("DLL support setting failed",ex); DisplayStatus(ex.Message);
            }
        };
    }
}
