using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WorldOverhaul.Injector;

internal sealed class DownloadCallback : IDisposable
{
    // Pinned Windows steam_api64.dll CCallbackBase ABI; see launcher research.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Run(nint self,nint payload);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RunResult(nint self,nint payload,[MarshalAs(UnmanagedType.I1)] bool failed,ulong call);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Size(nint self);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Register(nint self,int id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Unregister(nint self);
    private readonly Run run;
    private readonly RunResult result;
    private readonly Size size;
    private readonly Unregister unregister;
    private nint instance, vtable;
    private readonly Dictionary<ulong,int> completed = [];
    public DownloadCallback(nint library)
    {
        unregister = Marshal.GetDelegateForFunctionPointer<Unregister>(NativeLibrary.GetExport(library,"SteamAPI_UnregisterCallback"));
        run = (_,p) => Receive(p);
        result = (_,p,failed,_) => { if (!failed) Receive(p); else SessionLog.Current?.Write("WARNING Download callback reported an I/O failure; no success accepted."); };
        size = _ => 24;
        vtable = Marshal.AllocHGlobal(24); instance = Marshal.AllocHGlobal(16);
        Marshal.WriteIntPtr(vtable,0,Marshal.GetFunctionPointerForDelegate(result));
        Marshal.WriteIntPtr(vtable,8,Marshal.GetFunctionPointerForDelegate(run));
        Marshal.WriteIntPtr(vtable,16,Marshal.GetFunctionPointerForDelegate(size));
        Marshal.WriteInt64(instance,0,0); Marshal.WriteInt64(instance,8,0); Marshal.WriteIntPtr(instance,vtable);
        Marshal.GetDelegateForFunctionPointer<Register>(NativeLibrary.GetExport(library,"SteamAPI_RegisterCallback"))(instance,3406);
        SessionLog.Current?.Write("DownloadItemResult callback registered: id=3406; payloadSize=24; Windows x64 ABI");
    }
    private void Receive(nint payload)
    {
        try
        {
            if (payload == 0) { SessionLog.Current?.Write("WARNING Null DownloadItemResult payload ignored."); return; }
            uint appId = (uint)Marshal.ReadInt32(payload,0);
            ulong id = (ulong)Marshal.ReadInt64(payload,8);
            int code = Marshal.ReadInt32(payload,16);
            SessionLog.Current?.Write($"DownloadItemResult received: appId={appId}; workshopId={id}; result={code}; acceptedAppId={appId == SteamInventory.AppId}");
            if (appId == SteamInventory.AppId) completed[id] = code;
        }
        catch (Exception ex) { SessionLog.Current?.WriteException("HANDLED DownloadItemResult could not be decoded",ex); }
    }
    internal void Forget(ulong id) => completed.Remove(id);
    internal bool Take(ulong id,out int resultCode) => completed.Remove(id,out resultCode);
    public void Dispose()
    {
        if (instance == 0) return;
        unregister(instance); Marshal.FreeHGlobal(instance); Marshal.FreeHGlobal(vtable); instance = 0;
        GC.KeepAlive(run); GC.KeepAlive(result); GC.KeepAlive(size);
    }
}

