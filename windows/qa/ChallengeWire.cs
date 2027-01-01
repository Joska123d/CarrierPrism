#if QA
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class Demo
{
    internal UpdatePlan? planSample;
    internal TaskCompletionSource<bool>? previewGate;
    internal Notification? testPrompt;
    internal DeviceResult? earlyReceipt;
    internal async Task<DeviceResult> PromptDemo(IProgress<Notification> progress)
    {
        answer="";
        if(earlyReceipt!=null)return earlyReceipt;
        progress.Report(testPrompt!);
        for(int i=0;i<320 && answer=="";i++)await Task.Delay(25);
        if(answer!="no")throw new Exception("Test never grants a write");
        return new DeviceResult("cancelled","Отменено");
    }
}

internal sealed partial class ShellWindow
{
    void CheckUpdateStorage(bool required,string action,bool decision=false)
    {
        var notices=RenderedItems<TextBlock>(sheet).Where(x=>x.IsVisible&&
            x.Text.Contains("CarrierPrism")&&x.Text.Contains("Data")&&x.Text.Contains("отката")).ToArray();
        Lab.Require(notices.Length==(required?1:0),"recovery format guidance scoped to "+action);
        if(!required)return;
        var notice=notices.Single();
        Lab.Require(decision?notice.Text.Contains("кабель"):
            notice.Text.Contains("8.10.0")&&notice.Text.Contains("8.9.0")&&
            notice.Text.Contains("повреждёнными")&&notice.Text.Contains("не заменяйте Data"),
            "preserve rollback data and cable state "+action);
        if(decision)return;
        var viewport=AtStage(RenderedItems<ScrollViewer>(sheet).First());
        var actual=AtStage(notice);
        Lab.Require(actual.Height>0&&actual.Top>=viewport.Top-1&&actual.Bottom<=viewport.Bottom+1&&
            actual.Left>=viewport.Left-1&&actual.Right<=viewport.Right+1,
            "recovery format guidance readable before scrolling "+action);
    }

    async Task CheckVirtualUpdate(Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        resize(930,740);Navigate(Section.Recovery);await pause(110);
        Lab.Require(CanChange && connected?.Target?.Build=="24C69" && connected.Lines.Count==2 &&
            connected.Lines.Values.All(l=>l.Now=="MobiCom_mn 73.0"),"two old packages in new OS");
        foreach(var (method,approve,suffix) in new[]{("updates",false,"decline"),("updates",true,"apply"),("rollback",true,"undo")})
        {
            theme(method=="updates"?"dark":"light",false,false);
            await Prepare(method);await pause(140);
            Lab.Log("Offer "+sheet.Title+" · "+strip.Message);
            var boxes=RenderedItems<CheckBox>(sheet).ToArray();
            await shot(suffix+"-pick",1);
            CheckUpdateStorage(method=="updates",suffix+" plan");
            Lab.Require(boxes.Length==(method=="updates"?2:1)&&boxes.All(x=>x.IsChecked==false),
                "explicit choice, matching lines "+suffix);
            boxes.Single(x=>System.Windows.Automation.AutomationProperties.GetName(x).Contains("SIM 2")).IsChecked=true;
            sheet.ChooseForLab();
            await wait(()=>sheet.Active,26000);await pause(120);
            await shot(suffix+"-verify",1);
            CheckUpdateStorage(method=="updates",suffix+" confirmation",true);
            Lab.Require(sheet.Critical,"confirmation for "+suffix+" · "+sheet.Title);
            if(approve)sheet.ChooseForLab();else sheet.Dismiss();
            await wait(()=>!busy&&decision==""&&connected!=null||sheet.Active&&!sheet.Critical,33000);
            await pause(290);
            Lab.Log("After "+suffix+" · "+strip.Message+" · "+sheet.Title);
            await shot(suffix+"-result",1);
            if(sheet.Active)sheet.Dismiss();
            Lab.Require(CanChange && connected?.Lines["kOne"].Now=="MobiCom_mn 73.0" &&
                connected.Lines["kTwo"].Now=="MobiCom_mn "+(suffix=="apply"?"74.0":"73.0"),"read both lines "+suffix);
            if(approve)Lab.Require(connected!.Observation is {Matched:true},"independent observation "+suffix);
            await pause(125);
            var before=connected;
            await InspectReturns();
            await pause(100);
            Lab.Require(sheet.Active&&!sheet.Critical&&sheet.Title=="Файлы для возврата"&&ReferenceEquals(connected,before),
                "read-only check after "+suffix+" "+strip.Message);
            string[] contents=RenderedItems<TextBlock>(sheet).Select(x=>x.Text).ToArray();
            var points=contents.Where(x=>x.Contains("файлы совпадают с записью")).ToArray();
            Lab.Log("points "+suffix+" · "+string.Join(" / ",points));
            await shot(suffix+"-copies",1);
            Lab.Require(suffix=="decline"?points.Length==0:points.Length==1&&points.Single().StartsWith("MobiCom_mn 73.0"),
                "committed point follows only updated line "+suffix);
            Lab.Require(contents.Count(x=>x.StartsWith("Цели различаются."))==(suffix=="apply"?1:0)&&
                contents.Count(x=>x.StartsWith("Название и версия точки"))==(suffix=="undo"?1:0),
                "observed names and file identity explained separately "+suffix);
            sheet.Dismiss();await pause(140);
        }
    }

