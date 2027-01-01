namespace WorldOverhaul.Injector;
public sealed partial class MainWindow
{
    private bool installationReady;
    private void UpdatePlay() { play.IsEnabled = installationReady && !busy && !monitoringGame; resync.IsEnabled = !busy && !monitoringGame; if(releaseBranchChoice != null)releaseBranchChoice.IsEnabled = !busy && !monitoringGame; }
    private void InvalidatePreparation() { installationReady = false; UpdatePlay(); }
    // Resync and Check and repair explicitly reapply the selected packages.
    private Task SyncWorkshopRules() => SelfTests.SuppressRemoteFeeds ? Task.CompletedTask :
        RunOperation(() => PrepareInstallation(overwriteCopyOnly:false,repair:true));
    private Task PrepareInstallation() => PrepareInstallation(overwriteCopyOnly: false);
    private Task PrepareInstallation(bool overwriteCopyOnly, string? selectedBranch = null, bool refreshWorkshop = false, bool repair = false) =>
        WithPreparationInputLocked(() => log.RunAsync("preparation",() => PrepareInstallationCore(overwriteCopyOnly, selectedBranch, refreshWorkshop,repair)));
    private async Task PrepareInstallationCore(bool overwriteCopyOnly, string? selectedBranch, bool refreshWorkshop, bool repair)
    {
        InvalidatePreparation();
        launcherPromptShown = false;
        var token = operationCancellation?.Token ?? lifetime.Token;
        SetStatus("Checking game version…");
        await log.RunAsync("installation.check-game-version",() => Task.Run(() => GameLaunch.ValidateGameVersion(gameRoot), token));
        token.ThrowIfCancellationRequested();
        GameLaunch.EnsureNotRunning(gameRoot);
        log.Write($"Preparation: gameRoot={gameRoot}; runtimeRoot={RuntimeRoot}; forceRefreshDefinitions={overwriteCopyOnly}");
        using var lease = log.Run("preparation.lock",() => RequiredPreparation.Acquire(RuntimeRoot));
        var config = injectorConfig;
        if (selectedBranch != null)
        {
            config.SelectBranch(selectedBranch);
            BuildNavigation();
        }
        if (refreshWorkshop)
        {
            await ReadWorkshopInventory(token);
            if (SelfTests.SuppressRemoteFeeds) return;
        }
        if(!SelfTests.SuppressRemoteFeeds && config.Settings.VersionUrl.Length==0)
            throw new IOException("The release catalogue URL is required for branch synchronization.");
        InjectorVersionInfo? branchFeed = null;
        if (!SelfTests.SuppressRemoteFeeds && config.Settings.VersionUrl.Length > 0)
        {
            SetStatus("Refreshing the release catalogue…");
            try {
                var requestedSettings = config.Settings;
                var version = await log.RunAsync("feed.version",() => InjectorVersionFeed.Download(requestedSettings,token));
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(config, injectorConfig) || config.Settings.VersionUrl != requestedSettings.VersionUrl)
                    throw new IOException("The installation or release catalogue changed during refresh.");
                branchFeed = version;
                log.Run("configuration.save-version",() => config.SaveVersion(version));
                UpdateSidebarCatalogue(version);
            }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is System.Net.Http.HttpRequestException or IOException or InvalidDataException or System.Text.Json.JsonException or OperationCanceledException)
            {
                log.WriteException("Version refresh failed",ex);
                throw new IOException("Cannot verify the selected branch. Resync when the version feed is available.",ex);
            }
        }
        // Check the whole selected catalogue before initiating any Steam subscription.
        var selected = branchFeed == null ? null : BranchReleases.PreparationComponents(config.Settings,branchFeed);
        // Verify/update the launcher before preparing component subscriptions or manifests.
        if (!SelfTests.SuppressRemoteFeeds && !config.Settings.IsDev && InjectorUpdate.Requirement(branchFeed) is { } launcherRequirement)
        {
            string launcherSnapshot = File.ReadAllText(config.FilePath);
            SetStatus("Checking the launcher update with Steam…");
            var launcherInventory = await log.RunAsync("steam.prepare-launcher",() => SteamInventory.QueryIsolated(gameRoot,token,
                config.Settings.SteamTimeoutSeconds + config.Settings.SteamDownloadTimeoutSeconds + 10,
                prepare:true,report:SetStatus,launcherWorkshopId:launcherRequirement.WorkshopId,
                refreshLauncher:retryLauncherDownload == launcherRequirement.WorkshopId));
            retryLauncherDownload = 0;
            if (!ReferenceEquals(config,injectorConfig) || File.ReadAllText(config.FilePath) != launcherSnapshot)
                throw new IOException("Injector configuration changed during launcher preparation. Resync to retry.");
            if (!await EnsureLauncherCurrent(config,branchFeed,launcherInventory)) return;
        }
        if (branchFeed != null) log.Run("configuration.save-branch-rules",() => config.SaveBranchRules(branchFeed));
        string snapshot = config.SavedText;
        var settings = config.Settings;
        var installed = settings.IsDev || selected == null ? null : await Task.Run(() =>
            new ComponentInstallRecord(RuntimeRoot,selected,force:repair || overwriteCopyOnly),token);
        log.Write($"Preparation configuration: path={config.FilePath}; requiredItems={settings.RequiredWorkshopIds.Count}; subscriptionTimeoutSeconds={settings.SteamTimeoutSeconds}; downloadTimeoutSeconds={settings.SteamDownloadTimeoutSeconds}");
        SetStatus("Checking required subscriptions and downloads with Steam…");
        var result = await log.RunAsync("steam.prepare",() => SteamInventory.QueryIsolated(gameRoot,token,
            settings.SteamTimeoutSeconds + settings.SteamDownloadTimeoutSeconds + 10,prepare: true,report: SetStatus,
            currentComponents:installed?.Current));
        inventory = result; workshopRefreshed = true;
        await log.RunAsync("workshop.cache",() => Task.Run(() => WorkshopCatalogue.Cache(RuntimeRoot,result)));
        void CheckConfiguration()
        {
            if (!ReferenceEquals(config,injectorConfig) || File.ReadAllText(config.FilePath) != snapshot)
                throw new IOException("Injector configuration changed during preparation. Retry using the updated configuration.");
        }
        CheckConfiguration();
        await Task.Run(() =>
        {
            var packages = log.Run("packages.validate-manifests",() => RequiredPreparation.Packages(settings,result,installed?.Current));
            var installer = log.Run("packages.inspect-installation",() => installed != null
                ? installed.Inspect(packages,settings.BranchDlls,token)
                : packages.Count == 0 ? null : ComponentInstaller.Inspect(RuntimeRoot,packages,settings.BranchDlls));
            log.Write($"Components: {installed?.Retained.Count() ?? 0} already installed, {installer?.PlannedComponents.Count ?? 0} to apply.");
            if (installer != null)
            {
                GameLaunch.EnsureNotRunning(gameRoot);
                if (overwriteCopyOnly) SetStatus("Force refresh: restoring Workshop definitions, including locally edited copy-only files…");
                CheckConfiguration();
                token.ThrowIfCancellationRequested();
                installed?.BeforeChanges();
                log.Run("packages.apply-and-verify",() => installer.Apply(SetStatus,token,overwriteCopyOnly));
                if (overwriteCopyOnly) SetStatus("Manifest refresh completed and files verified. Checking installation readiness…");
            }
            BranchReleases.VerifyInstalled(RuntimeRoot,settings);
            CheckConfiguration();
            token.ThrowIfCancellationRequested();
            installed?.Complete(installer);
            log.Run("workshop.sync-policy",() => RequiredPreparation.SyncRequiredContent(RuntimeRoot,settings));
            GameLaunch.EnsureNotRunning(gameRoot);
            log.Run("loader.prepare-policy",() => RequiredRuntime.PreparePolicy(RuntimeRoot));
            log.Run("installation.validate-game",() => GameLaunch.ValidateGameFiles(gameRoot));
        },token);
        CheckConfiguration();
        token.ThrowIfCancellationRequested();
        if(!settings.IsDev && (settings.RetiredWorkshopIds.Count>0 || settings.RetiredInjectorWorkshopIds.Count>0)) {
            SetStatus("Removing previous branch subscriptions…");
            inventory = await SteamInventory.QueryIsolated(gameRoot,token,settings.SteamTimeoutSeconds,retire:true);
            CheckConfiguration();
            config.ClearRetired();
            snapshot = config.SavedText;
        }
        SetStatus("Checking installed component DLLs…");
        await Task.Run(() => log.Run("packages.scan-bin",() =>
        {
            CheckConfiguration();
            PackageRegistryScan.Reconcile(RuntimeRoot,token,registry =>
            {
                RequiredRuntime.Validate(RuntimeRoot,registry);
                GameLaunch.EnsureNotRunning(gameRoot);
                CheckConfiguration();
            });
        }),token);
        installationReady = true;
        BuildNavigation();
        SetStatus(settings.IsDev ? "Development files preserved · ready to play" : "Installation prepared and verified · ready to play");
        statusbar.Text = "INSTALLATION READY · GAME NOT STARTED";
        if (currentPage is "workshop" or "components") Navigate(currentPage);

    }
    // The launcher payload is only offered once the branch Workshop item is
    // downloaded and its identity matches the feed's HTTPS digest. Development
    // mode never replaces the local launcher.
    private async Task<bool> EnsureLauncherCurrent(InjectorConfiguration config,InjectorVersionInfo? feed,SteamResult inventory)
    {
        var token = operationCancellation?.Token ?? lifetime.Token;
        var requirement = InjectorUpdate.Requirement(feed);
        string? payloadFolder = requirement is null ? null : inventory.Items.SingleOrDefault(x => x.Id == requirement.WorkshopId)?.Folder;
        await Task.Run(() => InjectorHandoff.RefreshUpdater(RuntimeRoot,payloadFolder,token),token);
        var plan = await Task.Run(() => LauncherUpdate.Plan(config.Settings,feed,payloadFolder,RuntimeRoot),token);
        await OfferLauncherUpdate(plan);
        return plan.Kind == InjectorUpdateKind.None;
    }
}
internal static class RequiredPreparation
{
    internal static FileStream Acquire(string root)
    {
        string path = Configuration.Within(root,"cache/gui_injector/preparation.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try { return File.Open(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
        catch (IOException ex) { throw new IOException("Cannot acquire preparation lock. Another injector may be preparing this installation.",ex); }
    }
    internal static List<ComponentPackage> Packages(InjectorSettings settings,SteamResult result,IReadOnlySet<ulong>? currentComponents = null)
    {
        if (result.AppId != SteamInventory.AppId) throw new IOException("Unexpected Steam application.");
        var packages = new List<ComponentPackage>();
        foreach (var (id,type) in settings.RequiredWorkshopMods.OrderBy(p => p.Key))
        {
            if(settings.IsDev && type==RequiredWorkshopType.Component) {
                SessionLog.Current?.Write($"Development mode: skipping Workshop component manifest {id}; using local files.");
                continue;
            }
            var item = result.Items.SingleOrDefault(x => x.Id == id);
            SessionLog.Current?.Write($"Validate required Workshop {id}: type={type}; expectedVersion={settings.ComponentVersions.GetValueOrDefault(id,"n/a")}; state={(item == null ? "missing inventory entry" : SteamInventory.DescribeState(item.State))}; installedFolder={item?.Folder}; folderExists={item != null && Directory.Exists(item.Folder)}");
            if (item == null || !SteamInventory.Current(item.State) || !Directory.Exists(item.Folder))
                throw new IOException($"Required Workshop {id} is not subscribed, installed and current.");
            if (type == RequiredWorkshopType.Content)
            {
                var content = WorkshopCatalogue.ReadItem(item);
                if (content.MetadataIssue != null) throw new IOException($"Required content {id}: {content.MetadataIssue}");
            }
            else
            {
                if (!settings.ComponentVersions.TryGetValue(id,out var version)) throw new IOException($"Required component {id} has no expected version.");
                if (currentComponents?.Contains(id) == true) continue;
                var package=new ComponentPackage(item.Folder,ComponentManifest.Read(item.Folder,id,version));
                BranchReleases.VerifyPackage(package,settings.BranchDlls);
                packages.Add(package);
            }
        }
        return packages;
    }
    internal static void SyncRequiredContent(string root,InjectorSettings settings)
    {
        var required = settings.RequiredWorkshopMods.Where(x => x.Value == RequiredWorkshopType.Content).Select(x => x.Key).ToArray();
        string path = Configuration.Within(root,"config/workshopmanager/workshop_manager.ini");
        string? original = File.Exists(path) ? File.ReadAllText(path) : null;
        var existing = Configuration.ReadWorkshop(original ?? "");
        var ids = existing.Ids.ToHashSet();
        var removedIncompatible = ids.Where(settings.IncompatibleWorkshopIds.Contains).Order().ToArray();
        ids.ExceptWith(required);
        ids.ExceptWith(removedIncompatible);
        if (original != null && ids.Count == existing.Ids.Count && existing.RequiredContentIds.SetEquals(required)) return;
        Configuration.SaveAtomic(path,WorkshopCatalogue.SerializeWhitelist(existing.Enabled,ids,existing.LoadWorkshopWip,required),original);
        if (removedIncompatible.Length > 0)
            SessionLog.Current?.Write("Removed incompatible Workshop IDs from the optional whitelist: " + string.Join(", ",removedIncompatible));
    }
}
