using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// No touch on the device until the worker has rebuilt the exact operation and
// the user has accepted each fresh challenge. No "accept automatically" flag.
internal sealed partial class ShellWindow
{
    const string ReturnCompatibility =
        "Для отката профиля сохраните CarrierPrism и папку Data вместе. Новые точки возврата читаются с версии 8.10.0. " +
        "В 8.9.0 они могут выглядеть повреждёнными. После записи не заменяйте Data старой копией.";
    readonly StackPanel recoveryContent=Stack(),restoreChoices=Stack();
    readonly Dictionary<string,CheckBox> chosenLines=[];
    readonly Dictionary<string,ActionButton> repairs=[];
    readonly Dictionary<string,TextBlock> repairHints=[];
    readonly StackPanel boundVersions=Stack(),automaticChoice=Stack();
    readonly TextBlock repairScope=Body("");
    readonly Border recoverIcon=Box("phoneCable","Accent","Tint",45,25);
    readonly TextBlock recoverHeading=Text("",19,"Ink",true,true);
    readonly TextBlock recoverSub=Body("");
    static readonly Dictionary<string,(string Title,string Button,string Note,bool Destructive)> Prompts=new()
    {
        ["INSTALL"]=("Установить профили?","Установить","После установки устройство перезагрузится. Не отключайте кабель до конца проверки.",false),
        ["RESET"]=("Сбросить привязки?","Сбросить","CarrierPrism запросит сброс IPCC только для выбранных SIM. Проверьте каждую строку. Сама eSIM сохранится. Настройки сотовой связи могут измениться. Не отключайте кабель до конца проверки.",true),
        ["RESTORE"]=("Вернуть профиль?","Вернуть","Установится указанный пакет по исходной записи в Data. Привязка может сохраниться. Сверьте версию и оставьте кабель подключённым до конца проверки.",false),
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
        if(rev==turn&&decision!="")
        {
            // A second challenge cannot grant the first request another chance.
            intent?.Invalidate();
            bool duplicate=decision==msg.Nonce;
            if(sheet.Critical)sheet.Dismiss();
            if(!duplicate)await bridge.Answer(msg.Id,msg.Nonce,false);
            return;
        }
        if(rev!=turn || !writing || decision!="" || closing || !ConfirmationCheck.Complete(msg) ||
           !Prompts.TryGetValue(msg.KindName,out var prompt) ||
           (operation=="delete")!=(msg.KindName is "CLEAR" or "DELETE_CACHE") ||
           (operation=="delete"&&!MatchesDiskDecision(msg)) ||
           (operation=="delete_profiles")!=(msg.KindName=="DELETE_PROFILES") ||
           (operation=="delete_profiles"&&(selected is not {Current:true}||msg.CacheTarget!=selected.Target||msg.ProfileKeys==null||
            !selected.Keys.SequenceEqual(msg.ProfileKeys,StringComparer.Ordinal))) ||
           (!local && (filesOnly || connected==null || intent==null || adapterUncertain || trustPaused ||
               waitingForClose || closed || (ConnectedTablet&&operation is "apply" or "reset") ||
               !intent.Begin(operation,connected,msg))))
        {
            await bridge.Answer(msg.Id,msg.Nonce,false);return;
        }
        decision=msg.Nonce;
        bool approved=false,interrupted=false;
        string originalOp=operation;
        bool english=Locale.English;
        void Revoke()
        {
            interrupted=true;
            if(decision==msg.Nonce&&sheet.Critical)sheet.Dismiss();
        }
        void LostWindow(object? sender,EventArgs args)=>Revoke();
        Deactivated+=LostWindow;
        Locale.Changed+=Revoke;
        try
        {
            var content=Stack();
            bool rollback=msg.KindName=="ROLLBACK";
            if(!local)content.Put(RiskNotice(rollback?intent!.RollbackNotice(english):null).Pad(0,0,0,12));
            if(connected!=null && !local)
            {
                content.Put(Text(deviceTitle.Text+"   ·   "+deviceOs.Text,14,"Secondary",true).Pad(0,0,0,12));
                var ids=Slots.Where(msg.Targets.ContainsKey).ToArray();
                foreach(string id in ids)
                {
                    if(!connected.Lines.TryGetValue(id,out var line))return;
                    var to=string.Join(" ",msg.Targets[id]).Trim();
                    if(msg.KindName=="RESET")
                    {
                        if(to=="")to=Locale.Choose("Штатный профиль не определён","Stock profile not identified");
                        else if(msg.Targets[id] is [var profile,"0"])
                            to=profile+" · "+Locale.Choose("Версия неизвестна","Version unknown");
                    }
                    if(msg.KindName=="RESET")content.Put(ResetLine(id,line,to,msg.Targets[id] is ["",""] or [_,"0"]));
                    else content.Put(ReviewLine(id,line,to,backup:msg.KindName is "INSTALL" or "UPDATE",
                        tight:rollback&&ids.Length>1&&ActualHeight<660));
                }
                if(msg.KindName is "INSTALL" or "RESTORE" or "UPDATE" or "ROLLBACK")
                    ShowPlanServers(content,ids.Select(id=>(id,(string?)msg.Servers.GetValueOrDefault(id,"Нет данных"))));
            }
            if(ConnectedTablet&&!local)
                content.Put(BoxedInfo("На физическом iPad запись и возврат не проверялись. Может пропасть сотовая передача данных. Убедитесь, что есть резервная копия и доступ к Wi-Fi.","tablet","Warning","WarningTint").Pad(0,0,0,10));
            bool individual=operation=="delete_profiles";
            if(local)ShowLocalScope(content,msg);
            if(individual)RemovalReview(content,selected!);
            if(msg.KindName=="RESET")
                content.Put(Body(Locale.Choose(
                    "Сама eSIM сохранится. Настройки связи могут измениться. Оставьте кабель подключённым до конца проверки.",
                    "Your eSIM will stay on the device. Cellular settings may change. Leave the cable connected until the check finishes."),13,"Secondary"));
            else if(!rollback)content.Put(BoxedInfo(prompt.Note,individual?"info":"shield",individual?"Accent":"Warning",individual?"Hint":"WarningTint").Pad(0,2,0,10));
            if(!local)AddTranscript(content,msg,connected);
            string title=individual&&selected!.Items.Length==1?"Удалить копию с ПК?":prompt.Title;
            approved=await sheet.Decide(title,content,prompt.Button,prompt.Destructive,local?"remove":"shield",665,true,
                pinned:msg.KindName=="RESET"?ResetScope(false):null);
            if(individual&&(!selected!.Current||removal!=selected))approved=false;
            if(operation=="delete"&&!MatchesDiskDecision(msg))approved=false;
        }
        finally
        {
            Deactivated-=LostWindow;
            Locale.Changed-=Revoke;
            if(decision==msg.Nonce)
            {
                decision="";
                approved=approved&&!interrupted&&english==Locale.English&&originalOp==operation&&
                    turn==rev&&busy&&writing&&!closing&&!waitingForClose&&!closed&&IsActive&&IsVisible&&
                    WindowState!=WindowState.Minimized&&ConfirmationCheck.Complete(msg);
                if(!local)approved=intent!.Resolve(operation,connected,msg,
                    approved&&!filesOnly&&!trustPaused&&!adapterUncertain);
                await bridge.Answer(msg.Id,msg.Nonce,approved);
            }
        }
    }
    // Device logs and the independent USB read verify the IPCC operation.
    // They cannot attest to the removal of an older per-SIM AirLift rule.
    static Border ResetScope(bool observed)
    {
        string L(string ru,string en)=>Locale.Choose(ru,en);
        var text=observed?
            L("Проверены сброс IPCC и активный профиль. Снятие AirLift этим не подтверждено. Не повторяйте сброс для проверки.",
              "The IPCC reset and active profile were verified. This does not confirm AirLift removal. Do not retry to test it."):
            L("Сброс IPCC не доказывает снятие AirLift. Если нужна только отмена старого правила, отмените запрос.",
              "An IPCC reset does not prove AirLift removal. Cancel if you only want to remove the old rule.");
        return BoxedInfo(text,"info",observed?"Accent":"Warning",observed?"Hint":"WarningTint");
    }

