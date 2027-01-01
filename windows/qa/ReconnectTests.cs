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
    const string usbToken="1234567890abcdef1234567890abcdef1234";
    internal async Task<DeviceResult> FakeReconnect(IProgress<Notification>? stream,CancellationToken cancel)
    {
        bindCount++;
        while(!startObservation)await Task.Delay(15);
        void Emit(string stage,string label,int remaining=0)=>stream!.Report(new(){
            Type="reconnect",Phase=stage,Remaining=remaining,Label=label});
        Emit("down","Ждём начала перезагрузки",60);
        await Task.Delay(55);
        Emit("locked","Разблокируйте устройство кодом и подтвердите доверие",93);
        if(reconnectResult is "stop" or "closeRace")
        {
            for(int n=0;n<850&&!cancel.IsCancellationRequested;n++)await Task.Delay(16);
            if(!cancel.IsCancellationRequested)throw new TimeoutException("stop not received");
            stopCount++;
        }
        await Task.Delay(55);
        Emit("end","");
        if(reconnectResult=="stale")
            return new("unconfirmed","SIM 2 · по USB виден прежний профиль (74.5.1). Ожидалась версия 74.5. Сброс не подтверждён. Одно название профиля не доказывает снятие привязки. Нужны запись в журнале iPhone и проверка SIM после перезагрузки. Оставьте кабель подключённым. Нажмите «Прочитать по USB». До сверки не повторяйте сброс и не отправляйте другие пакеты.",ProfileMismatch:true);
        if(reconnectResult=="local")
            return new("unconfirmed","Устройство ответило. Для SIM 1 не удалось подтвердить сохранение всех данных на ПК. Проверьте доступ к папке Data и свободное место. Сохраните папку целиком. Нажмите «Прочитать по USB» и проверьте каждую SIM. Не отправляйте пакет повторно.",LocalIssue:true);
        if(reconnectResult=="denied")
            return new("unconfirmed","На устройстве выбрано «Не доверять». Автоматическое чтение остановлено.",TrustDenied:true);
        if(reconnectResult=="stop"||reconnectResult=="timeout")
            return new("unconfirmed",(reconnectResult=="stop"?"Вы остановили ожидание.":"Устройство не ответило вовремя.")+
                " Команда уже отправлена. Изменения могли вступить в силу. Разблокируйте устройство кодом и при необходимости подтвердите доверие. Нажмите «Прочитать по USB». До сверки не отправляйте пакет повторно.");
        followUp=reconnectResult switch {
            "missing"=>new(usbToken,false,"SIM 1  ·  нет точных данных  ·  ожидался MTN_cy 73.0","profile-unknown"),
            "version"=>new(usbToken,false,"SIM 1  ·  Vodafone_tr 74.0  ·  ожидался MTS_ru 74.0","version"),
            "changed"=>new(usbToken,false,"SIM 1  ·  MobiCom_mn 73.0\nSIM 2  ·  вне плана  ·  изменился профиль · MegaFon_ru 73.0 → MegaFon_ru 73.1","companion-changed"),
            "unknown"=>new(usbToken,false,"SIM 1  ·  MobiCom_mn 73.0\nSIM 2  ·  вне плана  ·  недостаточно данных для сверки","companion-unknown"),
            "contradiction"=>new(usbToken,true,"Нужна сверка","identity"),
            _=>new(reconnectResult=="wrong"?"invalid-token":usbToken,true,"SIM 1 · MTN_cy 73.0")
        };
        return new("reported","Сверяем профили по USB.",usbToken,ReceiptIssue:reconnectResult is "receipt" or "receipt-other");
    }
    internal CatalogData FollowUpRead()
    {
        var observation=followUp;
        followUp=null;
        var view=PhoneRead() with{Observation=observation};
        if(observation is {Matched:true,Reason:""}&&reconnectResult is ("matched" or "receipt"))
            view.Lines["kOne"]=view.Lines["kOne"] with{Profile="MTN_cy",Version="73.0"};
        return view;
    }
}

internal sealed partial class ShellWindow
{
    // The following tests model the stage AFTER the modal interaction.
    // Only the in-memory Demo can use this synthetic response.
    DeviceIntent ObservedChoice(string op)
    {
        if(bridge is not Demo || connected is null)throw new InvalidOperationException();
        var kind=op switch{"reset"=>"RESET","restore"=>"RESTORE",_=>"INSTALL"};
        var intent=new DeviceIntent(connected,kind,new(){["kOne"]="MTN_cy 73.0"});
        var msg=new Notification{Type="confirm",Id=1,Nonce=new string('a',36),KindName=kind,
            Targets=new(){["kOne"]=["MTN_cy","73.0"]}};
        Lab.Require(intent.Begin(op,connected,msg)&&intent.Resolve(op,connected,msg,true),"simulated consent "+op);
        return intent;
    }

