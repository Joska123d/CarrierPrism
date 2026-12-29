using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    enum SurveyTab { Calls, Lte, Sms }

    // Built on first use to keep the ordinary voice survey lightweight.
    static Action<SmsObservation> CreateSmsFields(StackPanel host,Action<SmsField,int> changed)
    {
        var fields=new Dictionary<SmsField,ComboBox>();
        host.Put(Body("Выберите нужную SIM в «Сообщениях». Отмечайте только факты доставки. Программа не читает и не отправляет сообщения.",13.5,"Secondary").Pad(0,8));
        void Add(Panel parent,SmsField key,string label,string tag)
        {
            parent.Put(Text(label,13.2,"Secondary",true,true).Pad(0,9,0,5));
            var field=parent.Put(Picker("SMS · "+tag));
            field.ItemsSource=SmsGuide.Values(key);
            field.SelectedIndex=0;
            fields.Add(key,field);
            field.SelectionChanged+=(_,_)=>{
                if(field.IsVisible&&field.IsEnabled&&field.SelectedIndex>=0)changed(key,field.SelectedIndex);
            };
        }
        Add(host,SmsField.Kind,"Какое сообщение вы проверяете?","Тип сообщения");
        var details=host.Put(Stack());
        Add(details,SmsField.Signal,"Что видно у выбранной SIM при подключении к Wi-Fi?","Условия при Wi-Fi");
        Border Pair(bool wireless)
        {
            var card=Stack();
            string title=wireless?"При Wi-Fi":"Без Wi-Fi";
            BookInfo(card,wireless?"wifi":"signal",title,wireless?
                "Проверьте пометку Wi-Fi у оператора.":"Используйте обычную сотовую связь.");
            Add(card,wireless?SmsField.WifiIn:SmsField.CellIn,"Входящее",title+" · входящее");
            Add(card,wireless?SmsField.WifiOut:SmsField.CellOut,"Исходящее",title+" · исходящее");
            return Card(card,14,"Subtle",12,null);
        }
        BookPair(details,Pair(false),Pair(true));
        details.Put(Body("При отправке возможна плата. Не отключайте связь ради проверки. Сообщения, пришедшие после появления сотовой сети, отметьте отдельно.",13.2,"Secondary").Pad(0,10));
        return state=>
        {
            details.Show(state.Personal);
            foreach(var (key,field) in fields)
            {
                field.IsEnabled=state.Enabled(key);
                if(field.SelectedIndex!=state.Index(key))field.SelectedIndex=state.Index(key);
            }
        };
    }
}
