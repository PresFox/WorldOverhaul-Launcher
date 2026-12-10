using System.Diagnostics;
using System.Text;
using System.Text.Json;
using WorldOverhaul.BuildingEditor.Viewport.NativeViewer;

// This apphost is both the test runner and a fake, sequential stdio renderer.
// The production client starts it normally; no C3D, UI or game is loaded.
internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private sealed record Scenario(string RecordPath, int LoadDelayMs = 0, bool IgnorePing = false,
        bool ExitDuringLoad = false, bool RejectFirstLoad = false);
    private sealed record Result(string Name, bool Passed, double Seconds, string? Error);

    private static async Task<int> Main(string[] args)
    {
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args.Contains("--stdio")) return await FakeAsync(Argument(args, "--startup"));
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The production client requires Windows.");
        string output = Path.GetFullPath(Argument(args, "--output"));
        Directory.CreateDirectory(output);
        var cases = new (string Name, Func<string, Task> Run)[] {
            ("slow-road-and-queued-routine-commands", SlowRoadAsync),
            ("pre-send-caller-cancellation", PreCanceledAsync),
            ("queued-caller-cancellation", QueuedCancellationAsync),
            ("in-flight-cancellation-and-late-reply", InFlightCancellationAsync),
            ("ordinary-timeout-is-terminal", RoutineTimeoutAsync),
            ("process-exit-unblocks-queued-commands", ProcessExitAsync),
            ("native-command-rejection-is-retryable", NativeRejectionAsync),
            ("draft-rail-class-and-section-focus", RailClassDraftAsync)
        };
        // Independent fake processes overlap the two real 15+ second checks.
        var results = await Task.WhenAll(cases.Select(async test => {
            var watch = Stopwatch.StartNew();
            try {
                await test.Run(Path.Combine(output, test.Name)).WaitAsync(TimeSpan.FromSeconds(45));
                return new Result(test.Name, true, watch.Elapsed.TotalSeconds, null);
            } catch (Exception error) {
                return new Result(test.Name, false, watch.Elapsed.TotalSeconds, error.ToString());
            }
        }));
        await File.WriteAllTextAsync(Path.Combine(output, "results.json"), JsonSerializer.Serialize(new {
            recordedUtc = DateTime.UtcNow, passed = results.All(result => result.Passed),
            executable = Environment.ProcessPath,
            scope = "Production managed NativeViewerClient with fake stdio child processes; no native renderer, UI or installed writes.",
            results
        }, Json));
        foreach (var result in results) {
            Console.WriteLine($"{(result.Passed ? "PASS" : "FAIL")}: {result.Name} ({result.Seconds:F2}s)");
            if (result.Error is not null) Console.Error.WriteLine(result.Error);
        }
        return results.All(result => result.Passed) ? 0 : 1;
    }

    private static async Task<int> FakeAsync(string scenarioFile)
    {
        var scenario = JsonSerializer.Deserialize<Scenario>(await File.ReadAllTextAsync(scenarioFile), Json)!;
        Console.WriteLine("{\"event\":\"ready\",\"protocol\":1,\"hwnd\":\"1\"}");
        int loads = 0;
        while (await Console.In.ReadLineAsync() is { } line) {
            using var document = JsonDocument.Parse(line);
            var request = document.RootElement;
            long id = request.GetProperty("id").GetInt64();
            string command = request.GetProperty("command").GetString()!;
            await File.AppendAllTextAsync(scenario.RecordPath,
                JsonSerializer.Serialize(new { id, command, utc = DateTime.UtcNow }) + "\n");
            if (command == "shutdown") return 0;
            if (command == "loadRoad") {
                loads++;
                if (scenario.LoadDelayMs > 0) await Task.Delay(scenario.LoadDelayMs);
                if (scenario.ExitDuringLoad) return 19;
                if (scenario.RejectFirstLoad && loads == 1) {
                    Console.WriteLine(JsonSerializer.Serialize(new { id, ok = false, error = "Fixture rejected first road." }));
                    continue;
                }
            }
            if (command == "ping" && scenario.IgnorePing) continue;
            if (command is "setRailClassPreview" or "focusRailClassSection") {
                Console.WriteLine(JsonSerializer.Serialize(new { id, ok = true, request, sceneRevision = 42 }));
                continue;
            }
            Console.WriteLine(JsonSerializer.Serialize(new { id, ok = true, command }));
        }
        return 0;
    }

    private sealed class Fixture(NativeViewerClient client, string folder, string record) : IAsyncDisposable
    {
        internal NativeViewerClient Client { get; } = client;
        internal string Road => Path.Combine(folder, "never-read-road.ini");
        internal string[] Commands => ReadRecords(record).Select(record => record.GetProperty("command").GetString()!).ToArray();
        internal async Task SeenAsync(string command) {
            var watch = Stopwatch.StartNew();
            while (!Commands.Contains(command)) {
                if (watch.Elapsed > TimeSpan.FromSeconds(5)) throw new IOException("Fake renderer did not receive " + command);
                await Task.Delay(20);
            }
        }
        public ValueTask DisposeAsync() => Client.DisposeAsync();
    }

    private static async Task<Fixture> StartAsync(string folder, int loadDelayMs = 0,
        bool ignorePing = false, bool exitDuringLoad = false, bool rejectFirstLoad = false)
    {
        Directory.CreateDirectory(folder);
        string record = Path.Combine(folder, "received.jsonl");
        await File.WriteAllTextAsync(record, "");
        string configuration = Path.Combine(folder, "scenario.json");
        await File.WriteAllTextAsync(configuration, JsonSerializer.Serialize(
            new Scenario(record, loadDelayMs, ignorePing, exitDuringLoad, rejectFirstLoad), Json));
        string executable = Environment.ProcessPath ?? throw new IOException("Cannot locate test apphost.");
        if (!Path.GetFileNameWithoutExtension(executable).Equals("WorldOverhaul.NativeViewerTransportTests", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Run the built test EXE directly, not dotnet <assembly.dll>.");
        var client = await NativeViewerClient.StartAsync(new(executable, folder, StartupCommands: configuration, Hidden: true));
        return new(client, folder, record);
    }

    private static async Task SlowRoadAsync(string folder)
    {
        await using var fixture = await StartAsync(folder, loadDelayMs: 16_200);
        var watch = Stopwatch.StartNew();
        var load = fixture.Client.LoadRoadAsync(fixture.Road);
        await fixture.SeenAsync("loadRoad");
        var ping = fixture.Client.PingAsync();
        var resize = fixture.Client.ResizeAsync(960, 280);
        var replies = await Task.WhenAll(load, ping, resize).WaitAsync(TimeSpan.FromSeconds(35));
        Check(watch.Elapsed >= TimeSpan.FromSeconds(15), "Slow load did not exercise the former 15-second deadline.");
        Check(replies[0].GetProperty("command").GetString() == "loadRoad", "Road reply was misrouted.");
        Check(replies[1].GetProperty("command").GetString() == "ping", "Queued ping did not receive its own reply.");
        Check(replies[2].GetProperty("command").GetString() == "resize", "Queued resize did not receive its own reply.");
        Check(fixture.Commands.SequenceEqual(new[] { "loadRoad", "ping", "resize" }), "Commands bypassed the serial completion gate.");
    }

    private static async Task RailClassDraftAsync(string folder)
    {
        await using var fixture = await StartAsync(folder);
        string profile = Path.Combine(folder, "rail_classes.ini");
        string source = Path.Combine(folder, "VFX", "rail_catenary", "fixture.json");
        string draft = Path.Combine(folder, "scratch", "fixture.json");
        var reply = await fixture.Client.SetRailClassPreviewAsync(
            profile, "TEST_CLASS", "late", [new(source, draft)], "tram", true, "fixture:tram_pole");
        var request = reply.GetProperty("request");
        Check(request.GetProperty("profileFile").GetString() == profile &&
            request.GetProperty("classId").GetString() == "TEST_CLASS" &&
            request.GetProperty("era").GetString() == "late" &&
            request.GetProperty("section").GetString() == "tram" &&
            request.GetProperty("preserveView").GetBoolean() &&
            request.GetProperty("tramPoleId").GetString() == "fixture:tram_pole",
            "The assembled rail request lost draft or viewport preferences.");
        var alias = request.GetProperty("catalogueDrafts").EnumerateArray().Single();
        Check(alias.GetProperty("source").GetString() == source && alias.GetProperty("draft").GetString() == draft,
            "The assembled rail request lost the catalogue file alias.");

        long scene = reply.GetProperty("sceneRevision").GetInt64();
        var focus = (await fixture.Client.FocusRailClassSectionAsync("signals", scene)).GetProperty("request");
        Check(focus.GetProperty("section").GetString() == "signals" && focus.GetProperty("sceneRevision").GetInt64() == scene,
            "Rail focus did not identify the loaded scene and selected section.");
    }

    private static async Task PreCanceledAsync(string folder)
    {
        await using var fixture = await StartAsync(folder);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await ExpectCanceledAsync(fixture.Client.LoadRoadAsync(fixture.Road, token: canceled.Token), canceled.Token);
        var pong = await fixture.Client.PingAsync();
        Check(pong.GetProperty("command").GetString() == "ping", "Client unusable after pre-send cancellation.");
        Check(fixture.Commands.SequenceEqual(new[] { "ping" }), "A pre-canceled road command was sent.");
    }

    private static async Task QueuedCancellationAsync(string folder)
    {
        await using var fixture = await StartAsync(folder, loadDelayMs: 1_100);
        var load = fixture.Client.LoadRoadAsync(fixture.Road);
        await fixture.SeenAsync("loadRoad");
        using var canceled = new CancellationTokenSource();
        var ping = fixture.Client.PingAsync(canceled.Token);
        canceled.Cancel();
        await ExpectCanceledAsync(ping, canceled.Token);
        var resize = fixture.Client.ResizeAsync(900, 280);
        await Task.WhenAll(load, resize);
        Check(fixture.Commands.SequenceEqual(new[] { "loadRoad", "resize" }), "Canceled queued ping reached the renderer.");
    }

    private static async Task InFlightCancellationAsync(string folder)
    {
        await using var fixture = await StartAsync(folder, loadDelayMs: 1_800);
        using var canceled = new CancellationTokenSource();
        var load = fixture.Client.LoadRoadAsync(fixture.Road, token: canceled.Token);
        await fixture.SeenAsync("loadRoad");
        var watch = Stopwatch.StartNew();
        canceled.Cancel();
        await ExpectCanceledAsync(load, canceled.Token);
        Check(watch.Elapsed < TimeSpan.FromSeconds(1), "In-flight caller cancellation waited for native completion.");
        var ping = fixture.Client.PingAsync();
        await Task.Delay(300);
        Check(!ping.IsCompleted && fixture.Commands.SequenceEqual(new[] { "loadRoad" }),
            "Caller cancellation released the completion gate before the native road reply.");
        var pong = await ping.WaitAsync(TimeSpan.FromSeconds(5));
        Check(pong.GetProperty("command").GetString() == "ping", "Late road reply completed the next command.");
        Check(load.IsCanceled, "Late road reply changed the canceled caller task.");
        Check(fixture.Commands.SequenceEqual(new[] { "loadRoad", "ping" }), "Unexpected commands after cancellation.");
    }

    private static async Task RoutineTimeoutAsync(string folder)
    {
        await using var fixture = await StartAsync(folder, ignorePing: true);
        var watch = Stopwatch.StartNew();
        Task<JsonElement> timed = fixture.Client.PingAsync();
        await fixture.SeenAsync("ping");
        var queued = fixture.Client.ResizeAsync(900, 280);
        var timeout = await ExpectAsync<TimeoutException>(timed);
        Check(watch.Elapsed >= TimeSpan.FromSeconds(14) && watch.Elapsed < TimeSpan.FromSeconds(25),
            "Ordinary command did not retain the bounded 15-second deadline.");
        Check(timeout.Message.Contains("ping", StringComparison.OrdinalIgnoreCase), "Timeout does not identify its command.");
        var queuedError = await ExpectAsync<IOException>(queued.WaitAsync(TimeSpan.FromSeconds(2)));
        var newError = await ExpectAsync<IOException>(fixture.Client.GetStateAsync().WaitAsync(TimeSpan.FromSeconds(2)));
        Check(queuedError.Message.Contains("reopen", StringComparison.OrdinalIgnoreCase) &&
            newError.Message.Contains("reopen", StringComparison.OrdinalIgnoreCase), "Terminal timeout errors omit the reopen action.");
        Check(fixture.Commands.SequenceEqual(new[] { "ping" }), "Client sent queued/new commands after its terminal timeout.");
    }

    private static async Task ProcessExitAsync(string folder)
    {
        await using var fixture = await StartAsync(folder, loadDelayMs: 300, exitDuringLoad: true);
        var load = fixture.Client.LoadRoadAsync(fixture.Road);
        await fixture.SeenAsync("loadRoad");
        var ping = fixture.Client.PingAsync();
        var resize = fixture.Client.ResizeAsync(900, 280);
        foreach (Task<JsonElement> command in new[] { load, ping, resize })
            await ExpectAsync<IOException>(command.WaitAsync(TimeSpan.FromSeconds(4)));
        Check(fixture.Commands.SequenceEqual(new[] { "loadRoad" }), "Client wrote queued work after child exit.");
    }

    private static async Task NativeRejectionAsync(string folder)
    {
        await using var fixture = await StartAsync(folder, rejectFirstLoad: true);
        var error = await ExpectAsync<IOException>(fixture.Client.LoadRoadAsync(fixture.Road));
        Check(error.Message.Contains("Fixture rejected"), "Native command rejection lost its diagnostic.");
        var retry = await fixture.Client.LoadRoadAsync(fixture.Road);
        var pong = await fixture.Client.PingAsync();
        Check(retry.GetProperty("command").GetString() == "loadRoad" && pong.GetProperty("command").GetString() == "ping",
            "A native command rejection permanently faulted the client.");
    }

    private static async Task ExpectCanceledAsync(Task task, CancellationToken token)
    {
        var error = await ExpectAsync<OperationCanceledException>(task.WaitAsync(TimeSpan.FromSeconds(2)));
        Check(error.CancellationToken == token, "Cancellation exception did not retain the caller's token.");
    }
    private static async Task<T> ExpectAsync<T>(Task task) where T : Exception
    {
        try { await task; }
        catch (T error) { return error; }
        throw new IOException("Expected " + typeof(T).Name + ".");
    }
    private static JsonElement[] ReadRecords(string path)
    {
        try { return File.ReadAllLines(path).Where(line => line.Length > 0).Select(line => JsonDocument.Parse(line).RootElement.Clone()).ToArray(); }
        catch (IOException) { return []; }
    }
    private static string Argument(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : throw new ArgumentException(name + " requires a value.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new IOException(message); }
}