    static Border ResetLine(string key,SimLine line,string to,bool uncertain)
    {
        var grid=Cols(0,-1);
        grid.Put(CarrierMark(line,true).Pad(0,0,11));
        var details=grid.Put(Stack(),1);
        details.Put(Text(Slot(key)+"   ·   "+line.DisplayName,14,"Ink",true,true));
        details.Put(Body(AssignmentReading.Active(line)+"  →  "+to,13.5,"Secondary").Pad(0,2));
        if(line.HistoryState=="pending")
            details.Put(Body(Locale.Choose("Предыдущая операция не подтверждена. Сначала обновите данные по USB.",
                "The previous operation is unconfirmed. Refresh over USB first."),13,"Warning").Pad(0,4));
        if(uncertain)
            details.Put(Body(Locale.Choose("Точное совпадение после сброса подтвердить не получится.",
                "An exact match cannot be verified after reset."),13,"Warning").Pad(0,4));
        return Card(grid,11,"Subtle",12,null).Pad(0,0,0,8);
    }

    static Border ReviewLine(string key,SimLine line,string to,Action? remove=null,bool backup=false,bool tight=false)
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
        var row=Card(g,14,"Subtle",12,null);
        if(tight)row.Padding=new Thickness(12,5,12,5);
        return row.Pad(0,0,0,tight?6:10);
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
            var file=package.CanCompare&&package.Data.Features.Count>0?GuideFile.From(package):null;
            string access="";
            if(SetupSession.Capture(device,id) is {} ctx)
            {
                var context=Conditions(ctx);
                if(context!=default)
                {
                    string where=context.Area==UseArea.Unspecified?"":LineConditions.Label(context.Area);
                    string advice=context.Porting?"Дождитесь завершения переноса номера. Проверьте обычные звонки и SMS до смены профиля.":
                        context.Away(GuidedSetup.Network(ctx.Line))?"Уточните доступность услуг и стоимость связи в поездке.":"";
                    string summary=string.Join(" · ",new[]{Slot(id),where,advice}.Where(x=>x!=""));
                    list.Put<System.Windows.FrameworkElement>(context.Porting?BoxedInfo(summary,"warning","Warning","WarningTint").Pad(0,0,0,10):
                        Body(summary,13.7,"Secondary").Pad(0,0,0,10));
                }
                var wishes=Wishes(ctx);
                var baseline=SetupBaseline.Resolve(ctx,profiles.Model.Rows);
                bool sample=baseline.File!=null&&baseline.Row is not {CanCompare:true,Data.Features.Count:>0};
                access=SetupFacts.PlanAccess(baseline.File,file,sample,(wishes&LineWish.Tether)!=0);
                if(wishes is not LineWish.None)
                {
                    var facts=SetupBenefits.Read(ctx.Firmware.Tablet,wishes,baseline.File,file);
                    var comparisons=list.Put(Stack().Pad(0,0,0,10));
                    WishSummary(comparisons,facts);
                }
            }
            servers.Add((id,package.CanCompare?package.Data.Features.GetValueOrDefault(Handbook.Server):null));
            var network=Handbook.Manual.ById(OperatorIdentity.Line(l));
            if(package.Data.IncomingNotice(network?.Id,device.Target?.Tablet==true) is {} incoming)
                list.Put(BoxedInfo(Slot(id)+" · "+incoming,"warning","Danger","DangerTint").Pad(0,0,0,12));
            else if(network!=null&&network.Choices.Any(x=>x.Key==package.Name||x.Key==package.Name+"@"+package.Version))
            {
                string risk=SetupFacts.Risk(network,file,device.Target?.Tablet==true,includeAddress:false);
                if(device.Target?.Tablet!=true&&file?.Field("VoWiFi в роуминге")=="Выключено")
                    risk="В профиле выключены звонки по Wi-Fi в роуминге. "+risk;
                if(access.Length>0)risk+=" "+access;
                list.Put(BoxedInfo(Slot(id)+" · "+l.DisplayName+" · "+risk,"info","Warning","WarningTint").Pad(0,0,0,12));
                continue;
            }
            else if(network?.Id=="mts"&&package.Name=="Telia_dk"&&package.Version!="68.0")
                list.Put(BoxedInfo(Slot(id)+" · Для МТС России опыт с Telia_dk 68.0 не распространяется автоматически на версию "+package.Version+".","warning","Warning","WarningTint").Pad(0,0,0,12));
            if(access.Length>0)list.Put(Body(Slot(id)+" · "+access,13.7,"Secondary").Pad(0,0,0,12));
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

