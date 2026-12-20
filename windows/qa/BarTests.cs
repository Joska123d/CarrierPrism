#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    // Observe actual visuals while the progress labels, phases and queue counter change.
    internal async Task ProgressChecks(Func<int,Task> wait)
    {
        preferences.Animations=true;
        ApplyPalette();
        Navigate(Section.Downloads);
        await wait(410);
        var catalog=downloads.Model;
        var samples=catalog.Rows.Where(r=>!r.Bundled).Take(2).ToArray();
        var original=samples.Select(x=>x.Data).ToArray();
        catalog.Apply([original[0] with{State="error"},original[1] with{State="cloud"}]);
        var old=(catalog.Saved,catalog.Cloud,catalog.Errors);
        transferring=catalog.Target;
        foreach(var row in samples)row.Busy=true;
        IndicateTransfer([new(samples[0].Key,"saved"),new(samples[0].Key,"saved"),new(samples[1].Key,"saved"),new("unknown","saved")]);
        Lab.Require(totals.Select(x=>x.Text).SequenceEqual(new[]{catalog.Total,old.Saved+2,catalog.Included,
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
