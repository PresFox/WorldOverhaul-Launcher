using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal sealed record WorkshopItem(ulong Id, uint State, string Folder, ulong Bytes, uint InstalledAt, ulong Downloaded, ulong DownloadTotal)
{
    public string Status => State == 0 ? "Unknown" : string.Join(", ", new[] { (1u, "Subscribed"), (2u, "Legacy"), (4u, "Installed"), (8u, "Needs update"), (16u, "Downloading"), (32u, "Download pending") }.Where(x => (State & x.Item1) != 0).Select(x => x.Item2));
}
internal sealed record SteamDlc(uint AppId, string Name, bool Available, bool Installed);
internal sealed record SteamResult(uint AppId, string Interface, List<WorkshopItem> Items, List<RequiredSubscription>? RequiredSubscriptions = null, List<SteamDlc>? Dlcs = null);

internal static partial class SteamInventory
{
    public const uint AppId = 784150;
    // Steam and its saved inventory may retain the old library spelling after a
    // drive move. Normalize roots, leaving unavailable/downloading items alone.
    internal static SteamResult NormalizeFolders(SteamResult inventory) => inventory with {
        Items = inventory.Items.Select(item => Directory.Exists(item.Folder)
            ? item with { Folder = InstallationPaths.ResolveDirectory(item.Folder) } : item).ToList()
    };
    // These exports dispatch through UGC012. Pin the inspected DLL instead of guessing newer ABIs.
    public const string SteamHash = "E61AC9A9AC216D56ABC70AAEEFEDC11708EF45AA1AA48F1DD313ADFD9AA99150";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool Init();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void VoidCall();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int UserCall();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool LoggedOnCall(nint self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint GetInterface(int user, [MarshalAs(UnmanagedType.LPUTF8Str)] string version);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint CountCall(nint self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint ListCall(nint self, [Out] ulong[] ids, uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint StateCall(nint self, ulong id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool InstallCall(nint self, ulong id, out ulong bytes, [Out] byte[] folder, uint size, out uint timestamp);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool DownloadCall(nint self, ulong id, out ulong downloaded, out ulong total);
    // ISteamApps flat exports: int count/index/buffer size, uint AppId_t and one-byte native bools.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DlcCountCall(nint self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool DlcDataCall(nint self, int index, out uint appId, [MarshalAs(UnmanagedType.I1)] out bool available, [Out] byte[] name, int nameSize);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private delegate bool DlcInstalledCall(nint self, uint appId);

    public static SteamResult Query(string gameRoot) => QueryCore(gameRoot, null);
    public static SteamResult QueryDlcs(string gameRoot) => QueryCore(gameRoot, null, dlcsOnly:true);

    public static SteamResult EnsureRequired(string gameRoot, bool prepare = false, bool retire = false, ulong launcherWorkshopId = 0,
        bool refreshLauncher = false, IReadOnlySet<ulong>? currentComponents = null)
    {
        GameLaunch.ValidateGameVersion(gameRoot);
        var config = InjectorConfiguration.LoadOrCreate(Path.Combine(gameRoot,"WorldOverhaul"));
        return QueryCore(gameRoot, launcherWorkshopId != 0 ? LauncherOnlySettings(config.Settings,launcherWorkshopId) : config.Settings,
            prepare,retire,refreshLauncher:launcherWorkshopId != 0 && refreshLauncher,currentComponents:currentComponents);
    }

    internal static InjectorSettings LauncherOnlySettings(InjectorSettings settings,ulong workshopId) => settings with { RequiredWorkshopMods = settings.RequiredWorkshopMods.Clear(), InjectorWorkshopId = workshopId };

    private static SteamResult QueryCore(string gameRoot, InjectorSettings? requiredSettings,bool prepare = false,bool retire = false,
        bool dlcsOnly = false,bool refreshLauncher = false,IReadOnlySet<ulong>? currentComponents = null)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) throw new PlatformNotSupportedException("Run the Windows x64 injector in Windows or the game's Wine/Proton environment.");
        gameRoot = InstallationPaths.ResolveDirectory(gameRoot);
        SessionLog.Current?.Write($"Steam validation: gameRoot={gameRoot}; expectedAppId={AppId}; prepare={prepare}; requiredCount={requiredSettings?.RequiredWorkshopIds.Count ?? 0}; subscriptionTimeoutSeconds={requiredSettings?.SteamTimeoutSeconds}; downloadTimeoutSeconds={requiredSettings?.SteamDownloadTimeoutSeconds}");
        if (File.ReadAllText(Path.Combine(gameRoot, "steam_appid.txt")).Trim() != AppId.ToString()) throw new InvalidDataException("The selected installation must contain steam_appid.txt with 784150.");
        var path = Configuration.Within(gameRoot, "steam_api64.dll");
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        string actualHash = Convert.ToHexString(SHA256.HashData(stream));
        SessionLog.Current?.Write($"Steam DLL: path={path}; sha256={actualHash}; expectedSha256={SteamHash}");
        if (actualHash != SteamHash) throw new InvalidDataException("Unverified Steam DLL version; update the typed binding before querying this version.");
        Environment.CurrentDirectory = gameRoot; // Only in this disposable helper, never the UI process.
        nint library = NativeLibrary.Load(path);
        bool initialized = false;
        T Export<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
        var shutdown = Export<VoidCall>("SteamAPI_Shutdown");
        try
        {
            SessionLog.Current?.Write("SteamAPI_Init starting");
            initialized = Export<Init>("SteamAPI_Init")();
            SessionLog.Current?.Write($"SteamAPI_Init returned {initialized}");
            if (!initialized) throw new SteamOperationException(SteamFailure.StartSteam,
                new IOException("SteamAPI_Init returned false. Check ownership, user/elevation and the game's Wine/Proton environment."),true);
            var getInterface = Export<GetInterface>("SteamInternal_FindOrCreateUserInterface");
            int user = Export<UserCall>("SteamAPI_GetHSteamUser")();
            var ugc = dlcsOnly ? 0 : getInterface(user, "STEAMUGC_INTERFACE_VERSION012");
            var utils = getInterface(user, "SteamUtils009");
            var steamUser = getInterface(user, "SteamUser020");
            SessionLog.Current?.Write($"Steam interfaces: UGC012 available={ugc != 0}; Utils009 available={utils != 0}; User020 available={steamUser != 0}");
            if (steamUser == 0) throw new SteamOperationException(SteamFailure.StartSteam,new IOException("SteamUser020 unavailable."),true);
            var loggedOn = Export<LoggedOnCall>("SteamAPI_ISteamUser_BLoggedOn");
            void CheckConnection()
            {
                if (!loggedOn(steamUser))
                {
                    SessionLog.Current?.Write("ERROR Steam connection predicate: BLoggedOn=false");
                    throw new SteamOperationException(SteamFailure.StartSteam,new IOException("ISteamUser::BLoggedOn returned false."),true);
                }
            }
            if ((!dlcsOnly && ugc == 0) || utils == 0) throw new IOException("Steam did not provide the required UGC012 / Utils009 interfaces.");
            uint actualId = Export<CountCall>("SteamAPI_ISteamUtils_GetAppID")(utils);
            if (actualId != AppId) throw new IOException($"Steam initialized for unexpected App ID {actualId}; expected {AppId}.");
            var nativeCallbacks = Export<VoidCall>("SteamAPI_RunCallbacks");
            void callbacks() { nativeCallbacks(); CheckConnection(); }
            callbacks();
            SessionLog.Current?.Write($"Steam connection verified: appId={actualId}; BLoggedOn=true; callbacks pumped");
            if (dlcsOnly)
            {
                var apps = getInterface(user, "STEAMAPPS_INTERFACE_VERSION008");
                if (apps == 0) throw new IOException("SteamApps008 unavailable.");
                var dlcCount = Export<DlcCountCall>("SteamAPI_ISteamApps_GetDLCCount");
                var dlcData = Export<DlcDataCall>("SteamAPI_ISteamApps_BGetDLCDataByIndex");
                var dlcInstalled = Export<DlcInstalledCall>("SteamAPI_ISteamApps_BIsDlcInstalled");
                int total = dlcCount(apps);
                if (total < 0 || total > 10000) throw new IOException("Unreasonable Steam DLC count.");
                var dlcs = new List<SteamDlc>();
                for (int index = 0; index < total; index++)
                {
                    callbacks();
                    var name = new byte[4096];
                    if (!dlcData(apps, index, out uint id, out bool available, name, name.Length))
                        throw new IOException($"Steam DLC enumeration failed at index {index}; refresh again.");
                    int end = Array.IndexOf(name, (byte)0);
                    if (end < 0) throw new IOException("Unterminated Steam DLC name.");
                    dlcs.Add(new(id, Encoding.UTF8.GetString(name, 0, end), available, dlcInstalled(apps, id)));
                }
                SessionLog.Current?.Write($"Steam DLC inventory: count={dlcs.Count}");
                return new(actualId, "SteamApps008", [], Dlcs:dlcs);
            }
            var count = Export<CountCall>("SteamAPI_ISteamUGC_GetNumSubscribedItems");
            var list = Export<ListCall>("SteamAPI_ISteamUGC_GetSubscribedItems");
            var state = Export<StateCall>("SteamAPI_ISteamUGC_GetItemState");
            var install = Export<InstallCall>("SteamAPI_ISteamUGC_GetItemInstallInfo");
            var progress = Export<DownloadCall>("SteamAPI_ISteamUGC_GetItemDownloadInfo");
            ulong[] ids = []; uint returned = 0;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint n = count(ugc); if (n > 100000) throw new IOException("Unreasonable Steam subscription count.");
                ids = new ulong[n]; returned = n == 0 ? 0 : list(ugc, ids, n);
                if (returned > n) throw new IOException("Steam returned an invalid subscription count.");
                if (count(ugc) <= n) break;
                if (attempt == 2) throw new IOException("Subscriptions changed during enumeration; refresh again.");
            }
            var subscribed = ids.Take((int)returned).ToHashSet();
            SessionLog.Current?.Write($"Steam inventory: subscribedCount={subscribed.Count}");
            // The branch launcher payload is a Workshop item like the components,
            // but it is never a component/content requirement: it is subscribed and
            // downloaded for the standalone updater to verify and install. Development mode keeps the local launcher.
            ulong injectorId = requiredSettings is { IsDev: false } ? requiredSettings.InjectorWorkshopId : 0;
            List<RequiredSubscription>? subscriptions = null;
            if (requiredSettings != null && !retire)
            {
                var steam = new NativeSubscriptions(library,ugc,utils,callbacks,id => subscribed.Contains(id) || (state(ugc,id) & 1) != 0);
                var elapsed = Stopwatch.StartNew();
                var ensureIds = requiredSettings.RequiredWorkshopMods.Where(p=>!requiredSettings.IsDev||p.Value==RequiredWorkshopType.Content).Select(p=>p.Key).ToList();
                if (injectorId != 0) ensureIds.Add(injectorId);
                subscriptions = RequiredSubscriptions.Ensure(ensureIds,steam,
                    () => elapsed.Elapsed.TotalSeconds >= requiredSettings.SteamTimeoutSeconds - 2, () => Thread.Sleep(50),message => SessionLog.Current?.Write(message));
                // The subscription callback can precede the inventory list update.
                foreach (var item in subscriptions.Where(x => x.Satisfied)) subscribed.Add(item.Id);
                if (prepare && subscriptions.Any(x => !x.Satisfied))
                    throw new SteamOperationException(subscriptions.Any(x => x.ResultCode is 3 or 21)
                        ? SteamFailure.StartSteam : "Steam could not complete the required subscriptions. See Diagnostics, then click Prepare / retry.",
                        new IOException("Required subscriptions are unresolved: " + string.Join("; ",subscriptions.Where(x => !x.Satisfied).Select(x => $"{x.Id}: {x.Detail}"))),
                        subscriptions.Any(x => x.ResultCode is 3 or 21));
            }
            if(retire && requiredSettings != null && !requiredSettings.IsDev) {
                GameLaunch.EnsureNotRunning(gameRoot);
                BranchReleases.VerifyInstalled(Path.Combine(gameRoot,"WorldOverhaul"),requiredSettings);
                var remove = new NativeSubscriptions(library,ugc,utils,callbacks,id => (state(ugc,id)&1)!=0,remove:true);
                var retired = requiredSettings.RetiredWorkshopIds.Except(requiredSettings.RequiredWorkshopIds)
                    .Concat(requiredSettings.RetiredInjectorWorkshopIds.Where(x => x != injectorId)).Distinct().ToArray();
                RetiredSubscriptions.Remove(retired,remove,TimeSpan.FromSeconds(requiredSettings.SteamTimeoutSeconds-2));
                subscribed.ExceptWith(retired);
            }
            string InstalledFolder(ulong id)
            {
                var buffer = new byte[32768];
                uint flags = state(ugc,id);
                if (!Current(flags) || !install(ugc,id,out _,buffer,(uint)buffer.Length,out _)) throw new IOException($"Workshop {id} has no current installed folder; state={DescribeState(flags)}.");
                int end = Array.IndexOf(buffer,(byte)0); if (end < 0) throw new IOException("Unterminated Steam installation path.");
                string folder = Encoding.UTF8.GetString(buffer,0,end);
                SessionLog.Current?.Write($"Workshop {id}: installedFolder={folder}; exists={Directory.Exists(folder)}; state={DescribeState(flags)}");
                return InstallationPaths.ResolveDirectory(folder);
            }
            if (prepare && requiredSettings != null)
                DownloadRequired(library,ugc,requiredSettings,injectorId,callbacks,id => state(ugc,id),InstalledFolder,
                    message => Console.WriteLine("PROGRESS " + message),progress,refreshLauncher,currentComponents);
            var items = new List<WorkshopItem>();
            foreach (ulong id in subscribed.Order())
            {
                callbacks(); uint flags = state(ugc, id); var folder = new byte[32768];
                string installedFolder = ""; ulong bytes = 0; uint timestamp = 0;
                if (Current(flags) && install(ugc, id, out bytes, folder, (uint)folder.Length, out timestamp))
                {
                    int end = Array.IndexOf(folder, (byte)0); if (end < 0) throw new IOException("Unterminated Steam installation path.");
                    installedFolder = Encoding.UTF8.GetString(folder, 0, end);
                }
                progress(ugc, id, out var downloaded, out var total);
                items.Add(new(id, flags, installedFolder, bytes, timestamp, downloaded, total));
            }
            return NormalizeFolders(new(actualId, "UGC012", items, subscriptions));
        }
        finally { if (initialized) { SessionLog.Current?.Write("SteamAPI_Shutdown starting"); shutdown(); } NativeLibrary.Free(library); }
    }

    public static ProcessStartInfo SelfStart(string gameRoot, string command, ulong launcherWorkshopId = 0, bool refreshLauncher = false,
        IReadOnlySet<ulong>? currentComponents = null)
    {
        string executable = Environment.ProcessPath ?? throw new IOException("Cannot locate injector executable.");
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = gameRoot, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        // A non-Steam shortcut can supply its own app identity. Pin only this
        // disposable helper to the game; retain the parent's environment.
        string appId = AppId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        info.Environment["SteamAppId"] = appId;
        info.Environment["SteamGameId"] = appId;
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) info.ArgumentList.Add(typeof(Program).Assembly.Location);
        info.ArgumentList.Add(command); info.ArgumentList.Add("--game-root"); info.ArgumentList.Add(gameRoot);
        if (launcherWorkshopId != 0) { info.ArgumentList.Add("--launcher-workshop-id"); info.ArgumentList.Add(launcherWorkshopId.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        if (launcherWorkshopId != 0 && refreshLauncher) info.ArgumentList.Add("--refresh-launcher");
        if (command == "--steam-prepare" && currentComponents is { Count: > 0 })
        {
            info.ArgumentList.Add("--current-components");
            info.ArgumentList.Add(string.Join(",",currentComponents));
        }
        return info;
    }
    public static Task<SteamResult> QueryIsolated(string gameRoot, CancellationToken token, int timeoutSeconds, bool ensureRequired = false,bool prepare = false,Action<string>? report = null,bool retire = false,ulong launcherWorkshopId = 0,bool refreshLauncher = false,
        IReadOnlySet<ulong>? currentComponents = null)
    {
        if (timeoutSeconds < 5 || timeoutSeconds > (prepare ? 7350 : 120)) throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));
        string mode = launcherWorkshopId != 0 ? "--steam-prepare-launcher" : retire ? "--steam-retire-branch" : prepare ? "--steam-prepare" : ensureRequired ? "--steam-ensure-required" : "--steam-inventory";
        var start = SelfStart(gameRoot,mode,launcherWorkshopId,refreshLauncher,currentComponents);
        return QueryHelper(start,mode,token,timeoutSeconds,ensureRequired || prepare || retire,report);
    }
    public static Task<SteamResult> QueryDlcsIsolated(string gameRoot, CancellationToken token, int timeoutSeconds = 20)
    {
        if (timeoutSeconds < 5 || timeoutSeconds > 120) throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));
        const string mode = "--steam-dlcs";
        return QueryHelper(SelfStart(gameRoot, mode), mode, token, timeoutSeconds, false);
    }
    internal static async Task<SteamResult> QueryHelper(ProcessStartInfo start,string mode,CancellationToken token,int timeoutSeconds,bool mayHaveSteamRequests,Action<string>? report = null)
    {
        void Diagnostic(string message) => SessionLog.Current?.Write(message);
        var timer = Stopwatch.StartNew();
        Diagnostic($"Steam helper starting: mode={mode}; executable={start.FileName}; workingDirectory={start.WorkingDirectory}; timeoutSeconds={timeoutSeconds}");
        using var process = Process.Start(start) ?? throw new IOException("Could not start Steam helper.");
        Diagnostic($"Steam helper started: pid={process.Id}; mode={mode}");
        var capture = new SteamHelperCapture(Diagnostic,report);
        using var drainCancellation = new CancellationTokenSource();
        var stdout = SteamHelperCapture.Drain(process.StandardOutput,capture.Output,drainCancellation.Token);
        var stderr = SteamHelperCapture.Drain(process.StandardError,capture.Error,drainCancellation.Token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            await Task.WhenAll(stdout,stderr).WaitAsync(TimeSpan.FromSeconds(5));
            Diagnostic($"Steam helper exited: pid={process.Id}; exitCode={process.ExitCode}; durationMs={timer.ElapsedMilliseconds}; inventoryReceived={capture.FinalJson != null}");
            if (process.ExitCode != 0) throw SteamFailure.FromProcess(process.ExitCode,capture.FailureReport,capture.StderrTail);
            var json = capture.FinalJson ?? throw new IOException("Steam helper returned no inventory.");
            return JsonSerializer.Deserialize<SteamResult>(json) ?? throw new IOException("Invalid Steam inventory.");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            string reason = token.IsCancellationRequested ? "cancelled by caller" : $"timed out after {timeoutSeconds}s";
            bool stopped = process.HasExited;
            try
            {
                if (!stopped) process.Kill(); // Only the helper instance we created.
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                stopped = true;
                await Task.WhenAll(stdout,stderr).WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception cleanup) { Diagnostic($"WARNING Steam helper cleanup: {cleanup.GetType().Name}: {cleanup.Message}"); }
            Diagnostic($"ERROR Steam helper {reason}; pid={process.Id}; stopped={stopped}; durationMs={timer.ElapsedMilliseconds}; lastDiagnostic={capture.LastDiagnostic}");
            throw new IOException($"Steam helper {reason}; helper stopped={stopped}." +
                (mayHaveSteamRequests ? " Steam requests may still complete; refresh to recheck." : ""),
                new IOException($"Last helper diagnostic: {capture.LastDiagnostic}\nStderr tail:\n{capture.StderrTail}"));
        }
        finally
        {
            drainCancellation.Cancel();
            try { await Task.WhenAll(stdout,stderr); }
            catch (Exception ex) { Diagnostic($"WARNING Steam helper pipe read failed: {ex.GetType().Name}: {ex.Message}"); }
        }
    }
}