    static bool DeclinedLinesMatch(CatalogData previous,CatalogData next,string operation,
        IReadOnlyDictionary<string,string> draft)
    {
        if(SameLineSet(previous,next))return true;
        if(operation!="bind"||previous.Lines.Count!=next.Lines.Count)return false;
        foreach(var (id,prior) in previous.Lines)
        {
            if(!next.Lines.TryGetValue(id,out var line))return false;
            if(SameLineReading(prior,line))continue;
            // Preparing a first installation saves the current profile locally,
            // before the user answers. Only that specific transition on a
            // selected line can keep the draft. It never keeps authorization.
            if(!draft.ContainsKey(id)||!prior.Usable||prior.Identified!=true||
               prior.BaselineState!="missing"||prior.Original!=""||
               prior.HistoryState!=""||prior.History!=""||
               string.IsNullOrWhiteSpace(prior.Profile)||string.IsNullOrWhiteSpace(prior.Version)||
               ConfirmationCheck.General(prior.Profile)||
               !SameLineReading(prior with{BaselineState="saved",Original=prior.Now},line))return false;
        }
        return true;
    }

    async Task ExecuteDevice(string op,string title,object parameters,DeviceIntent intent,string? action=null)
    {
        if(!CanChange||sheet.Active)return;
        var previous=connected;
        var oldPlan=new Dictionary<string,string>(plan);
        var oldRows=oldPlan.ToDictionary(item=>item.Key,item=>profiles.Model.Row(item.Value)?.Data);
        var priorSlot=slot;
        var result=await Run<DeviceResult>(op,title,parameters,reportOperation:action,intent:intent);
        if(closing||waitingForClose)return;
        var note=result?.Message??lastError;
        string status=result?.Status??"failed";
        bool awaiting=status=="reported";
        bool receiptIssue=result?.ReceiptIssue==true;
        bool cancelled=status=="cancelled";
        if(result?.TrustDenied==true)trustPaused=true;
        bool returnIssue=result?.ReturnIssue==true&&!trustPaused;
        bool localIssue=(result?.LocalIssue==true||returnIssue)&&!trustPaused;
        bool uncertain=trustPaused||localIssue||status is "unconfirmed" or "verified" || adapterUncertain;
        bool matched=false;
        bool returnMismatch=op=="reset"&&result?.ProfileMismatch==true;
        var checkPhase=returnIssue?"partial-return":localIssue?"local-receipt":returnMismatch?"version":lastReconnectPhase;
        // The authorization was consumed. Only a separate, one-use USB observation
        // from the same worker can establish which profiles the phone reports now.
        adapterUncertain=true;
        if(!uncertain&&!closing&&result!=null&&!sheet.Active)
        {
            await ReadPhone(true,true);
            if(closing)return;
            if(cancelled)
            {
                // A new handle is normal after a cancelled preview. Recover the
                // draft as a whole only if every line and selected entry agrees.
                plan.Clear();
                if(CanChange&&connected is {} same&&SameDeviceContext(previous,same)&&DeclinedLinesMatch(previous!,same,op,oldPlan)&&
                   same.Target?.Same(profiles.Model.Target)==true&&oldPlan.All(item=>
                       same.Lines.GetValueOrDefault(item.Key)?.Usable==true&&oldRows[item.Key] is {} prior&&
                       profiles.Model.Row(item.Value) is {Available:true,Data.Eligible:true} now&&prior.SameEntry(now.Data)))
                {
                    if(same.Lines.GetValueOrDefault(priorSlot)?.Usable==true)slot=priorSlot;
                    foreach(var (key,val) in oldPlan)plan[key]=val;
                }
                else if(oldPlan.Count!=0)note+=" Не удалось подтвердить прежний состав плана. Выберите профили заново.";
                if(Connected)MarkerUpdate();
            }
            if(awaiting)
            {
                var proof=connected?.Observation;
                bool correlated=proof!=null&&proof.Token==result.Token
                                &&connected?.Target?.Same(previous?.Target)==true;
                matched=correlated&&proof!.Matched&&string.IsNullOrEmpty(proof.Reason)&&connected!.Ready
                        &&intent.AgreesWith(connected);
                if(correlated&&!string.IsNullOrEmpty(proof!.Reason))checkPhase=proof.Reason;
                uncertain=!matched;
                returnMismatch=correlated&&op is ("reset" or "restore")&&proof is {Matched:false,Reason:"version"};
                note=matched?(op=="reset"?"Журнал устройства сообщил о сбросе. По USB виден ожидаемый профиль.":
                    "Повторное чтение по USB показало выбранные профили."):
                    returnMismatch?"По USB не удалось подтвердить ожидаемый профиль. Не повторяйте отправку до проверки.":
                    "Результат не подтверждён. Не отправляйте пакет повторно до проверки.";
                if(correlated&&proof!.Reason=="profile-unknown")
                    note="Недостаточно данных о профиле выбранной SIM. Дождитесь регистрации в сети и нажмите «Прочитать по USB». Не повторяйте отправку.";
                if(correlated&&proof!.Reason is "companion-changed" or "companion-unknown")
                    note=proof.Reason=="companion-changed"
                        ?"Выбранный профиль совпал. После перезагрузки изменилось имя или версия профиля другой SIM. Причина неизвестна. Не повторяйте операцию."
                        :"Выбранный профиль совпал. Проверить другую SIM не удалось. Не повторяйте операцию.";
                if(correlated&&(!proof!.Matched||matched))note+="\n\n"+proof!.Details;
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
        if(op=="reset"&&!cancelled&&uncertain&&!trustPaused&&!localIssue)
            note+="\n\n"+Locale.Choose("Сброс IPCC не подтверждает снятие AirLift. Сохраните историю исходной программы и сверьте обе SIM по USB. Не удаляйте eSIM и не повторяйте сброс вслепую.",
                "An IPCC reset does not confirm AirLift removal. Keep the original app’s history and check both lines over USB. Do not delete the eSIM or keep retrying.");
        if(receiptIssue)
        {
            // The follow-up read can replace the original message. Show the
            // local result independently, including when USB confirmed a match.
            const string failedStep="Не удалось сохранить один из этапов операции в квитанции на ПК.";
            if(!note.Contains(failedStep,StringComparison.Ordinal))note+="\n\n"+failedStep;
            note+="\nСохраните папку Data. Проверьте свободное место и права записи. Не повторяйте отправку ради квитанции.";
        }
        string color=receiptIssue?"Warning":matched?"Good":uncertain?"Warning":status is "unchanged" or "cancelled"?"Muted":"Danger";
        Say(note,color);
        SupportReport? problem=null;
        if(!cancelled&&(!matched||receiptIssue)&&result!=null&&status!="unchanged")
        {
            var report=matched ?SupportReport.CheckedProfiles(action??op,previous?.Target)
                :uncertain?SupportReport.Unconfirmed(action??op,previous?.Target,checkPhase,stoppedObservation)
                :SupportReport.Rejected(action??op,previous?.Target,note);
            problem=RememberProblem(receiptIssue?report.WithReceiptWarning():report);
            if(uncertain)deviceProblem=problem;
        }
        if(!cancelled&&!sheet.Active)
        {
            if(matched||uncertain)
            {
                var content=Stack(Body(note,14,"Secondary"));
                if(op=="reset"&&matched)content.Put(ResetScope(true).Pad(0,14));
                if(matched)content.Put(ServiceCheck(ConnectedTablet).Pad(0,14));
                if(matched&&receiptIssue&&problem!=null)
                    sheet.ShowContent("Профили сверены, проверьте квитанцию",content,
                        [CopyReportButton(problem),Btn("Закрыть",sheet.Dismiss,style:"Primary")],"warning",640);
                else if(matched)
                    sheet.ShowContent("Профили сверены по USB",content,
                        [Btn("Закрыть",sheet.Dismiss,style:"Primary")],"verified",640);
                else
                {
                    var advice=returnMismatch
                        ?"Сверьте по USB название и версию профиля каждой SIM. Не удаляйте eSIM без указания оператора. Для замены может понадобиться СМС на действующую линию."
                        :"Сверьте сведения о каждой SIM в «Настройки → Основные → Об этом устройстве». Если видна только версия, проверьте имя по USB. Чтение не меняет профили.";
                    content.Put(BoxedInfo(advice,"info").Pad(0,14));
                    var actions=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
                    if(problem!=null)actions.Add(CopyReportButton(problem));
                    actions.Add(Btn("Прочитать по USB",()=>{sheet.Hide();_=RefreshExplicit();},"refresh","Primary"));
                    sheet.ShowContent(returnIssue?"Установка остановлена":localIssue?"Проверьте данные на ПК":
                        returnMismatch?"Возврат не подтверждён":"Проверка пока не завершена",content,actions,"warning",635);
                }
            }
            else if(problem!=null)ExplainProblem("Операция не завершена",note,problem);
            else sheet.Explain(status=="unchanged"?"Без изменений":"Операция не завершена",note,color=="Muted"?"info":"warning");
        }
    }
    // Keep the command in the same focus order. Reserve a full line for it
    // when an inline button would squeeze the explanation into a thin column.
    static Border RecoveryAction(string icon,string title,TextBlock hint,ActionButton command,bool danger=false)
    {
        var grid=Cols(0,-1,0);
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var mark=grid.Put(Box(icon,danger?"Danger":"Accent",danger?"DangerTint":"Hint",39,20).Pad(0,0,15));
        var note=grid.Put(Stack(Text(title,15.5,"Ink",true,true),hint.Pad(0,4)),1);
        command.VerticalAlignment=VerticalAlignment.Center;
        grid.Put(command,2);
        bool? compact=null;
        grid.SizeChanged+=(_,args)=>{
            bool lower=args.NewSize.Width<510;
            if(lower==compact)return;
            compact=lower;
            mark.Show(!lower);
            Grid.SetColumnSpan(note,lower?2:1);
            Grid.SetRow(command,lower?1:0);
            Grid.SetColumn(command,lower?1:2);
            Grid.SetColumnSpan(command,lower?2:1);
            command.Margin=lower?new Thickness(0,10,0,0):new Thickness(18,0,0,0);
            command.HorizontalAlignment=lower?HorizontalAlignment.Left:HorizontalAlignment.Right;
        };
        return Card(grid,15).Pad(0,0,0,10);
    }

    UIElement MakeRecovery()
    {
        var page=Stack();
        var banner=Cols(0,-1);
        banner.Put(recoverIcon.Pad(0,0,17));
        banner.Put(Stack(recoverHeading,recoverSub.Pad(0,5)),1);
        page.Put(Card(banner,15).Pad(0,0,0,10));
        page.Put(SnapshotCard());
        page.Put(AssignmentCard());
        page.Put(recoveryContent);
        var lines=Stack();
        var choices=lines.Put(Cols(-1,0));
        choices.Put(Text("Выбор SIM",17,"Ink",true,true));
        checkReturns=choices.Put(Btn("Проверить файлы",()=>_=InspectReturns())
            .NameAs("Проверить файлы для возврата").Hint("Проверить линии, исходные пакеты и точки отката. На устройство ничего не записывается."),1);
        lines.Put(repairScope.Pad(0,5,0,8));
        lines.Put(restoreChoices);
        recoveryContent.Put(Card(lines,20).Pad(0,0,0,14));
        void Row(StackPanel host,string op,string icon,string text,string label,Action action,bool danger=false)
        {
            var hint=repairHints[op]=Body("",13.5);
            var b=repairs[op]=Btn(label,action).NameAs(text);
            if(danger)b.Ink("Danger");
            host.Put(RecoveryAction(icon,text,hint,b,danger));
        }
        Row(recoveryContent,"restore","restore","Вернуть исходный профиль","Вернуть…",()=>Repair("restore"));
        recoveryContent.Put(automaticChoice);
        Row(automaticChoice,"reset","unlink","Сбросить привязку","Сбросить…",()=>Repair("reset"),true);
        recoveryContent.Put(boundVersions);
        boundVersions.Put(Text("Версии привязанных профилей",18,"Ink",true,true).Pad(1,13,0,11));
        Row(boundVersions,"updates","refresh","Проверить обновления","Найти версии",()=>_=Prepare("updates"));
        Row(boundVersions,"rollback","back","Откатить обновление","Найти точку",()=>_=Prepare("rollback"));
        RepairGoals();
        return Scroll(page);
    }
    void RepairGoals()
    {
        if(repairHints.Count!=4)return;
        bool tablet=ConnectedTablet;
        automaticChoice.Show(!tablet);boundVersions.Show(!tablet);
        repairScope.Text=tablet?"Отметьте линию для возврата. Проверка файлов ничего не меняет.":
            "Галочки действуют только для возврата и сброса. После замены eSIM или сброса устройства проверьте историю.";
        void Describe(string key,string text)
        {
            if(repairHints[key].Text==text)return;
            repairHints[key].Text=text;
            System.Windows.Automation.AutomationProperties.SetHelpText(repairs[key],text);
        }
        var ids=Slots.Where(k=>chosenLines.GetValueOrDefault(k)?.IsChecked==true).ToArray();
        var scope=ids.Length==0?"":string.Join(" и ",ids.Select(Slot))+" · ";
        var pending=ids.Where(k=>connected?.Lines.GetValueOrDefault(k)?.HistoryState=="pending").ToArray();
        if(pending.Length>0)repairScope.Text=string.Join(" · ",pending.Select(Slot))+" · "+
            Locale.Choose("Сначала обновите данные по USB. Исход прошлого действия неизвестен.",
                "Refresh over USB first. The previous outcome is unknown.");
        var blocked=ids.Where(k=>connected?.Lines.GetValueOrDefault(k) is not {Usable:true} l||ReturnBlocked(l)).ToArray();
        Describe("restore",blocked.Length>0
            ?"Возврат для "+string.Join(" и ",blocked.Select(Slot))+" недоступен. Проверьте историю и файлы в Data. Весь выбор приостановлен."
            :scope+(tablet?"Нужна запись в Data и точный исходный пакет из этой сборки iPadOS. До записи вы увидите план.":
            "Установить пакет по исходной записи в Data. Это не всегда заводской профиль. Сверьте версию в плане. Привязка может остаться."));
        Describe("reset",tablet?"":scope+Locale.Choose("Запросить автоматический выбор профиля для выбранных SIM. Сброс IPCC не удалит eSIM. Снятие AirLift этим не подтверждается.",
            "Ask the device to select a profile automatically for the selected SIMs. An IPCC reset keeps your eSIM. This does not confirm AirLift removal."));
        Describe("updates",tablet?"":"Найти новые подписанные пакеты для всех линий. Выбор SIM откроется после проверки.");
        Describe("rollback",tablet?"":"Найти сохранённую версию, которая стояла до обновления. Это может быть прежняя версия того же пакета. Выбор SIM откроется отдельно.");
    }
    static string BaselineLabel(SimLine line)=>line.BaselineState switch
    {
        "unreadable"=>"Запись в Data не читается или относится к другой SIM. Сохраните папку Data. Возврат недоступен.",
        "incomplete"=>"В Data сохранён общий профиль, оператор не определён. Проверьте прежние записи.",
        "unchecked"=>"Запись об исходном профиле не проверялась.",
        _ when !string.IsNullOrWhiteSpace(line.Original)=>"Исходный профиль по записи в Data · "+line.Original,
        _=>"Исходный профиль не найден. При возврате программа проверит прежние записи."
    };

    static bool BlocksReturn(SimLine line)=>line.BaselineState=="unreadable"||
                                                line.HistoryState is "pending" or "unreadable";
    bool ReturnBlocked(SimLine line)=>BlocksReturn(line)||ConnectedTablet&&
        (line.BaselineState!="saved"||!ConfirmationCheck.ValidPackageLabel(line.Original)||
         ConfirmationCheck.General(line.Original.Split(' ')[0]));
    bool CanReturnSelection()=>chosenLines.Where(p=>p.Value.IsChecked==true).All(p=>
        connected?.Lines.GetValueOrDefault(p.Key) is {Usable:true,Identified:true} line&&!ReturnBlocked(line));

    Func<bool> recoveryRowsCurrent=()=>false;
    void CaptureRecoveryRows()
    {
        var source=connected;
        var unchanged=AssignmentReading.Capture(source);
        recoveryRowsCurrent=()=>ReferenceEquals(source,connected)&&unchanged();
    }
    void RenderRecovery()
    {
        CaptureRecoveryRows();
        chosenLines.Clear();restoreChoices.Children.Clear();
        bool available=Connected&&connected!.Ready&&connected.Summary!=null&&!adapterUncertain;
        recoverIcon.Child=Glyph(ConnectedTablet?"tablet":available?"phoneOK":Connected?"device":"phoneCable",25,"Accent").Center();
        recoverHeading.Text=available?deviceTitle.Text+"   ·   "+deviceOs.Text:Connected?"Обновите каталог":"Подключите iPhone или iPad";
        recoverSub.Text=available&&ConnectedTablet?
            "iPad Cellular · Можно вернуть точный исходный пакет из этой же сборки. Сброс привязки и откат между сборками не проверены и отключены.":
            available?"Сначала проверьте план. Оставьте кабель подключённым до конца проверки.":
            "Для работы с привязками нужны сведения об устройстве и каталог его текущей сборки.";
        if(filesOnly||trustPaused)
        {
            recoverHeading.Text=filesOnly?Locale.Choose("Доступ USB отключён","USB access is disabled"):
                Locale.Choose("Связь по USB приостановлена","USB communication is paused");
            recoverSub.Text=Locale.Choose("Историю можно посмотреть без подключения.",
                "You can review local history without a connection.");
        }
        else if(Connected&&adapterUncertain)
        {
            recoverHeading.Text=Locale.Choose("Обновите данные устройства","Refresh device details");
            recoverSub.Text=Locale.Choose("Прошлые данные могли устареть. Сначала прочитайте устройство по USB.",
                "Previous information may be stale. Read the device over USB first.");
        }
        else if(Connected&&connected!=null&&!connected.Lines.Values.Any(x=>x.Identified==true))
            recoverSub.Text=Locale.Choose("Распознанных линий нет. Проверьте активные SIM и обновите данные.",
                "No lines were identified. Check active SIMs and refresh.");
        else if(available&&connected!=null&&(string.IsNullOrWhiteSpace(connected.Handle)||
                !connected.Lines.Values.Any(x=>x.Usable&&x.Identified==true)))
            recoverSub.Text=Locale.Choose("Доступна только сверка. Проверьте состояние каждой SIM ниже и обновите данные по USB.",
                "Read-only. Check the status of each SIM below and refresh over USB.");
        if(Connected&&!trustPaused&&!adapterUncertain&&connected!=null)
        {
            foreach(var (key,line) in connected.Lines.OrderBy(p=>p.Key))
            {
                if(line.Identified!=true)
                {
                    restoreChoices.Put(Body(Slot(key)+" · "+AssignmentReading.Incomplete,13,"Warning").Pad(0,10));
                    continue;
                }
                var g=Cols(0,-1);
                g.Put(CarrierMark(line,true).Pad(11,0,12));
                var t=g.Put(Stack(Text(Slot(key)+"   ·   "+line.DisplayName+"   ·   USB · "+AssignmentReading.Active(line),14,"Ink",true,true)),1);
                if(ConfirmationCheck.General(line.Profile))
                    t.Put(Body(AssignmentReading.Generic,13,"Warning").Pad(0,3));
                if(connected.Ready)
                    t.Put(Body("По каталогу "+connected.Target?.SystemName+" · "+(line.Native==""?"нет данных":line.Native),13).Pad(0,3));
                t.Put(Body(BaselineLabel(line),13,line.BaselineState is "unreadable" or "incomplete"?"Warning":"Secondary").Pad(0,2));
                if(line.HistoryState is "unbound" or "pending" or "observed" or "foreign")
                    t.Put(Body(AssignmentReading.Notice(line),13,line.HistoryState=="unbound"?"Secondary":"Warning").Pad(0,2));
                else if(!string.IsNullOrWhiteSpace(line.History))
                    t.Put(Body("История · "+line.History,
                               13,line.HistoryState is "match" or "unbound"?"Secondary":"Warning").Pad(0,2));
                if(line.Usable&&connected.Ready&&connected.Summary!=null&&!string.IsNullOrEmpty(connected.Handle))
                {
                    var c=chosenLines[key]=new CheckBox{Content=g}.NameAs(Slot(key)+" "+line.DisplayName);
                    System.Windows.Automation.AutomationProperties.SetHelpText(c,
                        string.Join(" ",new[]{AssignmentReading.Active(line),BaselineLabel(line),line.HistoryState=="unbound"?AssignmentReading.Notice(line):line.History}.Where(x=>!string.IsNullOrWhiteSpace(x))));
                    c.Checked+=(_,_)=>SetRepairAccess();c.Unchecked+=(_,_)=>SetRepairAccess();
                    restoreChoices.Put(c.Pad(0,12,0,4));
                }
                else
                {
                    t.Put(Body(!connected.Ready?
                        Locale.Choose("Только просмотр · каталог сборки недоступен","Read-only · build catalog unavailable"):
                        "Только просмотр · "+line.Status,13,"Warning").Pad(0,3));
                    restoreChoices.Put(g.Pad(26,12,0,4));
                }
            }
        }
        if(restoreChoices.Children.Count==0)restoreChoices.Put(Text("Нет доступных линий",14,"Muted").Pad(0,10));
        SetRepairAccess();
    }
    void SetRepairAccess()
    {
        RepairGoals();
        if(openSnapshot!=null)openSnapshot.IsEnabled=ready&&!busy&&!closing&&!writing;
        if(assignmentsOpen!=null)assignmentsOpen.IsEnabled=ready&&!busy&&!closing&&!writing;
        if(checkReturns!=null)checkReturns.IsEnabled=CanChange&&chosenLines.Count>0;
        bool selected=chosenLines.Values.Any(c=>c.IsChecked==true);
        foreach(var (op,b) in repairs)b.IsEnabled=CanChange&&(!ConnectedTablet||op=="restore")&&
            (op is "updates" or "rollback"||selected&&(op!="restore"||CanReturnSelection()));
        foreach(var c in chosenLines.Values)c.IsEnabled=CanChange;
    }
    void Repair(string op)
    {
        if(op is not ("restore" or "reset")||current!=Section.Recovery||sheet.Active)return;
        if(!CanChange||operation!=""||ConnectedTablet&&op!="restore"||op=="restore"&&!CanReturnSelection())return;
        var slots=chosenLines.Where(k=>k.Value.IsChecked==true).Select(k=>k.Key).ToArray();
        if(slots.Length==0||!recoveryRowsCurrent()||slots.Any(k=>connected!.Lines.GetValueOrDefault(k) is not {Identified:true,Usable:true}))return;
        var intent=new DeviceIntent(connected!,op=="restore"?"RESTORE":"RESET",slots.ToDictionary(k=>k,_=>(string?)null));
        _=ExecuteDevice(op,op=="restore"?"Проверяем возврат профилей":"Проверяем сброс привязок",new{handle=connected!.Handle,slots},intent:intent);
    }
    async Task Prepare(string task)
    {
        if(ConnectedTablet||task is not ("updates" or "rollback")||current!=Section.Recovery)return;
        if(!CanChange||sheet.Active)return;
        var device=connected!;
        var unchanged=AssignmentReading.Capture(device);
        var handle=device.Handle;
        string title=task=="updates"?"Обновление профилей":"Откат обновления";
        var update=await Run<UpdatePlan>(task,title,new{handle});
        if(update==null||closing||!CanChange||current!=Section.Recovery||sheet.Active||
            !ReferenceEquals(connected,device)||connected!.Handle!=handle||!unchanged())return;
        var body=Stack();
        // The labels were rendered from these candidates. A late mutation of
        // the worker's array cannot silently switch the user's intended target.
        var offered=update.Choices.Select(x=>x with{Changes=x.Changes.ToArray()}).ToArray();
        var options=new Dictionary<string,CheckBox>();
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
        var next=Btn("Проверить выбор",()=>{
            if(!sheet.Owns(body)||current!=Section.Recovery)return;
            if(!CanChange||!ReferenceEquals(connected,device)||handle!=connected!.Handle||!unchanged()||
               offered.Length!=update.Choices.Length||offered.Where((a,i)=>update.Choices[i] is not {} b||
                   a.Slot!=b.Slot||a.Current!=b.Current||a.Proposed!=b.Proposed||a.Resume!=b.Resume||
                   b.Changes==null||!a.Changes.SequenceEqual(b.Changes,StringComparer.Ordinal)).Any())
            {
                sheet.Dismiss();
                Say("Данные устройства изменились. Повторите проверку профилей.","Warning");
                return;
            }
            var slots=options.Where(k=>k.Value.IsChecked==true).Select(k=>k.Key).ToArray();
            if(slots.Length==0)return;
            sheet.Hide();
            var expected=offered.Where(p=>slots.Contains(p.Slot)).ToDictionary(p=>p.Slot,p=>(string?)p.Proposed);
            var resume=offered.Where(p=>p.Resume && expected.ContainsKey(p.Slot)).Select(p=>p.Slot);
            _=ExecuteDevice("apply",title,new{handle,ticket=update.Ticket,slots},
                new(device,task=="updates"?"UPDATE":"ROLLBACK",expected,resume),task);
        },"verified","Primary");next.IsEnabled=false;
        void Enable()=>next.IsEnabled=options.Values.Any(v=>v.IsChecked==true);
        if(task=="updates"&&update.Choices.Length>0)
            body.Put(BoxedInfo(ReturnCompatibility,
                "shield","Accent","Hint").Pad(0,0,0,12));
        foreach(var pick in offered)
        {
            var titleLine=Slot(pick.Slot)+" · "+device.Lines[pick.Slot].DisplayName;
            var description=Stack(Text(titleLine,14.5,"Ink",true,true),Body($"{pick.Current} → {pick.Proposed}",14,"Secondary").Pad(0,4)).Pad(14);
            var check=options[pick.Slot]=new CheckBox{Content=description}
                .NameAs(titleLine+", "+pick.Current+" → "+pick.Proposed);
            check.Checked+=(_,_)=>Enable();check.Unchecked+=(_,_)=>Enable();
            if(pick.Resume)description.Put(Body("Сброс подтверждён. Осталось вернуть сохранённый профиль.",13.5,"Warning"));
            foreach(string delta in pick.Changes)description.Put(Body(delta,13).Pad(0,3));
            System.Windows.Automation.AutomationProperties.SetHelpText(check,string.Join(" ",
                description.Children.OfType<TextBlock>().Skip(2).Select(t=>t.Text)));
            body.Put(Card(check,15,"Subtle",11,null).Pad(0,0,0,10));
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
