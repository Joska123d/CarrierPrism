using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// No touch on the device until the worker has rebuilt the exact operation and
// the user has accepted each fresh challenge. No "accept automatically" flag.
internal sealed partial class ShellWindow
{
    readonly StackPanel recoveryContent=Stack(),restoreChoices=Stack();
    readonly Dictionary<string,CheckBox> chosenLines=[];
    readonly Dictionary<string,ActionButton> repairs=[];
    readonly Border recoverIcon=Box("phoneCable","Accent","Tint",45,25);
    readonly TextBlock recoverHeading=Text("",19,"Ink",true,true);
    readonly TextBlock recoverSub=Body("");
    static readonly Dictionary<string,(string Title,string Button,string Note,bool Destructive)> Prompts=new()
    {
        ["INSTALL"]=("Установить профили?","Установить","После установки устройство перезагрузится. Не отключайте кабель до конца проверки.",false),
        ["RESET"]=("Сбросить привязки?","Сбросить","Сброс затронет отмеченные линии. После сброса могут измениться настройки сотовой связи.",true),
        ["RESTORE"]=("Вернуть профиль?","Вернуть","Возврат профиля и сброс привязки — разные операции. Привязка может сохраниться.",false),
        ["RETRY"]=("Повторить операцию?","Повторить","Проверьте состояние устройства. Повторная попытка выполняется только по вашему решению.",true),
        ["UPDATE"]=("Обновить привязки?","Обновить","Не отключайте кабель до конца проверки. Для отката сохраните эту версию CarrierPrism и папку Data.",false),
        ["ROLLBACK"]=("Откатить обновление?","Откатить","Будут использованы проверенные сохранённые пакеты. Не отключайте устройство.",true),
        ["FOREIGN"]=("SIM с другим кодом страны","Продолжить","Код страны одной из SIM отличается от кодов России и Беларуси. Проверьте линии и пакеты. Подтверждение записи будет на следующем шаге.",true),
        ["CLEAR"]=("Очистить кеш всех сборок?","Очистить","Удалятся скачанные копии для всех моделей. Встроенные профили, ZIP, избранное и данные для возврата сохранятся.",true),
        ["DELETE_PROFILES"]=("Удалить копии с ПК?","Удалить","Профили на устройстве, встроенные пакеты, избранное, ZIP и данные для возврата сохранятся.",true),
        ["DELETE_CACHE"]=("Удалить пакеты сборки?","Удалить","Удалятся скачанные пакеты этой сборки и их неполные копии. Профили на устройстве и данные для возврата сохранятся.",true)
    };

