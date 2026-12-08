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
        var catalogueIds = SidebarComponentIds;
        if (catalogueIds.Count == 0)
        {
            SetDllNavigationCount(false, null);
            var pending = Text("The component catalogue for this release branch is unavailable. Use Resync to see which registered DLLs are third-party.");
            pending.Name = "DllCataloguePending";
            page.Children.Add(Panel(pending));
            return;
        }

        var settings = injectorConfig.Settings;
        var snapshot = ThirdPartyDlls.Read(RuntimeRoot,settings,catalogueIds);
        SetDllNavigationCount(true, snapshot.Warning == null ? snapshot.Entries.Count(entry => entry.Enabled) : null);
        page.Children.Add(Text(settings.DllAllowed
            ? "Add DLL copies your selected component into bin and enables it for the next game launch."
            : "Enable third-party DLL support in Settings to add a DLL or change its enabled state.",true));
        var add = StyleLauncherAction(AsyncButton("Add DLL…",AddDllMod), "launcherSave");
        add.IsEnabled = settings.DllAllowed && !busy;
        Avalonia.Automation.AutomationProperties.SetName(add,"Add DLL");
        page.Children.Add(add);
        if (settings.DllAllowed)
            page.Children.Add(Text("Choose a 64-bit Windows DLL that exports WorldOverhaulComponentDescribe. The launcher reads the component ID from the file when available, or derives it from the filename. The Loader checks compatibility at startup.",true));
        if (snapshot.Warning is { } warning) page.Children.Add(Text(warning,true));
        if (snapshot.Entries.Count == 0)
        {
            if (snapshot.Warning == null)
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
        if (entry.ManagementOwner is { } owner)
            details.Children.Add(Text("Managed by " + owner + " · Read-only",true));
        grid.Children.Add(details);
        var toggle = new ToggleSwitch { IsChecked = entry.Enabled, OnContent = "Enabled", OffContent = "Disabled",
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = injectorConfig.Settings.DllAllowed && entry.ManagementOwner == null && !busy && (entry.Enabled || entry.Usable) };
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
                var catalogueIds = SidebarComponentIds;
                if (catalogueIds.Count == 0) throw new IOException("Resync the component catalogue before changing DLLs.");
                if (entry.ManagementOwner is { } manager) throw new IOException("This registration is managed by " + manager + ".");
                ThirdPartyDlls.SetEnabled(RuntimeRoot,injectorConfig.Settings,entry.Id,next,catalogueIds);
                BuildNavigation();
                SetStatus(entry.FileName + (next ? " enabled" : " disabled") + " for the next game launch.");
            }
            catch (Exception ex)
            {
                reverting = true; toggle.IsChecked = entry.Enabled; reverting = false;
                if (currentPage == ThirdPartyDlls.PageId) Navigate(ThirdPartyDlls.PageId);
                log.WriteException("DLL mod toggle failed",ex); DisplayStatus(ex.Message);
            }
            finally
            {
                Volatile.Write(ref dllModOperation,0);
            }
        };
        Grid.SetColumn(toggle,1); grid.Children.Add(toggle);
        return Panel(grid);
    }

    private async Task AddDllMod()
    {
        if (!injectorConfig.Settings.DllAllowed) { SetStatus("Enable third-party DLL support in Settings to add a DLL."); return; }
        if (SidebarComponentIds.Count == 0) { SetStatus("Resync the component catalogue before adding a DLL."); return; }
        if (busy || monitoringGame) { SetStatus("Wait for the current operation before adding a DLL."); return; }
        if (Interlocked.Exchange(ref dllModOperation,1) == 1) { SetStatus("An earlier DLL change is still finishing."); return; }
        // The installation and its settings are captured on the UI thread: the
        // file picker is asynchronous, so the target must be re-checked before
        // anything is dispatched against it.
        var captured = injectorConfig;
        string root = RuntimeRoot;
        var initialSettings = captured.Settings;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                Title = "Add a component DLL", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Component DLLs") { Patterns = ["*.dll"] }]
            });
            if (files.Count == 0) return;
            string? path = files[0].TryGetLocalPath();
            if (path == null) throw new IOException("Select a local DLL file.");
            var settings = injectorConfig.Settings;
            if (!settings.DllAllowed) { SetStatus("Enable third-party DLL support in Settings to add a DLL."); return; }
            if (busy || monitoringGame) { SetStatus("Wait for the current operation before adding a DLL."); return; }
            if (!DllImportTargetStable(injectorConfig,RuntimeRoot,captured,root)
                || settings.ReleaseBranch != initialSettings.ReleaseBranch || settings.VersionUrl != initialSettings.VersionUrl)
            {
                SetStatus("The installation or release catalogue changed. Open Add DLL again.");
                return;
            }
            var catalogueIds = SidebarComponentIds;
            if (catalogueIds.Count == 0) { SetStatus("Resync the component catalogue before adding a DLL."); return; }
            var entry = await Task.Run(() => ThirdPartyDlls.Import(root,settings,path,catalogueIds));
            if (DllImportTargetStable(injectorConfig,RuntimeRoot,captured,root)) BuildNavigation();
            SetStatus(entry.FileName + " enabled as component " + entry.Id + " for the next game launch.");
        }
        catch (Exception ex)
        {
            if (DllImportTargetStable(injectorConfig,RuntimeRoot,captured,root) && currentPage == ThirdPartyDlls.PageId)
                Navigate(ThirdPartyDlls.PageId);
            log.WriteException("HANDLED DLL import failed",ex); DisplayStatus(ex.Message);
        }
        finally
        {
            Volatile.Write(ref dllModOperation,0);
        }
    }

    // True only while the captured installation and configuration are still the
    // ones this operation started with.
    internal static bool DllImportTargetStable(InjectorConfiguration? current, string currentRoot, InjectorConfiguration captured, string capturedRoot)
        => ReferenceEquals(current,captured) && string.Equals(currentRoot,capturedRoot,StringComparison.OrdinalIgnoreCase);
}
