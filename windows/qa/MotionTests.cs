#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Diagnostics;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    static double Percentile(List<double> values,double p)=>values.Order().ElementAt((int)((values.Count-1)*p));
    async Task CheckPacingDuringDisk(Func<int,Task> wait)
    {
        var list=downloads.Viewport!;
        var gaps=new List<double>();var offsets=new List<double>();
        var sw=Stopwatch.StartNew();
        TimeSpan stamp=TimeSpan.MinValue;
        double previous=0;
        EventHandler check=(_,e)=>{
            if(e is RenderingEventArgs f){if(f.RenderingTime==stamp)return;stamp=f.RenderingTime;}
            double t=sw.Elapsed.TotalMilliseconds;
            if(previous!=0)gaps.Add(t-previous);
            previous=t;
            offsets.Add(list.VerticalOffset);
        };
        var job=OpenCatalog(true);
        Lab.Require(busy,"reading local files during scroll");
        CompositionTarget.Rendering+=check;
        int n=0;
        try
        {
            while(!job.IsCompleted&&n<320)
            {
                var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=list};
                list.RaiseEvent(e);n++;
                await Task.Delay(60);
            }
            await job;
            await wait(300);
        }
        finally{CompositionTarget.Rendering-=check;}
        int reversals=offsets.Zip(offsets.Skip(1)).Count(pair=>pair.Second+.1<pair.First);
        Lab.Require(downloads.Model.Saved==679&&downloads.Model.Errors==0&&!busy,"verified all on disk");
        Lab.Require(n>=4&&gaps.Count>10&&list.VerticalOffset>100&&reversals==0&&!SmoothScroll.Running(list),"scrolling remained monotonic and stopped");
        Lab.Log($"DISK {gaps.Count} frames gestures={n} t={sw.ElapsedMilliseconds}ms median={Percentile(gaps,.5):F2}ms p95={Percentile(gaps,.95):F2}ms max={gaps.Max():F1}ms travelled={list.VerticalOffset:F1} reverse={reversals}");
    }

    async Task MeasureFramePacing(Func<int,Task> wait,string part="all")
    {
        var list=downloads.Viewport!;
        var thumb=Descendant<ScrollBar>(list);
        var track=thumb==null?null:Descendant<Track>(thumb);
        Lab.Log("Thumb height "+track?.Thumb?.ActualHeight+" scrolling range "+list.ScrollableHeight);
        var measurements=new List<double>();var offsets=new List<double>();var latency=new List<double>();
        var sw=Stopwatch.StartNew();
        var cpu=Process.GetCurrentProcess().TotalProcessorTime;
        double previous=0;
        int callbacks=0;TimeSpan stamp=TimeSpan.MinValue;
        EventHandler check=(_,e)=>{
            callbacks++;
            if(e is RenderingEventArgs frame){if(frame.RenderingTime==stamp)return;stamp=frame.RenderingTime;}
            double now=sw.Elapsed.TotalMilliseconds;
            if(previous!=0)measurements.Add(now-previous);
            previous=now;
            offsets.Add(list.VerticalOffset);
        };
        CompositionTarget.Rendering+=check;
        for(int i=0;i<34;i++)
        {
            var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=list};
            list.RaiseEvent(e);
            if(i==0)Lab.Log($"WHEEL handled {e.Handled} started {SmoothScroll.Running(list)} step {SystemParameters.WheelScrollLines} original {e.OriginalSource?.GetType().Name} animate {Palette.Animate}");
            if(i%4==2&&Environment.GetEnvironmentVariable("TEST_MODE")!="perfsolo")
            {
                var before=sw.Elapsed.TotalMilliseconds;
                if(part=="all")await RefreshExplicit();
                else if(part=="read")_ = await bridge.Call<CatalogData>("read");
                else
                {
                    void Update(bool state)
                    {
                        if(part=="access")UpdateAccess();
                        if(part=="download")SetDownloadAccess();
                        if(part=="phone")SetProfileAccess();
                        if(part=="flash")downloads.CloudAvailable=!state;
                        if(part=="refresh"&&refresh.Content is Vector icon)Motion.Spin(icon,state);
                        if(part=="strip")
                        {
                            if(state)strip.Begin("Проверяем",true);
                            else strip.Idle("Готово");
                        }
                    }
                    busy=true;operation="read";Update(true);
                    await Task.Delay(14);
                    busy=false;operation="";Update(false);
                }
                latency.Add(sw.Elapsed.TotalMilliseconds-before);
            }
            await Task.Delay(60);
        }
        await wait(300);CompositionTarget.Rendering-=check;
        var used=Process.GetCurrentProcess().TotalProcessorTime-cpu;
        int reversals=offsets.Zip(offsets.Skip(1)).Count(pair=>pair.Second+.1<pair.First);
        Lab.Log($"FRAMES {measurements.Count} calls={callbacks} positions={offsets.Distinct().Count()} t={sw.ElapsedMilliseconds}ms median={Percentile(measurements,.5):F2}ms p95={Percentile(measurements,.95):F2}ms max={measurements.Max():F1}ms cpu={used.TotalMilliseconds:F1}ms travelled={list.VerticalOffset:F1} reverse={reversals}");
        Lab.Log("Read ms "+string.Join(" / ",latency.Select(x=>x.ToString("F1"))));
        Lab.Require(list.VerticalOffset>100&&reversals==0,"continuous wheel + refresh monotonic");
        Lab.Require(track!=null&&track.Thumb.ActualHeight>=25,"usable thumb");
    }
}
#endif