    async Task Confirm(Notification msg,long rev,DeviceIntent? intent)
    {
        bool local=operation is "delete" or "delete_profiles";
        var selected=removal;
        if(rev!=turn || !writing || decision!="" || closing || !ConfirmationCheck.Complete(msg) ||
           !Prompts.TryGetValue(msg.KindName,out var prompt) ||
           (operation=="delete")!=(msg.KindName is "CLEAR" or "DELETE_CACHE") ||
           (operation=="delete"&&msg.KindName!=storageConfirmation) ||
           (operation=="delete_profiles")!=(msg.KindName=="DELETE_PROFILES") ||
           (operation=="delete_profiles"&&(selected is not {Current:true}||msg.ProfileKeys==null||
            !selected.Keys.SequenceEqual(msg.ProfileKeys,StringComparer.Ordinal))) ||
           (!local && (filesOnly || connected==null || intent==null || !intent.Begin(operation,connected,msg))))
        {
            await bridge.Answer(msg.Id,msg.Nonce,false);return;
        }
        decision=msg.Nonce;
        bool approved=false;
        try
        {
            var content=Stack();
            bool rollback=msg.KindName=="ROLLBACK";
            if(connected!=null && !local)
            {
                content.Put(Text(deviceTitle.Text+"   ·   "+deviceOs.Text,14,"Secondary",true).Pad(0,0,0,12));
                var ids=Slots.Where(msg.Targets.ContainsKey).ToArray();
                foreach(string id in ids)
                {
                    if(!connected.Lines.TryGetValue(id,out var line))return;
                    var to=string.Join(" ",msg.Targets[id]).Trim();
                    if(msg.KindName=="RESET" && to=="")to="Штатный профиль не определён";
                    content.Put(ReviewLine(id,line,to,backup:msg.KindName is "INSTALL" or "UPDATE"));
                }
                if(rollback)content.Put(BoxedInfo(intent!.RollbackNotice(),"shield","Warning","WarningTint").Pad(0,2,0,10));
                if(msg.KindName is "INSTALL" or "RESTORE" or "UPDATE" or "ROLLBACK")
                    ShowPlanServers(content,ids.Select(id=>(id,(string?)msg.Servers.GetValueOrDefault(id,"Нет данных"))));
            }
            if(ConnectedTablet&&!local)
                content.Put(BoxedInfo("Поддержка iPad экспериментальная. На физическом планшете запись и возврат не проверялись. Может пропасть сотовая передача данных. Убедитесь, что есть резервная копия и доступ к Wi-Fi.","tablet","Warning","WarningTint").Pad(0,0,0,10));
            bool individual=operation=="delete_profiles";
            if(individual)RemovalReview(content,msg,selected!);
            if(!rollback)content.Put(BoxedInfo(prompt.Note,individual?"info":"shield",individual?"Accent":"Warning",individual?"Hint":"WarningTint").Pad(0,2,0,10));
            if(!individual)AddTranscript(content,msg,local?null:connected);
            string title=individual&&selected!.Items.Length==1?"Удалить копию с ПК?":prompt.Title;
            approved=await sheet.Decide(title,content,prompt.Button,prompt.Destructive,local?"remove":"shield",665,true);
            if(individual&&(!selected!.Current||removal!=selected))approved=false;
        }
        finally
        {
            if(decision==msg.Nonce)
            {
                decision="";
                approved=approved&&turn==rev&&busy&&writing&&!closing;
                if(!local)approved=intent!.Resolve(operation,connected,msg,approved);
                await bridge.Answer(msg.Id,msg.Nonce,approved);
            }
        }
    }
    static Border ReviewLine(string key,SimLine line,string to,Action? remove=null,bool backup=false)
    {
        var g=Cols(0,-1,0);
        g.Put(CarrierMark(line,true).Pad(0,0,13));
        var details=g.Put(Stack(),1);
        details.Put(Text($"{Slot(key)}   ·   {line.DisplayName}",14,"Ink",true,true));
        details.Put(Text(to=="Без изменений"?$"{line.Now}  ·  Без изменений":$"{line.Now}  →  {to}",13.5,"Secondary",false,true).Pad(0,5));
        if((backup||remove!=null)&&line.Now!="")
        {
            details.Put(Body("Для отката проверяется отдельно · "+line.Now,12.8).Pad(0,4));
            if(line.Original!=""&&line.Original!=line.Now)details.Put(Body("Исходный профиль в Data · "+line.Original,12.8).Pad(0,3));
        }
        if(remove!=null)g.Put(Icon("close","Убрать "+Slot(key)+" из плана",remove).Pad(6),2);
        return Card(g,14,"Subtle",12,null).Pad(0,0,0,10);
    }
    void ReviewPlan()
    {
        if(writing||!Connected||sheet.Active)return;
        var list=Stack();
        var device=connected!;
        var choices=new Dictionary<string,string>(plan);
        var reviewed=choices.ToDictionary(p=>p.Key,p=>profiles.Model.Row(p.Value)?.Data);
        bool StillCurrent()
        {
            if(!sheet.Owns(list))return false;
            if(ReferenceEquals(connected,device)&&device.Target?.Same(profiles.Model.Target)==true&&
                plan.Count==choices.Count&&choices.All(pair=>
                    plan.GetValueOrDefault(pair.Key)==pair.Value&&
                    device.Lines.GetValueOrDefault(pair.Key)?.Usable==true&&
                    profiles.Model.Row(pair.Value) is {Available:true,Data.Eligible:true} row&&
                    ReferenceEquals(reviewed[pair.Key],row.Data)))return true;
            sheet.Dismiss();
            Say("План или данные устройства изменились. Откройте план ещё раз и проверьте каждую SIM.","Warning");
            return false;
        }
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
        if(plan.Count==0)
        {
            list.Put(Text("Пока без изменений",17,"Ink",true));
            list.Put(Body("Выберите SIM и профиль в каталоге. При необходимости скачайте его, затем нажмите «В план». Повторите для второй линии или оставьте её как есть.",14).Pad(0,7,0,13));
        }
        var servers=new List<(string Slot,string? Host)>();
        foreach(var id in Slots)
        {
            if(connected?.Lines.GetValueOrDefault(id) is not {Usable:true} l)continue;
            var package=profiles.Model.Row(plan.GetValueOrDefault(id));
            list.Put(ReviewLine(id,l,package?.Caption??"Без изменений",package==null?null:()=>{
                if(!StillCurrent())return;
                plan.Remove(id);
                sheet.Hide();MarkerUpdate();ReviewPlan();
            }));
            if(package==null)continue;
            servers.Add((id,package.CanCompare?package.Data.Features.GetValueOrDefault(Handbook.Server):null));
            var network=Handbook.Manual.ById(OperatorIdentity.Line(l));
            if(network==null)continue;
            if(network.Id=="beeline"&&package.Name is "Ufone_pk" or "Algar_br")
                list.Put(BoxedInfo(Slot(id)+" · "+network.Alert,"warning","Danger","DangerTint").Pad(0,0,0,12));
            else if(network.Choices.FirstOrDefault(x=>x.Key==package.Name||x.Key==package.Name+"@"+package.Version) is {} option)
                list.Put(BoxedInfo(Slot(id)+" · "+network.Name+" · "+option.Risk,"info","Warning","WarningTint").Pad(0,0,0,12));
            else if(network.Id=="mts"&&package.Name=="Telia_dk"&&package.Version!="68.0")
                list.Put(BoxedInfo(Slot(id)+" · Для МТС России опыт с Telia_dk 68.0 не распространяется автоматически на версию "+package.Version+".","warning","Warning","WarningTint").Pad(0,0,0,12));
        }
        ShowPlanServers(list,servers);
        if(plan.Count>0)
        {
            list.Put(BoxedInfo("Пакет для отката сохраняется отдельно для каждой SIM. Совпадающие активные профили не отправляются повторно. Перед установкой вы увидите итоговый список.","shield"));
            var check=Btn("Проверить план",()=>{
                if(!StillCurrent()||!CanChange)return;
                var handle=device.Handle;
                var expected=choices.ToDictionary(p=>p.Key,p=>profiles.Model.Row(p.Value)?.Caption);
                sheet.Hide();
                if(expected.Count==0||expected.Values.Any(string.IsNullOrEmpty))
                {
                    Say("Состав плана изменился. Проверьте выбранные профили.","Warning");return;
                }
                _=ExecuteDevice("bind","Проверяем план установки",new{handle,choices},intent:new(device,"INSTALL",expected));
            },"verified","Primary");
            check.IsEnabled=CanChange;
            buttons.Add(check);
        }
        sheet.ShowContent("План установки",list,buttons,"sim",635);
    }

