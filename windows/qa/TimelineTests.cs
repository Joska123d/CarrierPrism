#if QA
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CarrierSelector;

// Renderer ticks and dispatcher response are different measurements. This
// is an isolated QA probe. It does not ship or use global input hooks.
internal sealed partial class ShellWindow
{
    // Measure the time spent in the dispatcher's priority queues separately
    // from service latency. The probe records no paths, payloads or identities.
    sealed class QueueProbe
    {
        readonly Stopwatch time=Stopwatch.StartNew();
        readonly Dictionary<DispatcherOperation,(double Start,long Bytes)> pending=new();
        readonly List<object> slow=[];
        readonly DispatcherHooks hooks=Dispatcher.CurrentDispatcher.Hooks;
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern int GetCurrentThreadId();
        readonly System.Threading.Timer sampler;
        readonly List<(double At,double Cpu)> readings=[];
        readonly ProcessThread thread;
        public QueueProbe()
        {
            using var self=Process.GetCurrentProcess();
            int current=GetCurrentThreadId();
            thread=self.Threads.Cast<ProcessThread>().Single(x=>x.Id==current);
            sampler=new System.Threading.Timer(_=>{
                try{lock(readings)readings.Add((time.Elapsed.TotalMilliseconds,thread.TotalProcessorTime.TotalMilliseconds));}
                catch(System.ComponentModel.Win32Exception){ /* timing optional on restricted QA desktops */ }
                catch(InvalidOperationException){ /* thread shutting down */ }
            },null,0,12);
            hooks.OperationStarted+=Start;
            hooks.OperationCompleted+=End;
        }
        void Start(object? sender,DispatcherHookEventArgs e)
        {
            pending[e.Operation]=(time.Elapsed.TotalMilliseconds,GC.GetAllocatedBytesForCurrentThread());
        }
        void End(object? sender,DispatcherHookEventArgs e)
        {
            if(!pending.Remove(e.Operation,out var mark))return;
            double elapsed=time.Elapsed.TotalMilliseconds-mark.Start;
            if(elapsed>4)slow.Add(new{kind=e.Operation.Priority.ToString(),start=mark.Start,
                elapsed,allocated=GC.GetAllocatedBytesForCurrentThread()-mark.Bytes});
        }
        public async Task Finish(string folder)
        {
            hooks.OperationStarted-=Start;
            hooks.OperationCompleted-=End;
            try{await sampler.DisposeAsync();}
            finally{thread.Dispose();}
            File.WriteAllText(Path.Combine(folder,"queues.json"),JsonSerializer.Serialize(new{slow,
                samples=readings.Select(s=>new{t=s.At,cpu=s.Cpu})}));
        }
    }

    readonly record struct TickSample(double T,double Offset,double Pause,long Bytes,int Reload);
    readonly record struct WorkSample(string Kind,double At,double Elapsed);
    async Task InputTimeline(string folder,string mode,Func<int,Task> wait)
    {
        var list=downloads.Viewport!;
        var frames=new List<TickSample>(1800);
        var tasks=new List<WorkSample>(900);
        var pause=GC.GetTotalPauseDuration();
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        var extra=Environment.GetEnvironmentVariable("CS_QA_TRACE_UI")=="1"?new QueueProbe():null;
        var sw=Stopwatch.StartNew();
        var stamp=TimeSpan.MinValue;
        int operation=-1,queued=0;
        bool active=true;
        double Now()=>sw.Elapsed.TotalMilliseconds;
        void Record(object? _,EventArgs args)
        {
            if(args is RenderingEventArgs frame)
            {
                if(stamp==frame.RenderingTime)return;
                stamp=frame.RenderingTime;
            }
            frames.Add(new(Now(),list.VerticalOffset,(GC.GetTotalPauseDuration()-pause).TotalMilliseconds,
                             GC.GetAllocatedBytesForCurrentThread()-allocated,operation));
        }
        // A single outstanding ping cannot flood the dispatcher during a stall.
        using var probe=new System.Threading.Timer(_=>{
            if(Interlocked.Exchange(ref queued,1)!=0)return;
            double at=Now();
            Dispatcher.InvokeAsync(()=>{
                if(active)tasks.Add(new("input",at,Now()-at));
                Volatile.Write(ref queued,0);
            },DispatcherPriority.Input);
        },null,10,12);
        CompositionTarget.Rendering+=Record;
        try
        {
            for(int i=0;i<78;i++)
            {
                var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120)
                    {RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=list};
                var at=Now();
                list.RaiseEvent(wheel);
                tasks.Add(new("wheel",at,Now()-at));
                if(i%4==2&&!mode.Contains("solo",StringComparison.Ordinal))
                {
                    at=Now();
                    operation=i;
                    await RefreshExplicit();
                    operation=-1;
                    tasks.Add(new("refresh",at,Now()-at));
                }
                await Task.Delay(60);
            }
            await wait(340);
        }
        finally
        {
            active=false;
            CompositionTarget.Rendering-=Record;
            await probe.DisposeAsync();
            if(extra!=null)await extra.Finish(folder);
        }
        var latencies=tasks.Where(x=>x.Kind=="input").Select(x=>x.Elapsed).ToList();
        var intervals=frames.Zip(frames.Skip(1),(a,b)=>b.T-a.T).ToList();
        int reversed=frames.Zip(frames.Skip(1)).Count(pair=>pair.First.Offset>pair.Second.Offset+.1);
        File.WriteAllText(Path.Combine(folder,"timeline.json"),JsonSerializer.Serialize(new{mode,frames,tasks}));
        Lab.Require(reversed==0&&!SmoothScroll.Running(list)&&list.VerticalOffset>200&&!busy,"monotonic scroll settled");
        Lab.Require(latencies.Count>=24&&intervals.Count>=24,"dispatcher and renderer samples");
        Lab.Log($"PACING p95 {Percentile(intervals,.95):F2} max {intervals.Max():F2} input p95 {Percentile(latencies,.95):F2} max {latencies.Max():F2} gc {frames.Last().Pause:F2}ms");
    }
}
#endif
