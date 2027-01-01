using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static bool Linked(GuideSet set,GuideChoice option,GuideFile file)
        =>option.Key.Length!=0&&option.Name==file.Name&&set.Find(option.Key)?.Id==file.Id;
    static CheckBox BookToggle(Panel parent,string title,bool initial,Action<bool> changed)
    {
        var toggle=parent.Put(new CheckBox{IsChecked=initial,VerticalAlignment=VerticalAlignment.Center,MinHeight=28,
            Content=Text(title,13.3,"Secondary",false,true).Pad(6)}.NameAs(title).Pad(0,0,16,1));
        toggle.Checked+=(_,_)=>changed(true);toggle.Unchecked+=(_,_)=>changed(false);
        return toggle;
    }
    static void DeviceSummary(Panel parent,DeviceEvidence device,bool compact=false)
    {
        const string caution="По списку нельзя определить, заработают ли услуги в сети.";
        var summary=Stack(Text(device.Status,compact?13.5:14.5,"AccentInk",true,true),
            Body(compact&&!device.Partial?device.ScopeText:device.Description,compact?12.5:13.4,"Secondary").Pad(0,4),
            Body(caution,compact?12.4:12.9).Pad(0,4));
        parent.Put(Card(summary,compact?11:14,"Subtle",10,null).Pad(0,compact?9:0,0,compact?4:14)).Hint(device.Description+" "+caution);
    }
    // The topic selection is independent of filters. Rebuild only on a real
    // change of columns, and never reuse a collapsed or detached source link.
    static Action<(string Title,GuideFile File)[]> TopicShelf(Panel parent,bool tablet)
    {
        var host=parent.Put(Stack());
        (string Title,GuideFile File)[] saved=[];
        return entries=>
        {
            if(saved.Length==entries.Length&&saved.Zip(entries).All(x=>x.First.Title==x.Second.Title&&
                ReferenceEquals(x.First.File,x.Second.File)))return;
            saved=entries;host.Children.Clear();QuickTopics(host,tablet,entries);
        };
    }
    static void QuickTopics(Panel parent,bool tablet,params (string Title,GuideFile File)[] entries)
    {
        if(!tablet&&entries.Length>1)
            foreach(string message in entries.Select(p=>KitOrigin.Explain(p.File)).OfType<string>().Distinct())
                parent.Put(Body(message,13.2,"Secondary").Pad(0,0,0,11));
        var summary=Stack().Pad(0,0,0,10);
        var nav=summary.Put(new WrapPanel());
        var details=summary.Put(Stack().Show(false));
        ActionButton? selected=null;
        void Populate(Panel panel,ActionButton button,string local,string external,string key)
        {
            if(local!="")
            {
                panel.Put(Text("В профиле",13.1,"Ink",true,true));
                panel.Put(Body(local,13.3,"Secondary").Pad(0,4));
            }
            if(external=="")return;
            panel.Put(Text("Для SIM этой сети",13.1,"Ink",true,true).Pad(0,local==""?0:10));
            panel.Put(Body(external,13.3,"Secondary").Pad(0,4));
            if(Handbook.Manual.Sources.GetValueOrDefault(key) is not {Allowed:true} source)return;
            var help=Btn(source.Category=="Apple"?"Справка Apple":"Сайт оператора",()=>
            {
                if(selected==button&&panel.IsVisible&&Window.GetWindow(button) is ShellWindow shell)shell.OpenProject(source.Url);
            },"external","SecondaryButton",14);
            help.HorizontalAlignment=HorizontalAlignment.Left;
            help.Hint(source.Label+"\n"+source.Url).NameAs("Откуда сведения · "+source.Label);
            panel.Put(help.Pad(0,8));
        }
        var groups=entries.SelectMany(entry=>FieldContext.Topics(entry.File,tablet).Select(value=>(entry.Title,value)))
            .GroupBy(item=>item.value.Row);
        foreach(var group in groups.OrderBy(g=>g.Key switch{14=>0,30=>1,12=>2,15=>3,_=>4}))
        {
            var topic=group.First().value;
            string caption=group.Key==30&&group.Any(x=>x.value.Caption=="eSIM")?"eSIM":topic.Caption;
            var button=nav.Put(Btn(caption,style:"QuietButton").Pad(0,0,6,6));
            button.MinHeight=30;button.FontSize=12.8;button.Padding=new Thickness(10,4,10,4);
            button.Radius=new CornerRadius(10);
            button.NameAs("Подробнее · "+caption).Hint(topic.Tip+" Нажмите ещё раз, чтобы свернуть.");
            OnOff(button,false,"Tint","Subtle");
            button.Click+=(_,_)=>
            {
                if(selected!=null)OnOff(selected,false,"Tint","Subtle");
                details.Children.Clear();
                if(selected==button){selected=null;details.Show(false);return;}
                selected=button;OnOff(button,true,"Tint","Subtle");
                var panel=Stack();
                if(group.Count()<entries.Length)
                    panel.Put(Body($"Подтверждённые сведения есть для {group.Count()} из {entries.Length} профилей. Для остальных доступность услуги уточните у оператора.",12.8).Pad(0,0,0,7));
                var cards=panel.Put(new Grid());
                foreach(var (title,datum) in group)
                {
                    var column=Stack();
                    if(title!="")column.Put(Text(title,13.5,"AccentInk",true,true).Pad(0,0,0,6));
                    Populate(column,button,datum.Local,datum.External,datum.Source);
                    if(group.Count()==1)cards.Put(column);
                    else
                    {
                        var layout=Rows(-1,0);
                        if(column.Children.Count!=0&&column.Children[column.Children.Count-1] is ActionButton source)
                        {
                            column.Children.Remove(source);
                            layout.Put(source,0,1);
                        }
                        layout.Put(column);
                        cards.Put(Card(layout,11,"Surface",9,null));
                    }
                }
                // Compare in parallel when each column can fit a link and
                // readable lines. Reflow the existing controls on resize.
                if(cards.Children.Count>1)
                {
                    bool? across=null;
                    void Arrange(double width)
                    {
                        bool next=width>=cards.Children.Count*266;
                        if(across==next)return;
                        across=next;
                        cards.ColumnDefinitions.Clear();cards.RowDefinitions.Clear();
                        for(int i=0;i<cards.Children.Count;i++)
                        {
                            if(next)cards.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                            else cards.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                            var card=(FrameworkElement)cards.Children[i];
                            Grid.SetColumn(card,next?i:0);Grid.SetRow(card,next?0:i);
                            card.Margin=i==0?new Thickness(0):next?new Thickness(8,0,0,0):new Thickness(0,8,0,0);
                        }
                    }
                    Arrange(summary.ActualWidth-24);
                    cards.SizeChanged+=(_,e)=>{if(e.WidthChanged)Arrange(e.NewSize.Width);};
                }
                var content=details.Put(Card(panel,12,"Subtle",10,null).Pad(0,1,0,5));
                details.Show(true);Motion.Fade(details,false,true,130);
                SmoothScroll.RevealSection(button,content);
            };
        }
        if(nav.Children.Count!=0)parent.Put(summary);
    }
    static void BookKit(Panel parent,GuideFile file)
    {
        if(KitOrigin.Explain(file) is {} source)
            parent.Put(Card(Body(source,13.3,"AccentInk"),11,"Subtle",10,null).Pad(0,9,0,6));
    }
    static void BookFacts(Panel parent,GuideFile file,bool full=false,bool tablet=false,bool withKit=true,
                          Action<int>? findField=null)
    {
        if(!tablet&&withKit)BookKit(parent,file);
        if(file.DeviceEvidence is {} device)DeviceSummary(parent,device);
        QuickTopics(parent,tablet,("",file));
        if(!tablet&&file.VoiceModes is { Length:>0 and <=8 } modes&&modes.All(m=>m is not null))
        {
            var speech=parent.Put(Stack().Pad(0,0,0,17));
            speech.Put(GlossaryField(ProfileAttribute.SpeechGroup,out var voiceHelp,15.5));
            if(voiceHelp!=null)speech.Put(voiceHelp);
            foreach(var value in modes.Select(m=>m.Description).Distinct())
                speech.Put(Body(value,13.7,"Secondary").Pad(0,6));
            speech.Put(Body(VoiceMode.Limit,12.9).Pad(0,5));
            if(modes.Any(x=>x.Receive==null))
                speech.Put(Body(EvsChoices.ReceiveNote,13.1,"Secondary").Pad(0,6));
            var hint=Stack(Body(VoiceMode.Legend,13.2),Body(VoiceMode.Redundancy,13.2).Pad(0,6));
            if(EvsChoices.Explain(modes,receive:false) is {Length:>0} options)
                hint.Put(Card(Body(options,13.1,"Secondary"),12,"Subtle",10,null).Pad(0,9));
            BookToggle(speech,"Как читать эти значения",false,show=>hint.Visibility=show?Visibility.Visible:Visibility.Collapsed);
            speech.Put(hint).Visibility=Visibility.Collapsed;
        }
        var fields=Handbook.Examples.Fields;
        var groups=Handbook.ForDevice(tablet);
        var all=groups.SelectMany(g=>g.Index).ToDictionary(i=>i,i=>FieldReading.For(file,fields[i]));
        var direct=all.Values.Count(f=>f.Direct);
        var context=all.Values.Count(f=>f.Indirect);
        bool hasArchive=all.Values.Any(c=>c.Indirect||c.Kind==ReadingSource.Omitted);
        var alternatives=new Dictionary<int,StackPanel>();
        var versions=new Dictionary<int,StackPanel>();
        var header=parent.Put(Cols(-1,0));
        header.Put(Text("Параметры файла",17.5,"Ink",true,true));
        var counter=header.Put(Pill($"{all.Count} из {all.Count}").Pad(9),1);
        counter.Hint("Сколько строк сейчас видно");
        string Overview()=>Locale.Choose(
            $"В профиле задано {direct} из {all.Count}."+(context==0?"":$" Для {context} строк найдены дополнительные правила.")+
            " Нажмите на название параметра, чтобы узнать его смысл. В «Пояснениях» указаны источники.",
            $"The profile sets {direct} of {all.Count} values."+(context==0?"":$" Additional rules apply to {context} fields.")+
            " Select a field name for a definition. Explanations include the sources.");
        var description=parent.Put(Body(Overview(),13,"Secondary").Pad(0,5,0,9));
        description.IsVisibleChanged+=(_,_)=>{if(description.IsVisible)description.Text=Overview();};
        description.Hint("Показаны настройки файла для выбранной модели. Они не гарантируют доступность услуг на SIM.");
        var controls=parent.Put(new WrapPanel());
        bool limited=false,notes=full,archive=false;
        var records=new List<(int Index,string Term,FieldReading Reading,FrameworkElement Row,StackPanel Note)>();
        var headers=new List<(FrameworkElement Header,int Start,int Count)>();
        string query="";
        var searchHost=parent.Put(new Border().Pad(0,6,0,1));
        var foundInNotes=parent.Put(Body("Показаны совпавшие абзацы. Включите «Пояснения», чтобы прочитать всё.",12.9,"AccentInk").Pad(0,6,0,0));
        var previews=new Dictionary<int,StackPanel>();
        var grid=parent.Put(Stack());
        foreach(var group in groups)
        {
            var title=grid.Put(Text(group.Title,14.4,"AccentInk",true,true).Pad(0,16,0,4));
            headers.Add((title,records.Count,group.Index.Length));
            foreach(var index in group.Index)
            {
                var cell=all[index];
                var section=grid.Put(Stack());
                var row=section.Put(Cols(-1.02,-1.15).Pad(0,9,0,9));
                row.Put(GlossaryField(cell.Label,out var glossary).Pad(0,0,13));
                var value=row.Put(Stack(),1);
                var tone=cell.Direct?FeatureTone(cell.Value):cell.Indirect?"AccentInk":"Secondary";
                value.Put(Text(cell.Value,13.8,tone,cell.Direct||cell.Indirect,true)).TextAlignment=TextAlignment.Right;
                string provenance=cell.Kind==ReadingSource.Omitted?cell.Summaries:
                    cell.Secondary==""?cell.Source:cell.Source+"\n"+cell.Secondary;
                if(provenance!="")
                    value.Put(Text(provenance,12,"Muted",false,true).Pad(0,2)).TextAlignment=TextAlignment.Right;
                row.Hint(cell.Help).NameAs(cell.Label+" · "+cell.Display+(cell.Indirect?"":" · "+cell.Source));
                if(glossary!=null)section.Put(glossary);
                previews[index]=section.Put(Stack().Show(false));
                var note=section.Put(Stack().Show(false));
                if(cell.Kind==ReadingSource.Omitted&&!file.Bundled)
                    versions[index]=section.Put(Stack().Show(false));
                if(cell.Indirect||cell.Kind==ReadingSource.Omitted)
                    alternatives[index]=section.Put(Stack().Show(false));
                section.Put(Divider());
                string english=ProfileRow.Normalize(ProfileGlossary.Label(cell.Label,true));
                records.Add((index,ProfileRow.Normalize(group.Title)+" "+cell.Search+" "+english,cell,section,note));
            }
        }
        var empty=parent.Put(Body("Здесь нет подходящих параметров. Измените запрос или снимите фильтр.",13.5).Pad(0,14,0,5));
        parent.Put(Body("ОС и регион показаны для справки. Если в профиле нет правила, услуга может работать по условиям сети.",12.9).Pad(0,12));
        void Filter()
        {
            var words=new ProfileSearch(query);
            int visible=0;
            bool extra=words.Length>0&&!records.Any(r=>(!limited||r.Reading.Direct)&&words.Match(r.Term));
            foreach(var (index,term,cell,row,note) in records)
            {
                bool show=(!limited||cell.Direct)&&(extra?words.WithNotes(term,cell):words.Match(term));
                row.Show(show);
                if(!show)continue;
                visible++;
                var preview=previews[index];
                preview.Children.Clear();
                if(extra&&!notes)FocusNotes(preview,words,[(cell.Source,cell)]);
                preview.Show(extra&&!notes);
                if(notes&&note.Children.Count==0)
                {
                    var explanation=Stack(Body(cell.Detail,13.1,"Secondary"));
                    if(cell.Path!="")explanation.Put(Text(cell.Path,12.2,"Muted",false,true).Pad(0,5));
                    var citation=FieldContext.ReadingLink(file,index,cell);
                    var guide=citation!=null?new GuideLink("Apple · услуги в сети "+citation.Caption,citation.Network.Url):
                        Handbook.Manual.SourceFor(file,tablet,index);
                    var references=new WrapPanel();
                    if(guide is {Allowed:true} source)
                    {
                        string topic=citation==null?source.Label.Split(" · ")[0]:"Apple · услуги в сети";
                        var help=Btn("Справка · "+topic,()=>
                        {
                            if(Window.GetWindow(note) is ShellWindow shell)shell.OpenProject(source.Url);
                        },"external","SecondaryButton",14);
                        help.HorizontalAlignment=HorizontalAlignment.Left;
                        help.Hint(source.Label+"\n"+source.Url).NameAs("Открыть справку · "+source.Label);
                        references.Put(help.Pad(0,8,7));
                    }
                    if(findField!=null)
                    {
                        var find=Btn("Найти в архиве",()=>{if(note.IsVisible)findField(index);},
                            style:"SecondaryButton");
                        find.NameAs("Найти в архиве · "+cell.Label).Hint("Этот параметр в других выпусках для той же модели и других устройств.");
                        references.Put(find.Pad(0,8));
                    }
                    if(references.Children.Count>0)explanation.Put(references);
                    note.Put(Card(explanation,11,"Subtle",10,null).Pad(0,0,0,9));
                }
                note.Show(notes);
                if(versions.TryGetValue(index,out var history))
                {
                    if((notes||archive)&&history.Children.Count==0&&Handbook.AlsoSeen(file,cell) is {} prior)
                    {
                        AddHistory(history,prior);
                        history.Margin=new Thickness(0,0,0,11);
                    }
                    history.Show((notes||archive)&&history.Children.Count>0);
                }
            }
            foreach(var (h,start,n) in headers)h.Show(records.GetRange(start,n).Any(r=>r.Row.Visibility==Visibility.Visible));
            if(counter.Child is TextBlock shown)shown.Text=$"{visible} из {all.Count}";
            foundInNotes.Show(extra&&visible>0&&!notes);
            empty.Show(visible==0);
        }
        searchHost.Child=Search("Поиск по параметрам и значениям",out _,s=>{query=s;Filter();});
        CheckBox? examples=null;
        var fromFile=BookToggle(controls,"Только из профиля",limited,v=>
        {
            if(v&&examples?.IsChecked==true)examples.IsChecked=false;
            limited=v;Filter();
        });
        fromFile.Hint("Показать явные значения профиля и дополнения для этой модели");
        BookToggle(controls,"Пояснения",notes,v=>{notes=v;Filter();});
        if(hasArchive&&!file.Bundled)
            examples=BookToggle(controls,"Другие выпуски",archive,visible=>
            {
                if(visible&&fromFile.IsChecked==true)fromFile.IsChecked=false;
                archive=visible;
                foreach(var (index,slot) in alternatives)
                {
                    if(visible&&slot.Children.Count==0)
                    {
                        string text=FieldSupport.OtherExamples(file,tablet,index);
                        if(text!="")slot.Put(Body(text,12.9,"AccentInk").Pad(0,0,0,10));
                    }
                    slot.Show(archive&&slot.Children.Count>0);
                }
                Filter();
            });
        examples?.Hint("Сверка с другими сборками на этой модели и примеры из гида по той же платформе. Значения выбранного файла сохраняются.");
        Filter();
    }
    static void TabletFileSection(Panel parent,GuideSet catalog,GuideFile file)
    {
        if(TabletFileEntry.Read(catalog,file) is not {Length:22} values)return;
        int scanned=values.Count(r=>r.Explicit);
        var button=parent.Put(Btn("Другие поля файла  ·  22",style:"QuietButton").Pad(0,12));
        button.HorizontalAlignment=HorizontalAlignment.Left;
        button.NameAs("Другие поля файла iPadOS").Hint("Открыть или закрыть технические сведения о файле. Доступность услуг на iPad здесь не оценивается.");
        var host=parent.Put(Stack());
        host.Show(false);
        void Paint(bool show)
        {
            OnOff(button,show,"Tint","Subtle");
            host.Children.Clear();
            host.Show(show);
            if(!show)return;
            var inner=Stack();
            inner.Put(Text($"Явных значений в файле · {scanned} из 22",14.2,"Ink",true,true));
            inner.Put(Body(TabletFileEntry.Limit,13,"Secondary").Pad(0,5,0,8));
            int other=values.Count(r=>r.Context);
            if(other>0)
                inner.Put(Body("Отдельные условия и связанные записи · "+other,12.8,"AccentInk").Pad(0,0,0,6));
            // The compact summary stays in view, even on a narrow tablet card.
            var card=host.Put(Card(inner,13,"Subtle",10,null).Pad(0,7,0,3));
            var rest=Stack();
            foreach(var value in values.OrderByDescending(r=>r.Explicit).ThenByDescending(r=>r.Context))
            {
                var targetPanel=value.Explicit||value.Context?host:rest;
                var block=targetPanel.Put(Stack().Pad(2,9,2,6));
                block.Put(GlossaryField(value.Title,out var glossary,13.2));
                if(glossary!=null)block.Put(glossary);
                block.Put(Body(value.Value,13.2,value.Explicit?"AccentInk":"Secondary").Pad(0,3));
                block.Put(Body(value.Source+"  ·  "+value.Path,12.3,"Muted").Pad(0,2));
                if(value.Note!="")block.Put(Body(value.Note,12.5,"Secondary").Pad(0,3));
            }
            if(rest.Children.Count!=0)
            {
                if(scanned>0||values.Any(r=>r.Context))
                {
                    rest.Show(false);
                    var options=host.Put(new WrapPanel().Pad(0,5));
                    BookToggle(options,"Показать остальные поля · "+rest.Children.Count,false,state=>rest.Show(state));
                }
                host.Put(rest);
            }
            Motion.Fade(host,false,true,130);
            SmoothScroll.RevealSection(button,card);
        }
        Paint(false);
        button.Click+=(_,_)=>Paint(host.Visibility!=Visibility.Visible);
    }
    void BookPackage(GuideFile f)
    {
        var meta=Handbook.Manual;
        bool tablet=BookSet.Target.Tablet;
        var own=tablet?null:meta.ByNative(f.Name);
        var note=tablet?null:meta.NoteFor(f.Name,f.Version);
        var advice=GuideScope.ForNote(BookSet.Target,f);
        var catalog=BookView;
        var preferred=catalog.Find(f.Name);
        bool StillHere()=>current==Section.Library&&bookPackages&&ReferenceEquals(BookView,catalog)&&
            bookKey==f.Id&&!sheet.Active;
        var related=meta.Entries.Where(x=>!tablet&&!f.Bundled&&x.Choices.Any(c=>Linked(catalog,c,f))).ToArray();
        var direct=!f.Bundled&&preferred?.Id==f.Id?own:null;
        if(bookReturn!=""&&meta.ById(bookReturn) is {} prior)
        {
            var back=bookCanvas.Put(Btn("К оператору · "+prior.Caption,OnBookPage(()=>{
                BookForOperator(prior.Id);
                BookResetQuery(bookSavedQuery);BookList(true);BookReveal();
            }),"back","QuietButton").Pad(0,0,0,7));
            back.HorizontalAlignment=HorizontalAlignment.Left;
        }
        BookCard(bookCanvas,out var panel);
        var h=panel.Put(Cols(0,-1,0));
        h.Put(BookFlag(f,45).Pad(0,0,14));
        var title=h.Put(Stack(),1);
        title.Put(Text(f.Caption,21,"Ink",true,true));
        string network=f.OperatorCaption;
        if(f.KnownIdentifier is {Length:>0} identifier)network="Идентификатор пакета · "+identifier;
        var subtitle=title.Put(Text(f.Region.Name+(network==""?"":"   ·   "+network)+
            (f.Bundled?"   ·   В комплекте":""),13.5,"Muted",false,true).Pad(0,3));
        if(f.KnownIdentifier!="")subtitle.Hint("CFBundleIdentifier из Info.plist. Имя сети в файле отсутствует.");
        else if(network!="")subtitle.Hint("Поле "+f.OperatorMark.Source+" в выбранном файле. Имя при звонках по Wi-Fi настраивается отдельно.");
        h.Put(Icon("copy","Скопировать название и версию",OnBookPage(()=>CopyText(f.Caption))).Pad(7),2);
        string prefix=bookActive.Snapshot?"":bookActive.Archive?"Архив   ·   ":bookActive.Pane==null?"Пример из гида   ·   ":"Открытый каталог   ·   ";
        panel.Put(Body(f.Bundled?"Комплект CarrierPrism":prefix+BookSet.Title,13.1,"Secondary").Pad(0,11));
        if(!tablet)BookKit(panel,f);
        if(f.Preview)panel.Put(Body("Настройки прочитаны из проверенной прошивки Apple. Пакет ещё не сохранён.",13.1,"AccentInk").Pad(0,7));
        bool lte=NetworkGuide.For(BookSet.Target.Product)==RadioClass.LteOnly;
        if(f.Values.Length>0)
        {
            var signals=panel.Put(new WrapPanel().Pad(0,8));
            foreach(string k in lte?new[]{"APN интернета","Режим модема"}:
                tablet?new[]{"APN интернета","Режим модема","Выбор 5G в меню"}:new[]{"Приоритет звонков","EVS","Выбор 5G в меню"})
            {
                var cell=FieldReading.For(f,k);
                signals.Put(Pill(k+" · "+cell.Short,cell.Direct?"AccentInk":"Muted",cell.Direct?"Tint":"Field").Pad(0,4,6,0))
                    .Hint(cell.Help);
            }
        }
        NetworkStamp(panel,f,tablet);
        RegionLink(panel,catalog.Target,f);
        if(GuideFile.AirplaneNote(f.AirplaneCalls,tablet) is {} rule)
            panel.Put(BoxedInfo(rule).Pad(0,10,0,2)).Hint(Handbook.Tip(ProfileAttribute.Airplane));
        if(f.Values.Length>0)panel.Put(ServiceNotice(f.Field(Handbook.Server),file:f).Pad(0,10,0,2));
        if(f.Region.Note!="")panel.Put(Body(f.Region.Note,12.7,"International").Pad(0,6));
        if(lte)panel.Put(Body("Эта модель iPad поддерживает связь до LTE. Параметры 5G и голосовых вызовов в файле не означают, что устройство их поддерживает.",13.5).Pad(0,11));
        else if(tablet)panel.Put(Body("Для iPad сравниваются мобильные данные и раздача интернета. Остальные записи файла не влияют на рекомендации.",13.5).Pad(0,11));
        else if(f.Values.Length==0)
        {
            var info=Stack();
            if(f.Bundled)
                BookInfo(info,"package","Комплект CarrierPrism","В этом источнике есть только название и версия комплектного профиля.");
            else if(bookActive.Snapshot)
                BookInfo(info,"package","В снимке есть только название и версия","Параметры этого пакета ещё не были прочитаны.");
            else BookInfo(info,"cloud",AdviceScope.Unread.Reason(),"После загрузки и проверки здесь появятся сведения о выбранном файле.");
            panel.Put(Card(info,15,"Subtle",12,null).Pad(0,12));
        }
        else if((note!=null||own!=null)&&!advice.Reviewed())BookObserved(panel,advice,f);
        else if(note!=null)
        {
            BookPair(panel,BookSignal("Когда пригодится",note.Benefit),BookSignal("Что учесть",note.Risk,true));
        }
        else if(own!=null)
        {
            panel.Put(Divider(12));
            BookInfo(panel,"sim","Штатный профиль · "+own.Caption,own.Base,"Ink");
        }
        else panel.Put(Body("Проверенных рекомендаций для SIM России и Беларуси нет. Сравните настройки с родным профилем своего оператора.",13.5).Pad(0,11));
        if((note!=null||own!=null)&&advice.Reviewed())
            panel.Put(Body("Рекомендации относятся к изученным версиям. Для вашей сборки смотрите значения из файла.",12.6).Pad(0,9));
        if(related.Length>0||direct!=null)
        {
            panel.Put(Text(advice.Reviewed()?"Рекомендации по операторам":"Справка об операторах",14.4,"Ink",true,true).Pad(0,14,0,7));
            var choices=panel.Put(new WrapPanel());
            foreach(var op in direct==null?related:related.Prepend(direct))
            {
                var c=op.Choices.FirstOrDefault(x=>Linked(catalog,x,f));
                var b=BookSwitch(choices,(op.Id=="mtsby"||op.Id=="mts")?op.Caption:op.Name,
                    ()=>{if(StillHere())BookForOperator(op.Id,c?.Key);},false);
                b.Content=Line(BookLogo(op.Id,21).Pad(0,0,8),Text((op.Id=="mtsby"||op.Id=="mts")?op.Caption:op.Name,13.5,"Ink",true));
                b.Hint(op.Goal);
            }
        }
        if(f.Bundled&&BookOrigin(false).Files.Where(other=>
            StringComparer.OrdinalIgnoreCase.Equals(other.Name,f.Name)).Take(2).ToArray() is [var apple])
        {
            panel.Put(Body("В каталоге Apple для этой сборки есть профиль с тем же именем.",13.2).Pad(0,12));
            BookCommand(panel,"Открыть "+apple.LongTitle,()=>{
                if(StillHere()&&ReferenceEquals(BookOrigin(false).Selected(apple.Id),apple))BookFile(apple.Id,false);
            },"package").Hint("Каталог Apple");
        }
        else if(!tablet&&!f.Bundled&&preferred!=null&&preferred.Id!=f.Id&&
           (own!=null||meta.Entries.Any(op=>op.Choices.Any(c=>Linked(catalog,c,preferred)))))
        {
            panel.Put(Body("Для некоторых операторов в гиде выбрана другая версия. Можно открыть её отдельно.",13.2).Pad(0,12));
            BookCommand(panel,"Открыть "+preferred.LongTitle,()=>{if(StillHere())BookFile(preferred.Id,false);},"package");
        }
        var buttons=panel.Put(new WrapPanel().Pad(0,4));
        if(f.Values.Length>0)
        {
            var origin=bookReturn!=""&&bookCompareOrigin?.Opened==f.Id?bookCompareOrigin:null;
            var mine=meta.ById(MyOperatorId());
            var alternate=origin is {} exactPair?catalog.Selected(exactPair.Other):catalog.Find(mine?.Native??"");
            bool missingPeer=origin!=null&&alternate?.Values.Length!=Handbook.Examples.Fields.Length;
            if(alternate==null||alternate.Id==f.Id||alternate.Values.Length!=Handbook.Examples.Fields.Length)
                alternate=catalog.Comparable().Where(x=>x.Id!=f.Id)
                    .OrderByDescending(x=>x.Name==(own?.Choices[0].Name??"MTN_cy"))
                    .ThenByDescending(x=>x.Name=="MTN_cy"||x.Name=="MobiCom_mn")
                    .ThenBy(x=>x.Bundled).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if(missingPeer)panel.Put(Body("Для сравнения с выбранным профилем нужна точная версия второго пакета из этого каталога.",13.5,"Warning").Pad(0,7));
            if(alternate!=null)BookCommand(buttons,missingPeer?"Выбрать пару":"Сравнить",
                ()=>{if(StillHere())BookCompare(alternate,f);},"compare",true)
                .Hint(alternate.LongTitle+" и "+f.LongTitle+" · "+(f.Bundled?"Комплект CarrierPrism":BookSet.Title));
            if(ProfileTrio.Select(catalog,f,alternate) is {} custom)
            {
                var source=bookActive;
                BookCommand(buttons,"Три профиля рядом",()=>{
                    if(StillHere()&&ReferenceEquals(bookActive,source))
                        ShowTrio(custom,null,f.Bundled?new BookSource(catalog,null,"Комплект CarrierPrism"):source);
                },"table").Hint(f.Bundled?"Сравнить три профиля из комплекта.":"Оставить этот профиль в первой колонке и выбрать два других из того же каталога.");
            }
            VersionButton(buttons,f);
            SurveyCommand(buttons,f);
            BookCommand(buttons,"От чего зависит 5G",()=>ShowNetwork(catalog,f,own),"signal");
            if(Handbook.NetworksFor(tablet) is {} directory)
            {
                string query=directory.Find(f,tablet)!=null?f.Name:f.Region.Code.Length==2?f.Region.Name:"";
                BookCommand(buttons,"Сети и услуги",()=>NetworkBrowser(query,tablet),"signal");
            }
            BookCommand(buttons,"Скопировать",()=>BookCopy(f),"copy");
        }
        buttons.Put(GlossaryButton().Pad(0,6,6,0));
        if((note?.Refs??own?.Refs) is {} refs)BookCommand(buttons,"Источники",()=>BookReferences(refs),"external");
        if(bookActive.Pane is {} pane)
        {
            var target=BookSet.Target;
            ProfileRow? ExactRow()=>target.Same(pane.Model.Target)&&
                pane.Model.Rows.Where(r=>GuideFile.Selection(r)==f.Id).Take(2).ToArray() is [var currentRow]?currentRow:null;
            bool Allowed(ProfileRow row)=>!busy&&CanRequest(pane,row)&&!row.Queued&&
                !RequiresArchive(pane,row);
            if(ExactRow() is {CanFetch:true} item&&!RequiresArchive(pane,item))
            {
                var get=BookCommand(buttons,"Скачать пакет",()=>{
                    if(current!=Section.Library||bookActive.Pane!=pane||bookKey!=f.Id||
                        ExactRow() is not {} actual||!Allowed(actual))return;
                    _=Fetch(pane,[actual],guided:true);
                },"download",f.Values.Length==0);
                get.Hint("Скачать и проверить только "+f.Caption+" на компьютере. План SIM не изменится.");
                syncBookButton=()=>get.IsEnabled=ExactRow() is {} r&&Allowed(r);
                syncBookButton();
            }
            BookCommand(buttons,"К пакету",()=>{
                if(ExactRow() is not {} actual)
                {
                    sheet.Explain("Каталог изменился","Нажмите F5 в гиде, чтобы перечитать список доступных пакетов.");return;
                }
                var section=pane==profiles?Section.Profiles:Section.Downloads;
                Navigate(section);
                if(closing||current!=section||!ReferenceEquals(ExactRow(),actual))return;
                pane.Select(actual);
                if(ReferenceEquals(pane.Selected,actual))ViewProfile(pane,actual);
            },"arrow");
        }
        if(f.Values.Length>0)
        {
            BookCard(bookCanvas,out var facts);
            void Search(int index)
            {
                if(StillHere()&&ReferenceEquals(catalog.Selected(f.Id),f))
                    _=ShowFieldSurvey(f,catalog.Target,index);
            }
            BookFacts(facts,f,tablet:tablet,withKit:false,
                findField:SurveySupported(f,catalog.Target)?Search:null);
            if(tablet)TabletFileSection(facts,BookSet,f);
        }
        else
        {
            if(tablet)panel.Put(Body(bookActive.Snapshot?"Параметры пакета не сохранены в снимке.":AdviceScope.Unread.Reason(),13.4,"Secondary").Pad(0,11));
            if(!f.Bundled&&Handbook.Reference(catalog.Target) is {} exact&&exact.Selected(f.Id) is {Values.Length:>0}&&
                bookSource.Items.OfType<BookSource>().Any(s=>s.Pane==null&&s.Set==exact))
                BookCommand(buttons,exact.Match==null?"Пример той же сборки":"Открыть сверенный пример",()=>{
                    if(!StillHere())return;
                    if(bookSource.Items.OfType<BookSource>().FirstOrDefault(s=>s.Pane==null&&s.Set==exact) is {} s)
                        bookSource.SelectedItem=s;
                },"book").Hint("Открыть справочные сведения для "+f.LongTitle+". На компьютер ничего не загружается.");
            else if(!f.Bundled)
            {
                var page=bookPage;
                ReferenceButton(buttons,catalog.Target,f.Id,()=>StillHere()&&ReferenceEquals(page,bookPage),false);
            }
        }
        BookStamp(bookCanvas);
    }
    void BookCopy(GuideFile f)
    {
        var lines=new List<string>{ComparisonText.Cell(f.LongTitle+" · "+f.Region.Name),ComparisonText.Cell(f.Bundled?"Комплект CarrierPrism":bookActive.Label),""};
        if(f.KnownIdentifier is {Length:>0} recordId)
            lines.Insert(2,ComparisonText.Cell("Идентификатор пакета (CFBundleIdentifier) · "+recordId));
        else if(f.OperatorCaption is {Length:>0} operatorName)
            lines.Insert(2,ComparisonText.Cell(operatorName+" ("+f.OperatorMark.Source+")"));
        if(!f.Bundled&&bookActive.Evidence is {Length:>0} evidence)lines.Insert(2,evidence);
        if(f.Preview)lines.Insert(2,GuideFile.PreviewNote(f));
        if((f.CatalogFamily??f.ArchiveTarget) is {} actual&&actual.Same(BookSet.Target)&&
            KitOrigin.Explain(f) is {} used)lines.Insert(2,ComparisonText.Cell(used));
        if(GuideFile.AirplaneNote(f.AirplaneCalls,BookSet.Target.Tablet) is {} note)
        {
            lines.Add(note);
            lines.Add("");
        }
        if(f.DeviceEvidence is {} device)
        {
            lines.Add(device.Description);
            lines.Add("Список моделей не гарантирует работу услуг.");
            lines.Add("");
        }
        if(!BookSet.Target.Tablet&&f.VoiceModes is { Length:>0 and <=8 } modes&&modes.All(m=>m is not null))
        {
            lines.Add("Режимы речи EVS");
            lines.AddRange(modes.Select(m=>m.Description).Distinct());
            lines.Add(VoiceMode.Limit);
            if(modes.Any(x=>x.Receive==null))lines.Add(EvsChoices.ReceiveNote);
            lines.Add("");
        }
        foreach(var group in Handbook.ForDevice(BookSet.Target.Tablet))
        {
            lines.Add(group.Title);
            foreach(var i in group.Index)
            {
                string key=Handbook.Examples.Fields[i];
                string value=FieldReading.For(f,key).CopyFor(Locale.English?Locale.Display:null);
                lines.Add(Locale.English
                    ?ComparisonText.Share(key,Locale.Display)+" — "+value
                    :key+" — "+value);
            }
            lines.Add("");
        }
        lines.Add(Caveat);
        // Render whole labels before the separator can split a compound key.
        // ForCopy masks values before the localizer sees them.
        CopyText(string.Join(Environment.NewLine,Locale.English
            ?lines.Select(s=>ComparisonText.Share(s,Locale.Display)):lines));
    }
}
