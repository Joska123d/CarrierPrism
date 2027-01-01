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
        var page=Stack();
        var reference=op==null?source.Label:op.Caption+" · "+source.Label;
        if(source.Evidence.Length>0)reference+=Environment.NewLine+source.Evidence;
        page.Put(Body(reference,13.4,"Secondary"));
        var editor=page.Put(Stack().Show(false));
        var panel=page.Put(Stack());
        var baseInfo=panel.Put(Cols(0,-1,0).Pad(0,12));
        var baseSymbol=baseInfo.Put(new Border().Pad(0,0,10));
        var baseType=Text("",12.6,"Muted",false,true);
        var baseName=Text("",15.2,"Ink",true,true);
        baseInfo.Put(Stack(baseType,baseName),1);
        void Title()
        {
            baseSymbol.Child=Box(trio.Manual?"package":"sim","Accent","Tint",37,18);
            baseType.Text=trio.FromSim?"По данным SIM · совпадают название и версия":trio.Manual?
                "Основа сравнения · выбранный файл":"Штатный профиль по каталогу";
            baseName.Text=trio.Native.LongTitle;
        }
        Title();
        var original=trio;
        bool editing=false;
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
            if(editing)return;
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
                "Сравниваются параметры файлов. На устройстве они могут отличаться. Работу услуг проверьте на своей SIM.":trio.Manual?
                "Выделены отличия от выбранного файла. Порядок вариантов не указывает на совместимость с вашей SIM.":
                "Цвет выделяет отличия от штатного профиля. Услуги зависят от модели и сети.")+
                (preview==""?"":Environment.NewLine+preview);
            count=$"Показано {visible.Length} из {fields.Length}   ·   "+
                (unspecified?"Нет явных значений":gaps?"Неполные данные":$"С отличиями {matches.Count(Differs)}");
            if(!gaps&&incomplete&&!unspecified)hint.Text+=Environment.NewLine+ProfileTrio.IncompleteNote;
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
            if(changing||editing||a<0||b<0)return;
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
        Action<bool>? endDraft=null;
        var close=Btn("Закрыть",sheet.Dismiss,style:"Primary");
        var cancel=Btn("Отмена",()=>endDraft?.Invoke(false),style:"SecondaryButton").Show(false);
        var confirm=Btn("Применить",()=>endDraft?.Invoke(true),style:"Primary").Show(false);
        if(op!=null&&!original.Manual&&!original.FromSim&&!original.Tablet)
        {
            var choose=baseInfo.Put(Btn("Выбрать три",style:"SecondaryButton").Pad(8),2);
            choose.VerticalAlignment=VerticalAlignment.Center;
            choose.Hint("Отметьте три профиля в нужном порядке. Штатный профиль можно исключить.");
            void Choose()
            {
                if(editing||!sheet.Active||!choose.IsVisible||!choose.IsEnabled)return;
                editing=true;++revision;
                editor.Children.Clear();panel.Show(false);editor.Show(true);
                copy.Show(false);table.Show(false);close.Show(false);cancel.Show(true);confirm.Show(true);
                var draft=editor.Put(Stack().Pad(0,12));
                draft.MaxWidth=680;
                draft.HorizontalAlignment=HorizontalAlignment.Stretch;
                // Stale buttons from a previous edit cannot apply an obsolete draft.
                bool Active()=>editing&&draft.IsVisible&&sheet.Active&&editor.Children.Contains(draft);
                GuideFile[] choices=[original.Native,..original.Options];
                var selected=new List<GuideFile>(3){trio.Native,trio.Options[left],trio.Options[right]};
                var toggles=new List<(GuideFile File,CheckBox Box,TextBlock Index)>();
                var intro=draft.Put(Text("Порядок столбцов",16,"Ink",true,true));
                draft.Put(Body("Отметьте три профиля в нужном порядке. Первый станет основой сравнения. Чтобы заменить профиль, снимите с него галочку.",13.5,"Secondary").Pad(0,5,0,10));
                var list=Stack();
                draft.Put(Card(list,10,"Subtle",12,null));
                var actions=draft.Put(new WrapPanel().Pad(0,12));
                var clear=actions.Put(Btn("Снять все",style:"SecondaryButton").Pad(0,0,7,5));
                var reset=actions.Put(Btn("Как в начале",style:"QuietButton").Pad(0,0,0,5));
                bool updating=false;
                void Sync()
                {
                    if(updating)return;
                    updating=true;
                    try
                    {
                        foreach(var (f,box,index) in toggles)
                        {
                            int pos=selected.FindIndex(it=>ReferenceEquals(it,f));
                            box.IsChecked=pos>=0;
                            box.IsEnabled=pos>=0||selected.Count<3;
                            index.Text=pos<0?"":(pos+1).ToString();
                            ((Border)index.Parent).Show(pos>=0);
                            AutomationProperties.SetItemStatus(box,pos<0?"":(pos+1).ToString()+" / 3");
                        }
                        clear.IsEnabled=selected.Count>0;
                        confirm.IsEnabled=original.InOrder(selected)!=null;
                        summary.Text=Locale.Choose("Выбрано профилей","Selected profiles")+"   "+selected.Count+" / 3";
                        summary.Ink("AccentInk");
                    }
                    finally{updating=false;}
                }
                foreach(var f in choices)
                {
                    var line=list.Put(Cols(-1,0).Pad(6,1,6,1));
                    var name=f.LongTitle+(ReferenceEquals(f,original.Native)?" · "+Locale.Choose("Штатный","Stock"):"");
                    var box=BookToggle(line,name,false,check=>{
                        if(updating||!Active())return;
                        if(check)
                        {
                            if(selected.Count<3&&!selected.Any(x=>ReferenceEquals(x,f)))selected.Add(f);
                        }
                        else selected.RemoveAll(x=>ReferenceEquals(x,f));
                        Sync();
                    });
                    box.NameAs(f.LongTitle);
                    box.MinHeight=36;
                    var number=Text("",13,"AccentInk",true);
                    number.TextAlignment=TextAlignment.Center;
                    var order=line.Put(Card(number,0,"Tint",12,null).Pad(0,0,5),1);
                    order.Width=order.Height=25;
                    order.VerticalAlignment=VerticalAlignment.Center;
                    toggles.Add((f,box,number));
                }
                void Finish(ProfileTrio? result)
                {
                    if(!Active())return;
                    if(result!=null)
                    {
                        changing=true;
                        try
                        {
                            trio=result;
                            left=trio.First;right=trio.Second;
                            first.ItemsSource=trio.Options;second.ItemsSource=trio.Options;
                            first.SelectedIndex=left;second.SelectedIndex=right;
                            Title();
                        }
                        finally{changing=false;}
                    }
                    editing=false;
                    editor.Show(false);editor.Children.Clear();panel.Show(true);
                    copy.Show(true);table.Show(true);close.Show(true);cancel.Show(false);confirm.Show(false);
                    endDraft=null;
                    PaintRows();
                    choose.BringIntoView();choose.Focus();
                }
                clear.Click+=(_,_)=>{if(Active()){selected.Clear();Sync();toggles[0].Box.Focus();}};
                reset.Click+=(_,_)=>{
                    if(!Active())return;
                    selected.Clear();
                    selected.AddRange([original.Native,original.Options[original.First],original.Options[original.Second]]);
                    Sync();
                };
                endDraft=save=>{
                    if(!save)Finish(null);
                    else if(original.InOrder(selected) is {} result)Finish(result);
                };
                Sync();
                intro.BringIntoView();toggles.First(t=>t.Box.IsChecked==true).Box.Focus();
            }
            choose.Click+=(_,_)=>Choose();
        }
        refresh=PaintRows;
        async Task Share(bool asTable)
        {
            if(editing||visible.Length==0)return;
            int request=++revision;
            bool ok=TryCopy(trio.Export(reference,left,right,visible,asTable,Locale.English?Locale.Display:null));
            summary.Text=ok?(asTable?"Скопировано по столбцам":"Скопировано для сообщения"):
                "Буфер обмена занят. Повторите копирование.";
            summary.Ink(ok?"Good":"Warning");
            await Task.Delay(ok?2000:3600);
            if(request==revision){summary.Text=count;summary.Ink("AccentInk");}
        }
        copy.Click+=async(_,_)=>await Share(false);
        table.Click+=async(_,_)=>await Share(true);
        PaintRows();
        sheet.ShowContent("Три профиля рядом",page,[copy,table,cancel,confirm,close],
            "compare",1024,query:search,note:summary);
    }
}
