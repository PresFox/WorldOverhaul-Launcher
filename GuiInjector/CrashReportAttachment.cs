using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

// Why a crash dump is or is not offered with a report. Only a dump the Loader
// wrote for a crash this launcher observed itself is ever offered.
internal enum CrashDumpState
{
    NotObserved,
    InstallationChanged,
    ReportReplaced,
    NotWritten,
    Missing,
    Replaced,
    Stale,
    Ready
}

// Cheap, disclosure-time identity: length, write time and the first and last
// bytes. It can be recomputed without reading the whole dump, so the report page
// can describe the attachment. It is a hint only: Build() re-verifies the full
// content hash of the exact bytes it compresses.
internal sealed record CrashDumpFingerprint(long Length, DateTime LastWriteUtc, string HeadHash, string TailHash);

// Recorded when Classify reported a crash of the session this launcher launched.
// The Loader report text read at that moment is retained so a replaced or
// retained report cannot be re-associated with the dump later, and DumpHash is
// the full SHA256 of the dump as it was observed then.
internal sealed record CrashSessionEvidence(string Root, int ProcessId, DateTimeOffset StartedUtc, DateTimeOffset ExitedUtc, string ReportText, CrashDumpState Recorded, CrashDumpFingerprint? Dump)
{
    internal string? DumpHash { get; init; }
}

internal sealed record CrashDumpCheck(CrashDumpState State, string Detail)
{
    internal bool Ready => State == CrashDumpState.Ready;
}

// The Loader writes logs/crash.txt and logs/crash.dmp from the same exception
// filter (crash_reporting.cpp: HandleUnhandledException deletes the previous dump,
// writes the text sections, then the dump, then the completion marker). The text
// report therefore proves which dump belongs to which crash, the observed session
// window proves the dump is not a leftover from an earlier run, and the recorded
// content hash proves the bytes attached are the bytes that crash produced.
internal static class CrashReportAttachment
{
    // One compressed attachment beside game-logs.zip: the same 10 MB per-file
    // convention the log ZIP uses, inside the unchanged 24 MiB report budget.
    internal const int MaxDumpBytes = 10 * 1000 * 1000;
    // Resource policy, not compression evidence. The launcher refuses to read,
    // hash or deflate a raw dump above this size, because that read would stall
    // the launcher for an unbounded time on a machine that has just crashed. A
    // dump at this limit is reported to the user as an explicit limit with the
    // draft kept; the launcher never claims it could not have compressed further.
    internal const long MaxDumpRawBytes = 160L * 1024 * 1024;
    internal const string FileName = "crash-dump.zip";
    private const int ProbeBytes = 4096;
    private const int FingerprintChars = 16;
    private static readonly TimeSpan BeforeStartTolerance = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AfterExitTolerance = TimeSpan.FromSeconds(5);

    internal static string DumpPath(string gameRoot) => Configuration.Within(gameRoot,"WorldOverhaul/logs/crash.dmp");

    internal static CrashSessionEvidence? Capture(string gameRoot, GameExit exit)
    {
        if (!exit.Crashed || !exit.HasCurrentReport || string.IsNullOrEmpty(exit.CrashReportText)) return null;
        if (exit.StartedUtc == default || exit.ExitedUtc == default) return null;
        string root = exit.GameRoot ?? gameRoot;
        var (state, dump, hash) = Observe(root,exit.StartedUtc,exit.ExitedUtc,exit.CrashReportText);
        return new(root,exit.ProcessId,exit.StartedUtc,exit.ExitedUtc,exit.CrashReportText,state,dump) { DumpHash = hash };
    }

    // Cheap re-validation of an earlier recording against the installation being
    // reported on, for disclosure. Build() repeats the report comparison and the
    // full content verification against the bytes it actually compresses.
    internal static CrashDumpCheck Inspect(string gameRoot, CrashSessionEvidence? evidence)
    {
        if (evidence is null) return new(CrashDumpState.NotObserved,"No crash dump is attached: the launcher did not observe a crash of this installation.");
        if (!SameRoot(gameRoot,evidence.Root)) return new(CrashDumpState.InstallationChanged,"No crash dump is attached: the recorded crash belongs to another installation.");
        string path;
        try { path = DumpPath(gameRoot); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return new(CrashDumpState.Missing,"No crash dump is attached: the recorded dump location cannot be read (" + ex.Message + ").");
        }
        string? report = GameSessionMonitor.ReadReport(gameRoot);
        if (report is null || !string.Equals(report,evidence.ReportText,StringComparison.Ordinal))
            return new(CrashDumpState.ReportReplaced,"No crash dump is attached: the Loader crash report changed after the crash was recorded, so the dump cannot be tied to it.");
        switch (evidence.Recorded)
        {
            case CrashDumpState.NotWritten:
                return new(CrashDumpState.NotWritten,"No crash dump is attached: the Loader report for this crash records no dump of its own (DbgHelp unavailable, the write failed, or a previous dump could not be removed).");
            case CrashDumpState.Missing:
                return new(CrashDumpState.Missing,"No crash dump is attached: the Loader crash report has no logs/crash.dmp beside it.");
            case CrashDumpState.Stale:
                return new(CrashDumpState.Stale,"No crash dump is attached: logs/crash.dmp was not written by the observed crash session.");
        }
        var fingerprint = Fingerprint(path);
        if (fingerprint is null) return new(CrashDumpState.Missing,"No crash dump is attached: logs/crash.dmp is missing or empty.");
        if (evidence.Dump is null || fingerprint != evidence.Dump) return new(CrashDumpState.Replaced,"No crash dump is attached: logs/crash.dmp changed after the crash was recorded.");
        return new(CrashDumpState.Ready,fingerprint.Length > MaxDumpRawBytes
            ? $"logs/crash.dmp ({Size(fingerprint.Length)}) exceeds the {Size(MaxDumpRawBytes)} read limit. Submission with logs will stop; uncheck Include launcher and game logs to send without it, or share the dump separately."
            : $"logs/crash.dmp ({Size(fingerprint.Length)}) from the observed crash will be attached compressed as {FileName} if it fits the 10 MB attachment limit.");
    }

