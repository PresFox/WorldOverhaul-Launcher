using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed record GameExit(int ProcessId, int ExitCode, bool Crashed, bool HasCurrentReport)
{
    // Crash evidence read when the exit was classified. It is never re-read later.
    internal string? CrashReportText { get; init; }
    internal DateTimeOffset StartedUtc { get; init; }
    internal DateTimeOffset ExitedUtc { get; init; }
    internal string? GameRoot { get; init; }
}

internal static class GameSessionMonitor
{
    internal static string? ReadReport(string gameRoot)
    {
        try {
            string path = Configuration.Within(gameRoot,"WorldOverhaul/logs/crash.txt");
            using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 64 * 1024) return null;
            using var reader = new StreamReader(stream,Encoding.UTF8,true);
            var buffer = new char[64 * 1024 + 1]; int count = reader.ReadBlock(buffer,0,buffer.Length);
            return count > 64 * 1024 ? null : new string(buffer,0,count);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (InvalidDataException) { return null; }
    }

    internal static GameExit Classify(int pid, int code, DateTimeOffset started, DateTimeOffset exited, string? prior, string? current)
    {
        bool matching = false;
        if (current != null && current != prior && current.StartsWith("WorldOverhaulLoader unhandled exception report",StringComparison.Ordinal)) {
            string Field(string name) => Regex.Match(current,"^" + Regex.Escape(name) + @": ([^\r\n]+)\r?$",RegexOptions.Multiline).Groups[1].Value;
            // Format 2 writes "Process ID: <pid>; Thread ID: <tid>" on one line
            // (crash_reporting.cpp:380), so the field's numeric prefix is the identity.
            matching = int.TryParse(LeadingInteger(Field("Process ID")),out int reportPid) && reportPid == pid
                && ReportTimestamp(Field("UTC timestamp"),out var time)
                // Loader timestamps have second precision; prior-content comparison rejects a retained report.
                && time >= started.AddTicks(-(started.Ticks % TimeSpan.TicksPerSecond)) && time <= exited;
        }
        // Known fatal exception statuses. Ordinary nonzero exit/TerminateProcess(1),
        // CTRL+C/close and unknown status values alone are not proof of a crash.
        bool fatal = unchecked((uint)code) is 0xC0000005 or 0xC000001D or 0xC0000094 or 0xC0000095
            or 0xC0000096 or 0xC00000FD or 0xC0000374 or 0xC0000409 or 0xC0000602
            or 0xE06D7363 or 0xE0434352 or 0x80000003;
        return new(pid,code,matching || fatal,matching) { CrashReportText = matching ? current : null, StartedUtc = started, ExitedUtc = exited };
    }

    // Format 2 writes an ISO UTC stamp with milliseconds; earlier reports used a
    // compact stamp. Both name the same Loader crash-report field.
    internal static bool ReportTimestamp(string value,out DateTimeOffset time)
    {
        const DateTimeStyles styles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        return DateTimeOffset.TryParseExact(value,"yyyyMMdd-HHmmss",CultureInfo.InvariantCulture,styles,out time)
            || DateTimeOffset.TryParseExact(value,"yyyy-MM-ddTHH:mm:ss.fffZ",CultureInfo.InvariantCulture,styles,out time)
            || DateTimeOffset.TryParseExact(value,"yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture,styles,out time);
    }

    private static string LeadingInteger(string value)
    {
        int end = 0; while (end < value.Length && char.IsAsciiDigit(value[end])) end++;
        return value[..end];
    }

    internal static async Task<GameExit> Watch(Process process, string root, DateTimeOffset started, string? prior, Task launchFinished, CancellationToken token)
    {
        try {
            int pid = process.Id;
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var exit = Classify(pid,process.ExitCode,started,DateTimeOffset.UtcNow,prior,ReadReport(root));
            return exit with { GameRoot = root };
        }
        finally {
            // Never dispose the handle while the launch/injection code is using it.
            await launchFinished.ConfigureAwait(false);
            process.Dispose(); // Does not terminate the game when launcher closes.
        }
    }
}
