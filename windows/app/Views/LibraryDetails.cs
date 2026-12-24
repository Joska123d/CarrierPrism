using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void BookReferences(IEnumerable<string> keys)
    {
        var s=Stack();
        var groups=keys.Distinct().Select(k=>Handbook.Manual.Sources.GetValueOrDefault(k))
            .OfType<GuideLink>().Where(l=>l.Allowed).DistinctBy(l=>l.Url)
            .GroupBy(l=>l.Category).OrderBy(g=>g.Key=="Отзывы на 4PDA").ToArray();
        if(groups.Length==0)
            s.Put(Body("Для этого примера нет доступных ссылок.",14,"Secondary"));
        else if(LocalOnly)
            s.Put(Body("В автономном режиме нажмите на источник, чтобы скопировать ссылку.",13,"AccentInk").Pad(0,0,0,9));
        foreach(var group in groups)
        {
            if(groups.Length>1||group.Key=="Отзывы на 4PDA")
                s.Put(Text(group.Key,15,"Ink",true,true).Pad(0,group==groups[0]?0:9,0,7));
            if(group.Key=="Отзывы на 4PDA")
                s.Put(Body("Это опыт отдельных пользователей. На вашей модели и в вашей сети результат может отличаться.",13,"Secondary").Pad(0,0,0,9));
            foreach(var item in group)AddLink(item);
        }
        void AddLink(GuideLink link)
        {
            var b=s.Put(Btn(link.Label,()=>{
                if(LocalOnly)CopyText(link.Url);else OpenProject(link.Url);
            },style:"SecondaryButton").Hint(link.Url).Pad(0,0,0,6));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var row=Cols(-1,0);
            row.Put(Text(link.Label,13.8,"Ink",true,true).Pad(0,2,9,2));
            row.Put(Glyph(LocalOnly?"copy":"external",15,"AccentInk"),1);
            b.Content=row;
            b.NameAs((LocalOnly?"Скопировать ссылку на источник · ":"Открыть источник · ")+link.Label);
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
            ("5G","В карточке оператора или профиля нажмите «От чего зависит 5G». Сверьте возможности устройства, параметры файла и доступность сети отдельно.")})
        {
            s.Put(Text(label,14,"Ink",true,true).Pad(0,9));
            s.Put(Body(hint,13.6).Pad(0,3));
        }
        sheet.ShowContent("Как читать гид",s,[Btn("Все источники",()=>BookReferences(Handbook.Manual.Sources.Keys),"external"),
            Btn("Закрыть",sheet.Dismiss,style:"Primary")],"book",665);
    }
    static int BookDifferences(GuideFile a,GuideFile b)
        =>new ProfileComparison(a,b).Differences;
    sealed record BookRevision(GuideFile File,BookSource? Source=null,PackageData? Local=null,string Detail="",string ReferenceOs="")
    {
        public string Title=>Source!=null?ReferenceOs+" · профиль "+File.Version:
            ReferenceOs!=""?File.Caption+" · "+ReferenceOs:File.Caption;
        public string Header=>Source==null?File.Caption:ReferenceOs.Split(" (")[0];
        public string Origin=>File.Preview?"проверенная прошивка Apple без сохранения пакета":
            Source?.Pane==null?"пример из гида":"открытый каталог";
        public override string ToString()=>ReferenceOs!=""?Title:Detail.Length>0?File.Caption+" · "+Detail:Source is null?File.LongTitle:Title;
    }

    // Only the same product and board, with an exact package in each catalog.
    // A built-in alternative from the app is not a release of that OS.
    BookRevision[] BookHistory(GuideFile file)
    {
        if(file.Bundled||file.Values.Length==0)return [];
        var here=BookSet.Target;
        var choices=new List<BookRevision>{new(file,bookActive,ReferenceOs:SystemTitle(here))};
        foreach(var source in bookSource.Items.OfType<BookSource>().OrderBy(x=>x.Pane==null))
        {
            var target=source.Set.Target;
            if(target.Product!=here.Product||!StringComparer.OrdinalIgnoreCase.Equals(target.Hardware,here.Hardware)||
                choices.Any(x=>x.Source!.Set.Target.Build==target.Build))continue;
            var files=source.Set.Files.Where(f=>!f.Bundled&&f.Name==file.Name&&f.Values.Length>0).Take(2).ToArray();
            if(files.Length==1)choices.Add(new(files[0],source,ReferenceOs:SystemTitle(target)));
        }
        return choices.OrderBy(x=>RevisionOrder(x.Source!.Set.Target)).ToArray();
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

    void ShowComparison(BookRevision[] collection,int first,int second,bool history,
        string? origin=null,UIElement? intro=null,string? product=null,Action? back=null)
    {
        var body=Stack();
        string model=product??BookSet.Target.Product;
        bool isPad=model.StartsWith("iPad",StringComparison.Ordinal);
        var radio=NetworkGuide.For(model);
        var headline=origin??(history?collection[0].File.Name+" · "+ModelName(BookSet.Target.Product,models):bookActive.Label);
        body.Put(Body(headline,13.7,"Secondary").Pad(0,0,0,12));
        if(intro!=null)body.Put(intro);
        var controls=body.Put(Cols(-1,0,-1));
        var left=controls.Put(Picker(history?"Первый выпуск":"Первый профиль"));
        var right=controls.Put(Picker(history?"Второй выпуск":"Второй профиль"),2);
        left.IsSynchronizedWithCurrentItem=false;right.IsSynchronizedWithCurrentItem=false;
        left.ItemsSource=right.ItemsSource=collection;
        left.SelectedIndex=first;right.SelectedIndex=second;
        var swap=controls.Put(Icon("swap","Поменять местами"),1);
        swap.VerticalAlignment=VerticalAlignment.Center;
        bool swapping=false;
        void Fit(double width)
        {
            bool stacked=width<(history?662:555);
            Grid.SetColumn(right,stacked?0:2);Grid.SetRow(right,stacked?1:0);
            controls.ColumnDefinitions[2].Width=stacked?GridLength.Auto:new(1,GridUnitType.Star);
            Grid.SetRowSpan(swap,stacked?2:1);
            swap.Margin=new Thickness(7,0,stacked?0:7,0);
            right.Margin=new Thickness(0,stacked?9:0,0,0);
        }
        controls.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        controls.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        Fit(ActualWidth-90);controls.SizeChanged+=(_,e)=>Fit(e.NewSize.Width);
        bool compact=ActualWidth-90<555;
        var context=body.Put(Body("",12.8,"Secondary").Pad(0,8,0,0));context.Show(history);
        var toolbar=body.Put(Cols(-1,0).Pad(0,10,0,6));
        toolbar.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        toolbar.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var options=toolbar.Put(new WrapPanel{VerticalAlignment=VerticalAlignment.Center});
        bool diff=true,describe=false;
        var summary=Text("",13.5,"AccentInk",true,true);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(summary,System.Windows.Automation.AutomationLiveSetting.Polite);
        string limit=radio==RadioClass.LteOnly?"Этот iPad поддерживает связь до LTE. Параметры 5G и звонков в файлах не добавляют эти возможности устройству.":
            isPad?"На iPad сравнивайте мобильный интернет, 5G и раздачу. Голосовые параметры в файле не означают, что iPad сможет звонить по SIM.":
            "Показаны настройки файлов. Работа услуг зависит от сети и тарифа. «Нет данных» означает, что значение неизвестно.";
        body.Put(Body(limit,12.9).Pad(0,0,0,10));
        var review=body.Put(new ReviewPanel());
        var rows=body.Put(Stack());
        ProfileComparison? result=null;
        ComparisonGroup[] visibleGroups=[];
        CheckBox? onlyChanges=null;
        ActionButton copy=Btn("Скопировать",icon:"copy").Hint("Скопировать видимые строки обычным текстом для сообщения.");
        ActionButton table=Btn("В таблицу",icon:"table").Hint("Скопировать видимые строки по столбцам для вставки в таблицу.");
        string countLabel="";
        int attempts=0;
        string searchText="";
        var finder=toolbar.Put(Search("Поиск параметров",out var fieldSearch,s=>{searchText=s;Render();}),1);
        fieldSearch.Hint("Ctrl + F · Например, VoWiFi, 5G, EVS или раздача. Можно ввести значение из таблицы.");
        void FitSearch(double width)
        {
            bool narrow=width<574;
            Grid.SetRow(finder,narrow?1:0);Grid.SetColumn(finder,narrow?0:1);
            Grid.SetColumnSpan(finder,narrow?2:1);Grid.SetColumnSpan(options,narrow?2:1);
            finder.Width=narrow?double.NaN:Math.Min(296,width*.42);
            finder.Margin=new Thickness(0,narrow?5:0,0,0);
        }
        FitSearch(ActualWidth-80);toolbar.SizeChanged+=(_,e)=>FitSearch(e.NewSize.Width);
        void Render()
        {
            if(swapping||left.SelectedItem is not BookRevision l||right.SelectedItem is not BookRevision r)return;
            swap.IsEnabled=l!=r;
            rows.Children.Clear();
            result=null;visibleGroups=[];attempts++;
            copy.IsEnabled=table.IsEnabled=false;summary.Ink("AccentInk");
            string originNote=GuideFile.PreviewNote(l.File,r.File);
            bool preview=originNote!="";
            context.Show(history||preview);
            if(!history&&preview)context.Text=originNote+" Для установки нужен скачанный пакет.";
            if(history)context.Text=l.Origin!=r.Origin?$"Первый источник — {l.Origin}. Второй — {r.Origin}.":
                preview?"Оба профиля прочитаны из проверенных прошивок Apple без сохранения пакетов.":
                l.Source!.Pane==null?"Оба выпуска из примеров в гиде.":"Оба выпуска из открытых каталогов.";
            bool sameHeader=l.Header==r.Header;
            if(l==r){review.Update([]);summary.Text=history?"Выберите разные выпуски системы.":"Выберите разные профили.";return;}
            result=new(l.File,r.File,l.Local,r.Local,isPad);
            summary.Text=$"Различий   {result.Differences} из {result.Total}";
            var query=new ProfileSearch(searchText);
            visibleGroups=result.Filter(diff,query);
            review.Update(query.Length==0?PlanReview.Check(result.Groups,isPad,radio):[],r.Title);
            if(query.Length>0)
            {
                var matches=(diff?result.Filter(false,query):visibleGroups).SelectMany(g=>g.Items).ToArray();
                if(matches.Length>0)summary.Text+=$"   ·   По запросу   {matches.Count(x=>x.Changed)} из {matches.Length}";
            }
            countLabel=summary.Text;
            copy.IsEnabled=table.IsEnabled=visibleGroups.Length>0;
            if(visibleGroups.Length==0)
            {
                if(diff&&result.Filter(false,query).Length>0)
                {
                    rows.Put(Body(query.Length>0?"В найденных строках нет видимых различий. Часть значений может быть неизвестна.":"В доступных данных различий нет."));
                    rows.Put(Btn("Показать все значения",()=>{if(onlyChanges!=null)onlyChanges.IsChecked=false;},"compare","SecondaryButton").Pad(0,9));
                }
                else rows.Put(Body("Параметры не найдены. Проверьте запрос."));
                return;
            }
            foreach(var group in visibleGroups)
            {
                var fields=group.Items;
                Grid Values()
                {
                    if(!compact)return Cols(-1.22,-1,-1);
                    var block=Cols(-1,-1);
                    block.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                    block.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                    return block;
                }
                var top=rows.Put(Values().Pad(0,6,0,4));
                var caption=top.Put(Text(group.Title,13.8,"AccentInk",true,true).Pad(7,3,7,3));
                if(compact)Grid.SetColumnSpan(caption,2);
                int y=compact?1:0;
                top.Put(Text(sameHeader?l.Title:l.Header,12.6,"Muted",true,true).Pad(7,3,7,3),compact?0:1,y);
                top.Put(Text(sameHeader?r.Title:r.Header,12.6,"Muted",true,true).Pad(7,3,7,3),compact?1:2,y);
                foreach(var field in fields)
                {
                    bool changed=field.Changed;
                    var line=Values();
                    var key=line.Put(Text(field.Name,13.5,"Secondary",false,true).Pad(8,9,8,compact?2:9));
                    if(compact)Grid.SetColumnSpan(key,2);
                    line.Put(Text(field.Left,13.5,BookRead(field.Left)?"Ink":"Muted",changed,true).Pad(7,compact?2:9,7,9),compact?0:1,y);
                    line.Put(Text(field.Right,13.5,BookRead(field.Right)?(changed?"AccentInk":"Ink"):"Muted",changed,true).Pad(7,compact?2:9,7,9),compact?1:2,y);
                    var box=rows.Put(Card(line,0,changed?"Hint":"Clear",8,null).Pad(0,0,0,2));
                    box.Hint(Handbook.Tip(field.Name));
                    if(describe)rows.Put(Body(Handbook.Tip(field.Name),12.9).Pad(7,2,7,11));
                }
            }
        }
        onlyChanges=BookToggle(options,"Только отличия",diff,v=>{diff=v;Render();});
        BookToggle(options,"Пояснения",describe,v=>{describe=v;Render();});
        left.SelectionChanged+=(_,_)=>Render();right.SelectionChanged+=(_,_)=>Render();
        swap.Click+=(_,_)=>{
            swapping=true;
            try{(left.SelectedIndex,right.SelectedIndex)=(right.SelectedIndex,left.SelectedIndex);}
            finally{swapping=false;}
            Render();
        };
        async Task Share(bool asTable)
        {
            if(left.SelectedItem is not BookRevision l||right.SelectedItem is not BookRevision r||
                l==r||result==null||visibleGroups.Length==0)return;
            int request=++attempts;
            var source=headline+(context.Visibility==Visibility.Visible?" · "+context.Text:"");
            bool copied=TryCopy(ComparisonText.Format(source,l.Title,r.Title,countLabel,limit,visibleGroups,asTable));
            summary.Text=copied?(asTable?"Скопировано по столбцам":"Скопировано для сообщения"):
                "Буфер обмена занят. Повторите копирование.";
            summary.Ink(copied?"Good":"Warning");
            await Task.Delay(copied?2000:3600);
            if(request!=attempts)return;
            summary.Text=countLabel;
            summary.Ink("AccentInk");
        }
        copy.Click+=async(_,_)=>await Share(false);
        table.Click+=async(_,_)=>await Share(true);
        rows.SizeChanged+=(_,e)=>
        {
            if(e.NewSize.Width<=0||!e.WidthChanged)return;
            bool next=e.NewSize.Width<555;
            if(compact==next)return;
            compact=next;Render();
        };
        Render();
        var finish=back==null?Btn("Закрыть",sheet.Dismiss,style:"Primary"):Btn("К снимку",back,style:"Primary");
        sheet.ShowContent(history?"Профиль в разных выпусках":"Сравнение профилей",body,[copy,table,finish],"compare",875,query:fieldSearch,note:summary);
    }
}
