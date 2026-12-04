namespace WorldOverhaul.Injector;
public sealed partial class MainWindow
{
    private bool installationReady;
    private void UpdatePlay() { play.IsEnabled = installationReady && !busy && !monitoringGame; resync.IsEnabled = !busy && !monitoringGame; if(releaseBranchChoice != null)releaseBranchChoice.IsEnabled = !busy && !monitoringGame; }
    private void InvalidatePreparation() { installationReady = false; UpdatePlay(); }
    private Task SyncWorkshopRules() => SelfTests.SuppressRemoteFeeds ? Task.CompletedTask : RunOperation(PrepareInstallation);
    private Task PrepareInstallation() => PrepareInstallation(overwriteCopyOnly: false);
    private Task PrepareInstallation(bool overwriteCopyOnly) => log.RunAsync("preparation",() => PrepareInstallationCore(overwriteCopyOnly));
    private async Task PrepareInstallationCore(bool overwriteCopyOnly)
    {
        InvalidatePreparation();
        launcherPromptShown = false;
        GameLaunch.EnsureNotRunning(gameRoot);
        cancelPreparation.IsVisible = true;
        var token = operationCancellation?.Token ?? lifetime.Token;
        log.Write($"Preparation: gameRoot={gameRoot}; runtimeRoot={RuntimeRoot}; forceRefreshDefinitions={overwriteCopyOnly}");
        using var lease = log.Run("preparation.lock",() => RequiredPreparation.Acquire(RuntimeRoot));
        var config = injectorConfig;
        if(!SelfTests.SuppressRemoteFeeds && (config.Settings.VersionUrl.Length==0 || config.Settings.CompatibilityUrl.Length==0))
            throw new IOException("Version and Workshop feed URLs are required for branch synchronization.");
        InjectorVersionInfo? branchFeed = null;
        if (!SelfTests.SuppressRemoteFeeds && config.Settings.VersionUrl.Length > 0)
        {
            SetStatus("Refreshing injector version information…");
            try {
                var version = await log.RunAsync("feed.version",() => InjectorVersionFeed.Download(config.Settings,token));
                branchFeed = version;
                log.Run("configuration.save-version",() => config.SaveVersion(version));
                if (InjectorUpdate.LegacyReleasePrompt(config.Settings,version)) _ = OfferReleaseUpdate(version,config);
            }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is System.Net.Http.HttpRequestException or IOException or InvalidDataException or System.Text.Json.JsonException or OperationCanceledException)
            {
                log.WriteException("Version refresh failed",ex);
                throw new IOException("Cannot verify the selected branch. Resync when the version feed is available.",ex);
            }
        }
        // Verify/update the launcher before even preparing component subscriptions or manifests.
        if (!SelfTests.SuppressRemoteFeeds && !config.Settings.IsDev)
        {
            if (InjectorUpdate.Requirement(config.Settings,branchFeed) is { } launcherRequirement)
            {
                string launcherSnapshot = File.ReadAllText(config.FilePath);
                SetStatus("Checking the launcher update with Steam…");
                var launcherInventory = await log.RunAsync("steam.prepare-launcher",() => SteamInventory.QueryIsolated(gameRoot,token,
                    config.Settings.SteamTimeoutSeconds + config.Settings.SteamDownloadTimeoutSeconds + 10,
                    prepare:true,report:SetStatus,launcherWorkshopId:launcherRequirement.WorkshopId));
                if (!ReferenceEquals(config,injectorConfig) || File.ReadAllText(config.FilePath) != launcherSnapshot)
                    throw new IOException("Injector configuration changed during launcher preparation. Resync to retry.");
                if (!await EnsureLauncherCurrent(config,branchFeed,launcherInventory)) return;
            }
            else if (branchFeed is null || ReleaseVersions.Parse(branchFeed.Version) > ReleaseVersions.Parse(InjectorBuild.Display))
            {
                SetStatus("Update the launcher using the latest installer before updating mods or playing.");
                return;
            }
        }
        if(config.Settings.ReleaseBranch=="experimental")
        {
            if(branchFeed is null)throw new IOException("The launcher version feed must be verified before preparing Experimental.");
            SetStatus("Refreshing Experimental packages…");
            var experimental=await log.RunAsync("feed.experimental",()=>ExperimentalFeed.Download(config.Settings,token));
            branchFeed=ExperimentalFeed.WithComponents(branchFeed,experimental);
        }
        if (config.Settings.CompatibilityUrl.Length > 0)
        {
            SetStatus("Refreshing Workshop requirements…");
            // Failure preserves the INI but cannot establish that its release versions are current.
            var rules = await log.RunAsync("feed.workshop-rules",() => WorkshopRulesFeed.Download(config.Settings.CompatibilityUrl,token,backupUrl: config.Settings.BackupFeedUrl(config.Settings.CompatibilityUrl)));
            if(branchFeed == null && !SelfTests.SuppressRemoteFeeds)throw new IOException("A version feed is required to prepare branch packages.");
            if(branchFeed != null)log.Run("configuration.save-branch-rules",() => config.SaveBranchRules(branchFeed,rules));
            else log.Run("configuration.save-workshop-rules",() => config.SaveWorkshopRules(rules));
        }
        string snapshot = File.ReadAllText(config.FilePath);
        var settings = config.Settings;
        log.Write($"Preparation configuration: path={config.FilePath}; requiredItems={settings.RequiredWorkshopIds.Count}; subscriptionTimeoutSeconds={settings.SteamTimeoutSeconds}; downloadTimeoutSeconds={settings.SteamDownloadTimeoutSeconds}");
        SetStatus("Checking required subscriptions and downloads with Steam…");
        var result = await log.RunAsync("steam.prepare",() => SteamInventory.QueryIsolated(gameRoot,token,
            settings.SteamTimeoutSeconds + settings.SteamDownloadTimeoutSeconds + 10,prepare: true,report: SetStatus));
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
            var packages = log.Run("packages.validate-manifests",() => RequiredPreparation.Packages(settings,result));
            var installer = log.Run("packages.inspect-installation",() => ComponentInstaller.Inspect(RuntimeRoot,packages,settings.BranchDlls,experimental:settings.ReleaseBranch=="experimental"&&!settings.IsDev));
            if (packages.Count > 0) GameLaunch.EnsureNotRunning(gameRoot);
            if (overwriteCopyOnly && !settings.IsDev) SetStatus("Force refresh: restoring all manifest files, including locally edited copy-only definitions…");
            log.Run("packages.apply-and-verify",() => installer.Apply(SetStatus,token,overwriteCopyOnly));
            if (overwriteCopyOnly && !settings.IsDev) SetStatus("Manifest refresh completed and files verified. Checking installation readiness…");
            BranchReleases.VerifyInstalled(RuntimeRoot,settings);
            CheckConfiguration();
            token.ThrowIfCancellationRequested();
            log.Run("workshop.sync-policy",() => RequiredPreparation.SyncRequiredContent(RuntimeRoot,settings));
            GameLaunch.EnsureNotRunning(gameRoot);
            log.Run("loader.prepare-policy",() => RequiredRuntime.PreparePolicy(RuntimeRoot));
            log.Run("catalogue.generate-marking-profiles",() => RoadMarkingLibrary.GenerateProfiles(RuntimeRoot));
            log.Run("installation.validate",() => GameLaunch.Validate(gameRoot,settings.ReleaseBranch));
        },token);
        CheckConfiguration();
        token.ThrowIfCancellationRequested();
        if(!settings.IsDev && (settings.RetiredWorkshopIds.Count>0 || settings.RetiredInjectorWorkshopIds.Count>0)) {
            SetStatus("Removing previous branch subscriptions…");
            inventory = await SteamInventory.QueryIsolated(gameRoot,token,settings.SteamTimeoutSeconds,retire:true);
            CheckConfiguration();config.ClearRetired();
        }
        installationReady = true;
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
        var requirement = InjectorUpdate.Requirement(config.Settings,feed);
        string? payloadFolder = requirement is null ? null : inventory.Items.SingleOrDefault(x => x.Id == requirement.WorkshopId)?.Folder;
        await Task.Run(() => InjectorHandoff.RefreshUpdater(RuntimeRoot,payloadFolder,token),token);
        var plan = await Task.Run(() => LauncherUpdate.Plan(config.Settings,feed,payloadFolder,RuntimeRoot),token);
        await OfferLauncherUpdate(plan,feed?.ReleaseUrl ?? "");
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
    internal static List<ComponentPackage> Packages(InjectorSettings settings,SteamResult result)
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
        // Remove only current requirements from the optional list, including entries
        // inserted by the older injector. Unrelated user selections remain intact.
        bool changed = ids.RemoveWhere(id => required.Contains(id)) > 0;
        if (!changed && existing.RequiredContentIds.SetEquals(required)) return;
        Configuration.SaveAtomic(path,WorkshopCatalogue.SerializeWhitelist(existing.Enabled,ids,existing.LoadWorkshopWip,required),original);
    }
}
