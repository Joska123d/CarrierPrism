#if QA
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task SupportTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        // Never set the desktop clipboard. Exercise the same click event,
        // render feedback and compare every character to the tooltip.
        int copies=0;
        string copied="";
        void Copy(string s){copies++;copied=s;}
        publishToClipboard=Copy;
        const string privateText="TestUser-Q722xyz";
        const string serial="TEST00SERIAL9";
        const string phone="+7 (000) 555-00-11";
        const string imsi="001010000000037";
        const string key="00000000-0000000000000001";
        const string secret=privateText+" "+phone+" "+serial+" "+imsi+" "+key+@" C:\Users\Private\device "+
            "8901000000000000003 89000000000000000000000000000000 tok_0123\r\nIMEI: 000000000000001";
        var target=new Firmware("iPhone18,1",secret,"27.4","24D5036h");
        var pad=new Firmware("iPad13,2",secret,"27.4","24D5036h");
        string[] banned=[privateText,serial,phone,imsi,key,"IMEI","Private","8901","8900","0000000","tok_0123","C:\\","@","TEST","555"];
        bool Safe(string value)=>!banned.Any(s=>value.Contains(s,StringComparison.OrdinalIgnoreCase));
        var ios=SupportReport.Session(target).Text;
        var ipad=SupportReport.Session(pad).Text;
        Lab.Require(Safe(ios)&&Safe(ipad)&&ios.Contains("iPhone 17 Pro · iOS 27.4 beta 1 (24D5036h)")&&
            ipad.Contains("iPad Air 4 · iPadOS 27.4 beta 1 (24D5036h)"),"only public iPhone and iPad labels and builds");
        foreach(var code in new[]{"PasscodeRequiredError","PairingDialogResponsePendingError","InvalidHostIDError","UserDeniedPairingError"})
            Lab.Require(SupportReport.Failure("read",null,new AdapterException(code,secret)).NeedsUnlock,"trust or unlock needed");
        foreach(var (code,message) in new[]{("TimeoutError","Проверьте кабель и разблокируйте устройство."),
            ("BuildError","Устройство не ответило вовремя. Разблокируйте устройство."),
            ("BuildError","Подключите разблокированный iPhone или iPad по USB."),
            ("empty","Разблокируйте"),("busy",secret),("DeviceNotFoundError",secret),("ConnectionFailedToUsbmuxdError",secret)})
        {
            var reason=SupportReport.Failure("read",null,new AdapterException(code,message));
            Lab.Require(!reason.NeedsUnlock&&Safe(reason.Text)&&!reason.Text.Contains("не завершена"),
                "no false passcode prompt if unplugged, busy or timed out");
        }
        foreach(var (why,expected) in new[]{("несколько разных подписанных копий "+secret,"Несколько разных пакетов"),
            ("Не найден каталог iOS "+secret,"Каталог недоступен"),
            ("пакет восстановления не прошёл проверку "+secret,"сохранённые данные"),
            ("SIM недоступна "+secret,"Линия недоступна")})
        {
            var reason=SupportReport.Rejected("updates",target,why).Text;
            Lab.Require(Safe(reason)&&reason.Contains(expected),"rollback report uses a fixed reason");
        }
        var error=new FailureItem(secret,secret,secret,"space");
        var packet=new PackageData{Key=secret,Name="MTN_cy",Version="74.5.1",State="error",Notes={{"raw",secret}}};
        var download=new DownloadResult("interrupted",secret,target,7,0,0,0,[],[error,error,error,error,error,error,error],0,secret);
        var good=SupportReport.Transfer(download,_=>packet).Text;
        Lab.Require(Safe(good)&&good.Split("MTN_cy 74.5.1").Length==6&&good.Contains("Ещё ошибок — 2"),
            "known catalog package, issue cap, count only");
        foreach(var value in new[]{secret,privateText,imsi,serial,phone,key,"MTN_cy\n"+secret,"mtN_cY","MTN_cy\0",
            "MTN_cy\u2067","MTN_cy\u2028"+imsi,"0000.0000.0000.0000","1234567890","john.doe+tag","0000000000_ru"})
        {
            var unsafeTarget=new Firmware(value,value,value,value);
            var modified=download with{Target=unsafeTarget,Total=int.MaxValue,Saved=int.MinValue,
                Issues=[error with{Kind=value}]};
            var report=SupportReport.Transfer(modified,_=>packet with{Name=value,Version=value}).Text;
            var failure=SupportReport.Failure(value,unsafeTarget,new AdapterException(value,secret)).Text;
            var forgedVersion=SupportReport.Transfer(download,_=>packet with{Version=value}).Text;
            var row=SupportReport.Session(target with{Build=value,Version=value}).Text;
            var plan=SupportReport.Plan(value,unsafeTarget,new(secret,secret,[],[value],[value])).Text;
            Lab.Require(new[]{report,failure,forgedVersion,row,plan}.All(x=>Safe(x)&&!x.Contains(value,StringComparison.Ordinal))
                &&!report.Contains("214748")&&!report.Contains("MTN_cy"),"unknown, numeric or multiline value omitted");
        }
        Lab.Require(!SupportReport.Transfer(download,_=>packet with{Source=secret}).Text.Contains("MTN_cy")&&
            !SupportReport.Transfer(download,_=>null).Text.Contains("MTN_cy"),"custom and missing rows omitted");
        var future=SupportReport.Session(target with{Version="28.0",Build=serial}).Text;
        Lab.Require(Safe(future)&&future.Contains("iOS 28.0")&&!future.Contains("beta"),"unknown build never copied from a raw string");

        var old=connected!;
        var realModel=models.Single(x=>x.Product=="iPhone18,1");
        string label=realModel.Label;
        realModel.Label=secret;
        var priorDirectory=releases[target.Product];
        releases[target.Product]=[new(secret,target.Version,target.Build,"beta")];
        connected=old with{Target=target,Handle=secret,Session=secret,Context=secret,
            Lines=new(){{"QA",new(){Operator=privateText,Original=secret,Version=imsi,Profile=serial,History=secret}}}};
        Lab.Require(SupportReport.Session(connected.Target).Text==ios,"no device label or mutable picker text");
        realModel.Label=label;releases[target.Product]=priorDirectory;
        connected=old;
        Navigate(Section.Journal);await wait(300);
        var start=journalCopy.Tag as SupportReport;
        Lab.Require(start!=null&&Safe(start.Text)&&start.Text.Contains("Windows")&&copies==0,"session report exists before any error");
        var reportTarget=old.Target!;
        var fault=RememberProblem(SupportReport.Failure("read",reportTarget,new AdapterException("locked",secret)));
        var snapshot=fault.Text;
        // A log line, search query or old archive must not become the report.
        Record(secret,"error");findLog.Text=secret;
        click(logTabs[1]);await wait(40);
        click(journalCopy);await wait(35);
        Lab.Require(copied==snapshot&&Safe(copied)&&copies==1&&copied.Contains("разблокировка")
            &&AutomationProperties.GetHelpText(journalCopy)==copied&&AutomationProperties.GetName(journalCopy)=="Скопировано",
            "one click = exact preview, independent of free text and UI filter");
        click(logTabs[2]);await wait(100);
        RememberProblem(SupportReport.Issue("news",pad,"network"),true);
        click(journalCopy);await wait(30);
        Lab.Require(copied==snapshot&&copies==2&&lastProblem==fault,"archive and background tasks do not replace the issue");
        publishToClipboard=_=>throw new COMException(secret);
        click(journalCopy);await wait(60);
        Lab.Require(copies==2&&AutomationProperties.GetName(journalCopy)=="Не скопировано"&&
            Safe(AutomationProperties.GetHelpText(journalCopy)),"busy clipboard never reports success or includes exception text");
        publishToClipboard=Copy;
        click(journalCopy);
        Lab.Require(copies==3&&copied==snapshot,"retry is a single click");
        recent.RemoveAll(x=>x.Text==secret);findLog.Text="";click(logTabs[0]);
        Navigate(Section.Profiles);
        var local=SupportReport.Plan("rollback",reportTarget,new(secret,secret,[],[],["SIM 2: нет точки восстановления. "+secret]));
        ExplainProblem("Откат обновления","Нет сохранённого пакета для отката.",RememberProblem(local));
        await wait(300);
        var action=RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle);
        click(action);await wait(80);
        Lab.Require(copies==4&&copied==local.Text&&Safe(copied)&&copied.Contains("Откат обновления")&&
            copied.Contains("Нет сохранённого")&&sheet.Active,"recovery sheet copies public reason, no sheet close");
        sheet.Dismiss();Navigate(Section.Journal);await wait(220);
        Lab.Require(AutomationProperties.GetHelpText(journalCopy)==copied,"same sanitized report after closing modal");
        click(journalCopy);await wait(55);
        Lab.Require(copies==5&&copied==local.Text&&Safe(copied),"copy from Journal after recovery");
        demo.sampleHistory=[new("2026-10-10T12:15:00","Архивный пример","info")];
        click(logTabs[2]);await wait(140);
        findLog.Text="10.10.2026";await wait(230);
        Lab.Require(visible.Count==1&&exportLog.IsEnabled,"archive search accepts the displayed date");
        demo.sampleHistory=null;
        await FetchHistory();await wait(55);
        Lab.Require(visible.Count==0&&!exportLog.IsEnabled&&logEmpty.Text=="Архив не прочитан.",
            "archive refresh failure cannot leave stale visible or exportable events");
        demo.sampleHistory=[];findLog.Text="";click(logTabs[0]);
        demo.locked=true;
        Navigate(Section.Profiles);
        await ReadPhone(false);await wait(290);
        Lab.Require(sheet.Active&&!Connected&&canRetry&&lastProblem?.NeedsUnlock==true&&lastProblem.Text.Contains("разблокировка"),
            "explicit USB failure is actionable even after a connected phone");
        click(RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle));
        Lab.Require(copies==6&&copied==lastProblem!.Text&&Safe(copied)&&!copied.Contains("iPhone 17 Pro"),
            "no stale model after USB failure");
        sheet.Dismiss();demo.locked=false;await ReadPhone(false);await wait(200);
        Lab.Require(Connected&&lastError==""&&deviceProblem==null&&!sheet.Active,"USB success clears active error");
        Navigate(Section.Journal);
        Record("Загрузка прервана. Можно продолжить после освобождения места на диске.","error");
        var transfer=RememberProblem(SupportReport.Transfer(download with{Total=3,Saved=1,Issues=[error]},_=>packet));
        foreach(var (w,h,tone) in new[]{(1220,790,"light"),(540,575,"dark"),(480,550,"light")})
        {
            theme(tone,true,false);resize(w,h);await wait(320);
            var controls=new FrameworkElement[]{journalCopy,exportLog,supportHeading,findLog,logTabs[0],logTabs[1],logTabs[2],toLatest};
            var boxes=controls.Select(AtStage).ToArray();
            Lab.Require(boxes.All(b=>b.Width>12&&b.Height>10&&b.Top>=0&&b.Left>=0&&b.Right<=stage.ActualWidth+1&&b.Bottom<=stage.ActualHeight+1)
                &&!boxes.Where((a,i)=>boxes.Skip(i+1).Any(b=>b.IntersectsWith(a)&&Rect.Intersect(a,b).Width>1&&Rect.Intersect(a,b).Height>1)).Any(),
                "journal controls fit and are separate "+w);
            await shot("journal-"+w,1);
            var before=AtStage(journalCopy);
            click(journalCopy);await wait(45);
            Lab.Require(copied==transfer.Text&&Safe(copied)&&Math.Abs(before.Width-AtStage(journalCopy).Width)<1.1,
                "copy does not shift adjacent commands "+w);
            if(w==1220)await shot("journal-copied",1);
        }
        Lab.Require(copies==9&&plan.Count==0&&demo.answer=="","no automatic copy or device action");
        Lab.Log("PREVIEW "+copied);
    }
}
#endif
