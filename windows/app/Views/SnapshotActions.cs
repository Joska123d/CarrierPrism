using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;
using static CarrierSelector.Locale;
using ST=CarrierSelector.SnapshotText;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void HistorySave(SnapshotScreen state)
    {
        if(!state.UsesLive||state.Live is not {} sample||!HistoryCurrent(state,true))return;
        var body=Stack();
        body.Put(Text(ST.System(sample),15,"Ink",true,true));
        body.Put(Body(Choose("Прочитано по USB","Read over USB")+" · "+ST.When(sample)));
        foreach(var line in sample.Seen.Lines)
            body.Put(Body(ST.Identity(line)+" · "+ST.Profile(line),14,"Secondary").Pad(0,5));
        body.Put(Text(Choose("Подпись снимка","Snapshot label"),14,"Ink",true).Pad(0,14));
        body.Put(Body(Choose("Готовые подписи помогают сохранить историю без личных данных.",
            "Preset labels keep personal information out of history."),13));
        if(sample.Partial)body.Put(Body(Choose("Сведения неполные. Предыдущие снимки сохранятся.",
            "This reading is partial. Existing snapshots are retained."),13,"Warning").Pad(0,6));
        var tags=body.Put(new WrapPanel());
        var controls=body.Put(Stack().Pad(0,13));
        var plans=controls.Put(new WrapPanel());
        controls.Put(Body(Choose("Выберите линии, на которых планируете изменения. Это отметка для сравнения, она не меняет план установки.",
            "Select the lines you expect to change. These marks are for comparison only and do not alter the installation plan."),13).Pad(0,7));
        int mask=0;var mark=SnapshotMark.Reading;
        Dictionary<int,ActionButton> slots=[];
        foreach(var item in sample.Seen.Lines)
        {
            int id=item.Slot;
            slots[id]=HistoryButton(plans,"SIM "+id,()=>{mask^=id;OnOff(slots[id],(mask&id)!=0);});
        }
        Dictionary<SnapshotMark,ActionButton> choices=[];
        void Label(SnapshotMark value)
        {
            mark=value;
            foreach(var pair in choices)OnOff(pair.Value,pair.Key==mark);
            bool relevant=value is SnapshotMark.BeforeChange or SnapshotMark.BeforeReturn;
            controls.Show(relevant);
            mask=0;
            foreach(var pair in slots)
            {
                if(value==SnapshotMark.BeforeChange&&plan.ContainsKey(pair.Key==1?"kOne":"kTwo"))mask|=pair.Key;
                OnOff(pair.Value,(mask&pair.Key)!=0);
            }
        }
        foreach(var m in Enum.GetValues<SnapshotMark>().Where(m=>m!=SnapshotMark.Earlier))
            choices[m]=HistoryButton(tags,ST.Mark(m),()=>Label(m));
        Label(mark);
        bool protect=false;
        var pin=body.Put(Btn(Choose("Защитить от очистки","Protect from cleanup")).Pad(0,12));
        pin.HorizontalAlignment=HorizontalAlignment.Left;
        pin.Click+=(_,_)=>{protect=!protect;OnOff(pin,protect);};
        var save=Btn(Choose("Сохранить","Save"),()=>
        {
            if(!sheet.Owns(body)||!HistoryCurrent(state,true))return;
            CommitHistory(state,b=>b.Add(sample with{Pinned=protect,Mark=mark,Plan=mask}),true);
        },style:"Primary");
        sheet.ShowContent(Choose("Новый снимок","New snapshot"),body,[HistoryBack(state),save],"compare",680);
    }

    void CommitHistory(SnapshotScreen state,Func<SnapshotBook,SnapshotBook> change,bool saved=false)
    {
        if(closing||closed||busy||writing||state.Journal.LegacyOnly)return;
        try
        {
            var result=SnapshotTimeline.Commit(state.Journal,change);
            var view=new SnapshotScreen(result,LatestSnapshot(),connected);
            if(saved)
            {
                view.Left=state.Left is {Id:>0}?state.Left:state.Right is {Id:>0}?state.Right:null;
                view.Right=result.Book.Items[^1];
                PresentSnapshot(view);
                Say(Choose("Снимок сохранён в Data","Snapshot saved in Data"));
            }
            else
            {
                SnapshotEntry? Select(SnapshotEntry? item)=>item switch
                {
                    {Id:0}=>view.Live,
                    {Id:>0}=>result.Book.Items.FirstOrDefault(e=>e.Id==item.Id),
                    _=>null
                };
                if(Select(state.Right) is {} right)
                {
                    view.Right=right;
                    view.Left=Select(state.Left);
                    if(view.Left!=null&&HistorySameSelection(view,state))view.Map=state.Map;
                }
                HistoryPicker(view,null);
            }
        }
        catch(Exception ex) when(HistoryError(ex)){SnapshotFailure(ex);}
    }
    static bool HistorySameSelection(SnapshotScreen a,SnapshotScreen b)=>
        a.Left?.Same(b.Left)==true&&a.Right?.Same(b.Right)==true;
    void HistoryPicker(SnapshotScreen state,bool? left)
    {
        var items=state.Journal.Book.Items;
        var body=Stack();
        bool changes=left==null&&!state.Journal.LegacyOnly;
        void Row(SnapshotEntry entry)
        {
            var panel=Stack();
            panel.Put(Text(ST.Title(entry)+(entry.Pinned?Choose(" · защищён"," · protected"):"")+" · "+ST.When(entry),14.2,"Ink",true,true));
            panel.Put(Body(ST.System(entry),13.3,"Secondary"));
            foreach(var l in entry.Seen.Lines)panel.Put(Body(ST.Identity(l)+" · "+ST.Profile(l),13));
            var buttons=panel.Put(new WrapPanel());
            if(left is {} side)
            {
                bool active=(side?state.Left:state.Right)?.Id==entry.Id;
                HistoryButton(buttons,active?Choose("Выбрано","Selected"):Choose("Выбрать","Select"),
                    ()=>{state.Select(side,entry);PresentSnapshot(state);},active)
                    .NameAs(Choose("Выбрать снимок ","Select snapshot ")+entry.Id);
            }
            else
            {
                HistoryButton(buttons,Choose("Сравнить","Compare"),()=>
                {
                    if(state.Live!=null){state.Left=entry;state.Right=state.Live;}
                    else {state.Left=items.LastOrDefault(x=>x.Id!=entry.Id);state.Right=entry;}
                    state.Map=null;PresentSnapshot(state);
                }).NameAs(Choose("Сравнить снимок ","Compare snapshot ")+entry.Id);
                if(changes)
                {
                    HistoryButton(buttons,entry.Pinned?Choose("Снять защиту","Unprotect"):Choose("Защитить","Protect"),
                        ()=>{if(sheet.Owns(body))CommitHistory(state,b=>b.Pin(entry.Id));})
                        .NameAs((entry.Pinned?Choose("Снять защиту ","Unprotect "):Choose("Защитить ","Protect "))+entry.Id);
                    if(!entry.Pinned)
                        HistoryButton(buttons,Choose("Удалить","Delete"),()=>{if(sheet.Owns(body))HistoryDelete(state,entry);})
                            .NameAs(Choose("Удалить снимок ","Delete snapshot ")+entry.Id).Ink("Danger");
                }
            }
            body.Put(Card(panel,12,"Subtle",12,null).Pad(0,0,0,9));
        }
        if(left!=null&&state.Live!=null)Row(state.Live);
        foreach(var item in items.Reverse())Row(item);
        if(items.Length==0&&left==null)body.Put(Body(Choose("Сохранённых снимков пока нет.","No snapshots have been saved.")));
        var footer=new List<ActionButton>{HistoryBack(state)};
        if(changes&&items.Count(x=>!x.Pinned)>1)
            footer.Add(Btn(Choose("Очистить незащищённые","Clear unprotected"),()=>HistoryDelete(state,null)).Ink("Danger"));
        sheet.ShowContent(left switch{true=>Choose("Первый снимок","First snapshot"),false=>Choose("Второй снимок","Second snapshot"),
            _=>Choose("Все снимки","All snapshots")},body,footer,"compare",665);
    }

    void HistoryDelete(SnapshotScreen state,SnapshotEntry? item)
    {
        var body=Stack();
        int n=item==null?state.Journal.Book.Items.Count(x=>!x.Pinned):1;
        if(item!=null)body.Put(Text(ST.Title(item)+" · "+ST.When(item),15,"Ink",true,true));
        body.Put(Body(Choose($"Из истории будет удалено снимков: {n}. Защищённые снимки, данные на устройстве, исходная копия и файлы возврата сохранятся.",
            $"Snapshots to remove from history: {n}. Protected snapshots, the device, the original copy and restore files stay intact."),14,"Secondary").Pad(0,8));
        var cancel=Btn(Choose("Отмена","Cancel"),()=>HistoryPicker(state,null));
        var remove=Btn(Choose("Удалить","Delete"),()=>
        {
            if(sheet.Owns(body))CommitHistory(state,b=>item==null?b.ClearUnpinned():b.Remove(item.Id));
        },style:"Primary");
        sheet.ShowContent(Choose("Удалить из истории?","Remove from history?"),body,[cancel,remove],"warning",560,critical:true,focus:cancel);
    }

    void HistoryPairing(SnapshotScreen state)
    {
        if(state.Left==null||state.Right==null||state.Left.Seen.Product!=state.Right.Seen.Product)return;
        var body=Stack();
        body.Put(Body(Choose("Для каждой строки второго снимка выберите строку первого. При перевыпуске SIM или смене устройства оставьте «Без пары». Одна строка не может попасть в две пары.",
            "For each row in the second snapshot select a row from the first. Leave a replacement SIM or a different device unpaired. A row can only be used once."),14,"Secondary"));
        var result=state.Map==null?new Dictionary<int,int>():new(state.Map);
        var buttons=new List<(int To,int From,ActionButton Button)>();
        void Update()
        {
            foreach(var (to,from,b) in buttons)
            {
                OnOff(b,result.GetValueOrDefault(to)==from);
                b.IsEnabled=from==0||!result.Any(p=>p.Value==from&&p.Key!=to);
            }
        }
        foreach(var right in state.Right.Seen.Lines)
        {
            body.Put(Text(ST.Identity(right)+" · "+ST.Profile(right),14,"Ink",true,true).Pad(0,13));
            var options=body.Put(new WrapPanel());
            foreach(var id in new[]{0}.Concat(state.Left.Seen.Lines.Select(x=>x.Slot)))
            {
                var old=state.Left.Seen.Lines.FirstOrDefault(x=>x.Slot==id);
                var b=HistoryButton(options,old==null?Choose("Без пары","No match"):ST.Identity(old),
                    ()=>{if(id==0)result.Remove(right.Slot);else result[right.Slot]=id;Update();});
                b.NameAs("SIM "+right.Slot+" ← "+(id>0?"SIM "+id:Choose("Без пары","No match")));
                if(old!=null)b.Hint(ST.Profile(old));
                buttons.Add((right.Slot,id,b));
            }
        }
        Update();
        sheet.ShowContent(Choose("Сопоставление линий","Pair lines"),body,[HistoryBack(state),
            Btn(Choose("Применить к сравнению","Use for comparison"),()=>{state.Map=result;PresentSnapshot(state);},style:"Primary")],"compare",690);
    }
    void HistoryDetails(SnapshotScreen state,SnapshotDiff diff,SnapshotPair pair)
    {
        var body=Stack();
        body.Put(Text(ST.Name(pair)+" · "+ST.Link(pair),14.6,"Ink",true,true));
        body.Put(Body(ST.Change(pair,diff)+" · "+ST.Value(pair),14,"Secondary"));
        void Side(WatchedProfile? row,SnapshotContext? context,SnapshotEntry? entry)
        {
            if(row==null||entry==null)return;
            body.Put(Text(ST.Title(entry)+" · "+ST.When(entry),14,"Ink",true,true).Pad(0,13));
            body.Put(Body(ST.System(entry),13.2,"Secondary"));
            body.Put(Body((entry.Mark==SnapshotMark.Earlier?Choose("Прежний снимок","Legacy snapshot"):"USB")+" · "+ST.Identity(row)+" · "+ST.Profile(row),13.2,"Secondary"));
            body.Put(Body(ST.Catalog(context),13.2));
            body.Put(Body(context?.Local==null?Choose("Нет точной проверенной копии в снимке.","No exact verified copy in this reading."):
                Choose("Проверено в кеше · файлов ","Verified in cache · files ")+context.Local.Files.Count,13.2));
        }
        Side(pair.Old,pair.OldContext,state.Left);Side(pair.New,pair.NewContext,state.Right);
        body.Put(Text(ST.FileStatus(pair),14,"Ink",true,true).Pad(0,14));
        foreach(var part in pair.Changes())
        {
            string label=part.Label.StartsWith("part-",StringComparison.Ordinal)?Choose("Другой файл · ","Other file · ")+part.Label[5..17]:part.Label;
            body.Put(Body((part.Kind switch{SnapshotFileChange.Added=>Choose("Добавлен","Added"),
                SnapshotFileChange.Removed=>Choose("Отсутствует во втором","Missing from second"),
                _=>Choose("Изменён","Modified")})+" · "+label,13.3,"Secondary"));
        }
        body.Put(Body(Choose("Сравниваем файлы в локальном кеше на момент чтения по USB. Файлы с устройства не извлекались.",
            "This compares local cache files present at the USB reading. Files were not extracted from the device."),13.3).Pad(0,7));
        bool tablet=state.Left?.Seen.Tablet==true||state.Right?.Seen.Tablet==true;
        body.Put(Text(Choose("Что указано в профиле","Profile settings"),15,"Ink",true,true).Pad(0,14));
        if(pair.OldContext?.Local!=null||pair.NewContext?.Local!=null)
            foreach(string text in ST.Explain(pair,tablet))body.Put(Body(text,13.5,"Secondary").Pad(0,4));
        else body.Put(Body(Choose("Для этих чтений нет проверенных файлов. Если доступен гид, его значения показаны отдельно.",
            "No verified files were captured. Guide examples, if available, are shown separately.")));
        body.Put(Body(tablet?Choose("APN — точка доступа в интернет или для раздачи. Доступ к 5G и режиму модема зависит от модели, тарифа и сети.",
            "APN is the access point for mobile data or hotspot. 5G and hotspot availability depend on the model, plan and network."):
            Choose("VoLTE — звонки через LTE. Через систему IMS оператор может передавать звонки и SMS. APN — точка доступа в интернет или для раздачи. Для звонков по Wi-Fi, роуминга и 5G важны тариф, модель и сеть.",
            "VoLTE means calls over LTE. The network can carry voice and SMS through IMS. An APN is the access point for mobile data or hotspot. Wi-Fi calls, roaming and 5G depend on your plan, model and network."),13.5).Pad(0,10));
        body.Put(Body(Choose("Пропуск не означает отключение. По файлам нельзя подтвердить доступность услуги у оператора, регистрацию в сети, качество сигнала или успешный звонок.",
            "Missing settings do not mean off. Files cannot confirm carrier service, network registration, signal quality or a successful call."),13.5,"AccentInk").Pad(0,6));
        sheet.ShowContent(Choose("Настройки и файлы","Settings and files"),body,[HistoryBack(state)],"compare",735);
    }

    void HistoryPreview(SnapshotScreen state,SnapshotDiff diff)
    {
        var text=ST.Summary(diff);
        var body=Stack();
        body.Put(Body(Choose("В буфер попадёт только текст ниже. Программа ничего не отправляет.",
            "Only the text below will be copied. The app does not send anything."),13).Pad(0,0,0,10));
        var exact=body.Put(Body(text,14,"Ink"));
        Preserve(exact);
        var status=body.Put(Body("",13,"Secondary"));
        var copy=Btn(Choose("Скопировать","Copy"),()=>
        {
            if(!sheet.Owns(body)||!HistoryCurrent(state,true))return;
            if(exact.Text!=text||ST.Summary(diff)!=text){HistoryPreview(state,diff);return;}
            status.Text=TryCopy(text)?Choose("Скопировано","Copied"):Choose("Буфер недоступен. Повторите попытку.","Clipboard unavailable. Try again.");
        },"copy","Primary");
        sheet.ShowContent(Choose("Сводка для 4PDA","Summary for 4PDA"),body,[HistoryBack(state),copy],"copy",680);
    }
}
