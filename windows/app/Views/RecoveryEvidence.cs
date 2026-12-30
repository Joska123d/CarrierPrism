using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;
using How = CarrierSelector.AirLiftMemo.Method;

namespace CarrierSelector;

// One file, explicit choice. No device action, persistence or implicit joins by slot.
internal sealed partial class ShellWindow
{
    static string PriorFailure(ReadOne.Failure reason)=>reason switch
    {
        ReadOne.Failure.Limit=>Locale.Choose("Файл пуст или больше 128 КиБ. Выберите исходный файл без изменений.",
            "The file is empty or exceeds 128 KiB. Choose the original unmodified file."),
        ReadOne.Failure.Unsupported=>Locale.Choose("Формат неизвестен или поля противоречат друг другу. Сохраните файл без изменений.",
            "The format is unknown or fields conflict. Keep the original file unchanged."),
        ReadOne.Failure.Changed=>Locale.Choose("Файл изменился во время чтения. Дождитесь окончания записи и выберите его заново.",
            "The file changed during reading. Wait for the writer to finish and select it again."),
        ReadOne.Failure.LinkOrOffline or ReadOne.Failure.Local or ReadOne.Failure.Path=>Locale.Choose(
            "Нужен один обычный локальный файл plan.json, result.json или journal.json. Ссылки и облачные файлы не читаются.",
            "Select one local plan.json, result.json or journal.json. Links and cloud placeholders cannot be read."),
        _=>Locale.Choose("Не удалось прочитать файл. Проверьте доступ и дождитесь завершения записи.",
            "Cannot read this file. Check access and wait for writing to finish.")
    };

    void ShowPriorRecord(ReadOne.Response observation,CatalogData? currentReading)
    {
        string L(string ru,string en)=>Locale.Choose(ru,en);
        var body=Stack();
        Locale.Preserve(body);
        var history=observation.Event;
        bool accepted=observation.Error==ReadOne.Failure.None&&history is {Context:not HistoryBySlot.Scope.Rejected,UnknownFields:false};
        if(!accepted)body.Put(Body(PriorFailure(observation.Error),14,"Warning"));
        else
        {
            body.Put(Text(L("Тогда · выбранный файл","Then · selected file"),15,"Ink",true,true));
            body.Put(Body(AssignmentHistory.Description(history!.Event),13.5,"Secondary").Pad(0,4));
            body.Put(Body(HistoryBySlot.Describe(history,Locale.English),13.5,"Ink").Pad(0,10));
            body.Put(BoxedInfo(L("Формат похож на запись CarrierSIM. Автор файла неизвестен. Слот из файла может относиться к другой SIM. Выбор линий не изменён.",
                "The format resembles a CarrierSIM record. The author is unknown. A slot in this file may refer to another SIM. Your selection is unchanged."),"info").Pad(0,12));
            body.Put(Divider().Pad(0,14));
            body.Put(Text(L("Сейчас · последнее чтение USB","Now · latest USB reading"),15,"Ink",true,true).Pad(0,10));
            if(currentReading?.Lines.Count>0)
            {
                foreach(string id in Slots)
                {
                    if(!currentReading.Lines.TryGetValue(id,out var line))continue;
                    var value=line.Identified==true?AssignmentReading.Active(line):AssignmentReading.Incomplete;
                    body.Put(Body(Slot(id)+" · "+value,14,"Ink").Pad(0,6));
                    if(line.Identified==true&&AssignmentReading.Notice(line) is {Length:>0} notice)
                        body.Put(Body(notice,13,"Warning").Pad(0,4));
                }
            }
            else body.Put(Body(L("Нет актуального чтения. Старая запись не заменяет проверку по USB.",
                "No current reading. An old record cannot replace a USB check."),13.5).Pad(0,5));
        }
        var close=Btn(L("Закрыть","Close"),sheet.Dismiss,style:"Primary");
        var back=Btn(L("К сверке","Back to check"),()=>{
            if(!sheet.Owns(body)||current!=Section.Recovery||busy||closing||writing)return;
            sheet.Hide();
            ShowAssignments();
        },"compare");
        sheet.ShowContent(L("История CarrierSIM","CarrierSIM history"),body,[back,close],
            accepted?"folder":"warning",590,focus:close);
    }

