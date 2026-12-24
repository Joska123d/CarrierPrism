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
    sealed record BookSource(GuideSet Set,CatalogPane? Pane,string Label):IPickerLines
    {
        int Split=>Math.Max(Label.LastIndexOf(" · iOS ",StringComparison.Ordinal),
                            Label.LastIndexOf(" · iPadOS ",StringComparison.Ordinal));
        public string Device=>Split>=0?Label[..Split]:Label;
        public string Release=>Split>=0?Label[(Split+3)..]:"";
        public string Caption=>Release==""?Label:Device+"\n"+Release;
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
    GuideChoice BookChoice(GuideOperator op)=>bookPreviews.GetValueOrDefault(op.Id)??
        op.Choices.FirstOrDefault(x=>x.Key==bookChoices.GetValueOrDefault(op.Id))??op.Choices[0];
    ActionButton bookNetworks=null!,bookFiles=null!,bookBack=null!;
    TextBox bookQuery=null!;
    Border bookNav=null!;
    Grid bookRight=null!;
    ScrollViewer bookScroll=null!,bookCards=null!;
    bool bookSuppress,bookHasDetails,bookPackages,bookFirst=true;
    string bookId="",bookKey="",bookReturn="",bookSavedQuery="",bookAutoLine="",bookUnavailable="";
    BookSource bookActive=null!;
    GuideSet BookSet=>bookActive.Set;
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
            if(bookSuppress||bookSource.SelectedItem is not BookSource selected)return;
            AdaptCriteria(bookActive.Set.Target,selected.Set.Target);
            if(!ReferenceEquals(bookActive.Set,selected.Set))bookDescriptions.Clear();
            bookActive=selected;
            string requested=bookKey==""?bookUnavailable:bookKey;
            if(bookPackages&&requested!="")
            {
                if(BookSet.Find(requested)==null)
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
        var searchRow=searchAndFilter.Put(Cols(-1,0));
        searchRow.Put(Search("Поиск по списку",out bookQuery,_=>{if(!bookSuppress)BookList(true);}));
        bookFilter=searchRow.Put(Icon("sliders","Подбор по параметрам",BookFilterDialog,17).Pad(6),1);
        bookClear=searchAndFilter.Put(Btn("Сбросить фильтры",BookClearFilter,"close","QuietButton").Pad(0,6));
        bookClear.Ink("AccentInk");
        bookQuery.PreviewKeyDown+=(_,e)=>{
            if(e.Key is not (Key.Enter or Key.Down)||bookRows.Count==0)return;
            e.Handled=true;
            var button=bookRows[0].Button;
            if(e.Key==Key.Down){button.Focus();return;}
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        panel.Put(bookTotal.Pad(5,13,0,6),0,2);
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
        bookSource.Width=Math.Clamp(w-(ActualWidth<610?139:309),173,348);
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
    void BookSources(CatalogPane? prefer=null)
    {
        var all=Handbook.Examples.Snapshots.Select(s=>new BookSource(s,null,"Пример · "+s.Title)).ToList();
        foreach(var pane in new[]{profiles,downloads})
        {
            if(pane.Model.Target is not {} t||pane.Model.Rows.Count==0)continue;
            var label=TargetName(t,models);
            var saved=new GuideSet(t,label,pane.Model.Rows.Select(GuideFile.From).ToArray());
            all.Add(new(saved,pane,(pane==profiles?"Профили SIM · ":"Загрузки · ")+label));
        }
        var previous=bookActive;
        var exact=Handbook.Exact(profiles.Model.Target??downloads.Model.Target);
        var chosen=all.FirstOrDefault(x=>prefer!=null&&x.Pane==prefer)??
            all.FirstOrDefault(x=>previous!=null&&x.Pane==previous.Pane&&x.Set.Target.Same(previous.Set.Target))??
            all.FirstOrDefault(x=>x.Pane!=null&&x.Set.Target.Tablet&&x.Set.Target.Same(profiles.Model.Target??downloads.Model.Target))??
            all.FirstOrDefault(x=>x.Set==exact)??all.FirstOrDefault(x=>x.Pane!=null)??all.FirstOrDefault(x=>x.Set.Target.Build=="24C69")??all[0];
        bookSuppress=true;
        bookSource.ItemsSource=all;
        if(previous!=null)AdaptCriteria(previous.Set.Target,chosen.Set.Target);
        if(!ReferenceEquals(previous?.Set,chosen.Set))bookDescriptions.Clear();
        bookSource.SelectedItem=bookActive=chosen;
        bookSuppress=false;
    }
    Action? syncBookButton;
    void BookRefresh(Firmware target)
    {
        if(current!=Section.Library||bookActive==null)return;
        // Never navigate away from an example or silently change the target on a passive update.
        bool repaint=bookActive.Pane!=null&&BookSet.Target.Same(target);
        var pane=bookActive.Pane;
        if(pane!=null&&!BookSet.Target.Same(pane.Model.Target))return;
        double listOffset=bookScroll.VerticalOffset,detailOffset=bookCards.VerticalOffset;
        int limit=bookLimit;
        BookSources(pane);
        if(!repaint)return;
        BookList(false,limit);
        BookDraw(false);
        // Keep the user's place. A later selection/gesture always wins.
        var captured=bookActive;
        string key=bookKey,id=bookId,query=bookQuery.Text;
        long listGesture=SmoothScroll.Epoch(bookScroll),detailGesture=SmoothScroll.Epoch(bookCards);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            if(current!=Section.Library||bookActive!=captured||bookKey!=key||bookId!=id||bookQuery.Text!=query)return;
            if(listGesture==SmoothScroll.Epoch(bookScroll))bookScroll.ScrollToVerticalOffset(listOffset);
            if(detailGesture==SmoothScroll.Epoch(bookCards))bookCards.ScrollToVerticalOffset(detailOffset);
        });
    }
    void BookOpened(bool refresh=false)
    {
        BookSources();
        string currentLine=MyOperatorId();
        if(bookFirst||(!refresh&&!bookPackages&&currentLine!=""&&currentLine!=bookAutoLine&&bookQuery.Text.Length==0))
        {
            bookId=Handbook.Manual.ById(currentLine)?.Id??(currentLine==""?"mts":"other");
            bookFirst=false;
        }
        bookAutoLine=currentLine;
        BookList(false);
        BookDraw(false);
        if(refresh||bookId!="")BookReveal();
    }
    void BookTab(bool packages)
    {
        if(packages==bookPackages){BookFocus();return;}
        bookPackages=packages;bookUnavailable="";
        if(packages&&Handbook.Manual.ById(bookId) is {} network)
        {
            var key=BookChoice(network).Key;
            bookKey=BookSet.Find(BookSet.Target.Tablet||key==""?network.Native:key)?.Id??"";
        }
        bookReturn="";
        BookResetQuery();
        BookList(true);
        BookFocus();
    }
    void BookResetQuery(string q="")
    {
        bookSuppress=true;bookQuery.Text=q;bookSuppress=false;
    }
    void BookForOperator(string id,string? choice=null)
    {
        if(Handbook.Manual.ById(id)==null)return;
        if(sheet.Active)sheet.Hide();
        if(current!=Section.Library)Navigate(Section.Library);
        bookPackages=false;
        bookReturn="";
        if(choice!=null)bookChoices[id]=choice;
        bookId=id;
        BookResetQuery();
        BookList(false);BookDraw();BookReveal();
    }
    void BookForFile(CatalogPane pane,ProfileRow row)
    {
        if(pane.Model.Row(row.Key)!=row||pane.Model.Target==null)return;
        if(sheet.Active)sheet.Hide();
        if(current!=Section.Library)Navigate(Section.Library);
        BookSources(pane);
        bookReturn="";
        BookFile(row.Name+"@"+row.Version,false);
    }
    void BookFile(string key,bool fromOperator=true)
    {
        if(BookSet.Find(key) is not {} entry)return;
        if(fromOperator){bookReturn=bookId;bookSavedQuery=bookQuery.Text;}
        bookPackages=true;bookKey=entry.Id;bookUnavailable="";
        bookSelected.Clear();
        BookResetQuery(entry.Name);
        BookList(false);BookDraw();BookReveal();
    }
    void BookReveal()
    {
        var id=bookPackages?bookKey:bookId;
        var button=bookRows.FirstOrDefault(x=>x.Id==id).Button;
        if(button!=null)Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{if(button.IsVisible)button.BringIntoView();});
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
            // The whole card has an outline, unlike the two tabs above it.
            button.Paint(Control.BackgroundProperty,yes?"Tint":"Clear");
            button.Paint(Control.BorderBrushProperty,yes?"Accent":"Clear");
            button.Paint(ActionButton.HotBrushProperty,yes?"Tint":"Hover");
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,yes?"Выбрано":"");
        }
    }
    static void BookTop(ScrollViewer view){SmoothScroll.Cancel(view);view.ScrollToTop();}
    void BookDraw(bool reveal=true)
    {
        syncBookButton=null;
        if(reveal)bookHasDetails=true;
        BookLayout();
        BookTop(bookCards);
        bookCanvas.Children.Clear();
        if(bookPackages)
        {
            if(BookSet.Find(bookKey) is {} file)BookPackage(file);else {BookMissing(bookKey==""?bookUnavailable:bookKey);return;}
        }
        else if(Handbook.Manual.ById(bookId) is {} op)BookOperator(op);
        else BookEmpty("Выберите оператора в списке.");
        if(reveal)Motion.Fade(bookCanvas,false,true,145);
    }
    void BookMissing(string key)
    {
        bookCanvas.Children.Clear();
        string hint=key==""?"Выберите профиль из списка.":key.Replace('@',' ')+" отсутствует в этой сборке. Выберите другую версию в списке.";
        BookEmpty(hint);
        if(key!=""&&BookSet.Find(key.Split('@')[0]) is {} alt)
        {
            var next=bookCanvas.Put(Btn("Открыть "+alt.Caption,()=>BookFile(alt.Id,false),"package","SecondaryButton").Pad(0,12));
            next.HorizontalAlignment=HorizontalAlignment.Center;
        }
        BookLayout();
    }
    void BookEmpty(string text)
    {
        bookCanvas.Put(Card(Stack(Box("book").Center().Pad(0,6),Text(text,15,"Secondary",true,true).Center().Pad(4,13,4,8)),22));
    }
}
