#if QA
using System.Diagnostics;
using System.Text.Json;
using System.IO;

namespace CarrierSelector;

internal sealed partial class AdapterClient
{
    internal bool DetachedForTest { get { lock(lifetime)return process==null; } }
}

// Test-only worker. A real redirected child process without any device,
// network or file access. It can only respond to this closed set of cases.
internal static class AdapterLife
{
    internal static int Respond()
    {
        if(Environment.GetEnvironmentVariable("TEST_MODE")!="adapterlife"||
           !Console.IsInputRedirected||!Console.IsOutputRedirected)return 64;
        int delay=0;
        while(Console.ReadLine() is {} line)
        {
            using var doc=JsonDocument.Parse(line);
            var id=doc.RootElement.GetProperty("id").GetInt64();
            string? method=doc.RootElement.GetProperty("method").GetString();
            if(method is "hello" or "health")
            {
                Thread.Sleep(15000);
                return 0;
            }
            if(method is "download" or "read")
            {
                for(int i=0;i<320;i++)
                {
                    Console.WriteLine(JsonSerializer.Serialize(new{type="progress",id,done=i,total=320}));
                    Thread.Sleep(75);
                }
                return 0;
            }
            if(method is "truncated" or "duplicate" or "wrong" or "unexpected" or "missing" or "quoted" or "alias")
            {
                string json=JsonSerializer.Serialize(new{type="final",id,success=true,data=Environment.ProcessId});
                switch(method)
                {
                    case "truncated":Console.Write(json);return 0;
                    case "duplicate":Console.WriteLine("{\"id\":9,"+json[1..]);continue;
                    case "missing":Console.WriteLine(JsonSerializer.Serialize(new{type="final",id,success=true}));continue;
                    case "quoted":Console.WriteLine(JsonSerializer.Serialize(new{type="final",id,success=true,data="1"}));continue;
                    case "alias":Console.WriteLine("{\"Data\":0,"+json[1..]);continue;
                    case "wrong":Console.WriteLine(JsonSerializer.Serialize(new{type="final",id=id+1,success=true,data=1}));continue;
                    case "unexpected":Console.WriteLine(JsonSerializer.Serialize(new{type="unsupported",id}));Console.WriteLine(json);continue;
                }
            }
            if(method=="retire-slow")
            {
                delay=650;
                Console.WriteLine(JsonSerializer.Serialize(new{type="final",id,success=true,data=Environment.ProcessId,renew=true}));
                continue;
            }
            if(method=="retire")
            {
                Console.WriteLine(JsonSerializer.Serialize(new{type="final",id,success=false,code="format",renew=true}));
                continue;
            }
            if(method=="no-reader")
            {
                Console.WriteLine(JsonSerializer.Serialize(new{type="final",id,success=true,data=Environment.ProcessId}));
                Thread.Sleep(15000);
                return 0;
            }
            if(method=="delayed")delay=370;
            else if(method=="stalled")delay=24000;
            else if(method!="echo")return 67;
            Console.WriteLine(JsonSerializer.Serialize(new{type="final",id,success=true,data=Environment.ProcessId}));
        }
        Thread.Sleep(delay);
        return 0;
    }

