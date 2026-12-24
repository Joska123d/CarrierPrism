#if QA
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;

internal sealed partial class Demo
{
    internal int bindCount,stopCount;
    internal string reconnectResult="stop";
    internal bool startObservation;
    internal UsbObservation? followUp;
    const string usbToken="simulated-one-use-ticket-123456";
    internal async Task<DeviceResult> FakeReconnect(IProgress<Notification>? stream,CancellationToken cancel)
    {
        bindCount++;
        while(!startObservation)await Task.Delay(15);
        void Emit(string stage,string label,int remaining=0)=>stream!.Report(new(){
            Type="reconnect",Phase=stage,Remaining=remaining,Label=label});
        Emit("down","Ждём начала перезагрузки",60);
        await Task.Delay(55);
        Emit("locked","Разблокируйте устройство кодом и подтвердите доверие",93);
        if(reconnectResult=="stop")
        {
            for(int n=0;n<850&&!cancel.IsCancellationRequested;n++)await Task.Delay(16);
            if(!cancel.IsCancellationRequested)throw new TimeoutException("stop not received");
            stopCount++;
        }
        await Task.Delay(55);
        Emit("end","");
        if(reconnectResult=="local")
            return new("unconfirmed","Устройство ответило. Для SIM 1 не удалось подтвердить сохранение всех данных на ПК. Проверьте доступ к папке Data и свободное место. Сохраните папку целиком. Нажмите «Прочитать по USB» и проверьте каждую SIM. Не отправляйте пакет повторно.",LocalIssue:true);
        if(reconnectResult=="denied")
            return new("unconfirmed","На устройстве выбрано «Не доверять». Автоматическое чтение остановлено.",TrustDenied:true);
        if(reconnectResult=="stop"||reconnectResult=="timeout")
            return new("unconfirmed",(reconnectResult=="stop"?"Вы остановили ожидание.":"Устройство не ответило вовремя.")+
                " Команда уже отправлена. Изменения могли вступить в силу. Разблокируйте устройство кодом и при необходимости подтвердите доверие. Нажмите «Прочитать по USB». До сверки не отправляйте пакет повторно.");
        followUp=reconnectResult switch {
            "changed"=>new(usbToken,false,"SIM 1  ·  MobiCom_mn 73.0\nSIM 2  ·  вне плана  ·  изменился профиль · MegaFon_ru 73.0 → MegaFon_ru 73.1","companion-changed"),
            "unknown"=>new(usbToken,false,"SIM 1  ·  MobiCom_mn 73.0\nSIM 2  ·  вне плана  ·  недостаточно данных для сверки","companion-unknown"),
            "contradiction"=>new(usbToken,true,"Нужна сверка","identity"),
            _=>new(reconnectResult=="wrong"?"invalid-token":usbToken,true,"SIM 1 · MTN_cy 73.0")
        };
        return new("reported","Сверяем профили по USB.",usbToken);
    }
    internal CatalogData FollowUpRead()
    {
        var observation=followUp;
        followUp=null;
        return PhoneRead() with{Observation=observation};
    }
}

