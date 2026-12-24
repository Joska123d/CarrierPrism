using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    void ShowNetwork(GuideSet set,GuideFile? file,GuideOperator? op)
    {
        var facts=NetworkGuide.Read(set.Target,file,op?.Id??"");
        var panel=Stack();
        panel.Put(Body(set.Title,14,"Secondary").Pad(0,0,0,12));
        string hardware=facts.Radio switch
        {
            RadioClass.LteOnly=>"Модем · до LTE",
            RadioClass.FiveG=>"Модем · есть поддержка 5G",
            _=>"Модем · нужна проверка"
        };
        BookInfo(panel,set.Target.Tablet?"tablet":"device",hardware,facts.Equipment,"Ink");
        BookAction(panel,"Диапазоны моей модели",()=>ShowRadioModel(set,()=>ShowNetwork(set,file,op)),
            set.Target.Tablet?"tablet":"device");
        panel.Put(Divider(14));
        BookInfo(panel,"package",file?.Caption??"Профиль",facts.Menu,"Ink");
        panel.Put(Divider(14));
        BookInfo(panel,"signal",op==null||op.Id=="other"?"Сеть оператора":op.Caption,facts.Operator,"Ink");
        panel.Put(Card(Stack(Text("Что проверить",14.4,"AccentInk",true,true),
            Body(facts.Action,13.8,"Secondary").Pad(0,4)),14,"Tint",11,null).Pad(0,15,0,9));
        panel.Put(Body("Профиль не добавляет частоты модему. Подключение к сети не проверялось.",12.9));
        if(facts.Radio==RadioClass.FiveG)
            BookAction(panel,ReceptionTitle,()=>ShowReception(()=>ShowNetwork(set,file,op)),"signal");
        sheet.ShowContent("От чего зависит 5G",panel,[Btn("Канал 5G",()=>ShowNrChannel(()=>ShowNetwork(set,file,op)),"signal"),
            Btn("Источники",()=>BookReferences(facts.Sources),"external"),
            Btn("Закрыть",sheet.Dismiss,style:"Primary")],"signal",672);
    }

    void ShowNrChannel(Action back,RadioVariant? variant=null)
    {
        var panel=Stack();
        panel.Put(Body("Введите только номер канала NR-ARFCN для приёма данных (DL). По одному числу нельзя определить, взято ли оно из LTE или 5G.",14,"Secondary").Pad(0,0,0,12));
        var frequency=Text("",23,"Ink",true,true);
        var names=Text("",15,"AccentInk",true,true);
        var detail=Body("",13.5,"Secondary");
        var compared=Text("",14,"Ink",true,true);
        string modelName=variant==null?"":variant.Name+" · "+variant.Model;
        var resultTop=Cols(-1,0);
        var provenance=Text("",12.8,"Secondary",true,true);
        resultTop.Put(Stack(provenance,frequency.Pad(0,2)));
        string report="";
        var copy=resultTop.Put(Icon("copy","Скопировать расчёт канала",()=>
        {
            if(sheet.Active&&resultTop.IsVisible&&resultTop.IsEnabled&&report!="")CopyText(report);
        }),1);
        copy.VerticalAlignment=VerticalAlignment.Top;
        var result=Card(Stack(resultTop,names.Pad(0,3),compared.Pad(0,9),detail.Pad(0,7)),16,"Tint",12,null);
        AutomationProperties.SetLiveSetting(result,AutomationLiveSetting.Polite);
        bool sample=false;
        void Describe(string value)
        {
            var state=NrInput.Parse(value,out var match);
            provenance.Text=sample?"Учебный пример":"Расчёт по номеру";
            provenance.Show(match!=null);
            copy.Show(match!=null);
            frequency.Text=match?.Frequency??(state==ChannelInput.Empty?"Введите номер":"Проверьте ввод");
            names.Text=match?.Options??"";
            if(variant!=null&&names.Text!="")names.Text="По сетке 3GPP · "+names.Text;
            names.Show(names.Text!="");
            var common=match?.ListedFor(variant);
            compared.Text=common!=null&&match!.Value.Bands.Length>0?
                modelName+" · "+(common.Length==0?"совпадений со списком Apple нет":
                "в списке Apple · "+string.Join(", ",common.Select(i=>"n"+i))):modelName;
            compared.Show(compared.Text!="");
            detail.Text=state switch
            {
                ChannelInput.Empty=>"Можно выбрать пример ниже. Расчёт выполняется на компьютере без подключения к сети.",
                ChannelInput.WrongField=>"Нужен номер NR-ARFCN для нисходящего канала. Частота, LTE EARFCN, PCI, GSCN и номер SSB не подходят.",
                ChannelInput.Outside=>"Укажите целое число от 0 до 3 279 165.",
                ChannelInput.Malformed=>"Укажите одно целое число без единиц измерения. Например, 633333.",
                _ when common is {Length:0}&&match!.Value.Bands.Length>0=>
                    "Проверьте номер модели и поле Band той же соты. Вне 21 проверенного диапазона могут быть другие совпадения. Смена профиля не добавит частоты модему.",
                _=>match!.Value.Bands.Length switch
                {
                    0=>"Частота рассчитана. В выбранных 21 диапазоне нет совпадения с сеткой каналов. Это не исключает другие диапазоны.",
                    1=>"Среди 21 проверенного диапазона подходит один. Совпадение по частоте и шагу ещё не подтверждает подключение.",
                    _=>"Подходят несколько диапазонов. Чтобы их различить, проверьте поле Band в данных той же соты."
                }
            };
            report=match is {} n?provenance.Text+" · NR-ARFCN "+n.Number+" · "+frequency.Text+
                (names.Text==""?"":" · "+names.Text)+(compared.Text==""?"":Environment.NewLine+compared.Text)+Environment.NewLine+detail.Text+
                Environment.NewLine+"Расчёт для приёма данных. Подключение к сети не проверялось.":"";
            result.NameAs(report!=""?report:frequency.Text+". "+compared.Text+" "+detail.Text);
        }
        panel.Put(Search("NR-ARFCN",out var field,value=>{sample=false;Describe(value);}));
        field.IsUndoEnabled=false;
        // A single-line editor can truncate the clipboard at the first newline.
        // Reject multiple records before WPF inserts even the first one.
        DataObject.AddPastingHandler(field,(_,e)=>
        {
            if(e.DataObject.GetData(DataFormats.UnicodeText) is string s&&s.Length<=48&&!s.Any(char.IsControl))return;
            e.CancelCommand();field.Clear();Describe("\n");
        });
        panel.Put(result.Pad(0,12));
        var examples=panel.Put(new WrapPanel().Pad(0,7));
        examples.Put(Text("Примеры",13.4,"Secondary",true).Pad(0,15,12));
        foreach(string value in new[]{"425000","633333","726667"})
        {
            var b=BookAction(examples,value,()=>
            {
                field.Text=value;sample=true;Describe(value);field.Focus();field.SelectAll();
            });
            b.Hint("Пример NR-ARFCN "+value);
        }
        panel.Put(Body("Расчёт по 3GPP TS 38.104 и 38.101-1. Учитывается сетка частот для 21 диапазона. Ширина канала, сочетания частот и доступ SIM не проверяются.",13.1,"Secondary").Pad(0,15));
        Describe("");
        sheet.ShowContent("Канал 5G",panel,[Btn(variant==null?"К сведениям о 5G":variant.Tablet?"К модели iPad":"К модели iPhone",back,"back"),
            Btn("Готово",sheet.Dismiss,style:"Primary")],"signal",624,query:field);
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>
        {
            if(field.IsVisible&&field.IsEnabled&&sheet.Active)field.Focus();
        });
    }
}