    internal static async Task Check()
    {
        await Frames();
        foreach(var method in new[]{"updates","rollback","apply","bind","reset","restore","delete","delete_profiles","archive_import"})
        {
            var pending=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancel=new CancellationTokenSource();
            var result=AdapterClient.Reader(pending.Task,method,cancel.Token);
            cancel.Cancel();
            await Task.Delay(60);
            bool expired=result.IsFaulted;
            pending.SetResult(1);
            try{await result;}catch(TimeoutException){}
            Lab.Require(expired==(method is "updates" or "rollback"),"cancel deadline only for plan, never apply · "+method);
        }
        foreach(string method in new[]{"hello","health","app_release","bind","reset","apply","restore","delete","delete_profiles"})
        {
            var signal=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending=AdapterClient.Reader(signal.Task,method,CancellationToken.None,0);
            await Task.Delay(20);
            bool expired=pending.IsFaulted;
            signal.SetResult(1);
            try{await pending;}catch(TimeoutException){}
            Lab.Require(expired==(method is "hello" or "health" or "app_release"),"startup deadline excludes changing commands · "+method);
        }
        await using(var link=new AdapterClient(true))
        {
            int pid=await link.Call<int>("echo");
            using var worker=Process.GetProcessById(pid);
            using var stop=new CancellationTokenSource(250);
            try{await link.Call<int>("hello",cancel:stop.Token).WaitAsync(TimeSpan.FromSeconds(8));
                throw new Exception("silent startup accepted");}
            catch(OperationCanceledException)when(stop.IsCancellationRequested){}
            Lab.Require(worker.HasExited&&await link.Call<int>("echo")!=pid,"silent startup cancelled and retried in fresh worker");
        }
        await using(var link=new AdapterClient(true))
        {
            int pid=await link.Call<int>("echo");
            using var worker=Process.GetProcessById(pid);
            var retiring=link.Call<int>("retire-slow");
            using var bound=new CancellationTokenSource(5000);
            while(!link.DetachedForTest)await Task.Delay(10,bound.Token);
            bool overlapped=!worker.HasExited;
            var timer=Stopwatch.StartNew();
            await Task.WhenAll(Enumerable.Range(0,8).Select(_=>link.ShutdownAsync())).WaitAsync(bound.Token);
            bool observed=worker.HasExited;
            timer.Stop();
            Lab.Require(await retiring.WaitAsync(bound.Token)==pid,"receipt belongs to retiring process");
            Lab.Log($"retiring worker joined in {timer.ElapsedMilliseconds} ms · {observed}");
            Lab.Require(overlapped&&observed,"shutdown joins a process already detached for renewal");
        }
        var hanging=new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timed=AdapterClient.Reader(hanging.Task,"settings",CancellationToken.None,0);
        try
        {
            await timed.WaitAsync(TimeSpan.FromSeconds(4));
            throw new Exception("Stalled settings reply was accepted");
        }
        catch(TimeoutException)
        {
            Lab.Require(timed.IsFaulted&&!hanging.Task.IsCompleted,"stalled local setting times out independently");
        }
        hanging.SetResult(1);
        const int oneMiB=1<<20;
        const string wireHead="{\"id\":9,\"method\":\"echo\",\"args\":{\"q\":\"\"}}\n";
        int size=oneMiB-wireHead.Length;
        var exact=WorkerCommand.Encode(9,"echo",new{q=new string('x',size-2)+"Ё"});
        Lab.Require(exact.WrittenCount==oneMiB && exact.WrittenSpan[^1]==10,
            "exact UTF-8 envelope with terminator");
        var escaped=WorkerCommand.Encode(9,"echo",new{q="A\r\nB\n\u0000Ё"});
        Lab.Require(escaped.WrittenSpan.Count((byte)10)==1,"single frame even with line breaks");
        try{WorkerCommand.Encode(9,"echo",new{q=new string('x',size-1)+"Ё"});throw new Exception("extra byte");}
        catch(AdapterException ex)when(ex.Code=="size"){}
        await using(var link=new AdapterClient(true))
        {
            int pid=await link.Call<int>("echo");
            try
            {
                await link.Call<int>("echo",new{q=new string('я',oneMiB/2)});
                throw new Exception("oversize reached the worker");
            }
            catch(AdapterException ex)when(ex.Code=="size"){}
            Lab.Require(await link.Call<int>("echo")==pid,"rejected before dispatch, same process");
        }
        await using(var link=new AdapterClient(true))
        {
            int pid=await link.Call<int>("no-reader");
            using var proc=Process.GetProcessById(pid);
            using var stop=new CancellationTokenSource(300);
            var elapsed=Stopwatch.StartNew();
            bool retired=false;
            var data=new{favorites=Enumerable.Repeat(new string('f',64),1900).ToArray()};
            var write=Task.Run(()=>link.Call<int>("settings",data,cancel:stop.Token));
            try{await write.WaitAsync(TimeSpan.FromSeconds(7));}
            catch(OperationCanceledException) when(stop.IsCancellationRequested){retired=true;}
            catch(TimeoutException){}
            Lab.Require(retired&&proc.HasExited&&elapsed.ElapsedMilliseconds is >=2400 and <7000,
                "stop before worker consumes input · "+elapsed.ElapsedMilliseconds+" ms");
            Lab.Require(await link.Call<int>("echo").WaitAsync(TimeSpan.FromSeconds(6))!=pid,
                "writer released after cancellation");
        }
        await using(var link=new AdapterClient(true))
        {
            int pid=await link.Call<int>("echo");
            using var proc=Process.GetProcessById(pid);
            using var stop=new CancellationTokenSource(200);
            var elapsed=Stopwatch.StartNew();
            bool retired=false;
            try{await link.Call<int>("read",cancel:stop.Token).WaitAsync(TimeSpan.FromSeconds(7));}
            catch(OperationCanceledException) when(stop.IsCancellationRequested){retired=true;}
            catch(TimeoutException){}
            Lab.Require(retired&&proc.HasExited&&elapsed.ElapsedMilliseconds is >=2400 and <7000,
                "read stop deadline survives progress · "+elapsed.ElapsedMilliseconds+" ms");
            Lab.Require(await link.Call<int>("echo")!=pid,"clean request after read stop");
        }
        await using(var files=new AdapterClient(true))
        {
            int pid=await files.Call<int>("echo");
            using var proc=Process.GetProcessById(pid);
            using var stop=new CancellationTokenSource(200);
            var elapsed=Stopwatch.StartNew();
            bool retired=false;
            try{await files.Call<int>("download",cancel:stop.Token).WaitAsync(TimeSpan.FromSeconds(14));}
            catch(AdapterException err)when(err.Code=="stopped_files"){retired=true;}
            catch(TimeoutException){}
            Lab.Require(retired&&proc.HasExited&&elapsed.ElapsedMilliseconds is >=7800 and <14000,
                "stop deadline survives continuous progress");
            Lab.Require(await files.Call<int>("echo")!=pid,"new file request starts a clean worker");
        }
        foreach(string method in new[]{"delayed","stalled","echo"})
        {
            var c=new AdapterClient(true);
            int pid=await c.Call<int>(method).WaitAsync(TimeSpan.FromSeconds(10));
            using var proc=Process.GetProcessById(pid);
            var first=c.DisposeAsync().AsTask();
            var again=c.DisposeAsync().AsTask();
            var together=Enumerable.Range(0,6).Select(_=>Task.Run(async()=>await c.DisposeAsync())).ToArray();
            await again.WaitAsync(TimeSpan.FromSeconds(6));
            bool observed=proc.HasExited;
            await Task.WhenAll(together.Append(first)).WaitAsync(TimeSpan.FromSeconds(6));
            Lab.Require(observed&&proc.HasExited,"second close waits for first "+method);
            try{await c.Call<int>("echo");throw new Exception("Worker reopened after dispose");}
            catch(Exception e)when(e is ObjectDisposedException or AdapterException){}
            Lab.Require(proc.HasExited,"no worker restart "+method);
        }
        await using var disposable=new AdapterClient(true);
        int original=await disposable.Call<int>("echo");
        try{await disposable.Call<int>("retire");throw new Exception("retire reported success");}
        catch(AdapterException e)when(e.Code=="format"){}
        Lab.Require(await disposable.Call<int>("echo")!=original,"honor explicit retire after read failure");
        foreach(string value in new[]{"truncated","duplicate","wrong","unexpected","missing","quoted","alias"})
        {
            try{
                _=await disposable.Call<int>(value).WaitAsync(TimeSpan.FromSeconds(6));
                throw new Exception("Invalid response accepted: "+value);
            }
            catch(AdapterException){Lab.Log("OK rejected "+value);}
            Lab.Require(await disposable.Call<int>("echo")>0,"new session after "+value);
        }
    }

