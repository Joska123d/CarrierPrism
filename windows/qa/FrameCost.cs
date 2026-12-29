#if QA
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// Isolated, in-memory worker replay. Do not write the payload to the report.
internal sealed partial class ShellWindow
{
    // Keep an extra test-only reference so that a GC cannot make the reuse
    // check flaky. Production decoders must never retain the input.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (WorkerFrames Reader,WeakReference Weak) FrameIdentity(int size)
    {
        var source=new byte[size+1];
        source[size]=10;
        var reader=new WorkerFrames(new MemoryStream(source));
        var weak=reader.Consume(static (chunk,_)=>{
            if(!System.Runtime.InteropServices.MemoryMarshal.TryGetArray(chunk,out var memory))throw new IOException();
            return new WeakReference(memory.Array);
        }).GetAwaiter().GetResult();
        return (reader,weak);
    }

    static void FrameBurst()
    {
        foreach(int length in new[]{524289,3111111,4194304,4194305})
        {
            var sample=FrameIdentity(length);
            GC.Collect(2,GCCollectionMode.Forced,true);
            Lab.Require(!sample.Weak.IsAlive&&sample.Reader.Retained<=512*1024,
                "oversize storage collectible with live reader "+length);
            GC.KeepAlive(sample.Reader);
        }
        foreach(int size in new[]{524289,1048576,3121001,4194304})
        {
            var source=new byte[size+4];
            source.AsSpan(0,size).Fill(0x5a);
            "\n42\n"u8.CopyTo(source.AsSpan(size));
            using var input=new MemoryStream(source);
            var reader=new WorkerFrames(input);
            byte[]? first=null;
            for(int i=0;i<4;i++)
            {
                input.Position=0;
                bool expected=i%2==1;
                bool failed=false;
                try
                {
                    reader.Consume<int>((chunk,_)=>{
                        if(chunk.Length!=size||chunk.Span.ContainsAnyExcept((byte)0x5a)||
                            !System.Runtime.InteropServices.MemoryMarshal.TryGetArray(chunk,out var memory))
                            throw new InvalidDataException("corrupt large frame");
                        first??=memory.Array!;
                        if(memory.Array!=first)throw new Exception("reallocated transient frame "+size);
                        return expected?throw new JsonException():size;
                    }).GetAwaiter().GetResult();
                }
                catch(JsonException){failed=true;}
                Lab.Require(failed==expected&&first!=null&&!first.AsSpan().ContainsAnyExcept((byte)0)&&
                    reader.Cleared&&reader.Retained<=512*1024&&
                    reader.Read().GetAwaiter().GetResult().Span.SequenceEqual("42"u8),
                    $"erased, bounded and next line safe {size} pass {i}");
            }
        }
    }

    static void FrameCost(Demo fake,string folder)
    {
        var table=new List<object>();
        foreach(string name in new[]{"one","device","disk","dense"})
        {
            var raw=File.ReadAllText(Path.Combine(fake.Root,(name=="dense"?"disk":name)+".json"));
            if(name=="dense")
            {
                var feed=JsonSerializer.Deserialize<CatalogData>(raw,JsonFormat.Options)!;
                var details=feed.Rows.MaxBy(x=>x.Features.Count)!.Features;
                Lab.Require(details.Count>8,"rich profile fixture");
                raw=JsonSerializer.Serialize(feed with{Rows=[..feed.Rows.Select(x=>x with{Features=details})]},JsonFormat.Options);
            }
            var blob=Encoding.UTF8.GetBytes("{\"type\":\"final\",\"success\":true,\"id\":1,\"data\":"+raw+"}\n");
            using var stream=new MemoryStream(blob);
            var reader=new WorkerFrames(stream);
            int n=name=="dense"?6:19,seen=0;
            void Bench(string op,Action act)
            {
                for(int i=0;i<3;i++)act();
                var times=new double[n];
                var bytes=new long[n];
                var gc=GC.GetTotalPauseDuration();
                for(int i=0;i<n;i++)
                {
                    long start=GC.GetAllocatedBytesForCurrentThread();
                    long at=Stopwatch.GetTimestamp();
                    act();
                    times[i]=Stopwatch.GetElapsedTime(at).TotalMicroseconds;
                    bytes[i]=GC.GetAllocatedBytesForCurrentThread()-start;
                }
                Array.Sort(times);Array.Sort(bytes);
                table.Add(new{name,op,size=blob.Length,n,us=times[n/2],tail=times[^1],bytes=bytes[n/2],
                    gc=(GC.GetTotalPauseDuration()-gc).TotalMilliseconds});
            }
            int Read()
            {
                stream.Position=0;
                var size=reader.Consume(static (frame,_)=>frame.Span[^1]=='}'?frame.Length:-1).GetAwaiter().GetResult();
                if(size!=blob.Length-1)throw new InvalidDataException();
                return size;
            }
            WorkerFrames.Reply<JsonElement> Next()
            {
                stream.Position=0;
                return reader.Next<JsonElement>(1).GetAwaiter().GetResult();
            }
            var msg=Next();
            var data=msg.Data.Deserialize<CatalogData>(JsonFormat.Options)!;
            int count=data.Rows.Length;
            Lab.Require(count>600&&data.Target!=null&&msg.Success,"realistic "+name);
            Bench("read",()=>{seen+=Read();});
            Bench("envelope",()=>{seen+=WorkerFrames.Parse<JsonElement>(blob.AsMemory(0,blob.Length-1),1).Success?1:0;});
            Bench("object",()=>{seen+=msg.Data.Deserialize<CatalogData>(JsonFormat.Options)!.Rows.Length;});
            Bench("full",()=>{
                var value=Next().Data.Deserialize<CatalogData>(JsonFormat.Options)!;
                if(value.Rows.Length!=count||!data.Target!.Same(value.Target)||data.Rows[^1].Key!=value.Rows[^1].Key)
                    throw new InvalidDataException();
            });
            Bench("typed",()=>{
                stream.Position=0;
                var value=reader.Next<CatalogData>(1).GetAwaiter().GetResult().Result();
                if(value.Rows.Length!=count||!data.Target!.Same(value.Target)||data.Rows[^1].Key!=value.Rows[^1].Key)
                    throw new InvalidDataException();
            });
            stream.Position=0;
            Lab.Require(seen>0&&reader.Cleared&&reader.Retained<=512*1024&&
                reader.Read().GetAwaiter().GetResult().Span.SequenceEqual(blob.AsSpan(0,blob.Length-1)),"frame replay "+name);
        }
        File.WriteAllText(Path.Combine(folder,"worker.json"),JsonSerializer.Serialize(table));
    }
}
#endif
