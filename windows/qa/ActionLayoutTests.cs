#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Releasing a drag over a caption is not a request to change a selection.
    static bool IsRowToggle(TextBlock text,CheckBox c)
    {
        var old=c.IsChecked;
        text.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
            Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=System.Windows.Input.Mouse.MouseUpEvent});
        bool safe=old==c.IsChecked;
        c.IsChecked=old;
        bool one=Ui.Parent<CheckBox>(text)==c;
        var peer=new System.Windows.Automation.Peers.CheckBoxAutomationPeer(c);
        var toggle=(System.Windows.Automation.Provider.IToggleProvider)peer;
        toggle.Toggle();
        bool changed=old!=c.IsChecked;
        toggle.Toggle();
        Lab.Log($"Toggle {AutomationProperties.GetName(c)} releaseOnlySafe {safe} ownsCaption {one} changed {changed} size {c.ActualWidth:F0}x{c.ActualHeight:F0}");
        return safe&&one&&changed&&old==c.IsChecked&&c.ActualWidth>=200&&c.ActualHeight>=32;
    }

    async Task ReleasePreferences(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        int failures=0;
        ActionButton? Back()=>RenderedItems<ActionButton>(commands).SingleOrDefault(
            b=>AutomationProperties.GetName(b)=="Вернуться к выпускам ОС");
        foreach(var w in new[]{430,480,951,1330})
        {
            resize(w,w<500?425:756);theme(w==951?"dark":"light",false,false);
            Navigate(Section.Settings);await wait(105);
            var scroll=(ScrollViewer)pages[Section.Settings];
            if(w==951)scroll.ScrollToEnd();else scroll.ScrollToTop();
            await wait(100);
            Navigate(Section.Releases);await wait(150);
            var model=WatchModel;var target=SelectedTarget;
            click(channelButton);await wait(230);
            var bounds=AtStage(autoRelease);var back=Back();
            Lab.Log($"Release prefs {w} {current}, focused {autoRelease.IsKeyboardFocused}, visible {bounds.Height:F1} of {autoRelease.ActualHeight:F1}, back {back!=null}");
            await shot("prefs-"+w,1);
            if(current!=Section.Settings||bounds.Height<autoRelease.ActualHeight-1||
                !autoRelease.IsKeyboardFocused||back==null)failures++;
            if(back==null)continue;
            if(w==951)Press(autoRelease,System.Windows.Input.Key.Escape);
            else click(back);
            await wait(260);
            Lab.Require(current==Section.Releases&&channelButton.IsKeyboardFocused&&model==WatchModel&&target==SelectedTarget,
                "release and download selection retained "+w);
            click(channelButton);Navigate(Section.Journal);Navigate(Section.Settings);await wait(140);
            Lab.Require(Back()==null&&!autoRelease.IsKeyboardFocused,"rapid navigation retires the jump");
            Press(this,System.Windows.Input.Key.Escape);await wait(80);
            Lab.Require(current==Section.Settings,"plain settings ignore stale escape");
        }
        Lab.Require(failures==0,"parameters link lands on release settings");
    }

    async Task DeviceTarget(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        var oldReads=fake.readAttempts;
        readService=()=>Task.FromResult(AppleService.State.Running);
        FrameworkElement card=deviceBox;
        int failures=0;
        foreach(var w in new[]{1250,874,480})
        {
            resize(w,w==480?528:782);theme(w==874?"dark":"light",false,false);await wait(150);
            if(pocket)ToggleRail();
            await wait(130);
            card.Focus();await wait(120);
            var peer=System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(card);
            var action=peer?.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)
                as System.Windows.Automation.Provider.IInvokeProvider;
            string help=AutomationProperties.GetHelpText(card);
            Lab.Log($"Device {w} focused {card.IsKeyboardFocused}, invoke {action!=null}, width {card.ActualWidth:F1}, help {help}");
            await shot($"card-{w}",1);
            if(!card.IsKeyboardFocused||action==null||!help.Contains("iPhone 17 Pro")||!help.Contains("27.2.1"))
                failures++;
            if(action==null)continue;
            action.Invoke();await wait(280);
            Lab.Require(sheet.Active&&!drawer&&sheet.Title=="Сведения об устройстве","opens one details panel");
            sheet.Dismiss();await wait(270);
            bool restored=pocket?railToggle.IsKeyboardFocused:card.IsKeyboardFocused;
            Lab.Log($"Restored {w} {restored}");
            if(!restored)failures++;
        }
        resize(1240,733);await wait(150);
        writing=true;UpdateAccess();bool blocked=!card.IsEnabled;
        writing=false;UpdateAccess();
        Lab.Require(blocked&&card.IsEnabled&&failures==0&&oldReads==fake.readAttempts,"device is a usable action outside writes");
    }

    async Task SettingRows(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Settings);resize(430,584);theme("light",false,false);await wait(140);
        var all=BookVisual<SlideSwitch>(stage).Where(c=>c.IsVisible).ToArray();
        Lab.Require(all.Length==10&&all.Contains(forceOffline)&&all.Contains(autoProgramCheck)&&all.Contains(notifyProgramUpdate),
            "ten preferences including separate program and system update switches");
        int failures=0;
        foreach(var c in all)
        {
            string title=AutomationProperties.GetName(c);
            var label=BookVisual<TextBlock>(stage).Single(b=>b.Text==title);
            var rail=(Border)c.Template.FindName("Rail",c);
            var state=c.IsChecked;
            label.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount,System.Windows.Input.MouseButton.Left){RoutedEvent=System.Windows.Input.Mouse.MouseUpEvent});
            bool safe=c.IsChecked==state;
            c.IsChecked=state;
            bool owned=Ui.Parent<CheckBox>(label)==c;
            bool help=!string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(c));
            Lab.Log($"Setting {title}, hit {c.ActualWidth:F1}x{c.ActualHeight:F1}, label {owned}, release safe {safe}, help {help}");
            if(!owned||!safe||!help||c.ActualWidth<300||c.ActualHeight<32||
               Math.Abs(rail.ActualWidth-44)>1||Math.Abs(rail.ActualHeight-24)>1)failures++;
        }
        autoRelease.IsChecked=false;
        packageRelease.BringIntoView();await wait(140);
        bool blocked=!packageRelease.IsEnabled&&AutomationProperties.GetHelpText(packageRelease).Contains("автоматическую проверку");
        await shot("disabled",1);
        resize(1160,810);theme("dark",true,false);autoRelease.IsChecked=true;await wait(320);
        Lab.Require(packageRelease.IsEnabled,"autocheck restores control");
        double Thumb(SlideSwitch sw)=>((FrameworkElement)sw.Template.FindName("Thumb",sw))
            .TranslatePoint(new Point(),sw).X;
        double x=Thumb(previewRelease);previewRelease.IsChecked=!previewRelease.IsChecked;await wait(350);
        double shift=Math.Abs(Thumb(previewRelease)-x);
        previewRelease.IsChecked=!previewRelease.IsChecked;await wait(320);
        Lab.Log($"Switch movement {shift}, back {Math.Abs(Thumb(previewRelease)-x)}, explained {blocked}");
        await shot("enabled",1);
        Lab.Require(failures==0&&blocked&&Math.Abs(shift-20)<1&&Math.Abs(Thumb(previewRelease)-x)<1,
            "setting target, disabled cause and non-drifting thumb");
    }

    async Task RecoveryToggle(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Recovery);resize(430,556);await wait(180);
        int failures=0;
        foreach(var (slot,c) in chosenLines)
        {
            var name=BookVisual<TextBlock>(restoreChoices).Single(t=>t.Text.StartsWith(Slot(slot)+"   ·"));
            if(!IsRowToggle(name,c))failures++;
        }
        chosenLines["kTwo"].BringIntoView();await wait(100);
        await shot("two",1);
        Lab.Require(!repairs["reset"].IsEnabled&&!repairs["restore"].IsEnabled,"empty plan after toggles");
        theme("dark",false,false);resize(768,686);
        var view=connected!;
        foreach(var task in new[]{"updates","rollback"})
        {
            var one=new UpdateCandidate("kOne",view.Lines["kOne"].Now,task=="updates"?"Tele2_ru 74.0":"MobiCom_mn 72.0",false,[]);
            demo.planSample=new(new string('f',36),task,[one],[],[]);
            await Prepare(task);await wait(130);
            var c=RenderedItems<CheckBox>(sheet).Single();
            var name=BookVisual<TextBlock>(sheet).Single(t=>t.Text=="SIM 1 · t2");
            if(!IsRowToggle(name,c))failures++;
            await shot(task,1);sheet.Dismiss();await wait(105);
        }
        Lab.Require(failures==0&&view==connected&&!writing,"native toggles without accidental changes");
    }

    async Task RecoveryShape(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Recovery);await wait(150);
        Lab.Require(chosenLines.Count==2,"two virtual lines");
        int failures=0;
        foreach(var (w,h) in new[]{(430,425),(495,580),(612,550),(784,700),(1060,730),(1360,820),(432,425)})
        {
            resize(w,h);theme(w is 430 or 1360?"light":"dark",false,false);await wait(120);
            var hint=repairHints.Values.Min(t=>t.ActualWidth);
            var snap=AtStage(openSnapshot);
            bool visible=snap.Height>=openSnapshot.ActualHeight-1;
            Lab.Log($"Recovery {w} first snapshot {visible}, hint {hint:F1}, snapshot height {snap.Height:F1}");
            if(!visible||hint<246||!openSnapshot.IsEnabled||chosenLines.Values.Any(c=>c.IsChecked==true))failures++;
            if(w is 430 or 1360 or 495)await shot($"recovery-{w}",1);
        }
        bool explicitLimit=BookVisual<TextBlock>(stage).Any(b=>b.Text.Contains("для сравнения",StringComparison.OrdinalIgnoreCase));
        Lab.Log("Explains comparison purpose "+explicitLimit);
        Lab.Require(failures==0&&explicitLimit,"recovery fits, snapshot clearly for comparison only");
    }

    static IEnumerable<T> RenderedItems<T>(DependencyObject root) where T:FrameworkElement
    {
        if(root is UIElement {IsVisible:false} or UIElement {Opacity:<.01})yield break;
        if(root is T child)yield return child;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var value in RenderedItems<T>(VisualTreeHelper.GetChild(root,i)))yield return value;
    }
    // Clip to each visible viewport before comparing bounds. A recycled row
    // outside a list isn't a control the user can see or click.
    Rect AtStage(FrameworkElement element)
    {
        var rect=element.TransformToAncestor(stage).TransformBounds(new Rect(element.RenderSize));
        for(Visual? v=element;v!=null&&v!=stage;v=VisualTreeHelper.GetParent(v) as Visual)
        {
            if(v is FrameworkElement {ClipToBounds:true} bound)
                rect.Intersect(v.TransformToAncestor(stage).TransformBounds(new Rect(bound.RenderSize)));
            if(VisualTreeHelper.GetClip(v) is {} clip)
                rect.Intersect(v.TransformToAncestor(stage).TransformBounds(clip.Bounds));
        }
        return rect;
    }

    async Task ActionLayoutTests(string folder,Func<int,Task> wait,Func<string,double,Task> shot,
                                 Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int states=0,instances=0,hovered=0;
        double closest=double.PositiveInfinity;
        var problems=new HashSet<string>();
        var names=new HashSet<string>();
        var track=(Border)strip.Children[0];
        var panel=(Panel)strip.Children[1];
        var stop=(ActionButton)panel.Children[3];
        static string Title(ActionButton b)=>AutomationProperties.GetName(b) is string s&&s!=""?s:b.Tag?.ToString()??b.Content?.ToString()??"";
        static bool Overlap(Rect a,Rect b)=>Rect.Intersect(a,b) is {Width:>1.3,Height:>1.3};
        async Task Examine(string where,FrameworkElement? scope=null,bool capture=false,int retry=0)
        {
            var root=scope??stage;
            var buttons=RenderedItems<ActionButton>(root).Select(b=>(b,r:AtStage(b))).Where(x=>x.r.Height>1&&x.r.Width>1).ToArray();
            // Compare placement relative to the parent. A dialog itself can
            // still be easing into view by a fraction of a DIP on slow PCs.
            static (Rect Slot,System.Windows.Vector Offset,Size Size) Placement(ActionButton b)=>
                (LayoutInformation.GetLayoutSlot(b),VisualTreeHelper.GetOffset(b),b.RenderSize);
            var positions=buttons.ToDictionary(x=>x.b,x=>Placement(x.b));
            int before=problems.Count;
            foreach(var (button,_) in buttons)if(button.IsEnabled)button.NonClientHover(true);
            await wait(Palette.Animate?46:10);
            // Navigation and a completed background read may replace the entire
            // list while hovering. Never compare two different visual trees.
            var next=RenderedItems<ActionButton>(root).Where(b=>{
                var rect=AtStage(b);
                return rect.Height>1&&rect.Width>1;
            }).ToHashSet();
            if(!next.SetEquals(positions.Keys))
            {
                foreach(var (button,_) in buttons)button.NonClientHover(false);
                var labels=string.Join(",",positions.Keys.Where(b=>!next.Contains(b)).Select(Title).Take(4));
                Lab.Log($"Rechecking refreshed controls in {where}: {labels}");
                if(retry>=3)throw new InvalidOperationException("Visual tree did not settle in "+where);
                await wait(210);
                await Examine(where,scope,capture,retry+1);
                return;
            }
            foreach(var (button,r) in buttons)
            {
                var name=Title(button);
                names.Add(name);instances++;
                if(button.IsEnabled)hovered++;
                var now=AtStage(button);
                if(positions[button]!=Placement(button))problems.Add(where+" · moved "+name+" "+r+" -> "+now);
                var frame=(FrameworkElement)button.Template.FindName("Frame",button);
                var wash=(FrameworkElement)button.Template.FindName("Wash",button);
                if(!((FrameworkElement)button.Template.FindName("Hit",button)).ClipToBounds)
                    problems.Add(where+" · no bounds "+name);
                var safe=now;safe.Inflate(.6,.6);
                foreach(var part in new[]{frame,wash})
                {
                    var box=AtStage(part);
                    if(!box.IsEmpty&&!safe.Contains(box))problems.Add(where+" · hover overflow "+name+" "+now+" / "+box);
                }
                if(track.IsVisible)
                {
                    var line=AtStage(track);
                    if(Overlap(line,now))problems.Add(where+" · progress overlaps "+name);
                    if(button==stop)closest=Math.Min(closest,now.Top-line.Bottom);
                }
            }
            for(int i=0;i<buttons.Length;i++)
            for(int j=i+1;j<buttons.Length;j++)
            {
                var (a,ra)=buttons[i];var (b,rb)=buttons[j];
                if(!Overlap(ra,rb)||a.IsAncestorOf(b)||b.IsAncestorOf(a))continue;
                problems.Add(where+" · overlap "+Title(a)+" / "+Title(b)+" "+Rect.Intersect(ra,rb));
            }
            if(capture||problems.Count!=before&&problems.Count<9)await shot("hover-"+where,1);
            foreach(var (button,_) in buttons)button.NonClientHover(false);
            states++;
        }
        SetReleaseOptions(false,false);
        foreach(var (w,h) in new[]{(1390,870),(480,550),(720,640),(946,702),(1170,800),(1512,920)})
        {
            resize(w,h);theme(w is 480 or 946 or 1512?"dark":"light",w==1390||w==480,w is 480 or 1170);
            await wait(190);
            foreach(var page in Enum.GetValues<Section>())
            {
                Navigate(page);await wait(Palette.Animate?310:130);
                while(busy)await wait(36);
                await Examine(w+"-"+page);
                if(page==Section.Library)
                {
                    BookForOperator("beeline");await wait(110);await Examine(w+"-beeline");
                    BookForOperator("mega");await wait(83);await Examine(w+"-mega");
                    BookFile("MTN_cy");await wait(97);await Examine(w+"-file");
                    BookFilterDialog();await wait(174);await Examine(w+"-filters",sheet);sheet.Dismiss();await wait(70);
                    BookCompare(BookSet.Find("Tele2_ru")!,BookSet.Find("MTN_cy")!);
                    await wait(180);await Examine(w+"-comparison",sheet);sheet.Dismiss();await wait(78);
                }
                if(page is Section.Settings or Section.About or Section.Recovery or Section.Releases or Section.Storage)
                {
                    var viewer=RenderedItems<ScrollViewer>(pages[page]).FirstOrDefault(s=>s.ScrollableHeight>1);
                    if(viewer!=null)
                    {
                        viewer.ScrollToEnd();await wait(65);
                        await Examine(w+"-"+page+"-end");
                        viewer.ScrollToTop();
                    }
                }
            }
            Navigate(Section.Downloads);await wait(300);
            var target=downloads.Model.Rows.First(x=>x.CanMark);
            target.Marked=true;downloads.Select(target);SelectedCount();await wait(90);
            await Examine(w+"-selection");
            foreach(var op in new[]{"read","catalog","disk","download","retry","verify","inventory","journal","reset","bind","restore","apply","delete"})
            {
                operation=op;busy=true;writing=op is "reset" or "bind" or "restore" or "apply" or "delete";
                bool cancellable=op is "read" or "catalog" or "disk" or "download" or "retry" or "verify";
                strip.Begin(op=="catalog"?"Загружаем каталог профилей":"Проверяем файлы на диске",cancellable);
                if(op is "download" or "retry" or "verify")
                {
                    strip.Waiting(24);
                    strip.Report(new(){Phase=op=="verify"?"disk":op,Label="MobiCom_mn",Done=611,Total=679,Bytes=28100010});
                }
                UpdateAccess();await wait(60);
                await Examine(w+"-"+op);
                if(op is "catalog" or "download"&&w is 480 or 1390)
                {
                    stop.NonClientHover(true);await wait(155);
                    await shot((op=="catalog"?"progress-":"transfer-")+w,1);
                    stop.NonClientHover(false);
                }
                if(cancellable)
                {
                    strip.StopRequested();await wait(40);
                    await Examine(w+"-"+op+"-stop",strip);
                }
                strip.Idle("Готово");operation="";busy=writing=false;UpdateAccess();
            }
            target.Marked=false;SelectedCount();
            if(w is 480 or 1390)
            {
                Navigate(Section.Profiles);await wait(305);
                profiles.Select(profiles.Model.Rows.First(x=>x.Name=="MobiCom_mn"));
                foreach(var action in new[]{"profile","compare","plan","licenses","notice"})
                {
                    if(action=="profile")ViewProfile(profiles,profiles.Selected!);
                    if(action=="compare")Compare(profiles,profiles.Selected!);
                    if(action=="plan"){Place(profiles.Selected!);ReviewPlan();}
                    if(action=="licenses")Licenses();
                    if(action=="notice")sheet.Explain("Проверка","Проверьте выбранную сборку.","info");
                    await wait(310);
                    Lab.Require(sheet.Active,"dialog active "+action);
                    await Examine(w+"-modal-"+action,sheet);
                    sheet.Dismiss();await wait(170);
                    plan.Clear();SetProfileAccess();
                }
            }
            Lab.Log($"Width {w}, states={states} buttons={instances} collisions={problems.Count}");
        }
        foreach(string issue in problems)Lab.Log("PROBLEM "+issue);
        Lab.Require(states>=175&&instances>1000&&hovered>500&&names.Count>45,
                    $"inspected {states} states, {instances} button bounds, {hovered} enabled, {names.Count} distinct labels");
        Lab.Require(closest>=3,"minimum track/cancel gap "+closest.ToString("F2"));
        Lab.Require(problems.Count==0,"no collisions or shifts");
    }
}
#endif
