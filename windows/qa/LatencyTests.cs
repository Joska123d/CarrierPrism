#if QA
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// Synchronous work only. This measures the cost of the view model and
// JSON parsing separately, without mixing USB, repaint or the test clock.
internal sealed partial class ShellWindow
{
    static void CatalogOrderReplay(Demo fake)
    {
        var feed=fake.PhoneRead();
        var m=new CatalogModel([]);
        m.Update(feed);
        var selected=m.Rows.First(r=>r.CanMark);
        selected.Marked=true;
        m.Query(selected.Name,ProfileFilter.Pending);
        var view=m.View.Cast<ProfileRow>().ToArray();
        var before=m.Rows.ToDictionary(r=>r.Key);
        int resets=0;
        ((System.Collections.Specialized.INotifyCollectionChanged)m.View).CollectionChanged+=(_,_)=>resets++;
        foreach(int n in new[]{1,681/2,17,0})
        {
            var next=feed with{Rows=[..feed.Rows.Skip(n),..feed.Rows.Take(n)]};
            Lab.Require(!m.HasSameRows(next),"detect changed wire order "+n);
            int old=resets;
            m.Update(next);
            Lab.Require(m.HasSameRows(next)&&resets>old&&m.Rows.All(r=>ReferenceEquals(before[r.Key],r))&&
                m.View.Cast<ProfileRow>().SequenceEqual(view)&&selected.Marked,"accept order, preserve selection and sort "+n);
            old=resets;
            for(int i=0;i<30;i++)m.Update(next);
            Lab.Require(resets==old&&m.HasSameRows(next)&&m.Row(selected.Key)==selected,
                "stable next 30 identical reads "+n);
        }
        try{m.Update(feed with{Rows=[..feed.Rows.Skip(1),feed.Rows[1]]});throw new Exception("accepted reordered duplicate");}
        catch(InvalidDataException){}
        Lab.Require(m.HasSameRows(feed)&&selected.Marked,"invalid reorder leaves state alone");
    }

    static void CatalogNormalization(Demo fake)
    {
        static string Original(string value)
        {
            var builder=new System.Text.StringBuilder(value.Length);
            foreach(var ch in value.ToLowerInvariant())
                if(char.IsLetterOrDigit(ch))builder.Append(ch=='ё'?'е':ch);
            return builder.ToString();
        }
        int checks=0;
        void Check(string input)
        {
            if(Original(input)!=ProfileRow.Normalize(input))throw new Exception("inconsistent key "+checks);
            checks++;
        }
        foreach(var value in new[]{"","Ёж. Т2! 73_0","E\u0301 é Ё ё Й","K İ Σ Π Ω ß ẞ 𐐀 \ud800",
            "🇷🇺 Wi-Fi 💬 → 5G"," Vodafone_hu","المحمول ١٢٣ 中國移动",new string('Й',65537)})Check(value);
        for(int i=0;i<65536;i+=128)Check(new string(Enumerable.Range(i,128).Select(x=>(char)x).ToArray()));
        for(int i=254;i<=258;i++)Check(new string('Ё',i));
        var probes=fake.PhoneRead().Rows.Select(r=>r.Name+" • "+r.Version+" "+Location.Lookup(r).Name).ToArray();
        foreach(var value in probes)Check(value);
        int sum=0;
        long start=GC.GetAllocatedBytesForCurrentThread();
        foreach(var value in probes)sum+=ProfileRow.Normalize(value).Length;
        long cost=GC.GetAllocatedBytesForCurrentThread()-start;
        Lab.Require(sum>0&&checks>1100,"normalized search parity "+checks);
        Lab.Require(cost<=sum*2L+probes.Length*40L,"no extra strings in typical search "+cost);
    }

