using System.Diagnostics;
namespace WorldOverhaul.Injector;
internal sealed class ProgressLogThrottle
{
    private readonly object gate = new();
    private readonly Dictionary<string,long> last = [];
    internal bool ShouldLog(string message)
    {
        string? kind = message.StartsWith("Verifying component files") ? "verify" :
            message.StartsWith("Installing component files") ? "install" :
            message.StartsWith("Downloading Workshop ") ? message.Split('·')[0] : null;
        if (kind == null) return true;
        lock (gate) {
            long now = Stopwatch.GetTimestamp();
            if (last.TryGetValue(kind,out long prior) && Stopwatch.GetElapsedTime(prior,now) < TimeSpan.FromSeconds(30)) return false;
            last[kind] = now; return true;
        }
    }
}
