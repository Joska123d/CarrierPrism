using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    const string NumberHelp="Настройки → Основные → Об этом устройстве. Нажмите на артикул в строке «Номер модели». Нужны только буква A и четыре цифры.";

    static void GuardNumber(TextBox field,Action<string> describe,int limit=12)
    {
        field.IsUndoEnabled=false;
        DataObject.AddPastingHandler(field,(_,e)=>
        {
            if(e.DataObject.GetData(DataFormats.UnicodeText) is string s&&s.Length<=limit&&!s.Any(char.IsControl))return;
            e.CancelCommand();field.Clear();describe("?");
        });
    }

    void LookupModel(ComboBox picker)
    {
        bool downloadsPage=picker==iphone;
        bool Available()=>!closing&&!closed&&picker.IsEnabled&&picker.IsVisible&&
            (downloadsPage?current==Section.Downloads&&CanPickFirmware:current==Section.Releases&&ready&&!writing);
        if(sheet.Active||!Available())return;
        picker.IsDropDownOpen=false;
        ios.IsDropDownOpen=false;
        var title=Text("",19,"Ink",true,true);
        var detail=Body("",14,"Secondary");
        var capacities=Cols(-1,-1);
        var description=Stack(title,detail.Pad(0,6));
        description.VerticalAlignment=VerticalAlignment.Center;
        var body=Rows(-1,0);
        body.Put(description);
        body.Put(capacities,0,1);
        var result=Card(body,16,"Tint",12,null);
        // The extra row is necessary for only a few iPads. Keep the edit
        // field and the action in place when the number or capacity changes.
        title.LineHeight=26;
        AutomationProperties.SetLiveSetting(result,AutomationLiveSetting.Polite);
        PhoneModel? selected=null;
        RadioVariant? currentVariant=null;
        RadioVariant.Choice[] Choices()=>currentVariant?.Choices(picker.Items.OfType<PhoneModel>())??[];
        PhoneModel[] matches=[];
        bool StillAvailable()=>selected!=null&&(currentVariant!=null?
            Choices().Any(x=>ReferenceEquals(x.Model,selected)):
            matches.Contains(selected)&&picker.Items.OfType<PhoneModel>().Any(x=>ReferenceEquals(x,selected)));
        var apply=Btn("Выбрать модель",()=>
        {
            if(!sheet.Active||!result.IsVisible||!result.IsEnabled||!StillAvailable())return;
            sheet.Dismiss();
            if(!Available()||!StillAvailable())return;
            picker.SelectedItem=selected;
            picker.Focus();
        },style:"Primary");
        void Select(PhoneModel? model,string hint)
        {
            selected=model;
            apply.IsEnabled=model!=null;
            if(model!=null)title.Text=model.Label;
            detail.Text=model==null?hint:currentVariant!.Model+" · "+
                (downloadsPage?"Показать сборки ":"Проверять выпуски ")+model.SystemName+" для этой модели.";
            result.NameAs(title.Text+". "+detail.Text);
        }
        var alternatives=new PickerResults<PhoneModel>(m=>m.Label,
            m=>{selected=m;apply.IsEnabled=m!=null;},
            m=>m.Numbers==""?(m.Label.Contains(m.Product)?"":m.Product):m.Numbers+"   ·   "+m.Product);
        result.SizeChanged+=(_,e)=>
        {
            if(!e.WidthChanged)return;
            bool narrow=e.NewSize.Width<386;
            title.FontSize=narrow?17:19;
            alternatives.View.Height=body.MinHeight=title.LineHeight+6+detail.LineHeight*(narrow?3:2)+50;
        };
        void Describe(string value)
        {
            capacities.Children.Clear();
            var pick=currentVariant=RadioVariant.Find(value);
            matches=[];
            string query=PickerSearch.Valid(value)?value.Trim():"?";
            if(pick==null&&query.Length>1&&!(query[0] is 'a' or 'A' or 'А' or 'а' &&
                query[1..].TrimStart().FirstOrDefault() is >= '0' and <= '9')&&
                !(query.Length>=4&&query.All(char.IsAsciiDigit)))
            {
                matches=PickerSearch.Models(picker.Items.OfType<PhoneModel>(),query);
                if(matches.Length>0)
                {
                    result.Child=alternatives.View;
                    alternatives.Show(matches);
                    result.NameAs(Locale.Choose("Найдено моделей · ","Matching models · ")+matches.Length);
                    return;
                }
            }
            result.Child=body;
            var options=Choices();
            title.Text=pick?.Name??(string.IsNullOrWhiteSpace(value)?Locale.Choose("Введите название или номер","Enter a name or number"):"Модель не определена");
            string hint=pick==null?Locale.Choose("Для точного поиска нажмите на артикул в строке «Номер модели». Серийный номер не нужен.",
                "Tap the part number beside Model Number to see the A-number. No serial number is needed."):
                pick.WifiOnly?"У этого iPad нет сотового модема. Для загрузки пакетов нужен iPad Wi-Fi + Cellular.":
                options.Length==0?"Точную модификацию не удалось найти. Сверьте модель в общем списке устройств.":
                "Выберите общий объём памяти iPad. Он указан в разделе «Об этом устройстве».";
            Select(options.Length==1?options[0].Model:null,hint);
            if(options.Length<2)return;
            foreach(var option in options)
            {
                bool first=capacities.Children.Count==0;
                var button=capacities.Put(Btn(option.Capacity).Pad(first?0:4,10,first?4:0,0),first?0:1);
                button.MinHeight=40;
                button.Hint(option.Model.Label);
                button.Click+=(_,_)=>
                {
                    if(!sheet.Active||!button.IsVisible||!button.IsEnabled||currentVariant!=pick||
                        !Choices().Any(c=>ReferenceEquals(c.Model,option.Model)))return;
                    foreach(var b in capacities.Children.OfType<ActionButton>())
                    {
                        OnOff(b,b==button,"Surface","Surface");
                        b.Paint(Control.BorderBrushProperty,b==button?"Accent":"Frame");
                    }
                    Select(option.Model,"");
                };
            }
        }
        var search=Search(Locale.Choose("Модель, идентификатор или A-номер","Model name, identifier or A-number"),out var field,Describe);
        GuardNumber(field,Describe,PickerSearch.Limit);
        alternatives.Keys(field,apply,()=>currentVariant!=null&&selected!=null&&StillAvailable());
        Describe("");
        var help=Locale.Choose("Например, 17 Pro Max, iPhone18,1 или A3523. Номер модели указан в «Настройки → Основные → Об этом устройстве».",
            "Try 17 Pro Max, iPhone18,1 or A3523. Find the model number under Settings → General → About.");
        sheet.ShowContent("Поиск iPhone или iPad",Stack(Body(help,14,"Secondary"),search.Pad(0,13),result.Pad(0,13)),
            [Btn("Отмена",sheet.Dismiss),apply],"search",535,query:field);
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>
        {
            if(field.IsVisible&&field.IsEnabled&&sheet.Active)field.Focus();
        });
    }

    static string ModelContext(RadioVariant pick,string catalog)
    {
        string line;
        if(!pick.Tablet)line=pick.Market=="Другие рынки"?"В списке Apple · другие страны и регионы":
            "Где продавалась модель · "+pick.Market;
        else if(pick.WifiOnly)line="Только Wi-Fi";
        else
        {
            line=pick.LteOnly?"Wi-Fi + Cellular · до LTE":
                pick.HasSpecs?"Wi-Fi + Cellular · 5G":"Wi-Fi + Cellular · семейство с 5G";
            if(pick.Market!="Wi-Fi + Cellular")line+=" · "+pick.Market;
        }
        return pick.Matches(catalog)?line:line+"\nОткрытый в гиде каталог относится к другой модели.";
    }

    void ShowRadioModel(GuideSet set,Action back,string? initial=null)
    {
        var choices=RadioVariant.For(set.Target.Product);
        var panel=Stack();
        panel.Put(Body(NumberHelp,14,"Secondary").Pad(0,0,0,11));
        const string title="Номер модели iPhone или iPad";
        var presets=new Dictionary<string,ActionButton>();
        var info=Text("",19,"Ink",true,true);
        var context=Body("",13.5,"Secondary");
        var bands=Text("",14,"AccentInk",true,true);
        var tip=Body("",13.5,"Secondary");
        var result=Card(Stack(info,context.Pad(0,4),bands.Pad(0,10),tip.Pad(0,10)),16,"Tint",12,null);
        AutomationProperties.SetLiveSetting(result,AutomationLiveSetting.Polite);
        RadioVariant? currentModel=null;
        var actions=new WrapPanel();
        var channel=BookAction(actions,"Сверить канал",()=>
        {
            if(sheet.Active&&result.IsVisible&&result.IsEnabled&&currentModel is {HasSpecs:true} model)
                ShowNrChannel(()=>ShowRadioModel(set,back,model.Model),model);
        },"signal");
        var source=Btn("Данные Apple",()=>
        {
            if(sheet.Active&&result.IsVisible&&result.IsEnabled&&currentModel is {SafeSource:true} model)
                OpenProject(model.Source);
        },"external");
        void Describe(string value)
        {
            var pick=currentModel=RadioVariant.Find(value);
            source.IsEnabled=pick!=null;
            channel.Show(pick is {HasSpecs:true});
            foreach(var (model,b) in presets)
            {
                bool selected=pick?.Model==model;
                OnOff(b,selected);
                AutomationProperties.SetItemStatus(b,selected?"Выбрано":"");
            }
            info.Text=pick!=null?pick.Name+" · "+pick.Model:
                string.IsNullOrWhiteSpace(value)?"Выберите номер модели":"Совпадений нет";
            context.Text=pick==null?"Проверьте все четыре цифры. Номер телефона и серийный номер не нужны.":
                ModelContext(pick,set.Target.Product);
            bands.Text=pick is {HasSpecs:true}?string.Join(", ",pick.Bands.Select(b=>"n"+b)):"";
            bands.Show(bands.Text!="");
            tip.Text=pick==null?"Можно ввести номер другого iPhone или iPad. Выбор в гиде сохранится.":
                pick.WifiOnly?"У этого iPad нет сотового модема. Пакеты оператора для него не нужны.":
                pick.LteOnly?"Для мобильного интернета эта модель поддерживает сети до LTE. Добавить 5G сменой профиля нельзя.":
                pick.HasSpecs?"Перечислены диапазоны 5G из спецификации Apple. Доступ к сети зависит также от системы, оператора и тарифа.":
                "Apple указывает номер модели. Перечень частот именно для этой модификации подтвердить не удалось.";
            if(pick?.OtherProduct!=null)tip.Text+=" Для выбора прошивки уточните объём памяти.";
            result.NameAs(string.Join(". ",new[]{info.Text,context.Text,bands.Text,tip.Text}.Where(x=>x!="")));
        }
        panel.Put(Search(title,out var field,Describe));
        GuardNumber(field,Describe);
        if(choices.Length>0)
        {
            string caption=models.FirstOrDefault(x=>x.Product==set.Target.Product)?.Label??choices[0].Name;
            panel.Put(Text("В гиде выбран "+caption,13.1,"Secondary",true,true).Pad(0,12,0,6));
            var buttons=panel.Put(new WrapPanel());
            foreach(var m in choices)
            {
                var button=buttons.Put(Btn(m.Model,()=>{field.Text=m.Model;field.Focus();field.SelectAll();},
                    style:"FilterButton").Pad(0,0,5,4));
                button.Hint(m.Market);
                presets.Add(m.Model,button);
            }
        }
        panel.Put(result.Pad(0,10));
        panel.Put(actions);
        field.Text=initial??"";
        Describe(field.Text);
        sheet.ShowContent("Диапазоны модели",panel,[Btn("К сведениям о 5G",back,"back"),source,
            Btn("Готово",sheet.Dismiss,style:"Primary")],"signal",672,query:field);
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>
        {
            if(field.IsVisible&&field.IsEnabled&&sheet.Active){field.Focus();field.SelectAll();}
        });
    }
}