    static void CatalogProjection(Demo fake)
    {
        var sample=fake.PhoneRead().Rows.First(x=>x.State=="cloud") with{
            PreviewFacts=false,GlobalFlag=false,Features=[]};
        var file=sample with{State="saved",Original=true};
        var row=new ProfileRow(sample);
        var index=row.Index;
        var place=row.Region;
        row.Replace(file);
        row.Replace(sample);
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<512;i++){row.Replace(file);row.Replace(sample);}
        long cost=GC.GetAllocatedBytesForCurrentThread()-start;
        Lab.Require(cost>=0,"state-only projection bytes "+cost);
        var preview=sample with{PreviewFacts=true,Features=new(){["VoLTE"]="Да"}};
        row.Replace(preview);
        int changes=0;
        row.PropertyChanged+=(_,eventData)=>{if(string.IsNullOrEmpty(eventData.PropertyName))changes++;};
        bool different=row.Replace(preview with{Features=[]});
        Lab.Require(different&&changes==1&&!row.CanCompare,"losing the final preview detail refreshes the comparison action");
        row.Replace(preview);
        row.Replace(preview with{Features=new(){["VoLTE"]="Нет"}});
        Lab.Require(changes==3&&row.CanCompare,"changed file values notify the selected row");
        Lab.Require(!row.Replace(row.Data with{Features=new(row.Data.Features)})&&changes==3,"equivalent detail map is silent");
        Lab.Require(ReferenceEquals(row.Index,index)&&ReferenceEquals(row.Region,place)&&cost<=4096,
            "status and ordinary feature changes reuse geographic and search data");
        row.Replace(preview with{Features=new(){[Handbook.Server]="checks.invalid"}});
        Lab.Require(row.Index.Contains("checksinvalid")&&row.Region==place,"search follows server change");
        row.Replace(sample with{GlobalFlag=true});
        Lab.Require(row.Region.International&&row.Index.Contains("международный")&&
            !row.Index.Contains("checksinvalid"),"international and cleared server updated together");
    }

    static void CatalogVersionSharing(Demo fake)
    {
        var feed=fake.PhoneRead();
        var model=new CatalogModel([]);
        model.Update(feed);
        var original=model.Rows.ToArray();
        var groups=original.GroupBy(r=>r.Version,StringComparer.Ordinal).ToList();
        Lab.Require(groups.Count>1&&groups.Max(r=>r.Count())>500,"realistic common version");
        string[] labels=["0","3.4","3.04","3.12","3.12.0","20.0","020.0","21.0","70.1.0","70.1.1","71.2","71.12","100.0"];
        var reference=original.First(r=>r.CanFetch).Data;
        var variants=labels.Select((v,i)=>reference with{Version=v,Key="probe"+i}).ToArray();
        var extra=feed with{Rows=[..feed.Rows,..variants]};
        model.Update(extra);
        Lab.Require(original.SequenceEqual(model.Rows.Take(original.Length)),"keep existing identities on extension");
        var keys=variants.Select(r=>model.Row(r.Key)!.Sortable).ToArray();
        Lab.Require(keys.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(keys)&&keys[1]==keys[2]&&keys[5]==keys[6],
            "numeric order, patch levels and equivalent versions");
        model.Order(OrderByProfile.Version);
        Lab.Require(model.View.Cast<ProfileRow>().Select(r=>r.Sortable)
            .SequenceEqual(model.Rows.Where(r=>r.Data.Source=="apple").Select(r=>r.Sortable).OrderByDescending(x=>x,StringComparer.Ordinal)),"descending version table");
        model.Order(OrderByProfile.Version);
        Lab.Require(model.View.Cast<ProfileRow>().Select(r=>r.Sortable)
            .SequenceEqual(model.Rows.Where(r=>r.Data.Source=="apple").Select(r=>r.Sortable).OrderBy(x=>x,StringComparer.Ordinal)),"ascending version table");
        int objects=original.Select(r=>r.Sortable).Distinct(ReferenceEqualityComparer.Instance).Count();
        Lab.Require(objects==groups.Count,"one order key per distinct version at cold start "+objects+" / "+groups.Count);
    }

    static void CatalogTotals(Demo fake)
    {
        var feed=fake.PhoneRead();
        var model=new CatalogModel([]);
        model.Update(feed);
        var targets=model.Rows.Where(r=>r.Missing).ToArray();
        int checks=0;
        void Check()
        {
            var all=model.Rows;
            if(model.Cloud!=all.Count(r=>r.State=="cloud")||model.Saved!=all.Count(r=>r.State=="saved")||
                model.Included!=all.Count(r=>r.Bundled)||model.Errors!=all.Count(r=>r.State=="error")||
                model.Available!=all.Count(r=>r.Available)||model.Dynamic!=all.Count(r=>!r.Bundled))
                throw new Exception("inconsistent table counts at "+checks);
            checks++;
        }
        Check();
        foreach(var row in targets.Take(9))row.PropertyChanged+=(_,_)=>Check();
        var rng=new Random(31);
        string[] kinds=["cloud","saved","checking","error"];
        for(int i=0;i<288;i++)
        {
            var row=targets[rng.Next(24)];
            var data=row.Data with{State=kinds[rng.Next(4)],PreviewFacts=false,Original=false};
            if(i%4==0)row.Replace(data);else model.Apply([data]);
            Check();
        }
        model.Update(feed);
        Check();
        var replacement=feed with{Rows=[..feed.Rows.Select(r=>r with{Key="V"+r.Key,
            State=r.Source=="app"?"included":"error",Original=false,PreviewFacts=false})]};
        model.Update(replacement);
        Check();
        targets[0].Replace(targets[0].Data with{State="error",PreviewFacts=false});
        Check();
        model.Clear();
        Check();
        model.Update(feed);
        model.Query("Мегафон",ProfileFilter.Starred);
        Check();
        Lab.Require(checks>295,"live, detached and event-time counts "+checks);
        int sink=0;
        void Read(){sink+=model.Included+model.Saved+model.Cloud+model.Errors+model.Available;}
        for(int i=0;i<40;i++)Read();
        int before=model.TotalScans;
        long start=Stopwatch.GetTimestamp();
        for(int i=0;i<1024;i++)Read();
        var reads=Stopwatch.GetElapsedTime(start);
        start=Stopwatch.GetTimestamp();
        for(int i=0;i<1024;i++)sink+=model.Rows.Count(r=>r.State=="error");
        var scan=Stopwatch.GetElapsedTime(start);
        Lab.Require(sink>0&&model.TotalScans==before,
            "repeated totals without rescanning, times vs full scan "+reads.TotalMicroseconds+" / "+scan.TotalMicroseconds);
    }

    static void CatalogValidationCost(Demo fake)
    {
        var feed=fake.PhoneRead();
        var model=new CatalogModel([]);
        model.Update(feed);
        var start=feed.Rows;
        var copy=feed with{Rows=[..start.Select(r=>r with{Key=new string(r.Key.AsSpan())})]};
        var probe=model.Rows.ToArray();
        int rejected=0;
        void MustReject(PackageData[] batch,bool patch)
        {
            try
            {
                if(patch)model.Apply(batch);else model.Update(feed with{Rows=batch});
                throw new Exception("accepted invalid inventory");
            }
            catch(InvalidDataException){rejected++;}
            if(!model.HasSameRows(feed)||!probe.SequenceEqual(model.Rows))throw new Exception("partial replacement");
        }
        foreach(bool patch in new[]{true,false})
        {
            foreach(int at in new[]{1,17,start.Length/2,start.Length-1,start.Length})
            {
                var part=start.Take(at).ToArray();
                MustReject([..part,part[0]],patch);
                MustReject([..part,part[^1]],patch);
                MustReject([..part,part[^1] with{Key="absent"},part[0]],patch);
            }
            MustReject([..start[..^1],start[^1] with{Name="Changed"}],patch);
            MustReject([..start[..^1],start[^1] with{Features=null!}],patch);
        }
        model.Validate(feed with{Rows=[..start.Reverse()]});
        model.ValidatePatch([..start.Skip(7).Take(12)]);
        model.ValidatePatch([start[^1]]);
        Lab.Require(rejected==34&&model.HasSameRows(feed),"full/partial, duplicate after prefix and identity mismatch");
        var single=new[]{start[^1]};
        for(int i=0;i<8;i++){model.Validate(copy);model.ValidatePatch(single);}
        long mark=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<128;i++){model.Validate(copy);model.ValidatePatch(single);}
        long used=GC.GetAllocatedBytesForCurrentThread()-mark;
        Lab.Require(used<=1024,"128 matching inventories and single replacements avoid extra indexes, bytes "+used);
    }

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
        Lab.Require(main.Rows.Count(r=>r.Data.Source=="apple")==main.View.Count&&main.Total==main.Available+main.Cloud+main.Errors&&seed>0,"totals after stress");
        File.WriteAllText(Path.Combine(folder,"cost.json"),JsonSerializer.Serialize(new{size=wire.Length,rows=main.Total,parsed}));
    }
}
#endif
