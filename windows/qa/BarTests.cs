#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    void ProgressBurst()
    {
        var old=preferences.Animations;
        preferences.Animations=false;ApplyPalette();
        var panel=(Panel)strip.Children[1];
        var label=(TextBlock)panel.Children[1];
        var counter=(TextBlock)panel.Children[2];
        string Help(DependencyObject target)=>System.Windows.Automation.AutomationProperties.GetHelpText(target);
        var report=new Notification{Phase="catalog",Label="Получаем каталог",Bytes=4204,Done=1,Total=3};
        strip.Begin("Проверка",true);strip.Report(report);
        var first=label.ToolTip;
        long start=GC.GetAllocatedBytesForCurrentThread();
        var revision=strip.Revision;
        for(int i=0;i<1024;i++)strip.Report(report);
        long used=GC.GetAllocatedBytesForCurrentThread()-start;
        Lab.Require(strip.Revision==revision+1024&&Help(label)==report.Label&&Help(counter).Contains(SizeString(4204)),
            "repeated progress keeps notice ordering and accessible hints, bytes "+used);
        for(int i=1;i<=128;i++)
        {
            string text="Каталог "+i+"\nСверка";
            strip.Report(new(){Phase="catalog",Label=text,Done=2,Total=3,Bytes=6300+i});
            if(Help(label)!=text||strip.Message!="Каталог "+i||strip.FullMessage!=text)
                throw new Exception("caption or help lagged");
        }
        bool same=ReferenceEquals(first,label.ToolTip);
        strip.Report(new(){Phase="retry",Label=strip.FullMessage});
        Lab.Require(strip.Tone=="Warning","tone updated even when label stays identical");
        strip.Idle("Готово");strip.Begin("Снова",true);
        Lab.Require(!string.IsNullOrEmpty(counter.Text)&&string.IsNullOrEmpty(Help(counter)),"no stale count or hint");
        strip.ObserveRestart(new(){Phase="locked",Label="Разблокируйте устройство",Remaining=9});
        Lab.Require(counter.Text.Contains(Clock(TimeSpan.FromSeconds(9))),"remaining instead of elapsed");
        strip.Idle("Готово");preferences.Animations=old;ApplyPalette();
        Lab.Require(same&&used<131072,"reuse status balloon and unchanged counter "+same+" / "+used);
    }

    async Task RealRanges(string folder,Func<int,Task> wait,Func<string,double,Task> shot,
                          Action<string,bool,bool> theme,Action<double,double> resize)
    {
        const string operation="Сверяем оригинал с Apple";
        var sample=System.IO.Path.Combine(folder,"..","apple-progress.json");
        Notification[][] batches=System.IO.File.Exists(sample)
            ?System.Text.Json.JsonSerializer.Deserialize<Notification[][]>(System.IO.File.ReadAllBytes(sample))!
            :[[new(){Phase="catalog",Label=operation},
               new(){Phase="catalog",Label=operation+" · фрагмент 191 из 675 КБ",Bytes=4715449}]];
        var panel=(Panel)strip.Children[1];
        var status=(TextBlock)panel.Children[1];
        var count=(TextBlock)panel.Children[2];
        var stop=(ActionButton)panel.Children[3];
        string Hint()=>System.Windows.Automation.AutomationProperties.GetHelpText(count);
        int hidden=0,stale=0,credited=0,checkedRows=0;
        double shift=0;
        foreach(var (w,look) in new[]{(515,"dark"),(768,"light"),(1160,"dark")})
        {
            theme(look,false,false);resize(w,690);Navigate(Section.Downloads);
            await wait(185);
            foreach(var batch in batches)
            {
                strip.Begin(operation,true);
                await wait(30);
                double baseline=stop.TranslatePoint(new Point(),strip).X, h=strip.ActualHeight;
                foreach(var e in batch)
                {
                    strip.Report(e);UpdateLayout();
                    checkedRows++;
                    if(e.Bytes>0)
                    {
                        credited++;
                        if(!Hint().Contains(SizeString(e.Bytes))||!Hint().Contains("целиком"))hidden++;
                    }
                    else if(Hint().Contains("целиком"))stale++;
                    shift=Math.Max(shift,Math.Abs(stop.TranslatePoint(new Point(),strip).X-baseline));
                    if(stop.ActualWidth<32 || !stop.IsEnabled || strip.ActualHeight!=h ||
                       status.ActualWidth<85 || status.Text!=e.Label || !status.Text.StartsWith(operation))
                        throw new Exception("caption or action moved "+w+" "+status.Text);
                }
                if(batch==batches[^1])await shot("slow-"+w,1);
                strip.Waiting(7);
                if(!Hint().Contains("очереди")||!Hint().Contains(SizeString(batch[^1].Bytes)))hidden++;
                strip.StopRequested();
                strip.Report(batch[^1]);
                if(stop.IsEnabled||!strip.Message.Contains("Останавливаем"))throw new Exception("Stop revived");
                strip.Idle("Готово");
                if(!string.IsNullOrEmpty(Hint()))stale++;
            }
        }
        Lab.Log($"REAL rows={checkedRows} withBytes={credited} hidden={hidden} stale={stale} shift={shift}");
        Lab.Require(hidden==0&&stale==0&&shift<.51,"accurate partial transfer detail without stale hints");
    }

    // Observe actual visuals while the progress labels, phases and queue counter change.
    internal async Task ProgressChecks(Func<int,Task> wait)
    {
        preferences.Animations=true;
        ApplyPalette();
        Navigate(Section.Downloads);
        await wait(410);
        var stop=(ActionButton)((Panel)strip.Children[1]).Children[3];
        string Help()=>System.Windows.Automation.AutomationProperties.GetHelpText(stop);
        string Name()=>System.Windows.Automation.AutomationProperties.GetName(stop);
        strip.Begin("Проверяем кеш",true);
        strip.Report(new(){Phase="disk",Done=14,Total=679});
        Lab.Require(stop.IsEnabled&&Name()=="Отменить","ordinary disk check can be stopped");
        strip.Begin("Загрузка",true);
        strip.Report(new(){Phase="download",Done=0,Total=1});
        Lab.Require(stop.IsEnabled&&Name()=="Остановить"&&Help().Contains("может успеть"),"stop does not promise rollback");
        strip.Waiting(3);
        Lab.Require(Help().Contains("очередь")&&Help().Contains("останутся"),"queue scope and retention are explicit");
        strip.Report(new(){Phase="disk",Done=0,Total=1});
        Lab.Require(stop.IsEnabled,"skip pending items during final readback");
        strip.Waiting(0);
        Lab.Require(!stop.IsEnabled&&Help().Contains("сохранённых"),"finish verified readback of current item");
        strip.Idle("Готово");
        var catalog=downloads.Model;
        var samples=catalog.Rows.Where(r=>!r.Bundled).Take(2).ToArray();
        var original=samples.Select(x=>x.Data).ToArray();
        catalog.Apply([original[0] with{State="error"},original[1] with{State="cloud"}]);
        var old=(catalog.Saved,catalog.Cloud,catalog.Errors);
        transferring=catalog.Target;
        foreach(var row in samples)row.Busy=true;
        IndicateTransfer([new(samples[0].Key,"saved"),new(samples[0].Key,"saved"),new(samples[1].Key,"saved"),new("unknown","saved")]);
        Lab.Require(totals.Select(x=>x.Text).SequenceEqual(new[]{catalog.Rows.Count(r=>r.Data.Source=="apple"),old.Saved+2,catalog.Included,
            old.Cloud-1,old.Errors-1}.Select(i=>i.ToString()))&&samples.All(x=>!x.Available),
            "cloud and repair counted once without offering unverified rows");
        foreach(var row in samples){row.ReadBack=false;row.Busy=false;}
        reported.Clear();transferring=null;DisplayTotals();
        Lab.Require(totals[4].Text==old.Errors.ToString(),"failed final check restores original totals");
        catalog.Apply(original);DisplayTotals();
        await wait(110);
        var viewer=downloads.Viewport!;
        viewer.ScrollToVerticalOffset(8703);
        await wait(155);
        var thumb=Descendant<Track>(Descendant<ScrollBar>(viewer)!)!.Thumb;
        double offset=viewer.VerticalOffset, top=thumb.TranslatePoint(new Point(),stage).Y;
        double height=thumb.ActualHeight;
        Lab.Require(offset>8600&&top>70&&height>=25,"test track visible");
        var rail=(Border)strip.Children[0];
        var bar=(Border)rail.Child;
        var scale=(ScaleTransform)((TransformGroup)bar.RenderTransform).Children[0];
        foreach(bool animate in new[]{true,false})
        {
            preferences.Animations=animate;ApplyPalette();
            await wait(150);
            Lab.Require(Palette.Animate==animate,"motion setting "+animate);
            strip.Begin("Проверяем сборку iOS",true);
            await wait(87);
            strip.Report(new(){Phase="download",Label="По одному",Done=1,Total=679});
            var values=new List<double>();
            double excursion=0;
            void Observe(object? sender,EventArgs args)
            {
                values.Add(scale.ScaleX);
                excursion=Math.Max(excursion,Math.Abs(offset-viewer.VerticalOffset));
                excursion=Math.Max(excursion,Math.Abs(top-thumb.TranslatePoint(new Point(),stage).Y));
                excursion=Math.Max(excursion,Math.Abs(height-thumb.ActualHeight));
            }
            CompositionTarget.Rendering+=Observe;
            try
            {
                for(int i=1;i<=679;i++)
                {
                    strip.Report(new(){Phase="download",Done=i,Total=679,Bytes=i*85013L,Label=i%2==0?"t2":"Пример профиля оператора с длинным именем, разными языками и несколькими версиями"});
                    if(i%113==0)strip.Waiting(i/113);
                    if(i%121==0)strip.Report(new(){Phase="retry",Done=i-1,Total=679,Bytes=1,Label="Повтор"});
                    if(i%9==0)await Task.Delay(13);
                }
                strip.Waiting(0);
                strip.Report(new(){Phase="disk",Done=0,Total=679});
                for(int i=1;i<=679;i++)
                {
                    strip.Report(new(){Phase="disk",Done=i,Total=679});
                    if(i%23==0)await Task.Delay(10);
                }
                await wait(310);
            }
            finally{CompositionTarget.Rendering-=Observe;}
            int backwards=values.Zip(values.Skip(1)).Count(v=>v.Second+1e-8<v.First);
            Lab.Log($"TRACK motion={animate} samples={values.Count} reverse={backwards} start={values.Min():F3} end={values.Last():F3} distinct={values.Distinct().Count()} excursion={excursion:F3}");
            Lab.Require(values.Count>35&&values.Distinct().Count()>14&&backwards==0&&values.Last()>.99999,"progress monotonic "+animate);
            Lab.Require(excursion<.501,"thumb and viewport held during updates "+animate);
            strip.Idle("Готово");
        }
    }
}
#endif
