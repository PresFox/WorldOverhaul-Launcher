using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    // Serializes the launcher's own DLL registration edits. Toggles also re-read
    // wo_packages.ini and save with a conflict check, so an external edit is
    // never overwritten.
    private int dllModOperation;

    private void DllMods()
    {
        if (!injectorConfig.Settings.ReleaseBranch.Equals("experimental",StringComparison.OrdinalIgnoreCase) || !injectorConfig.Settings.DllAllowed) throw new InvalidDataException("Third-party DLL mods require Experimental and DLL mod support enabled in Settings.");
        var snapshot = ThirdPartyDlls.Read(RuntimeRoot,injectorConfig.Settings);
        page.Children.Add(Text("Registered DLLs are copied into bin-exp and started by the Loader on the next game launch. Changing a loaded DLL needs a game restart.",true));
        var add = StyleLauncherAction(AsyncButton("Add DLL…",AddDllMod), "launcherSave");
        add.IsEnabled = !busy;
        Avalonia.Automation.AutomationProperties.SetName(add,"Add DLL");
        page.Children.Add(add);
        page.Children.Add(Text("The launcher inspects the selected file without loading it: it must be a 64-bit Windows component DLL that exports WorldOverhaulComponentDescribe. The filename must match the component ID declared by its author. Dependencies, descriptor ID, ABI compatibility and runtime behaviour are not verified.",true));
        if (snapshot.Warning is { } warning) page.Children.Add(Text(warning,true));
        if (snapshot.Entries.Count == 0)
        {
            page.Children.Add(Panel(Text("No third-party DLLs are registered for this installation.")));
            return;
        }
        var rows = new StackPanel { Name = "DllModRows", Spacing = 10 };
        foreach (var entry in snapshot.Entries) rows.Children.Add(DllModRow(entry));
        page.Children.Add(rows);
        page.Children.Add(Text("A disabled DLL stays registered for later. The Loader reports initialization failures in its own log.",true));
    }

    private Control DllModRow(DllModEntry entry)
    {
        var grid = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 16 };
        var details = new StackPanel { Spacing = 6 };
        var name = new TextBlock { Text = entry.FileName, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        if (entry.AbsolutePath is { } path) ToolTip.SetTip(name,path);
        details.Children.Add(name);
        details.Children.Add(Text("component " + entry.Id + " · " + entry.Binary + (entry.LoadOrder is { } order ? " · loadOrder " + order : ""),true));
        details.Children.Add(Text(entry.Detail));
        grid.Children.Add(details);
        var toggle = new ToggleSwitch { IsChecked = entry.Enabled, OnContent = "Enabled", OffContent = "Disabled",
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = !busy && (entry.Enabled || entry.Usable) };
        Avalonia.Automation.AutomationProperties.SetName(toggle,"Enable " + entry.FileName);
        bool reverting = false;
        toggle.IsCheckedChanged += (_,_) =>
        {
            if (reverting) return;
            bool next = toggle.IsChecked == true;
            if (next == entry.Enabled) return;
            if (Interlocked.Exchange(ref dllModOperation,1) == 1)
            {
                reverting = true; toggle.IsChecked = entry.Enabled; reverting = false;
                SetStatus("An earlier DLL change is still finishing.");
                return;
            }
            try
            {
                if (busy) throw new IOException("Wait for installation preparation to finish before changing DLL mods.");
                ThirdPartyDlls.SetEnabled(RuntimeRoot,injectorConfig.Settings,entry.Id,next);
                SetStatus(entry.FileName + (next ? " enabled" : " disabled") + " for the next game launch.");
            }
            catch (Exception ex)
            {
                reverting = true; toggle.IsChecked = entry.Enabled; reverting = false;
                log.WriteException("DLL mod toggle failed",ex); DisplayStatus(ex.Message);
            }
            finally
            {
                Volatile.Write(ref dllModOperation,0);
                if (currentPage == ThirdPartyDlls.PageId) Navigate(ThirdPartyDlls.PageId);
            }
        };
        Grid.SetColumn(toggle,1); grid.Children.Add(toggle);
        return Panel(grid);
    }

    private async Task AddDllMod()
    {
        if (!injectorConfig.Settings.ReleaseBranch.Equals("experimental",StringComparison.OrdinalIgnoreCase) || !injectorConfig.Settings.DllAllowed) { SetStatus("Third-party DLL mods require Experimental and DLL mod support enabled in Settings."); return; }
        if (busy || monitoringGame) { SetStatus("Wait for the current operation before adding a DLL."); return; }
        if (Interlocked.Exchange(ref dllModOperation,1) == 1) { SetStatus("An earlier DLL change is still finishing."); return; }
        // The installation and its settings are captured on the UI thread: the
        // file picker is asynchronous, so the target must be re-checked before
        // anything is dispatched against it.
        var captured = injectorConfig;
        string root = RuntimeRoot;
        var settings = captured.Settings;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = "Add a component DLL", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Component DLLs") { Patterns = ["*.dll"] }]
            });
            if (files.Count == 0) return;
            string? path = files[0].TryGetLocalPath();
            if (path == null) throw new IOException("Select a local DLL file.");
            if (!settings.DllAllowed) { SetStatus("Third-party DLL mods are no longer enabled; nothing was imported."); return; }
            if (busy || monitoringGame) { SetStatus("Preparation started while the file picker was open; nothing was imported."); return; }
            if (!DllImportTargetStable(injectorConfig,RuntimeRoot,captured,root))
            {
                SetStatus("The selected installation or its configuration changed; nothing was imported.");
                return;
            }
            var entry = await Task.Run(() => ThirdPartyDlls.Import(root,settings,path));
            SetStatus(entry.FileName + " registered as component " + entry.Id + ", disabled, for the next game launch.");
        }
        catch (Exception ex) { log.WriteException("HANDLED DLL import failed",ex); DisplayStatus(ex.Message); }
        finally
        {
            Volatile.Write(ref dllModOperation,0);
            // Never refresh a different installation's page after a switch.
            if (DllImportTargetStable(injectorConfig,RuntimeRoot,captured,root) && currentPage == ThirdPartyDlls.PageId) Navigate(ThirdPartyDlls.PageId);
        }
    }

    // True only while the captured installation and configuration are still the
    // ones this operation started with.
    internal static bool DllImportTargetStable(InjectorConfiguration? current, string currentRoot, InjectorConfiguration captured, string capturedRoot)
        => ReferenceEquals(current,captured) && string.Equals(currentRoot,capturedRoot,StringComparison.OrdinalIgnoreCase);
}
