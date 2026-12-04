using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WorldOverhaul.Injector;

internal sealed record InGameBugReport(string Title, string Description, string SessionId, string[] Filenames)
{
    internal BugReportPayload BuildPayload(string gameRoot, string username, Guid launcherId, string releaseBranch,
        CancellationToken token = default) => InGameReportPackage.Build(this, gameRoot, username, launcherId, releaseBranch, token);

    internal async Task<string> Deliver(string gameRoot, string username, Guid launcherId, string releaseBranch,
        Func<BugReportPayload, CancellationToken, Task<string>> post, CancellationToken token = default,
        Action<string>? cleanupWarning = null)
    {
        var (report, cleanup) = await Task.Run(() =>
        {
            var session = InGameReportCleanup.Capture(gameRoot, SessionId);
            var payload = BuildPayload(gameRoot, username, launcherId, releaseBranch, token);
            session.IncludeGenerated("report.txt");
            session.IncludeGenerated(payload.Attachments[^1].Name);
            return (payload, session);
        }, token);
        string id = await post(report, token);
        if (!ulong.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ulong messageId)
            || messageId == 0)
            throw new IOException("Discord did not confirm delivery. The report files have been kept.");
        // Keep the pipe reservation until cleanup completes. A cleanup warning must
        // still acknowledge the confirmed submission so the player does not post twice.
        if (cleanup.ClearConfirmed() is string warning) cleanupWarning?.Invoke(warning);
        return id;
    }
}

// A successful reservation covers both packaging and confirmed delivery.
internal sealed class InGameBugReportServer : IDisposable
{
    private readonly int gamePid;
    private readonly Func<bool> available;
    private readonly Func<InGameBugReport,CancellationToken,Task> submit;
    private readonly Action<string> status;
    private readonly CancellationTokenSource stop = new();
    private readonly HashSet<Task> clients = [];
    private readonly TimeSpan timeout;
    private int reserved;
    internal string PipeName { get; }
    internal Task Completion { get; }
    internal bool IsBusy => Volatile.Read(ref reserved) != 0;
    internal InGameBugReportServer(int gamePid, Func<bool> available, Func<InGameBugReport,CancellationToken,Task> submit,
        Action<string> status, string? testPipeName = null, TimeSpan? timeout = null)
    {
        this.gamePid = gamePid; this.available = available; this.submit = submit; this.status = status;
        this.timeout = timeout ?? TimeSpan.FromMinutes(5);
        PipeName = testPipeName ?? "WorldOverhaul.BugReport." + gamePid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Completion = Task.Run(Listen);
    }
    private bool Ready => !stop.IsCancellationRequested && Volatile.Read(ref reserved) == 0 && available();
    private NamedPipeServerStream OpenPipe() => new(PipeName, PipeDirection.InOut, 254, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task Listen()
    {
        NamedPipeServerStream? listener = null;
        try {
            listener = OpenPipe();
            while (!stop.IsCancellationRequested) {
                await listener.WaitForConnectionAsync(stop.Token);
                var connected = listener;
                // The Loader opens a fresh connection immediately after a successful readiness probe.
                // Keep a pipe instance available even when the probe is handled synchronously.
                listener = OpenPipe();
                var task = Handle(connected);
                lock(clients) clients.Add(task);
                _ = task.ContinueWith(t => { lock(clients) clients.Remove(t); },TaskScheduler.Default);
            }
        }
        catch(OperationCanceledException) { }
        catch(Exception) { if (!stop.IsCancellationRequested) status("In-game bug reports are unavailable: the local connection could not be opened."); }
        finally {
            listener?.Dispose();
            stop.Cancel(); Task[] pending; lock(clients) pending = clients.ToArray();
            await Task.WhenAll(pending);
        }
    }
    private async Task Handle(NamedPipeServerStream pipe)
    {
        using(pipe)
        using(var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token)) {
            cancel.CancelAfter(timeout); bool ownsReservation = false;
            try {
                if (OperatingSystem.IsWindows() && (!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint pid) || pid != gamePid)) return;
                uint command = await Number(pipe,cancel.Token);
                if (command == 1) { await Reply(pipe,Ready,cancel.Token); return; }
                if (command != 2) { await Reply(pipe,false,cancel.Token); return; }
                if (!Ready || Interlocked.CompareExchange(ref reserved,1,0) != 0) { await Reply(pipe,false,cancel.Token); return; }
                ownsReservation = true;
                await Reply(pipe,true,cancel.Token);
                string title = await Text(pipe,320,80,cancel.Token);
                string description = await Text(pipe,16000,4000,cancel.Token);
                if (string.IsNullOrWhiteSpace(title) || title.Any(char.IsControl) || string.IsNullOrWhiteSpace(description)) throw new InvalidDataException();
                string sessionId = await Text(pipe,384,InGameScreenshots.MaxSessionIdLength,cancel.Token);
                if (!InGameScreenshots.IsSessionId(sessionId)) throw new InvalidDataException("Invalid report session folder name.");
                uint count = await Number(pipe,cancel.Token);
                if(count is 0 or > InGameReportPackage.MaxFiles) throw new InvalidDataException("Invalid number of in-game report attachments.");
                var filenames = new string[count];
                for(int i=0;i<count;i++) {
                    filenames[i] = await Text(pipe,32768,32768,cancel.Token);
                    if (!InGameScreenshots.IsFilename(filenames[i])) throw new InvalidDataException("Invalid report attachment filename.");
                }
                await submit(new(title,description,sessionId,filenames),cancel.Token);
                await Reply(pipe,true,cancel.Token);
            }
            catch(Exception ex) {
                if(ownsReservation && !stop.IsCancellationRequested) {
                    string reason = ex is InvalidDataException or IOException or UnauthorizedAccessException
                        ? ex.Message : "Check the launcher and Discord before submitting again.";
                    status("In-game bug report unconfirmed. " + reason);
                }
                try { if(pipe.IsConnected) await Reply(pipe,false,CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            }
            finally { if(ownsReservation) Interlocked.Exchange(ref reserved,0); }
        }
    }
    private static async Task<uint> Number(Stream stream,CancellationToken token)
    { var bytes = new byte[4]; await stream.ReadExactlyAsync(bytes,token); return BinaryPrimitives.ReadUInt32LittleEndian(bytes); }
    private static async Task<string> Text(Stream stream,int maxBytes,int maxCharacters,CancellationToken token)
    {
        uint size = await Number(stream,token); if(size > maxBytes) throw new InvalidDataException();
        var bytes = new byte[size]; await stream.ReadExactlyAsync(bytes,token);
        string text = new UTF8Encoding(false,true).GetString(bytes);
        if(text.Length > maxCharacters || text.Contains('\0')) throw new InvalidDataException(); return text;
    }
    private static async Task Reply(Stream stream,bool value,CancellationToken token)
    { await stream.WriteAsync(new byte[] { value ? (byte)1 : (byte)0 },token); await stream.FlushAsync(token); }
    public void Dispose() => stop.Cancel();
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint clientProcessId);
}
