using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    const string LocationsTitle="Региональные настройки";
    void RegionLink(Panel panel,Firmware? target,GuideFile? file=null)
    {
        if(target==null||Handbook.Markets is not {} directory)return;
        var policy=Handbook.SystemFor(target);
        var observed=Handbook.ContextFor(target,policy);
        if(observed?.Regions!=true)observed=Handbook.EditionContext(target,policy);
        if(observed?.Regions!=true)return;
        var trace=file==null?null:FileTrace.Read(file).Trace;
        var context=file==null?"":directory.HomeDescription(file,trace);
        var home=directory.Home(trace);
        var controls=panel.Put(new WrapPanel().Pad(0,6,0,9));
        controls.Put(Btn(LocationsTitle,()=>RegionBrowser(target,observed,directory,home),"globe","SecondaryButton")
            .Hint("Открыть региональные файлы той же прошивки. Выбор профиля и SIM не изменится."));
        if(context!="")
        {
            var label=controls.Put(Body(context,13.1,"Secondary").Pad(9,8,4,0));
            label.Hint(home==null?"Сопоставление кода страны с MCC2ISO.plist. Местоположение телефона не проверяется.":
                "HomeBundleIdentifier в пакете · "+home.Id+". Это ссылка внутри файла, а не определение страны SIM.");
        }
    }

    void RegionBrowser(Firmware target,OsObservations observed,MarketEvidence directory,RegionBundle? home)
    {
        var root=Stack();
        root.Put(Text(TargetName(target,models),14.2,"Ink",true,true));
        bool archive=observed.EditionRegions!=null;
        int marked=directory.Items.Count(r=>directory.Policy(r,observed.Tablet,observed).Any());
        string count=archive?"восьми":"девяти";
        string scope=marked>0?$"Файлов с отдельными правилами — {marked}. Выберите регион, чтобы увидеть значения.":
            $"В них нет ни одного из {count} выбранных правил.";
        string model=observed.Tablet?" На iPad смотрите настройки мобильных данных. Правила 5G не меняют возможности модема.":"";
        root.Put(Body($"Для этой сборки проверено {directory.Items.Length} региональных файлов. "+scope+model,
            13.4,"Secondary").Pad(0,6,0,12));
        Action<string>? change=null;
        root.Put(Search("Страна, файл, код сети или параметр",out var query,x=>change?.Invoke(x)));
        query.MaxLength=110;
        query.Hint("Можно найти регион по имени, коду, названию параметра или имени файла. Например, Россия, 250, CY, авиарежим.");
        var fast=root.Put(new WrapPanel().Pad(0,8,0,1));
        var order=root.Put(Cols(-1,0,0).Pad(0,5,0,10));
        var counter=order.Put(Text("",13,"Secondary",true,true).Pad(0,0,9));
        var prev=order.Put(Btn("Назад",style:"SecondaryButton").NameAs("Предыдущие регионы"),1);
        var next=order.Put(Btn("Далее",style:"SecondaryButton").NameAs("Следующие регионы").Pad(6),2);
        var cards=root.Put(Stack());
        const int size=8;
        int page=0;
        bool active=false;
        var found=Array.Empty<RegionBundle>();
        var buttons=new List<(ActionButton Button,string Term)>();
        void Filter(string text)
        {
            bool only=text=="*";
            string value=only?"":text;
            active=only&&!active;
            if(query.Text==value)SearchAll(value);
            else query.Text=value;
        }
        void Add(string label,string term)
        {
            var key=BookOption(fast,label,()=>Filter(term),false);
            key.NameAs("Регион · "+label);
            buttons.Add((key,term));
        }
        Add("Все","");
        if(marked>0)Add("С правилами","*");
        Add("Россия","Russia.bundle");
        Add("Беларусь","Belarus.bundle");
        if(home!=null&&home.Key is not ("Russia" or "Belarus"))
            Add("Из профиля",home.Bundle);
        void Paint()
        {
            cards.Children.Clear();
            int start=page*size,end=Math.Min(start+size,found.Length);
            counter.Text=found.Length>size?$"Файлы {start+1}–{end} из {found.Length}":$"Найдено файлов · {found.Length}";
            prev.IsEnabled=page>0;next.IsEnabled=end<found.Length;
            prev.Show(found.Length>size);next.Show(found.Length>size);
            if(found.Length==0)
            {
                cards.Put(Body("Совпадений нет. Проверьте название региона или выберите «Все».",14).Pad(0,8));
                return;
            }
            foreach(var region in found[start..end])
            {
                var cell=Stack();
                var heading=cell.Put(Cols(-1,0));
                heading.Put(Text(region.Caption,15.2,"Ink",true,true).Pad(0,0,7));
                if(region==home)heading.Put(Pill("Из профиля","AccentInk","Tint"),1);
                cell.Put(Body(region.Bundle+(region.Codes.Length==0?"":"   ·   "+region.Countries),12.8,"Secondary").Pad(0,2));
                if(region.Carriers.Length>0)
                    cell.Put(Body((archive?"Коды сети по справочнику · ":"Коды в файле · ")+string.Join(", ",region.Carriers),12.8,"Secondary").Pad(0,3));
                if(region.Codes.Length>1)
                    cell.Put(Body(string.Join(" · ",region.Codes.Select(code=>directory.Codes[code])),12.6,"Secondary").Pad(0,3));
                var flags=directory.Policy(region,observed.Tablet,observed).ToArray();
                if(flags.Length==0)
                {
                    if(marked>0)cell.Put(Body($"Файл проверен. Отдельных значений для {count} выбранных правил нет.",13.1,"Secondary").Pad(0,6));
                }
                else
                {
                    cell.Put(Divider(9));
                    foreach(var mark in flags)
                    {
                        var pair=cell.Put(Cols(-1,0).Pad(0,3,0,3));
                        pair.Put(Body(mark.Label,13.4,"Ink").Pad(0,1,7));
                        pair.Put(Text(mark.Shown,13.4,mark.Active?"AccentInk":"Secondary",true,true),1);
                        pair.Hint(mark.Path);
                    }
                }
                if(flags.Any(x=>x.Path==FieldReading.Rules[2].Key&&!x.Active))
                    cell.Put(Body("Для звонков по Wi-Fi может потребоваться проверка услуги у оператора. Это не запрет звонков.",12.9,"Secondary").Pad(0,6));
                if(region==home)cell.Put(Body("HomeBundleIdentifier · "+region.Id,12.7,"Secondary").Pad(0,7));
                cards.Put(Card(cell,14,"Subtle",10,null).Pad(0,0,0,9));
            }
        }
        void SearchAll(string term)
        {
            page=0;
            found=directory.Select(term,active,observed.Tablet,observed);
            foreach(var (button,key) in buttons)
            {
                bool on=key==(active?"*":term);
                OnOff(button,on,"Tint","Surface");
                if(button.Content is TextBlock line)line.Ink(on?"AccentInk":"Secondary");
                button.Paint(Control.BorderBrushProperty,on?"Accent":"Stroke");
                System.Windows.Automation.AutomationProperties.SetItemStatus(button,on?"Выбрано":"");
            }
            Paint();
        }
        void Page(int movement)
        {
            if(!sheet.Owns(root))return;
            page=Math.Clamp(page+movement,0,Math.Max(0,(found.Length-1)/size));
            Paint();
            if(Ui.Parent<ScrollViewer>(root) is {} view){SmoothScroll.Cancel(view);view.ScrollToTop();}
            if(movement>0&&!next.IsEnabled)prev.Focus();
            if(movement<0&&!prev.IsEnabled)next.Focus();
        }
        prev.Click+=(_,_)=>Page(-1);next.Click+=(_,_)=>Page(1);
        change=value=>{if(value!="")active=false;SearchAll(value);};
        if(home!=null)query.Text=home.Bundle;else SearchAll("");
        var info=Body("Здесь показаны правила прошивки. Для работы услуги важны также профиль, условия оператора и настройки SIM.",12.7,"Secondary");
        sheet.ShowContent(LocationsTitle,root,[Btn("Закрыть",sheet.Dismiss,style:"Primary")],"globe",710,query:query,note:info);
    }
}
