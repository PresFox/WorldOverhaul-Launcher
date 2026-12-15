using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WorldOverhaul.Injector;

// Owns only the initial suspension and its thread handle, not the monitor's Process.
internal sealed class SuspendedGameProcess : IDisposable
{
    internal Process Process { get; }
    private nint thread;
    internal bool Resumed { get; private set; }
    private SuspendedGameProcess(Process process,nint thread) { Process=process;this.thread=thread; }
    internal static SuspendedGameProcess Start(ProcessStartInfo start) {
        if(start.UseShellExecute||start.Arguments.Length!=0)throw new ArgumentException("Suspended launch requires ArgumentList and no shell.");
        // Escape backslashes before quotes and before the closing quote using CRT rules.
        static string Argument(string text) {
            var result=new StringBuilder("\"");int slashes=0;
            foreach(char c in text) { if(c=='\\'){slashes++;continue;}result.Append('\\',c=='\"'?slashes*2+1:slashes);result.Append(c);slashes=0; }
            return result.Append('\\',slashes*2).Append('\"').ToString();
        }
        var command=new StringBuilder(string.Join(" ",new[]{start.FileName}.Concat(start.ArgumentList).Select(Argument)));
        string environment=string.Join("\0",start.Environment.Where(x=>x.Value!=null).OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).Select(x=>x.Key+"="+x.Value))+"\0\0";
        nint env=Marshal.StringToHGlobalUni(environment);
        try {
            var info=Win32Process.Create(start.FileName,command,0x4|0x400,env,
                string.IsNullOrEmpty(start.WorkingDirectory)?null:start.WorkingDirectory);
            try { return new SuspendedGameProcess(Process.GetProcessById((int)info.ProcessId),info.Thread); }
            catch { TerminateProcess(info.Process,1);Win32Process.CloseHandle(info.Thread);throw; }
            finally { Win32Process.CloseHandle(info.Process); }
        } finally { Marshal.FreeHGlobal(env); }
    }
    internal void ResumeAfterAttach() {
        if(Resumed)throw new InvalidOperationException("Game already resumed.");
        if(ResumeThread(thread)==uint.MaxValue)throw new Win32Exception(Marshal.GetLastWin32Error());
        Resumed=true;
    }
    public void Dispose() {
        // Never leave an unstarted orphan if attachment/validation is cancelled.
        if(!Resumed) { try { if(!Process.HasExited)Process.Kill(); } catch(InvalidOperationException) {} }
        if(thread!=0){Win32Process.CloseHandle(thread);thread=0;}
    }
    [DllImport("kernel32",SetLastError=true)] private static extern uint ResumeThread(nint thread);
    [DllImport("kernel32")] private static extern bool TerminateProcess(nint process,uint code);
}
