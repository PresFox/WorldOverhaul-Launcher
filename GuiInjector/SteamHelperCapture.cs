using System.Text.Json;

namespace WorldOverhaul.Injector;

// One reader per pipe. Drain stderr continuously so a blocked/full stderr pipe
// cannot stall the helper; retain a bounded tail even on cancellation/timeout.
internal sealed class SteamHelperCapture(Action<string> diagnostic, Action<string>? progress)
{
    private readonly object gate = new();
    private string stderr = "", lastDiagnostic = "none";
    internal const int TailLimit = 32768;
    internal string? FailureReport { get; private set; }
    internal string? FinalJson { get; private set; }
    internal string StderrTail { get { lock (gate) return stderr; } }
    internal string LastDiagnostic { get { lock (gate) return lastDiagnostic; } }

    internal void Output(string line)
    {
        if (line.StartsWith("PROGRESS ")) progress?.Invoke(line[9..]);
        else if (line.StartsWith("DIAGNOSTIC "))
        {
            try
            {
                string message = SessionLog.Sanitize(JsonSerializer.Deserialize<string>(line[11..]) ?? "[empty helper diagnostic]");
                lock (gate) lastDiagnostic = message.Length <= 4096 ? message : message[^4096..];
                diagnostic("HELPER " + message);
            }
            catch (JsonException) { diagnostic("WARNING Invalid Steam helper diagnostic frame."); }
        }
        else if (line.StartsWith("ERROR ")) FailureReport = line[6..];
        else if (line.TrimStart().StartsWith('{')) FinalJson = line;
    }

    internal void Error(string line)
    {
        string safe = SessionLog.Sanitize(line);
        lock (gate)
        {
            stderr += safe + Environment.NewLine;
            if (stderr.Length > TailLimit) stderr = stderr[^TailLimit..];
        }
        diagnostic("HELPER_STDERR " + safe);
    }

    internal static async Task Drain(StreamReader reader, Action<string> receive, CancellationToken token)
    {
        try { while (await reader.ReadLineAsync(token) is { } line) receive(line); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
}
