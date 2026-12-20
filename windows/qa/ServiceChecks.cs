#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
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