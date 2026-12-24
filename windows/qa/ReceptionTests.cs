#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task ReceptionTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int initial=demo.reads,updates=demo.newsCalls;var old=plan.ToArray();
        int copies=0,reports=0,total=0;
        var sent=new List<string>();publishToClipboard=sent.Add;
        Lab.Require(Enum.GetValues<ReceptionMark>().Length==Reception.Labels.Length,"all options have labels");
        for(int a=-1;a<=5;a++)for(int b=-1;b<=5;b++)foreach(bool valid in new[]{true,false})
        {
            var s=new Reception().Confirm(valid).Mark(true,a).Mark(false,b);
            bool ready=valid&&a>0&&a<5&&b>0&&b<5;
            Lab.Require(s.Ready==ready&&(s.Report!="")==ready&&s.Confirm(false)==default&&
                s.Mark(false,int.MaxValue)==s&&s.Mark(true,int.MinValue)==s,"valid inputs "+a+" "+b);
            if(!ready)continue;
            reports++;
            Lab.Require(s.Report.Contains("ответы пользователя")&&s.Report.Contains("У окна — "+Reception.Labels[a])&&
                s.Report.Contains("В комнате — "+Reception.Labels[b])&&!s.Report.Contains("5G подтвержд")&&
                !s.Report.Any(ch=>ch is '\\' or '/' or '@')&&!s.Report.Contains("iPhone"),"minimal manual report");
        }
        Lab.Require(reports==16,"all 16 pairs and no report before both observations");
        Navigate(Section.Library);await wait(150);
        var phone=BookSet;
        var air=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPad13,2");
        var pad=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPad17,2");
        var op=Handbook.Manual.ById("mts");
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(x=>AutomationProperties.GetName(x)==title);
        void Open(GuideSet source)=>ShowNetwork(source,source.Find("MTS_ru"),op);
        Open(air);await wait(125);
        Lab.Require(Button(ReceptionTitle)==null,"no 5G comparison for LTE-only iPad");
        Open(pad);await wait(135);Lab.Require(Button(ReceptionTitle)!=null,"iPad cellular eligible");
        Open(phone);await wait(150);
        click(Button(ReceptionTitle)!);await wait(180);
        var same=BookVisual<CheckBox>(sheet).Single();
        ComboBox Pick(string name)=>BookVisual<ComboBox>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        var near=Pick("У окна");var far=Pick("В глубине комнаты");
        var copy=Button("Скопировать")!;
        var back=Button("Назад")!;
        var done=Button("Готово")!;
        var frame=Ui.Parent<ScrollViewer>(same)!;
        Lab.Require(!copy.IsEnabled&&!near.IsEnabled&&far.SelectedIndex==0,"no incomplete report");
        same.IsChecked=true;
        MinWidth=430;MinHeight=425;
        double jitter=0;int clipped=0;
        foreach(var (w,h) in new[]{(430,425),(480,550),(497,520),(550,590),(640,690),(700,584),(900,810),(1340,898)})
        foreach(var style in new[]{"light","dark"})
        {
            resize(w,h);theme(style,true,false);await wait(135);
            double min=double.MaxValue,max=0;
            for(int a=0;a<5;a++)for(int b=0;b<5;b++)
            {
                near.SelectedIndex=a;far.SelectedIndex=b;
                var state=new Reception().Confirm(true).Mark(true,a).Mark(false,b);
                var outcome=state.Result;
                var text=BookVisual<TextBlock>(sheet).Single(t=>t.Text==outcome.Note);
                var title=BookVisual<TextBlock>(sheet).Single(t=>t.Text==outcome.Heading);
                sheet.UpdateLayout();
                if(copy.IsEnabled!=state.Ready||!FitsText(text)||!FitsText(title)||frame.ViewportHeight<110||
                   AtStage(text).Bottom>AtStage(back).Top||AtStage(title).Top<AtStage(frame).Bottom-1||
                   AtStage(copy).IntersectsWith(AtStage(done))||AtStage(copy).IntersectsWith(AtStage(back))||
                   AtStage(done).Bottom>ActualHeight||AtStage(copy).Bottom>ActualHeight||
                   Math.Abs(AtStage(copy).Top-AtStage(back).Top)>1||Math.Abs(AtStage(copy).Top-AtStage(done).Top)>1)
                {
                    if(++clipped<4)Lab.Log($"Failed {w} {outcome.Heading} view {frame.ViewportHeight:F1} footer {AtStage(copy).Top:F1} {AtStage(back).Top:F1}");
                }
                min=Math.Min(min,frame.ViewportHeight);max=Math.Max(max,frame.ViewportHeight);total++;
                if(w==430&&a==4&&b==3&&style=="dark")await shot("narrow",1);
                if(w==900&&a==4&&b==2&&style=="light")await shot("two",1);
                if(w==640&&style=="light"&&state.Ready)
                {
                    click(copy);copies++;
                    Lab.Require(sent.Count==copies&&sent[^1]==state.Report,"manual pair "+a+" "+b);
                }
            }
            Lab.Log($"Reception {style} {w} {h} · {min:F1}–{max:F1}");
            jitter=Math.Max(jitter,max-min);
        }
        same.IsChecked=false;
        Lab.Require(!copy.IsEnabled&&near.SelectedIndex==0&&far.SelectedIndex==0,"discard when context changes");
        same.IsChecked=true;
        near.SelectedIndex=3;far.SelectedIndex=4;
        publishToClipboard=_=>throw new System.Runtime.InteropServices.COMException();
        click(copy);
        Lab.Require(Button("Буфер занят")==copy,"clipboard busy");
        publishToClipboard=sent.Add;
        click(back);await wait(160);
        click(copy);Lab.Require(sent.Count==16&&sheet.Title=="От чего зависит 5G","old copy inert, returns to network guide");
        click(Button(ReceptionTitle)!);await wait(150);
        Lab.Require(!Button("Скопировать")!.IsEnabled&&BookVisual<CheckBox>(sheet).Single().IsChecked==false,"no data on reopen");
        sheet.Dismiss();
        Lab.Require(old.SequenceEqual(plan)&&demo.reads==initial&&demo.newsCalls==updates,"no network, USB or plan write");
        Lab.Log($"Reception views {total}, clipped {clipped}, movement {jitter:F1}, reports {copies}");
        Lab.Require(total==400&&clipped==0&&copies==16&&jitter<=1,"stable and readable");
    }
}
#endif
