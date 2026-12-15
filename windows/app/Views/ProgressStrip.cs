using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Diagnostics;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// It occupies the same number of DIPs while idle, downloading and verifying.
// During a transfer only transforms change. Layout is never resized at each byte update.
internal sealed class ProgressStrip:Grid
{
    readonly Border rail,bar;
    readonly Ellipse dot;
    readonly TextBlock status=Text("",12.8,"Secondary");
    readonly TextBlock counter=Text("",12.5,"Muted",true);
    readonly ActionButton cancel,show;
    readonly ScaleTransform scale=new(0,1);
    readonly TranslateTransform move=new();
    readonly DispatcherTimer timer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(225)};
    readonly Stopwatch clock=new();
    bool enabled,stopping;
    long bytes;
    int total,done,queued;
    double target;
    string phase="",caption="";
    bool indeterminate;
    public string Message=>status.Text;
    public string Tone {get;private set;}="Muted";
    public event Action? Cancel,Details;
    public ProgressStrip()
    {
        // Reserve an independent track above all actions, even when a button
        // paints its full hover background or a keyboard focus ring appears.
        Height=50;
        RowDefinitions.Add(new RowDefinition{Height=new GridLength(10)});
        RowDefinitions.Add(new RowDefinition());
        rail=this.Put(new Border{Height=3,ClipToBounds=true,VerticalAlignment=VerticalAlignment.Center,CornerRadius=new CornerRadius(1.5)}.Paint(Border.BackgroundProperty,"Tint"));
        bar=new Border{CornerRadius=new CornerRadius(2)}.Paint(Border.BackgroundProperty,"Action");
        var group=new TransformGroup();group.Children.Add(scale);group.Children.Add(move);
        bar.RenderTransform=group;rail.Child=bar;rail.Show(false);
        var panel=this.Put(Cols(0,-1,0,0,0).Pad(0,0,0,2),0,1);
        dot=panel.Put(new Ellipse{Width=7,Height=7,VerticalAlignment=VerticalAlignment.Center}.Pad(2,0,9));
        panel.Put(status,1);
        panel.Put(counter.Pad(12,0,4,0),2);
        panel.Put(cancel=Btn("Отменить",()=>Cancel?.Invoke(),"close","QuietButton",14).Show(false).Pad(7),3);
        cancel.FontSize=12.8;cancel.VerticalAlignment=VerticalAlignment.Center;
        panel.Put(show=Icon("journal","Открыть журнал",()=>Details?.Invoke(),16).Pad(6),4);
        counter.SetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty,FontNumeralAlignment.Tabular);
        SizeChanged+=(_,_)=>{if(enabled)Tick();if(indeterminate)Sweep();};
        timer.Tick+=(_,_)=>Tick();
        Unloaded+=(_,_)=>{timer.Stop();};
        Idle("Ожидаем подключения устройства");
    }
    void Label(string message,string tone)
    {
        Tone=tone;
        string first=message.Split('\n')[0].Trim();
        if(status.Text!=first)
        {
            status.Text=first;
            System.Windows.Automation.AutomationProperties.SetName(this,first);
        }
        if(!Equals(status.ToolTip,message))status.Hint(message);
        dot.Paint(Shape.FillProperty,tone);
        status.Ink(tone=="Muted"?"Secondary":tone);
    }
    public void Idle(string message,string tone="Muted")
    {
        timer.Stop();clock.Stop();enabled=false;
        Label(message,tone);
        rail.Show(false);cancel.Show(false);counter.Text="";
        bar.BeginAnimation(OpacityProperty,null);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        move.BeginAnimation(TranslateTransform.XProperty,null);
        indeterminate=false;target=0;scale.ScaleX=0;move.X=0;
        show.Show(true);
    }
    public void Begin(string label,bool allowCancel)
    {
        Idle(label,"Accent");enabled=true;stopping=false;caption=label;phase="";
        total=done=queued=0;bytes=0;clock.Restart();cancel.Show(allowCancel);cancel.IsEnabled=true;
        SetButton(cancel,"Отменить","close");show.Show(false);
        rail.Show(true);indeterminate=true;Sweep();Tick();timer.Start();
    }
    public void Waiting(int count)
    {
        queued=count;
        if(!enabled)return;
        SetButton(cancel,count>0?"Отменить всё":"Отменить","close");
        cancel.IsEnabled=!stopping&&(phase!="disk"||queued>0);
        Tick();
    }
    public void StopRequested()
    {
        stopping=true;cancel.IsEnabled=false;
        Label(phase=="download"?"Завершаем текущий пакет…":"Останавливаем операцию…","Warning");
    }
    void Tick()
    {
        if(!enabled)return;
        var parts=new List<string>();
        bool compact=ActualWidth<585;
        if(queued>0)parts.Add(compact?$"+{queued}":$"В очереди {queued}");
        if(total>0)parts.Add(compact?$"{done}/{total}":$"{done} из {total}");
        if(bytes>0 && !compact)parts.Add(SizeString(bytes));
        parts.Add(Clock(clock.Elapsed));
        counter.Text=string.Join(compact?"  ·  ":"   ·   ",parts);
        if(compact&&queued>0)counter.Hint($"В очереди — {queued}");
        else if(counter.ToolTip!=null)counter.Hint("");
    }
    void Sweep()
    {
        if(!indeterminate)return;
        move.BeginAnimation(TranslateTransform.XProperty,null);
        scale.ScaleX=Palette.Animate?.32:.25;
        if(!Palette.Animate || rail.ActualWidth<1){move.X=0;return;}
        var w=rail.ActualWidth;
        move.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-.32*w,w,TimeSpan.FromMilliseconds(1380)){
            EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseInOut},RepeatBehavior=RepeatBehavior.Forever});
    }
    public void Report(Notification n)
    {
        if(!enabled)return;
        bytes=Math.Max(n.Bytes,bytes);
        phase=n.Phase;
        if(n.Total>0){total=n.Total;done=Math.Clamp(n.Done,0,total);}
        if(!stopping)
        {
            var name=n.Phase switch
            {
                "download"=>"Загружаем "+n.Label,
                "disk"=>"Проверяем файлы на диске",
                "retry"=>n.Label,
                _=>string.IsNullOrWhiteSpace(n.Label)?caption:n.Label
            };
            Label(name,n.Phase=="retry"?"Warning":"Accent");
            if(phase=="disk")cancel.IsEnabled=queued>0;
        }
        // The size of an extracted bundle is unknown until Apple has sent it.
        // Keep real transferred bytes visible and the track alive before that point.
        if(total>0&&!(indeterminate&&phase=="download"&&done==0))
        {
            var ratio=(double)done/total;
            var progress=n.Phase switch{
               "download"=>.06+.82*ratio,"disk"=>.9+.1*ratio,"retry"=>target,_=>.05+.95*ratio};
            if(phase!="retry"||!indeterminate)SetProgress(Math.Clamp(progress,0,1));
        }
        Tick();
    }
    public void SetProgress(double v)
    {
        if(!enabled || v<=target && !indeterminate)return;
        double old=indeterminate?0:scale.ScaleX;
        if(indeterminate)
        {
            indeterminate=false;move.BeginAnimation(TranslateTransform.XProperty,null);move.X=0;
        }
        target=Math.Max(v,target);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        scale.ScaleX=target;
        if(!Palette.Animate)return;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(Math.Min(old,target),target,TimeSpan.FromMilliseconds(170))
            {EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
}