    // One temporary, voluntary recollection per card. Never copied to a report,
    // a protocol target or a future read, even if the labels happen to match.
    static Func<bool> AddMethodGuide(StackPanel panel,string key,SimLine line,CatalogData source,Func<bool> current,Action<bool> selectionAvailability)
    {
        string L(string ru,string en)=>Locale.Choose(ru,en);
        (How Kind,string Text)[] choices=[
            (How.Unknown,L("Не знаю, как устанавливал","I don’t know how it was set")),
            (How.System,L("Автоматический выбор системы","Automatic system selection")),
            (How.Ipcc,L("Пакет оператора · IPCC","Carrier package · IPCC")),
            (How.AirLift,L("Правило AirLift","AirLift rule")),
            (How.Configuration,L("Настройки .mobileconfig",".mobileconfig settings")),
            (How.Package,L("Возврат сохранённого пакета","Restored a saved package")),
            (How.Mixed,L("Несколько способов","Multiple methods"))
        ];
        var area=Stack().Pad(0,12);
        Locale.Preserve(area);
        var prompt=L("Что вы помните об установке?","How was this profile set?");
        area.Put(Body(prompt,13,"Secondary"));
        var pick=new ComboBox {Name="PriorMethod"+key,ItemsSource=choices.Select(t=>t.Text).ToArray(),
            SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,MaxDropDownHeight=260}.NameAs(Slot(key)+" · "+prompt);
        area.Put(pick.Pad(0,4));
        var advice=area.Put(Body("",13.5,"Secondary").Pad(0,8));
        advice.Name="PriorAdvice"+key;
        System.Windows.Automation.AutomationProperties.SetLiveSetting(advice,System.Windows.Automation.AutomationLiveSetting.Polite);
        void Refresh()
        {
            if(pick.SelectedIndex<0||pick.SelectedIndex>=choices.Length||!current())
            {
                selectionAvailability(false);
                advice.Text=L("Сведения устарели. Закройте окно и повторите сверку.","The reading is stale. Close this view and check again.");
                return;
            }
            var how=choices[pick.SelectedIndex].Kind;
            selectionAvailability(AllowSelection());
            var memo=AirLiftMemo.Explain(new(
                Goal:how==How.AirLift?AirLiftMemo.Goal.AirLiftOnly:how==How.Package?AirLiftMemo.Goal.EarlierPackage:AirLiftMemo.Goal.Understand,
                Device:source.Target?.Tablet==true?AirLiftMemo.Device.Tablet:AirLiftMemo.Device.Phone,
                Access:AirLiftMemo.Access.Fresh,
                Scope:how==How.Unknown?AirLiftMemo.Scope.None:AirLiftMemo.Scope.ThisLine,
                Method:how,PendingHere:line.HistoryState=="pending"),Locale.English);
            string next=memo.Guidance;
            if(how==How.Mixed)next=L("По этим данным нельзя отделить одно назначение от другого. Сначала сверьте историю.",
                "These details cannot separate one assignment from another. Review the history first.");
            if(how==How.Package&&!source.Ready)
                next=L("Пока каталог недоступен, сравните старую запись с чтением по USB без возврата.",
                    "While the catalog is unavailable, compare the old record to the USB reading without restoring.");
            if(line.HistoryState=="pending")next=L("Сначала обновите сведения по USB. Не повторяйте операцию.",
                "Refresh the USB reading first. Do not repeat the operation.");
            advice.Text=next+" "+memo.MethodLimit+(how==How.AirLift?
                L(" Сброс IPCC сам по себе не подтверждает снятие AirLift.",
                  " An IPCC reset alone does not confirm AirLift removal."):"");
        }
        pick.SelectionChanged+=(_,_)=>Refresh();
        Refresh();
        panel.Put(area);
        return AllowSelection;
        bool AllowSelection()=>pick.SelectedIndex>=0&&pick.SelectedIndex<choices.Length&&
            choices[pick.SelectedIndex].Kind is not (How.AirLift or How.Configuration or How.Mixed);
    }
}
