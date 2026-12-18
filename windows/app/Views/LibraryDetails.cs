using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void BookReferences(IEnumerable<string> keys)
    {
        var s=Stack();
        s.Put(Body("Отчёты на 4ПДА описывают опыт отдельных пользователей. Условия тарифа и доступ к услуге уточняйте у своего оператора.",14,"Secondary").Pad(0,0,0,12));
        foreach(var id in keys.Distinct())
        {
            if(Handbook.Manual.Sources.GetValueOrDefault(id) is not {Allowed:true} link)continue;
            var b=s.Put(Btn(link.Label,()=>{
                try {Process.Start(new ProcessStartInfo(link.Url){UseShellExecute=true});}
                catch(Exception){sheet.Explain("Не удалось открыть ссылку",link.Url);}
            },style:"SecondaryButton").Hint(link.Url).Pad(0,0,0,6));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var row=Cols(-1,0);
            row.Put(Text(link.Label,13.8,"Ink",true,true).Pad(0,2,9,2));
            row.Put(Glyph("external",15,"AccentInk"),1);
            b.Content=row;
        }
        sheet.ShowContent("Источники",s,[Btn("Закрыть",sheet.Dismiss,style:"Primary")],"link",645);
    }
    void BookHelp()
    {
        var s=Stack();
        BookInfo(s,"book","Выбор оператора","Откройте карточку своей сети и выберите задачу. Если связь устраивает, можно оставить штатный пакет. Просмотр в гиде не загружает файлы и не меняет выбранный план.");
        s.Put(Divider(14));
        BookInfo(s,"package","Откуда берутся параметры","В «Гиде» есть встроенные примеры. Источники «Профили SIM» и «Загрузки» показывают открытые каталоги. После проверки прошивки можно сравнить параметры ещё до сохранения файла. Версия у каждого пакета своя.");
        s.Put(Divider(14));
        BookInfo(s,"journal","Как читать результаты","Советы составлены по изученным пакетам и отзывам на 4ПДА. Факты в таблице относятся только к выбранным модели и сборке. Даже одинаковые параметры не гарантируют одинаковую связь.","Purple");
        s.Put(Divider(14));
        BookInfo(s,"shield","Перед сменой","Запишите имя штатного пакета и APN обеих секций. Убедитесь, что доступны данные для возврата. Меняйте по одной SIM. Проверьте входящие, интернет, раздачу и обычные SMS. Повторная активация iMessage может стоить денег.","Warning");
        s.Put(Text("Коротко о терминах",17,"Ink",true).Pad(0,17,0,4));
        foreach(var (label,hint) in new (string,string)[]{
            ("VoLTE и VoWiFi","Звонки по LTE и по Wi-Fi. Пункт меню не подтверждает, что SIM зарегистрирована для звонков."),
            ("IMS и SMS","IMS обслуживает звонки и сообщения. Работа одного сервиса не подтверждает работу остальных."),
            ("EVS и SWB",Handbook.Tip("EVS")),("Приоритет связи",Handbook.Tip("Приоритет звонков")),
            ("APN","Точка доступа. Интернет, MMS и режим модема могут требовать отдельных значений. «Нет флага правки» не доказывает блокировку на устройстве."),
            ("Смена сети",Handbook.Tip("Передача звонка между сетями")),
            ("5G","Выбор в меню не гарантирует 5G на нужной частоте. Важны модель, модем, покрытие и услуги SIM.")})
        {
            s.Put(Text(label,14,"Ink",true,true).Pad(0,9));
            s.Put(Body(hint,13.6).Pad(0,3));
        }
        sheet.ShowContent("Как читать гид",s,[Btn("Все источники",()=>BookReferences(Handbook.Manual.Sources.Keys),"external"),
            Btn("Закрыть",sheet.Dismiss,style:"Primary")],"book",665);
    }
    static int BookDifferences(GuideFile a,GuideFile b)
        =>a.Values.Zip(b.Values).Count(pair=>pair.First!=pair.Second);
    void BookCompare(GuideFile first,GuideFile second)
    {
        var collection=BookSet.Files.Where(f=>f.Values.Length>0).OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(f=>f.SortKey,StringComparer.Ordinal).ToArray();
        if(!collection.Contains(first)||!collection.Contains(second))return;
        var body=Stack();
        body.Put(Body(bookActive.Label,13.7,"Secondary").Pad(0,0,0,12));
        var controls=body.Put(Cols(-1,12,-1));
        var left=controls.Put(Picker("Первый профиль"));
        var right=controls.Put(Picker("Второй профиль"),2);
        left.IsSynchronizedWithCurrentItem=false;right.IsSynchronizedWithCurrentItem=false;
        left.ItemsSource=right.ItemsSource=collection;
        left.SelectedItem=first;right.SelectedItem=second;
        var options=body.Put(new WrapPanel().Pad(0,11,0,6));
        bool diff=true,describe=false;
        var summary=body.Put(Text("",14,"AccentInk",true,true).Pad(0,4,0,5));
        body.Put(Body("Различия в файлах не доказывают, что функция включится или пропадёт. Если значения нет, состояние услуги неизвестно.",12.9).Pad(0,0,0,10));
        var rows=body.Put(Stack());
        var names=Handbook.Examples.Fields;
        void Render()
        {
            if(left.SelectedItem is not GuideFile a||right.SelectedItem is not GuideFile b)return;
            rows.Children.Clear();
            if(a.Id==b.Id){summary.Text="Выберите разные профили.";return;}
            int d=BookDifferences(a,b);
            summary.Text=$"Различий   {d} из {names.Length}";
            if(diff&&d==0){rows.Put(Body("Явные значения совпадают. Снимите отметку «Только отличия», чтобы посмотреть все строки."));return;}
            foreach(var group in Handbook.Groups)
            {
                var idx=group.Index.Where(i=>!diff||a.Values[i]!=b.Values[i]).ToArray();
                if(idx.Length==0)continue;
                var top=rows.Put(Cols(-1.22,-1,-1).Pad(0,6,0,4));
                top.Put(Text(group.Title,13.8,"AccentInk",true,true).Pad(7,3,7,3));
                top.Put(Text(a.Caption,12.6,"Muted",true,true).Pad(7,3,7,3),1);
                top.Put(Text(b.Caption,12.6,"Muted",true,true).Pad(7,3,7,3),2);
                foreach(int i in idx)
                {
                    bool changed=a.Values[i]!=b.Values[i];
                    var line=Cols(-1.22,-1,-1);
                    line.Put(Text(names[i],13.5,"Secondary",false,true).Pad(8,9,8,9));
                    line.Put(Text(a.Values[i],13.5,BookRead(a.Values[i])?"Ink":"Muted",changed,true).Pad(7,9,7,9),1);
                    line.Put(Text(b.Values[i],13.5,BookRead(b.Values[i])?(changed?"AccentInk":"Ink"):"Muted",changed,true).Pad(7,9,7,9),2);
                    var box=rows.Put(Card(line,0,changed?"Hint":"Clear",8,null).Pad(0,0,0,2));
                    box.Hint(Handbook.Tip(names[i]));
                    if(describe)rows.Put(Body(Handbook.Tip(names[i]),12.9).Pad(7,2,7,11));
                }
            }
        }
        BookToggle(options,"Только отличия",diff,v=>{diff=v;Render();});
        BookToggle(options,"Пояснения",describe,v=>{describe=v;Render();});
        left.SelectionChanged+=(_,_)=>Render();right.SelectionChanged+=(_,_)=>Render();
        Render();
        var copy=Btn("Скопировать",()=>{
            if(left.SelectedItem is not GuideFile a||right.SelectedItem is not GuideFile b||a.Id==b.Id)return;
            var lines=new List<string>{bookActive.Label,"Параметр\t"+a.Caption+"\t"+b.Caption};
            foreach(var group in Handbook.Groups)
                foreach(int i in group.Index)
                    if(!diff||a.Values[i]!=b.Values[i])lines.Add(names[i]+"\t"+a.Values[i]+"\t"+b.Values[i]);
            lines.Add(Caveat);CopyText(string.Join(Environment.NewLine,lines));
        },"copy");
        sheet.ShowContent("Сравнение профилей",body,[copy,Btn("Закрыть",sheet.Dismiss,style:"Primary")],"compare",875);
    }
}
