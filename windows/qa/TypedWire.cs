#if QA
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// Independent reference for measuring decoding strategies.
internal sealed partial class ShellWindow
{
    static async Task TransferFrames(string folder)
    {
        var keys=JsonSerializer.Deserialize<string[]>(File.ReadAllBytes(Path.Combine(folder,"expected-keys.json")))!;
        Lab.Require(keys.Length==679&&keys.Distinct().Count()==679,"full transfer fixture");
        var scenarios=new (int Total,int Partial,bool Damaged)[]{
            (1,0,false),(17,0,false),(18,0,false),(19,0,false),(63,17,false),
            (64,18,false),(65,19,false),(65,64,true),(66,0,true),(679,0,false)};
        using var stream=File.OpenRead(Path.Combine(folder,"transfer.ndjson"));
        var input=new WorkerFrames(stream);
        int frames=0,id=0,totalItems=0,saved=0;
        foreach(var (count,partial,damage) in scenarios)
        {
            id++;
            List<string> progress=[];
            while(true)
            {
                var frame=await input.Next<DownloadResult>(id);
                frames++;
                if(frame.Type=="items")progress.AddRange(frame.Items.Select(item=>item.Key));
                if(frame.Type!="final")continue;
                var result=frame.Result();
                var expected=keys.Take(count).ToArray();
                var arrived=keys.Take(partial>0?partial:count).ToArray();
                Lab.Require(frame.Success&&progress.SequenceEqual(arrived)&&
                    result.Target is {Product:"iPhone18,1",Hardware:"V53AP",Version:"27.2.1",Build:"24B156"}&&
                    MatchesDownload(result.Target,expected,result)&&result.Bytes==0&&result.Fetched==0&&
                    result.Items.Select(x=>x.Key).SequenceEqual(arrived.Skip(damage?1:0))&&
                    result.Status==(partial>0?"cancelled":damage?"failed":"verified")&&
                    result.Issues.Length==(damage?1:0)&&
                    (!damage||result.Issues[0].Key==keys[0]&&result.Issues[0].Kind=="readback"),
                    $"receipt {id}, progress {progress.Count}, saved {result.Saved}");
                Lab.Require(!MatchesDownload(result.Target,expected,result with{Saved=result.Saved+1})&&
                    !MatchesDownload(result.Target,expected.Append(expected[0]),result),"altered transfer rejected");
                totalItems+=progress.Count;saved+=result.Saved;
                break;
            }
        }
        try{await input.Next<DownloadResult>(id);throw new InvalidDataException("Unexpected transfer frame");}
        catch(EndOfStreamException){}
        Lab.Log($"Transfers {id}, frames {frames}, provisional {totalItems}, final {saved}");
        Lab.Require(id==10&&totalItems==918&&saved==916,"exact handoff through transfer queue");
    }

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
        var id=new string('a',36);
        bool Accept<T>(object value)
        {
            var data=JsonSerializer.SerializeToUtf8Bytes(new{type="final",id=1,success=true,data=value});
            try{OnePass<T>(data);return true;}
            catch(Exception e) when(e is JsonException or InvalidDataException){return false;}
        }
        object[] valid=[
            new{count=1,state="one",session=id},new{count=2,state="multiple",session=id},
            new{count=0,state="empty",session=id},new{count=0,state="empty",session=""},
            new{count=0,state="busy",session=""},new{count=0,state="service",session=""}];
        object[] invalid=[
            new{count=0,state="one",session=id},new{count=2,state="one",session=id},
            new{count=1,state="multiple",session=id},new{count=1,state="one",session=""},
            new{state="empty",session=""},new{count=0,state="service",session=id},
            new{count=-1,state="busy",session=""},new{count=0,state="other",session=""},
            new{count=1,state="one",session=id.ToUpperInvariant()},new{count=0,state="empty"}];
        int probes=invalid.Count(Accept<DeviceProbe>),ok=valid.Count(Accept<DeviceProbe>);
        object Reading(object observation)=>new{ready=true,observation};
        object[] unread=[
            new{token=id,matched=true,reason="version",details="SIM 1"},
            new{token=id,matched=false,reason="",details="SIM 1"},
            new{token=id,reason="identity",details="Нет данных"},
            new{token=id,matched=true,reason="",details=""},new{token=id[..24],matched=true,reason="",details="SIM 1"},
            new{token=id,matched=false,reason="unknown",details="SIM 1"}];
        int proofs=unread.Count(x=>Accept<CatalogData>(Reading(x)));
        Lab.Log($"USB boundary · valid {ok}, invalid probes {probes}, invalid observations {proofs}");
        Lab.Require(ok==valid.Length&&probes==0&&proofs==0&&
            Accept<CatalogData>(Reading(new{token=id,matched=true,reason="",details="SIM 1"}))&&
            Accept<CatalogData>(Reading(new{token=id,matched=false,reason="profile-unknown",details="SIM 1"}))&&
            !Accept<CatalogData>(Reading(new{token=id,matched=true,reason="profile-unknown",details="SIM 1"}))&&
            Accept<CatalogData>(Reading(new{token=id,matched=false,reason="companion-unknown",details="SIM 2"})),
            "consistent device counts, USB sessions and observations");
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
