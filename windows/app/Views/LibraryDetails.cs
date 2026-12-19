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
        s.Put(Body("Отчёты на 4PDA описывают опыт отдельных пользователей. Условия тарифа и доступ к услуге уточняйте у своего оператора.",14,"Secondary").Pad(0,0,0,12));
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
        BookInfo(s,"journal","Как читать результаты","Советы составлены по изученным пакетам и отзывам на 4PDA. Факты в таблице относятся только к выбранным модели и сборке. Даже одинаковые параметры не гарантируют одинаковую связь.","Purple");
        s.Put(Divider(14));
        BookInfo(s,"shield","Перед сменой","Запишите имя штатного пакета и APN обеих секций. Убедитесь, что доступны данные для возврата. Меняйте по одной SIM. Проверьте входящие, интернет, раздачу и обычные SMS. Повторная активация iMessage может стоить денег.","Warning");
        s.Put(Text("Коротко о терминах",17,"Ink",true).Pad(0,17,0,4));
        foreach(var (label,hint) in new (string,string)[]{
            ("VoLTE и VoWiFi","Звонки по LTE и по Wi-Fi. Пункт меню не подтверждает, что SIM зарегистрирована для звонков."),
            ("IMS и SMS","IMS обслуживает звонки и сообщения. Работа одного сервиса не подтверждает работу остальных."),
            ("EVS и SWB",Handbook.Tip("EVS")),("Приоритет связи",Handbook.Tip("Приоритет звонков")),
            ("APN","Точка доступа. Интернет, MMS и режим модема могут требовать отдельных значений. «Нет флага правки» не доказывает блокировку на устройстве."),
            ("Смена сети",Handbook.Tip("Передача звонка между сетями")),
            (Handbook.Server,Handbook.Tip(Handbook.Server)+" В поиске по профилям можно ввести домен или слово «сервер»."),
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
    sealed record BookRevision(GuideFile File,BookSource? Source=null)
    {
        public string Title=>Source is null?File.Caption:Source.Set.Title.Split(" · ").Last()+" · профиль "+File.Version;
        public string Header=>Source is null?File.Caption:Source.Set.Title.Split(" · ").Last().Split(" (")[0];
        public string Origin=>Source?.Pane==null?"пример из гида":"открытый каталог";
        public override string ToString()=>Source is null?File.LongTitle:Title;
    }

    // Only the same product and board, with an exact package in each catalog.
    // A built-in alternative from the app is not a release of that OS.
    BookRevision[] BookHistory(GuideFile file)
    {
        if(file.Bundled||file.Values.Length==0)return [];
        var here=BookSet.Target;
        var choices=new List<BookRevision>{new(file,bookActive)};
        foreach(var source in bookSource.Items.OfType<BookSource>().OrderBy(x=>x.Pane==null))
        {
            var target=source.Set.Target;
            if(target.Product!=here.Product||!StringComparer.OrdinalIgnoreCase.Equals(target.Hardware,here.Hardware)||
                choices.Any(x=>x.Source!.Set.Target.Build==target.Build))continue;
            var files=source.Set.Files.Where(f=>!f.Bundled&&f.Name==file.Name&&f.Values.Length>0).Take(2).ToArray();
            if(files.Length==1)choices.Add(new(files[0],source));
        }
        return choices.OrderBy(x=>System.Version.TryParse(x.Source!.Set.Target.Version,out var parsed)?parsed:null)
            .ThenBy(x=>x.Source!.Set.Target.Build,StringComparer.Ordinal).ToArray();
    }

    void BookCompare(GuideFile first,GuideFile second)
    {
        var collection=BookSet.Files.Where(f=>f.Values.Length>0).OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(f=>f.SortKey,StringComparer.Ordinal).Select(f=>new BookRevision(f)).ToArray();
        var a=Array.FindIndex(collection,x=>x.File==first);
        var b=Array.FindIndex(collection,x=>x.File==second);
        if(a>=0&&b>=0)ShowComparison(collection,a,b,false);
    }

    void BookCompareVersions(GuideFile file)
    {
        var versions=BookHistory(file);
        int i=Array.FindIndex(versions,x=>x.Source==bookActive);
        if(i<0||versions.Length<2)return;
        // Start on the adjacent pair which includes the user's explicit choice.
        int pos=Math.Max(0,i-1);
        ShowComparison(versions,pos,pos+1,true);
    }

    void ShowComparison(BookRevision[] collection,int first,int second,bool history)
    {
        var body=Stack();
        var headline=history?collection[0].File.Name+" · "+BookSet.Title.Split(" · ").First():bookActive.Label;
        body.Put(Body(headline,13.7,"Secondary").Pad(0,0,0,12));
        var controls=body.Put(Cols(-1,12,-1));
        var left=controls.Put(Picker(history?"Первый выпуск":"Первый профиль"));
        var right=controls.Put(Picker(history?"Второй выпуск":"Второй профиль"),2);
        left.IsSynchronizedWithCurrentItem=false;right.IsSynchronizedWithCurrentItem=false;
        left.ItemsSource=right.ItemsSource=collection;
        left.SelectedIndex=first;right.SelectedIndex=second;
        if(history)
        {
            void Fit(double width)
            {
                bool stacked=width<662;
                Grid.SetColumn(right,stacked?0:2);Grid.SetRow(right,stacked?1:0);
                Grid.SetColumnSpan(left,stacked?3:1);Grid.SetColumnSpan(right,stacked?3:1);
                right.Margin=new Thickness(0,stacked?9:0,0,0);
            }
            controls.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            controls.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            Fit(ActualWidth-80);controls.SizeChanged+=(_,e)=>Fit(e.NewSize.Width);
        }
        var context=body.Put(Body("",12.8,"Secondary").Pad(0,8,0,0));context.Show(history);
        var options=body.Put(new WrapPanel().Pad(0,11,0,6));
        bool diff=true,describe=false;
        var summary=body.Put(Text("",14,"AccentInk",true,true).Pad(0,4,0,5));
        body.Put(Body("Различия в файлах не доказывают, что функция включится или пропадёт. Если значения нет, состояние услуги неизвестно.",12.9).Pad(0,0,0,10));
        var rows=body.Put(Stack());
        var names=Handbook.Examples.Fields;
        ActionButton? copy=null;
        void Render()
        {
            if(left.SelectedItem is not BookRevision l||right.SelectedItem is not BookRevision r)return;
            rows.Children.Clear();
            var a=l.File;var b=r.File;
            if(history)context.Text=l.Origin!=r.Origin?$"Слева — {l.Origin}. Справа — {r.Origin}.":
                l.Source!.Pane==null?"Оба выпуска из примеров в гиде.":"Оба выпуска из открытых каталогов.";
            if(copy!=null)copy.IsEnabled=l!=r;
            bool sameHeader=l.Header==r.Header;
            if(l==r){summary.Text=history?"Выберите разные выпуски системы.":"Выберите разные профили.";return;}
            int d=BookDifferences(a,b);
            summary.Text=$"Различий   {d} из {names.Length}";
            if(diff&&d==0){rows.Put(Body("Явные значения совпадают. Снимите отметку «Только отличия», чтобы посмотреть все строки."));return;}
            foreach(var group in Handbook.Groups)
            {
                var idx=group.Index.Where(i=>!diff||a.Values[i]!=b.Values[i]).ToArray();
                if(idx.Length==0)continue;
                var top=rows.Put(Cols(-1.22,-1,-1).Pad(0,6,0,4));
                top.Put(Text(group.Title,13.8,"AccentInk",true,true).Pad(7,3,7,3));
                top.Put(Text(sameHeader?l.Title:l.Header,12.6,"Muted",true,true).Pad(7,3,7,3),1);
                top.Put(Text(sameHeader?r.Title:r.Header,12.6,"Muted",true,true).Pad(7,3,7,3),2);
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
        copy=Btn("Скопировать",()=>{
            if(left.SelectedItem is not BookRevision l||right.SelectedItem is not BookRevision r||l==r)return;
            var a=l.File;var b=r.File;
            var lines=new List<string>{headline};
            if(history)lines.Add(context.Text);
            lines.Add($"Различий   {BookDifferences(a,b)} из {names.Length}");
            lines.Add("Параметр\t"+l.Title+"\t"+r.Title);
            foreach(var group in Handbook.Groups)
                foreach(int i in group.Index)
                    if(!diff||a.Values[i]!=b.Values[i])lines.Add(names[i]+"\t"+a.Values[i]+"\t"+b.Values[i]);
            lines.Add(Caveat);CopyText(string.Join(Environment.NewLine,lines));
        },"copy");
        sheet.ShowContent(history?"Профиль в разных выпусках":"Сравнение профилей",body,[copy,Btn("Закрыть",sheet.Dismiss,style:"Primary")],"compare",875);
    }
}
