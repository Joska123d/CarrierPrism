#if QA
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class Demo
{
    internal UpdatePlan? planSample;
    internal Notification? testPrompt;
    internal async Task<DeviceResult> PromptDemo(IProgress<Notification> progress)
    {
        answer="";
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
            notice.Text.Contains("не читают новые точки отката")&&notice.Text.Contains("не заменяйте Data"),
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
        foreach(var bad in malformed)
        {
            fake.planSample=bad;
            await Prepare("updates");await wait(55);
            Lab.Require(sheet.Active && !RenderedItems<CheckBox>(sheet).Any() &&
                lastError.Contains("План не совпал") && fake.answer=="","invalid offer refused before selection");
            sheet.Dismiss();await wait(55);
        }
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
            sheet.Dismiss();await wait(55);
        }
    }

    async Task CheckRollbackNotice(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ActionButton> click)
    {
        int serial=0;
        foreach(string variant in new[]{"fresh","mixed","resume","other"})
        {
            Navigate(Section.Recovery);theme(variant=="mixed"?"dark":"light",false,false);
            resize(variant=="mixed"?520:995,variant=="mixed"?584:790);
            var one=new UpdateCandidate("kOne",connected!.Lines["kOne"].Now,"MTN_cy 72.0",variant is "mixed" or "resume",[]);
            var two=new UpdateCandidate("kTwo",connected!.Lines["kTwo"].Now,"MTN_cy 72.0",variant=="resume",[]);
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
            Lab.Require(variant=="resume"?visible.Any(t=>t.Contains("Сброс уже подтверждён")):
                visible.Any(t=>t.Contains("две перезагрузки")&&t.Contains(variant=="mixed"?"для SIM 2,":"для SIM 1 и SIM 2,")),
                "reboot stage scoped to exact lines "+variant);
            var warning=RenderedItems<TextBlock>(sheet).Single(t=>t.Text.Contains("две перезагрузки") ||
                t.Text.Contains("Сброс уже подтверждён"));
            var viewer=RenderedItems<ScrollViewer>(sheet).First();
            var actual=warning.TransformToAncestor(stage).TransformBounds(new System.Windows.Rect(warning.RenderSize));
            Lab.Require(actual.Height>0 && actual.Bottom<=AtStage(viewer).Bottom+1 && actual.Top>=AtStage(viewer).Top-1,
                "reboot instructions readable before scrolling "+variant);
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
    }
    static void CheckPromptFrames(string folder)
    {
        int accepted=0,blocked=0;
        var fixture=Path.Combine(Directory.GetParent(folder)!.FullName,"prompts.ndjson");
        if(File.Exists(fixture))
        {
            foreach(var sample in File.ReadLines(fixture))
            {
                var msg=WorkerFrames.Parse<int>(Encoding.UTF8.GetBytes(sample),1);
                if(msg.Type!="confirm")throw new InvalidDataException();
                ++accepted;
            }
            Lab.Require(accepted>0,"live worker prompts replayed · "+accepted);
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
        Check("DELETE_CACHE",new{},true);
        Check("DELETE_PROFILES",new{},true,("profileKeys",new[]{key}));
        Check("DELETE_PROFILES",new{},false,("profileKeys",new[]{key,key}));
        Check("DELETE_PROFILES",new{},false,("profileKeys",null));
        Check("DELETE_PROFILES",new{},false);
        Check("DELETE_CACHE",good,false);
        Check("YES",good,false);
        Check("INSTALL",good,false,("kindName",null));
        Lab.Require(blocked>=120,"prompt frame validation · accepted "+accepted+" · refused "+blocked);
    }
}
#endif
