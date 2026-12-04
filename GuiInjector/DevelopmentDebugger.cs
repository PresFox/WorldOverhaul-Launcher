using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace WorldOverhaul.Injector;

// Mirrors debugMcp/launch_game.py's shared server, without its build/deploy or
// legacy injector preparation. The launcher retains ownership of game startup.
internal sealed record DevelopmentDebugger(string GameRoot, string Cdb, string Frontend, int Port, string Symbols, string Sources)
{
    internal IReadOnlyList<string> StartupCommands { get; init; } = Array.Empty<string>();
    internal static string ParseStartup(string value) {
        if(value.Length<2||value[0]!='"'||value[^1]!='"')throw new InvalidDataException("debugger_startup requires a quoted command.");
        var command=new System.Text.StringBuilder();
        for(int i=1;i<value.Length-1;i++) {
            char c=value[i];
            if(c=='\\'&&i+1<value.Length-1&&value[i+1] is '"' or '\\')c=value[++i];
            else if(c=='"')throw new InvalidDataException("Escape embedded debugger quotes with a backslash.");
            command.Append(c);
        }
        string result=command.ToString();ValidateStartup(result);return result;
    }
    private static void ValidateStartup(string command) {
        if(string.IsNullOrWhiteSpace(command)||command.Any(char.IsControl))throw new InvalidDataException("Debugger startup commands must be nonempty single lines.");
        // Quoted event actions may contain gn: they run later, on an exception.
        // Top-level execution commands would resume before the ready marker.
        var top=new System.Text.StringBuilder();bool quoted=false;
        for(int i=0;i<command.Length;i++) {
            char c=command[i];
            if(c=='\\'&&i+1<command.Length&&command[i+1]=='"'){i++;continue;}
            if(c=='"'){quoted=!quoted;continue;}
            if(!quoted)top.Append(c);
        }
        if(quoted||top.ToString().IndexOfAny(['{','}'])>=0)throw new InvalidDataException("Debugger startup commands require balanced quotes and no top-level command blocks.");
        foreach(string part in top.ToString().Split(';')) {
            string op=part.Trim().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant()??"";
            if(op is "g" or "gc" or "gh" or "gn" or "gu" or "t" or "ta" or "tc" or "tb" or "tt" or "p" or "pa" or "pc" or "pt" or "q" or "qd" or "qq" or ".call" or ".restart" or ".detach" || op.StartsWith("$") || op.StartsWith("~"))
                throw new InvalidDataException("Debugger startup commands must not resume, step or detach the target. The launcher sends g last.");
        }
    }
    internal string ClientCommand(int pid,string marker) {
        foreach(string command in StartupCommands)ValidateStartup(command);
        string startup=StartupCommands.Count==0?"":string.Join("; ",StartupCommands)+"; ";
        return $".if (@$tpid == 0n{pid}) {{ {startup}.echo {marker}; g }} .else {{ .echo WO_WRONG_DEBUG_TARGET }}";
    }
    internal string Connection => $"tcp:Port={Port},Server=localhost";
    internal string SessionFile => Path.Combine(GameRoot,"WorldOverhaul/logs/debug_sessions",$"server_{Port}.json");
    internal static int ParsePort(string? value) => int.TryParse(value,out int port) && port is >0 and <=65535 ? port : 5005;
    internal static string SymbolPath(string root,string branch = "stable") {
        string build=DevelopmentArtifacts.BuildRoot(root,branch),mod=Path.Combine(root,"WorldOverhaul");
        return string.Join(';', new[]{ $"srv*{Path.Combine(build,"symbols")}*https://msdl.microsoft.com/download/symbols",
            mod,Path.Combine(mod,branch.Equals("experimental",StringComparison.OrdinalIgnoreCase)?"bin-exp":"bin"),Path.Combine(mod,branch.Equals("experimental",StringComparison.OrdinalIgnoreCase)?"bin-exp/tools":"bin/tools"),Path.Combine(build,"bin/RelWithDebInfo"),
            Path.Combine(build,"bin/tools/RelWithDebInfo"),Path.Combine(build,"roadsTrafficRouting/RelWithDebInfo"),
            Path.Combine(build,"bin/Debug"),Path.Combine(build,"loader/bin/Debug"),Path.Combine(build,"roadsTrafficRouting/Debug") });
    }
    private static bool Listening(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(p=>p.Port==port);
    internal static DevelopmentDebugger Prepare(string root,string branch = "stable") {
        string cdb=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Windows Kits/10/Debuggers/x64/cdb.exe");
        string gui=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft/WindowsApps/WinDbgX.exe");
        if(!File.Exists(cdb))throw new IOException("Development launch requires the Windows x64 Debugging Tools (cdb.exe).");
        int port=ParsePort(Environment.GetEnvironmentVariable("WINDBG_MCP_PORT"));
        if(Listening(port))throw new IOException($"Debugger port {port} is already in use. Close the previous debug session before pressing Play.");
        foreach(var name in new[]{"DebugInjector","debug-injector"})foreach(var process in Process.GetProcessesByName(name))using(process)
            throw new IOException("The legacy DebugInjector is running. Close it before using Play; the launcher now handles development injection.");
        foreach(string directory in new[]{"WorldOverhaul/logs/debug_sessions","WorldOverhaul/dumps"})Directory.CreateDirectory(Path.Combine(root,directory));
        Directory.CreateDirectory(Path.Combine(DevelopmentArtifacts.BuildRoot(root,branch),"symbols"));
        return new(root,cdb,File.Exists(gui)?gui:cdb,port,
            Environment.GetEnvironmentVariable("WINDBG_MCP_SYMPATH") is {Length:>0} sym?sym:SymbolPath(root,branch),
            Environment.GetEnvironmentVariable("WINDBG_MCP_SRCPATH") is {Length:>0} src?src:Path.Combine(root,branch.Equals("experimental",StringComparison.OrdinalIgnoreCase)?"WorldOverhaul/src_experimental/main":"WorldOverhaul/src"));
    }
    internal ProcessStartInfo ServerStart(int pid,bool suspended = false) {
        var start=new ProcessStartInfo(Frontend){WorkingDirectory=GameRoot,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        foreach(string arg in new[]{"-server",$"tcp:port={Port}","-G","-y",Symbols,"-srcpath",Sources,"-p",pid.ToString(System.Globalization.CultureInfo.InvariantCulture)})start.ArgumentList.Add(arg);
        if(suspended)start.ArgumentList.Add("-pb"); // Initial loader break already stops a newly suspended process.
        if(Frontend==Cdb){start.ArgumentList.Add("-pd");start.ArgumentList.Add("-lines");}
        return start;
    }
    internal async Task Attach(Process game,Action<string> report,CancellationToken cancellation,Action? resumeAfterAttach = null) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromSeconds(90));
        var token=timeout.Token;
        report($"Attaching development debugger to game PID {game.Id}…");
        using var server=Process.Start(ServerStart(game.Id,resumeAfterAttach!=null))??throw new IOException("Could not start the development debugger.");
        // WinDbgX's app alias may hand off to another process. Do not select a
        // game by basename or mistake the alias exiting for attachment failure.
        while(true){
            token.ThrowIfCancellationRequested();
            if(game.HasExited)throw new IOException("Game exited before debugger attachment.");
            if(CheckRemoteDebuggerPresent(game.Handle,out bool attached)&&attached&&Listening(Port))break;
            if(Frontend==Cdb&&server.HasExited)throw new IOException("The debug server exited before attaching.");
            await Task.Delay(100,token);
        }
        // The debugger owns this PID now. Release CREATE_SUSPENDED so startup
        // reaches its initial debugger stop; user commands and g follow below.
        resumeAfterAttach?.Invoke();
        if(resumeAfterAttach!=null)SessionLog.Current?.Write($"Released initial suspension for debugger-attached PID {game.Id}");
        string marker="WO_DEBUG_READY_"+Guid.NewGuid().ToString("N");
        var clientStart=new ProcessStartInfo(Cdb){WorkingDirectory=GameRoot,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        string commands=ClientCommand(game.Id,marker);
        SessionLog.Current?.Write("Debugger startup command: "+commands);
        // ArgumentList handles Windows quoting; embedded cdb quotes must remain literal.
        foreach(string arg in new[]{"-remote",Connection,"-c",commands})clientStart.ArgumentList.Add(arg);
        using var client=Process.Start(clientStart)??throw new IOException("Could not connect to the development debugger.");
        var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.OutputDataReceived+=(_,e)=>{if(e.Data?.Trim()==marker)ready.TrySetResult();};
        client.ErrorDataReceived+=(_,_)=>{};
        client.BeginOutputReadLine();client.BeginErrorReadLine();
        try {
            var exited=client.WaitForExitAsync(token);
            if(await Task.WhenAny(ready.Task,exited).WaitAsync(token)!=ready.Task)throw new IOException("Debugger client exited before confirming the game PID.");
            await ready.Task;

            // As in launch_game.py, let the remote client's Go command reach
            // the server before disposing the short-lived client.
            await Task.Delay(1500,token);
            Directory.CreateDirectory(Path.GetDirectoryName(SessionFile)!);
            string json=JsonSerializer.Serialize(new {pid=game.Id,exe=Path.Combine(GameRoot,"SOVIET64.exe"),port=Port,connection=Connection,
                frontend=Frontend==Cdb?"console":"gui",server_pid=server.Id,started=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")});
            File.WriteAllText(SessionFile,json);
            report($"Development debugger attached to PID {game.Id}; {Connection}");
        } finally {
            // Only terminate this disposable REMOTE client. Never terminate
            // the debug server or game, and never send q to their session.
            if(!client.HasExited){client.Kill();await client.WaitForExitAsync();}
        }
    }
    internal void RemoveSession(int pid) {
        try {if(File.Exists(SessionFile)){using var json=JsonDocument.Parse(File.ReadAllText(SessionFile));if(json.RootElement.GetProperty("pid").GetInt32()==pid)File.Delete(SessionFile);}}
        catch(Exception ex){SessionLog.Current?.Write("Debugger session cleanup: "+ex.Message);}
    }
    [DllImport("kernel32",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CheckRemoteDebuggerPresent(nint process,[MarshalAs(UnmanagedType.Bool)]out bool present);
}
