using System.Diagnostics;

namespace WorldOverhaul.BuildingEditor;

/// <summary>
/// The one place stages are traced. The host points <see cref="Sink"/> at the log file beside the
/// executable; without a sink lines go to stderr, so a self-test run keeps stdout clean.
/// Logging must never replace the original error, so <see cref="Write"/> swallows its own failures.
/// </summary>
public static class EditorLog
{
    public static Action<string>? Sink;

    public static void Write(string message)
    {
        var line = $"{DateTimeOffset.Now:O} {message}";
        try
        {
            var sink = Sink;
            if (sink != null) sink(line);
            else Console.Error.WriteLine(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // A failed write must not mask the failure being reported.
        }
    }

    public static void WriteException(string stage, Exception ex) => Write($"{stage}; {ex.GetType().Name}: {ex.Message}\n{ex}");

    public static T Run<T>(string stage, Func<T> action)
    {
        var timer = Stopwatch.StartNew();
        Write($"START {stage}");
        try
        {
            var value = action();
            Write($"COMPLETE {stage} durationMs={timer.ElapsedMilliseconds}");
            return value;
        }
        catch (Exception ex)
        {
            WriteException($"ERROR {stage} durationMs={timer.ElapsedMilliseconds}", ex);
            throw;
        }
    }

    public static void Run(string stage, Action action) => Run(stage, () => { action(); return true; });
}
