using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace WorldOverhaul.Injector;

internal static class DevelopmentDebuggerTests
{
    internal static void Run() {
        if(DevelopmentDebugger.ParsePort(null)!=5005||DevelopmentDebugger.ParsePort("bad")!=5005||DevelopmentDebugger.ParsePort("6500")!=6500)
            throw new Exception("Debugger port defaults");
        string gameRoot = Path.Combine(Path.GetTempPath(), "Game root");
        string runtime = Path.Combine(gameRoot, "WorldOverhaul");
        string[] symbols = DevelopmentDebugger.SymbolPath(gameRoot).Split(';');
        if (!new[]{runtime, Path.Combine(runtime, "bin"), Path.Combine(runtime, "bin-exp")}.All(symbols.Contains))
            throw new Exception("Debugger must resolve symbols from the installed Loader and both component directories.");
        var settings=new DevelopmentDebugger("C:\\Game root","cdb.exe","WinDbgX.exe",5005,"symbols with spaces","source with spaces");
        var parsed=InjectorConfiguration.Parse("debugger_startup=\"sxe -c \\\"kn 20; gn\\\" eh\"\ndebugger_startup=\".echo ready\"\n");
        if(parsed.DebuggerStartup.Length!=2||parsed.DebuggerStartup[0]!="sxe -c \"kn 20; gn\" eh")throw new Exception("Startup quote parsing/order");
        string command=(settings with { StartupCommands=parsed.DebuggerStartup }).ClientCommand(123,"READY");
        if(command!=".if (@$tpid == 0n123) { sxe -c \"kn 20; gn\" eh; .echo ready; .echo READY; g } .else { .echo WO_WRONG_DEBUG_TARGET }")throw new Exception("Startup PID guard/order/quotes");
        if(settings.ClientCommand(123,"READY")!=".if (@$tpid == 0n123) { .echo READY; g } .else { .echo WO_WRONG_DEBUG_TARGET }")throw new Exception("Default debugger behavior changed");
        foreach(string bad in new[]{"g",".echo x; gn","p",".restart",".echo x }",""}) {
            try { DevelopmentDebugger.ParseStartup("\""+bad+"\"");throw new Exception("Accepted unsafe startup: "+bad); }
            catch(InvalidDataException) { }
        }
        var start=settings.ServerStart(123);
        if(start.ArgumentList.Contains("-g")||!start.ArgumentList.Contains("123")||!start.ArgumentList.Contains("symbols with spaces")||!start.ArgumentList.Contains("-p"))throw new Exception("Debugger attach command");
        if(!start.ArgumentList.Contains("source with spaces") || (settings with {Sources=null}).ServerStart(123).ArgumentList.Contains("-srcpath"))
            throw new Exception("Debugger source path override");
        if(!settings.ServerStart(123,true).ArgumentList.Contains("-pb") || start.ArgumentList.Contains("-pb"))throw new Exception("Suspended attachment must suppress only the extra attach breakpoint.");
        if(settings.Connection!="tcp:Port=5005,Server=localhost"||!settings.SessionFile.EndsWith("server_5005.json"))throw new Exception("Debugger discovery compatibility");
    }
    internal static async Task<int> Smoke(string root,bool gui=false) {
        Run();
        var settings=DevelopmentDebugger.Prepare(root);
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();int port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
        string fixtureRoot=Path.Combine(Path.GetTempPath(),"wo-debugger-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fixtureRoot);
        string finish=Path.Combine(fixtureRoot,"finish");
        // Exercise the attach/server/remote-client protocol against a disposable
        // launcher fixture, never the user's game and never a real bug report.
        settings=settings with {GameRoot=fixtureRoot,Frontend=gui?settings.Frontend:settings.Cdb,Port=port};
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
        start.ArgumentList.Add("--development-debugger-fixture");start.ArgumentList.Add(finish);
        using var suspended=SuspendedGameProcess.Start(start);
        using var child=suspended.Process;
        try {
            await Task.Delay(300);
            if(File.Exists(finish+".started"))throw new Exception("Fixture ran before debugger attachment.");
            await settings.Attach(child,Console.WriteLine,CancellationToken.None,suspended.ResumeAfterAttach);
            using(var json=JsonDocument.Parse(File.ReadAllText(settings.SessionFile)))
                if(json.RootElement.GetProperty("pid").GetInt32()!=child.Id)throw new Exception("Wrong debug session PID");
            if(!File.Exists(finish+".started"))throw new Exception("Fixture did not run after debugger resume.");
            File.WriteAllText(finish,"");
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            settings.RemoveSession(child.Id);
            if(File.Exists(settings.SessionFile))throw new Exception("Session cleanup failed");
            Console.WriteLine("PASS: real debugger attach, PID handshake, resume, session discovery, normal fixture exit and cleanup.");return 0;
        } finally {File.WriteAllText(finish,"");}
    }
}
