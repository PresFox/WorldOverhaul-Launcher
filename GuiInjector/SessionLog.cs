using System.Runtime.ExceptionServices;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WorldOverhaul.Injector;

internal sealed class SessionLog : IDisposable
{
    public static SessionLog? Current { get; private set; }
    private readonly object gate = new();
    private readonly List<string> lines = [];
    [ThreadStatic] private static bool writing;
    private int firstChanceCount;
    private int operationCount;
    private bool writeFailureReported;
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly Action<string>? sink;
    private readonly AsyncLocal<string?> context = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Exception,object> observedExceptions = new();
    private static readonly AsyncLocal<int> firstChanceSuppression = new();
    // Report transport exceptions may include the webhook credential; their
    // sanitized user-facing errors remain available without logging raw transport.
    internal static IDisposable SuppressFirstChance()
    {
        int previous = firstChanceSuppression.Value;
        firstChanceSuppression.Value = previous + 1;
        return new CaptureSuppression(previous);
    }
    private sealed class CaptureSuppression(int previous) : IDisposable
    {
        public void Dispose() => firstChanceSuppression.Value = previous;
    }
    public string FilePath { get; }
    public event Action? Changed;
    public string Text { get { lock (gate) return string.Join(Environment.NewLine, lines); } }
    public SessionLog(string runtimeRoot, Action<string>? sink = null,string fileName="gui_injector.log")
    {
        this.sink = sink;
        if(string.IsNullOrWhiteSpace(fileName)||Path.GetFileName(fileName)!=fileName)throw new ArgumentException("Log filename must be a filename without directories.",nameof(fileName));
        FilePath = Configuration.Within(runtimeRoot, "logs/"+fileName);
        if (sink == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            try { File.WriteAllText(FilePath, ""); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Current = this;
        AppDomain.CurrentDomain.FirstChanceException += FirstChance;
        AppDomain.CurrentDomain.UnhandledException += Unhandled;
        Write($"Injector {typeof(SessionLog).Assembly.GetName().Version}; build={typeof(SessionLog).Assembly.ManifestModule.ModuleVersionId}; {RuntimeInformation.FrameworkDescription}; OS reported by runtime={RuntimeInformation.OSDescription}; process={RuntimeInformation.ProcessArchitecture}; OS architecture={RuntimeInformation.OSArchitecture}; Wine={WineVersion()}");
        Write($"Executable={Environment.ProcessPath}; working directory={Environment.CurrentDirectory}; runtime root={runtimeRoot}");
        Write("Log overwritten on launcher startup. FIRST_CHANCE is observed before exception handling, not a failed operation. HANDLED identifies recovery; ERROR identifies a failed stage. No configuration contents or environment dump collected.");
    }
    public void Write(string message)
    {
        if (writing) return;
        writing = true;
        try
        {
            lock (gate)
            {
                var line = $"{DateTimeOffset.Now:O} [pid={Environment.ProcessId} thread={Environment.CurrentManagedThreadId} +{elapsed.ElapsedMilliseconds}ms{(context.Value == null ? "" : " " + context.Value)}] {Sanitize(message)}";
                lines.Add(line); if (lines.Count > 1500) lines.RemoveAt(0);
                try { if (sink != null) sink(line); else File.AppendAllText(FilePath, line + Environment.NewLine); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (!writeFailureReported)
                    {
                        lines.Add($"WARNING Log persistence failed: {ex.GetType().Name}; {Sanitize(ex.Message)}. Diagnostics remains available in memory.");
                        writeFailureReported = true;
                    }
                }
            }
            // Keep the recursion guard while notifying observers too.
            if (Changed is { } changed)
                foreach (Action subscriber in changed.GetInvocationList())
                    try { subscriber(); } catch { }
        }
        catch { /* Logging must never escape a native callback or replace the original error. */ }
        finally { writing = false; }
    }
    public void WriteException(string stage, Exception ex) => Write($"{stage}; HResult=0x{ex.HResult:X8}" +
        (ex is System.ComponentModel.Win32Exception native ? $"; Win32={native.NativeErrorCode}" : "") + $"\n{ex}");

    public async Task<T> RunAsync<T>(string stage, Func<Task<T>> action)
    {
        string? previous = context.Value;
        int id = Interlocked.Increment(ref operationCount);
        context.Value = $"operation={id} stage={stage}";
        var timer = Stopwatch.StartNew();
        Write($"START{(previous == null ? "" : " parent=" + previous)}");
        try { T value = await action(); Write($"COMPLETE durationMs={timer.ElapsedMilliseconds}"); return value; }
        catch (Exception ex)
        {
            WriteException($"{(ex is OperationCanceledException ? "CANCELLED" : "ERROR")} durationMs={timer.ElapsedMilliseconds}",ex);
            throw;
        }
        finally { context.Value = previous; }
    }
    public Task RunAsync(string stage, Func<Task> action) => RunAsync(stage,async () => { await action(); return true; });
    public T Run<T>(string stage, Func<T> action) => RunAsync(stage,() => Task.FromResult(action())).GetAwaiter().GetResult();
    public void Run(string stage, Action action) => Run(stage,() => { action(); return true; });

    // Defense in depth: exception messages can contain URLs. Keep the existing
    // transport suppression too; no arbitrary configuration/environment dumps.
    internal static string Sanitize(string message) => Regex.Replace(message,
        @"https?://[^\s\""<>]+", match =>
        {
            if (!Uri.TryCreate(match.Value,UriKind.Absolute,out var uri)) return "[redacted URL]";
            var safe = new UriBuilder(uri) { UserName = "", Password = "", Query = "", Fragment = "" }.Uri;
            if (uri.AbsolutePath.Contains("/webhooks/",StringComparison.OrdinalIgnoreCase)) return safe.GetLeftPart(UriPartial.Authority) + "/api/webhooks/[redacted]";
            return safe.GetLeftPart(UriPartial.Path);
        },RegexOptions.IgnoreCase);

    private static string WineVersion()
    {
        if (!OperatingSystem.IsWindows()) return "not a Windows process";
        try
        {
            nint module = GetModuleHandleW("ntdll.dll");
            nint address = module == 0 ? 0 : GetProcAddress(module,"wine_get_version");
            return address == 0 ? "not detected" : Marshal.PtrToStringAnsi(Marshal.GetDelegateForFunctionPointer<WineGetVersion>(address)()) ?? "detected, version unavailable";
        }
        catch { return "detection unavailable"; }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint WineGetVersion();
    [DllImport("kernel32",CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
    [DllImport("kernel32",CharSet = CharSet.Ansi,ExactSpelling = true)] private static extern nint GetProcAddress(nint module,string name);
    private void FirstChance(object? sender, FirstChanceExceptionEventArgs e)
    {
        if (writing || firstChanceSuppression.Value != 0) return;
        // async/await rethrows the same object through several frames. Keep its
        // first throw once; explicit stage failures still record each outcome.
        lock (gate)
        {
            if (observedExceptions.TryGetValue(e.Exception,out _)) return;
            observedExceptions.Add(e.Exception,new object());
        }
        int count = Interlocked.Increment(ref firstChanceCount);
        if (count <= 1000)
            WriteException($"FIRST_CHANCE {count}/1000 (handling outcome not yet known); throwing call path:\n{new StackTrace(2,true)}", e.Exception);
        else if (count == 1001) Write("FIRST_CHANCE capture limit reached; explicit handled, failed and fatal diagnostics remain enabled.");
    }
    private void Unhandled(object sender, UnhandledExceptionEventArgs e) => Write($"FATAL terminating={e.IsTerminating}: {e.ExceptionObject}");
    public void Dispose()
    {
        AppDomain.CurrentDomain.FirstChanceException -= FirstChance;
        AppDomain.CurrentDomain.UnhandledException -= Unhandled;
        if (Current == this) Current = null;
    }
}
