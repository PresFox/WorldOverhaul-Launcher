using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class WineUpdaterHandoff
{
    internal static bool Available => OperatingSystem.IsWindows() &&
        GetProcAddress(GetModuleHandleW("ntdll.dll"), "wine_get_version") != 0;

    internal static async Task<HandoffResult> RunAsync(HandoffRequest request, CancellationToken token,
        TimeSpan timeout, Func<string,string?> read)
    {
        // Unique persistent files: the service must not depend on a process's
        // /proc filesystem view, which disappears when the launcher exits.
        string folder = Path.Combine(Path.GetDirectoryName(request.ReadyFile)!, "systemd-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        foreach (var resource in new[] { ("UpdaterWineDetection", "detect-wine.py"), ("UpdaterSystemd", "updater-systemd.py") })
        {
            using var stream = typeof(WineUpdaterHandoff).Assembly.GetManifestResourceStream(resource.Item1)!;
            using var output = File.Create(Path.Combine(folder, resource.Item2));
            stream.CopyTo(output);
        }
        string unit = "worldoverhaul-updater-"+Guid.NewGuid().ToString("N");
        string file = Path.Combine(folder, "request.json");
        File.WriteAllText(file, JsonSerializer.Serialize(new {
            install = UnixPath(request.InstallRoot), updater = request.UpdaterPath,
            arguments = InjectorHandoff.Arguments(request), unit
        }));
        var command = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "system32", "start.exe")) {
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (string arg in new[] { "/unix", "/usr/bin/python3", UnixPath(Path.Combine(folder,"updater-systemd.py")), UnixPath(file) })
            command.ArgumentList.Add(arg);
        SessionLog.Current?.Write($"Launcher updater Linux handoff: systemd user unit={unit}; request={file}");
        using var bridge = Process.Start(command);
        var clock = Stopwatch.StartNew();
        string resultFile = Path.ChangeExtension(file,".result");
        while (!File.Exists(resultFile))
        {
            token.ThrowIfCancellationRequested();
            if (clock.Elapsed > TimeSpan.FromSeconds(40))
                return new(false,null,"Linux updater handoff failed: no systemd-run result. Python 3 and a working systemd user session are required. The launcher stays open.");
            await Task.Delay(200,token);
        }
        using var result = JsonDocument.Parse(File.ReadAllText(resultFile));
        string detail = result.RootElement.GetProperty("detail").GetString() ?? "";
        SessionLog.Current?.Write($"Launcher updater systemd-run: {detail}");
        if (!result.RootElement.GetProperty("ok").GetBoolean())
            return new(false,null,"Linux updater handoff failed: "+detail);
        // systemd-run exits after submitting the service. Its exit is not the
        // updater's exit; the ready document still verifies the live updater PID.
        return await InjectorHandoff.WaitForReady(request, () => read(request.ReadyFile),
            () => (false,(int?)null), timeout,token);
    }

    private static string UnixPath(string path)
    {
        nint value = wine_get_unix_file_name(path);
        if (value == 0) throw new IOException("Wine could not translate path: "+path);
        try { return Marshal.PtrToStringUTF8(value) ?? throw new IOException("Empty Wine path: "+path); }
        finally { HeapFree(GetProcessHeap(),0,value); }
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
    [DllImport("kernel32",CharSet=CharSet.Ansi,ExactSpelling=true)] private static extern nint GetProcAddress(nint module,string name);
    [DllImport("kernel32",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern nint wine_get_unix_file_name(string path);
    [DllImport("kernel32")] private static extern nint GetProcessHeap();
    [DllImport("kernel32")] private static extern bool HeapFree(nint heap,uint flags,nint memory);
}
