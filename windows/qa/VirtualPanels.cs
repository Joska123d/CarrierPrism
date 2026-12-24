#if QA
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task VirtualPanels(string folder,Func<int,Task> wait,Action<double,double> resize,Action<string,bool,bool> theme)
    {
        Navigate(Section.Downloads);
        var list=downloads.List;
        var model=downloads.Model;
        var order=new List<object>();
        var label=Environment.GetEnvironmentVariable("VP_ORDER");
        var lengths=label switch{"reverse"=>new[]{.0,.25,1.0}, "cycle"=>new[]{.25,1.0,.0},_=>new[]{1.0,.0,.25}};
        bool items=Environment.GetEnvironmentVariable("VP_ITEMS")=="1";
        var unit=items?VirtualizationCacheLengthUnit.Item:VirtualizationCacheLengthUnit.Page;
        if(items)lengths=lengths.Select(v=>v==.25?2.0:v).ToArray();
        var original=VirtualizingPanel.GetCacheLength(list);
        Lab.Log($"Initial cache {original.CacheBeforeViewport}/{original.CacheAfterViewport} unit {VirtualizingPanel.GetCacheLengthUnit(list)}");
        Lab.Require(VirtualizingPanel.GetIsVirtualizing(list)&&VirtualizingPanel.GetVirtualizationMode(list)==VirtualizationMode.Recycling,"realized on demand");
        foreach(var (w,h,dense) in new[]{(1390,870,false),(508,640,true),(1480,1000,true)})
        {
            resize(w,h);theme(dense?"dark":"light",false,dense);
            downloads.Reset();await wait(250);
            var view=downloads.Viewport!;
            var panel=BookVisual<VirtualizingStackPanel>(list).First();
            foreach(double length in lengths)
            {
                view.ScrollToTop();
                VirtualizingPanel.SetCacheLengthUnit(list,unit);
                VirtualizingPanel.SetCacheLength(list,new(length));
                await wait(230);
                var times=new List<double>(60);var allocations=new List<long>(60);
                var cells=new HashSet<ListBoxItem>();
                int peak=0;double worst=0,height=view.ViewportHeight;
                var path=Enumerable.Range(1,28).Select(n=>n*91.3)
                    .Concat(Enumerable.Range(1,12).Select(n=>(28-n)*91.3))
                    .Concat(new[]{.5,.9,.42,1.0,.0}.Select(t=>view.ScrollableHeight*t));
                foreach(var offset in path)
                {
                    long before=GC.GetAllocatedBytesForCurrentThread();
                    long start=Stopwatch.GetTimestamp();
                    view.ScrollToVerticalOffset(offset);list.UpdateLayout();
                    await wait(18);
                    times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    allocations.Add(GC.GetAllocatedBytesForCurrentThread()-before);
                    var sample=panel.Children.OfType<ListBoxItem>().ToArray();
                    peak=Math.Max(peak,sample.Length);
                    cells.UnionWith(sample);
                    double top=double.MaxValue,bottom=double.MinValue;
                    foreach(var item in sample)
                    {
                        if(item.DataContext is not ProfileRow row||model.Row(row.Key)!=row||!item.IsVisible)continue;
                        double y=item.TranslatePoint(new Point(),view).Y;
                        top=Math.Min(top,y);bottom=Math.Max(bottom,y+item.ActualHeight);
                    }
                    worst=Math.Max(worst,Math.Max(top,view.ViewportHeight-bottom));
                }
                await wait(170);
                Lab.Log($"VIEW {w} {length} max {peak} pool {cells.Count} blank {worst:F1}");
                order.Add(new{w,h,dense,unit=unit.ToString(),length,times,allocations,peak,unique=cells.Count,height,worst,
                    at=view.VerticalOffset,items=model.View.Count,extent=view.ExtentHeight});
                Lab.Require(peak>0&&peak<model.View.Count/4&&model.View.Count==681,"bounded realized children");
                Lab.Require(view.VerticalOffset<1,"returned to first row");
            }
        }
        File.WriteAllText(Path.Combine(folder,"panels.json"),JsonSerializer.Serialize(order));
    }
}
#endif
