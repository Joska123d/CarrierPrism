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
            var beta=ios.Items.Cast<IosChoice>().Single(x=>x.Build=="24D5036h");
            ios.SelectedItem=beta;await wait(100);
            var label=Descendant<TextBlock>(ios)!;
            var text=new TextBlock{Text=label.Text,FontFamily=label.FontFamily,FontSize=label.FontSize,FontWeight=label.FontWeight};
            text.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            Lab.Require(label.Text==device.SystemName+" 27.4 beta 1 (24D5036h)"&&text.DesiredSize.Width<=label.ActualWidth+.5,
                $"full release name in a narrow field {label.Text} · {text.DesiredSize.Width:F1}/{label.ActualWidth:F1}");
            await shot(device.Tablet?"ipad-beta-small":"iphone-beta-small",1);
        }
    }
}
#endif