    // Compress the attributed dump. The bytes that are hashed are exactly the bytes
    // that are compressed, read from one handle opened to deny other writers, so a
    // replacement, in-place edit or growth between the disclosure check and the
    // upload cannot be attached. An oversized dump fails the report explicitly
    // instead of being dropped from a report the user already confirmed.
    internal static BugAttachment Build(string gameRoot, CrashSessionEvidence evidence, out string detail)
    {
        var check = Inspect(gameRoot,evidence);
        if (!check.Ready) throw new InvalidDataException(check.Detail);
        // The raw-size policy comes first so a dump that must not be read is
        // rejected before any bytes are touched.
        if (evidence.Dump is not null && evidence.Dump.Length > MaxDumpRawBytes) throw TooLarge(evidence.Dump.Length,null);
        if (evidence.Dump is null || evidence.DumpHash is null)
            throw new InvalidDataException("No crash dump is attached: the recorded dump could not be identified when the crash was observed.");
        string source = DumpPath(gameRoot);
        string zip = Path.Combine(Path.GetTempPath(),"worldoverhaul-dump-" + Guid.NewGuid().ToString("N") + ".zip");
        try {
            long copied; string hash;
            FileStream input;
            try { input = OpenDump(source); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
            { throw new InvalidDataException("No crash dump is attached: logs/crash.dmp could not be opened for attachment (" + ex.Message + ")."); }
            using (input) {
                if (input.Length > MaxDumpRawBytes) throw TooLarge(input.Length,null);
                using var output = File.Create(zip);
                using var archive = new ZipArchive(output,ZipArchiveMode.Create);
                var entry = archive.CreateEntry("crash.dmp",CompressionLevel.SmallestSize);
                using var target = entry.Open();
                (copied,hash) = CopyHashed(input,target,MaxDumpRawBytes);
            }
            // The Loader report must still describe the crash that produced this dump;
            // otherwise the recording has been superseded and nothing is attached.
            if (GameSessionMonitor.ReadReport(gameRoot) is not { } report || !string.Equals(report,evidence.ReportText,StringComparison.Ordinal))
                throw new InvalidDataException("No crash dump is attached: the Loader crash report changed after the crash was recorded, so the dump cannot be tied to it.");
            if (copied != evidence.Dump.Length || !string.Equals(hash,evidence.DumpHash,StringComparison.Ordinal))
                throw new InvalidDataException("No crash dump is attached: logs/crash.dmp no longer matches the dump recorded for the observed crash, so it was not attached.");
            long compressed = new FileInfo(zip).Length;
            if (compressed > MaxDumpBytes) throw TooLarge(copied,compressed);
            detail = $"{FileName}: logs/crash.dmp compressed from {Size(copied)} to {Size(compressed)} from the crash the launcher observed in this session.";
            return new(FileName,File.ReadAllBytes(zip),"application/zip");
        }
        finally { try { if (File.Exists(zip)) File.Delete(zip); } catch (IOException) { } }
    }

    internal static CrashDumpFingerprint? Fingerprint(string path)
    {
        try {
            using var file = OpenDump(path);
            long length = file.Length;
            if (length == 0) return null;
            var head = new byte[(int)Math.Min(ProbeBytes,length)];
            file.ReadExactly(head);
            var tail = new byte[(int)Math.Min(ProbeBytes,length)];
            file.Seek(Math.Max(0,length - tail.Length),SeekOrigin.Begin);
            file.ReadExactly(tail);
            return new(length,File.GetLastWriteTimeUtc(path),Digest(head),Digest(tail));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException) { return null; }
    }

    private static (CrashDumpState State, CrashDumpFingerprint? Dump, string? Hash) Observe(string root, DateTimeOffset started, DateTimeOffset exited, string report)
    {
        if (NotWrittenByThisCrash(report)) return (CrashDumpState.NotWritten,null,null);
        string path;
        try { path = DumpPath(root); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return (CrashDumpState.Missing,null,null); }
        var snapshot = Snapshot(path);
        if (snapshot is null) return (CrashDumpState.Missing,null,null);
        if (!WithinSession(snapshot.LastWriteUtc,started,exited)) return (CrashDumpState.Stale,null,null);
        return (CrashDumpState.Ready,new CrashDumpFingerprint(snapshot.Length,snapshot.LastWriteUtc,snapshot.HeadHash,snapshot.TailHash),snapshot.Hash);
    }

    // One bounded pass over the dump. The full SHA256 is the identity Build()
    // re-checks. A dump above MaxDumpRawBytes is fingerprinted cheaply so the report
    // page can still disclose it, but it is never hashed or compressed.
    private static DumpSnapshot? Snapshot(string path)
    {
        try {
            using var file = OpenDump(path);
            long length = file.Length;
            if (length == 0) return null;
            DateTime lastWrite = File.GetLastWriteTimeUtc(path);
            var head = new byte[(int)Math.Min(ProbeBytes,length)];
            file.ReadExactly(head);
            if (length > MaxDumpRawBytes) {
                var largeTail = new byte[(int)Math.Min(ProbeBytes,length)];
                file.Seek(Math.Max(0,length - largeTail.Length),SeekOrigin.Begin);
                file.ReadExactly(largeTail);
                return new(length,lastWrite,Digest(head),Digest(largeTail),null);
            }
            file.Seek(0,SeekOrigin.Begin);
            var (total,hash) = CopyHashed(file,Stream.Null,MaxDumpRawBytes);
            var tail = new byte[(int)Math.Min(ProbeBytes,length)];
            file.Seek(Math.Max(0,length - tail.Length),SeekOrigin.Begin);
            file.ReadExactly(tail);
            return new(total,lastWrite,Digest(head),Digest(tail),hash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException) { return null; }
    }

    // A still-writable dump is not a stable attachment. Never weaken sharing after
    // a failed open; the report can explain that the dump could not be read.
    private static FileStream OpenDump(string path) =>
        new(path,FileMode.Open,FileAccess.Read,FileShare.Read);

    // Copy exactly the bytes of one open handle while hashing them, and stop at the
    // raw policy limit instead of reading an unbounded file.
    private static (long Length, string Hash) CopyHashed(Stream input, Stream target, long maxBytes)
    {
        using var sha = SHA256.Create();
        var buffer = new byte[81920]; long total = 0; int read;
        while ((read = input.Read(buffer,0,buffer.Length)) > 0) {
            total += read;
            if (total > maxBytes) throw TooLarge(total,null);
            sha.TransformBlock(buffer,0,read,null,0);
            target.Write(buffer,0,read);
        }
        sha.TransformFinalBlock([],0,0);
        return (total,Convert.ToHexString(sha.Hash!));
    }

    // Format 2 writes "Minidump: written; error=0x%08lX" only after MiniDumpWriteDump
    // succeeded for this crash; the warning lines are the documented ways the dump
    // on disk can belong to an earlier crash instead.
    private static bool NotWrittenByThisCrash(string report) =>
        report.Contains("it is NOT this crash",StringComparison.Ordinal)
        || report.Contains("does not belong to this report",StringComparison.Ordinal)
        || !Regex.IsMatch(report,@"^Minidump: written\b",RegexOptions.Multiline);

    private static bool WithinSession(DateTime lastWriteUtc, DateTimeOffset started, DateTimeOffset exited)
    {
        var written = new DateTimeOffset(DateTime.SpecifyKind(lastWriteUtc,DateTimeKind.Utc));
        return written >= started - BeforeStartTolerance && written <= exited + AfterExitTolerance;
    }

    private static bool SameRoot(string left, string right)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        try { return string.Equals(Path.GetFullPath(left),Path.GetFullPath(right),comparison); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.Security.SecurityException or PathTooLongException) { return string.Equals(left,right,comparison); }
    }

    private static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..FingerprintChars];

    private static InvalidDataException TooLarge(long raw, long? compressed) => compressed is { } size
        ? new($"The crash dump is {Size(raw)} and compresses to {Size(size)}, which exceeds the {Size(MaxDumpBytes)} crash-dump attachment limit. Your draft has been kept. Uncheck Include launcher and game logs to submit without the crash dump and text logs, or share the dump separately.")
        : new($"The crash dump is {Size(raw)}, above the {Size(MaxDumpRawBytes)} read limit for a crash-dump attachment. Your draft has been kept. Uncheck Include launcher and game logs to submit without the crash dump and text logs, or share the dump separately.");

    private static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024.0):F1} MiB" : $"{bytes} bytes";

    private sealed record DumpSnapshot(long Length, DateTime LastWriteUtc, string HeadHash, string TailHash, string? Hash);
}