internal sealed partial class ShellWindow
{
    async Task ReconnectTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        async Task Until(Func<bool> ready,string test)
        {
            for(int n=0;n<100&&!ready();n++)await wait(30);
            Lab.Require(ready(),test);
        }
        var blocked=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop=new CancellationTokenSource();
        var request=AdapterClient.Reader(blocked.Task,"read",stop.Token,30);
        var send=AdapterClient.Reader(blocked.Task,"bind",stop.Token,0);
        stop.CancelAfter(45);
        try{await request.WaitAsync(TimeSpan.FromSeconds(2));throw new Exception("blocked read succeeded");}
        catch(TimeoutException){Lab.Require(request.IsFaulted&&!send.IsCompleted,"only blocked read retired on stop");}
        var expiry=AdapterClient.Reader(blocked.Task,"read",CancellationToken.None,0);
        try{await expiry.WaitAsync(TimeSpan.FromSeconds(2));throw new Exception("no expiry");}
        catch(TimeoutException){Lab.Require(expiry.IsFaulted&&!send.IsCompleted,"inactivity guard excludes write");}
        blocked.SetResult("sent");Lab.Require(await send=="sent","send result retained");
        Lab.Require(CanChange,"simulated device available");
        var sizes=new[]{(1200,805,"light"),(540,575,"dark")};
        theme("light",true,false);resize(1200,805);
        plan["kOne"]="spent";
        var run=ExecuteDevice("bind","Отправляем профиль",new{});
        await Until(()=>demo.bindCount==1,"simulated transfer started");
        CancelNow();
        Lab.Require(writing&&activeCancel==null&&!observingRestart&&
            !RenderedItems<ActionButton>(strip).Any(b=>b.IsEnabled),"cannot stop a transfer");
        var close=new System.ComponentModel.CancelEventArgs();
        WindowClosing(this,close);
        Lab.Require(close.Cancel&&writing&&!sheet.Active&&!waitingForClose,"close blocked during write, no stale dialog");
        demo.startObservation=true;
        await Until(()=>observingRestart&&strip.Message.StartsWith("Разблокируйте"),"locked status visible");
        foreach(var (width,height,tone) in sizes)
        {
            theme(tone,true,false);resize(width,height);await wait(320);
            var action=RenderedItems<ActionButton>(strip).Single(b=>b.IsEnabled);
            var timer=RenderedItems<TextBlock>(strip).Single(b=>b.Text.Contains("1:33"));
            Lab.Require(AutomationProperties.GetName(action)=="Не ждать"&&AtStage(action).Width>52
                        &&AtStage(timer).Width>20&&!AtStage(action).IntersectsWith(AtStage(timer)),
                        "visible countdown and separated stop action at "+width);
            await shot("restart-"+tone,1);
        }
        click(RenderedItems<ActionButton>(strip).Single(b=>b.IsEnabled));
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        await wait(220);
        Lab.Require(!writing&&!busy&&adapterUncertain&&plan.Count==0&&!CanChange&&demo.stopCount==1&&
                    sheet.Active&&sheet.Title=="Проверка пока не завершена","stop cannot report success or keep plan");
        foreach(var (width,height,tone) in sizes.Reverse())
        {
            theme(tone,true,false);resize(width,height);await wait(320);
            var actions=RenderedItems<ActionButton>(sheet).Where(b=>b.IsEnabled).ToArray();
            var read=actions.Single(b=>AutomationProperties.GetName(b)=="Прочитать по USB");
            var boxes=actions.Select(AtStage).ToArray();
            Lab.Require(AtStage(read).Width>110&&boxes.All(b=>b.Height>15&&b.Width>15)
                &&!boxes.Where((r,i)=>boxes.Skip(i+1).Any(other=>r.IntersectsWith(other))).Any(),
                "dialog actions fully visible and separated at "+width);
            await shot("recheck-"+tone,1);
        }
        int previous=demo.reads;
        sheet.ChooseForLab();
        await Until(()=>!busy&&demo.reads>previous,"read-only recovery completed");
        Lab.Require(CanChange&&!sheet.Active&&demo.bindCount==1&&plan.Count==0,"one read, no second send");
        string copied="";
        publishToClipboard=text=>copied=text;
        foreach(var result in new[]{"timeout","wrong","changed","unknown","contradiction","matched"})
        {
            demo.reconnectResult=result;
            await ExecuteDevice("bind","Тестовая операция",new{});
            await wait(190);
            bool ok=result=="matched";
            Lab.Require(sheet.Active&&sheet.Title==(ok?"Профили сверены по USB":"Проверка пока не завершена")&&
                        adapterUncertain!=ok,"fresh USB result controls success for "+result);
            if(result is "changed" or "unknown")
            {
                Lab.Require(!CanChange&&plan.Count==0&&lastProblem==deviceProblem,"no repeat on "+result);
                var copy=RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle);
                click(copy);
                Lab.Require(copied.Contains(result=="changed"?"Изменился профиль SIM вне плана":"Недостаточно данных о профиле SIM вне плана")
                    &&!copied.Contains("MegaFon")&&!copied.Contains("MobiCom"),"public report omits private profile names after "+result);
                await shot("companion-"+result,1);
            }
            sheet.Dismiss();
            if(!ok)
            {
                previous=demo.reads;
                await Detect();
                Lab.Require(CanChange&&demo.reads==previous+1,"same USB id read again after "+result);
            }
        }
        Lab.Require(demo.bindCount==7&&demo.stopCount==1&&!observingRestart&&activeCancel==null,"no residual state");
        demo.reconnectResult="denied";previous=demo.readAttempts;
        await ExecuteDevice("bind","Проверка отказа",new{});
        await wait(190);
        Lab.Require(trustPaused&&adapterUncertain&&demo.readAttempts==previous&&!Connected&&!CanChange&&
            lastProblem?.Text.Contains("отклонён запрос доверия")==true&&sheet.Title=="Проверка пока не завершена",
            "no repeated pair after refusal on restart");
        sheet.Dismiss();await wait(170);
        await Detect();await Detect();
        Lab.Require(demo.readAttempts==previous&&trustPaused&&demo.bindCount==8,"unconfirmed refusal survives dismissal");
        await RefreshExplicit();await wait(170);
        Lab.Require(demo.readAttempts==previous+1&&CanChange&&!adapterUncertain&&demo.bindCount==8,
            "only one manual read after refusal and no second write");
        demo.reconnectResult="local";
        theme("dark",true,false);resize(540,575);
        previous=demo.readAttempts;
        await ExecuteDevice("bind","Проверка записи результата",new{});
        await wait(240);
        Lab.Require(adapterUncertain&&!CanChange&&sheet.Title=="Проверьте данные на ПК"&&
                    demo.readAttempts==previous&&demo.bindCount==9,"no unsolicited second read or write on local issue");
        click(RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle));
        Lab.Require(copied.Contains("сохранение данных на ПК")&&!copied.Contains("SIM 1")&&
                    !copied.Contains("Data"),"public report limited to local failure phase");
        await shot("local-receipt",1);
        sheet.ChooseForLab();
        await Until(()=>CanChange&&!busy,"one manual read after receipt failure");
        Lab.Require(demo.readAttempts==previous+1&&!adapterUncertain&&demo.bindCount==9,"no repeat on local issue");
    }
}
#endif