    async Task CancelPlan(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,bool recheck=false)
    {
        var old=connected!;
        var main=old.Lines["kOne"] with{Usable=true,Identified=true,BaselineState="missing",Original=""};
        var extra=old.Lines["kTwo"] with{Usable=true,Identified=true,BaselineState="missing",Original=""};
        var oneSaved=main with{BaselineState="saved",Original=main.Now};
        var twoSaved=extra with{BaselineState="saved",Original=extra.Now};
        var device=old with{Lines=new(){{"kOne",main},{"kTwo",extra}},Handle=new string('b',36),
            Context=new string('d',36),Session=new string('f',36)};
        var refreshed=recheck?device:device with{Handle=new string('c',36)};
        var paired=refreshed with{Lines=new(){{"kOne",oneSaved},{"kTwo",twoSaved}}};
        var both=new Dictionary<string,string>{{"kOne","one"},{"kTwo","two"}};
        foreach(string op in new[]{"bind","apply","reset","restore",""})
            Lab.Require(DeclinedLinesMatch(device,paired,op,both)==(op=="bind"),"only installation may prepare a first snapshot · "+op);
        foreach(var prior in new[]{main with{Identified=null},main with{HistoryState="pending"},
            main with{BaselineState="unreadable"},main with{BaselineState="saved",Original="Other 73.0"},
            main with{Profile="Unknown"},main with{Version=""},main with{Original="Other 73.0"}})
        {
            var start=device with{Lines=new(){{"kOne",prior},{"kTwo",extra}}};
            var changed=paired with{Lines=new(){{"kOne",prior with{BaselineState="saved",Original=prior.Now}},{"kTwo",extra}}};
            Lab.Require(!DeclinedLinesMatch(start,changed,"bind",both),"first backup must be an unambiguous exact match");
        }
        // The worker serializes each answer independently. Equality by
        // reference for the dictionary or the evidence array loses the plan.
        var evidence=new SnapshotFiles(new(){["carrier.plist"]=new string('a',64),["Info.plist"]=new string('b',64)},new int[SnapshotFiles.Count]);
        var clone=new SnapshotFiles(evidence.Files.Reverse().ToDictionary(x=>x.Key,x=>x.Value),[..evidence.Facts]);
        var observed=main with{ComparisonFiles=evidence};
        var prepared=oneSaved with{ComparisonFiles=clone};
        var startFiles=device with{Lines=new(){{"kOne",observed},{"kTwo",extra}}};
        var afterFiles=paired with{Lines=new(){{"kOne",prepared},{"kTwo",twoSaved}}};
        Lab.Require(SameLineReading(observed,main with{ComparisonFiles=clone})&&
            DeclinedLinesMatch(startFiles,afterFiles,"bind",both)&&
            !DeclinedLinesMatch(startFiles,afterFiles,"reset",both),"fresh evidence keeps an unchanged draft only");
        int[] changedFacts=[..clone.Facts];changedFacts[0]=1;
        foreach(var changed in new SimLine[]{
            prepared with{ComparisonFiles=null},
            prepared with{ComparisonFiles=clone with{Files=new(clone.Files){["carrier.plist"]=new string('c',64)}}},
            prepared with{ComparisonFiles=clone with{Files=new(clone.Files){["carrier.ims"]=new string('c',64)}}},
            prepared with{ComparisonFiles=clone with{Facts=changedFacts}},
            prepared with{ComparisonFiles=clone with{Facts=[]}},
            prepared with{HistoryState="pending"},prepared with{Version="70.0"},prepared with{Mnc="99"}})
        {
            var mismatch=afterFiles with{Lines=new(){{"kOne",changed},{"kTwo",twoSaved}}};
            Lab.Require(!DeclinedLinesMatch(startFiles,mismatch,"bind",both),"changed evidence or line requires a fresh review");
        }
        int tests=0,errors=0;
        await RunOne("same",true);
        await RunOne("permuted",true);
        await RunOne("missing",false);
        await RunOne("unavailable",false);
        await RunOne("companion",false);
        await RunOne("history",false);
        await RunOne("snapshots",!recheck);
        await RunOne("single-snapshot",!recheck);
        await RunOne("wrong-original",false);
        await RunOne("snapshot-and-history",false);
        await RunOne("unreadable-snapshot",false);
        await RunOne("unselected-snapshot",false);
        await RunOne("source",false);
        await RunOne("features",false);
        if(!recheck)await RunOne("same-handle",false);
        else
        {
            await RunOne("removed",false);
            await RunOne("file-state",false);
            await RunOne("other-name",false);
            await RunOne("other-notes",false);
            await RunOne("reverse",true);
            await RunOne("clone",true);
            await RunOne("new-handle",false);
            await RunOne("new-pair",false);
        }
        await RunOne("unrelated",true);
        await RunOne("another",false);
        Lab.Log($"Plan after {(recheck?"repeated read":"cancellation")} · tests {tests}, stale or dropped {errors}");
        Lab.Require(errors==0&&tests==(recheck?24:17)&&demo.answer==""&&demo.setupDownloads==0,"only a complete unchanged draft returns");
        async Task RunOne(string scenario,bool keep)
        {
            plan.Clear();demo.overridePhone=device;
            await ReadPhone(false);ChooseSim("kOne");
            Lab.Require(CanChange&&slot=="kOne"&&!sheet.Active,recheck?"start simulated USB read":"start simulated cancellation");
            var one=profiles.Model.Rows.First(x=>PlanPermitted(x));Place(one);ChooseSim("kTwo");
            var two=profiles.Model.Rows.First(x=>x!=one&&PlanPermitted(x)&&(!recheck||x.State=="saved"));Place(two);
            var unused=profiles.Model.Rows.First(x=>x!=one&&x!=two);
            Lab.Require(plan.Count==2,"two staged entries");
            var next=scenario switch
            {
                "permuted"=>refreshed with{Lines=new(){{"kTwo",extra},{"kOne",main}}},
                "missing"=>refreshed with{Lines=new(){{"kOne",main}}},
                "unavailable"=>refreshed with{Lines=new(){{"kOne",main},{"kTwo",extra with{Usable=false,Identified=false}}}},
                "companion"=>refreshed with{Lines=new(){{"kOne",main with{Version="70.0"}},{"kTwo",extra}}},
                "history"=>refreshed with{Lines=new(){{"kOne",main},{"kTwo",extra with{HistoryState="pending"}}}},
                "snapshots"=>refreshed with{Lines=new(){{"kOne",oneSaved},{"kTwo",twoSaved}}},
                "single-snapshot"=>refreshed with{Lines=new(){{"kOne",main},{"kTwo",twoSaved}}},
                "wrong-original"=>refreshed with{Lines=new(){{"kOne",oneSaved},{"kTwo",twoSaved with{Original="Other_xy 73.0"}}}},
                "snapshot-and-history"=>refreshed with{Lines=new(){{"kOne",oneSaved},{"kTwo",twoSaved with{HistoryState="pending"}}}},
                "unreadable-snapshot"=>refreshed with{Lines=new(){{"kOne",oneSaved},{"kTwo",twoSaved with{BaselineState="unreadable"}}}},
                "unselected-snapshot"=>refreshed with{Lines=new(){{"kOne",main},{"kTwo",twoSaved}}},
                "source"=>refreshed with{Rows=refreshed.Rows.Select(x=>x.Key==two.Key?x with{Eligible=false}:x).ToArray()},
                "another"=>refreshed with{Context=new string('e',36)},
                "new-handle"=>refreshed with{Handle=new string('c',36)},
                "new-pair"=>refreshed with{Session=new string('a',36)},
                "removed"=>refreshed with{Rows=refreshed.Rows.Where(x=>x.Key!=one.Key).ToArray()},
                "file-state"=>refreshed with{Rows=refreshed.Rows.Select(x=>x.Key!=two.Key?x:x.Rejected()).ToArray()},
                "other-name"=>refreshed with{Rows=refreshed.Rows.Select(x=>x.Key!=one.Key?x:x with{Name="Another_xy"}).ToArray()},
                "other-notes"=>refreshed with{Rows=refreshed.Rows.Select(x=>x.Key!=one.Key?x:
                    x with{Notes=new Dictionary<string,string>(x.Notes){["kOne"]="Проверьте условия"}}).ToArray()},
                "reverse"=>refreshed with{Rows=refreshed.Rows.Reverse().ToArray()},
                "clone"=>refreshed with{Rows=refreshed.Rows.Select(x=>x with{Notes=new(x.Notes),
                    Features=new(x.Features),Recommended=[..x.Recommended]}).ToArray(),Warning="Изменилось уведомление"},
                _=>refreshed
            };
            if(scenario is "features" or "unrelated" or "same-handle")
            {
                var which=scenario=="unrelated"?unused:two;
                next=next with{Rows=next.Rows.Select(x=>x.Key==which.Key?
                    x with{Features=new Dictionary<string,string>(x.Features){["Приоритет звонков"]="Условие для теста"}}:x).ToArray()};
                if(scenario=="same-handle")next=next with{Handle=device.Handle};
            }
            if(scenario=="file-state"&&next.Summary is {} stats)
                next=next with{Summary=stats with{Cached=stats.Cached-1,Errors=stats.Errors+1}};
            int calls=demo.readAttempts;
            if(scenario=="unselected-snapshot")plan.Remove("kTwo");
            var intent=new DeviceIntent(device,"INSTALL",new(){["kOne"]=one.Caption,["kTwo"]=two.Caption});
            demo.overridePhone=next;Navigate(Section.Profiles);
            if(recheck)await ReadPhone(true);
            else await ExecuteDevice("bind","Отмена до отправки",new{},intent);
            bool intact=slot=="kTwo"&&plan.Count==2&&plan.GetValueOrDefault("kOne")==one.Key&&plan.GetValueOrDefault("kTwo")==two.Key;
            bool correct=CanChange&&!sheet.Active&&connected?.Context==next.Context&&demo.readAttempts==calls+1&&
                (keep?intact:plan.Count==0);
            if(scenario is "missing" or "unavailable")correct&=slot=="kOne";
            if(scenario=="other-name")
                correct=!Connected&&!CanChange&&plan.Count==0&&!sheet.Active&&demo.readAttempts==calls+1;
            if(!correct)errors++;
            tests++;Lab.Log($"Case {scenario} · plans {plan.Count} · {slot} · valid {correct}");
            if(scenario=="features"){await wait(140);await shot("changed-file",1);}
        }
    }

