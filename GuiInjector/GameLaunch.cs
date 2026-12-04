using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class GameLaunch
{
    public const string SupportedGameHash = "296644A9F207D609031FC2AE73FED2DCB34619A1D55A35D1C7B51965CE6841B8";
    public static void VerifyPe64(string path)
    {
        using var stream = File.OpenRead(path); using var reader = new BinaryReader(stream);
        if (stream.Length < 64 || reader.ReadUInt16() != 0x5A4D) throw new InvalidDataException("Not a PE file: " + path);
        stream.Position = 0x3c; int pe = reader.ReadInt32();
        if (pe < 64 || pe > stream.Length - 24) throw new InvalidDataException("Invalid PE header: " + path);
        stream.Position = pe;
        if (reader.ReadUInt32() != 0x4550 || reader.ReadUInt16() != 0x8664) throw new InvalidDataException("Expected a Windows x64 image: " + path);
    }
    public static string Hash(string path) { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
    public static void Validate(string gameRoot, string branch = "stable")
    {
        string game = Configuration.Within(gameRoot, "SOVIET64.exe"), loader = Configuration.Within(gameRoot, "WorldOverhaul/WorldOverhaulLoader.dll");
        VerifyPe64(game); VerifyPe64(loader);
        string gameHash = Hash(game);
        SessionLog.Current?.Write($"Game validation: path={game}; sha256={gameHash}; expectedSha256={SupportedGameHash}; loader={loader}; loaderSha256={Hash(loader)}");
        if (gameHash != SupportedGameHash) throw new IOException("This game build has not been validated for this launcher.");
        string runtime = Configuration.Within(gameRoot,"WorldOverhaul");
        RequiredRuntime.Validate(runtime,branch);
        if (branch.Equals("experimental",StringComparison.OrdinalIgnoreCase))
        {
            foreach (var entry in ExperimentalPackages.Parse(File.ReadAllText(Configuration.Within(runtime,ExperimentalPackages.FileName))).Where(x=>x.Enabled))
                VerifyPe64(Configuration.Within(runtime,entry.Binary));
        }
        else VerifyPe64(Configuration.Within(runtime,"bin/WorldOverhaul.dll"));
    }

    internal static void EnsureNotRunning(string gameRoot)
    {
        string game = Configuration.Within(gameRoot,"SOVIET64.exe");
        foreach (var existing in Process.GetProcessesByName("SOVIET64"))
        {
            using (existing)
            {
                string? path;
                try {
                    path = existing.MainModule?.FileName;
                    if (string.IsNullOrEmpty(path)) throw new IOException("The process has no executable path.");
                    // MainModule retains the alias used at launch. Compare the
                    // physical installation, including sessions started before a move.
                    path = Path.Combine(InstallationPaths.ResolveDirectory(Path.GetDirectoryName(path)!),Path.GetFileName(path));
                }
                catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
                { throw new IOException("An existing game process cannot be identified. Close it before preparing or launching.",error); }
                if (string.Equals(path,game,StringComparison.OrdinalIgnoreCase)) throw new IOException("This installation is running. Close it before preparing or launching; existing sessions are left alone.");
            }
        }
    }

    internal static ProcessStartInfo CreateStartInfo(string gameRoot)
    {
        var start = new ProcessStartInfo(Configuration.Within(gameRoot, "SOVIET64.exe")) { WorkingDirectory = gameRoot, UseShellExecute = false };
        // Steam shortcuts supply their own identity. Correct only the game's
        // child environment, preserving the launcher's Steam session identity.
        string appId = SteamInventory.AppId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        start.Environment["SteamAppId"] = appId;
        start.Environment["SteamGameId"] = appId;
        return start;
    }

    public static async Task<int> Start(string gameRoot, Action<string> report, Action<Task<GameExit>> observe, CancellationToken monitorCancellation, Action<int>? prepareReports = null, bool development = false, string branch = "stable", IReadOnlyList<string>? debuggerStartup = null)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) throw new PlatformNotSupportedException("Use the Windows x64 build in Windows or the game's Wine/Proton environment.");
        EnsureNotRunning(gameRoot);
        DevelopmentDebugger? debugger = null;
        if(development) {
            report("Checking development DLLs and symbols…");
            await Task.Run(()=>DevelopmentArtifacts.Sync(gameRoot,report,branch));
        }
        report("Validating game and installed Loader…");
        await Task.Run(() => Validate(gameRoot,branch));
        string game = Configuration.Within(gameRoot, "SOVIET64.exe"), loader = Configuration.Within(gameRoot, "WorldOverhaul/WorldOverhaulLoader.dll");
        EnsureNotRunning(gameRoot);
        // Hold both files while checking them and loading the installed Loader.
        using var gameLock = File.Open(game, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var loaderLock = File.Open(loader, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(gameLock)) != SupportedGameHash)
            throw new IOException("The game executable changed during validation.");
        VerifyPe64(loader);
        report("Starting the selected SOVIET64.exe…");
        string? priorCrash = GameSessionMonitor.ReadReport(gameRoot);
        var started = DateTimeOffset.UtcNow;
        var process = Process.Start(CreateStartInfo(gameRoot)) ?? throw new IOException("CreateProcess failed.");
        var launchFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The observer owns this exact Process until exit/cancellation AND injection finishes.
        // This also watches early exits and games left running after an injection failure.
        async Task<GameExit> Watch() {
            var result=await GameSessionMonitor.Watch(process,gameRoot,started,priorCrash,launchFinished.Task,monitorCancellation);
            debugger?.RemoveSession(result.ProcessId);
            return result;
        }
        observe(Watch());
        try {
        var handle = process.SafeHandle; // Bound to the created instance, never selected later by basename.
        if (process.HasExited) throw new IOException($"Game exited before injection (code {process.ExitCode}).");
        var imagePath = new StringBuilder(32768);
        uint imageLength = (uint)imagePath.Capacity;
        if (!QueryFullProcessImageNameW(process.Handle, 0, imagePath, ref imageLength)) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!string.Equals(imagePath.ToString(), game, StringComparison.OrdinalIgnoreCase)) throw new IOException("Created process image does not match selected game.");
        prepareReports?.Invoke(process.Id);
        report($"Game PID {process.Id}; loading WorldOverhaulLoader.dll…");
        try { await Inject(process, loader, report); }
        catch (Exception ex) { throw new IOException($"Game PID {process.Id} was started and has been left alone. Injection failed: {ex.Message}", ex); }
        report($"Loader mapped in PID {process.Id}. Component readiness is not yet verified.");
        if(development) {
            try {
                debugger = DevelopmentDebugger.Prepare(gameRoot,branch) with { StartupCommands = debuggerStartup ?? Array.Empty<string>() };
                await debugger.Attach(process,report,monitorCancellation);
            }
            catch(Exception ex) { throw new IOException($"Loader is already mapped in game PID {process.Id}; the game is left running. Debugger setup failed: {ex.Message}",ex); }
        }
        return process.Id;
        }
        finally { launchFinished.TrySetResult(); }
    }

    private static async Task Inject(Process process, string loader, Action<string> report)
    {
        nint kernel = GetModuleHandleW("kernel32.dll"), localFunction = GetProcAddress(kernel, "LoadLibraryW");
        if (localFunction == 0 || !GetModuleHandleExW(6, localFunction, out var owner)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var ownerPath = new StringBuilder(32768);
        if (GetModuleFileNameW(owner, ownerPath, ownerPath.Capacity) == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        // Resolve the export owner's module in the target; do not assume matching ASLR bases.
        process.Refresh();
        ProcessModule? targetOwner = null;
        var readyDeadline = Stopwatch.StartNew();
        while (targetOwner is null)
        {
            if (process.HasExited) throw new IOException("Game exited before its injection module was ready.");
            process.Refresh();
            try { targetOwner = process.Modules.Cast<ProcessModule>().FirstOrDefault(m => string.Equals(m.FileName, ownerPath.ToString(), StringComparison.OrdinalIgnoreCase)); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 299) { /* Initial module list can still be incomplete. */ }
            if (targetOwner is not null) break;
            if (readyDeadline.Elapsed >= TimeSpan.FromSeconds(10)) throw new TimeoutException("Target system LoadLibraryW module was not ready within 10 seconds.");
            await Task.Delay(10);
        }
        long offset = localFunction.ToInt64() - owner.ToInt64();
        if (offset < 0 || offset >= targetOwner.ModuleMemorySize) throw new IOException("LoadLibraryW offset is outside the target system module.");
        nint remoteFunction = targetOwner.BaseAddress + (nint)offset;
        byte[] pathBytes = Encoding.Unicode.GetBytes(loader + '\0');
        nint handle = process.Handle;
        nint remote = VirtualAllocEx(handle, 0, (nuint)pathBytes.Length, 0x3000, 0x04);
        if (remote == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        nint thread = 0; bool safeToFree = true;
        try
        {
            if (!WriteProcessMemory(handle, remote, pathBytes, (nuint)pathBytes.Length, out var written) || written != (nuint)pathBytes.Length) throw new Win32Exception(Marshal.GetLastWin32Error());
            thread = CreateRemoteThread(handle, 0, 0, remoteFunction, remote, 0, out _);
            if (thread == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            safeToFree = false;
            var elapsed = Stopwatch.StartNew();
            while (elapsed.Elapsed < TimeSpan.FromSeconds(30))
            {
                uint wait = WaitForSingleObject(thread, 0);
                if (wait == 0) { safeToFree = true; break; }
                if (wait == uint.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                await Task.Delay(50);
            }
            if (!safeToFree) throw new TimeoutException("Remote LoadLibraryW exceeded 30 seconds. The game remains running; its argument memory is retained because the remote call may still use it.");
            process.Refresh();
            if (!process.Modules.Cast<ProcessModule>().Any(m => string.Equals(m.FileName, loader, StringComparison.OrdinalIgnoreCase))) throw new IOException("LoadLibraryW completed, but the selected Loader module is absent.");
        }
        finally
        {
            if (thread != 0) CloseHandle(thread);
            if (safeToFree) { if (!VirtualFreeEx(handle, remote, 0, 0x8000)) report("Warning: remote argument cleanup failed: " + Marshal.GetLastWin32Error()); }
        }
    }
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder name, ref uint size);
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)] private static extern nint GetModuleHandleW(string name);
    [DllImport("kernel32", SetLastError=true)] private static extern nint GetProcAddress(nint module, string name);
    [DllImport("kernel32", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetModuleHandleExW(uint flags, nint address, out nint module);
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)] private static extern uint GetModuleFileNameW(nint module, StringBuilder name, int length);
    [DllImport("kernel32", SetLastError=true)] private static extern nint VirtualAllocEx(nint process, nint address, nuint size, uint allocation, uint protection);
    [DllImport("kernel32", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool WriteProcessMemory(nint process, nint address, byte[] data, nuint size, out nuint written);
    [DllImport("kernel32", SetLastError=true)] private static extern nint CreateRemoteThread(nint process, nint attributes, nuint stackSize, nint start, nint parameter, uint flags, out uint id);
    [DllImport("kernel32", SetLastError=true)] private static extern uint WaitForSingleObject(nint handle, uint timeout);
    [DllImport("kernel32", SetLastError=true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool VirtualFreeEx(nint process, nint address, nuint size, uint type);
    [DllImport("kernel32")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint handle);
}
