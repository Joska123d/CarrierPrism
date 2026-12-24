#if QA
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// Synchronous work only. This measures the cost of the view model and
// JSON parsing separately, without mixing USB, repaint or the test clock.
internal sealed partial class ShellWindow
{
    static void CatalogCost(Demo fake,string folder)
    {
        var feed=fake.PhoneRead();
        var wire=JsonSerializer.SerializeToUtf8Bytes(feed,JsonFormat.Options);
        CatalogData Parse()=>JsonSerializer.Deserialize<CatalogData>(wire,JsonFormat.Options)!;
        var copy=Parse();
        var parsed=new List<object>();
        var main=new CatalogModel([],smart:true);
        main.Update(feed);
        var other=new CatalogModel([]);
        other.Update(feed);
        var slot=feed.Lines.First();
        var second=feed.Lines.Last();
        main.SetLine(slot.Key,slot.Value,null);
        var initial=main.Rows.ToArray();
        Lab.Require(main.Total>600&&copy.Lines.Count==2&&main.HasSameRows(copy),"full independent input with two lines");
        // Exercise both changes to the notes and switching without changing
        // the data. A displayed string without its prefix can be reused.
        var notes=feed.Rows[0] with{Notes=new(){[slot.Key]=" ★★  Для звонков ★ ",[second.Key]="  Только интернет"},
            Recommended=[slot.Key]};
        var probe=new ProfileRow(notes);
        probe.Rank(feed);
        probe.ForSlot(slot.Key,slot.Value,null,false);
        Lab.Require(probe.Explanation=="Для звонков ★ "&&probe.Recommended,"prefix only, trailing text unchanged");
        string first=probe.Explanation;
        int signals=0;
        probe.PropertyChanged+=(_,e)=>{if(e.PropertyName=="Explanation")signals++;};
        probe.ForSlot(slot.Key,slot.Value,null,false);
        Lab.Require(signals==0&&object.ReferenceEquals(first,probe.Explanation),"no repeated note change");
        probe.ForSlot(second.Key,second.Value,null,false);
        Lab.Require(!probe.Recommended&&probe.Explanation=="Только интернет"&&signals==1,"independent second line");
        probe.Replace(notes with{Notes=new(){[second.Key]="★ Обновлено"}});
        probe.ForSlot(second.Key,second.Value,null,false);
        Lab.Require(probe.Explanation=="Обновлено"&&signals==2,"repeated line, new note");
        probe.ForSlot(slot.Key,slot.Value,null,false);
        Lab.Require(probe.Explanation==""&&signals==3,"missing note cleared");
        probe.ForSlot(second.Key,second.Value,null,false);
        probe.ForSlot("",null,null,false);
        Lab.Require(probe.Explanation==""&&!probe.Recommended&&signals==5,"disconnected clear");
        int seed=0;
        void Bench(string name,Action action,int n=64)
        {
            for(int i=0;i<5;i++)action();
            var sample=new double[n];
            var bytes=new long[n];
            var pause=GC.GetTotalPauseDuration();
            for(int i=0;i<n;i++)
            {
                var before=GC.GetAllocatedBytesForCurrentThread();
                long at=Stopwatch.GetTimestamp();
                action();
                sample[i]=Stopwatch.GetElapsedTime(at).TotalMicroseconds;
                bytes[i]=GC.GetAllocatedBytesForCurrentThread()-before;
            }
            Array.Sort(sample);Array.Sort(bytes);
            parsed.Add(new{name,n,us=sample[n/2],tail=sample[(int)(.95*n)],bytes=bytes[n/2],
                gc=(GC.GetTotalPauseDuration()-pause).TotalMilliseconds});
        }
        Bench("json",()=>seed+=Parse().Rows.Length,18);
        Bench("cold",()=>{var m=new CatalogModel([],smart:true);m.Update(feed);seed+=m.View.Count;},18);
        Bench("compare",()=>seed+=main.HasSameRows(copy)?1:0);
        Bench("structure",()=>main.Validate(copy));
        Bench("rank",()=>{foreach(var r in initial)if(r.Rank(copy))seed++;});
        Bench("setline",()=>main.SetLine(slot.Key,slot.Value,null));
        Bench("switch",()=>{var next=seed++%2==0?second:slot;main.SetLine(next.Key,next.Value,null);});
        main.SetLine(slot.Key,slot.Value,null);
        Bench("reload",()=>main.Update(copy));
        Bench("replay",()=>{main.Validate(copy);main.Update(copy);main.SetLine(slot.Key,slot.Value,null);
            if(!other.HasSameRows(copy))throw new Exception("inconsistent read");});
        Bench("search",()=>main.Query(seed++%2==0?"Теле2":"мегафон",ProfileFilter.All));
        Lab.Require(main.Rows.SequenceEqual(initial)&&main.View.Count>0&&main.HasSameRows(copy),"identity and search after repeated read");
        main.Query("",ProfileFilter.All);
        Bench("counters",()=>seed+=main.Saved+main.Included+main.Cloud+main.Errors+main.Available);
        Bench("view",()=>main.View.Refresh());
        Lab.Require(main.Total==main.View.Count&&main.Total==main.Available+main.Cloud+main.Errors&&seed>0,"totals after stress");
        File.WriteAllText(Path.Combine(folder,"cost.json"),JsonSerializer.Serialize(new{size=wire.Length,rows=main.Total,parsed}));
    }
}
#endif
