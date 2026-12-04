using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class LauncherReportLogs
{
    internal const string LoaderName = "world_overhaul_loader.txt";
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RecentAge = TimeSpan.FromDays(1);

    internal static IReadOnlyList<string> RecentCrashFiles(string gameRoot, CrashSessionEvidence? observed = null)
    {
        string folder = Configuration.Within(gameRoot, "WorldOverhaul/logs");
        if (!Directory.Exists(folder)) return [];
        var window = CrashWindow(folder, observed);
        var files = new List<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!IsCrashName(file.Name)) continue;
            string path = Configuration.Within(folder, file.Name);
            if (IsCurrentCrash(gameRoot, path, window)) files.Add(path);
        }
        return files;
    }

    private static bool IsCrashName(string name) =>
        name.Equals("crash.dmp", StringComparison.OrdinalIgnoreCase) || name.Equals("crash.txt", StringComparison.OrdinalIgnoreCase) ||
        (name.StartsWith("crash_", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));

    private readonly record struct SessionWindow(DateTime Since, DateTime Until, CrashSessionEvidence? Evidence)
    {
        internal bool Contains(DateTime time) => time >= Since && time <= Until;
    }

    private static bool IsCurrentCrash(string gameRoot, string path, SessionWindow window)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length == 0 || !window.Contains(file.LastWriteTimeUtc))
            return false;
        bool dump = file.Name.Equals("crash.dmp", StringComparison.OrdinalIgnoreCase);
        DateTime? recorded = dump ? DumpTimestamp(path) : TextTimestamp(path);
        if (recorded.HasValue && !window.Contains(recorded.Value)) return false;
        if (!dump) return true;
        if (window.Evidence != null) return ObservedDumpMatches(gameRoot, window.Evidence);
        var canonical = new FileInfo(Path.Combine(file.DirectoryName!, "crash.txt"));
        if (canonical.Exists && !canonical.Attributes.HasFlag(FileAttributes.ReparsePoint) && window.Contains(canonical.LastWriteTimeUtc))
        {
            var timestamp = TextTimestamp(Configuration.Within(file.DirectoryName!, canonical.Name));
            if ((!timestamp.HasValue || window.Contains(timestamp.Value)) && ExplicitlyForeignDump(GameSessionMonitor.ReadReport(gameRoot)))
                return false;
        }
        return true;
    }

    private static SessionWindow CrashWindow(string folder, CrashSessionEvidence? observed)
    {
        var now = DateTime.UtcNow;
        DateTime earliest = now - RecentAge;
        DateTime? start = LoaderStart(Configuration.Within(folder, LoaderName));
        if (observed != null && (!string.Equals(Path.GetFullPath(folder), Path.GetFullPath(Path.Combine(observed.Root, "WorldOverhaul", "logs")),
                StringComparison.OrdinalIgnoreCase) || observed.ExitedUtc.UtcDateTime < earliest ||
            (start.HasValue && observed.ExitedUtc.UtcDateTime < start.Value - ClockTolerance)))
            observed = null;
        var lowerBound = observed?.StartedUtc.UtcDateTime ?? start;
        if (lowerBound is { } lower && lower - ClockTolerance > earliest) earliest = lower - ClockTolerance;
        var end = observed?.ExitedUtc.UtcDateTime ?? now;
        return new(earliest, end + (observed == null ? ClockTolerance : TimeSpan.FromSeconds(5)), observed);
    }

    private static DateTime? LoaderStart(string path)
    {
        // This file is truncated in place. Its creation date persists across game starts;
        // the third column records microseconds since this run's Loader startup.
        try
        {
            using var file = OpenLive(path);
            long length = file.Length;
            int size = (int)Math.Min(length, 65536L);
            if (size == 0) return null;
            var lastWrite = File.GetLastWriteTimeUtc(file.SafeFileHandle);
            file.Position = length - size;
            var bytes = new byte[size];
            file.ReadExactly(bytes);
            string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
            for (int i = lines.Length - 1; i >= (length > size ? 1 : 0); i--)
            {
                var fields = lines[i].Split('#', 7);
                if (fields.Length == 7 && ulong.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out ulong elapsed)
                    && elapsed < (ulong)lastWrite.Ticks / 10)
                    return lastWrite.AddTicks(-(long)(elapsed * 10));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static DateTime? TextTimestamp(string path)
    {
        using var file = OpenLive(path);
        byte[] header = new byte[(int)Math.Min(file.Length, 4096L)];
        file.ReadExactly(header);
        foreach (var line in Encoding.UTF8.GetString(header).Split('\n'))
        {
            const string prefix = "UTC timestamp: ";
            if (line.StartsWith(prefix, StringComparison.Ordinal) &&
                GameSessionMonitor.ReportTimestamp(line[prefix.Length..].TrimEnd('\r'), out var recorded))
                return recorded.UtcDateTime;
        }
        return null;
    }

    private static DateTime? DumpTimestamp(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[24];
        if (file.Length < header.Length) return null;
        file.ReadExactly(header);
        if (!header[..4].SequenceEqual("MDMP"u8)) return null;
        uint seconds = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
        return seconds == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
    }

    private static bool ExplicitlyForeignDump(string? text) => text != null && (
        text.Contains("it is NOT this crash", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("does not belong to this report", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Minidump: failed", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Minidump: not written", StringComparison.OrdinalIgnoreCase));

    private static bool ObservedDumpMatches(string gameRoot, CrashSessionEvidence evidence)
    {
        var check = CrashReportAttachment.Inspect(gameRoot, evidence);
        if (check.Ready) return true;
        // A previously observed dump is still identifiable from its original hash
        // even if the companion text file was removed in the meantime.
        return check.State == CrashDumpState.ReportReplaced && evidence.Recorded == CrashDumpState.Ready &&
            evidence.Dump != null &&
            !File.Exists(Configuration.Within(gameRoot, "WorldOverhaul/logs/crash.txt")) &&
            evidence.Dump == CrashReportAttachment.Fingerprint(CrashReportAttachment.DumpPath(gameRoot));
    }

    private static FileStream OpenLive(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    // Destination belongs to the submitter's private staging directory. Its owners
    // remove that directory on failure; source logs are only ever opened for reading.
    internal static void Snapshot(string source, string destination, CancellationToken token, CrashSessionEvidence? observed = null)
    {
        string name = Path.GetFileName(source);
        bool loader = name.Equals(LoaderName, StringComparison.OrdinalIgnoreCase);
        bool dump = name.Equals("crash.dmp", StringComparison.OrdinalIgnoreCase);
        bool crashFile = IsCrashName(name);
        source = Configuration.Within(Path.GetDirectoryName(source)!, name);
        using var input = crashFile ? new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read) : OpenLive(source);
        long length = input.Length;
        string? expectedHash = null;
        if (crashFile)
        {
            // Hold the file against writes/replacement and recheck the actual selection.
            // The UI may have shown an older crash under the same canonical filename.
            var folder = new FileInfo(source).Directory!;
            string gameRoot = folder.Parent!.Parent!.FullName;
            var window = CrashWindow(folder.FullName, observed);
            if (!IsCurrentCrash(gameRoot, source, window))
                throw new IOException(name + " is no longer recent for this game session.");
            if (dump && window.Evidence != null)
            {
                // The crash observer keeps a fingerprint for large dumps and a full hash for
                // smaller ones. IsCurrentCrash verified the fingerprint with the file held open.
                // Stream either size to disk and apply the upload budget to the compressed ZIP.
                expectedHash = window.Evidence.DumpHash;
                if (expectedHash == null && length <= CrashReportAttachment.MaxDumpRawBytes)
                    throw new IOException("Missing recorded crash dump hash.");
            }
        }
        using var hash = expectedHash == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        byte[] buffer = new byte[81920];
        long completeLength = 0;
        while (output.Position < length)
        {
            token.ThrowIfCancellationRequested();
            int count = (int)Math.Min(buffer.Length, length - output.Position);
            input.ReadExactly(buffer.AsSpan(0, count));
            if (loader) {
                int newline = buffer.AsSpan(0, count).LastIndexOf((byte)'\n');
                if (newline >= 0) completeLength = output.Position + newline + 1;
            }
            output.Write(buffer, 0, count);
            hash?.AppendData(buffer, 0, count);
        }
        if (hash != null && Convert.ToHexString(hash.GetHashAndReset()) != expectedHash)
            throw new IOException("crash.dmp no longer matches the dump recorded for this session.");
        if (loader && completeLength < length && (input.Length != length || !HasFinalRecord(output, completeLength)))
            output.SetLength(completeLength);
    }

    private static bool HasFinalRecord(FileStream output, long offset)
    {
        output.Position = offset;
        using var reader = new StreamReader(output, new UTF8Encoding(false, true), false, 4096, true);
        try
        {
            var fields = reader.ReadLine()?.Split('#', 7);
            return fields is { Length: 7 } && int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _) &&
                decimal.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out _) &&
                decimal.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
        }
        catch (DecoderFallbackException) { return false; }
    }
}
