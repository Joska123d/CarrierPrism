using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// Examples are read-only. Only a selected live catalog can save a verified file, never change the SIM plan.
internal sealed partial class ShellWindow
{
    sealed record BookSource(GuideSet Set,CatalogPane? Pane,string Label,bool Snapshot=false,bool Archive=false):IPickerLines
    {
        int Split=>Math.Max(Label.LastIndexOf(" · iOS ",StringComparison.Ordinal),
                            Label.LastIndexOf(" · iPadOS ",StringComparison.Ordinal));
        public string Device=>Split>=0?Label[..Split]:Label;
        public string Release=>Split>=0?Label[(Split+3)..]:"";
        public string Caption=>Release==""?Label:Device+"\n"+Release;
        public string Evidence=>Archive?
            "Параметры из прошивки Apple для выбранной модели. Услуги зависят от оператора, SIM и тарифа.":
            Snapshot?
            "Каталог закрыт. Чтобы скачать пакет, откройте «Загрузки» или подключите устройство.":
            Set.Match is {} m?
            $"Файлы всех профилей совпали с образцом из {m.SourceLabel}. Проверено пакетов — {m.Count}. Параметры взяты из этого образца.":"";
        public override string ToString()=>Label;
    }
    readonly Grid bookLayout=Cols(280,-1);
    readonly StackPanel bookIndex=Stack(),bookCanvas=Stack();
    readonly TextBlock bookTotal=Text("",12.4,"Muted",true,true);
    readonly ComboBox bookSource=Picker("Откуда взять параметры профилей");
    readonly List<(ActionButton Button,string Id)> bookRows=[];
    readonly Dictionary<string,string> bookChoices=[];
    // Query previews are discarded on the next search and never recorded as
    // a user's actual choice, let alone added to an installation plan.
    readonly Dictionary<string,GuideChoice> bookPreviews=[];
    static readonly GuideChoice noBookChoice=new("","","","");
    GuideChoice BookChoice(GuideOperator op)
    {
        var choices=op.CatalogChoices(BookOrigin(false)).ToArray();
        var key=bookPreviews.GetValueOrDefault(op.Id)?.Key??bookChoices.GetValueOrDefault(op.Id);
        return (key==null?choices.FirstOrDefault():choices.FirstOrDefault(x=>x.Key==key))??noBookChoice;
    }
    ActionButton bookNetworks=null!,bookFiles=null!,bookBack=null!;
    TextBox bookQuery=null!;
    Border bookNav=null!;
    Grid bookRight=null!;
    ScrollViewer bookScroll=null!,bookCards=null!;
    bool bookSuppress,bookHasDetails,bookPackages,bookFirst=true;
    string bookId="",bookKey="",bookReturn="",bookSavedQuery="",bookAutoLine="",bookUnavailable="";
    // Both directions of the operator card must open the same pair. In
    // particular, switching to SIM 2 in the guide does not select it for a write.
    (string Opened,string Other)? bookCompareOrigin;
    BookSource bookActive=null!;
    GuideSet BookSet=>bookActive.Set;
    // The full snapshot remains available for exact source links and archive
    // identity checks. UI controls see just one immutable projection at a time.
    GuideSet? bookOriginSet,bookAppleView,bookKitView;
    bool bookKits;
    Border bookOrigins=null!;
    ActionButton bookAppleTab=null!,bookKitTab=null!;
    GuideSet BookView=>BookOrigin(bookPackages&&bookKits);
    GuideSet BookOrigin(bool bundled)
    {
        var source=BookSet;
        if(!ReferenceEquals(source,bookOriginSet))
        {
            bookOriginSet=source;
            bookAppleView=bookKitView=null;
        }
        if(bundled)return bookKitView??=source.ByOrigin(true);
        return bookAppleView??=source.ByOrigin(false);
    }
    void ResetBookOrigin(bool bundled=false,bool keepCriteria=false)
    {
        bookKits=bundled;
        bookKey=bookUnavailable=bookReturn=bookSavedQuery="";
        bookCompareOrigin=null;
        bookPreviews.Clear();
        if(!keepCriteria)bookSelected.Clear();
        BookResetQuery();
    }
    void BookSelectOrigin(bool bundled)
    {
        if(closing||sheet.Active||current!=Section.Library||!bookPackages||bookKits==bundled||
           bundled&&BookOrigin(true).Files.Length==0)return;
        // Preserve the text as in Downloads. A result always comes from the
        // new source, even if the old name is unavailable there.
        var query=bookQuery.Text;
        ResetBookOrigin(bundled);
        BookResetQuery(query);
        BookList(true);
        BookFocus();
    }
    int bookLimit;
    bool BookTight=>bookLayout.ActualWidth is >0 and <756;
    string MyOperatorId()=>connected?.Lines.GetValueOrDefault(slot) is {} sim?OperatorIdentity.Line(sim):"";
    UIElement MakeLibrary()
    {
        var tools=Line();
        tools.Put(bookSource.Pad(0,0,9));
        bookSource.FontSize=13;
        bookSource.MinHeight=46;
        bookSource.Tag="GuideSource";
        bookSource.SetResourceReference(ItemsControl.ItemTemplateProperty,"GuideSourceChoice");
        bookSource.IsSynchronizedWithCurrentItem=false;
        bookSource.SelectionChanged+=(_,_)=>{
            if(closing||bookSuppress||bookSource.SelectedItem is not BookSource selected)return;
            var before=bookActive.Set.Target;
            var after=selected.Set.Target;
            bool changed=!before.Same(after);
            bool sameDevice=before.Product==after.Product&&
                StringComparer.OrdinalIgnoreCase.Equals(before.Hardware,after.Hardware);
            // Keep only an explicit Apple ID on the same board. Never carry
            // a kit selection across sources or choose a nearby row by index.
            string requested=bookKits||!sameDevice?"":bookKey==""?bookUnavailable:bookKey;
            bool clear=bookPackages&&(bookKits||changed&&requested=="");
            if(changed)bookChoices.Clear();
            if(bookKits||changed&&bookPackages)ResetBookOrigin(keepCriteria:!bookKits);
            AdaptCriteria(bookActive.Set.Target,selected.Set.Target);
            if(!ReferenceEquals(bookActive.Set,selected.Set))bookDescriptions.Clear();
            bookActive=selected;
            if(clear)
            {
                BookList(false);BookDraw(false);
                if(BookTight)BookShowList();
                return;
            }
            if(bookPackages&&requested!="")
            {
                if(BookView.Selected(requested)==null)
                {
                    bookUnavailable=requested;bookKey="";
                    BookList(false);BookTop(bookCards);
                    BookMissing(requested);
                    return;
                }
                bookUnavailable="";
                bookKey=requested;
            }
            bool filter=bookPackages||bookQuery.Text.Length>0;
            BookList(filter);
            if(!filter)BookDraw();
        };
        allModels=tools.Put(Btn(ArchiveTitle,()=>_=OpenArchive(),"device","SecondaryButton",17)
            .Hint("Выбрать модель и версию iOS или iPadOS для просмотра без интернета").Pad(0,0,6));
        tools.Put(Icon("info","Как читать гид и обозначения",BookHelp,20));
        pageButtons[Section.Library]=tools;
        var panel=Rows(0,0,0,-1);
        bookNav=bookLayout.Put(Card(panel,12));
        var tabs=Cols(-1,-1);
        panel.Put(Card(tabs,3,"Field",11,null));
        bookNetworks=tabs.Put(Btn("Операторы",()=>BookTab(false),style:"FilterButton"));
        bookFiles=tabs.Put(Btn("Профили",()=>BookTab(true),style:"FilterButton"),1);
        foreach(var b in new[]{bookNetworks,bookFiles}){b.Padding=new Thickness(5,5,5,5);b.MinHeight=33;}
        var searchAndFilter=panel.Put(Stack().Pad(0,11),0,1);
        var origins=Cols(-1,-1);
        bookOrigins=searchAndFilter.Put(Card(origins,3,"Field",11,null).Pad(0,0,0,7));
        bookAppleTab=origins.Put(Btn("Apple",()=>BookSelectOrigin(false),style:"FilterButton")
            .Hint("Профили Apple для выбранной модели и сборки ОС"));
        bookKitTab=origins.Put(Btn("Комплект",()=>BookSelectOrigin(true),style:"FilterButton")
            .Hint("Профили из комплекта CarrierPrism, доступные в этом источнике"),1);
        foreach(var tab in new[]{bookAppleTab,bookKitTab}){tab.Padding=new Thickness(4,4,4,4);tab.MinHeight=30;}
        bookOrigins.Show(false);
        var searchRow=searchAndFilter.Put(Cols(-1,0));
        searchRow.Put(Search("Поиск по списку",out bookQuery,_=>{if(!bookSuppress)BookList(true);}));
        bookFilter=searchRow.Put(Icon("sliders","Подбор по параметрам",BookFilterDialog,17).Pad(6),1);
        bookClear=searchAndFilter.Put(Btn("Сбросить фильтры",BookClearFilter,"close","QuietButton").Pad(0,6));
        bookClear.Ink("AccentInk");
        bookQuery.PreviewKeyDown+=(_,e)=>{
            if(e.Key is not (Key.Enter or Key.Down)||bookRows.Count==0||e.IsRepeat||
                e.KeyboardDevice.Modifiers!=ModifierKeys.None)return;
            e.Handled=true;
            var selected=bookPackages?bookKey:bookId;
            var button=bookRows.FirstOrDefault(b=>b.Id==selected).Button??bookRows[0].Button;
            if(e.Key==Key.Down){button.Focus();return;}
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        panel.Put(bookTotal.Pad(5,13,0,6),0,2);
        bookIndex.PreviewKeyDown+=BookIndexKeys;
        bookScroll=panel.Put(Scroll(bookIndex,true),0,3);
        bookRight=bookLayout.Put(Rows(0,-1),1);
        bookBack=bookRight.Put(Btn("К списку",BookBackToList,"back","SecondaryButton").Pad(0,0,0,9));
        bookBack.HorizontalAlignment=HorizontalAlignment.Left;
        bookCards=bookRight.Put(Scroll(bookCanvas,true),0,1);
        bookCanvas.Margin=new Thickness(1,0,3,11);
        bookLayout.SizeChanged+=(_,_)=>BookLayout();
        return bookLayout;
    }
    void BookLayout()
    {
        bool thin=BookTight;
        double w=bookLayout.ActualWidth;
        FitArchiveButton(w);
        bookLayout.ColumnDefinitions[0].Width=Size(thin?0:w<900?247:w>1350?300:275);
        bookLayout.ColumnDefinitions[1].Width=Size(-1);
        Grid.SetColumn(bookNav,thin?1:0);
        bookRight.Margin=new Thickness(thin?0:15,0,0,0);
        bookNav.Show(!thin||!bookHasDetails);
        bookRight.Show(!thin||bookHasDetails);
        bookBack.Show(thin);
    }
    void BookFocus()
    {
        BookShowList();
        bookQuery.Focus();bookQuery.SelectAll();
    }
    void BookIndexKeys(object sender,KeyEventArgs e)
    {
        if(e.Handled||sheet.Active||e.KeyboardDevice.Modifiers!=ModifierKeys.None||
            e.Key is not (Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown))return;
        int from=bookRows.FindIndex(x=>x.Button.IsKeyboardFocused);
        if(from<0||!OwnsBookItem(bookRows[from].Button))return;
        int page=Math.Max(1,(int)(bookScroll.ViewportHeight/Math.Max(1,bookRows[from].Button.ActualHeight)));
        int next=e.Key switch {
            Key.Up=>from-1,Key.Down=>from+1,Key.Home=>0,Key.End=>bookRows.Count-1,
            Key.PageDown=>Math.Min(bookRows.Count-1,from+page),_=>Math.Max(0,from-page)};
        if(next<0){e.Handled=bookQuery.Focus();return;}
        if(next>=bookRows.Count)return; // Let WPF reach "Show more" at a page boundary.
        var button=bookRows[next].Button;
        if(!OwnsBookItem(button))return;
        SmoothScroll.Cancel(bookScroll);
        e.Handled=button.Focus();
    }
    void BookBackToList()
    {
        BookShowList();
        var current=bookRows.FirstOrDefault(b=>b.Id==(bookPackages?bookKey:bookId)).Button;
        if(current?.Focus()!=true)bookQuery.Focus();
    }
    void BookShowList()
    {
        bookHasDetails=false;BookLayout();
        if(BookTight)Motion.Fade(bookNav,false,true,135);
    }
    void BookSources(CatalogPane? prefer=null,BookSource? retained=null)
    {
        var all=Handbook.Examples.Snapshots.Select(s=>new BookSource(s,null,"Пример · "+s.Title)).ToList();
        foreach(var pane in new[]{profiles,downloads})
        {
            if(pane.Model.Target is not {} t||pane.Model.Rows.Count==0)continue;
            // Event handlers on the current card hold its exact snapshot. A
            // passive change on another target should update only its own entry.
            if(retained?.Pane==pane&&retained.Set.Target.Same(t))
            {
                all.Add(retained);
                continue;
            }
            var label=TargetName(t,models);
            var saved=new GuideSet(t,label,pane.Model.Rows.Select(GuideFile.From).ToArray());
            all.Add(new(saved,pane,(pane==profiles?"Профили SIM · ":"Загрузки · ")+label));
        }
        var previous=bookActive;
        // A catalog can go away while a card is being read. Keep at most
        // one read-only view, separate from a reference for the same target.
        BookSource? snapshot=null;
        if(prefer==null&&previous!=null)
        {
            if(previous.Snapshot)snapshot=previous;
            else if(previous.Pane is {} prior&&(!previous.Set.Target.Same(prior.Model.Target)||prior.Model.Rows.Count==0))
                snapshot=new(previous.Set,null,"Снимок · "+previous.Set.Title,true);
            if(snapshot!=null)all.Add(snapshot);
        }
        // Every same-board catalog with verified package equality is useful
        // offline, even if this session has never opened Downloads.
        foreach(var same in Handbook.Matches)
            all.Add(new(same,null,"Сверено · "+same.Title));
        if(archiveSelection!=null)all.Add(archiveSelection);
        var exact=Handbook.Reference(profiles.Model.Target??downloads.Model.Target??SelectedTarget);
        var chosen=snapshot??all.FirstOrDefault(x=>prefer!=null&&x.Pane==prefer)??
            all.FirstOrDefault(x=>previous!=null&&x.Pane==previous.Pane&&x.Set.Target.Same(previous.Set.Target))??
            all.FirstOrDefault(x=>x.Pane!=null&&x.Set.Target.Tablet&&x.Set.Target.Same(profiles.Model.Target??downloads.Model.Target))??
            all.FirstOrDefault(x=>x.Set==exact)??all.FirstOrDefault(x=>x.Pane!=null)??all.FirstOrDefault(x=>x.Set.Target.Build=="24C69")??all[0];
        if(previous!=null)
        {
            if(!previous.Set.Target.Same(chosen.Set.Target))
            {
                bookChoices.Clear();
                if(bookPackages||bookKits)ResetBookOrigin(keepCriteria:!bookKits);
            }
            AdaptCriteria(previous.Set.Target,chosen.Set.Target);
        }
        if(!ReferenceEquals(previous?.Set,chosen.Set))bookDescriptions.Clear();
        bookSuppress=true;
        bookSource.ItemsSource=all;
        bookSource.SelectedItem=bookActive=chosen;
        bookSuppress=false;
    }
    Action? syncBookButton;
    void BookRefresh(Firmware target)
    {
        if(current!=Section.Library||bookActive==null)return;
        // Never navigate away from an example or silently change the target on a passive update.
        var pane=bookActive.Pane;
        bool removed=pane!=null&&(!BookSet.Target.Same(pane.Model.Target)||pane.Model.Rows.Count==0);
        bool repaint=removed||pane!=null&&BookSet.Target.Same(target);
        double listOffset=bookScroll.VerticalOffset,detailOffset=bookCards.VerticalOffset;
        int limit=bookLimit;
        string? focused=bookRows.FirstOrDefault(x=>x.Button.IsKeyboardFocused).Id;
        BookSources(removed?null:pane,repaint?null:bookActive);
        if(!repaint)return;
        BookList(false,limit);
        BookDraw(false);
        RestoreBookPosition(focused,listOffset,detailOffset);
    }
    void RestoreBookPosition(string? focused,double listOffset,double detailOffset)
    {
        // Restore only the focused item from the old visual tree. Never use
        // its former ordinal or change selection to a neighbouring package.
        if(focused!=null&&!sheet.Active&&bookIndex.IsVisible)
        {
            var next=bookRows.FirstOrDefault(x=>x.Id==focused).Button;
            if(next==null||!next.Focus())bookQuery.Focus();
        }
        // Keep the user's place. A later selection/gesture always wins.
        var captured=bookActive;
        var view=BookView;
        string key=bookKey,id=bookId,query=bookQuery.Text;
        long listGesture=SmoothScroll.Epoch(bookScroll),detailGesture=SmoothScroll.Epoch(bookCards);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            if(closing||current!=Section.Library||!ReferenceEquals(bookActive,captured)||!ReferenceEquals(view,BookView)||bookKey!=key||bookId!=id||bookQuery.Text!=query)return;
            if(focused!=null&&bookRows.Any(x=>x.Button.IsKeyboardFocused&&x.Id!=focused))return;
            if(listGesture==SmoothScroll.Epoch(bookScroll))bookScroll.ScrollToVerticalOffset(listOffset);
            if(detailGesture==SmoothScroll.Epoch(bookCards))bookCards.ScrollToVerticalOffset(detailOffset);
        });
    }
    void BookOpened(bool refresh=false)
    {
        var before=bookActive;
        string? focused=refresh?bookRows.FirstOrDefault(x=>x.Button.IsKeyboardFocused).Id:null;
        double listOffset=bookScroll.VerticalOffset,detailOffset=bookCards.VerticalOffset;
        int keep=bookLimit;
        BookSources();
        string currentLine=MyOperatorId();
        if(bookFirst||(!refresh&&!bookPackages&&currentLine!=""&&currentLine!=bookAutoLine&&bookQuery.Text.Length==0))
        {
            bookId=Handbook.Manual.ById(currentLine)?.Id??(currentLine==""?"mts":"other");
            bookFirst=false;
        }
        bookAutoLine=currentLine;
        bool same=refresh&&before!=null&&before.Set.Target.Same(BookSet.Target)&&before.Pane==bookActive.Pane;
        BookList(false,same?keep:0);
        BookDraw(false);
        if(same)RestoreBookPosition(focused,listOffset,detailOffset);
        else if(refresh||bookId!="")BookReveal();
    }
    void BookTab(bool packages)
    {
        if(packages==bookPackages)
        {
            if(packages&&bookKits)BookSelectOrigin(false);
            else BookFocus();
            return;
        }
        if(bookKits)ResetBookOrigin();
        bookPackages=packages;bookUnavailable="";
        if(packages&&Handbook.Manual.ById(bookId) is {} network)
        {
            var chosen=BookChoice(network);
            var key=ReferenceEquals(chosen,noBookChoice)?bookChoices.GetValueOrDefault(network.Id)??"":chosen.Key;
            string requested=BookSet.Target.Tablet||key==""?network.Native:key;
            var file=BookView.Find(requested);
            bookKey=file!=null&&BookMatches(file)?file.Id:"";
            if(bookKey=="")bookUnavailable=file?.Id??requested;
        }
        bookReturn="";
        BookResetQuery();
        // Do not display the first hit in place of a specific missing or
        // filtered choice. The user can still pick another row explicitly.
        BookList(bookUnavailable=="");
        if(bookUnavailable!="")BookMissing(bookUnavailable);
        BookFocus();
    }
    void BookResetQuery(string q="")
    {
        bookSuppress=true;bookQuery.Text=q;bookSuppress=false;
    }
    // APN instructions refer to a particular device. An operator can have
    // different recommendations for an iPad and an iPhone on the same release.
    void BookFromAccess(string id,Firmware? target)
    {
        if(target!=null&&!new[]{profiles,downloads}.Any(p=>target.Same(p.Model.Target)&&p.Model.Rows.Count>0)
            &&Handbook.Reference(target)==null)
        {
            sheet.Explain("Нужен каталог для этой сборки",TargetName(target,models)+
                ". Откройте «Загрузки» и получите каталог для этого устройства или обновите сведения по USB. Параметры другой сборки могут отличаться.");
            return;
        }
        Navigate(Section.Library);
        bool Fits(BookSource s)=>!s.Snapshot&&(target?.Same(s.Set.Target)??!s.Set.Target.Tablet);
        if(!Fits(bookActive))
        {
            var available=bookSource.Items.OfType<BookSource>().Where(Fits);
            var selected=available.FirstOrDefault(x=>x.Pane==profiles)??available.FirstOrDefault(x=>x.Pane==downloads)??
                available.FirstOrDefault();
            if(selected==null)return;
            bookSource.SelectedItem=selected;
        }
        BookForOperator(id);
    }

    void BookForOperator(string id,string? choice=null)
    {
        if(closing||Handbook.Manual.ById(id)==null)return;
        if(sheet.Active)sheet.Hide();
        if(current!=Section.Library)Navigate(Section.Library);
        if(closing||current!=Section.Library)return;
        if(bookKits)ResetBookOrigin();
        bookPackages=false;
        bookReturn="";
        if(choice!=null)bookChoices[id]=choice;
        bookId=id;
        BookResetQuery();
        BookList(false);BookDraw();BookReveal();
    }
    void BookForFile(CatalogPane pane,ProfileRow row)
    {
        if(closing||pane.Model.Row(row.Key)!=row||pane.Model.Target is not {} target)return;
        var key=GuideFile.Selection(row);
        if(sheet.Active)sheet.Hide();
        if(current!=Section.Library)Navigate(Section.Library);
        if(closing||current!=Section.Library)return;
        BookSources(pane);
        if(closing||current!=Section.Library||bookActive.Pane!=pane||pane.Model.Row(row.Key)!=row||
           !target.Same(pane.Model.Target)||!target.Same(BookSet.Target)||GuideFile.Selection(row)!=key)return;
        bookPackages=true;
        ResetBookOrigin(row.Data.Source=="app");
        if(BookView.Selected(key)==null)
        {
            bookKey="";bookUnavailable=key;
            BookResetQuery(row.Name);BookList(false);BookMissing(key);return;
        }
        BookFile(key,false);
    }
    void BookFile(string key,bool fromOperator=true)
    {
        if(closing||string.IsNullOrEmpty(key))return;
        bool bundled=key.EndsWith(GuideFile.KitSuffix,StringComparison.OrdinalIgnoreCase);
        var origin=BookOrigin(bundled);
        // Only a fully qualified @kit ID may enter the included list directly.
        if((bundled?origin.Selected(key):origin.Find(key)) is not {} entry)return;
        if(bookKits!=bundled)ResetBookOrigin(bundled);
        bookCompareOrigin=null;
        if(fromOperator&&!bundled)
        {
            bookReturn=bookId;bookSavedQuery=bookQuery.Text;
            if(!BookSet.Target.Tablet&&Handbook.Manual.ById(bookId) is {} owner)
            {
                var native=BookView.Find(owner.Native);
                var choice=BookChoice(owner);
                var suggested=BookView.Find(choice.Key);
                if(native!=null&&suggested!=null&&native.Id!=suggested.Id)
                {
                    if(entry.Id==native.Id)bookCompareOrigin=(entry.Id,suggested.Id);
                    else if(entry.Id==suggested.Id)bookCompareOrigin=(entry.Id,native.Id);
                }
                else if(entry.Id==native?.Id&&ReferenceEquals(choice,noBookChoice)&&
                    bookChoices.TryGetValue(owner.Id,out var requested)&&requested.Length>0)
                {
                    // Do not silently substitute the active SIM when an explicit
                    // recommendation has no matching file in this catalog.
                    bookCompareOrigin=(entry.Id,"");
                }
            }
        }
        bookPackages=true;bookKey=entry.Id;bookUnavailable="";
        bookSelected.Clear();
        BookResetQuery(entry.Name);
        BookList(false);BookDraw();BookReveal();
    }
    void BookReveal()
    {
        var id=bookPackages?bookKey:bookId;
        var button=bookRows.FirstOrDefault(x=>x.Id==id).Button;
        if(button!=null)Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            if(!closing&&current==Section.Library&&button.IsVisible&&OwnsBookItem(button)&&
               (bookPackages?bookKey:bookId)==id)button.BringIntoView();
        });
    }
    void BookPick(string id)
    {
        if(bookPackages){bookKey=id;bookUnavailable="";}else bookId=id;
        BookSelection();BookDraw();
        if(BookTight)bookBack.Focus();
    }
    void BookSelection()
    {
        foreach(var (button,id) in bookRows)
        {
            bool yes=id==(bookPackages?bookKey:bookId);
            // The whole card has an outline, unlike the filter tabs above it.
            button.Paint(Control.BackgroundProperty,yes?"Tint":"Clear");
            button.Paint(Control.BorderBrushProperty,yes?"Accent":"Clear");
            button.Paint(ActionButton.HotBrushProperty,yes?"Tint":"Hover");
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,yes?"Выбрано":"");
        }
    }
    static void BookTop(ScrollViewer view){SmoothScroll.Cancel(view);view.ScrollToTop();}
    // A queued click must belong to this particular rendered card, even when
    // a refresh has selected the very same operator and package again.
    object bookPage=new();
    Action OnBookPage(Action go)
    {
        var captured=bookPage;
        return ()=>{
            if(current!=Section.Library||closing||sheet.Active||!bookCanvas.IsVisible||
                !ReferenceEquals(captured,bookPage))return;
            go();
        };
    }
    void ClearBookPage()
    {
        bookPage=new();
        syncBookButton=null;
        operatorHeading=null;
        bookCanvas.Children.Clear();
    }
    ActionButton BookCommand(Panel parent,string label,Action go,string icon="",bool primary=false)=>
        BookAction(parent,label,OnBookPage(go),icon,primary);
    ActionButton BookSwitch(Panel parent,string label,Action go,bool active)=>
        BookOption(parent,label,OnBookPage(go),active);

    void BookDraw(bool reveal=true)
    {
        if(reveal)bookHasDetails=true;
        BookLayout();
        BookTop(bookCards);
        ClearBookPage();
        if(bookActive.Snapshot)BookSnapshotNotice();
        else if(!bookKits&&bookActive.Evidence is {Length:>0} evidence)
            bookCanvas.Put(Body(evidence,13.2,"Secondary").Pad(3,0,3,10));
        if(bookPackages)
        {
            if(BookView.Selected(bookKey) is {} file)BookPackage(file);else {BookMissing(bookKey==""?bookUnavailable:bookKey);return;}
        }
        else if(Handbook.Manual.ById(bookId) is {} op)BookOperator(op);
        else BookEmpty("Выберите оператора в списке.");
        if(reveal)Motion.Fade(bookCanvas,false,true,145);
    }
    void BookSnapshotNotice()
    {
        var grid=Cols(-1,0);
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var text=grid.Put(Stack());
        BookInfo(text,"info","Снимок каталога · только для чтения",bookActive.Evidence);
        var pick=BookCommand(grid,"Выбрать источник",()=>{
            if(!bookSource.IsEnabled||!bookSource.IsVisible)return;
            bookSource.Focus();
            bookSource.IsDropDownOpen=true;
        },"book");
        pick.VerticalAlignment=VerticalAlignment.Center;
        void Arrange()
        {
            bool wide=grid.ActualWidth>=580;
            Grid.SetColumnSpan(text,wide?1:2);
            Grid.SetColumn(pick,wide?1:0);
            Grid.SetColumnSpan(pick,wide?1:2);
            Grid.SetRow(pick,wide?0:1);
            pick.Margin=wide?new Thickness(14,0,0,0):new Thickness(29,9,0,0);
        }
        Arrange();
        grid.SizeChanged+=(_,_)=>Arrange();
        bookCanvas.Put(Card(grid,15,"Tint",13,null).Pad(0,0,0,11));
    }

    void BookMissing(string key)
    {
        ClearBookPage();
        var catalog=BookView;
        var found=catalog.Selected(key);
        bool hidden=found!=null&&!BookMatches(found);
        string hint=key==""?"Выберите профиль из списка.":GuideFile.DescribeId(key)+
            (hidden?" скрыт фильтрами.":" недоступен в этом источнике. Выберите другую версию в списке.");
        if(bookActive.Snapshot)BookSnapshotNotice();
        BookEmpty(hint);
        if(!bookKits&&found==null&&key.Contains('@')&&
           BookOrigin(true).Selected(key+GuideFile.KitSuffix) is {} included)
        {
            var show=BookCommand(bookCanvas,"Открыть в комплекте",()=>{
                if(bookPackages&&ReferenceEquals(catalog,BookView)&&bookUnavailable==key&&
                   ReferenceEquals(BookOrigin(true).Selected(included.Id),included))BookFile(included.Id,false);
            },"package").Hint(included.LongTitle);
            show.HorizontalAlignment=HorizontalAlignment.Left;
        }
        if(key!=""&&(found??(bookKits?null:catalog.Find(key)??catalog.Find(key.Split('@')[0]))) is {} alt)
        {
            var next=bookCanvas.Put(Btn(hidden?"Показать без фильтров":"Открыть "+alt.LongTitle,OnBookPage(()=>{
                if(current==Section.Library&&bookPackages&&ReferenceEquals(catalog,BookView)&&!sheet.Active&&
                   (bookKey==""?bookUnavailable:bookKey)==key)BookFile(alt.Id,false);
            }),"package","SecondaryButton").Pad(0,12));
            next.HorizontalAlignment=HorizontalAlignment.Center;
        }
        BookLayout();
    }
    void BookEmpty(string text)
    {
        operatorHeading=null;
        bookCanvas.Put(Card(Stack(Box("book").Center().Pad(0,6),Text(text,15,"Secondary",true,true).Center().Pad(4,13,4,8)),22));
    }
}
