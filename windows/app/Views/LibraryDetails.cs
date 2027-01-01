using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void FocusNotes(Panel parent,ProfileSearch query,(string Header,FieldReading Cell)[] columns)
    {
        foreach(var group in columns.GroupBy(p=>query.Focus(p.Cell)))
        {
            if(group.Key=="")continue;
            var caption=string.Join("  ·  ",group.Select(p=>p.Header).Distinct());
            var body=Stack(Text(caption,12.9,"AccentInk",true,true),
                Body(group.Key,13.3,"Ink").Pad(0,5,0,0));
            parent.Put(Card(body,12,"Subtle",10,null).Pad(6,3,6,9));
        }
    }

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
        void Topic(string icon,string ru,string en,string ruInfo,string enInfo,string color="AccentInk")
        {
            if(s.Children.Count!=0)s.Put(Divider(14));
            BookInfo(s,icon,Locale.Choose(ru,en),Locale.Choose(ruInfo,enInfo),color);
        }
        Topic("book","Выбор оператора","Choose a carrier",
            "Откройте карточку своей сети и выберите задачу. Если связь устраивает, можно оставить штатный пакет. Просмотр в гиде не загружает файлы и не меняет план.",
            "Open your network and choose a goal. If everything works, you can keep the original package. Browsing the guide does not download packages or change your plan.");
        Topic("info","Что означает параметр","Understand a setting",
            "Нажмите на название строки в таблице, чтобы увидеть объяснение. Нажмите ещё раз, чтобы свернуть его. В словаре можно искать и по сокращениям, и по смыслу. Например, введите USSD или «баланс».",
            "Select a field name in the table for an explanation. Select it again to collapse. The glossary accepts abbreviations and keywords. Try USSD or “balance”.");
        Topic("package","Откуда берутся параметры","Where the settings come from",
            "В «Все модели» можно выбрать устройство и выпуск без интернета. Архив показывает настройки файлов, встроенные примеры добавляют сведения о прошивке. «Профили SIM» и «Загрузки» показывают открытые каталоги. После проверки прошивки можно сравнить параметры ещё до сохранения файла. Версия у каждого пакета своя.",
            "Choose a device and release offline under All models. The archive shows file settings. Built-in examples add information about the firmware. SIM profiles and Downloads show open catalogs. Once the firmware is verified, you can compare settings before saving a file. Each package has its own version.");
        Topic("storage","Профили из комплекта","Included profiles",
            "В разделе «Профили» по умолчанию видны пакеты Apple выбранной сборки. Если в источнике есть комплектные профили, выберите «Комплект», чтобы посмотреть их отдельно. Для возврата к каталогу нажмите Apple.",
            "By default, the Profiles tab shows Apple packages for the selected build. If the source also contains bundled profiles, select Included to view them separately. Select Apple to return to the catalog.");
        Topic("search","Поиск по архиву","Search the archive",
            "Включите «Пояснения» и нажмите «Найти в архиве» под нужной строкой. Можно найти другие профили той же сборки или проследить изменения в выпусках для этой модели. Другие модели вынесены отдельно.",
            "Turn on explanations and choose the archive search below a field. Look up other profiles in this build or track the setting across releases for this model. Other models are listed separately.");
        Topic("journal","Как читать результаты","Read the results",
            "Советы основаны на изученных пакетах и отзывах на 4PDA. Смотрите модель и сборку над таблицей. Даже одинаковые настройки могут давать разные результаты в сети. Для проверки 5G сверяйте возможности устройства, профиль и покрытие отдельно.",
            "Tips draw on examined packages and 4PDA reports. Check the model and build above the table. The same settings can give different network results. For 5G, check device support, profile settings and coverage separately.","Purple");
        Topic("shield","Перед сменой","Before making changes",
            "Запишите имя штатного пакета и APN для интернета и раздачи. Убедитесь, что доступны данные для возврата. Меняйте по одной SIM. Проверьте интернет и раздачу. На iPhone проверьте также звонки и SMS. Повторная активация iMessage может стоить денег.",
            "Record the original package name and the APNs for data and tethering. Make sure you can restore the settings. Change one SIM at a time. Test data and tethering. On iPhone, test calls and texts too. Reactivating iMessage may incur a charge.","Warning");
        if(Handbook.Networks is {} directory)
        {
            string counts=$"iPhone · {directory.Rows.Length}"+(Handbook.NetworksFor(true) is {} pad?$"     iPad · {pad.Rows.Length}":"");
            Topic("signal","Сети и услуги","Networks and services",
                counts+"\nНайдите страну, сеть, профиль или услугу в справочнике Apple без подключения к интернету.",
                counts+"\nFind a country, network, profile or service in the offline Apple directory.");
            s.Put(Btn(Locale.Choose("Сети и услуги","Networks and services"),
                ()=>NetworkBrowser(tablet:BookSet.Target.Tablet),"search","SecondaryButton").Pad(0,10));
        }
        RegionLink(s,BookSet.Target);
        var close=Btn(Locale.Choose("Закрыть","Close"),sheet.Dismiss,style:"Primary");
        sheet.ShowContent(Locale.Choose("Как читать гид","How to read the guide"),s,
            [GlossaryButton(),Btn(Locale.Choose("Все источники","All sources"),()=>BookReferences(Handbook.Manual.Sources.Keys),"external"),
            close],"book",665,focus:close);
    }
    static int BookDifferences(GuideFile a,GuideFile b)
        =>new ProfileComparison(a,b).Differences;
    sealed record BookRevision(GuideFile File,BookSource? Source=null,PackageData? Local=null,string Detail="",string ReferenceOs="")
    {
        public string Title=>Source!=null?ReferenceOs+" · профиль "+File.Version:
            ReferenceOs!=""?File.LongTitle+" · "+ReferenceOs:File.LongTitle;
        public string Header=>Source==null?File.LongTitle:ReferenceOs.Split(" (")[0];
        public string Origin=>Source?.Snapshot==true?"снимок каталога":
            File.Preview?"проверенная прошивка Apple без сохранения пакета":
            Source?.Set.Match is {} m?"совпадение всех файлов с "+m.SourceLabel:
            Source?.Archive==true?"архив прошивок Apple":Source?.Pane==null?"пример из гида":"открытый каталог";
        public override string ToString()=>ReferenceOs!=""?Title:Detail.Length>0?File.Caption+" · "+Detail:Source is null?File.LongTitle:Title;
    }

    // Only the same product and board, with an exact package in each catalog.
    // A built-in alternative from the app is not a release of that OS.
    BookRevision[] BookHistory(GuideFile file,GuideSet[]? additional=null)
    {
        if(file.Bundled||file.Values.Length==0||!ReferenceEquals(BookSet.Selected(file.Id),file))return [];
        var here=BookSet.Target;
        var choices=new List<BookRevision>{new(file,bookActive,ReferenceOs:SystemTitle(here))};
        // The source picker intentionally keeps just the currently relevant
        // matches. History also includes the other verified releases for this
        // exact device. Prefer actual open catalogs and never switch the picker.
        var matches=Handbook.Matches.Where(s=>s.Target.Product==here.Product&&
            StringComparer.OrdinalIgnoreCase.Equals(s.Target.Hardware,here.Hardware))
            .Select(s=>new BookSource(s,null,"Сверено · "+s.Title));
        var archive=(additional??[]).Where(s=>s.Files.Length==1&&s.Files[0].Name==file.Name&&
                s.Target.Same(s.Files[0].ArchiveTarget)&&ArchiveStory.FromArchive(s.Files[0]))
            .Select(s=>new BookSource(s,null,"Архив · "+s.Title,Archive:true));
        foreach(var source in bookSource.Items.OfType<BookSource>().OrderBy(x=>x.Pane==null).Concat(matches).Concat(archive))
        {
            var target=source.Set.Target;
            if(target.Product!=here.Product||!StringComparer.OrdinalIgnoreCase.Equals(target.Hardware,here.Hardware)||
                choices.Any(x=>x.Source!.Set.Target.Build==target.Build))continue;
            var files=source.Set.Files.Where(f=>!f.Bundled&&StringComparer.OrdinalIgnoreCase.Equals(f.Name,file.Name)).Take(2).ToArray();
            if(files.Length==1&&files[0].Values.Length==Handbook.Examples.Fields.Length)
                choices.Add(new(files[0],source,ReferenceOs:SystemTitle(target)));
        }
        return choices.OrderBy(x=>RevisionOrder(x.Source!.Set.Target))
            .ThenBy(x=>x.Source!.Set.Target.Build,StringComparer.Ordinal).ToArray();
    }

    void BookCompare(GuideFile first,GuideFile second,string focusField="",Action? returnToSearch=null)
    {
        var collection=BookView.Comparable().OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(f=>f.SortKey,StringComparer.Ordinal).Select(f=>new BookRevision(f)).ToArray();
        var a=Array.FindIndex(collection,x=>ReferenceEquals(x.File,first));
        var b=Array.FindIndex(collection,x=>ReferenceEquals(x.File,second));
        if(a>=0&&b>=0&&a!=b)ShowComparison(collection,a,b,false,back:returnToSearch,focusField:focusField);
    }

    void BookCompareVersions(GuideFile file)=>PresentHistory(BookHistory(file));

    void PresentHistory(BookRevision[] versions)
    {
        int i=Array.FindIndex(versions,x=>x.Source==bookActive);
        if(i<0||versions.Length<2)return;
        // Start on the adjacent pair which includes the user's explicit choice.
        int pos=Math.Max(0,i-1);
        ShowComparison(versions,pos,pos+1,true);
    }

    static void AddHistory(Panel parent,OtherRelease? note)
    {
        if(note==null)return;
        var heading=Text(note.Title,12.9,note.HasValue?"AccentInk":"Secondary",true,true);
        var noteBody=Body(note.Text,12.9,"Secondary").Pad(0,4,0,0);
        parent.Put(Stack(heading,noteBody).Pad(0,10,0,3));
    }

    // Identical evidence is printed once. The links still come from each
    // individual file, never from a rule borrowed from a neighbouring column.
    static void ComparisonEvidence(Panel parent,bool tablet,params (string Name,GuideFile File,FieldReading Cell)[] columns)
    {
        if(columns.Length==0)return;
        var panel=Stack();
        string tip=Handbook.Tip(columns[0].Cell.Label);
        if(tip!="")panel.Put(Body(tip,13.2,"Secondary").Pad(0,0,0,5));
        foreach(var group in columns.GroupBy(x=>(x.Cell.Path,x.Cell.Detail,History:Handbook.AlsoSeen(x.File,x.Cell))))
        {
            var (path,detail,history)=group.Key;
            if((detail==""||detail==tip)&&history==null)continue;
            if(group.Count()!=columns.Length)
                panel.Put(Text(string.Join("  ·  ",group.Select(x=>x.Name)),13,"AccentInk",true,true).Pad(0,7));
            if(detail!=""&&detail!=tip)panel.Put(Body(detail,13.1,"Secondary").Pad(0,3));
            if(path!="")panel.Put(Text(path,12.1,"Muted",false,true).Pad(0,4));
            AddHistory(panel,history);
        }
        var references=new WrapPanel();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var side in columns)
        {
            int i=Array.IndexOf(Handbook.Examples.Fields,side.Cell.Label);
            if(i<0||FieldContext.Platform(side.File)!=tablet)continue;
            var citation=FieldContext.ReadingLink(side.File,i,side.Cell);
            var link=citation!=null?new GuideLink("Apple · услуги в сети "+citation.Caption,citation.Network.Url):
                Handbook.Manual.SourceFor(side.File,tablet,i);
            if(link is not {Allowed:true} source||!seen.Add(source.Url))continue;
            string label=source.Label;
            var help=Btn(label,()=>
            {
                if(panel.IsVisible&&Window.GetWindow(panel) is ShellWindow shell)shell.OpenProject(source.Url);
            },style:"SecondaryButton");
            help.Content=Text(label+" ↗",12.8,"AccentInk",true,true);
            help.Padding=new Thickness(10,6,10,6);help.MaxWidth=228;
            help.Hint(label+"\n"+source.Url).NameAs("Источник · "+label);
            references.Put(help.Pad(0,8,7));
        }
        if(references.Children.Count>0)panel.Put(references);
        if(panel.Children.Count>0)parent.Put(Card(panel,12,"Subtle",10,null).Pad(0,1,0,10));
    }
    void ShowComparison(BookRevision[] collection,int first,int second,bool history,
        string? origin=null,UIElement? intro=null,string? product=null,Action? back=null,string focusField="")
    {
        var body=Stack();
        string model=product??BookSet.Target.Product;
        bool isPad=model.StartsWith("iPad",StringComparison.Ordinal);
        var radio=NetworkGuide.For(model);
        bool included=!history&&collection.Length>0&&collection.All(x=>x.File.Bundled);
        var headline=origin??(history?collection[0].File.Name+" · "+ModelName(BookSet.Target.Product,models):
            included?"Комплект CarrierPrism":bookActive.Label);
        if(origin==null&&!history&&!included&&bookActive.Evidence is {Length:>0} evidence)headline+="\n"+evidence;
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
        bool diff=focusField.Length==0,describe=false,gaps=false,changingFilter=false;
        var summary=Text("",13.5,"AccentInk",true,true);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(summary,System.Windows.Automation.AutomationLiveSetting.Polite);
        string limit=radio==RadioClass.LteOnly?"Этот iPad поддерживает связь до LTE. Параметры 5G и звонков в файлах не добавляют эти возможности устройству.":
            isPad?"На iPad сравнивайте мобильный интернет, 5G и раздачу. Голосовые параметры в файле не означают, что iPad сможет звонить по SIM.":
            "Счётчик учитывает и различия в правилах ОС и региона. Доступность услуг зависит от сети и тарифа.";
        body.Put(Body(limit,12.9).Pad(0,0,0,10));
        var topics=TopicShelf(body,isPad);
        var review=body.Put(new ReviewPanel());
        var rows=body.Put(Stack());
        ProfileComparison? result=null;
        ComparisonGroup[] visibleGroups=[];
        CheckBox? onlyChanges=null,onlyGaps=null;
        ActionButton copy=Btn("Скопировать",icon:"copy").Hint("Скопировать видимые строки. Адреса центров MMS заменены буквами. Совпадающие адреса обозначены одинаково.");
        ActionButton table=Btn("В таблицу",icon:"table").Hint("Скопировать по столбцам. Вместо адресов центров MMS вставляются буквы.");
        string countLabel="";
        int attempts=0;
        string searchText="";
        var finder=toolbar.Put(Search("Поиск параметров",out var fieldSearch,s=>{searchText=s;Render();}),1);
        fieldSearch.Hint(isPad?"Ctrl + F · Например, 5G, APN или раздача. Можно ввести значение из таблицы.":
            "Ctrl + F · Например, VoWiFi, 5G, EVS или раздача. Если совпадений нет, поиск продолжится в пояснениях.");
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
            if(!history&&preview)context.Text=originNote+Environment.NewLine+"Для установки нужен скачанный пакет.";
            if(history)context.Text=l.Origin!=r.Origin?$"Первый источник — {l.Origin}. Второй — {r.Origin}.":
                preview?"Оба профиля прочитаны из проверенных прошивок Apple без сохранения пакетов.":
                l.Source?.Set.Match!=null?$"У обоих выпусков подтверждено {l.Origin}.":
                l.Source?.Archive==true?"Оба выпуска из архива прошивок Apple для этой модели.":
                l.Source!.Pane==null?"Оба выпуска из примеров в гиде.":"Оба выпуска из открытых каталогов.";
            bool sameHeader=l.Header==r.Header;
            topics(l==r?[]:[(l.Title,l.File),(r.Title,r.File)]);
            if(l==r){review.Update([]);summary.Text=history?"Выберите разные выпуски системы.":"Выберите разные профили.";return;}
            result=new(l.File,r.File,l.Local,r.Local,isPad);
            summary.Text=$"Различий   {result.Differences} из {result.Total}";
            var query=new ProfileSearch(searchText);
            var inNotes=result.ExplanationMatches(query,l.File,r.File);
            ComparisonGroup[] AllMatches()=>result.Filter(false,query,false,inNotes);
            visibleGroups=result.Filter(diff,query,gaps,inNotes);
            review.Update(query.Length==0?PlanReview.Check(result.Groups,isPad,radio):[],r.Title);
            if(gaps)
            {
                int shown=visibleGroups.Sum(g=>g.Items.Length);
                int total=query.Length>0?AllMatches().Sum(g=>g.Items.Length):result.Total;
                summary.Text=$"Неполные данные   {shown} из {total}";
            }
            else if(query.Length>0)
            {
                var matches=(diff?AllMatches():visibleGroups).SelectMany(g=>g.Items).ToArray();
                if(matches.Length>0)summary.Text+=$"   ·   По запросу   {matches.Count(result.VisibleChange)} из {matches.Length}";
            }
            if(inNotes is {Count:>0}&&visibleGroups.Length>0)summary.Text+="   ·   В пояснениях";
            countLabel=summary.Text;
            copy.IsEnabled=table.IsEnabled=visibleGroups.Length>0;
            if(visibleGroups.Length==0)
            {
                if(gaps&&AllMatches().Length>0)
                {
                    rows.Put(Body("Здесь нет строк с неполными данными. Это не гарантирует работу услуг в сети."));
                    rows.Put(Btn("Показать все значения",()=>{if(onlyGaps!=null)onlyGaps.IsChecked=false;},"compare","SecondaryButton").Pad(0,9));
                }
                else if(diff&&AllMatches().Length>0)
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
                    bool observed=result.VisibleChange(field);
                    bool changed=observed&&!field.HasGap;
                    var line=Values();
                    var key=line.Put(GlossaryField(field.Name,out var glossary,13.5).Pad(6,7,6,compact?1:7));
                    if(compact)Grid.SetColumnSpan(key,2);
                    var a=FieldReading.For(l.File,field.Name,field.Left);
                    var b=FieldReading.For(r.File,field.Name,field.Right);
                    line.Put(Text(a.Display,13.5,a.Direct?"Ink":"Secondary",changed,true).Pad(7,compact?2:9,7,9),compact?0:1,y).Hint(a.Help);
                    line.Put(Text(b.Display,13.5,b.Direct?(changed?"AccentInk":"Ink"):"Secondary",changed,true).Pad(7,compact?2:9,7,9),compact?1:2,y).Hint(b.Help);
                    var box=rows.Put(Card(line,0,changed?"Hint":observed?"Subtle":"Clear",8,null).Pad(0,0,0,2));
                    box.Hint(Handbook.Tip(field.Name));
                    if(glossary!=null)rows.Put(glossary);
                    if(!describe&&inNotes!=null)
                    {
                        FocusNotes(rows,query,[(l.Title,a),(r.Title,b)]);
                    }
                    else if(describe)ComparisonEvidence(rows,isPad,(l.Title,l.File,a),(r.Title,r.File,b));
                }
            }
        }
        void SetScope(bool changes,bool missing)
        {
            if(changingFilter)return;
            changingFilter=true;
            try
            {
                diff=changes;gaps=missing;
                if(onlyChanges!=null)onlyChanges.IsChecked=diff;
                if(onlyGaps!=null)onlyGaps.IsChecked=gaps;
            }
            finally{changingFilter=false;}
            Render();
        }
        onlyChanges=BookToggle(options,"Только отличия",diff,v=>SetScope(v,false));
        BookToggle(options,"Пояснения",describe,v=>{describe=v;Render();});
        onlyGaps=BookToggle(options,"Неполные данные",gaps,v=>SetScope(false,v));
        onlyGaps.Hint("Значение отсутствует, скрыто или не даёт однозначного ответа хотя бы в одном профиле.");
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
            var source=headline+(context.Visibility==Visibility.Visible?Environment.NewLine+context.Text:"");
            bool copied=TryCopy(ComparisonText.Format(source,l.Title,r.Title,countLabel,limit,visibleGroups,asTable,l.File,r.File,Locale.English?Locale.Display:null));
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
        if(focusField!="")fieldSearch.Text=focusField;
        else Render();
        var finish=back==null?Btn("Закрыть",sheet.Dismiss,style:"Primary"):
            Btn(focusField==""?"К снимку":"К поиску",back,style:"Primary");
        sheet.ShowContent(history?"Профиль в разных выпусках":"Сравнение профилей",body,[copy,table,finish],"compare",875,query:fieldSearch,note:summary);
    }
}
