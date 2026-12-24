#if QA
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void BulkPicks(Demo demo,string folder)
    {
        var feed=demo.PhoneRead();
        var model=new CatalogModel([]);
        model.Update(feed);
        var all=model.Rows.Where(x=>x.CanFetch).ToList();
        var trials=new List<object>();
        var random=new Random(21591);
        foreach(string variant in new[]{"first","last","shuffle"})
        foreach(int count in new[]{1,8,32,33,65,338,all.Count})
        {
            model.UnmarkAll();
            IEnumerable<ProfileRow> order=variant switch{
                "last"=>all.AsEnumerable().Reverse(),"shuffle"=>all.OrderBy(_=>random.Next()),_=>all
            };
            foreach(var r in order.Take(count))r.Marked=true;
            foreach(var (filter,token) in new[]{(ProfileFilter.All,""),(ProfileFilter.Pending,""),
                (ProfileFilter.All,"ru"),(ProfileFilter.Cached,""),(ProfileFilter.Marked,""),
                (ProfileFilter.All,"мегафон"),(ProfileFilter.All,"zzz99ab")})
            {
                model.Query(token,filter);model.View.Refresh();
                var marked=model.Marked;
                int Old()=>marked.Count(r=>!model.View.Contains(r));
                int New()=>model.HiddenMarks(marked);
                var other=all.OrderBy(_=>random.Next()).Take(count).ToList();
                other.Add(new ProfileRow(all[0].Data));
                int expected=Old();
                if(New()!=expected||model.OutsideView(marked)!=expected||
                   model.OutsideView(other)!=other.Count(r=>!model.View.Contains(r)))throw new InvalidDataException();
                var first=new double[30];var last=new double[first.Length];
                void Sample(Func<int> action,double[] samples,int i)
                {
                    long start=Stopwatch.GetTimestamp();
                    int result=action();
                    samples[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                    if(result!=expected)throw new InvalidDataException();
                }
                for(int i=0;i<first.Length;i++)
                {
                    if(i%2==0){Sample(Old,first,i);Sample(New,last,i);}
                    else{Sample(New,last,i);Sample(Old,first,i);}
                }
                Array.Sort(first);Array.Sort(last);
                trials.Add(new{variant,count,filter=filter.ToString(),token,expected,visible=model.View.Count,old=first[15],current=last[15]});
            }
        }
        model.Query("",ProfileFilter.All);
        model.MarkAll(true);
        var busy=all[0];busy.Busy=true;
        var queued=all[^1];queued.Queued=true;
        model.Query("",ProfileFilter.Marked);
        Lab.Require(model.HiddenMarks(model.Marked)==0&&model.Marked.Count==all.Count-2,
            "busy and queued marks excluded");
        busy.Busy=false;queued.Queued=false;
        Lab.Require(model.HiddenMarks(model.Marked)==0&&model.View.Contains(queued)&&model.View.Contains(busy),
            "busy items remain visible while their marks are suspended");
        busy.Marked=false;queued.Marked=false;model.View.Refresh();
        busy.Marked=true;queued.Marked=true;
        Lab.Require(model.HiddenMarks(model.Marked)==2&&model.Marked.Count(r=>!model.View.Contains(r))==2,
            "respect actual view until refresh");
        model.View.Refresh();
        Lab.Require(model.HiddenMarks(model.Marked)==0,"all visible after refresh");
        File.WriteAllText(Path.Combine(folder,"bulk.json"),JsonSerializer.Serialize(trials));
    }
}
#endif
