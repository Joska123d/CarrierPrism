#if QA
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// Independent reference for measuring decoding strategies.
internal sealed partial class ShellWindow
{
    static T OnePass<T>(byte[] payload)
    {
        var line=WorkerFrames.Parse<T>(payload,1);
        return line is {Type:"final",Success:true}?line.Result():throw new InvalidDataException();
    }
    static T TwoPass<T>(byte[] payload)
    {
        var line=WorkerFrames.Parse<JsonElement>(payload,1);
        return line.Success&&line.Type=="final"?line.Data.Deserialize<T>(JsonFormat.Options)??throw new InvalidDataException():
            throw new InvalidDataException();
    }

    static void TypedWire(Demo fake,string folder)
    {
        var outcome=new List<object>();
        foreach(string name in new[]{"disk","device","one"})
        {
            var raw=File.ReadAllText(Path.Combine(fake.Root,name+".json"));
            var data=Encoding.UTF8.GetBytes("{\"type\":\"final\",\"success\":true,\"id\":1,\"data\":"+raw+"}");
            var a=TwoPass<CatalogData>(data);
            var b=OnePass<CatalogData>(data);
            Lab.Require(a.Rows.Length==681&&JsonSerializer.SerializeToUtf8Bytes(a,JsonFormat.Options).AsSpan()
                .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b,JsonFormat.Options)),"matching projected fields "+name);
            long start;
            int n=38;
            var times=new[]{new double[n],new double[n]};
            var memory=new[]{new long[n],new long[n]};
            for(int i=-12;i<n;i++)
            {
                foreach(int op in (i%2!=0?new[]{0,1}:new[]{1,0}))
                {
                    long before=GC.GetAllocatedBytesForCurrentThread();
                    start=Stopwatch.GetTimestamp();
                    var result=op==0?TwoPass<CatalogData>(data):OnePass<CatalogData>(data);
                    if(i>=0)
                    {
                        times[op][i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                        memory[op][i]=GC.GetAllocatedBytesForCurrentThread()-before;
                    }
                    if(result.Rows[^1].Key!=b.Rows[^1].Key)throw new InvalidDataException();
                }
            }
            outcome.Add(new{name,times,memory});
        }
        foreach(string body in new[]{"{\"total\":1,\"cached\":1,\"missing\":0,\"errors\":0}",
            "{\"total\":1,\"total\":3}","{\"Total\":3,\"total\":4}","{\"total\":\"9\"}","{\"total\":true}",
            "{\"cached\":0,\"errors\":-1}","{}","null","[]","{\"total\":2147483648}"})
        {
            var data=Encoding.UTF8.GetBytes("{\"type\":\"final\",\"success\":true,\"id\":1,\"data\":"+body+"}");
            string Try(Func<byte[],DiskCounts> read)
            {
                try{return read(data).ToString();}
                catch(Exception e) when(e is JsonException or InvalidDataException){return "reject";}
            }
            outcome.Add(new{body,two=Try(TwoPass<DiskCounts>),single=Try(OnePass<DiskCounts>)});
        }
        File.WriteAllText(Path.Combine(folder,"typed.json"),JsonSerializer.Serialize(outcome));
    }
}
#endif
