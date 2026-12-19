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