    async Task CheckProposals(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var view=connected!;
        var first=new UpdateCandidate("kOne",view.Lines["kOne"].Now,"Tele2_ru 74.0",false,["Изменилась версия профиля"]);
        var second=new UpdateCandidate("kTwo",view.Lines["kTwo"].Now,"MegaFon_ru 74.0",false,[]);
        UpdatePlan pair=new(new string('f',36),"updates",[first,second],[],[]);
        var noUpdates=pair with{Ticket="",Choices=[]};
        var malformed=new[]{
            pair with{Choices=[first,first]},pair with{Choices=[null!]},
            pair with{Choices=[first with{Current=second.Current}]},pair with{Choices=[first with{Slot="kThree"}]},
            pair with{Ticket=""},noUpdates with{Ticket=pair.Ticket},pair with{Action="rollback"},
            pair with{Choices=[first with{Changes=null!}]},pair with{Choices=[first with{Changes=[null!]}]},
            pair with{Choices=[first with{Proposed="Tele2_ru 0.0"}]},pair with{Notes=null!},pair with{Blockers=[null!]},
            pair with{Choices=[first with{Proposed="MTN_cy 74.0"}]},pair with{Choices=[first with{Resume=true}]},
            pair with{Choices=[first with{Proposed="Tele2_ru 73.0.0"}]},pair with{Choices=[first with{Proposed="Tele2_ru 72.9"}]},
            pair with{Choices=[first with{Proposed="Tele2_ru 73"}]},pair with{Choices=[first with{Proposed=first.Current}]},
            pair with{Choices=[first with{Proposed="bad\nname 74.0"}]},pair with{Choices=null!}};
        theme("dark",false,false);resize(554,624);Navigate(Section.Recovery);
        foreach(var name in new[]{"updates","rollback"})
        {
            fake.planSample=pair with{Action=name};
            var gate=fake.previewGate=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var checking=Prepare(name);
            await wait(90);
            var button=RenderedItems<ActionButton>(strip).SingleOrDefault(b=>b.IsVisible&&b.IsEnabled&&
                System.Windows.Automation.AutomationProperties.GetName(b)=="Отменить");
            Lab.Require(busy&&!writing&&activeCancel is not null&&button!=null,"stop available while preparing "+name);
            if(name=="updates")await shot("preview-cancel",1);
            button!.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,button));
            Lab.Require(activeCancel is {IsCancellationRequested:true}&&!button.IsEnabled,"acknowledge stop "+name);
            gate.SetResult(true); // the worker reply may already be in the pipe
            await checking.WaitAsync(TimeSpan.FromSeconds(4));await wait(80);
            fake.previewGate=null;
            Lab.Require(!sheet.Active&&CanChange&&fake.answer==""&&strip.Message.Contains("отмен",StringComparison.OrdinalIgnoreCase),
                "late "+name+" discarded without changing device or showing actions");
        }
        // A desktop user can read another section while an inventory request
        // is in flight, then return before the worker replies.
        foreach(var (name,back) in new[]{("updates",false),("rollback",true),("return_files",true)})
        {
            fake.planSample=pair with{Action=name};
            fake.returnSample=new(new(){["kOne"]=new(new("missing"),new("unchecked"),new("absent")),
                ["kTwo"]=new(new("missing"),new("unchecked"),new("absent"))});
            var gate=fake.previewGate=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var checking=name=="return_files"?InspectReturns():Prepare(name);
            await wait(60);
            Lab.Require(busy&&!writing&&activeCancel!=null,"preview started "+name);
            Navigate(Section.Settings);await wait(45);
            if(back)Navigate(Section.Recovery);
            gate.SetResult(true);await checking.WaitAsync(TimeSpan.FromSeconds(4));await wait(75);
            fake.previewGate=null;
            Lab.Require(!sheet.Active&&CanChange&&fake.answer==""&&ReferenceEquals(view,connected)&&
                strip.Message.Contains("отмен",StringComparison.OrdinalIgnoreCase),
                "leaving recovery dismisses its late preview without losing USB session "+name);
            if(!back)Navigate(Section.Recovery);
        }
        foreach(var bad in malformed)
        {
            connected=view;PaintConnection();RenderRecovery();UpdateAccess();
            fake.planSample=bad;
            await Prepare("updates");await wait(55);
            Lab.Require(sheet.Active && !RenderedItems<CheckBox>(sheet).Any() &&
                lastError.Contains("План не совпал") && fake.answer=="","invalid offer refused before selection");
            Lab.Require(!CanChange&&!Connected&&CurrentSnapshot()==null&&plan.Count==0&&
                repairs.Values.All(b=>!b.IsEnabled)&&!checkReturns.IsEnabled&&
                deviceStatus.Text!="Подключён"&&chosenLines.Count==0,
                "broken offer must retire the old device and all actions until USB reread");
            sheet.Dismiss();await wait(55);
        }
        connected=view;PaintConnection();RenderRecovery();UpdateAccess();
        fake.planSample=pair with{Action="rollback",Choices=[first with{Current="Test 70.0"}]};
        plan["kOne"]="discard-this-selection";
        await Prepare("rollback");await wait(55);
        Lab.Require(!CanChange&&!Connected&&CurrentSnapshot()==null&&plan.Count==0&&
            fake.answer==""&&sheet.Active,"unconfirmed rollback offer clears staged choices");
        sheet.Dismiss();await wait(70);
        connected=view;PaintConnection();AcceptProfiles(view);RenderRecovery();UpdateAccess();
        Lab.Require(CanChange&&checkReturns.IsEnabled&&plan.Count==0,"fresh read starts without a phantom plan");
        foreach(var valid in new[]{pair,noUpdates,pair with{Choices=[first with{Proposed="Tele2_ru 73.0.1"}]},
            pair with{Action="rollback",Choices=[second with{Proposed="MobiCom_mn 72.0",Resume=true}]}})
        {
            fake.planSample=valid;
            await Prepare(valid.Action);await wait(120);
            var choices=RenderedItems<CheckBox>(sheet).ToArray();
            Lab.Require(sheet.Active&&choices.Length==valid.Choices.Length&&choices.All(c=>c.IsChecked!=true),
                "valid options, explicit selection "+valid.Choices.Length);
            for(int i=0;i<choices.Length;i++)
            {
                var name=System.Windows.Automation.AutomationProperties.GetName(choices[i]);
                var item=valid.Choices[i];
                var heading=item.Slot=="kOne"?"SIM 1 · t2":"SIM 2 · МегаФон";
                Lab.Log("Accessible choice "+name+" · fixture source "+view.Lines[item.Slot].Operator);
                Lab.Require(name==heading+", "+item.Current+" → "+item.Proposed,
                    "accessible proposal "+item.Slot);
            }
            await shot("options-"+valid.Action+"-"+choices.Length,1);
            CheckUpdateStorage(valid.Action=="updates"&&choices.Length>0,valid.Action+" "+choices.Length);
            ActionButton? detached=null;
            if(choices.Length>0)
            {
                choices[0].IsChecked=true;
                detached=RenderedItems<ActionButton>(sheet).Single(b=>
                    System.Windows.Automation.AutomationProperties.GetName(b)=="Проверить выбор");
                Lab.Require(detached.IsEnabled,"choice active on current preview");
            }
            sheet.Dismiss();await wait(55);
            if(detached!=null)
            {
                detached.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,detached));
                Lab.Require(!busy&&!sheet.Active&&fake.answer==""&&ReferenceEquals(view,connected),"old preview cannot start an operation");
            }
        }
    }

    async Task CheckRollbackNotice(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ActionButton> click)
    {
        int serial=0;
        var priorLanguage=Locale.English?"en":"ru";
        foreach(string variant in new[]{"fresh","mixed","resume","other","compact","compactEn","mixedEn","resumeEn"})
        {
            bool compact=variant is "compact" or "compactEn" or "mixedEn" or "resumeEn";
            bool en=variant is "compactEn" or "mixedEn" or "resumeEn";
            Locale.SetLanguage(en?"en":"ru");
            Navigate(Section.Recovery);theme(variant is "mixed" or "compactEn"?"dark":"light",false,false);
            resize(compact?430:variant=="mixed"?520:995,compact?545:variant=="mixed"?584:790);
            var one=new UpdateCandidate("kOne",connected!.Lines["kOne"].Now,"MTN_cy 72.0",variant is "mixed" or "resume" or "mixedEn" or "resumeEn",[]);
            var two=new UpdateCandidate("kTwo",connected!.Lines["kTwo"].Now,"MTN_cy 72.0",variant is "resume" or "resumeEn",[]);
            fake.planSample=new(new string('e',36),"rollback",[one,two],[],[]);
            string a=$"SIM 1 · {one.Current} → {one.Proposed}";
            string b=$"SIM 2 · {two.Current} → {two.Proposed}";
            string message=variant=="other"?a+"\n"+b+" · предупреждение":a+"\n"+b;
            fake.testPrompt=new(){Type="confirm",Id=7,KindName="ROLLBACK",Nonce=(++serial).ToString("x36"),
                Targets=new(){["kOne"]=["MTN_cy","72.0"],["kTwo"]=["MTN_cy","72.0"]},
                Summary=message+"\n⚠ Важное условие",Details=message};
            fake.answer="";await Prepare("rollback");await pause(110);
            foreach(var box in RenderedItems<CheckBox>(sheet))box.IsChecked=true;
            sheet.ChooseForLab();await wait(()=>sheet.Critical,5200);await pause(145);
            var visible=RenderedItems<TextBlock>(sheet).Where(x=>x.Visibility==System.Windows.Visibility.Visible).Select(x=>x.Text).ToArray();
            await shot("notice-"+variant,1);
            string restart=en?"may restart twice":"две перезагрузки";
            string resumed=en?"Reset already confirmed":"Сброс уже подтверждён";
            Lab.Require(en?visible.Any(t=>variant=="resumeEn"?t.Contains(resumed):
                t.Contains(restart)&&t.Contains("SIM 1")!=(variant=="mixedEn")&&t.Contains("SIM 2")&&!t.Any(ch=>ch is >= 'А' and <= 'я')):
                variant=="resume"?visible.Any(t=>t.Contains("Сброс уже подтверждён")):
                visible.Any(t=>t.Contains("две перезагрузки")&&t.Contains(variant=="mixed"?"для SIM 2,":"для SIM 1 и SIM 2,")),
                "reboot stage scoped to exact lines "+variant);
            var warning=RenderedItems<TextBlock>(sheet).Single(t=>t.Text.Contains(restart)||t.Text.Contains(resumed));
            var viewer=RenderedItems<ScrollViewer>(sheet).First();
            var actual=warning.TransformToAncestor(stage).TransformBounds(new System.Windows.Rect(warning.RenderSize));
            Lab.Require(actual.Height>0 && actual.Bottom<=AtStage(viewer).Bottom+1 && actual.Top>=AtStage(viewer).Top-1,
                "reboot instructions readable before scrolling "+variant);
            var risk=RenderedItems<Border>(sheet).Single(b=>b.Name=="DeviceRisk"&&b.IsVisible);
            var view=AtStage(viewer);var riskBounds=AtStage(risk);
            Lab.Require(visible.Contains(RiskTitle)&&visible.Contains(RiskText)&&
                riskBounds.Top>=view.Top-1&&riskBounds.Bottom<=view.Bottom+1&&
                riskBounds.Left>=view.Left-1&&riskBounds.Right<=view.Right+1,
                "disclaimer and actual next step both fit "+variant);
            var profiles=RenderedItems<TextBlock>(sheet).Where(t=>t.IsVisible&&t.Text.Contains("→")&&t.Text.EndsWith("MTN_cy 72.0")).ToArray();
            Lab.Require(profiles.Length==2&&profiles.All(t=>AtStage(t).Top>=view.Top-1&&AtStage(t).Bottom<=view.Bottom+1),
                "both SIM targets fit on first view "+variant);
            if(en)
            {
                sheet.Dismiss();await wait(()=>!busy&&decision==""&&connected!=null,5000);
                await pause(140);if(sheet.Active)sheet.Dismiss();
                continue;
            }
            Lab.Require(!visible.Any(t=>t.Contains(a))&&visible.Any(t=>t.Contains("Важное условие")) &&
                visible.Any(t=>t.Contains(b))==(variant=="other"),"suppress only exact plan duplicates "+variant);
            var more=RenderedItems<ActionButton>(sheet).Single(b=>
                System.Windows.Automation.AutomationProperties.GetName(b)=="Подробности проверки");
            click(more);await pause(150);
            Lab.Require(RenderedItems<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text==message),"full details still available");
            click(more);await pause(150);
            Lab.Require(!RenderedItems<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text==message),"details collapse");
            sheet.Dismiss();await wait(()=>!busy&&decision==""&&connected!=null,5000);
            await pause(140);if(sheet.Active)sheet.Dismiss();
        }
        Locale.SetLanguage(priorLanguage);
    }

    async Task PairNotices(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int serial=0;
        var row=profiles.Model.Rows.Single(r=>r.Name=="MobiCom_mn"&&r.Version=="73.0");
        foreach(var (name,a,b) in new[]{("same","Не указан","Не указан"),
            ("different","service.a.example","service.b.example"),("mixed","Не указан","service.b.example")})
        {
            theme(name=="mixed"?"dark":"light",false,false);
            resize(name=="mixed"?520:1200,name=="mixed"?570:810);
            await pause(120);
            plan.Clear();plan.Add("kOne",row.Key);plan.Add("kTwo",row.Key);
            fake.testPrompt=new(){Type="confirm",Id=7,KindName="INSTALL",Nonce=(++serial).ToString("x36"),
                Targets=new(){["kTwo"]=[row.Name,row.Version],["kOne"]=[row.Name,row.Version]},
                Servers=new(){["kTwo"]=b,["kOne"]=a},Summary="⚠ Сохраните данные для возврата."};
            fake.answer="";ReviewPlan();await pause(140);
            if(name=="same")await shot("before-confirm",1);
            sheet.ChooseForLab();await wait(()=>sheet.Critical,5000);await pause(140);
            string[] labels=RenderedItems<TextBlock>(sheet).Select(x=>x.Text).ToArray();
            await shot(name,1);
            Lab.Require(labels.Count(x=>x.EndsWith(Handbook.Server))==(a==b?1:2),"one notice per distinct value "+name);
            Lab.Require(labels.Count(x=>x==a)==1 && labels.Count(x=>x==b)==1 &&
                labels.Any(x=>x.Contains("Сохраните данные")),"values and warning preserved "+name);
            string[] headers=labels.Where(x=>x.EndsWith(Handbook.Server)).ToArray();
            Lab.Require(headers[0].StartsWith("SIM 1")&&headers[^1].Contains("SIM 2"),"ordered labels "+name);
            sheet.Dismiss();await wait(()=>!busy&&decision==""&&connected!=null,5000);
            await pause(160);if(sheet.Active)sheet.Dismiss();
        }
    }

    async Task CheckIntent(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot)
    {
        int serial=0;
        Notification Prompt(string kind,string slot="kOne",string name="MobiCom_mn",string version="73.0")=>
            new(){Type="confirm",Id=45,Nonce=(++serial).ToString("x36"),KindName=kind,
                  Targets=new(){[slot]=[name,version]}};
        var device=connected!;
        DeviceIntent Bind()=>new(device,"INSTALL",new(){["kOne"]="MobiCom_mn 73.0"});
        var receipt=new DeviceResult("reported","Сверка",new string('b',36));
        var claim=Bind();
        var mismatch=new DeviceResult("unconfirmed","Профиль отличается",ProfileMismatch:true);
        Lab.Require(!claim.Accepts(mismatch),"no profile mismatch on unconfirmed prompt");
        var request=Prompt("INSTALL");
        Lab.Require(!claim.Accepts(receipt)&&claim.Begin("bind",device,request)&&!claim.Accepts(receipt)&&
            claim.Resolve("bind",device,request,true)&&claim.Accepts(receipt),"only explicit consent permits verification");
        Lab.Require(claim.Accepts(receipt with{ReceiptIssue=true})&&
            !claim.Accepts(receipt with{ReceiptIssue=true,Token=""})&&
            !claim.Accepts(new("unchanged","Test",ReceiptIssue:true)),
            "a receipt warning preserves but cannot replace a one-use ticket");
        Lab.Require(!claim.Accepts(mismatch)&&!claim.Accepts(receipt with{ProfileMismatch=true})&&
            !claim.Accepts(receipt with{TrustDenied=true})&&!claim.Accepts(receipt with{LocalIssue=true})&&
            !claim.Accepts(receipt with{Status="verified"})&&!claim.Accepts(receipt with{Token="invalid"})&&
            !claim.Accepts(receipt with{Message=null!})&&!claim.Accepts(receipt with{ReturnIssue=true}),
            "receipt flags cannot contradict the transfer status");
        request=Prompt("RETRY");
        Lab.Require(claim.Begin("bind",device,request)&&!claim.Accepts(receipt)&&
            !claim.Resolve("bind",device,request,false)&&!claim.Accepts(receipt)&&
            claim.Accepts(new("cancelled","Отмена")),"refusal of retry does not admit a receipt");
        bool Wrong(Notification msg)=>!Bind().Begin("bind",device,msg);
        Lab.Require(Wrong(Prompt("RESET")) && Wrong(Prompt("RETRY")) && Wrong(Prompt("RESTORE")) &&
             Wrong(Prompt("FOREIGN")) && Wrong(Prompt("UPDATE")) && Wrong(Prompt("INSTALL","kTwo")) &&
             Wrong(Prompt("INSTALL",name:"MTN_cy"))&&Wrong(Prompt("INSTALL",version:"74.0")),
             "reject unrelated command, extra SIM, name and version");
        var seen=Bind();
        var message=Prompt("INSTALL");
        Lab.Require(seen.Begin("bind",device,message)&&seen.Resolve("bind",device,message,true)&&
            seen.Begin("bind",device,Prompt("RETRY")),"confirmed install can offer an identical retry");
        Lab.Require(!Bind().Begin("bind",device with{Handle="changed"},Prompt("INSTALL")),"changed device");
        seen=Bind();
        Lab.Require(seen.Begin("bind",device,message)&&!seen.Resolve("bind",device with{Handle="changed"},message,true),
            "refuse changed device after opening prompt");
        seen=Bind();
        Lab.Require(seen.Begin("bind",device,message)&&!seen.Resolve("bind",device,message,false)&&
            !seen.Begin("bind",device,Prompt("INSTALL")),"refusal is terminal");
        seen=Bind();
        Lab.Require(seen.Begin("bind",device,message)&&seen.Resolve("bind",device,message,true)&&
            !seen.Begin("bind",device,message),"no repeated approval");
        var foreign=device with{Lines=new(device.Lines){["kOne"]=device.Lines["kOne"] with{Mcc="310"}}};
        var abroad=new DeviceIntent(foreign,"RESTORE",new(){["kOne"]=null,["kTwo"]=null});
        var warning=Prompt("FOREIGN");
        Lab.Require(abroad.Begin("restore",foreign,warning)&&abroad.Resolve("restore",foreign,warning,true)&&
             abroad.Begin("restore",foreign,message=Prompt("RESTORE"))&&abroad.Resolve("restore",foreign,message,true)&&
             !abroad.Begin("restore",foreign,Prompt("RETRY","kTwo")),"foreign, restore, swapped retry");
        // A numeric tie is sufficient for display, not for a restore prompt.
        bool CanRestore(string desired,bool tablet=false,string carrier="Tele2_ru",string original="73.0")
        {
            var line=device.Lines["kOne"] with{Mcc="250",Profile="MobiCom_mn",Version="74.5.1",
                Identified=true,Usable=true,HistoryState="",BaselineState="saved",Original="Tele2_ru "+original};
            var sample=device with{Target=new Firmware(tablet?"iPad13,2":"iPhone18,1",tablet?"J308AP":"V53AP","27.3","24C69"),
                Lines=new(){["kOne"]=line}};
            var restore=new DeviceIntent(sample,"RESTORE",new(){["kOne"]=null});
            var proposal=Prompt("RESTORE",name:carrier,version:desired);
            return ConfirmationCheck.Complete(proposal)&&restore.Begin("restore",sample,proposal)&&
                   restore.Resolve("restore",sample,proposal,true);
        }
        Lab.Require(CanRestore("73.0")&&CanRestore("73.0.1")&&CanRestore("73.0",true)&&
            !CanRestore("73.0.1",true)&&!CanRestore("73.0.0")&&!CanRestore("73.0",original:"73.0.0")&&
            !CanRestore("073.00")&&!CanRestore("73.0",carrier:"tele2_ru")&&!CanRestore("74.0",carrier:"MTN_cy"),
            "restore consent requires exact text or a strictly newer version of the saved iPhone carrier");
        var reset=new DeviceIntent(device,"RESET",new(){["kOne"]=null});
        Lab.Require(reset.Begin("reset",device,message=Prompt("RESET")) && reset.Resolve("reset",device,message,true) &&
            !reset.Begin("reset",device,Prompt("RETRY")),"reset cannot send retry");
        foreach(var action in new[]{"ROLLBACK","UPDATE"})
        {
            var change=new DeviceIntent(device,action,new(){["kOne"]="MobiCom_mn 73.0",["kTwo"]="MTN_cy 73.0"});
            Lab.Require(!change.Begin("apply",device,Prompt(action)),action+" missing selected line");
            change=new DeviceIntent(device,action,new(){["kOne"]="MobiCom_mn 73.0"});
            Lab.Require(change.Begin("apply",device,message=Prompt(action))&&change.Resolve("apply",device,message,true)&&
                 !change.Begin("apply",device,Prompt("RETRY",name:"MTN_cy")),action+" changed package on retry");
        }
        // Exercise the real confirmation sheet with a refusal-only adapter.
        // No simulated success or post-reset text may stand in for the warning.
        if(!ReferenceEquals(bridge,fake))throw new InvalidOperationException("RESET preview requires Demo");
        var priorSection=current;
        var priorLanguage=Locale.English?"en":"ru";
        Navigate(Section.Recovery);
        try
        {
            foreach(var language in new[]{"ru","en"})
            {
                bool english=language=="en";
                Locale.SetLanguage(language);
                await pause(160);
                foreach(var (example,targetName,targetVersion,pendingSlot) in new[]{
                    ("known","Tele2_ru","73.0",""),("unknown","","",""),("zero","Tele2_ru","0",""),
                    ("pending","Tele2_ru","73.0","kOne"),("other","Tele2_ru","73.0","kTwo"),("combined","","","kOne")})
                {
                    var tag=language+" "+example;
                    connected=device with{Lines=device.Lines.ToDictionary(pair=>pair.Key,
                        pair=>pair.Value with{HistoryState=pair.Key==pendingSlot?"pending":""})};
                    var preview=Prompt("RESET",name:targetName,version:targetVersion);
                    fake.testPrompt=preview;
                    fake.answer="";
                    int reads=fake.reads;
                    var intent=new DeviceIntent(connected!,"RESET",new(){["kOne"]=null});
                    var pending=Run<DeviceResult>("reset","Проверяем сброс привязок",
                        new{handle=connected!.Handle,slots=new[]{"kOne"}},intent:intent);
                    try
                    {
                        await wait(()=>sheet.Critical||pending.IsCompleted||fake.answer!="",5500);
                        await pause(190);
                        Lab.Require(sheet.Active&&sheet.Critical&&decision==preview.Nonce&&fake.answer==""&&
                            sheet.Title==(english?"Reset assignments?":"Сбросить привязки?"),"RESET awaits a decision "+tag);
                        var labels=RenderedItems<TextBlock>(sheet).Select(x=>x.Text).ToArray();
                        var warnings=labels.Where(t=>t.Contains("AirLift")).ToArray();
                        Lab.Require(warnings.Length==1&&warnings[0]==(english?
                            "An IPCC reset does not prove AirLift removal. Cancel if you only want to remove the old rule.":
                            "Сброс IPCC не доказывает снятие AirLift. Если нужна только отмена старого правила, отмените запрос."),
                            "RESET explains the separate rule and advises cancellation before sending "+tag);
                        Lab.Require(labels.Any(t=>t.Contains(english?"Your eSIM will stay on the device.":"Сама eSIM сохранится."))&&
                            labels.Any(t=>t.Contains("SIM 1"))&&!labels.Any(t=>t.Contains("SIM 2")),
                            "RESET preserves eSIM and shows only the intended line "+tag);
                        bool Shown(string ru,string en)=>labels.Any(t=>t.Contains(english?en:ru,StringComparison.Ordinal));
                        Lab.Require(Shown("Точное совпадение после сброса подтвердить не получится.",
                            "An exact match cannot be verified after reset.")==(targetVersion is "" or "0"),
                            "RESET warns only for an unverifiable target "+tag);
                        Lab.Require(Shown("Предыдущая операция не подтверждена.","The previous operation is unconfirmed.")==
                            (pendingSlot=="kOne"),"RESET pending warning is scoped to the selected line "+tag);
                        Lab.Require(Shown("Штатный профиль не определён","Stock profile not identified")==(targetName=="")&&
                            Shown("Версия неизвестна","Version unknown")==(targetVersion=="0")&&
                            !labels.Any(t=>t.Contains("Tele2_ru 0")),"RESET distinguishes unknown name and version "+tag);
                        if(example=="known")await shot("reset-warning-"+language,1);
                    }
                    finally
                    {
                        if(sheet.Critical)sheet.Dismiss();
                    }
                    var refused=await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    Lab.Require(refused?.Status=="cancelled"&&fake.answer=="no"&&!busy&&!writing&&decision==""&&
                        !sheet.Active&&fake.reads==reads,"dismiss RESET without transfer or extra read "+tag);
                    await pause(150);
                }
            }
        }
        finally
        {
            fake.testPrompt=null;
            connected=device;
            Locale.SetLanguage(priorLanguage);
            Navigate(priorSection);
        }
        await pause(180);
        var row=profiles.Model.Rows.Single(r=>r.Name=="MobiCom_mn"&&r.Version=="73.0");
        async Task Plan(Notification next)
        {
            fake.testPrompt=next;fake.answer="";
            plan.Clear();plan.Add("kOne",row.Key);ReviewPlan();
            await pause(120);sheet.ChooseForLab();
            await wait(()=>sheet.Critical||fake.answer!="",5500);
        }
        await Plan(Prompt("INSTALL"));
        Lab.Require(sheet.Critical&&sheet.Title=="Установить профили?","valid install challenge");
        await shot("accepted-plan",1);
        Lab.Require(!RenderedItems<TextBlock>(sheet).Any(t=>t.Text.Contains("AirLift")),
            "an install challenge cannot show a RESET warning");
        sheet.Dismiss();
        await wait(()=>!busy&&decision==""&&connected!=null,5000);
        await pause(200);
        if(sheet.Active)sheet.Dismiss();
        await Plan(Prompt("INSTALL","kTwo"));
        Lab.Require(!sheet.Critical&&fake.answer=="no","different SIM denied without showing accept");
        await wait(()=>!busy,5000);
        await pause(250);
        Lab.Require(lastError.Contains("не совпал")&&!sheet.Critical,"clear message for mismatch");
        await shot("refused-plan",1);
        if(sheet.Active)sheet.Dismiss();
        await pause(150);
        Lab.Require(connected==null&&adapterUncertain&&!CanChange&&chosenLines.Count==0&&plan.Count==0,
            "mismatch invalidates the device and pending choices");
        int beforeRefresh=fake.reads;
        await RefreshExplicit();
        Lab.Require(fake.reads==beforeRefresh+1&&connected!=null&&!adapterUncertain&&CanChange,
            "fresh explicit device read is required before testing a new receipt");
        fake.earlyReceipt=new("reported","Сверка",new string('a',36));
        var noConsent=new DeviceIntent(connected!,"INSTALL",new(){["kOne"]="MobiCom_mn 73.0"});
        var early=await Run<DeviceResult>("bind","Проверка результата",new{},intent:noConsent);
        Lab.Require(early==null&&adapterUncertain&&fake.answer==""&&lastError.Contains("подтвержден")&&
            fake.reads==beforeRefresh+1&&!CanChange,
            "receipt before consent cannot trigger a follow-up read");
    }
    static int ReplayFrames(string folder,string name,string family,Action<string> receive)
    {
        string prefix="CS_QA_"+family+"_";
        using var input=new FileStream(Path.Combine(folder,name),FileMode.Open,FileAccess.Read,FileShare.Read);
        var digest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(input));
        Lab.Require(digest==Environment.GetEnvironmentVariable(prefix+"HASH"),"exact "+family+" fixture");
        input.Position=0;
        using var reader=new StreamReader(input,new UTF8Encoding(false,true),detectEncodingFromByteOrderMarks:false);
        int accepted=0;
        while(reader.ReadLine() is {} sample)
        {
            if(accepted==0&&sample.StartsWith('\uFEFF'))sample=sample[1..];
            receive(sample);
            ++accepted;
        }
        Lab.Require(accepted>0&&accepted.ToString(System.Globalization.CultureInfo.InvariantCulture)==
            Environment.GetEnvironmentVariable(prefix+"COUNT"),"matched "+family+" count "+accepted);
        return accepted;
    }

    static void CheckPromptFrames(string folder,bool replay=true)
    {
        int accepted=0,blocked=0;
        if(replay)
        {
            Notification? warning=null;
            int regionalPairs=0;
            accepted=ReplayFrames(folder,"prompts.ndjson","PROMPT",sample=>
            {
                var msg=WorkerFrames.Parse<int>(Encoding.UTF8.GetBytes(sample),1);
                if(msg.Type!="confirm")throw new InvalidDataException();
                if(warning!=null)
                {
                    // This fixture includes complete two-step transactions from
                    // foreign_returns.py. Test both outcomes on the desktop side.
                    Lab.Require(msg.KindName is "INSTALL" or "RESTORE","regional prompt sequence");
                    var method=msg.KindName=="INSTALL"?"bind":"restore";
                    var lines=warning.Targets.ToDictionary(p=>p.Key,p=>new SimLine{
                        Mcc=p.Value[0] is "MobiCom_mn" or "CTM_mo"?"901":"250",Usable=true});
                    var device=new CatalogData{Ready=true,Lines=lines};
                    DeviceIntent Fresh()=>new(device,msg.KindName,warning.Targets.ToDictionary(p=>p.Key,
                        p=>method=="bind"?string.Join(' ',p.Value):null));
                    var intent=Fresh();
                    var done=new DeviceResult("reported","Перечитать",new string('f',36));
                    Lab.Require(intent.Begin(method,device,warning)&&intent.Resolve(method,device,warning,true)&&
                        !intent.Accepts(done)&&intent.Begin(method,device,msg)&&intent.Resolve(method,device,msg,true)&&
                        intent.Accepts(done),"live regional prompts require two decisions");
                    var direct=Fresh();
                    Lab.Require(!direct.Begin(method,device,msg)&&!direct.Accepts(done),"no missing regional decision");
                    ++regionalPairs;
                    warning=null;
                }
                else if(msg.KindName=="FOREIGN")warning=msg;
            });
            Lab.Require(warning==null,"complete regional decisions · "+regionalPairs);
            Lab.Log("live worker prompts replayed · "+accepted);
        }
        string token=new string('a',36), key=new string('b',32);
        static object One(params string?[] values)=>new{kOne=values};
        void Check(string kind,object? targets,bool valid,params (string key,object? value)[] changes)
        {
            Dictionary<string,object?> row=new() {["id"]=7L,["type"]="confirm",
                ["kindName"]=kind,["nonce"]=token,["targets"]=targets};
            foreach(var change in changes)row[change.key]=change.value;
            var raw=JsonSerializer.SerializeToUtf8Bytes(row);
            try
            {
                WorkerFrames.Parse<int>(raw,7);
                if(!valid)throw new Exception("incomplete confirmation reached UI · "+kind+" case "+blocked);
                ++accepted;
            }
            catch(Exception e)when(!valid && e is InvalidDataException or JsonException){++blocked;}
        }
        var good=One("B.plus+RU","12.0.4");
        foreach(var kind in new[]{"INSTALL","RESTORE","UPDATE","ROLLBACK","FOREIGN","RETRY","RESET"})
        {
            Check(kind,good,true);
            Check(kind,new{},false);
            Check(kind,null,false);
            Check(kind,new{kTwo=(string[]?)null},false);
            Check(kind,One(null,"74"),false);
            Check(kind,One("A"),false);
            Check(kind,new{kThree=new[]{"A","1"}},false);
            Check(kind,good,false,("nonce",null));
            Check(kind,good,false,("summary",null));
            Check(kind,good,false,("details",null));
            Check(kind,good,false,("prompt",null));
            Check(kind,good,false,("servers",null));
            Check(kind,good,false,("servers",new{kTwo="demo.org"}));
            Check(kind,good,false,("servers",new{kOne=(string?)null}));
            Check(kind,good,false,("profileKeys",new[]{key}));
        }
        foreach(string value in new[]{"..","A/ru","a\n","A.",".abc","A0123456",new string('a',141)})
            Check("INSTALL",One(value,"74"),false);
        foreach(string version in new[]{"0.0","","0",".1","1.2\n","74.1.","-1","0000001","12.2a"})
            Check("RESTORE",One("MTS_ru",version),false);
        Check("RESET",One("",""),true);
        Check("RESET",One("X","0"),true);
        Check("CLEAR",new{},true);
        var target=new Firmware("iPhone18,1","V53AP","27.3","24C69");
        Check("DELETE_CACHE",new{},false);
        Check("DELETE_CACHE",new{},true,("cacheTarget",target));
        Check("DELETE_PROFILES",new{},true,("profileKeys",new[]{key}),("cacheTarget",target));
        Check("DELETE_PROFILES",new{},false,("profileKeys",new[]{key,key}),("cacheTarget",target));
        Check("DELETE_PROFILES",new{},false,("profileKeys",null),("cacheTarget",target));
        Check("DELETE_PROFILES",new{},false,("cacheTarget",target));
        Check("DELETE_PROFILES",new{},false,("profileKeys",new[]{key}));
        Check("CLEAR",new{},false,("cacheTarget",target));
        Check("INSTALL",good,false,("cacheTarget",target));
        foreach(var malformed in new[]{target with{Build=""},target with{Product=null!},
            target with{Version="27\n"},target with{Hardware=new string('x',64)}})
        {
            Check("DELETE_CACHE",new{},false,("cacheTarget",malformed));
            Check("DELETE_PROFILES",new{},false,("cacheTarget",malformed),("profileKeys",new[]{key}));
        }
        Check("DELETE_CACHE",good,false);
        Check("YES",good,false);
        Check("INSTALL",good,false,("kindName",null));
        Lab.Require(blocked>=120,"prompt frame validation · accepted "+accepted+" · refused "+blocked);
        object item=new{key,state="saved"};
        object[] invalid=[
            new{type="items",id=7,items=(object?)null},
            new{type="items",id=7,items=new object?[]{item,null}},
            new{type="items",id=7,items=new[]{item,item}},
            new{type="items",id=7,items=new[]{new{key="bad",state="saved"}}},
            new{type="items",id=7,items=new[]{new{key,state="unchecked"}}},
            new{type="progress",id=7,bytes=-1},new{type="progress",id=7,total=1,done=2},
            new{type="progress",id=7,failures=-2},new{type="progress",id=7,label=(string?)null},
            new{type="progress",id=7,data=2},new{type="progress",id=7,renew=true},
            new{type="reconnect",id=7,remaining=-1},new{type="reconnect",id=7,phase=(string?)null},
            new{type="log",id=7,text=(string?)null},new{type="log",id=7,success=true,text="ok"},
            new{type="final",id=7,success=true,data=3,code="unknown"},
            new{type="final",id=7,success=false,code="error",data=3},
            new{type="final",id=7,success=false,message=(string?)null}
        ];
        int refused=0;
        foreach(var value in invalid)
            try{WorkerFrames.Parse<int>(JsonSerializer.SerializeToUtf8Bytes(value),7);}
            catch(Exception e)when(e is JsonException or InvalidDataException){++refused;}
        Lab.Require(refused==invalid.Length,"invalid worker events blocked "+refused+"/"+invalid.Length);
        foreach(var value in new object[]{
            new{type="items",id=7,items=new[]{item}},
            new{type="log",id=7,text="OK"},new{type="progress",id=7,bytes=2048,total=0},
            new{type="reconnect",id=7,phase="end",remaining=0},
            new{type="final",id=7,success=false,code="error",message="test",renew=true},
            new{type="final",id=7,success=true,data=7,renew=true}})
            WorkerFrames.Parse<int>(JsonSerializer.SerializeToUtf8Bytes(value),7);
    }
}
#endif
