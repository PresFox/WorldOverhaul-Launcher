using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace WorldOverhaul.Injector;

internal sealed record HandoffRequest(string UpdaterPath,string PackageFolder,string InstallRoot,string ManifestSha256,string Branch,
    string Version,string ReadyFile,int ParentPid,long ParentStartTicks);
internal sealed record HandoffResult(bool Ready,int? ExitCode,string Detail);

// Launching the separate updater directly against the verified Workshop package.
// The launcher never applies the payload itself: it hands the updater the exact
// package/version/digest it validated, waits for the ready handshake and only
// then exits. The updater owns applying the payload and restarting the
// launcher; it waits for this process to exit and never kills it.
internal static class InjectorHandoff
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    internal static string UpdaterPath(string runtimeRoot) => Configuration.Within(runtimeRoot,InjectorManifest.UpdaterName);

    // The updater must already be a real file at the install root: an installation
    // without it cannot apply a Workshop payload yet and needs the installer once.
    // A linked executable is rejected exactly like a linked configuration path.
    internal static bool UpdaterPresent(string installRoot)
    {
        try
        {
            string path = UpdaterPath(installRoot);
            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    // A fresh handshake path per attempt so a stale file from an earlier update
    // can never satisfy the payload identity check of a new one.
    internal static string ReadyFile(string runtimeRoot) =>
        Path.Combine(Configuration.Within(runtimeRoot,"cache/gui_injector"),"launcher-update-" + Guid.NewGuid().ToString("N") + ".ready");

    // The launcher already verified the copies before prompting. Recheck
    // the package identity here. Native preflight hashes the selected files
    // before signalling ready, including a migration's own copy sources.
    internal static InjectorPayload RecheckManifest(InjectorPayload payload,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var verified = InjectorPackage.Read(payload.Folder,payload.Requirement);
        token.ThrowIfCancellationRequested();
        SessionLog.Current?.Write($"Launcher update manifest verified: {verified.Folder}; manifestSha256={verified.ManifestSha256}");
        return verified;
    }
    // The root Workshop updater is deliberately outside the launcher manifest,
    // so releases remain readable by older launchers. Refresh it before prompts.
    internal static void RefreshUpdater(string runtimeRoot,string? workshopFolder,CancellationToken token,Func<string,Version>? readVersion = null)
    {
        if(string.IsNullOrWhiteSpace(workshopFolder)) return;
        string source = PackagePaths.Resolve(workshopFolder,InjectorManifest.UpdaterName);
        if(!File.Exists(source)) return; // Older Workshop packages do not carry it.
        string target = UpdaterPath(runtimeRoot);
        readVersion ??= path => {
            var info = FileVersionInfo.GetVersionInfo(path);
            return new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart);
        };
        var available = readVersion(source);
        if(File.Exists(target) && readVersion(target) >= available) return;
        token.ThrowIfCancellationRequested();
        File.Copy(source,target,true);
        SessionLog.Current?.Write($"Updated updater from Workshop: {source} -> {target}; version={available}");
    }
    internal static ProcessStartInfo CommandLine(HandoffRequest request) => new(request.UpdaterPath)
    {
        // Shell execution keeps a normal visible UAC prompt when Windows needs
        // one, and never inherits this process's streams into the updater.
        UseShellExecute = true,
        WorkingDirectory = request.InstallRoot,
        Arguments = string.Join(' ',new[]{ "--package",Quote(request.PackageFolder),"--install-root",Quote(request.InstallRoot),
            "--parent-pid",request.ParentPid.ToString(CultureInfo.InvariantCulture),
            "--parent-start-ticks",request.ParentStartTicks.ToString(CultureInfo.InvariantCulture),
            "--manifest-sha256",Bare(request.ManifestSha256),"--branch",Bare(request.Branch),"--version",Bare(request.Version),
            "--ready-file",Quote(request.ReadyFile) })
    };

    // The unquoted identity arguments are passed verbatim, so they must never
    // carry separators or quotes that could reshape the updater command line.
    private static string Bare(string value)
    {
        if(value.Length == 0 || value.Any(c => char.IsWhiteSpace(c) || c is '"' or '\0'))
            throw new InvalidDataException("Handoff arguments cannot be empty or contain whitespace or quotes: " + value);
        return value;
    }

    internal static string Quote(string value)
    {
        if(value.Length == 0 || value.Contains('"') || value.Any(c => c is '\r' or '\n' or '\0'))
            throw new InvalidDataException("Handoff arguments cannot be empty or contain quotes or line breaks: " + value);
        // Windows parses a backslash run immediately before a closing quote as an
        // escape, so a trailing run is doubled to survive the round trip intact.
        int trailing = value.Length - value.TrimEnd('\\').Length;
        return '"' + value + new string('\\',trailing) + '"';
    }

    internal static async Task<HandoffResult> RunAsync(HandoffRequest request,CancellationToken token,TimeSpan? timeout = null,Func<string,string?>? read = null)
    {
        read ??= Read;
        token.ThrowIfCancellationRequested();
        ProcessStartInfo command = CommandLine(request);
        bool viaWineStart = WineUpdaterHandoff.Available;
        Process? process;
        try {
            if (viaWineStart)
            {
                command = WineUpdaterHandoff.CommandLine(command);
                SessionLog.Current?.Write($"Launcher updater Wine handoff via start.exe: {request.UpdaterPath}; ready={request.ReadyFile}");
            }
            process = Process.Start(command);
            if (viaWineStart && process is null)
                return new(false,null,"Wine could not open start.exe to launch the updater. The launcher stays open.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            SessionLog.Current?.Write("Launcher update cancelled at the Windows elevation prompt.");
            return new(false,null,"The update was cancelled at the Windows elevation prompt.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            SessionLog.Current?.WriteException("ERROR Launcher updater could not be started",ex);
            return new(false,null,"The updater could not be started: " + ex.Message);
        }
        try
        {
            return await WaitForReady(request,() => read(request.ReadyFile),
                () => process is { HasExited: true } running ? (true,(int?)running.ExitCode) : (false,null),timeout ?? Timeout,token,
                viaWineStart: viaWineStart);
        }
        finally { process?.Dispose(); }
    }

    // The launcher closes only after the updater proves it preflighted the exact
    // Workshop payload this launcher verified and is waiting for this process to exit. Any
    // premature updater exit, timeout or cancellation keeps the launcher open.
    internal static async Task<HandoffResult> WaitForReady(HandoffRequest request,Func<string?> read,Func<(bool Exited,int? ExitCode)> state,TimeSpan limit,CancellationToken token,Func<int,string?>? processIdentity = null,bool viaWineStart = false)
    {
        processIdentity ??= LiveIdentity;
        var started = Stopwatch.StartNew();
        bool submitted = false;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            // Wine's start.exe exits as soon as it submits the updater. Only
            // the ready document identifies the actual updater in that case.
            if(!submitted && state() is (true, var exitCode))
            {
                if(!viaWineStart)
                {
                    SessionLog.Current?.Write($"ERROR Launcher updater exited without a live handshake: exitCode={exitCode}");
                    return new(false,exitCode,"The updater exited before it was confirmed ready; the installation was not changed. See Diagnostics.");
                }
                SessionLog.Current?.Write($"Launcher updater Wine start.exe exited: exitCode={exitCode}");
                if(exitCode != 0)
                    return new(false,exitCode,$"Wine start.exe could not launch the updater (exit code {exitCode}). The launcher stays open.");
                submitted = true;
            }
            string? content = read();
            if(content != null && IsReady(content,request,processIdentity))
            {
                SessionLog.Current?.Write($"Launcher updater ready: version={request.Version}; manifestSha256={request.ManifestSha256}; parentPid={request.ParentPid}");
                return new(true,null,"The updater reported a verified payload and is waiting for this launcher to exit.");
            }
            if(started.Elapsed >= limit)
            {
                SessionLog.Current?.Write($"ERROR Launcher updater did not signal readiness within {limit.TotalSeconds:F0}s.");
                if(viaWineStart)
                    return new(false,null,"Wine update timed out waiting for the updater. The launcher stays open. Check logs/gui_injector.log and logs/updater/updater.log.");
                return new(false,null,"The updater did not signal readiness in time; the launcher stays open. See Diagnostics.");
            }
            await Task.Delay(250,token);
        }
    }

    private static string? Read(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // The ready file is written by the updater after it verified the package, the
    // install root and its write access. Its content is the updater's structured
    // document (BuildReadyText in updater.cpp): the launcher requires the exact
    // member set and validates every field instead of searching for a substring,
    // so a stale or hand-written "ready" can never satisfy the identity of the
    // payload verified here. The process named by updaterPid must still be running
    // the installed updater, so a handshake outlives neither the payload nor the
    // process that would apply it.
    private static readonly HashSet<string> ReadyFields = new(StringComparer.Ordinal)
    {
        "schemaVersion","status","updaterPid","parentPid","parentStartTicks",
        "installRoot","packageRoot","branch","version","manifestSha256","readyUtc"
    };

    internal static bool IsReady(string content,HandoffRequest request) => IsReady(content,request,LiveIdentity);

    internal static bool IsReady(string content,HandoffRequest request,Func<int,string?> processIdentity)
    {
        try
        {
            using var document = JsonDocument.Parse(content,new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if(root.ValueKind != JsonValueKind.Object) return false;
            // A duplicate member would let one field shadow another and an extra
            // member is not part of the contract; the updater writer emits neither
            // shape, so a document that does is rejected.
            var members = new HashSet<string>(StringComparer.Ordinal);
            foreach(var member in root.EnumerateObject()) if(!members.Add(member.Name)) return false;
            if(!members.SetEquals(ReadyFields)) return false;
            if(Number(root,"schemaVersion") != 1 || Text(root,"status") != "ready") return false;
            if(Text(root,"branch") != request.Branch || Text(root,"version") != request.Version) return false;
            if(!Digest(Text(root,"manifestSha256"),request.ManifestSha256)) return false;
            // The parent identity is compared whenever this launcher could
            // determine it; a request that could not is verified by the updater.
            if(Number(root,"parentPid") is not { } parentPid) return false;
            if(request.ParentPid != 0 && parentPid != request.ParentPid) return false;
            if(Number(root,"parentStartTicks") is not { } startTicks) return false;
            if(request.ParentStartTicks != 0 && startTicks != request.ParentStartTicks) return false;
            if(Text(root,"installRoot") is not { } installRoot || !SamePath(installRoot,request.InstallRoot)) return false;
            if(Text(root,"packageRoot") is not { } packageRoot || !SamePath(packageRoot,request.PackageFolder)) return false;
            if(!Timestamp(Text(root,"readyUtc"))) return false;
            // The updater waits for this launcher to exit and never kills it, so
            // the process that wrote the handshake has to be alive right now.
            if(Number(root,"updaterPid") is not { } updaterPid || updaterPid <= 0 || updaterPid > int.MaxValue) return false;
            return IsUpdaterProcess(processIdentity((int)updaterPid),request.UpdaterPath);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or FormatException or InvalidOperationException or NotSupportedException) { return false; }
    }

    // Windows can finish the update through a different elevated instance than the
    // one this launcher started, so the ready PID is never compared with the
    // supervisor. The named process must still be running the updater executable
    // launched here, matched by its exact full image path. A dead process, a bare
    // process name, or an image that cannot be read exactly all fail closed: there
    // is no name-only fallback that a look-alike executable could satisfy. .NET's
    // MainModule needs PROCESS_VM_READ, which a non-elevated launcher never has for
    // an elevated updater, so the image is read through OpenProcess with
    // PROCESS_QUERY_LIMITED_INFORMATION and QueryFullProcessImageNameW, both of
    // which Windows grants across integrity levels.
    private static bool IsUpdaterProcess(string? identity,string expected)
        => !string.IsNullOrEmpty(identity) && Path.IsPathFullyQualified(identity) && SamePath(identity,expected);

    // Exact full image path of a live process, or null when the process is gone,
    // has already exited, or its image cannot be read. A null result always fails
    // the handshake closed.
    internal static string? LiveIdentity(int pid)
    {
        if(pid <= 0) return null;
        using var process = OpenProcess(ProcessQueryLimitedInformation | Synchronize,false,pid);
        if(process.IsInvalid) return null;
        // A signalled process handle means the named process already exited, so the
        // handshake that named it is stale.
        if(WaitForSingleObject(process,0) != WaitTimeout) return null;
        var image = new StringBuilder(MaxPath);
        for(int attempt = 0; attempt < 8; attempt++)
        {
            uint size = (uint)image.Capacity;
            if(QueryFullProcessImageNameW(process,0,image,ref size)) return image.ToString().TrimEnd('\0');
            if(Marshal.GetLastWin32Error() != ErrorInsufficientBuffer) return null;
            image.EnsureCapacity(image.Capacity * 2);
        }
        return null;
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;
    private const uint WaitTimeout = 0x00000102;
    private const int ErrorInsufficientBuffer = 122;
    private const int MaxPath = 260;

    [DllImport("kernel32",SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int processId);

    [DllImport("kernel32",SetLastError = true,CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process,uint flags,StringBuilder image,ref uint size);

    [DllImport("kernel32",SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle,uint milliseconds);

    // The updater stamps readyUtc with FormatSystemTimeUtc, an ISO-8601 UTC
    // timestamp with milliseconds ("2026-09-27T21:57:00.123Z").
    private static bool Timestamp(string? value)
        => value is not null && DateTime.TryParseExact(value,"yyyy-MM-dd'T'HH:mm:ss.fff'Z'",CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,out _);

    private static string? Text(JsonElement root,string name)
        => root.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement root,string name)
        => root.TryGetProperty(name,out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number : null;

    // The updater stores the digest lower-cased; the launcher accepts either case
    // but only the exact 64 hex characters it authenticated from the feed.
    private static bool Digest(string? value,string expected)
        => value is not null && value.Length == expected.Length && expected.Length == 64
            && value.Equals(expected,StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string value,string expected)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Full(value),Full(expected),comparison);
        static string Full(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
    }

}
