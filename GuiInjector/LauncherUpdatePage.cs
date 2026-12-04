using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;

namespace WorldOverhaul.Injector;

public sealed partial class MainWindow
{
    private bool launcherUpdateApplied;
    private bool pendingUpdateRestart;
    private bool launcherPromptShown;

    // Offer the launcher update only for a verified, ready payload. A None plan
    // (current or unpublished) never interrupts. Unavailable payloads block preparation.
    internal async Task OfferLauncherUpdate(LauncherUpdatePlan plan, string releaseUrl)
    {
        log.Write("Launcher update: " + plan.Detail);
        if (plan.Kind == InjectorUpdateKind.None) return;
        if (plan.Kind == InjectorUpdateKind.Unavailable) { SetStatus(plan.Detail + " Mod updates are blocked; resync to retry."); return; }
        if (launcherPromptShown) return;
        if (plan.Kind == InjectorUpdateKind.InstallerRequired)
        {
            launcherPromptShown = true;
            if (releaseUrl.Length > 0) await ShowInstallerRequired(plan.Payload!.Manifest.MinimumInstallerVersion, releaseUrl);
            else SetStatus(plan.Detail);
            return;
        }
        launcherPromptShown = true;
        if (!await ConfirmLauncherUpdate(plan))
        {
            SetStatus("Launcher update postponed. Mod updates and Play remain blocked until the launcher is updated. Resync to retry.");
            return;
        }
        if (!await ConfirmLauncherUpdateCanClose()) return;
        await ApplyLauncherUpdate(plan.Payload!);
    }

    internal async Task<bool> ConfirmLauncherUpdate(LauncherUpdatePlan plan)
    {
        var dialog = new Window { Name = "LauncherUpdateDialog", Title = "WorldOverhaul — Launcher update ready",
            Width = 520, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new(24), Spacing = 18 };
        content.Children.Add(new TextBlock { Text = plan.Detail, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = "The launcher must update before mod updates or Play can proceed. It will close, apply the verified launcher payload and restart.", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        bool accepted = false;
        buttons.Children.Add(StyleLauncherAction(ActionButton("Update and restart",() => { accepted = true; dialog.Close(); }), "launcherSave"));
        buttons.Children.Add(StyleLauncherAction(ActionButton("Not now",dialog.Close)));
        content.Children.Add(buttons); dialog.Content = content;
        await dialog.ShowDialog(this);
        return accepted && !lifetime.IsCancellationRequested;
    }

    internal async Task ShowInstallerRequired(string minimumInstallerVersion,string releaseUrl,Func<Uri,Task>? openBrowser = null)
    {
        InjectorConfiguration.ValidateHttpsUrl(releaseUrl);
        var dialog = new Window { Name = "LauncherInstallerDialog", Title = "WorldOverhaul — Installer required",
            Width = 520, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var content = new StackPanel { Margin = new(24), Spacing = 18 };
        content.Children.Add(new TextBlock { Text = $"The WorldOverhaul installer {minimumInstallerVersion} must be run once before this installation can update itself through the Workshop.", TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = "Would you like to open the releases page?", TextWrapping = TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12 };
        bool accepted = false;
        buttons.Children.Add(StyleLauncherAction(ActionButton("Yes",() => { accepted = true; dialog.Close(); }), "launcherOperation"));
        buttons.Children.Add(StyleLauncherAction(ActionButton("No",dialog.Close)));
        content.Children.Add(buttons); dialog.Content = content;
        await dialog.ShowDialog(this);
        if (!accepted || lifetime.IsCancellationRequested) return;
        var uri = new Uri(releaseUrl);
        if (openBrowser is not null) { await openBrowser(uri); return; }
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { log.WriteException("Could not open releases page",ex); SetStatus("Could not open your browser. Releases: " + uri.AbsoluteUri); }
    }

    // Verify the Workshop source, hand the updater the exact identity we verified, then
    // close only when it reports ready. Every other outcome keeps the launcher open.
    internal async Task ApplyLauncherUpdate(InjectorPayload payload)
    {
        var token = operationCancellation?.Token ?? lifetime.Token;
        SetStatus("Verifying the Workshop launcher update…");
        InjectorPayload verified;
        try { verified = await Task.Run(() => InjectorHandoff.VerifySource(payload,token,SetStatus),token); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            log.WriteException("ERROR Launcher update could not be verified",ex);
            SetStatus("The launcher update could not be verified: " + ex.Message);
            return;
        }
        string ready = InjectorHandoff.ReadyFile(RuntimeRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(ready)!);
        long startTicks;
        try { using var process = Process.GetCurrentProcess(); startTicks = process.StartTime.ToUniversalTime().Ticks; }
        catch (Exception ex) { log.Write("WARNING Launcher start time unavailable: " + ex.Message); startTicks = 0; }
        var request = new HandoffRequest(InjectorHandoff.UpdaterPath(RuntimeRoot),verified.Folder,RuntimeRoot,verified.ManifestSha256,
            verified.Requirement.Branch,verified.Manifest.Version,ready,Environment.ProcessId,startTicks);
        SetStatus("Waiting for the updater to verify the launcher payload…");
        HandoffResult result = await InjectorHandoff.RunAsync(request,token);
        if (result.Ready)
        {
            // The updater owns the installed-payload receipt: it writes it after
            // successful completion of the copy. It does not write it on
            // failure, so the launcher must not pre-write an unapplied receipt.
            launcherUpdateApplied = true; pendingUpdateRestart = true;
            SetStatus("Launcher update verified; restarting the launcher.");
            return;
        }
        log.Write("Launcher update not applied: " + result.Detail);
        SetStatus(result.Detail);
    }

    // Accepting the update must not silently discard unsaved work: the restart
    // runs through the same guards the closing handler enforces, before the
    // payload is even verified. A definition save in flight or a kept editor
    // postpones the update; the payload stays published and is offered again.
    private async Task<bool> ConfirmLauncherUpdateCanClose()
    {
        if (buildingEditor is { } editor && !editor.IsClosed && !buildingEditorCloseConfirmed)
        {
            if (!await editor.TryCloseAsync())
            {
                SetStatus("Launcher update postponed: the building editor is still open.");
                return false;
            }
            buildingEditorCloseConfirmed = true;
        }
        if (savingDefinition)
        {
            SetStatus("Wait for the definition save to finish before updating the launcher.");
            return false;
        }
        if (definitionDirty?.Invoke() == true)
        {
            var discarded = new TaskCompletionSource<bool>();
            await ConfirmDefinitionLeave(() => discarded.TrySetResult(true));
            // ConfirmDefinitionLeave only invokes the callback when the user
            // really discards; keeping the edits leaves the update postponed.
            if (!discarded.Task.IsCompleted)
            {
                SetStatus("Launcher update postponed: the unsaved definition changes were kept.");
                return false;
            }
        }
        return true;
    }
}
