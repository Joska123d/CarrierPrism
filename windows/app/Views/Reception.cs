using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    const string ReceptionTitle="Сравнить приём 5G";
    void ShowReception(Action back)
    {
        var panel=Stack();
        panel.Put(Body("Сравните одну и ту же страницу у окна и в глубине комнаты. Не меняйте устройство, SIM и профиль. Ответы видны только до закрытия этой формы.",14,"Secondary"));
        var same=panel.Put(new CheckBox{
            Content=Text("Выбрана одна SIM для интернета, Wi-Fi выключен",13.8,"Ink",true,true).Pad(7,0,1,1),
            HorizontalAlignment=HorizontalAlignment.Stretch
        }.Pad(0,14,0,4).NameAs("Одна SIM для данных, Wi-Fi выключен"));
        ComboBox Pick(string label)
        {
            panel.Put(Text(label,13.4,"Secondary",true,true).Pad(0,12,0,5));
            var pick=panel.Put(Picker(label));
            pick.ItemsSource=Reception.Labels;pick.SelectedIndex=0;
            return pick;
        }
        var near=Pick("У окна");var far=Pick("В глубине комнаты");
        panel.Put(Body("NR — радиосвязь 5G. Выбирайте последнюю строку, только если в сведениях о текущем соединении видна активная сота NR. Если доступен лишь значок, укажите его.",13.2,"Secondary").Pad(0,11,0,5));
        panel.Put(Body("Точные адреса и данные базовой станции не нужны. После сравнения можно снова включить Wi-Fi.",13.2,"Secondary").Pad(0,4,0,5));
        var (result,heading,note)=SurveyCard("Tint");
        var copy=Btn("Скопировать",icon:"copy");
        copy.MinWidth=164;
        AutomationProperties.SetLiveSetting(copy,AutomationLiveSetting.Polite);
        var status=new Reception();bool rendering=false;
        void Sync()
        {
            rendering=true;
            try
            {
                near.IsEnabled=far.IsEnabled=status.SameLine;
                near.SelectedIndex=(int)status.Window;far.SelectedIndex=(int)status.Inside;
                var text=status.Result;
                heading.Text=text.Heading;note.Text=text.Note;
                result.NameAs(text.Heading+". "+text.Note);
                copy.IsEnabled=status.Ready;
                SetButton(copy,"Скопировать","copy");
                copy.Hint("Оба наблюдения без адреса, номера телефона и идентификаторов.");
            }
            finally{rendering=false;}
        }
        same.Checked+=(_,_)=>{status=status.Confirm(true);Sync();};
        same.Unchecked+=(_,_)=>{status=default;Sync();};
        near.SelectionChanged+=(_,_)=>{if(!rendering){status=status.Mark(true,near.SelectedIndex);Sync();}};
        far.SelectionChanged+=(_,_)=>{if(!rendering){status=status.Mark(false,far.SelectedIndex);Sync();}};
        copy.Click+=(_,_)=>{
            if(!status.Ready||!copy.IsVisible||!copy.IsEnabled||!sheet.Active)return;
            bool ok=TryCopy(status.Report);
            SetButton(copy,ok?"Скопировано":"Буфер занят",ok?"check":"copy");
            if(!ok)copy.Hint("Буфер обмена занят. Нажмите ещё раз.");
        };
        Sync();
        sheet.ShowContent(ReceptionTitle,panel,[Btn("Назад",back,"back"),copy,Btn("Готово",sheet.Dismiss,style:"Primary")],"signal",636,note:result);
    }
}
