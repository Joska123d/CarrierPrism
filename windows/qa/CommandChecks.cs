#if QA
using System.Windows;
using System.Windows.Input;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task PageGuide(Func<int,Task> wait,Action<string,bool,bool> theme,Action<double,double> resize,
                          Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        SetReleaseOptions(false,false);theme("light",false,false);Activate();
        resize(482,619);Navigate(Section.Library);await wait(250);
        BookTab(true);BookFocus();await wait(90);
        int pages=0,missed=0;
        while(bookLimit<BookSet.Files.Length&&pages<25)
        {
            var more=bookIndex.Children.OfType<ActionButton>().Last();
            int prior=bookRows.Count;more.Focus();await wait(44);
            click(more);await wait(60);pages++;
            var first=bookRows[prior].Button;
            if(!first.IsKeyboardFocused||AtStage(first).Height<25)missed++;
        }
        var last=bookRows.Last();
        last.Button.Focus();click(last.Button);await wait(94);
        bool into=bookBack.IsKeyboardFocused&&bookHasDetails;
        bookSource.IsDropDownOpen=true;
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,Environment.TickCount,Key.Escape)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent};
        ProcessKey(e,ModifierKeys.None);
        Lab.Require(!e.Handled&&bookHasDetails,"menu owns Escape");
        bookSource.IsDropDownOpen=false;await wait(135);
        Press(bookSource,Key.Escape);await wait(160);
        Lab.Log($"Restored {last.Button.IsKeyboardFocused} · detail {bookHasDetails} · selection {bookKey}, want {last.Id}, source {bookSource.IsKeyboardFocused}");
        bool back=last.Button.IsKeyboardFocused&&!bookHasDetails&&bookKey==last.Id;
        Lab.Log($"Batches {pages}, missed {missed}, into {into}, back {back}");
        Lab.Require(pages==21&&missed==0&&into&&back,"guide focus retained");
        BookFocus();Lab.Require(bookQuery.IsKeyboardFocused&&plan.Count==0,"explicit search focus");
    }
    async Task PinnedGuide(Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);theme("dark",false,false);Activate();
        resize(1240,805);Navigate(Section.Library);await wait(300);
        BookTab(true);
        var target=BookSet.Files.OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).Last().Id;
        BookFile(target,false);bookQuery.Clear();await wait(160);
        var row=bookRows.Single(b=>b.Id==target).Button;
        Lab.Require(ReferenceEquals(bookIndex.Children[0],row),"long-list fallback pinned");
        bookQuery.Focus();Press(bookQuery,Key.Down);await wait(60);
        bool focus=row.IsKeyboardFocused;
        bookQuery.Focus();Press(bookQuery,Key.Enter);await wait(105);
        Lab.Log($"Pinned {target} · entered {bookKey}, focused {focus}");
        await shot("pinned",1);
        Lab.Require(bookKey==target&&focus&&!row.ChoiceIndicator&&bookFiles.ChoiceIndicator,"pinned matches visual order");
        bookQuery.Text="MobiCom_mn";await wait(125);
        Press(bookQuery,Key.Enter);await wait(90);
        Lab.Require(bookKey.StartsWith("MobiCom_mn@"),"enter after filter");
        bookQuery.Text="____none67890";await wait(120);
        Press(bookQuery,Key.Down);
        Lab.Require(!bookRows.Any()&&!busy&&!sheet.Active&&plan.Count==0,"empty guide stays idle");
    }
    async Task RowActionChecks(Func<int,Task> wait,Action<double,double> resize,Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        SetReleaseOptions(false,false);resize(1320,854);Navigate(Section.Downloads);await wait(250);
        downloads.Reset();downloads.QueryBox.Text="MobiCom_mn";await wait(255);
        var row=downloads.Selected!;
        ActionButton Star()=>RenderedItems<ActionButton>(downloads.List).Single(b=>(string?)b.Tag=="star"&&b.DataContext==row);
        string Action()=>System.Windows.Automation.AutomationProperties.GetName(Star());
        string Item()=>System.Windows.Automation.AutomationProperties.GetName(
            downloads.List.ItemContainerGenerator.ContainerFromItem(row));
        bool first=row.Favorite;
        if(first){click(Star());await wait(100);}
        click(Star());await wait(150);
        Lab.Require(Star().ToolTip?.ToString()==Action()&&Action().Contains(row.Caption)&&Action().StartsWith("Убрать")&&
            Item().Contains("в избранном"),"favorite action and row name");
        click(Star());await wait(130);
        Lab.Require(Action().StartsWith("В избранное")&&!Item().Contains("в избранном"),"removed favorite");
        if(first){click(Star());await wait(120);}
        int notices=0;
        row.PropertyChanged+=(_,ev)=>{if(ev.PropertyName==nameof(ProfileRow.Description))notices++;};
        row.ForSlot("kOne",null,row.Key,first);await wait(90);
        Lab.Require(notices==1&&Item().Contains("в плане"),"plan status in automation");
        row.ForSlot("kOne",null,null,first);await wait(90);
        Lab.Require(notices==2&&!Item().Contains("в плане"),"removed plan status");
        row.ForSlot("kOne",null,null,first);
        Lab.Require(notices==2&&row.Favorite==first,"no duplicate notifications");
    }

    async Task SheetPaging(Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Activate();SetReleaseOptions(false,false);resize(510,560);Navigate(Section.Settings);
        theme("dark",true,false);await wait(250);
        Press(this,Key.F1);await wait(270);
        var viewport=Ui.Descendant<System.Windows.Controls.ScrollViewer>(sheet)!;
        var button=(ActionButton)Keyboard.FocusedElement;
        Lab.Require(viewport.VerticalOffset<1&&viewport.ScrollableHeight>100,"long reference at top");
        Press(button,Key.PageDown);await wait(160);
        Lab.Require(viewport.VerticalOffset>50&&button.IsKeyboardFocused&&sheet.Active,"keyboard page from footer");
        Press(button,Key.PageUp);await wait(160);
        Lab.Require(viewport.VerticalOffset<1,"initial page again");
        Press(button,Key.End);await wait(160);
        Lab.Require(Math.Abs(viewport.ScrollableHeight-viewport.VerticalOffset)<1,"end of long help");
        await shot("keys-end",1);
        Press(button,Key.Home);await wait(160);
        Lab.Require(viewport.VerticalOffset<1&&sheet.IsKeyboardFocusWithin,"home in help");
        Press(button,Key.End);await wait(100);
        sheet.Dismiss();KeyReference();await wait(270);
        Lab.Require(viewport.VerticalOffset<1&&sheet.Active,"fresh page after rapid reopen");
        sheet.Dismiss();
    }

    async Task ShortcutReference(Func<int,Task> wait,Func<string,double,Task> shot,
                                 Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Activate();SetReleaseOptions(false,false);
        foreach(var (w,h) in new[]{(485,570),(1210,846)})
        {
            resize(w,h);theme(w<500?"dark":"light",false,false);Navigate(Section.Settings);await wait(190);
            Press(this,Key.F1);await wait(190);
            Lab.Require(sheet.Active&&sheet.Title=="Сочетания клавиш"&&sheet.IsKeyboardFocusWithin,"F1 help");
            await shot("keys-"+w,1);
            Press(sheet,Key.J,true);Press(sheet,Key.F1);
            Lab.Require(sheet.Active&&current==Section.Settings,"no commands behind modal");
            Press(sheet,Key.Escape);await wait(120);
        }
        Lab.Require(Destinations.Select(d=>d.Page).ToHashSet().SetEquals(Sections.Keys)&&
            Destinations.Select(d=>d.Key).Distinct().Count()==Sections.Count,"unique routes");
        foreach(var route in Destinations)
        {
            Press(this,route.Key,true);await wait(110);
            Lab.Require(current==route.Page,"Ctrl + "+route.Caption);
        }
        Press(this,Key.D6,true);await wait(150);
        Lab.Require(current==Section.Journal,"old journal binding");
    }

    async Task ResultFocus(Func<int,Task> wait,Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Activate();SetReleaseOptions(false,false);theme("dark",false,false);
        Navigate(Section.Downloads);resize(911,710);await wait(300);
        var q=downloads.QueryBox;
        void Search(string query,Key key)
        {
            downloads.FocusSearch();q.Text=query;Press(q,key);
        }
        Search("Vodafone_es",Key.Down);await wait(210);
        Lab.Require(downloads.List.IsKeyboardFocusWithin&&downloads.List.Items.Count==1&&
            downloads.Selected?.Caption.StartsWith("Vodafone_es",StringComparison.Ordinal)==true,"exact result focus");
        Search("no-such-key-13",Key.Enter);await wait(220);
        Lab.Require(!sheet.Active&&q.IsKeyboardFocused&&downloads.Model.View.Count==0,"empty results keep search focus");
        Search("MobiCom",Key.Enter);q.Text="MTN_cy";await wait(220);
        Lab.Require(q.IsKeyboardFocused&&!sheet.Active&&downloads.Selected?.Caption.StartsWith("MTN_cy")==true,"new query cancels old focus");
        Search("MTN_cy",Key.Enter);await wait(160);
        Lab.Require(downloads.List.IsKeyboardFocusWithin&&!sheet.Active&&!busy,"enter focuses only");
        Search("Vodafone",Key.Down);Navigate(Section.Journal);await wait(220);
        Lab.Require(!downloads.List.IsKeyboardFocusWithin&&!sheet.Active&&current==Section.Journal,"no focus after navigation");
        Navigate(Section.Profiles);await wait(160);
        profiles.Reset();profiles.FocusSearch();profiles.QueryBox.Text="MobiCom_mn";Press(profiles.QueryBox,Key.Down);
        await wait(180);
        Lab.Require(profiles.List.IsKeyboardFocusWithin&&!sheet.Active&&!busy,"profile results focus");
    }

    async Task ShortcutChecks(Func<int,Task> wait,Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        bool Send(Key key,ModifierKeys mods=ModifierKeys.None)
        {
            var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,Environment.TickCount,key)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent};
            ProcessKey(args,mods);return args.Handled;
        }
        Activate();resize(504,630);Navigate(Section.Downloads);theme("light",true,false);await wait(220);
        downloads.QueryBox.Text="MTN";ToggleRail();await wait(220);
        Lab.Require(drawer&&!main.IsEnabled,"drawer covers search");
        Lab.Require(Send(Key.F,ModifierKeys.Control),"find routed");
        await wait(300);
        Lab.Require(!drawer&&main.IsEnabled&&downloads.QueryBox.IsKeyboardFocused&&
            downloads.QueryBox.SelectedText=="MTN","find returns focus to search");
        Lab.Require(!Send(Key.J,ModifierKeys.Alt|ModifierKeys.Control)&&current==Section.Downloads,"avoid AltGr capture");
        Lab.Require(!Send(Key.G,ModifierKeys.Shift|ModifierKeys.Control)&&current==Section.Downloads,"exact modifiers");
        downloads.QueryBox.IsReadOnly=true;
        Lab.Require(!Send(Key.Escape)&&downloads.QueryBox.Text=="MTN","read-only text retained");
        downloads.QueryBox.IsReadOnly=false;
        Lab.Require(Send(Key.Escape)&&downloads.QueryBox.Text=="","escape clears a query");
        Lab.Require(Send(Key.G,ModifierKeys.Control)&&current==Section.Library,"open handbook");
        await wait(280);ToggleRail();await wait(70);
        Lab.Require(Send(Key.F,ModifierKeys.Control),"find while opening drawer");
        await wait(350);
        Lab.Require(!drawer&&bookQuery.IsVisible&&bookQuery.IsKeyboardFocused,"handbook index focus");
        Lab.Require(Send(Key.J,ModifierKeys.Control)&&current==Section.Journal,"open journal");
        await wait(220);ToggleRail();await wait(85);
        Lab.Require(Send(Key.F,ModifierKeys.Control),"find events");
        await wait(310);
        Lab.Require(!drawer&&findLog.IsKeyboardFocused,"focus on journal");
    }
}
#endif
