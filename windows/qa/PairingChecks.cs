#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task PairingChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Check(bool state,string note)=>Lab.Require(state,"pairing: "+note);
        Navigate(Section.Profiles);resize(1160,780);await wait(190);
        const string privateText="TestUser-Q722xyz";
        var codes=new Dictionary<string,UsbPrompt>{
            ["UserDeniedPairingError"]=UsbPrompt.Denied,["PasswordRequiredError"]=UsbPrompt.Unlock,
            ["PasscodeRequiredError"]=UsbPrompt.Unlock,["PairingDialogResponsePendingError"]=UsbPrompt.Pending,
            ["NotTrustedError"]=UsbPrompt.Pairing,["NotPairedError"]=UsbPrompt.Pairing,
            ["PairingError"]=UsbPrompt.Pairing,["FatalPairingError"]=UsbPrompt.Pairing,["InvalidHostIDError"]=UsbPrompt.Pairing};
        foreach(var (code,prompt) in codes)
        {
            var report=SupportReport.Failure("read",null,new AdapterException(code,privateText));
            Check(report.Prompt==prompt&&report.NeedsUnlock==(prompt==UsbPrompt.Unlock)&&
                !report.Text.Contains(privateText)&&report.WithService(AppleService.State.Unknown).Prompt==prompt,"safe classification "+code);
        }
        Check(SupportReport.Failure("read",null,new AdapterException("BuildError",
            "На устройстве выбрано «Не доверять».")).Prompt==UsbPrompt.Denied,"wrapped refusal preserved");
        Check(SupportReport.Failure("read",null,new AdapterException("BuildError",
            "Не удалось подтвердить доверие к компьютеру.")).Prompt==UsbPrompt.Pairing,"broken pairing is not a refusal");
        fake.pairingFault=new AdapterException("UserDeniedPairingError","На устройстве выбрано «Не доверять».");
        await ReadPhone(true);await wait(160);
        int reads=fake.readAttempts;
        retryAfter=TimeSpan.Zero;
        for(int i=0;i<8;i++)await Detect();
        Check(fake.readAttempts==reads&&!canRetry&&!Connected&&trustPaused&&!CanChange&&
            welcomeTitle.Text=="Чтение приостановлено"&&welcomeHint.Text.Contains("без USB"),
            "no automatic read after denial");
        Check(deviceProblem?.Text.Contains("отклонён запрос доверия")==true,"report identifies refusal");
        Check(welcomeState.Child is Vector { Symbol:"pause" }&&strip.Tone=="Muted","paused glyph never implies success");
        await shot("paused",1);
        fake.pairingFault=null;
        foreach(string previous in new[]{"busy","service","error","multiple","recheck"})
        {
            lastState=previous;await Detect();
            Check(fake.readAttempts==reads&&trustPaused&&!Connected,"no new pairing after "+previous);
        }
        await ReadPhone(true);
        Check(fake.readAttempts==reads,"background reads blocked");
        await RefreshExplicit();await wait(100);
        Check(Connected&&!trustPaused&&fake.readAttempts==reads+1&&deviceProblem==null,"explicit retry clears pause exactly once");
        fake.pairingFault=new AdapterException("PairingDialogResponsePendingError","Ожидается ответ.");
        await ReadPhone(true);await wait(130);
        Check(!Connected&&canRetry&&!trustPaused&&welcomeState.Child is Vector { Symbol:"info" }&&welcomeTitle.Text=="Запрос на устройстве"&&
            welcomeHint.Text.Contains("ответ"),"pending trust dialog has its own instructions");
        fake.pairingFault=new AdapterException("UserDeniedPairingError","На устройстве выбрано «Не доверять».");
        retryAfter=TimeSpan.Zero;
        await Detect();reads=fake.readAttempts;
        retryAfter=TimeSpan.Zero;
        await Detect();
        Check(trustPaused&&!canRetry&&fake.readAttempts==reads,"refusal while waiting stops further reads");
        fake.found=false;fake.pairingFault=null;
        await Detect();await wait(170);
        Check(!trustPaused&&deviceProblem==null&&!Connected&&welcomeTitle.Text.StartsWith("Подключите"),"disconnect clears stale banner");
        fake.found=true;
        await Detect();await wait(160);
        Check(Connected&&CanChange&&fake.readAttempts==reads+1,"real connection opens one read");
        fake.pairingFault=new AdapterException("InvalidHostIDError","Не удалось подтвердить доверие к компьютеру.");
        await ReadPhone(true);reads=fake.readAttempts;
        retryAfter=TimeSpan.Zero;await Detect();
        Check(!Connected&&!canRetry&&!trustPaused&&fake.readAttempts==reads&&welcomeTitle.Text=="Проверьте подключение",
            "invalid pairing record never loops");
        fake.pairingFault=null;fake.locked=true;
        await ReadPhone(true);reads=fake.readAttempts;
        Check(canRetry&&!trustPaused&&welcomeState.Child is Vector { Symbol:"lock" }&&welcomeTitle.Text=="Разблокируйте устройство"&&
            welcomeHint.Text.Contains("ещё раз"),"locked prompt repaints before next timer");
        await Detect();
        Check(reads==fake.readAttempts&&retryAfter>Uptime&&retryAfter<=Uptime+TimeSpan.FromSeconds(25),
            "locked read observes bounded backoff");
        theme("dark",true,false);resize(860,665);await wait(300);await shot("locked",1);
        for(int i=0;i<7;i++){retryAfter=TimeSpan.Zero;await Detect();}
        Check(fake.readAttempts==reads+5&&!canRetry&&!welcomeHint.Text.Contains("ещё раз"),"passcode prompt limited to five retries");
        fake.locked=false;
        await RefreshExplicit();await wait(170);
        Check(Connected&&!sheet.Active&&strip.Tone=="Good"&&deviceProblem==null&&fake.bindCount==0,"unlock never sends or confirms a write");
        lastState="empty";lastUsb="";fake.pairingFault=new AdapterException("UserDeniedPairingError","Не доверять");
        await ReadPhone(true);await wait(100);
        Check(trustPaused&&welcomeTitle.Text=="Чтение приостановлено","late probe cannot hide a new refusal");
        fake.found=false;fake.pairingFault=null;await Detect();await wait(130);
        Check(!trustPaused&&deviceProblem==null&&welcomeState.Child is Vector { Symbol:"phoneCable" }&&
             welcomeTitle.Text.StartsWith("Подключите"),"late empty probe clears refusal");
    }
}
#endif
