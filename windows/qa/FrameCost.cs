#if QA
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// Isolated, in-memory worker replay. Do not write the payload to the report.
internal sealed partial class ShellWindow
{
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
