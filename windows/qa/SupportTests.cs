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
    // Render CF_UNICODETEXT into a private OLE medium, never into WinSta0.
    static class TestMedium
    {
        [DllImport("kernel32.dll")]static extern UIntPtr GlobalSize(IntPtr hMem);
        [DllImport("kernel32.dll")]static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr hMem);
        [DllImport("ole32.dll")]static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);
        internal static void Verify(System.Windows.DataObject data,string expected,bool paragraphFixture=false)
        {
            Lab.Require(data.GetFormats(false).SequenceEqual(new[]{DataFormats.UnicodeText})&&
                data.GetText(TextDataFormat.UnicodeText)==expected,"one explicit Unicode format with exactly the preview text");
            var format=new System.Runtime.InteropServices.ComTypes.FORMATETC
            {
                cfFormat=13,dwAspect=System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
                lindex=-1,tymed=System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL
            };
            ((System.Runtime.InteropServices.ComTypes.IDataObject)data).GetData(ref format,out var medium);
            try
            {
                int bytes=checked((expected.Length+1)*2);
                Lab.Require(medium.tymed==format.tymed&&medium.unionmember!=IntPtr.Zero&&
                    GlobalSize(medium.unionmember).ToUInt64()>=(ulong)bytes,"Unicode medium and trailing NUL");
                var address=GlobalLock(medium.unionmember);
                Lab.Require(address!=IntPtr.Zero,"locked test medium");
                try
                {
                    var raw=new byte[bytes];
                    Marshal.Copy(address,raw,0,bytes);
                    Lab.Require(raw.SequenceEqual(System.Text.Encoding.Unicode.GetBytes(expected+"\0"))&&
                        Marshal.PtrToStringUni(address)==expected,"bytes and receiver agree exactly including supplementary pairs");
                }
                finally{GlobalUnlock(medium.unionmember);}
            }
            finally{ReleaseStgMedium(ref medium);}
            UnicodePaste.Verify(data,expected,paragraphFixture);
        }
    }

    async Task UnicodeCopy(Func<int,Task> wait,Action<ButtonBase> click)
    {
        const string privateMarker="QA_OWNER_729456";
        const string injected=privateMarker+@" C:\Users\Private\device "+ "001010000000037 +7 (000) 555-00-11";
        var delivered=new List<System.Windows.DataObject>();
        submitClipboard=delivered.Add;
        Navigate(Section.Journal);await wait(250);
        Record(injected,"error");
        foreach(var model in new[]{"iPhone18,1","iPad13,2"})
        {
            var target=new Firmware(model,injected,"27.4","24D5036h");
            foreach(var code in new[]{"locked","space","file-busy","timeout","unknown",injected})
            {
                var report=RememberProblem(SupportReport.Failure("read",target,new AdapterException(code,injected)));
                await wait(20);
                var preview=AutomationProperties.GetHelpText(journalCopy);
                Lab.Require(report.Text==preview&&new[]{privateMarker,"Private","001010000000037","555-00-11"}.All(x=>!preview.Contains(x)),
                    "only public reason text appears");
                int prior=delivered.Count;
                click(journalCopy);
                Lab.Require(delivered.Count==prior+1&&AutomationProperties.GetName(journalCopy)=="Скопировано","one click, one Unicode delivery");
                TestMedium.Verify(delivered[^1],preview);
            }
        }
        var unusual=string.Concat(Enumerable.Repeat("Пример — передача 📶 · e\u0308\r\n",2000));
        Lab.Require(TryCopy(unusual),"copy long synthetic report");
        TestMedium.Verify(delivered[^1],unusual,paragraphFixture:true);
        var ending=unusual+"Конец · 📶";
        Lab.Require(TryCopy(ending),"copy final non-BMP character after long paragraphs");
        TestMedium.Verify(delivered[^1],ending);
        Lab.Require(!TryCopy("публичная часть\0"+privateMarker)&&!TryCopy("")&&delivered.Count==14,
            "never report a successful partial transfer");
    }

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
        var internalError=AdapterClient.Failure(false,secret,-2146233082);
        var codeReport=SupportReport.Failure("hello",null,internalError).Text;
        Lab.Require(Safe(codeReport)&&codeReport.Contains("0x80131506")&&Safe(internalError.Message),"fixed worker exit code survives startup failure");
        var unknown=AdapterClient.Failure(false,secret,-7);
        Lab.Require(unknown.Code=="runtime"&&Safe(unknown.Message)&&AdapterClient.TestCode(secret)=="runtime","no arbitrary worker text or unknown code");
        Lab.Require(AdapterClient.Failure(true,"access",-2146233082).Code=="unknown","no optimistic error during a write");
        foreach(var (value,expectedCause,detail) in new[]{(5,"access","доступа"),(112,"space","места"),(39,"space","места"),
                                                (32,"file-busy","занят"),(33,"file-busy","занят")})
        {
            var e=new System.IO.IOException(secret,unchecked((int)0x80070000)+value);
            var code=Startup.ComponentCode(e);
            var mapped=AdapterClient.Failure(false,code,2);
            var summary=SupportReport.Failure("hello",null,mapped).Text;
            Lab.Require(expectedCause==code&&mapped.Code==expectedCause&&Safe(summary)&&Safe(mapped.Message)&&
                summary.Contains(detail)&&Startup.StartupMessage(e,false).Contains(mapped.Message)&&
                AdapterClient.Failure(true,code,2).Code=="unknown","private I/O category "+value);
        }
        Lab.Require(Startup.ComponentCode(new System.IO.IOException(secret,112))=="runtime","no low-word collision");
        var tempError=new PortablePath.TemporaryPathError();
        foreach(var root in new[]{@"C:\x;y",@"C:\;a\b",@"C:\a;\b",@"D:\root\;\local",@"D:\root;;name\local",@"D:\a;;b;\;next"})
        {
            var sample=root+@"\CarrierPrism\sub";
            Lab.Require(AdapterFiles.ExtractionDirectory(sample+@"\;")==sample&&
                        AdapterFiles.ExtractionDirectory(sample)==sample,"the complete, literal .NET extraction folder");
        }
        foreach(var bad in new[]{@"C:\first\;D:\other\;",@"C:\first;\\server\share\;",@"C:\first\;//server/path;",
            @"C:\first\;\\?\D:\other\;",@"C:\first;\/server\other\;",@"data\local;else\;",";dir;",@"C:\a;more:stream;"})
        {
            try { AdapterFiles.ExtractionDirectory(bad);Lab.Require(false,"refuse native search lists with multiple roots"); }
            catch(AdapterFiles.RedirectedPath){}
        }
        var tempCode=Startup.ComponentCode(tempError);
        var tempReply=AdapterClient.Failure(false,tempCode,2);
        var tempSummary=SupportReport.Failure("hello",null,tempReply).Text;
        Lab.Require(tempCode=="temp-path"&&tempReply.Code==tempCode&&AdapterClient.TestCode(tempCode)==tempCode&&
            tempReply.Message.Contains("TMP")&&tempReply.Message.Contains("TEMP")&&
            tempReply.Message.Contains("DOTNET_BUNDLE_EXTRACT_BASE_DIR")&&tempReply.Message.Contains("Data")&&
            Startup.StartupMessage(tempError,false).Contains(tempReply.Message)&&
            Safe(tempSummary)&&Safe(tempReply.Message)&&tempSummary.Contains("временн")&&
            AdapterClient.Failure(true,tempCode,2).Code=="unknown"&&AdapterClient.TestCode(tempCode+secret)=="runtime",
            "same private temporary-directory failure from the window and from a failed first call");
        foreach(var problem in new Exception[]{new AdapterFiles.RedirectedPath(),new UnauthorizedAccessException(secret)})
        {
            var code=Startup.ComponentCode(problem);
            var safe=AdapterClient.Failure(false,code,2);
            var hint=Startup.StartupMessage(problem,false);
            Lab.Require(Safe(hint)&&Safe(safe.Message)&&hint.Contains(safe.Message)&&
                        safe.Message.Contains("временн")&&safe.Message.Contains("Data")&&
                        (code=="redirect"?safe.Message.Contains("ссыл"):safe.Message.Contains("запис")),
                        "same useful action for process and worker "+code);
        }
        Lab.Require(SupportReport.Unconfirmed("bind",target,"version",false).Text.Contains("Версия или имя профиля отличается"),"safe summary for version mismatch");
        var ios=SupportReport.Session(target).Text;
        var ipad=SupportReport.Session(pad).Text;
        Lab.Require(Safe(ios)&&Safe(ipad)&&ios.Contains("iPhone 17 Pro · iOS 27.4 beta 1 (24D5036h)")&&
            ipad.Contains("iPad Air 4 · iPadOS 27.4 beta 1 (24D5036h)"),"only public iPhone and iPad labels and builds");
        foreach(var code in new[]{"PasscodeRequiredError","PasswordRequiredError","locked"})
            Lab.Require(SupportReport.Failure("read",null,new AdapterException(code,secret)).NeedsUnlock,"device unlock needed");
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
        sheet.Dismiss();
        Lab.Require(AppleService.Decode(1)==AppleService.State.Stopped&&AppleService.Decode(4)==AppleService.State.Running&&
            AppleService.Decode(99)==AppleService.State.Unknown,"service state cannot imply a phone connection");
        Lab.Require(Enum.GetValues<AppleService.State>().All(s=>AppleService.Explain(s).Detail.Length>20),"all Windows service states have guidance");
        int readsBeforeCheck=demo.reads;
        DeviceDetails();await wait(230);
        Lab.Require(sheet.Active&&!Connected&&demo.reads==readsBeforeCheck&&RenderedItems<TextBlock>(sheet).Any(t=>t.Text=="Apple Mobile Device Service"),
            "USB help opens independently without sending a command");
        await shot("usb-help",1);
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
        resize(1050,740);
        for(int i=0;i<950;i++)Record($"Событие {i:D4}");
        await wait(400);
        Lab.Require(logView.ScrollableHeight>500&&logView.ScrollableHeight-logView.VerticalOffset<=3,"live journal at end");
        resize(850,625);await wait(300);
        Lab.Require(logView.ScrollableHeight-logView.VerticalOffset<=3,"tail follows a smaller viewport");
        logView.ScrollToVerticalOffset(logView.ScrollableHeight*0.68);await wait(200);
        Lab.Require(!followLog&&toLatest.IsEnabled,"leaving the tail pauses follow");
        int anchor=visible.FindIndex(e=>e.Text=="Событие 0720");
        var firstLine=(FrameworkElement)logLines.Children[anchor];
        var y=firstLine.TranslatePoint(new Point(),logView).Y;
        for(int i=950;i<1220;i++)Record($"Событие {i:D4}");
        await wait(400);
        Lab.Require(visible.Count<=LogViewLimit&&logLines.Children.Count==visible.Count&&
            !followLog&&Math.Abs(firstLine.TranslatePoint(new Point(),logView).Y-y)<2,"bounded journal keeps reader anchor through multiple trims");
        click(toLatest);Record("Новая запись");await wait(200);
        Lab.Require(followLog&&logView.ScrollableHeight-logView.VerticalOffset<=3,"resume tail during append");
        findLog.Text="Событие 0146";await wait(250);
        Lab.Require(visible.Count==1&&visible[0].Text=="Событие 0146","search includes earlier rows in the session buffer");
        for(int i=1220;i<1850;i++)Record($"Событие {i:D4}");
        await wait(150);
        Lab.Require(visible.Count==0&&logLines.Children.Count==0&&recent.Count<=1600,"filtered evicted rows removed");
    }
}
#endif
