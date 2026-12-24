using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static bool BookRead(string value)=>value is not ("" or "Нет данных" or "Не задан" or "Не задано");
    static bool Linked(GuideChoice option,GuideFile file)
        =>option.Key.Length!=0&&(option.Key.Contains('@')?option.Key==file.Id:option.Name==file.Name);
    static CheckBox BookToggle(Panel parent,string title,bool initial,Action<bool> changed)
    {
        var line=parent.Put(Line().Pad(0,4,16,5));
        var toggle=line.Put(new CheckBox{IsChecked=initial,VerticalAlignment=VerticalAlignment.Center}.NameAs(title));
        var label=line.Put(Text(title,13.3,"Secondary").Pad(8));label.Cursor=Cursors.Hand;
        label.MouseLeftButtonUp+=(_,_)=>toggle.IsChecked=toggle.IsChecked!=true;
        toggle.Checked+=(_,_)=>changed(true);toggle.Unchecked+=(_,_)=>changed(false);
        return toggle;
    }
    static void DeviceSummary(Panel parent,DeviceEvidence device,bool compact=false)
    {
        const string caution="По списку нельзя определить, заработают ли услуги в сети.";
        var summary=Stack(Text(device.Status,compact?13.5:14.5,"AccentInk",true,true),
            Body(compact?device.ScopeText:device.Description,compact?12.5:13.4,"Secondary").Pad(0,4),
            Body(caution,compact?12.4:12.9).Pad(0,4));
        parent.Put(Card(summary,compact?11:14,"Subtle",10,null).Pad(0,compact?9:0,0,compact?4:14)).Hint(device.Description+" "+caution);
    }
    static void BookFacts(Panel parent,GuideFile file,bool full=false,bool tablet=false)
    {
        if(file.DeviceEvidence is {} device)DeviceSummary(parent,device);
        if(!tablet&&file.VoiceModes is { Length:>0 and <=8 } modes&&modes.All(m=>m is not null))
        {
            var speech=parent.Put(Stack().Pad(0,0,0,17));
            speech.Put(Text("Режимы речи EVS",16,"Ink",true,true));
            foreach(var value in modes.Select(m=>m.Description).Distinct())
                speech.Put(Body(value,13.7,"Secondary").Pad(0,6));
            speech.Put(Body(VoiceMode.Limit,12.9).Pad(0,5));
            var hint=Stack(Body(VoiceMode.Legend,13.2),Body(VoiceMode.Redundancy,13.2).Pad(0,6));
            BookToggle(speech,"Как читать эти значения",false,show=>hint.Visibility=show?Visibility.Visible:Visibility.Collapsed);
            speech.Put(hint).Visibility=Visibility.Collapsed;
        }
        var fields=Handbook.Examples.Fields;
        var count=file.Values.Count(BookRead);
        var header=parent.Put(Cols(-1,0));
        header.Put(Text("Параметры файла",17.5,"Ink",true,true));
        header.Put(Pill($"{count} из {fields.Length}").Pad(8),1).Hint("Строки, в которых удалось прочитать значение");
        var controls=parent.Put(new WrapPanel().Pad(0,9,0,1));
        var grid=parent.Put(Stack());
        bool limited=!full&&count>0,notes=false;
        void Render()
        {
            grid.Children.Clear();
            foreach(var group in Handbook.Groups)
            {
                var keys=group.Index.Where(i=>!limited||BookRead(file.Field(fields[i]))).ToArray();
                if(keys.Length==0)continue;
                grid.Put(Text(group.Title,14.4,"AccentInk",true,true).Pad(0,13,0,4));
                foreach(var key in keys.Select(i=>fields[i]))
                {
                    var value=file.Field(key);
                    var row=grid.Put(Fact(key,value,FeatureTone(value),13.7,!notes));
                    row.Hint(Handbook.Tip(key));
                    if(notes)
                    {
                        grid.Put(Body(Handbook.Tip(key),12.8).Pad(0,0,0,8));
                        grid.Put(Divider());
                    }
                }
            }
        }
        BookToggle(controls,"Только с данными",limited,v=>{limited=v;Render();});
        BookToggle(controls,"Пояснения",notes,v=>{notes=v;Render();});
        Render();
        parent.Put(Body("«Нет данных» означает, что приложение не нашло явное значение. Функция может работать по умолчанию или определяться сетью.",12.9).Pad(0,12));
    }
    void BookPackage(GuideFile f)
    {
        var meta=Handbook.Manual;
        bool tablet=BookSet.Target.Tablet;
        var own=tablet?null:meta.ByNative(f.Name);
        var note=tablet?null:meta.NoteFor(f.Name,f.Version);
        var related=meta.Entries.Where(x=>!tablet&&x.Choices.Any(c=>Linked(c,f))).ToArray();
        if(bookReturn!=""&&meta.ById(bookReturn) is {} prior)
        {
            var back=bookCanvas.Put(Btn("К оператору · "+prior.Caption,()=>{
                BookForOperator(prior.Id);
                BookResetQuery(bookSavedQuery);BookList(true);BookReveal();
            },"back","QuietButton").Pad(0,0,0,7));
            back.HorizontalAlignment=HorizontalAlignment.Left;
        }
        BookCard(bookCanvas,out var panel);
        var h=panel.Put(Cols(0,-1,0));
        h.Put(BookFlag(f,45).Pad(0,0,14));
        var title=h.Put(Stack(),1);
        title.Put(Text(f.Caption,21,"Ink",true,true));
        title.Put(Text(f.Region.Name+(f.Bundled?"   ·   В комплекте":""),13.5,"Muted",false,true).Pad(0,3));
        h.Put(Icon("copy","Скопировать название и версию",()=>CopyText(f.Caption)).Pad(7),2);
        panel.Put(Body((bookActive.Pane==null?"Пример из гида":"Открытый каталог")+"   ·   "+BookSet.Title,13.1,"Secondary").Pad(0,11));
        if(f.Preview)panel.Put(Body("Настройки прочитаны из проверенной прошивки Apple. Пакет ещё не сохранён.",13.1,"AccentInk").Pad(0,7));
        bool lte=NetworkGuide.For(BookSet.Target.Product)==RadioClass.LteOnly;
        if(f.Values.Length>0)
        {
            var signals=panel.Put(new WrapPanel().Pad(0,8));
            foreach(string k in lte?new[]{"APN интернета","Режим модема"}:
                tablet?new[]{"APN интернета","Режим модема","Выбор 5G в меню"}:new[]{"Приоритет звонков","EVS","Выбор 5G в меню"})
            {
                string v=f.Field(k);
                signals.Put(Pill(k+" · "+v,BookRead(v)?"AccentInk":"Muted",BookRead(v)?"Tint":"Field").Pad(0,4,6,0))
                    .Hint(Handbook.Tip(k));
            }
        }
        if(f.Values.Length>0)panel.Put(ServiceNotice(f.Field(Handbook.Server)).Pad(0,10,0,2));
        if(f.Region.Note!="")panel.Put(Body(f.Region.Note,12.7,"International").Pad(0,6));
        if(lte)panel.Put(Body("Эта модель iPad поддерживает связь до LTE. Параметры 5G и голосовых вызовов в файле не означают, что устройство их поддерживает.",13.5).Pad(0,11));
        else if(tablet)panel.Put(Body("Данные из пакета iPadOS. Голосовые флаги в файле не означают, что iPad умеет звонить через собственную SIM.",13.5).Pad(0,11));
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
        if(note!=null||own!=null)
            panel.Put(Body("Рекомендации относятся к изученным версиям. Для вашей сборки смотрите значения из файла.",12.6).Pad(0,9));
        if(related.Length>0||own!=null)
        {
            panel.Put(Text("Рекомендации по операторам",14.4,"Ink",true,true).Pad(0,14,0,7));
            var choices=panel.Put(new WrapPanel());
            foreach(var op in own==null?related:related.Prepend(own))
            {
                var c=op.Choices.FirstOrDefault(x=>Linked(x,f));
                var b=BookOption(choices,(op.Id=="mtsby"||op.Id=="mts")?op.Caption:op.Name,
                    ()=>BookForOperator(op.Id,c?.Key),false);
                b.Content=Line(BookLogo(op.Id,21).Pad(0,0,8),Text((op.Id=="mtsby"||op.Id=="mts")?op.Caption:op.Name,13.5,"Ink",true));
                b.Hint(op.Goal);
            }
        }
        var buttons=panel.Put(new WrapPanel().Pad(0,4));
        if(f.Values.Length>0)
        {
            var mine=meta.ById(MyOperatorId());
            var alternate=BookSet.Find(mine?.Native??"");
            if(alternate==null||alternate.Id==f.Id||alternate.Values.Length==0)
                alternate=BookSet.Files.Where(x=>x.Id!=f.Id&&x.Values.Length!=0)
                    .OrderByDescending(x=>x.Name==(own?.Choices[0].Name??"MTN_cy"))
                    .ThenByDescending(x=>x.Name=="MTN_cy"||x.Name=="MobiCom_mn")
                    .ThenBy(x=>x.Bundled).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if(alternate!=null)BookAction(buttons,"Сравнить",()=>BookCompare(alternate,f),"compare",true);
            if(BookHistory(f).Length>1)
                BookAction(buttons,"Сравнить выпуски",()=>BookCompareVersions(f),"calendar");
            BookAction(buttons,"От чего зависит 5G",()=>ShowNetwork(BookSet,f,own),"signal");
            BookAction(buttons,"Скопировать",()=>BookCopy(f),"copy");
        }
        if((note?.Refs??own?.Refs) is {} refs)BookAction(buttons,"Источники",()=>BookReferences(refs),"external");
        if(bookActive.Pane is {} pane)
        {
            var target=BookSet.Target;
            ProfileRow? ExactRow()=>target.Same(pane.Model.Target)?
                pane.Model.Rows.FirstOrDefault(r=>r.Name==f.Name&&r.Version==f.Version&&r.Bundled==f.Bundled):null;
            bool Allowed(ProfileRow row)=>!busy&&CanRequest(pane,row)&&!row.Queued&&
                !RequiresArchive(pane,row);
            if(ExactRow() is {CanFetch:true} item&&!RequiresArchive(pane,item))
            {
                var get=BookAction(buttons,"Скачать пакет",()=>{
                    if(current!=Section.Library||bookActive.Pane!=pane||bookKey!=f.Id||
                        ExactRow() is not {} actual||!Allowed(actual))return;
                    _=Fetch(pane,[actual],guided:true);
                },"download",f.Values.Length==0);
                get.Hint("Скачать и проверить только "+f.Caption+" на компьютере. План SIM не изменится.");
                syncBookButton=()=>get.IsEnabled=ExactRow() is {} r&&Allowed(r);
                syncBookButton();
            }
            BookAction(buttons,"К пакету",()=>{
                if(ExactRow() is not {} actual)
                {
                    sheet.Explain("Каталог изменился","Нажмите F5 в гиде, чтобы перечитать список доступных пакетов.");return;
                }
                Navigate(pane==profiles?Section.Profiles:Section.Downloads);
                pane.Select(actual);
                ViewProfile(pane,actual);
            },"arrow");
        }
        BookCard(bookCanvas,out var facts);
        if(f.Values.Length>0)BookFacts(facts,f,tablet:tablet);
        else
        {
            BookInfo(facts,"cloud","Параметры пока не прочитаны","После загрузки и проверки пакета карточка обновится автоматически. Значения из других прошивок сюда не подставляются.");
            if(Handbook.Exact(BookSet.Target) is {} exact&&exact.Find(f.Id) is {} example&&example.Bundled==f.Bundled)
                BookAction(facts,"Пример той же сборки",()=>{
                    if(bookSource.Items.OfType<BookSource>().FirstOrDefault(s=>s.Set==exact) is {} s)bookSource.SelectedItem=s;
                },"book");
        }
        BookStamp(bookCanvas);
    }
    void BookCopy(GuideFile f)
    {
        var lines=new List<string>{ComparisonText.Cell(f.LongTitle+" · "+f.Region.Name),ComparisonText.Cell(bookActive.Label),""};
        if(f.Preview)lines.Insert(2,GuideFile.PreviewNote(f));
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
            lines.Add("");
        }
        foreach(var group in Handbook.Groups)
        {
            lines.Add(group.Title);
            foreach(var i in group.Index)
            {
                string key=Handbook.Examples.Fields[i];
                lines.Add(key+" — "+ComparisonText.Cell(f.Field(key)));
            }
            lines.Add("");
        }
        lines.Add(Caveat);
        CopyText(string.Join(Environment.NewLine,lines));
    }
}