    async Task ExecuteDevice(string op,string title,object parameters,string? action=null,DeviceIntent? intent=null)
    {
        if(!CanChange||sheet.Active)return;
        var previous=connected;
        var oldPlan=new Dictionary<string,string>(plan);
        var priorSlot=slot;
        var result=await Run<DeviceResult>(op,title,parameters,reportOperation:action,intent:intent);
        if(closing)return;
        var note=result?.Message??lastError;
        string status=result?.Status??"failed";
        bool awaiting=status=="reported";
        bool cancelled=status=="cancelled";
        if(result?.TrustDenied==true)trustPaused=true;
        bool returnIssue=result?.ReturnIssue==true&&!trustPaused;
        bool localIssue=(result?.LocalIssue==true||returnIssue)&&!trustPaused;
        bool uncertain=trustPaused||localIssue||status is "unconfirmed" or "verified" || adapterUncertain;
        bool matched=false;
        var checkPhase=returnIssue?"partial-return":localIssue?"local-receipt":lastReconnectPhase;
        // The authorization was consumed. Only a separate, one-use USB observation
        // from the same worker can establish which profiles the phone reports now.
        adapterUncertain=true;
        if(!uncertain&&!closing&&result!=null&&!sheet.Active)
        {
            await ReadPhone(true,true);
            if(closing)return;
            if(cancelled && connected is {} same && previous?.Session==same.Session &&
               same.Target?.Same(previous.Target)==true && same.Context!="" && same.Context==previous.Context)
            {
                if(same.Lines.ContainsKey(priorSlot))slot=priorSlot;
                foreach(var (key,val) in oldPlan)
                    if(profiles.Model.Row(val) is {Available:true,Data.Eligible:true})plan[key]=val;
                MarkerUpdate();
            }
            if(awaiting)
            {
                var proof=connected?.Observation;
                bool correlated=proof!=null&&result.Token.Length>=24&&proof.Token==result.Token
                                &&connected?.Target?.Same(previous?.Target)==true;
                matched=correlated&&proof!.Matched&&string.IsNullOrEmpty(proof.Reason)&&connected!.Ready;
                if(correlated&&!string.IsNullOrEmpty(proof!.Reason))checkPhase=proof.Reason;
                uncertain=!matched;
                note=matched?(op=="reset"?"Журнал устройства сообщил о сбросе. По USB виден ожидаемый профиль.":
                    "Повторное чтение по USB показало выбранные профили."):
                    "Результат не подтверждён. Не отправляйте пакет повторно до проверки.";
                if(correlated&&proof!.Reason is "companion-changed" or "companion-unknown")
                    note=proof.Reason=="companion-changed"
                        ?"Выбранный профиль совпал. После перезагрузки изменилось имя или версия профиля другой SIM. Причина неизвестна. Не повторяйте операцию."
                        :"Выбранный профиль совпал. Проверить другую SIM не удалось. Не повторяйте операцию.";
                if(correlated)note+="\n\n"+proof!.Details;
                else note+="\n\nСверить устройство и SIM не удалось. Обновите сведения об устройстве.";
                if(op=="restore")note+="\n\nВозврат пакета не удаляет привязку автоматически.";
                if(matched)note+="\n\nСверьте каждую SIM в «Настройки → Основные → Об этом устройстве». Если отображается другой профиль, сохраните папку Data и журнал.";
            }
            else if(!Connected)note+=" Состояние устройства не удалось прочитать повторно. Нажмите «Обновить».";
        }
        else
        {
            if(trustPaused)Disconnect("Нет доверия",TrustPauseHint);
            else if(localIssue)Disconnect("Проверьте Data","Сохраните папку и прочитайте устройство по USB.");
            else Disconnect("Проверьте USB","Операция завершена. Прочитайте устройство по USB.");
            if(status=="verified")note="Отсутствует результат повторной проверки. Сверьте данные на устройстве.";
        }
        if(trustPaused)
        {
            checkPhase="denied";
            if(result?.TrustDenied!=true)note=TrustPauseHint+" До проверки не повторяйте отправку.";
        }
        if(uncertain)
        {
            adapterUncertain=true;
            plan.Clear();
            // The token for the attempted write is spent. On dismissal the
            // next watch cycle must read again even if the USB id is unchanged.
            lastState="recheck";lastUsb="";
        }
        UpdateAccess();
        string color=matched?"Good":uncertain?"Warning":status is "unchanged" or "cancelled"?"Muted":"Danger";
        Say(note,color);
        SupportReport? problem=null;
        if(!cancelled&&!matched&&result!=null&&status!="unchanged")
        {
            problem=RememberProblem(uncertain
                ?SupportReport.Unconfirmed(action??op,previous?.Target,checkPhase,stoppedObservation)
                :SupportReport.Rejected(action??op,previous?.Target,note));
            if(uncertain)deviceProblem=problem;
        }
        if(!cancelled&&!sheet.Active)
        {
            if(matched||uncertain)
            {
                var content=Stack(Body(note,14,"Secondary"));
                if(matched)content.Put(ServiceCheck(ConnectedTablet).Pad(0,14));
                if(matched)
                    sheet.ShowContent("Профили сверены по USB",content,
                        [Btn("Закрыть",sheet.Dismiss,style:"Primary")],"verified",640);
                else
                {
                    content.Put(BoxedInfo("Сверьте название профиля для каждой SIM в «Настройки → Основные → Об этом устройстве». Чтение по USB не меняет профили.","info").Pad(0,14));
                    var actions=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
                    if(problem!=null)actions.Add(CopyReportButton(problem));
                    actions.Add(Btn("Прочитать по USB",()=>{sheet.Hide();_=RefreshExplicit();},"refresh","Primary"));
                    sheet.ShowContent(returnIssue?"Установка остановлена":localIssue?"Проверьте данные на ПК":"Проверка пока не завершена",content,actions,"warning",635);
                }
            }
            else if(problem!=null)ExplainProblem("Операция не завершена",note,problem);
            else sheet.Explain(status=="unchanged"?"Без изменений":"Операция не завершена",note,color=="Muted"?"info":"warning");
        }
    }
    UIElement MakeRecovery()
    {
        var page=Stack();
        var banner=Cols(0,-1);
        banner.Put(recoverIcon.Pad(0,0,17));
        banner.Put(Stack(recoverHeading,recoverSub.Pad(0,5)),1);
        page.Put(Card(banner,21).Pad(0,0,0,14));
        page.Put(SnapshotCard());
        page.Put(recoveryContent);
        var lines=Stack();
        lines.Put(Text("Выбор SIM",17,"Ink",true));
        lines.Put(Body("Отметьте линии для возврата профиля или сброса привязки. История в Data может устареть после замены eSIM или сброса устройства.").Pad(0,5,0,8));
        lines.Put(restoreChoices);
        recoveryContent.Put(Card(lines,20).Pad(0,0,0,14));
        void Row(string op,string icon,string text,string label,string hint,Action action,bool danger=false)
        {
            var g=Cols(0,-1,0);
            g.Put(Box(icon,danger?"Danger":"Accent",danger?"DangerTint":"Hint",39,20).Pad(0,0,15));
            g.Put(Stack(Text(text,15.5,"Ink",true,true),Body(hint,13.5).Pad(0,4)),1);
            var b=Btn(label,action).Pad(18);
            if(danger)b.Ink("Danger");
            b.VerticalAlignment=VerticalAlignment.Center;
            repairs[op]=g.Put(b,2);
            recoveryContent.Put(Card(g,18).Pad(0,0,0,10));
        }
        Row("restore","restore","Вернуть исходный профиль","Вернуть…","Программа проверит сохранённый профиль и возможность его возврата. Привязка может остаться.",()=>Repair("restore"));
        Row("reset","remove","Сбросить привязку","Сбросить…","Система заново выберет профиль. Сброс не устанавливает сохранённый пакет и не гарантирует удаление привязок других программ.",()=>Repair("reset"),true);
        recoveryContent.Put(Text("Версии привязанных профилей",18,"Ink",true,true).Pad(1,13,0,11));
        Row("updates","refresh","Проверить обновления","Проверить","Найти более новые подписанные пакеты. Выбор линий доступен после проверки.",()=>_=Prepare("updates"));
        Row("rollback","back","Откатить обновление","Проверить","Проверить, для каких линий сохранилась подходящая предыдущая версия.",()=>_=Prepare("rollback"));
        return Scroll(page);
    }
    void RenderRecovery()
    {
        chosenLines.Clear();restoreChoices.Children.Clear();
        bool available=Connected&&connected!.Ready&&connected.Summary!=null&&!adapterUncertain;
        recoverIcon.Child=Glyph(ConnectedTablet?"tablet":available?"phoneOK":Connected?"device":"phoneCable",25,"Accent").Center();
        recoverHeading.Text=available?deviceTitle.Text+"   ·   "+deviceOs.Text:Connected?"Обновите каталог":"Подключите iPhone или iPad";
        recoverSub.Text=available&&ConnectedTablet?
            "iPad Cellular · экспериментальная поддержка. Можно вернуть точный исходный пакет из этой же сборки. Сброс привязки и откат между сборками не проверены и отключены.":
            available?"Перед изменениями вы увидите точный список действий. Не отключайте устройство до завершения проверки.":
            "Для работы с привязками нужны сведения об устройстве и каталог его текущей сборки.";
        if(connected!=null)
        {
            foreach(var (key,line) in connected.Lines.Where(p=>p.Value.Usable))
            {
                var g=Cols(0,0,-1);
                var c=chosenLines[key]=g.Put(new CheckBox{VerticalAlignment=VerticalAlignment.Center}.NameAs(Slot(key)+" "+line.DisplayName));
                g.Put(CarrierMark(line,true).Pad(14,0,12),1);
                var t=g.Put(Stack(Text(Slot(key)+"   ·   "+line.DisplayName+"   ·   USB · "+line.Now,14,"Ink",true,true)),2);
                t.Put(Body("По каталогу "+connected.Target?.SystemName+" · "+(line.Native==""?"нет данных":line.Native),13).Pad(0,3));
                t.Put(Body(line.Original!=""?"Исходный профиль в Data · "+line.Original:"В Data нет сохранённого исходного профиля.",13).Pad(0,2));
                if(line.History!="")t.Put(Body("История · "+line.History,13,"Secondary").Pad(0,2));
                t.Cursor=Cursors.Hand;t.MouseLeftButtonUp+=(_,_)=>{if(c.IsEnabled)c.IsChecked=c.IsChecked!=true;};
                c.Checked+=(_,_)=>SetRepairAccess();c.Unchecked+=(_,_)=>SetRepairAccess();
                restoreChoices.Put(g.Pad(0,12,0,4));
            }
        }
        if(chosenLines.Count==0)restoreChoices.Put(Text("Нет доступных линий",14,"Muted").Pad(0,10));
        SetRepairAccess();
    }
    void SetRepairAccess()
    {
        if(openSnapshot!=null)openSnapshot.IsEnabled=ready&&!busy&&!closing&&!writing;
        foreach(var (op,b) in repairs)b.IsEnabled=CanChange&&(!ConnectedTablet||op=="restore")&&(op is "updates" or "rollback"||chosenLines.Values.Any(c=>c.IsChecked==true));
        foreach(var c in chosenLines.Values)c.IsEnabled=CanChange;
    }
    void Repair(string op)
    {
        if(!CanChange||operation!=""||ConnectedTablet&&op!="restore")return;
        var slots=chosenLines.Where(k=>k.Value.IsChecked==true).Select(k=>k.Key).ToArray();
        if(slots.Length==0)return;
        var intent=new DeviceIntent(connected!,op=="restore"?"RESTORE":"RESET",slots.ToDictionary(k=>k,_=>(string?)null));
        _=ExecuteDevice(op,op=="restore"?"Проверяем возврат профилей":"Проверяем сброс привязок",new{handle=connected!.Handle,slots},intent:intent);
    }
    async Task Prepare(string task)
    {
        if(ConnectedTablet)return;
        if(!CanChange||sheet.Active)return;
        var device=connected!;
        var handle=device.Handle;
        string title=task=="updates"?"Обновление профилей":"Откат обновления";
        var update=await Run<UpdatePlan>(task,title,new{handle});
        if(update==null||closing||!CanChange||!ReferenceEquals(connected,device)||connected!.Handle!=handle)return;
        var body=Stack();
        var options=new Dictionary<string,CheckBox>();
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
        var next=Btn("Проверить выбор",()=>{
            if(!CanChange||!ReferenceEquals(connected,device)||handle!=connected!.Handle)
            {
                sheet.Dismiss();
                Say("Данные устройства изменились. Повторите проверку профилей.","Warning");
                return;
            }
            var slots=options.Where(k=>k.Value.IsChecked==true).Select(k=>k.Key).ToArray();
            if(slots.Length==0)return;
            sheet.Hide();
            var expected=update.Choices.Where(p=>slots.Contains(p.Slot)).ToDictionary(p=>p.Slot,p=>(string?)p.Proposed);
            var resume=update.Choices.Where(p=>p.Resume && expected.ContainsKey(p.Slot)).Select(p=>p.Slot);
            _=ExecuteDevice("apply",title,new{handle,ticket=update.Ticket,slots},task,
                new(device,task=="updates"?"UPDATE":"ROLLBACK",expected,resume));
        },"verified","Primary");next.IsEnabled=false;
        void Enable()=>next.IsEnabled=options.Values.Any(v=>v.IsChecked==true);
        if(task=="updates"&&update.Choices.Length>0)
            body.Put(BoxedInfo("Для отката сохраните эту версию CarrierPrism и папку Data. Прежние версии не читают новые точки отката. После записи не заменяйте Data старой копией.",
                "shield","Accent","Hint").Pad(0,0,0,12));
        foreach(var pick in update.Choices)
        {
            var g=Cols(0,-1);
            var titleLine=Slot(pick.Slot)+" · "+device.Lines[pick.Slot].DisplayName;
            var check=options[pick.Slot]=g.Put(new CheckBox{VerticalAlignment=VerticalAlignment.Center}
                .NameAs(titleLine+", "+pick.Current+" → "+pick.Proposed));
            var description=g.Put(Stack(Text(titleLine,14.5,"Ink",true,true),Body($"{pick.Current} → {pick.Proposed}",14,"Secondary").Pad(0,4)).Pad(14),1);
            check.Checked+=(_,_)=>Enable();check.Unchecked+=(_,_)=>Enable();
            description.Cursor=Cursors.Hand;description.MouseLeftButtonUp+=(_,_)=>check.IsChecked=check.IsChecked!=true;
            if(pick.Resume)description.Put(Body("Сброс подтверждён. Осталось вернуть сохранённый профиль.",13.5,"Warning"));
            foreach(string delta in pick.Changes)description.Put(Body(delta,13).Pad(0,3));
            body.Put(Card(g,15,"Subtle",11,null).Pad(0,0,0,10));
        }
        if(update.Blockers.Length>0||options.Count==0||update.Notes.Any(SupportReport.MissingHistory))
        {
            var report=SupportReport.Plan(task,device.Target,update);
            if(update.Blockers.Length>0||update.Notes.Any(SupportReport.MissingHistory))RememberProblem(report);
            buttons.Add(CopyReportButton(report));
        }
        if(options.Count>0)buttons.Add(next);
        else body.Put(Text("Нет доступных изменений",16,"Ink",true).Pad(0,0,0,8));
        foreach(string reason in update.Blockers)body.Put(Body(reason,13.5,"Warning").Pad(0,5));
        foreach(string note in update.Notes)body.Put(Body(note,13.5).Pad(0,5));
        Say(title+" · доступно изменений — "+options.Count,"Muted");
        sheet.ShowContent(title,body,buttons,"restore",655);
    }
}
