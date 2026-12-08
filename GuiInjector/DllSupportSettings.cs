using Avalonia.Controls;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    // The opt-in controls imports and edits to standalone DLL registrations.
    private void DllSupportSetting()
    {
        var allow = new CheckBox { Content = "Enable third-party DLL support", IsChecked = injectorConfig.Settings.DllAllowed };
        Avalonia.Automation.AutomationProperties.SetName(allow,"Enable third-party DLL support");
        page.Children.Add(allow);
        page.Children.Add(Text("Allow imports and enable or disable individual registrations on the Third-party DLLs page. Changes apply on the next game launch.",true));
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
                SetStatus(next ? "Third-party DLL editing enabled." : "Third-party DLLs are now read-only.");
            }
            catch (Exception ex)
            {
                reverting = true; allow.IsChecked = injectorConfig.Settings.DllAllowed; reverting = false;
                log.WriteException("DLL support setting failed",ex); DisplayStatus(ex.Message);
            }
        };
    }
}
