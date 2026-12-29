using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void AttachSetupTrio(StackPanel host,Panel alternatives,SetupSession ctx,SetupGoal goal,
        SetupBaseline prior,SetupOption[] accepted)
    {
        if(accepted.Length<2||prior.Ambiguous||prior.Row is not {CanCompare:true,Data.Features.Count:>0} basis||
            prior.File is not {} initial)return;
        var op=GuidedSetup.Network(ctx.Line);
        var selected=accepted.Select(x=>x.Evidence!).ToArray();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){initial.Id};
        if(!selected.All(f=>names.Add(f.Id)))return;
        var trio=new ProfileTrio(initial,selected,0,1){FromSim=true,Tablet=ctx.Firmware.Tablet};
        var source=new BookSource(new GuideSet(ctx.Firmware,"",[initial,..selected]),profiles,
            Slot(ctx.Slot)+" · "+TargetName(ctx.Firmware,models));
        PackageData[] captured=[basis.Data,..accepted.Select(x=>x.Row.Data)];
        var compare=BookAction(alternatives,"Три профиля рядом",()=>{
            if(!ReferenceEquals(setupPage.Child,host)||setupIdentity!=ctx||setupGoal!=goal||
                current!=Section.Wizard||ctx!=SetupSession.Capture(connected,slot)||
                busy||sheet.Active||setupFetching||writing)return;
            if(captured.Any(p=>!ReferenceEquals(p,profiles.Model.Row(p.Key)?.Data))||
                SetupBaseline.Resolve(ctx,profiles.Model.Rows).Row!=basis||
                accepted.Any(x=>RequiresArchive(profiles,x.Row)))
            {
                setupProblem="Сведения о профилях изменились. Проверьте обновлённые варианты.";
                ShowSetup();return;
            }
            ShowTrio(trio,op,source);
        },"table");
        compare.IsEnabled=!busy&&!setupFetching;
        compare.Hint("Сопоставить файл текущей версии с двумя вариантами. Без загрузки и добавления в план.");
        setupActions["trio"]=compare;
    }

    void ShowTrio(ProfileTrio trio,GuideOperator? op,BookSource source)
    {
        var panel=Stack();
        var reference=op==null?source.Label:op.Caption+" · "+source.Label;
        if(source.Evidence.Length>0)reference+=" · "+source.Evidence;
        panel.Put(Body(reference,13.4,"Secondary"));
        var baseInfo=panel.Put(Cols(0,-1).Pad(0,12));
        baseInfo.Put(Box(trio.Manual?"package":"sim","Accent","Tint",37,18).Pad(0,0,10));
        baseInfo.Put(Stack(Text(trio.FromSim?"По данным SIM · совпадают название и версия":trio.Manual?
            "Основа сравнения · выбранный файл":"Штатный профиль по каталогу",12.6,"Muted",false,true),
            Text(trio.Native.LongTitle,15.2,"Ink",true,true)),1);
        var pickers=panel.Put(Cols(-1,0,-1).Pad(0,11));
        pickers.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        pickers.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var first=pickers.Put(Picker("Первый вариант"));
        var swap=pickers.Put(Icon("swap","Поменять варианты местами"),1);
        var second=pickers.Put(Picker("Второй вариант"),2);
        foreach(var picker in new[]{first,second})
        {
            picker.IsSynchronizedWithCurrentItem=false;
            picker.ItemsSource=trio.Options;
        }
        first.SelectedIndex=trio.First;
        second.SelectedIndex=trio.Second;
        swap.VerticalAlignment=VerticalAlignment.Center;
        void Fit(double width)
        {
            bool narrow=width<620;
            Grid.SetRow(second,narrow?1:0);Grid.SetColumn(second,narrow?0:2);
            Grid.SetRowSpan(swap,narrow?2:1);
            pickers.ColumnDefinitions[2].Width=narrow?GridLength.Auto:new(1,GridUnitType.Star);
            second.Margin=new Thickness(0,narrow?7:0,0,0);
            swap.Margin=new Thickness(6,0,narrow?0:6,0);
        }
        Fit(ActualWidth-96);
        pickers.SizeChanged+=(_,e)=>Fit(e.NewSize.Width);
        var tags=panel.Put(new WrapPanel().Pad(0,10));
        Action? refresh=null;
        bool gaps=false;
        var only=BookToggle(tags,"Только отличия",false,v=>{if(v)gaps=false;refresh?.Invoke();});
        var fast=new Dictionary<string,ActionButton>();
        // A preset selects a topic. Free input additionally searches nearby
        // settings (e.g. a VoWiFi note on the entitlement server row).
        string find="",preset="";
        panel.Put(Search("Параметр или значение",out var search,s=>{
            if(s!=preset)preset="";
            find=s;refresh?.Invoke();
        }).Pad(0,5));
        search.Hint("Ctrl + F · Поиск по трём колонкам, включая названия параметров");
        foreach(var s in trio.Tablet?new[]{"APN","5G","Раздача","LTE"}:new[]{"VoWiFi","5G","SMS","Раздача","EVS"})
        {
            var b=BookOption(tags,s,()=>{
                preset=preset==s?"":s;
                if(search.Text==preset)refresh?.Invoke();
                else search.Text=preset;
            },false);
            b.NameAs("Фильтр · "+s);
            fast.Add(s,b);
        }
        var missing=BookOption(tags,"Неполные данные",()=>{
            gaps=!gaps;
            if(gaps&&only.IsChecked==true)only.IsChecked=false;
            else refresh?.Invoke();
        },false);
        missing.NameAs("Фильтр · Неполные данные").Hint("Оставить строки, где хотя бы для одного из трёх профилей данных недостаточно.");
        bool evidence=false;
        var explanations=BookOption(tags,"Пояснения",()=>{evidence=!evidence;refresh?.Invoke();},false);
        explanations.NameAs("Пояснения в трёх профилях").Hint("Показать ключи, связанные настройки и ссылки на источники для каждого параметра.");
        var hint=panel.Put(Body("",12.8,"Secondary").Pad(0,10,0,7));
        var topics=TopicShelf(panel,trio.Tablet);
        var rows=panel.Put(Stack());
        var summary=Text("",13.5,"AccentInk",true,true);
        AutomationProperties.SetLiveSetting(summary,AutomationLiveSetting.Polite);
        var copy=Btn("Скопировать",icon:"copy").Hint("Скопировать видимые строки. Одинаковые буквы означают одинаковый адрес центра MMS.");
        var table=Btn("В таблицу",icon:"table").Hint("Скопировать по столбцам. Адреса центров MMS заменены буквами.");
        int left=trio.First,right=trio.Second,revision=0;
        bool changing=false,compact=ActualWidth-96<683;
        ProfileTrio.Field[] visible=[];
        string count="";
        void PaintRows()
        {
            ++revision;
            rows.Children.Clear();
            void SetTag(ActionButton b,bool active)
            {
                OnOff(b,active,"Tint","Surface");
                if(b.Content is TextBlock line)line.Ink(active?"AccentInk":"Secondary");
                b.Paint(Control.BorderBrushProperty,active?"Accent":"Stroke");
                AutomationProperties.SetItemStatus(b,active?"Выбрано":"");
            }
            foreach(var (label,b) in fast)SetTag(b,preset==label);
            SetTag(missing,gaps);SetTag(explanations,evidence);
            topics([(trio.Native.LongTitle,trio.Native),(trio.Options[left].LongTitle,trio.Options[left]),
                (trio.Options[right].LongTitle,trio.Options[right])]);
            var fields=trio.Rows(left,right);
            var query=new ProfileSearch(find);
            var readings=fields.ToDictionary(f=>f,f=>trio.Read(f,left,right));
            bool Differs(ProfileTrio.Field f)=>f.Different||readings[f].Delta;
            var matches=fields.Where(f=>f.Includes(query)||(preset==""&&readings[f].Match(query))).ToArray();
            bool inNotes=matches.Length==0&&preset==""&&query.Length>0;
            if(inNotes)matches=fields.Where(f=>query.WithNotes(ProfileRow.Normalize(f.Group+" "+f.Label),
                readings[f].Original,readings[f].First,readings[f].Second)).ToArray();
            visible=gaps?matches.Where(t=>t.HasGap).ToArray():only.IsChecked==true?matches.Where(Differs).ToArray():matches;
            var shown=visible.Length==0?matches:visible;
            bool unspecified=shown.Length>0&&shown.All(x=>x.Unspecified);
            bool incomplete=visible.Any(x=>x.HasGap);
            string preview=GuideFile.PreviewNote(trio.Native,trio.Options[left],trio.Options[right]);
            hint.Text=(unspecified?ProfileTrio.UnknownNote:gaps&&incomplete?ProfileTrio.IncompleteNote:trio.FromSim?
                "Сравниваются файлы каталога. Параметры на устройстве могут отличаться. Работу услуг проверьте на своей SIM.":trio.Manual?
                "Выделены отличия от выбранного файла. Порядок вариантов не указывает на совместимость с вашей SIM.":
                "Цвет выделяет отличия от штатного профиля. Услуги зависят от модели и сети.")+
                (preview==""?"":" "+preview);
            count=$"Показано {visible.Length} из {fields.Length}   ·   "+
                (unspecified?"Нет явных значений":gaps?"Неполные данные":$"С отличиями {matches.Count(Differs)}");
            if(!gaps&&incomplete&&!unspecified)hint.Text+=" "+ProfileTrio.IncompleteNote;
            if(inNotes&&visible.Length>0)count+="   ·   В пояснениях";
            summary.Text=count;summary.Ink("AccentInk");
            copy.IsEnabled=table.IsEnabled=visible.Length!=0;
            if(visible.Length==0)
            {
                bool hidden=matches.Length>0;
                rows.Put(Body(!hidden?"Параметры не найдены.":gaps?"Нет строк с неполными данными. Это не гарантирует работу услуг.":
                    unspecified?"Снимите фильтр отличий, чтобы увидеть все строки.":"В найденных строках нет отличий."));
                if(hidden)rows.Put(Btn("Показать все значения",()=>{
                    if(gaps){gaps=false;PaintRows();}else only.IsChecked=false;
                },"compare","SecondaryButton"));
                else rows.Put(Btn("Очистить поиск",search.Clear,"close","SecondaryButton"));
                return;
            }
            string[] headings=[trio.Native.LongTitle,trio.Options[left].LongTitle,trio.Options[right].LongTitle];
            Grid Wide()=>Cols(-1.22,-1,-1,-1);
            foreach(var group in visible.GroupBy(r=>r.Group))
            {
                var top=rows.Put((compact?Cols(-1):Wide()).Pad(0,8,0,3));
                top.Put(Text(group.Key,13.5,"AccentInk",true,true).Pad(7,3,7,3));
                if(!compact)
                    for(int i=0;i<3;i++)top.Put(Text(headings[i],12.9,"Secondary",true,true).Pad(7,3,7,3),i+1);
                foreach(var field in group)
                {
                    var line=compact?Cols(-1,-1.15):Wide();
                    string[] values=[field.Baseline,field.A,field.B];
                    if(compact)
                        for(int i=0;i<4;i++)line.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                    var key=line.Put(GlossaryField(field.Label,out var glossary,13.6).Pad(6,6,6,compact?1:6));
                    if(compact)Grid.SetColumnSpan(key,2);
                    for(int i=0;i<3;i++)
                    {
                        bool diff=field.ExplicitDifference(values[i])||readings[field].DifferentCenter(i);
                        if(compact)line.Put(Text(headings[i],12.8,"Secondary",false,true).Pad(8,3,7,i==2?9:3),0,i+1);
                        var cell=readings[field].At(i);
                        line.Put(Text(cell.Display,13.5,!cell.Direct?"Secondary":diff?"AccentInk":"Ink",diff,true)
                            .Pad(7,compact?3:8,7,compact&&i!=2?3:8),compact?1:i+1,compact?i+1:0).Hint(cell.Help);
                    }
                    var card=rows.Put(Card(line,0,field.ExplicitDifference(field.A)||field.ExplicitDifference(field.B)?"Hint":readings[field].Delta?"Tint":"Subtle",8,null).Pad(0,0,0,3));
                    card.Hint(Handbook.Tip(field.Label));
                    if(glossary!=null)rows.Put(glossary);
                    if(evidence)
                    {
                        var cells=readings[field];
                        ComparisonEvidence(rows,trio.Tablet,(headings[0],trio.Native,cells.Original),
                            (headings[1],trio.Options[left],cells.First),(headings[2],trio.Options[right],cells.Second));
                    }
                    else if(inNotes)
                    {
                        var cells=readings[field];
                        FocusNotes(rows,query,[(headings[0],cells.Original),(headings[1],cells.First),(headings[2],cells.Second)]);
                    }
                }
            }
        }
        void Pick(int a,int b,bool changedFirst)
        {
            if(changing||a<0||b<0)return;
            if(a==b){if(changedFirst)b=left;else a=right;}
            changing=true;
            try
            {
                first.SelectedIndex=left=a;
                second.SelectedIndex=right=b;
            }
            finally{changing=false;}
            PaintRows();
        }
        first.SelectionChanged+=(_,_)=>Pick(first.SelectedIndex,second.SelectedIndex,true);
        second.SelectionChanged+=(_,_)=>Pick(first.SelectedIndex,second.SelectedIndex,false);
        swap.Click+=(_,_)=>Pick(right,left,true);
        rows.SizeChanged+=(_,e)=>{
            if(!e.WidthChanged||e.NewSize.Width<=0)return;
            bool next=e.NewSize.Width<683;
            if(compact==next)return;
            compact=next;PaintRows();
        };
        refresh=PaintRows;
        async Task Share(bool asTable)
        {
            if(visible.Length==0)return;
            int request=++revision;
            bool ok=TryCopy(trio.Export(reference,left,right,visible,asTable));
            summary.Text=ok?(asTable?"Скопировано по столбцам":"Скопировано для сообщения"):
                "Буфер обмена занят. Повторите копирование.";
            summary.Ink(ok?"Good":"Warning");
            await Task.Delay(ok?2000:3600);
            if(request==revision){summary.Text=count;summary.Ink("AccentInk");}
        }
        copy.Click+=async(_,_)=>await Share(false);
        table.Click+=async(_,_)=>await Share(true);
        PaintRows();
        sheet.ShowContent("Три профиля рядом",panel,[copy,table,Btn("Закрыть",sheet.Dismiss,style:"Primary")],
            "compare",1024,query:search,note:summary);
    }
}
