using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Pipes;
using System.Text;

namespace WorldOverhaul.Injector;

internal static class InGameBugReportTests
{
    internal static async Task Run()
    {
        static void Check(bool ok,string message) { if(!ok) throw new Exception("In-game bug report: " + message); }
        string name = "WorldOverhaul.BugReport.Test." + Guid.NewGuid().ToString("N");
        bool available = true; int sent = 0; bool fail = false;
        const string title = "Track issue", description = "Description ✓";
        InGameBugReport? received = null;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new InGameBugReportServer(Environment.ProcessId,() => available,async (report,token) => {
            received = report;
            Interlocked.Increment(ref sent); entered.TrySetResult(); await finish.Task.WaitAsync(token);
            if(fail) throw new IOException("simulated upload failure");
        },_ => { },name,TimeSpan.FromSeconds(3));
        async Task<NamedPipeClientStream> Connect() {
            var client = new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
            await client.ConnectAsync(2000); return client;
        }
        async Task<byte> Ready() { using var client = await Connect(); await Number(client,1); return await Read(client); }
        async Task<NamedPipeClientStream> Reserve() { var client = await Connect(); await Number(client,2); Check(await Read(client)==1,"reservation rejected"); return client; }
        async Task AwaitReady() {
            for(int i=0;i<100;i++) { if(await Ready()==1) return; await Task.Delay(10); }
            throw new Exception("Reservation was not released");
        }
        async Task SendFrame(Stream pipe, byte[] session, params string[] filenames) {
            using var frame = new MemoryStream();
            await Text(frame,title);
            await Text(frame,description);
            await Number(frame,(uint)session.Length);
            await frame.WriteAsync(session);
            await Number(frame,(uint)filenames.Length);
            foreach(string filename in filenames) await Text(frame,filename);
            await pipe.WriteAsync(frame.ToArray());
            await pipe.FlushAsync();
        }
        async Task RejectSession(byte[] session,string reason) {
            int before = sent;
            using var client = await Reserve();
            await Text(client,title);
            await Text(client,description);
            await Number(client,(uint)session.Length);
            // The server can reject an oversized length before reading any of its bytes.
            // Stop at the invalid field so the negative acknowledgement is observable on Windows.
            if(session.Length is > 0 and <= 384) await client.WriteAsync(session);
            Check(await Read(client).WaitAsync(TimeSpan.FromSeconds(2))==0,reason);
            await AwaitReady();
            Check(sent==before,"invalid session reached submission: "+reason);
        }
        string maxSession = new('界',128); // 384 UTF-8 bytes.
        string[] filenames = ["arrival.png","clip.webm","dépôt.jpg","profile.jsonl"];
        Check(await Ready()==1,"initial readiness");
        available=false; Check(await Ready()==0,"missing username readiness"); available=true;
        using(var active = await Reserve()) {
            Check(await Ready()==0,"busy readiness");
            using(var second=await Connect()) { await Number(second,2); Check(await Read(second)==0,"second reservation accepted"); }
            await SendFrame(active,Encoding.UTF8.GetBytes(maxSession),filenames);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2)); Check(sent==1,"wrong submission count");
            Check(received is { Title: title, Description: description } && received.SessionId==maxSession &&
                received.Filenames.SequenceEqual(filenames),"title, description, 384-byte session ID and ordered mixed attachments");
            Check(await Ready()==0,"busy cleared before upload"); finish.TrySetResult(); Check(await Read(active)==1,"completion acknowledgement");
        }
        await AwaitReady();
        using(var abandoned = await Reserve()) { }
        await AwaitReady();
        using(var invalid = await Reserve()) { await Number(invalid,321); Check(await Read(invalid)==0,"oversized title accepted"); }
        await AwaitReady();
        using(var invalid = await Reserve()) { await Text(invalid,title); await Text(invalid,description); await Text(invalid,"12345"); await Number(invalid,12); Check(await Read(invalid)==0,"too many listed attachments accepted"); }
        await AwaitReady();
        using(var invalid = await Reserve()) { await Number(invalid,2); await invalid.WriteAsync(new byte[]{0xC0,0xAF}); Check(await Read(invalid)==0,"invalid UTF8 accepted"); }
        await AwaitReady();
        await RejectSession(Encoding.UTF8.GetBytes(maxSession+"x"),"385-byte session ID accepted");
        await RejectSession([0xC0,0xAF],"invalid UTF-8 in session ID accepted");
        foreach(string invalid in new[]{"","..","group/child",@"group\child"})
            await RejectSession(Encoding.UTF8.GetBytes(invalid),"non-folder session ID accepted");
        int beforeEmpty = sent;
        using(var empty = await Reserve()) {
            await SendFrame(empty,"12345"u8.ToArray());
            Check(await Read(empty)==0 && sent==beforeEmpty,"empty attachment list reached submission");
        }
        await AwaitReady();
        using(var full = await Reserve()) {
            var maximum = Enumerable.Range(1,9).Select(i => i + ".png").Append("capture.webm").Append("profile.jsonl").ToArray();
            await SendFrame(full,"12345"u8.ToArray(),maximum);
            Check(await Read(full)==1 && received!.Filenames.SequenceEqual(maximum),"nine screenshots plus video and performance report");
        }
        await AwaitReady(); fail=true;
        using(var failed = await Reserve()) { await SendFrame(failed,"12345"u8.ToArray(),"profile.jsonl"); Check(await Read(failed)==0 && received!.Filenames.SequenceEqual(["profile.jsonl"]),"failed upload acknowledged success or omitted a profile-only report"); }
        await AwaitReady();
        using(var stalled = await Reserve()) { Check(await Read(stalled)==0,"timeout should reject stalled payload"); }
        await AwaitReady();
        server.Dispose(); await server.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        // Same-user processes cannot impersonate the validated game's identity.
        if(OperatingSystem.IsWindows()) {
            using var wrongPid = new InGameBugReportServer(int.MaxValue,()=>true,(_,_)=>Task.CompletedTask,_=>{},name);
            using var client = await Connect();
            try { await Number(client,1); Check(await Read(client)!=1,"wrong PID accepted"); } catch(EndOfStreamException) { } catch(IOException) { }
            wrongPid.Dispose(); await wrongPid.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        }
        Console.WriteLine("In-game bug report IPC passed: readiness, reservation, overlap rejection, UTF8/bounds, disconnect, upload failure, timeout, shutdown and PID binding.");
    }
    internal static async Task RunNative(string executable,string output)
    {
        string root=Path.GetFullPath(Path.Combine(output,"native",Guid.NewGuid().ToString("N")));
        string logs=Path.Combine(root,"WorldOverhaul","logs");
        Directory.CreateDirectory(logs);
        const string sessionId="12345", screenshot="screenshot.png";
        byte[] expected=[137,80,78,71,13,10,26,10,1];
        byte[] other=[137,80,78,71,13,10,26,10,2];
        foreach(var (folder,bytes) in new[]{(sessionId,expected),("54321",other)}) {
            string session=Directory.CreateDirectory(Path.Combine(root,"WorldOverhaul","reports",folder)).FullName;
            File.WriteAllBytes(Path.Combine(session,screenshot),bytes);
            File.WriteAllText(Path.Combine(session,"20261123-130000-bug_report_log.txt"),
                $"fixture#2#100#10#13:00:00#ERROR#native-receive-session-{folder}\n");
        }
        File.WriteAllBytes(InGameScreenshots.Resolve(root,screenshot),other);
        foreach(string invalid in new[]{"../escape.png","sub/image.png",@"C:\outside.png",@"sub\image.png","image.png:stream"}) {
            if(InGameScreenshots.IsFilename(invalid)) throw new Exception("Invalid screenshot filename accepted");
        }
        var start=new System.Diagnostics.ProcessStartInfo(Path.GetFullPath(executable)) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
        start.ArgumentList.Add("--client"); start.ArgumentList.Add(logs); start.ArgumentList.Add(screenshot);
        using var process=System.Diagnostics.Process.Start(start) ?? throw new IOException("Native fixture could not start.");
        var stdout=process.StandardOutput.ReadToEndAsync(); var stderr=process.StandardError.ReadToEndAsync(); int received=0;
        using var server=new InGameBugReportServer(process.Id,()=>true,async (request,token)=>{
            if(request.Title!="Native integration report" || request.Description!="Native Loader to managed launcher test." ||
                request.SessionId!=sessionId || !request.Filenames.SequenceEqual([screenshot]))
                throw new Exception("Native IPC payload mismatch");
            var payload=request.BuildPayload(root,"reporter.test",Guid.NewGuid(),"experimental");
            if(!payload.Attachments.Single(a=>a.Name==screenshot).Bytes.SequenceEqual(expected))
                throw new Exception("Report image differs from its session's screenshot");
            using var stream=new MemoryStream(payload.Attachments.Single(a=>a.Name==payload.Code.ToLowerInvariant()+"_"+sessionId+".zip").Bytes);
            using var archive=new ZipArchive(stream,ZipArchiveMode.Read);
            using var reader=new StreamReader(archive.GetEntry("severity-2-and-higher.jsonl")!.Open());
            if(!reader.ReadToEnd().Contains("native-receive-session-"+sessionId)) throw new Exception("Missing session log in native pipe fixture");
            Interlocked.Increment(ref received); await Task.Delay(200,token);
        },message=>Console.WriteLine(message));
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25));
        Console.Write(await stdout); Console.Error.Write(await stderr);
        if(process.ExitCode!=0 || received!=1) throw new Exception("Native client failed or report not received: exit="+process.ExitCode+", received="+received);
        server.Dispose(); await server.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        Console.WriteLine("Native pipe client and managed report packaging passed with a fixture-supplied seven-field session log and mock upload.");
    }
    private static async Task Number(Stream stream,uint value) { var bytes = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(bytes,value); await stream.WriteAsync(bytes); await stream.FlushAsync(); }
    private static async Task Text(Stream stream,string value) { byte[] bytes=Encoding.UTF8.GetBytes(value); await Number(stream,(uint)bytes.Length); await stream.WriteAsync(bytes); await stream.FlushAsync(); }
    private static async Task<byte> Read(Stream stream) { byte[] bytes=new byte[1]; await stream.ReadExactlyAsync(bytes).AsTask().WaitAsync(TimeSpan.FromSeconds(5)); return bytes[0]; }
}
