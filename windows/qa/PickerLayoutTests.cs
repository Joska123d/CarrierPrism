#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static bool FitsText(TextBlock actual)
    {
        var plain=new TextBlock{Text=actual.Text,FontFamily=actual.FontFamily,FontWeight=actual.FontWeight,
            FontSize=actual.FontSize,TextWrapping=actual.TextWrapping,FontStyle=actual.FontStyle,
            FontStretch=actual.FontStretch,LineHeight=actual.LineHeight,LineStackingStrategy=actual.LineStackingStrategy,
            UseLayoutRounding=actual.UseLayoutRounding,FlowDirection=actual.FlowDirection};
        // A detached block otherwise measures in Ideal mode at 96 dpi. At
        // 125% WPF Display metrics can move a word onto a spurious new row.
        VisualTreeHelper.SetRootDpi(plain,VisualTreeHelper.GetDpi(actual));
        TextOptions.SetTextFormattingMode(plain,TextOptions.GetTextFormattingMode(actual));
        plain.Measure(new Size(actual.TextWrapping==TextWrapping.NoWrap?double.PositiveInfinity:actual.ActualWidth,
                               double.PositiveInfinity));
        if(plain.DesiredSize.Width>actual.ActualWidth+1||plain.DesiredSize.Height>actual.ActualHeight+1)
        {
            Lab.Log($"Fit · {actual.Text} · standalone {plain.DesiredSize} actual {actual.ActualWidth} x {actual.ActualHeight} · last {actual.ContentEnd.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward)} · {TextOptions.GetTextFormattingMode(actual)} · {VisualTreeHelper.GetDpi(actual).PixelsPerDip}");
            return false;
        }
        return true;
    }
    async Task RowAlign(Func<int,Task> wait,Func<string,double,Task> shot,
                         Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);MinWidth=430;MinHeight=425;
        int misplaced=0,labels=0,duplicates=0,omitted=0,clipped=0,paired=0;
        foreach(var pane in new[]{profiles,downloads})
        {
            theme(pane==profiles?"dark":"light",false,false);
            Navigate(pane==profiles?Section.Profiles:Section.Downloads);
            pane.Reset();await wait(190);
            var pair=pane.Model.Rows.First(x=>x.Bundled&&x.OriginNote!="");
            foreach(string stage in new[]{"default","pair","english","kit","kit-english","return"})
            {
                bool en=stage is "english" or "kit-english",focused=stage!="default";
                bool inKit=stage is "kit" or "kit-english";
                if(focused)
                {
                    pane.QueryBox.Text=pair.Name;
                    pane.Filter(inKit?ProfileFilter.Included:ProfileFilter.All);
                    await wait(240);
                }
                Locale.SetLanguage(en?"en":"ru");
                foreach(int width in (stage=="default"?new[]{430,520,760,1060,472}:
                    stage=="return"?new[]{1060,430}:new[]{430,450,470,490,520,559,560,625,675,720,760,805,900,1060}))
                {
                    resize(width,805);await wait(200);
                    if(pane==downloads)
                    {
                        foreach(ActionButton button in bins.Children)
                        {
                            var stat=(TextBlock)((StackPanel)((Grid)button.Content).Children[1]).Children[1];
                            if(!stat.IsVisible||stat.ActualWidth<1||!FitsText(stat))
                            {
                                Lab.Log($"Clipped counter {stage} {width} {pane.ActualWidth} [{stat.Text}]");
                                clipped++;
                            }
                            if(Grid.GetColumn(button)==1)
                                Lab.Require(stat.Text==(en?"Saved":"Скачано"),"saved count label in selected language");
                        }
                        Lab.Require(versionLabel.Text==(en?(versionHeading.ActualWidth<240?"iOS build":"iOS version and build"):
                            (versionHeading.ActualWidth<240?"Сборка iOS":"Версия и сборка iOS"))&&FitsText(versionLabel),
                            $"firmware label {stage} at {width} · {versionLabel.Text}");
                    }
                    bool inline=pane.ActualWidth<560;
                    int seen=0,matches=0;
                    foreach(var item in RenderedItems<ListBoxItem>(pane.List))
                    {
                        if(item.DataContext is not ProfileRow r||AtStage(item).Height<38)continue;
                        var texts=RenderedItems<TextBlock>(item).Where(t=>t.ActualWidth>3).ToArray();
                        var source=r.OriginNote==""?"":r.Bundled?(en?"Included":"Комплект"):"Apple";
                        var expected=r.Version+(inline&&source!=""?" · "+source:"");
                        var versions=texts.Where(t=>t.Text==r.Version||t.Text==expected).ToArray();
                        var from=texts.Where(t=>t.Name=="releaseSource").ToArray();
                        if(versions.Length>1)duplicates++;
                        if(versions.Length!=1||versions[0].Text!=expected||
                           (inline||source==""?from.Length!=0:from.Length!=1||from[0].Text!=source))
                        {
                            Lab.Log($"Missing version/source {stage} {width} {pane.ActualWidth} {r.Name} [{expected}] [{source}] {string.Join(" | ",texts.Select(t=>t.Text))}");
                            omitted++;
                            continue;
                        }
                        var version=versions[0];
                        var name=texts.Single(t=>t.Text==r.Name);
                        var v=AtStage(version);var n=AtStage(name);
                        Lab.Require(v.Width>5&&v.Height>4,"version visible");
                        if(inline?(Math.Abs(v.X-n.X)>1||v.Y<n.Bottom-.25):v.X<=n.X)misplaced++;
                        if(from.Length==1)
                        {
                            var s=AtStage(from[0]);
                            if(s.Width<5||s.Height<4||s.Y<v.Bottom-.25||Math.Abs(s.X-v.X)>1)misplaced++;
                        }
                        if(!FitsText(version)||from.Length==1&&!FitsText(from[0]))
                        {
                            Lab.Log($"Clipped {stage} {width} {pane.ActualWidth} {r.Name} [{expected}]");
                            clipped++;
                        }
                        if(source!=""&&r.Name==pair.Name&&r.Data.Source==(inKit?"app":"apple"))matches++;
                        seen++;labels++;
                    }
                    if(focused&&(matches!=1||pane.Model.View.Count!=1)){omitted++;Lab.Log($"Wrong source or count {stage} {width} {pane.ActualWidth} {matches}");}
                    paired+=matches;
                    Lab.Log($"Row test {stage} {width} pane {pane.ActualWidth:F1}, rows {seen}, pair {matches}");
                    if(stage=="default"&&width==430)await shot(pane==profiles?"profiles":"downloads",1);
                    if((stage is "pair" or "english" or "kit" or "kit-english")&&width is 430 or 520 or 1060)
                        await shot($"{(pane==profiles?"profiles":"downloads")}-{stage}-{width}",1);
                }
            }
        }
        Lab.Log($"Version sources · paired {paired}, omitted {omitted}, clipped {clipped}");
        Lab.Log($"Profile rows {labels} · misplaced {misplaced} · duplicates {duplicates}");
        Lab.Require(labels>=40&&misplaced==0&&duplicates==0&&paired>=112&&clipped==0&&omitted==0,"version alignment");
    }
    async Task SimWidth(Func<int,Task> wait,Func<string,double,Task> shot,
                         Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        SetReleaseOptions(false,false);theme("dark",false,false);Navigate(Section.Profiles);
        int clipped=0,labels=0,badNames=0;
        var target=profiles.Model.Rows.First(x=>x.Name=="MTN_cy"&&!x.Bundled);
        foreach(bool marked in new[]{false,true})
        {
            if(marked)foreach(string key in Slots)plan[key]=target.Key;
            foreach(int w in new[]{430,480,555,609,715,762,1280})
            {
                resize(w,w<500?425:728);await wait(108);
                foreach(string id in Slots)
                {
                    ChooseSim(id);RefreshSim();UpdateLayout();
                    foreach(var (key,b) in simButtons)
                    {
                        var name=System.Windows.Automation.AutomationProperties.GetName(b);
                        if(name.Contains("Выбрана")!=(key==id)||name.Contains("В плане")!=marked)badNames++;
                        foreach(var text in RenderedItems<TextBlock>(b).Where(t=>t.Text.Length>0))
                        {
                            labels++;
                            if(!FitsText(text)){clipped++;Lab.Log($"{w} · {text.Text} · {text.ActualWidth:F1}");}
                        }
                    }
                }
                if(w==430||w==715)await shot($"lines-{w}-{marked}",1);
            }
        }
        var original=connected!;
        try
        {
            foreach(var pair in new[]{("Газпромбанк Мобайл","Ростелеком"),("СберМобайл","ВТБ Мобайл"),("МТС","МТС")})
            {
                connected=original with{Lines=new(original.Lines){
                    ["kOne"]=original.Lines["kOne"] with{Operator=pair.Item1,Mcc="250",Mnc="01"},
                    ["kTwo"]=original.Lines["kTwo"] with{Operator=pair.Item2,Mcc=pair.Item2=="МТС"?"257":"250",Mnc="02"}}};
                foreach(int w in new[]{430,480,555,620,715,762,965,1280})
                {
                    resize(w,w<500?435:728);await wait(90);
                    RefreshSim();UpdateLayout();
                    foreach(var (key,b) in simButtons)
                    {
                        var display=connected.Lines[key].DisplayName;
                        var name=System.Windows.Automation.AutomationProperties.GetName(b);
                        if(!name.Contains(display))badNames++;
                        foreach(var text in RenderedItems<TextBlock>(b).Where(t=>t.Text.Length>0))
                        {
                            labels++;
                            if(!FitsText(text)){clipped++;Lab.Log($"long {w} · {text.Text} · {text.ActualWidth:F1}");}
                        }
                    }
                    if(w==430)await shot($"long-{pair.Item1.Length}",1);
                    if(w==555)await shot($"mid-{pair.Item1.Length}",1);
                }
            }
        }
        finally{connected=original;RefreshSim();}
        Lab.Log($"Labels {labels}, clipped {clipped}, incorrect names {badNames}");
        Lab.Require(labels>=168&&clipped==0&&badNames==0,"line captions and plan");
    }
    async Task BookWidth(string folder,Func<int,Task> wait,Func<string,double,Task> shot,
                         Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        SetReleaseOptions(false,false);theme("dark",false,false);Navigate(Section.Library);
        int clipped=0,labels=0;
        foreach(int w in new[]{430,480,609,610,720,1280})
        {
            resize(w,w<500?425:728);await wait(130);
            for(int i=0;i<bookSource.Items.Count;i++)
            {
                bookSource.SelectedIndex=i;bookSource.UpdateLayout();
                var name=RenderedItems<TextBlock>(bookSource).First(t=>t.Text.Contains("iP"));
                bool ok=FitsText(name)&&name.Text.Contains(bookActive.Set.Target.Build);
                if(!ok){clipped++;Lab.Log($"{w} · {name.ActualWidth} · {name.Text}");}
                Lab.Require(AtStage(bookSource).Left>AtStage(pageHeading).Left+pageHeading.DesiredSize.Width-1,"guide heading collision");
                labels++;
            }
            if(w==430||w==1280)
            {
                await shot("guide-"+w,1);
                bookSource.IsDropDownOpen=true;await wait(180);
                var pop=(Popup)bookSource.Template.FindName("PART_Popup",bookSource);
                var names=RenderedItems<TextBlock>(pop.Child).Where(x=>x.Text.Length>0).ToArray();
                Lab.Require(names.Length>=bookSource.Items.Count&&names.All(FitsText),"guide menu labels");
                DetailShot((FrameworkElement)pop.Child,folder,"open-"+w);
                bookSource.IsDropDownOpen=false;
            }
        }
        Lab.Log($"Sources {labels}, clipped {clipped}");
        Lab.Require(labels>=24&&clipped==0,"truncated guide source");
    }
    async Task ShellCost(Func<int,Task> wait,Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);theme("light",true,false);Navigate(Section.Downloads);
        resize(1240,805);await wait(320);
        for(int i=0;i<16;i++)LayoutShell();
        await wait(160);
        int posted=0;
        void Count(object? sender,System.Windows.Threading.DispatcherHookEventArgs e)
        {
            if(e.Operation.Priority==System.Windows.Threading.DispatcherPriority.Loaded)posted++;
        }
        Dispatcher.Hooks.OperationPosted+=Count;
        try
        {
            for(int j=0;j<6;j++)
            {
                var watch=System.Diagnostics.Stopwatch.StartNew();
                long old=GC.GetAllocatedBytesForCurrentThread();
                for(int i=0;i<100;i++)LayoutShell();
                var bytes=GC.GetAllocatedBytesForCurrentThread()-old;
                watch.Stop();
                Lab.Log($"ShellCost {j} {watch.Elapsed.TotalMilliseconds:F3} ms {bytes} B");
            }
        }
        finally{Dispatcher.Hooks.OperationPosted-=Count;}
        Lab.Log("Alignments "+posted);
        await wait(160);
        resize(555,698);await wait(120);
        Lab.Require(pocket&&!rail.IsVisible&&main.IsEnabled,"pocket ready");
        ToggleRail();await wait(85);HideDrawer();await wait(35);ToggleRail();await wait(310);
        Lab.Require(drawer&&rail.IsVisible&&rail.IsEnabled&&!main.IsEnabled,"rapidly reversed drawer");
        HideDrawer();resize(940,690);await wait(390);
        Lab.Require(!pocket&&!drawer&&!drawerClosing&&collapsed&&rail.IsVisible&&main.IsEnabled&&
            !dim.IsVisible&&Math.Abs(drawerShift.X)<.1,"desktop during drawer exit");
        resize(1240,805);await wait(120);
        bool before=collapsed;ToggleRail();await wait(290);
        Lab.Require(before!=collapsed&&navLabels.Values.All(b=>b.IsVisible!=collapsed),"manual collapse");
        ToggleRail();await wait(290);
        Lab.Require(before==collapsed&&!drawer,"manual restore");
        Lab.Require(posted is >0 and <4,"duplicate queued rail alignment");
    }

    async Task WidthBandChecks(Func<int,Task> wait,Func<string,double,Task> shot,
                               Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);theme("light",false,false);Navigate(Section.Downloads);
        int[] widths=[764,775,784,787,791,793,795,799,802,805,810,816];
        int misses=0;
        foreach(bool back in new[]{false,true})
        {
            foreach(int w in back?widths.Reverse():widths)
            {
                resize(w,745);await wait(78);
                double body=ActualWidth-region.ColumnDefinitions[0].Width.Value-main.Margin.Left-main.Margin.Right-5;
                bool stacked=Grid.GetRow(releaseField)==1;
                bool brief=clearSets.Padding.Left==9;
                if(stacked!=(body<682)||brief!=(body<690))
                {
                    misses++;Lab.Log($"Miss {back} body={body:F1} stacked={stacked} brief={brief}");
                }
                Lab.Require(AtStage(iphone).Width>120&&AtStage(ios).Width>=248,"both fields visible "+w);
                if(!back&&w is 787 or 793)await shot($"choice-{w}",1);
            }
        }
        Lab.Log("Missed bands "+misses);
        Lab.Require(misses==0,"layout depends on resize direction");
        // The journal has its own search box threshold on its local toolbar.
        // Crossing that width in Downloads must not rebuild *all* SIM controls.
        resize(902,745);await wait(140);
        Lab.Require(collapsed&&!pocket,"compact sidebar for band replay");
        var stable=orient;
        var card=simButtons["kOne"].Content;
        int changes=0;
        for(int i=0;i<8;i++)
        {
            resize(i%2==0?913:902,745);await wait(88);
            if(stable!=orient||!ReferenceEquals(card,simButtons["kOne"].Content))changes++;
        }
        Lab.Require(changes==0,"no hidden page or SIM reflow at nominal body width 800");
        // Account for the wider margins above 940 DIPs and the sidebar.
        resize(963,745);await wait(130);
        Lab.Require(orient!=stable&&downloadPanelWidth>=830&&!compactTransfer,
            "real picker breakpoint still updates layout");
    }

    static void DetailShot(FrameworkElement element,string folder,string name)
    {
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),(int)Math.Ceiling(element.ActualHeight),
            96,96,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var f=File.Create(Path.Combine(folder,name+".png"));encoder.Save(f);
    }

    async Task PickerLayoutTests(string folder,Func<int,Task> wait,Func<string,double,Task> shot,
                                 Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        Navigate(Section.Downloads);
        await wait(140);
        Lab.Require(iphone.Items.Count>=31&&ios.Items.Count>=73,"real model and build menus");
        var us=models.Single(m=>m.Product=="iPhone19,3");
        var global=models.Single(m=>m.Product=="iPhone19,7");
        Lab.Require(us.Label.EndsWith("США")&&us.Numbers=="A3473"&&us.Hardware=="V64AP"&&
                    global.Label.EndsWith("Международная")&&global.Numbers=="A3716, A3717, A3718"&&global.Hardware=="V64sAP"&&
                    models.All(m=>!m.Label.Contains(m.Hardware))&&models.Select(m=>m.Label).Distinct().Count()==models.Length,
                    "unique regional labels with correct identifiers, no boards in names");
        Lab.Require(releasePhone.Items.Contains(us)&&releasePhone.Items.Contains(global),"same two variants in Releases");
        async Task PopupTest(ComboBox picker,string name)
        {
            picker.Focus();picker.IsDropDownOpen=true;
            await wait(220);
            var popup=(Popup)picker.Template.FindName("PART_Popup",picker);
            var child=(FrameworkElement)popup.Child;
            var viewer=Descendant<ScrollViewer>(child)!;
            var area=Descendant<ScrollContentPresenter>(viewer)!;
            ComboBoxItem Row(int i)=>(ComboBoxItem)picker.ItemContainerGenerator.ContainerFromIndex(i);
            var original=picker.SelectedItem;
            var last=Row(picker.Items.Count-1);
            viewer.ScrollToTop();await wait(65);
            Lab.Log($"Popup {name} rows={picker.Items.Count} view={area.ActualHeight:F2} first={Row(0).ActualHeight:F2} extent={viewer.ExtentHeight:F2} max={viewer.ScrollableHeight:F2}");
            DetailShot(child,folder,name+"-start");
            if(picker==ios)
            {
                foreach(var (code,date) in new[]{("24D5036l","22.12.2026"),("24D5036h","15.12.2026")})
                {
                    var item=picker.Items.Cast<IosChoice>().Single(x=>x.Build==code);
                    var row=Row(picker.Items.IndexOf(item));
                    var cells=BookVisual<TextBlock>(row).Where(x=>x.IsVisible).ToArray();
                    string FullText(TextBlock x)=>new System.Windows.Documents.TextRange(x.ContentStart,x.ContentEnd).Text;
                    Lab.Log("Popup build cells "+code+" · "+string.Join(" | ",cells.Select(FullText)));
                    var day=cells.Single(x=>FullText(x)==date);
                    var title=cells.Single(x=>FullText(x).Contains("27.4 beta 1 ("+code+")"));
                    Lab.Require(title.TranslatePoint(new Point(title.ActualWidth,0),day).X<=0&&
                        day.ActualWidth>40&&item.ReleaseDay==date,name+" separate reissue "+code+" "+date);
                }
            }
            // Drive the real row handlers on an isolated desktop without
            // touching the interactive desktop's physical pointer.
            void Hover(ComboBoxItem row,bool clipped)
            {
                var enter=new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent};
                row.RaiseEvent(enter);
                var move=new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseMoveEvent};
                row.RaiseEvent(move);
                if(clipped&&!enter.Handled||!move.Handled)
                    throw new InvalidOperationException("Unhandled pointer over "+row.Content+" in "+name);
            }
            var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.PreviewMouseWheelEvent};
            Row(4).RaiseEvent(wheel);await wait(275);
            Lab.Require(wheel.Handled&&viewer.VerticalOffset>0&&viewer.VerticalOffset<viewer.ScrollableHeight&&!SmoothScroll.Running(viewer),
                        name+" wheel scrolls and settles");
            viewer.ScrollToVerticalOffset(17);await wait(80);
            var start=viewer.VerticalOffset;
            var visible=Enumerable.Range(0,picker.Items.Count).Select(Row).Where(r=>{
                var y=r.TranslatePoint(new Point(),area).Y;return y<area.ActualHeight-.5&&y+r.ActualHeight>.5;
            }).ToArray();
            Lab.Require(start>0&&visible.Length>4&&visible.First().TranslatePoint(new Point(),area).Y<0&&
                        visible.Last().TranslatePoint(new Point(0,visible.Last().ActualHeight),area).Y>area.ActualHeight,
                        name+" partial rows at both edges");
            for(int j=0;j<3;j++)
            {
                foreach(var row in visible)Hover(row,row==visible.First()||row==visible.Last());
                await wait(85);
            }
            Lab.Require(viewer.VerticalOffset==start&&picker.SelectedItem==original&&picker.IsDropDownOpen,
                        name+" pointer down the rows stops at the edge, selection fixed");
            Lab.Require(last.Focus(),name+" keyboard focus can leave viewport");
            await wait(125);
            Lab.Require(viewer.VerticalOffset>start+100,name+" keyboard scrolls to the focused item");
            viewer.ScrollToEnd();await wait(125);
            var gap=area.ActualHeight-last.TranslatePoint(new Point(0,last.ActualHeight),area).Y;
            Lab.Require(Math.Abs(gap)<1.1&&!string.IsNullOrWhiteSpace(last.Content?.ToString())&&
                        Math.Abs(viewer.VerticalOffset-viewer.ScrollableHeight)<.5,$"{name} bottom gap {gap:F2}, last={last.Content}");
            DetailShot(child,folder,name+"-bottom");
            picker.IsDropDownOpen=false;await wait(95);
        }
        await PopupTest(iphone,"phone");
        await PopupTest(ios,"build");
        iphone.SelectedItem=global;await wait(100);
        Lab.Require(SelectedTarget?.Hardware==global.Hardware&&modelNumbers.Text==global.Numbers&&modelNumbers.IsVisible,
                    "regional number in wide heading, technical target unchanged");
        await shot("regional",1);
        iphone.SelectedItem=models.Single(m=>m.Product=="iPhone18,1");
        CurrentPhone();await wait(65);
        theme("dark",true,true);resize(480,640);await wait(210);
        await PopupTest(iphone,"phone-small");
        await PopupTest(ios,"build-small");
        strip.Begin("Загружаем каталог профилей",true);await wait(110);
        var panel=(Panel)strip.Children[1];
        var cancel=(ActionButton)panel.Children[3];
        var rail=(Border)strip.Children[0];
        cancel.NonClientHover(true);await wait(160);
        var railGap=cancel.TranslatePoint(new Point(),strip).Y-rail.TranslatePoint(new Point(0,rail.ActualHeight),strip).Y;
        Lab.Require(railGap>=3,$"cancel below progress by {railGap:F2} DIP");
        await shot("cancel-hover",1);
        strip.Idle("Готово");
        foreach(var m in new[]{global,us})
        {
            iphone.SelectedItem=m;await wait(100);
            Lab.Require(SelectedTarget?.Product==m.Product&&SelectedTarget.Hardware==m.Hardware,
                        "preserve mapping in a narrow window for "+m.Label);
            var label=Descendant<TextBlock>(iphone)!;
            var full=new TextBlock{Text=label.Text,FontFamily=label.FontFamily,FontSize=label.FontSize,FontWeight=label.FontWeight};
            full.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            Lab.Require(full.DesiredSize.Width<=label.ActualWidth+.5&&label.Text.EndsWith(m.Region),
                        $"narrow field shows region {label.Text} · {full.DesiredSize.Width:F1}/{label.ActualWidth:F1}");
            await shot(m==global?"global-small":"us-small",1);
        }
        foreach(string id in new[]{"iPhone18,1","iPad13,2"})
        {
            var device=models.Single(m=>m.Product==id);
            iphone.SelectedItem=device;
            foreach(var code in new[]{"24D5036l","24D5036h"})
            {
                var beta=ios.Items.Cast<IosChoice>().Single(x=>x.Build==code);
                ios.SelectedItem=beta;await wait(100);
                var label=Descendant<TextBlock>(ios)!;
                var text=new TextBlock{Text=label.Text,FontFamily=label.FontFamily,FontSize=label.FontSize,FontWeight=label.FontWeight};
                text.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                Lab.Require(label.Text==device.SystemName+" 27.4 beta 1 ("+code+")"&&text.DesiredSize.Width<=label.ActualWidth+.5&&
                            SelectedTarget?.Build==code&&PickerText(beta).Contains(beta.ReleaseDay),
                    $"full release name in a narrow field {label.Text} · {text.DesiredSize.Width:F1}/{label.ActualWidth:F1}");
                await shot((device.Tablet?"ipad-beta-small":"iphone-beta-small")+(code.EndsWith('l')?"-new":""),1);
            }
        }
    }
}
#endif