    async Task ResetAdvice(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        demo.startObservation=true;
        Navigate(Section.Recovery);await wait(130);
        string copy="";
        publishToClipboard=text=>copy=text;
        foreach(var (action,status) in new[]{("reset","stale"),("reset","version"),("restore","version"),("reset","wrong"),
                                            ("reset","changed"),("reset","missing"),("reset","matched")})
        {
            string key=action+"-"+status;
            bool show=status is "version" or "stale";
            bool light=action=="reset";
            theme(light?"light":"dark",true,false);resize(status=="stale"?494:light?635:513,590);
            int calls=demo.bindCount;demo.reconnectResult=status;
            Lab.Require(CanChange,"can begin "+key);
            await ExecuteDevice(action,"Проверка возврата",new{},ObservedChoice(action));
            await wait(180);
            var texts=string.Join(" ",RenderedItems<TextBlock>(sheet).Select(x=>x.Text));
            Lab.Require(sheet.Active&&demo.bindCount==calls+1,"single action "+key);
            if(show||action=="reset"&&status=="matched")await shot(key,1);
            Lab.Require(texts.Contains("Не удаляйте eSIM без указания оператора")==show,"advice scoped to confirmed mismatch "+key);
            Lab.Require(texts.Contains("AirLift")==(action=="reset"),"legacy scope only on IPCC reset "+key);
            Lab.Require(texts.Contains("Проверены сброс IPCC и активный профиль")==(action=="reset"&&status=="matched"),
                "never infer legacy removal or a successful reset from ambiguous USB data "+key);
            Lab.Require(texts.Contains("Сохраните историю исходной программы")==(action=="reset"&&status!="matched"),
                "preserve history for unresolved resets "+key);
            if(status=="missing")
            {
                click(RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle));
                Lab.Require(texts.Contains("Дождитесь регистрации")&&copy.Contains("Недостаточно данных о профиле выбранной SIM")&&
                    !copy.Contains("отличается")&&!copy.Contains("MTN_cy")&&!CanChange,"missing selected profile needs fresh read");
                await shot(key,1);
            }
            Lab.Require((sheet.Title=="Возврат не подтверждён")==show&&(!show||!texts.Contains("Результат не подтверждён")),
                "mismatch label is precise "+key);
            Lab.Require(status=="stale" ? texts.Contains("SIM 2")&&texts.Contains("74.5.1") :
                texts.Contains("Vodafone_tr 74.0")==show&&texts.Contains("MTS_ru 74.0")==show,
                "expected and actual distinguished "+key);
            if(show)
            {
                click(RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle));
                Lab.Require(copy.Contains("профиля")&&!copy.Contains("MTS_ru")&&!copy.Contains("Vodafone")&&
                    !copy.Contains("74.0")&&!copy.Contains("74.5")&&!copy.Contains("eSIM"),"no private details in report");
            }
            sheet.Dismiss();await wait(160);
            if(!CanChange)await RefreshExplicit();
            await wait(125);
            Lab.Require(demo.bindCount==calls+1&&CanChange,"no auto repeat "+key);
        }
    }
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
        var run=ExecuteDevice("bind","Отправляем профиль",new{},ObservedChoice("bind"));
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
            await ExecuteDevice("bind","Тестовая операция",new{},ObservedChoice("bind"));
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
        await ExecuteDevice("bind","Проверка отказа",new{},ObservedChoice("bind"));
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
        await ExecuteDevice("bind","Проверка записи результата",new{},ObservedChoice("bind"));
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

        // An optimistic ticket with a stale profile must still fail closed.
        demo.reconnectResult="receipt-other";
        previous=demo.readAttempts;
        await ExecuteDevice("bind","Проверка квитанции",new{},ObservedChoice("bind"));
        await wait(180);
        Lab.Require(adapterUncertain&&!CanChange&&sheet.Title=="Проверка пока не завершена"&&
            demo.readAttempts==previous+1&&demo.bindCount==10,
            "a receipt warning cannot turn an unexpected profile into a match");
        click(RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle));
        Lab.Require(copied.Contains("Квитанция на ПК может быть неполной")&&!copied.Contains("Профили сверены по USB"),
            "summary must not claim USB success for a stale device result");
        sheet.Dismiss();
        await Detect();
        Lab.Require(CanChange&&!busy&&demo.bindCount==10,"fresh read, no automatic write");

        demo.reconnectResult="receipt";
        previous=demo.readAttempts;
        await ExecuteDevice("bind","Проверка квитанции",new{},ObservedChoice("bind"));
        await wait(180);
        Lab.Require(sheet.Active&&sheet.Title=="Профили сверены, проверьте квитанцию"&&
            !adapterUncertain&&demo.readAttempts==previous+1&&demo.bindCount==11,
            "a receipt failure does not consume, bypass or repeat a USB observation");
        click(RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==CopyTitle));
        Lab.Require(copied.Contains("Профили сверены по USB")&&copied.Contains("Квитанция на ПК может быть неполной")&&
            !copied.Contains("MTN_cy")&&!copied.Contains("Data"),"both independent results in a redacted report");
        await shot("partial-pc-receipt",1);
        sheet.Dismiss();

        // The adapter already owns a final observation when Close wins on
        // screen. A pending shutdown may not start a fresh read or dialog.
        System.Windows.Application.Current.ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown;
        demo.reconnectResult="closeRace";
        previous=demo.readAttempts;
        // A dispatcher callback with higher priority than the queued Close
        // must not reopen an idle gap for the follow-up read.
        var savedContext=SynchronizationContext.Current;
        Task ending;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(
                Dispatcher,System.Windows.Threading.DispatcherPriority.Send));
            ending=ExecuteDevice("bind","Проверка закрытия",new{},ObservedChoice("bind"));
        }
        finally{SynchronizationContext.SetSynchronizationContext(savedContext);}
        await Until(()=>observingRestart&&strip.Message.StartsWith("Разблокируйте"),"wait before closing");
        Close();
        Lab.Require(waitingForClose&&observingRestart&&!closed,"window waits for command to unwind");
        await ending.WaitAsync(TimeSpan.FromSeconds(5));
        for(int i=0;i<100&&!closed;i++)await Task.Delay(30);
        Lab.Log($"Close during observation closed={closed} attempts={demo.readAttempts-previous} sheet={sheet.Active} stops={demo.stopCount}");
        Lab.Require(closed&&demo.readAttempts==previous&&demo.stopCount==2&&!sheet.Active&&
                    !waitingForClose&&!busy&&!writing&&demo.bindCount==12,
                    "no new read or modal after closing during a restart");
    }
}
#endif
