#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task IdleWatch(Demo fake,Func<int,Task> wait,Func<Func<bool>,int,Task> until)
    {
        fake.found=false;
        await Detect();await wait(250);
        Lab.Require(!Connected&&lastState=="empty"&&!watch.IsEnabled,"start empty");
        watch.Start();
        try
        {
            int calls=fake.discoveryCalls;
            WindowState=WindowState.Minimized;
            await wait(4410);
            Lab.Log($"IDLE hidden calls {fake.discoveryCalls-calls} interval {watch.Interval.TotalSeconds}");
            Lab.Require(fake.discoveryCalls==calls&&watch.IsEnabled&&watch.Interval.TotalSeconds is >=10 and <=15,
                "quiet empty USB while minimized");
            fake.found=true;
            WindowState=WindowState.Normal;
            await until(()=>Connected&&!busy&&!probing,1600);
            Lab.Require(watch.Interval.TotalSeconds==2&&fake.discoveryCalls==calls+1,"immediate detection on restore");
            WindowState=WindowState.Minimized;
            await wait(140);
            Lab.Require(watch.Interval.TotalSeconds==2,"attached device stays monitored");
            fake.found=false;
            await until(()=>!Connected&&!busy&&!probing,3900);
            Lab.Require(watch.Interval.TotalSeconds>=10,"slow down only after confirmed disconnection");
            calls=fake.discoveryCalls;
            sheet.Explain("Справка","Пример");
            WindowState=WindowState.Normal;
            await wait(400);
            Lab.Require(sheet.Active&&fake.discoveryCalls==calls&&watch.Interval.TotalSeconds==2,
                "restore does not interrupt an open dialog");
            sheet.Dismiss();await wait(200);
        }
        finally{watch.Stop();}
        int seen=fake.discoveryCalls;
        WindowState=WindowState.Minimized;await wait(150);
        WindowState=WindowState.Normal;await wait(150);
        Lab.Require(!watch.IsEnabled&&fake.discoveryCalls==seen,"disabled watcher stays off");
    }

    async Task ProbeRace(Demo fake,Func<int,Task> wait)
    {
        int reads=fake.readAttempts;
        var old=lastProblem;
        foreach(bool fault in new[]{false,true})
        {
            var promise=fake.holdProbe=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var probe=Detect();await wait(42);
            Lab.Require(probing&&!probe.IsCompleted,"discovery pending before explicit read");
            await RefreshExplicit();await wait(70);
            Lab.Require(Connected&&lastState=="one"&&deviceProblem==null,"newer successful read");
            if(fault)promise.SetException(new TimeoutException("ignored"));
            else promise.SetResult(new DeviceProbe(0,"empty",""));
            await probe;await wait(95);
            Lab.Require(Connected&&lastState=="one"&&deviceProblem==null&&ReferenceEquals(old,lastProblem)&&!probing,
                "late discovery ignored, failure="+fault);
        }
        var delayed=fake.holdProbe=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var during=Detect();await wait(47);sheet.Explain("Справка","Пример");
        delayed.SetException(new TimeoutException());await during;await wait(65);
        Lab.Require(Connected&&sheet.Active&&deviceProblem==null&&sheet.Title=="Справка","late error does not displace open dialog");
        sheet.Dismiss();await wait(154);fake.holdProbe=null;fake.found=false;
        await Detect();
        Lab.Require(!Connected&&lastState=="empty"&&fake.readAttempts==reads+2,"next real disconnection acknowledged");
    }

    async Task RetiredFooter(Demo fake,Func<int,Task> wait,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        ActionButton ByName(string label)=>BookVisual<ActionButton>(sheet).Single(b=>
            sheet.OwnsCommand(b)&&AutomationProperties.GetName(b)==label);
        void Late(ActionButton b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));
        int rejected=0,invocations=0;
        for(int i=0;i<8;i++)
        {
            var old=sheet.Decide("Первое",new TextBlock{Text="A"},"Согласиться",i%2==0,critical:i%3==0);
            await wait(35);
            var yes=ByName("Согласиться");var cancel=ByName("Отмена");
            var live=sheet.Decide("Второе",new TextBlock{Text="Б"},"Дальше",false);
            await wait(35);
            Lab.Require(old.IsCompletedSuccessfully&&!old.Result,"retired question answered negatively");
            Late(i%2==0?yes:cancel);
            Lab.Require(!live.IsCompleted&&sheet.Active&&sheet.Title=="Второе","previous decision cannot hide the next question");
            click(ByName(i%2==0?"Дальше":"Отмена"));
            Lab.Require(live.IsCompletedSuccessfully&&live.Result==(i%2==0),"active command still works");
            rejected++;
        }
        var plain=new ActionButton();
        plain.Click+=(_,_)=>invocations++;
        sheet.ShowContent("Пример",new TextBlock{Text="Текст"},[plain]);await wait(65);
        click(plain);sheet.Dismiss();Late(plain);await wait(220);Late(plain);
        Lab.Require(rejected==8&&invocations==1&&reads==fake.readAttempts&&plan.Count==0,"dismissed custom actions inert even after removal");
    }

    async Task ServiceOwner(Demo fake,Func<int,Task> wait,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts,requests=0;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        ActionButton ByName(string label)=>RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==label);
        var pending=new TaskCompletionSource<AppleService.State>(TaskCreationOptions.RunContinuationsAsynchronously);
        readService=()=>{requests++;return pending.Task;};
        DeviceDetails();await wait(140);
        var previous=ByName(CopyTitle);var retry=ByName("Проверить службу");
        sheet.Dismiss();await wait(190);
        readService=()=>{requests++;return Task.FromResult(AppleService.State.Running);};
        DeviceDetails();await wait(160);
        var currentCopy=ByName(CopyTitle);var live=currentCopy.Tag as SupportReport;
        pending.SetResult(AppleService.State.Missing);await wait(100);
        Lab.Require(previous.Tag==null&&!previous.IsEnabled&&!retry.IsEnabled&&ReferenceEquals(live,currentCopy.Tag),
            "late service result discarded even on retired controls");
        retry.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,retry));
        Lab.Require(requests==2&&sent.Count==0&&currentCopy.IsEnabled,"detached check inert");
        click(ByName("Проверить службу"));await wait(65);click(currentCopy);
        Lab.Require(requests==3&&sent.Count==1&&sent[0]==live!.Text&&reads==fake.readAttempts,"visible service refresh works");
        sheet.Dismiss();
    }

    async Task SupportOwnership(Demo fake,Func<int,Task> wait,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        void Late(ActionButton b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));
        ActionButton ByName(string label)=>RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==label);
        Navigate(Section.Journal);await wait(125);
        var one=SupportReport.Issue("probe",null,"empty");
        ExplainProblem("USB","До повторного чтения",one);await wait(145);
        var previous=ByName(CopyTitle);
        sheet.Dismiss();Late(previous);
        Lab.Require(sent.Count==0,"dismissed summary cannot overwrite clipboard during fade");
        ExplainProblem("Новый отчёт","После чтения",SupportReport.Session(connected!.Target));await wait(125);
        Late(previous);Late(journalCopy);
        Lab.Require(sent.Count==0,"old dialog and underlying journal ignored");
        click(ByName(CopyTitle));
        Lab.Require(sent.Count==1&&sent[0]!=one.Text,"active report copies exactly once");
        sheet.Dismiss();await wait(145);click(journalCopy);
        Lab.Require(sent.Count==2,"journal live outside the dialog");
        Navigate(Section.Settings);await wait(120);Late(journalCopy);
        Lab.Require(sent.Count==2&&reads==fake.readAttempts,"journal inactive off page");
    }

    async Task ServiceChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Require(bool ok,string s)=>Lab.Require(ok,"service: "+s);
        ActionButton ByName(string label)=>RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==label);
        bool Visible(string name)=>RenderedItems<TextBlock>(sheet).Any(t=>t.Text==name);
        var logs=new List<string>();
        publishToClipboard=logs.Add;
        int reads=fake.readAttempts,asks=0;
        var pending=new TaskCompletionSource<AppleService.State>(TaskCreationOptions.RunContinuationsAsynchronously);
        readService=()=>{asks++;return pending.Task;};
        var handset=connected!;
        const string privateText="TestUser-Q722xyz";
        var sample=handset.Target! with{Hardware=privateText};
        connected=handset with{Target=sample};
        DeviceDetails();await wait(220);
        var old=ByName(CopyTitle);
        Require(asks==1&&!old.IsEnabled&&!ByName("Проверить службу").IsEnabled&&old.Tag==null&&logs.Count==0,
            "no copy or repeat before first response");
        sheet.Dismiss();await wait(180);
        fake.locked=true;
        await ReadPhone(false);await wait(180);
        Require(!Connected&&sheet.Active&&deviceProblem?.NeedsUnlock==true,"locked issue retained");
        sheet.Dismiss();
        var original=lastProblem;
        var attempts=new Queue<AppleService.State>(Enum.GetValues<AppleService.State>());
        readService=()=>{asks++;return Task.FromResult(attempts.Dequeue());};
        DeviceDetails();await wait(250);
        var copy=ByName(CopyTitle);
        var verify=ByName("Проверить службу");
        var first=copy.Tag;
        pending.SetResult(AppleService.State.Running);
        await wait(140);
        Require(first is SupportReport&&ReferenceEquals(copy.Tag,first)&&Visible(AppleService.Explain(AppleService.State.Unknown).Title),
            "old answer cannot change an active report");
        int before=fake.readAttempts;
        foreach(var next in Enum.GetValues<AppleService.State>())
        {
            if(next!=AppleService.State.Unknown)click(verify);
            await wait(55);
            var (title,_)=AppleService.Explain(next);
            var preview=AutomationProperties.GetHelpText(copy);
            var expected=original!.Text+Environment.NewLine+"Служба Apple Mobile Device · "+title;
            Require(copy.IsEnabled&&verify.IsEnabled&&Visible(title)&&expected==preview&&((TextBlock)copy.ToolTip).Text==expected,
                "same service label in view and tooltip "+next);
            click(copy);
            Require(logs[^1]==expected&&!logs[^1].Contains(privateText)&&!logs[^1].Contains("iPhone 17")&&
                logs[^1].Split("Служба Apple Mobile Device · ").Length==2&&original.NeedsUnlock,
                "append once without stale device "+next);
        }
        Require(fake.readAttempts==before&&!Connected&&ReferenceEquals(lastProblem,original)&&attempts.Count==0&&before==reads+1,
            "no command, connection change or journal change on repeat");
        readService=()=>Task.FromException<AppleService.State>(new UnauthorizedAccessException(privateText));
        click(verify);await wait(220);
        Require(copy.IsEnabled&&verify.IsEnabled&&Visible("Статус недоступен")&&
            !AutomationProperties.GetHelpText(copy).Contains(privateText)&&!Visible(privateText),
            "service exception is recoverable and private");
        await shot("usb-locked",1);
        var retry=new TaskCompletionSource<AppleService.State>(TaskCreationOptions.RunContinuationsAsynchronously);
        readService=()=>retry.Task;
        click(verify);await wait(40);
        Require(!copy.IsEnabled&&copy.Tag==null&&!verify.IsEnabled,"no stale copy during a new check");
        retry.SetResult(AppleService.State.Running);await wait(230);
        Require(Visible("Запущена")&&!Connected&&copy.IsEnabled&&verify.IsEnabled,"successful check alone does not connect a phone");
        await wait(2050);
        Require(AutomationProperties.GetHelpText(copy).EndsWith("Запущена"),"old copy timer does not reset current report");
        theme("dark",true,false);resize(480,550);await wait(290);
        Require(ByName("Прочитать по USB").IsEnabled&&ByName("Проверить службу").IsEnabled,
            "service refresh and read USB labelled separately");
        var controls=RenderedItems<ActionButton>(sheet).Where(x=>x.IsVisible).ToArray();
        foreach(var b in controls)Require(b.ActualWidth>0&&b.ActualWidth<ActualWidth-32,"button fits narrow screen "+AutomationProperties.GetName(b));
        var area=RenderedItems<ScrollViewer>(sheet).First();
        area.ScrollToEnd();await wait(140);
        var containment=controls.Where(b=>AutomationProperties.GetName(b) is "Закрыть" or "Прочитать по USB" or CopyTitle or "Служба iTunes" or "Помощь с USB");
        Require(containment.All(b=>{var p=b.TranslatePoint(new Point(),sheet);return p.X>=0&&p.X+b.ActualWidth<=sheet.ActualWidth&&p.Y>0&&p.Y+b.ActualHeight<=sheet.ActualHeight;}),
            "narrow screen reaches links and footer controls");
        await shot("usb-narrow",1);
        sheet.Dismiss();fake.locked=false;
        theme("light",true,false);resize(1220,820);
        await ReadPhone(false);await wait(200);
        Require(Connected&&deviceProblem==null,"reconnected phone no old issue");
        readService=()=>Task.FromResult(AppleService.State.Running);
        DeviceDetails();await wait(230);
        click(ByName(CopyTitle));
        Require(logs[^1].Contains("iPhone 17 Pro")&&!logs[^1].Contains("разблокиров")&&
            logs[^1].EndsWith("Запущена")&&logs[^1].Split(Environment.NewLine).Length==3,
            "connected report has only public model OS and service");
        sheet.Dismiss();await wait(180);
        connected=null;lastState="empty";deviceProblem=null;
        readService=()=>Task.FromResult(AppleService.State.Missing);
        DeviceDetails();await wait(230);click(ByName(CopyTitle));
        Require(logs[^1].Contains("Устройство не найдено по USB")&&!logs[^1].Contains("iPhone")&&logs[^1].EndsWith("Не найдена"),
            "empty USB query stays distinct from service state");
    }
}
#endif