    static async Task Frames()
    {
        string text=new string('x',16383)+"é\r\nПривет\n\n";
        using var buffer=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        var frames=new WorkerFrames(buffer,16386);
        Lab.Require(System.Text.Encoding.UTF8.GetString((await frames.Read()).Span).EndsWith("é\r"),
            "UTF-8 character crossing a pipe read with CRLF");
        Lab.Require(System.Text.Encoding.UTF8.GetString((await frames.Read()).Span)=="Привет"&&
                    (await frames.Read()).Length==0,"multiple frames in one read");
        foreach(int n in new[]{1024,16384,16385,32767,65536})
        {
            using var batch=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(new string('x',n)+"\n"+new string('y',n+1)+"\n"));
            var r=new WorkerFrames(batch,n);
            Lab.Require((await r.Read()).Length==n,"exact boundary "+n);
            try{await r.Read();throw new Exception("accepted oversized record");}catch(InvalidDataException){}
        }
        foreach(int n in new[]{65537,524288,524289,2097152})
        {
            byte[] line=System.Text.Encoding.UTF8.GetBytes(new string('x',n)+"\n"+new string('y',22341)+"\nOK\n");
            using var batch=new MemoryStream(line);
            var r=new WorkerFrames(batch);
            try{await r.Consume<int>(static (_,_)=>throw new JsonException());throw new Exception("bad reader accepted");}
            catch(JsonException){}
            Lab.Require(r.Retained is >0 and <=524288&&r.Cleared,"bounded scratch after decode error "+n);
            Lab.Require(await r.Consume(static (data,_)=>data.Length==22341&&!data.Span.ContainsAnyExcept((byte)'y'))&&r.Cleared,
                "no tail from longer response");
            Lab.Require((await r.Read()).Span.SequenceEqual("OK"u8),"preserve following frame");
        }
        using(var shortStream=new MemoryStream(Enumerable.Repeat((byte)1,57301).ToArray()))
        {
            var r=new WorkerFrames(shortStream);
            try{await r.Read();throw new InvalidDataException("truncated");}
            catch(EndOfStreamException){Lab.Require(r.Retained>0&&r.Cleared,"partial frame cleared on EOF");}
        }
        using var source=new MemoryStream(new byte[5*1024*1024]);
        var limited=new WorkerFrames(source,38400);
        try{await limited.Read();throw new Exception("accepted unterminated record");}
        catch(InvalidDataException){Lab.Require(source.Position<=49152,"bounded read before EOF");}
    }
}
#endif
