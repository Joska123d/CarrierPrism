using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    ActionButton openSnapshot=null!;

    UIElement SnapshotCard()
    {
        const string note="Снимок хранит названия и версии для сравнения после обновления ОС. Восстановить из него профиль нельзя.";
        openSnapshot=Btn("Снимок профилей",ShowSnapshot).Hint(note);
        System.Windows.Automation.AutomationProperties.SetHelpText(openSnapshot,note);
        return RecoveryAction("compare","До и после обновления",Body(note,13.5),openSnapshot);
    }

    ProfileSnapshot? CurrentSnapshot()=>Connected&&!adapterUncertain?ProfileSnapshot.Capture(connected):null;

    void SnapshotFailure(Exception error)
    {
        var detail=error switch
        {
            SnapshotStore.Changed=>"Снимок изменился в другой копии программы. Откройте его заново.",
            JsonException or InvalidDataException=>"Формат Data\\ProfileSnapshot.json не распознан. Файл оставлен без изменений. Если он вам нужен, перенесите его из Data в отдельную папку.",
            AdapterFiles.RedirectedPath=>"Папка снимка перенаправлена или у файла несколько имён. Оригинал сохранён. Используйте обычную копию файла в локальной папке Data.",
            _=>"Проверьте доступ к Data и свободное место. Если файл занят, закройте другую копию программы и повторите."
        };
        sheet.Explain("Снимок недоступен",detail,"warning");
    }

    async Task ChangeSnapshot(ProfileSnapshot? previous,ProfileSnapshot? next,CatalogData? reading)
    {
        if(busy||closing||writing)return;
        if(previous!=null)
        {
            string note=previous.Model+" · "+previous.SystemLabel+" от "+previous.Taken.ToLocalTime().ToString("dd.MM.yyyy HH:mm")+". ";
            bool erase=next==null;
            bool missing=false;
            if(next==null)
                note+="Будет удалён только снимок. Настройки на устройстве, кеш и файлы для возврата сохранятся.";
            else
            {
                note+="В Data останется только новый снимок для "+next.Model+". Вернуть прежний снимок будет нельзя.";
                var lost=ProfileSnapshot.Compare(previous,next)
                    .Where(x=>x.Before is {Known:true}&&x.After is not {Known:true})
                    .Select(x=>x.Before!).OrderBy(x=>x.Slot).ToArray();
                missing=lost.Length>0;
                if(missing)
                {
                    note+="\n\nЭти данные из прежнего снимка не попадут в новый.";
                    foreach(var line in lost)
                        note+="\nSIM "+line.Slot+" · "+line.Operator+" · "+line.Caption;
                    note+=previous.Product==next.Product?
                        "\n\nЕсли вы ожидали увидеть те же линии, отмените замену и повторите чтение по USB.":
                        "\n\nВы выбрали другую модель устройства.";
                }
            }
            if(!await sheet.Decide(erase?"Удалить снимок?":"Заменить снимок?",Body(note,14,"Secondary"),
                    erase?"Удалить":"Заменить",erase||missing,erase?"remove":"compare",560))return;
        }
        if(closing||closed||busy||writing)return;
        if(next!=null&&(reading!=connected||!next.SameReading(CurrentSnapshot())))
        {
            sheet.Explain("Данные изменились","Прочитайте устройство заново и проверьте список линий.","warning");
            return;
        }
        try
        {
            SnapshotStore.Change(previous,next);
            sheet.Hide();
            Say(next==null?"Снимок профилей удалён с компьютера":"Снимок профилей сохранён в Data");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { SnapshotFailure(ex); }
    }

    void CheckLinePanel(Panel host,LineCheck item,ProfileSnapshot? previous,ProfileSnapshot? now)
    {
        var body=Stack();
        body.Put(Text(item.Name,14.4,"Ink",true,true));
        string values=item switch
        {
            {Before:{} a,After:{} b}=>a.Caption==b.Caption?a.Caption:a.Caption+"   →   "+b.Caption,
            {After:{} b}=>b.Caption,
            _=>item.Before!.Caption
        };
        body.Put(Text(values,14,"Secondary",false,true).Pad(0,4));
        body.Put(Text(item.Label+(item.BySlot?" · по позиции SIM":""),13.3,item.Tone,true,true).Pad(0,4));
        if(ProfileSnapshot.Examples(previous,now,item) is {} examples)
        {
            var facts=new ProfileComparison(examples.Left,examples.Right,tablet:now!.Tablet);
            string label=facts.Differences==0?"По данным гида различий нет":$"Различий в гиде   {facts.Differences} из {facts.Total}";
            var row=body.Put(new WrapPanel());
            BookAction(row,"Сравнить по гиду",()=>
            {
                var old=new BookRevision(examples.Left,ReferenceOs:previous!.SystemLabel);
                var next=new BookRevision(examples.Right,ReferenceOs:now!.SystemLabel);
                ShowComparison([old,next],0,1,false,"Примеры гида · "+previous.Model,
                    intro:BoxedInfo("Это параметры из каталогов для тех же сборок ОС и версий профилей. Файлы с устройства не считывались.","book").Pad(0,0,0,12),
                    product:now.Product,back:()=>{sheet.Hide();ShowSnapshot();});
            },"compare").NameAs("Сравнить по гиду · SIM "+item.After!.Slot);
            row.Put(Body(label,12.9,"Secondary").Pad(2,14,0,3));
        }
        host.Put(Card(body,13,"Subtle",12,null).Pad(0,0,0,8));
    }

    void ShowSnapshot()
    {
        if(busy||closing||writing||sheet.Active)return;
        ProfileSnapshot? previous;
        try {previous=SnapshotStore.Read();}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { SnapshotFailure(ex);return; }

        var reading=connected;
        var now=CurrentSnapshot();
        var body=Stack();
        if(previous!=null)
        {
            string date=previous.Taken.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
            body.Put(Text("Снимок от "+date,13.3,"Muted",true,true));
            body.Put(Text(previous.Model+" · "+previous.SystemLabel,15,"Ink",true,true).Pad(0,3,0,10));
        }
        if(now!=null)
        {
            body.Put(Text("Последнее чтение по USB",13.3,"Muted",true,true));
            body.Put(Text(now.Model+" · "+now.SystemLabel,15,"Ink",true,true).Pad(0,3,0,13));
            if(reading is { } current&&(current.Handle==""||!current.Ready)&&
               current.Lines.Values.Any(l=>l.Identified==true))
                body.Put(BoxedInfo("Доступен только просмотр. Видны данные, которые устройство передало по USB. " +
                    "Сохранение снимка не меняет настройки SIM и не разрешает установку.","info").Pad(0,0,0,12));
        }
        else
        {
            body.Put(BoxedInfo("Для сравнения подключите устройство по USB, разблокируйте его и обновите сведения о SIM.","phoneCable").Pad(0,0,0,12));
        }
        bool different=previous!=null&&now!=null&&previous.Product!=now.Product;
        var rows=ProfileSnapshot.Compare(previous,now);
        if(different)
            body.Put(BoxedInfo("Это другая модель. Списки показаны отдельно, без сравнения.","warning","Warning","WarningTint").Pad(0,0,0,12));
        else if(previous!=null&&now!=null)
        {
            string reason=rows.Any(x=>x.BySlot)?"У одного оператора несколько линий. Сверьте порядок SIM вручную. ":
                "Сравнение по оператору. Убедитесь, что это то же устройство и те же SIM. ";
            body.Put(Body(reason+"Совпадение названий и версий не подтверждает работу услуг.",13.4,"Secondary").Pad(0,0,0,12));
        }
        foreach(var item in rows)CheckLinePanel(body,item,previous,now);

        if(now!=null&&!now.IsValid())
            body.Put(BoxedInfo("Не удалось распознать ни один профиль с версией. Прежний снимок сохранится.","info","Warning","WarningTint").Pad(0,4,0,8));

        body.Put(Body("В Data хранится один снимок с датой, моделью, версией ОС, операторами и профилями по позициям SIM. В снимке нет номеров телефонов, IMEI и ICCID. Вернуть профиль из снимка нельзя.",13.2).Pad(0,5,0,8));

        var actions=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
        if(previous!=null)
            actions.Add(Btn("Удалить",()=>_=ChangeSnapshot(previous,null,null)).Ink("Danger"));
        if(now?.IsValid()==true)
            actions.Add(Btn(previous==null?"Сохранить снимок":"Заменить",()=>_=ChangeSnapshot(previous,now,reading),style:"Primary"));
        bool tablet=now?.Tablet??previous?.Tablet??false;
        var controls=body.Put(new WrapPanel());
        if(!tablet)
            BookAction(controls,"Номер в iMessage",ShowActivationHelp,"info");
        BookAction(controls,"Справка Apple",()=>BookReferences(tablet?["settingsApple"]:["settingsApple","phoneApple","smsApple"]),"external");
        sheet.ShowContent("Снимок профилей",body,actions,"compare",635);
    }

    void ShowActivationHelp()
    {
        var body=Stack();
        BookInfo(body,"sim","Проверьте линию","Убедитесь, что нужная SIM активна. В «Настройки → Приложения → Сообщения → Отправка/прием» проверьте галочку у номера. Выбор почты для переписки сам по себе не останавливает проверку номера.");
        body.Put(Body("Для активации могут потребоваться платные SMS. Если возле номера крутится индикатор, не переключайте iMessage повторно. Проверка может занять до 24 часов.",14,"Secondary").Pad(29,9,0,12));
        BookInfo(body,"info","Если номер не активировался","Уточните у оператора, доступны ли входящие и исходящие международные SMS. Доставка SMS через Wi-Fi не подтверждает активацию номера в iMessage.");
        BookInfo(body.Put(Stack().Pad(0,10)),"sim","Если недавно заменили SIM","В первые сутки после замены SIM или eSIM оператор может ограничить приём и отправку SMS. Обычное сообщение внутри страны не проверяет международную связь.");
        BookInfo(body.Put(Stack().Pad(0,10)),"journal","При повторных списаниях","Проверьте детализацию каждой SIM у оператора. Служебные SMS могут не отображаться в переписке. Проверьте и FaceTime, для него тоже может потребоваться SMS.");
        BookInfo(body.Put(Stack().Pad(0,10)),"settings","Если нужно остановить попытки","В разделе «Настройки → Приложения» можно выключить iMessage в «Сообщениях» и отдельно FaceTime. Тогда оба сервиса на этом iPhone будут недоступны и по почте. CarrierPrism не меняет эти настройки.");
        sheet.ShowContent("Номер в iMessage",body,[Btn("К снимку",()=>{sheet.Hide();ShowSnapshot();}),
            Btn("Справка Apple",()=>BookReferences(["phoneApple","smsApple"]),"external","Primary")],"info",580);
    }
}