internal static partial class SteamInventory
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool RequestDownload(nint self,ulong id,[MarshalAs(UnmanagedType.I1)] bool highPriority);

    // Shared by component items and the branch launcher payload: request the
    // download, then require both a DownloadItemResult callback and a current
    // installed state before reporting success.
    private static void WaitForDownload(nint library,nint ugc,ulong id,InjectorSettings settings,Stopwatch budget,Action pump,Func<ulong,uint> state,Action<string> report,DownloadCall progress,DownloadCallback callback)
    {
        var download = Marshal.GetDelegateForFunctionPointer<RequestDownload>(NativeLibrary.GetExport(library,"SteamAPI_ISteamUGC_DownloadItem"));
        callback.Forget(id);
        uint flags = state(id);
        var nextProgress = TimeSpan.Zero;
        var itemTimer = Stopwatch.StartNew();
        var inactivity = new DownloadInactivity();
        var diagnostics = new SteamDownloadDiagnostics(id);
        bool confirmed = false;
        string? previousProgress = null;
        void Snapshot(bool force = false)
        {
            bool known = progress(ugc,id,out ulong bytes,out ulong total);
            string? detail = diagnostics.Update(itemTimer.Elapsed,flags,confirmed,known,bytes,total,
                Math.Max(0,settings.SteamDownloadTimeoutSeconds - budget.Elapsed.TotalSeconds),force);
            if (detail != null) SessionLog.Current?.Write(detail);
            string message = known && total > 0 ? $"Downloading Workshop {id} · {bytes / 1048576.0:F1}/{total / 1048576.0:F1} MiB" : $"Waiting for Steam download · Workshop {id}";
            if (message != previousProgress) { report(message); previousProgress = message; }
            if (!force && inactivity.Expired(itemTimer.Elapsed,known,bytes))
                throw new SteamOperationException($"Steam made no download progress for 60 seconds on Workshop {id}. Check Steam downloads and your connection, then choose Check and repair installation.");
        }
        try
        {
            DownloadCompletion.Wait(id,() =>
                {
                    bool queued = download(ugc,id,false);
                    SessionLog.Current?.Write($"Workshop {id}: DownloadItem highPriority=false; queued={queued}");
                    if (!queued) pump(); return queued;
                },pump,
                () => callback.Take(id,out int result) ? result : null,() => Current(flags = state(id)),
                () => budget.Elapsed.TotalSeconds >= settings.SteamDownloadTimeoutSeconds,() => Thread.Sleep(50),() =>
                {
                    if (itemTimer.Elapsed >= nextProgress) { Snapshot(); nextProgress = itemTimer.Elapsed + TimeSpan.FromSeconds(1); }
                },(received,_) => confirmed = received);
            Snapshot(force:true);
            report($"Workshop {id} · download confirmed");
        }
        catch (Exception ex)
        {
            // Last snapshot is already in the log. Avoid further native calls after a failure.
            SessionLog.Current?.WriteException($"ERROR Workshop {id} download; elapsedMs={itemTimer.ElapsedMilliseconds}; state={DescribeState(flags)}; callbackConfirmed={confirmed}; lastSnapshot={diagnostics.LastSnapshot}",ex);
            throw;
        }
    }

    private static void DownloadRequired(nint library,nint ugc,InjectorSettings settings,ulong injectorId,Action pump,Func<ulong,uint> state,Func<ulong,string> folder,Action<string> report,DownloadCall progress)
    {
        if (settings.RequiredWorkshopIds.Count == 0 && injectorId == 0) return;
        using var callback = new DownloadCallback(library);
        var budget = Stopwatch.StartNew();
        foreach (ulong id in settings.RequiredWorkshopIds.Order())
        {
            if(settings.IsDev && settings.RequiredWorkshopMods[id] == RequiredWorkshopType.Component) continue;
            pump(); uint flags = state(id);
            bool needsDownload = !Current(flags);
            SessionLog.Current?.Write($"Workshop {id}: initialState={DescribeState(flags)}; type={settings.RequiredWorkshopMods[id]}; expectedVersion={settings.ComponentVersions.GetValueOrDefault(id,"n/a")}; needsDownload={needsDownload}");
            if (!needsDownload && settings.RequiredWorkshopMods[id] == RequiredWorkshopType.Component)
            {
                if (!settings.ComponentVersions.TryGetValue(id,out string? expected)) throw new IOException($"Component {id} has no expected version. Refresh Workshop rules or configure its version.");
                try { string installed=folder(id); BranchReleases.VerifyPackage(new(installed,ComponentManifest.Read(installed,id,expected)),settings.BranchDlls); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException)
                {
                    SessionLog.Current?.WriteException($"HANDLED Workshop {id} installed manifest check failed; requesting download",ex);
                    needsDownload = true;
                }
            }
            if (!needsDownload) { report($"Workshop {id} · installed and current according to Steam"); continue; }
            WaitForDownload(library,ugc,id,settings,budget,pump,state,report,progress,callback);
        }
        // Steam's cached Installed/current flags can outlive a newly published
        // launcher release. Compare the actual package with the feed as we do
        // for components, so Resync can recover instead of rejecting it forever.
        if (injectorId != 0)
        {
            pump(); uint flags = state(injectorId);
            bool needsDownload = !Current(flags);
            if (!needsDownload)
            {
                var feed = InjectorVersionFeed.Download(settings,CancellationToken.None).GetAwaiter().GetResult();
                var requirement = InjectorUpdate.Requirement(settings,feed);
                if (requirement == null || requirement.WorkshopId != injectorId)
                    throw new IOException("Launcher feed changed during preparation. Resync to retry.");
                try { InjectorPackage.Verify(InjectorPackage.Read(folder(injectorId),requirement)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
                {
                    SessionLog.Current?.WriteException($"HANDLED Launcher {injectorId} installed package check failed; requesting download",ex);
                    needsDownload = true;
                }
            }
            SessionLog.Current?.Write($"Launcher payload {injectorId}: initialState={DescribeState(flags)}; needsDownload={needsDownload}");
            if (!needsDownload) report($"Launcher payload {injectorId} · downloaded and verified");
            else WaitForDownload(library,ugc,injectorId,settings,budget,pump,state,report,progress,callback);
        }
    }
    internal static bool Current(uint flags) => (flags & 5) == 5 && (flags & (2u | 8u | 16u | 32u)) == 0;
    internal static string DescribeState(uint flags) => $"0x{flags:X8} [{new WorkshopItem(0,flags,"",0,0,0,0).Status}]";
}

internal static class DownloadCompletion
{
    internal static void Wait(ulong id,Func<bool> request,Action pump,Func<int?> result,Func<bool> current,Func<bool> expired,Action wait,Action progress,Action<bool,bool>? observe = null)
    {
        if (expired()) throw new IOException("Steam download preparation timed out before requesting " + id);
        if (!request()) throw new SteamOperationException(SteamFailure.QueueFailed, new IOException($"Steam DownloadItem returned false for Workshop {id}."));
        bool confirmed = false;
        while (true)
        {
            pump();
            if (result() is { } code)
            {
                if (code != 1) throw new SteamOperationException(code is 3 or 21 ? SteamFailure.StartSteam
                    : $"Steam could not download Workshop {id} (result {code}). See Diagnostics, then retry.",
                    new IOException($"Steam download {id} failed with result {code}."),code is 3 or 21);
                confirmed = true;
            }
            bool installedCurrent = current();
            observe?.Invoke(confirmed,installedCurrent);
            if (confirmed && installedCurrent) return;
            if (expired()) throw new IOException($"Workshop {id}: download confirmation timed out; callbackConfirmed={confirmed}; installedCurrent={installedCurrent}. Steam may continue downloading; retry preparation when ready.");
            progress(); wait();
        }
    }
}

// Track transferred bytes, not polling activity, changing totals or state chatter.
internal sealed class DownloadInactivity
{
    private ulong highWaterBytes;
    private TimeSpan lastProgress;
    internal bool Expired(TimeSpan elapsed,bool known,ulong bytes)
    {
        if (known && bytes > highWaterBytes) { highWaterBytes = bytes; lastProgress = elapsed; }
        return elapsed - lastProgress >= TimeSpan.FromSeconds(60);
    }
}

internal sealed class SteamDownloadDiagnostics(ulong id)
{
    private (uint,bool,bool,ulong,ulong)? previous;
    private TimeSpan lastChange, lastReport;
    private ulong? lastBytes, lastTotal;
    internal string LastSnapshot { get; private set; } = "not sampled";
    internal string? Update(TimeSpan elapsed,uint state,bool confirmed,bool known,ulong bytes,ulong total,double remaining,bool force = false)
    {
        var sample = (state,confirmed,known,known ? bytes : 0,known ? total : 0);
        bool changed = previous != sample;
        bool stateChanged = previous == null || previous.Value.Item1 != state || previous.Value.Item2 != confirmed || previous.Value.Item3 != known;
        if (changed) { previous = sample; lastChange = elapsed; }
        if (known) { lastBytes = bytes; lastTotal = total; }
        string waiting = confirmed ? (SteamInventory.Current(state) ? "none" : "current installed state") :
            (SteamInventory.Current(state) ? "DownloadItemResult callback" : "DownloadItemResult callback and current installed state");
        LastSnapshot = FormattableString.Invariant($"Workshop {id}: state={SteamInventory.DescribeState(state)}; callbackConfirmed={confirmed}; waitingFor={waiting}; downloadInfoAvailable={known}; lastReportedBytes={lastBytes}/{lastTotal}; elapsedSeconds={elapsed.TotalSeconds:F1}; unchangedSeconds={(elapsed-lastChange).TotalSeconds:F1}; budgetRemainingSeconds={remaining:F1}");
        if (!force && !stateChanged && elapsed - lastReport < TimeSpan.FromSeconds(30)) return null;
        lastReport = elapsed;
        return LastSnapshot;
    }
}
