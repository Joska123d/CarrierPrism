#if QA
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task HeaderWarnings(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        SetReleaseOptions(false,false);MinWidth=430;MinHeight=425;
        theme("light",false,false);Navigate(Section.Downloads);
        foreach(var (w,h) in new[]{(430,525),(430,526),(430,425),(720,555),(782,650),(810,652)})
        {
            resize(w,h);await wait(130);
            ReferenceNotice(true);await wait(130);
            double actual=AtStage(downloads.Viewport!).Height;
            Lab.Log($"Warning {w} {h} actual={ActualHeight:F2} viewport={actual:F1}");
            await shot("notice-"+h,1);
            Lab.Require(unsupported.IsVisible&&AtStage(unsupported).Height>14&&actual>=50,"warning and first row visible");
            if(ActualHeight<650)
            {
                click(toggleSummary);await wait(120);
                Lab.Require(picking.IsVisible&&AutomationProperties.GetName(toggleSummary)=="Важно","visible return to notice");
                ReferenceNotice(true);await wait(100);
                Lab.Require(picking.IsVisible,"repeat notice preserves selection");
                click(toggleSummary);await wait(120);
                Lab.Require(unsupported.IsVisible&&bins.IsVisible,"summary reopens");
            }
            ReferenceNotice(false);await wait(120);
            Lab.Require(picking.IsVisible&&!unsupported.IsVisible&&bins.IsVisible==(ActualHeight>=525),"old warning cleared");
        }
    }

    async Task ShortDownloadChecks(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        SetReleaseOptions(false,false);MinWidth=430;MinHeight=425;
        theme("dark",false,false);Navigate(Section.Downloads);await wait(250);
        foreach(var (w,h) in new[]{(430,425),(640,470),(935,506),(480,550)})
        {
            resize(w,h);await wait(140);
            var scroll=downloads.Viewport!;
            var before=downloads.Selected;
            double actual=AtStage(scroll).Height;
            Lab.Log($"Catalog {w} {h} viewport={actual:F1}");
            await shot("small-"+w,1);
            Lab.Require(actual>=50&&AtStage(iphone).Height>32&&AtStage(ios).Height>32,"visible picker and first profile");
            if(h>=525){Lab.Require(bins.IsVisible&&picking.IsVisible,"full picker and summary");continue;}
            var toggle=RenderedItems<ActionButton>(stage).Single(b=>AutomationProperties.GetName(b)=="Сводка");
            click(toggle);await wait(110);
            Lab.Require(bins.IsVisible&&!picking.IsVisible&&AtStage(bins).Height>28,"compact summary");
            click(toggle);await wait(120);
            Lab.Require(!bins.IsVisible&&picking.IsVisible&&ReferenceEquals(before,downloads.Selected),"restore same profile");
        }
    }

    // The WPF tree is measured at each DPI, rather than stretching one bitmap.
    // It is detached only during the synchronous measure/render pass. No changes
    // to the system DPI, display modes, or input devices.
    static IEnumerable<FrameworkElement> MeasuredControls(DependencyObject item)
    {
        if(item is UIElement {Visibility:not Visibility.Visible} or UIElement {Opacity:<.01})yield break;
        if(item is FrameworkElement element)yield return element;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)
            foreach(var child in MeasuredControls(VisualTreeHelper.GetChild(item,i)))yield return child;
    }

    async Task ScaleChecks(string path,string mode,Func<int,Task> wait,
                           Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        var (w,h)=mode switch{"scalecompact"=>(480,550),"scalewide"=>(1380,860),
            "scaletiny"=>(430,425),_=>(962,690)};
        if(mode=="scaletiny"){MinWidth=430;MinHeight=425;}
        var scales=new[]{100,125,150,175,200,225,250,275,300};
        resize(w,h);await wait(250);
        int frames=0,problems=0;
        var details=new HashSet<string>();
        using var file=new StreamWriter(Path.Combine(path,"sizes.tsv"));
        file.WriteLine("theme\tsection\tscale\twidth\theight\tactions\tlabels\tminWidth\tminHeight");
        foreach(string scheme in new[]{"light","dark"})
        {
            theme(scheme,false,scheme=="dark");
            foreach(Section page in Sections.Keys)
            {
                Navigate(page);await wait(185);
                Lab.Require(current==page&&pages[current].IsVisible&&!sheet.Active,$"scale {scheme} {page} visible");
                var root=new Border{UseLayoutRounding=true,SnapsToDevicePixels=true};
                TextOptions.SetTextFormattingMode(root,TextFormattingMode.Display);
                var originalDpi=VisualTreeHelper.GetDpi(stage);
                windowEdge.Child=null;
                try
                {
                    root.Child=stage;
                    foreach(var pct in scales)
                    {
                        double factor=pct/100d;
                        VisualTreeHelper.SetRootDpi(root,new DpiScale(factor,factor));
                        root.InvalidateMeasure();root.Measure(new Size(w,h));
                        root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
                        if(VisualTreeHelper.GetDpi(pages[current]).DpiScaleX!=factor)
                            throw new Exception($"Missing DPI {scheme} {page} {pct}");
                        var all=MeasuredControls(stage).ToArray();
                        var buttons=all.OfType<ActionButton>().Where(b=>b.ActualWidth>0&&b.ActualHeight>0).ToArray();
                        var captions=all.OfType<TextBlock>().Count(t=>t.Text.Length>0&&t.ActualHeight>0);
                        if(buttons.Length<4||captions<3)throw new Exception($"Empty page {page}");
                        var minW=buttons.Min(b=>b.ActualWidth);
                        var minH=buttons.Min(b=>b.ActualHeight);
                        file.WriteLine($"{scheme}\t{page}\t{pct}\t{w}\t{h}\t{buttons.Length}\t{captions}\t{minW:F2}\t{minH:F2}");
                        foreach(var b in buttons)
                        {
                            var r=b.TransformToAncestor(stage).TransformBounds(new Rect(b.RenderSize));
                            if(r.Top>=h||r.Bottom<=0)continue;
                            string note=r.Right>w+1.1||r.Left< -1.1?"edge":minW<17&&r.Width<17||minH<17&&r.Height<17?"size":"";
                            if(note.Length==0)continue;
                            if(details.Add($"{page} {note} {AutomationProperties.GetName(b)}"))
                                Lab.Log($"Check {scheme} {page} {pct} {note} {AutomationProperties.GetName(b)} {r}");
                            problems++;
                        }
                        if(pct==(scheme=="light"?125:100)||page==Section.Downloads&&scheme=="light"&&pct==300)
                        {
                            int pw=(int)Math.Ceiling(w*factor),ph=(int)Math.Ceiling(h*factor);
                            var bitmap=new RenderTargetBitmap(pw,ph,96*factor,96*factor,PixelFormats.Pbgra32);
                            bitmap.Render(root);SaveImage(bitmap,Path.Combine(path,$"{scheme}-{page}-{pct}.png"));
                        }
                        frames++;
                    }
                }
                finally
                {
                    VisualTreeHelper.SetRootDpi(root,originalDpi);
                    root.Child=null;windowEdge.Child=stage;
                }
                await wait(55);
            }
        }
        Lab.Log($"Scale total {frames}, flagged {problems}, unique {details.Count}");
        Lab.Require(frames==Sections.Count*2*scales.Length,"all desktop layouts checked");
        Lab.Require(problems==0,"actions within window and usable");
    }
}
#endif
