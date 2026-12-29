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
    readonly TextBlock status=Text("",13,"Secondary");
    readonly TextBlock counter=Text("",12.5,"Muted",true);
    readonly ActionButton cancel,show;
    readonly ScaleTransform scale=new(0,1);
    readonly TranslateTransform move=new();
    AnimationClock? sweepClock;
    readonly DispatcherTimer timer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(225)};
    readonly Stopwatch clock=new();
    readonly DispatcherTimer expiry=new(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(6)};
    long expiresAtRevision;
    // Expiring an idle notice must not clear a newer warning or progress.
    internal void Temporary(string message,string tone="Muted")
    {
        // This is also the completion path for an active USB read. Retire
        // its spinner exactly as for any other final result before arming.
        Idle(message,tone);
        expiresAtRevision=Revision;
        expiry.Start();
    }
    void Expire()
    {
        expiry.Stop();
        if(!enabled&&Revision==expiresAtRevision)Idle("");
    }
#if QA
    internal bool PendingExpiry=>expiry.IsEnabled;
    internal void ExpireForTest()=>Expire();
#endif
    bool enabled,stopping,packages;
    long bytes;
    int total,done,queued,remaining;
    double target;
    string phase="",caption="";
    bool indeterminate;
    (bool Compact,int Queued,int Total,int Done,long Bytes,bool Restart,long Seconds)? lastCount;
#if QA
    internal bool VisualTimer=>timer.IsEnabled;
    internal bool Sweeping=>move.HasAnimatedProperties;
    internal double Fraction=>scale.ScaleX;
#endif
    public string Message=>status.Text;
    internal string FullMessage {get;private set;}="";
    internal long Revision {get;private set;}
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
        var panel=this.Put(Cols(0,-1,0,0,0).Pad(1,0,0,2),0,1);
        dot=panel.Put(new Ellipse{Width=6,Height=6,VerticalAlignment=VerticalAlignment.Center}.Pad(2,0,9));
        panel.Put(status,1);
        panel.Put(counter.Pad(12,0,4,0),2);
        panel.Put(cancel=Btn("Отменить",()=>Cancel?.Invoke(),"close","QuietButton",14).Show(false).Pad(7),3);
        cancel.FontSize=12.8;cancel.VerticalAlignment=VerticalAlignment.Center;
        ToolTipService.SetShowOnDisabled(cancel,true);
        panel.Put(show=Icon("journal","Открыть журнал",()=>Details?.Invoke(),16).Pad(6),4);
        counter.SetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty,FontNumeralAlignment.Tabular);
        SizeChanged+=(_,_)=>{if(enabled)Tick();};
        rail.SizeChanged+=(_,_)=>{if(indeterminate)Sweep();};
        IsVisibleChanged+=(_,_)=>MotionChanged();
        timer.Tick+=(_,_)=>Tick();
        expiry.Tick+=(_,_)=>Expire();
        Unloaded+=(_,_)=>{timer.Stop();expiry.Stop();};
        Idle("Ожидаем подключения устройства");
    }
    void Label(string message,string tone)
    {
        // A new operation can own the same message. Preserve notice ordering
        // even when nothing on screen needs to change.
        expiry.Stop();
        Revision++;
        if(FullMessage!=message)
        {
            FullMessage=message;
            int newline=message.IndexOf('\n');
            string first=(newline<0?message:message[..newline]).Trim();
            if(status.Text!=first)
            {
                status.Text=first;
                System.Windows.Automation.AutomationProperties.SetName(this,first);
            }
            if(message.Length!=0&&status.ToolTip is TextBlock old)
            {
                old.Text=message;
                System.Windows.Automation.AutomationProperties.SetHelpText(status,message);
            }
            else status.Hint(message);
        }
        if(Revision>1&&Tone==tone)return;
        Tone=tone;
        dot.Paint(Shape.FillProperty,tone);
        status.Ink(tone=="Muted"?"Secondary":tone);
    }
    public void Idle(string message,string tone="Muted")
    {
        timer.Stop();clock.Stop();enabled=false;remaining=0;lastCount=null;
        Label(message,tone);
        dot.Show(message.Length>0);
        rail.Show(false);cancel.Show(false);counter.Text="";
        if(counter.ToolTip!=null)counter.Hint("");
        Motion.To(scale,ScaleTransform.ScaleXProperty,0,0);
        StopSweep();
        indeterminate=false;target=0;scale.ScaleX=0;move.X=0;
        show.Show(true);
    }
    public void Begin(string label,bool allowCancel,bool savingPackages=false)
    {
        Idle(label,"Accent");enabled=true;stopping=false;caption=label;phase="";
        total=done=queued=0;bytes=0;clock.Restart();cancel.Show(allowCancel);cancel.IsEnabled=true;
        packages=savingPackages;
        UpdateStopAction();show.Show(false);
        rail.Show(true);indeterminate=true;MotionChanged();
        Motion.Fade(rail,false,true,Motion.Hover);
    }
    internal void KeepOpen()
    {
        if(enabled)Label("Идёт операция. Дождитесь окончания записи.","Warning");
    }
    internal void ObserveRestart(Notification n)
    {
        if(!enabled)return;
        if(n.Phase=="end")
        {
            remaining=0;phase="";cancel.Show(false);stopping=false;
            Label("Завершаем проверку…","Accent");Tick();
            return;
        }
        if(phase!="reconnect")
        {
            phase="reconnect";bytes=total=done=queued=0;
            SetButton(cancel,"Не ждать","close");
            cancel.Hint("Завершить только ожидание. Отправленный профиль мог уже вступить в силу.");
            cancel.IsEnabled=true;cancel.Show(true);
        }
        remaining=Math.Clamp(n.Remaining,0,600);
        if(!stopping)Label(n.Label,n.Phase is "other" or "multiple" or "locked"?"Warning":"Accent");
        Tick();
    }
    public void Waiting(int count)
    {
        queued=count;
        if(!enabled)return;
        UpdateStopAction();
        Tick();
    }
    void UpdateStopAction()
    {
        bool saving=packages||queued>0;
        bool finishing=saving&&phase=="disk"&&queued==0;
        SetButton(cancel,saving?"Остановить":"Отменить","close");
        cancel.IsEnabled=!stopping&&!finishing;
        cancel.Hint(finishing?"Дожидаемся проверки уже сохранённых пакетов.":
            saving?(queued>0?"Остановить загрузку и снять очередь. ":"Остановить загрузку. ")+
                "Текущий пакет может успеть сохраниться. Скачанные файлы останутся на компьютере.":
            "Отменить текущую операцию");
    }
    public void StopRequested()
    {
        stopping=true;cancel.IsEnabled=false;
        Label(phase switch {"download"=>"Останавливаем загрузку…","reconnect"=>"Завершаем ожидание…",
            _=>"Останавливаем операцию…"},"Warning");
    }
    void Tick()
    {
        if(!enabled||Palette.Suspended)return;
        bool compact=ActualWidth<585;
        bool restart=phase=="reconnect";
        var time=restart?TimeSpan.FromSeconds(remaining):clock.Elapsed;
        var current=(compact,queued,total,done,bytes,restart,time.Ticks/TimeSpan.TicksPerSecond);
        if(lastCount is {} prior&&prior==current)return;
        lastCount=current;
        var parts=new List<string>(4);
        if(queued>0)parts.Add(compact?$"+{queued}":$"В очереди {queued}");
        if(total>0)parts.Add(compact?$"{done}/{total}":$"{done} из {total}");
        if(bytes>0 && !compact)parts.Add(SizeString(bytes));
        parts.Add(restart&&!compact?"Осталось "+Clock(time):Clock(time));
        counter.Text=string.Join(compact?"  ·  ":"   ·   ",parts);
        // Bytes count completed ranges only. The changing fragment in the
        // main caption must never be added here before the reader accepts it.
        if(queued>0 || bytes>0)
        {
            var detail=queued>0?$"В очереди — {queued}":"";
            if(bytes>0)detail+=(queued>0?"\n":"")+"Получено целиком — "+SizeString(bytes);
            if(counter.ToolTip is TextBlock old)
            {
                if(old.Text!=detail)
                {
                    old.Text=detail;
                    System.Windows.Automation.AutomationProperties.SetHelpText(counter,detail);
                }
            }
            else counter.Hint(detail);
        }
        else if(counter.ToolTip!=null)counter.Hint("");
    }
    internal void MotionChanged()
    {
        if(indeterminate)Sweep();
        else if(enabled)Motion.To(scale,ScaleTransform.ScaleXProperty,target,0);
        if(!enabled||Palette.Suspended||!IsVisible)timer.Stop();
        else{Tick();timer.Start();}
    }
    void StopSweep()=>Motion.Repeat(move,TranslateTransform.XProperty,ref sweepClock);
    void Sweep()
    {
        if(!indeterminate)return;
        StopSweep();
        scale.ScaleX=Palette.Animate?.32:.25;
        if(!Palette.Animate || !IsVisible || rail.ActualWidth<1){move.X=0;return;}
        var w=rail.ActualWidth;
        Motion.Repeat(move,TranslateTransform.XProperty,ref sweepClock,
            new DoubleAnimation(-.32*w,w,TimeSpan.FromMilliseconds(1380)){
                EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseInOut}});
    }
    public void Report(Notification n)
    {
        if(!enabled)return;
        bytes=Math.Max(n.Bytes,bytes);
        bool changed=phase!=n.Phase;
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
            if(phase=="download")packages=true;
            if(changed)UpdateStopAction();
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
            indeterminate=false;StopSweep();move.X=0;
        }
        target=Math.Max(v,target);
        Motion.To(scale,ScaleTransform.ScaleXProperty,target,155,Math.Min(old,target));
    }
}
