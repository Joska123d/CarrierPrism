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
    async Task RegionLabels(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);MinWidth=430;MinHeight=425;
        Navigate(Section.Downloads);await wait(250);
        int failures=0;
        foreach(bool dense in new[]{false,true})
        {
            theme(dense?"dark":"light",false,dense);
            foreach(int width in new[]{430,480,598,740,955,1390,430})
            {
                resize(width,685);await wait(90);
                foreach(string country in new[]{"Новая Зеландия","Международный"})
                {
                    var target=downloads.Model.Rows.First(x=>x.Country==country);
                    downloads.Select(target);await wait(90);
                    var line=RenderedItems<TextBlock>(downloads.List).Single(x=>x.Name=="region"&&x.DataContext==target);
                    string issue=InspectText(line);
                    bool ok=issue=="ok"&&AtStage(line).Height>=line.ActualHeight-1&&
                        line.ToolTip?.ToString()==country&&target.Description.Contains(country)&&
                        (line.Text==country||country=="Международный"&&line.Text=="Несколько стран");
                    if(!ok)failures++;
                    Lab.Log($"Region {width} {dense} {country} {line.Text} {line.ActualWidth:F1}x{line.ActualHeight:F1} {issue} {ok}");
                    if(width==430||width==1390&&!dense)await shot($"region-{width}-{dense}-{target.Region.International}",1);
                }
            }
        }
        Lab.Require(failures==0,"all country and international labels readable "+failures);
    }

    async Task NavReveal(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinHeight=425;MinWidth=430;
        var viewport=Ui.Parent<ScrollViewer>(primaryNav)!;
        int failures=0;
        foreach(var (w,motion) in new[]{(928,false),(1230,true)})
        {
            theme(motion?"dark":"light",motion,false);
            resize(w,435);Navigate(Section.Wizard);await wait(340);
            Lab.Require(viewport.ScrollableHeight>25,"short rail scrolls "+w);
            foreach(Section page in new[]{Section.Journal,Section.Wizard,Section.Guide,Section.Profiles,Section.Library})
            {
                if(page is Section.Wizard or Section.Profiles)viewport.ScrollToBottom();
                else viewport.ScrollToTop();
                await wait(110);
                Navigate(page);await wait(340);
                var b=nav[page];
                var indicator=(Border)b.Template.FindName("Frame",b);
                var gap=Math.Abs(b.TranslatePoint(new Point(0,b.ActualHeight/2),sidebar).Y-
                    indicator.TranslatePoint(new Point(0,indicator.ActualHeight*.5),sidebar).Y);
                bool ok=AtStage(b).Height>=b.ActualHeight-1&&indicator.IsVisible&&Equals(b.Background,FindResource("NavPlate"))&&gap<1.1&&current==page;
                Lab.Log($"Reveal {w} {page} {gap:F2} {ok}");if(!ok)failures++;
                if(page==Section.Journal)await shot("journal-"+w,1);
            }
            viewport.ScrollToTop();await wait(180);
            Lab.Require(viewport.VerticalOffset<1,"no snap back after manual scroll");
        }
        Lab.Require(failures==0,"selected navigation visible after page switch "+failures);
    }

    async Task TitleLine(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinHeight=425;MinWidth=430;
        int failures=0;
        foreach(var (w,h) in new[]{(430,425),(454,515),(455,515),(480,520),(655,600),(656,600),(750,639),(962,780),(1220,892)})
        foreach(string scheme in new[]{"light","dark"})
        {
            theme(scheme,false,false);resize(w,h);await wait(140);
            var title=AtStage(topbar);
            var buttons=MeasuredControls(topbar).OfType<ActionButton>().Where(b=>b.Face!=ButtonFace.Normal).ToArray();
            var glyphs=buttons.Select(b=>AtStage((Vector)b.Content))
                .Append(AtStage((Image)identityTitle.Children[0]))
                .Append(AtStage(networkDot)).Append(AtStage(networkGlyph.IsVisible?(FrameworkElement)networkGlyph:networkName));
            if(brand.IsVisible)glyphs=glyphs.Append(AtStage(brand));
            var status=AtStage(networkBadge);
            Lab.Require(networkBadge.IsVisible&&networkGlyph.IsVisible!=networkName.IsVisible&&
                status.Left>=AtStage(railToggle).Right-1&&status.Right<=AtStage(quickTheme).Left+1&&
                status.Width>=30&&status.Height>=24,"connection button has space "+w);
            double delta=glyphs.Max(r=>Math.Abs((r.Top+r.Bottom-title.Top-title.Bottom)/2));
            bool ok=buttons.Length==4&&buttons.All(b=>AtStage(b).Height>=title.Height-1)&&delta<=1;
            Lab.Log($"Title line {scheme} {w} {h} deviation {delta:F2} area {quickTheme.ActualHeight:F1}/{title.Height:F1} aligned={ok}");
            if(!ok)failures++;
            if(w==430&&scheme=="light"||w==962&&scheme=="dark")await shot($"title-{w}",1);
        }
        Lab.Require(failures==0,"caption and app logo share one baseline "+failures);
    }

    async Task NavigationFit(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinHeight=425;MinWidth=430;
        var viewport=Ui.Parent<ScrollViewer>(primaryNav)!;
        int failures=0;
        foreach(bool dense in new[]{false,true})
        foreach(var (w,h) in new[]{(1024,645),(808,640),(1160,660),(1200,680),(1220,726),(1320,784),(1200,725),(1200,690),(1024,645)})
        {
            theme(dense?"dark":"light",false,dense);
            resize(w,h);Navigate(Section.Settings);await wait(160);
            double room=viewport.ScrollableHeight;
            bool fit=room<=1&&nav.Values.Where(n=>n.IsVisible).All(n=>
                AtStage(n).Height>=n.ActualHeight-1&&n.ActualHeight>=35);
            Lab.Log($"Rail fit {w} {h} dense={dense} height={nav[Section.Wizard].ActualHeight:F1} scroll={room:F1} fits={fit}");
            if(!fit)failures++;
            if(w==1024||h==725)await shot($"rail-{w}-{h}-{dense}",1);
        }
        Lab.Require(failures==0,"avoid sidebar scroll when all commands can fit "+failures);
    }

    async Task ThemeTiles(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        theme("dark",false,false);Navigate(Section.Settings);await wait(100);
        bool original=preferences.Conserve;
        foreach(int width in new[]{430,480,628,808,1024,1138,1380,430})
        {
            resize(width,width==430?425:645);await wait(115);
            foreach(string pick in new[]{"light","system","dark"})
            {
                click(themes[pick]);await wait(65);
                var tiles=themes.Values.SelectMany(MeasuredControls).OfType<ThemePreview>().ToArray();
                var bounds=tiles.Select(p=>p.TransformToAncestor(stage).TransformBounds(new Rect(p.RenderSize))).ToArray();
                Lab.Require(tiles.Length==3&&bounds.Max(r=>r.Top)-bounds.Min(r=>r.Top)<1.1&&
                    bounds.All(r=>r.Width>=55&&r.Height>=55),"level previews "+width);
                Lab.Require(themes.Values.Count(b=>b.ChoiceIndicator)==1&&themes[pick].ChoiceIndicator&&preferences.Theme==pick&&
                    AutomationProperties.GetItemStatus(themes[pick])=="Выбрано"&&
                    AutomationProperties.GetName(themes["system"])=="Как в Windows","correct active theme "+width);
                Lab.Require(themeTexts.Values.All(t=>InspectText(t)=="ok"&&t.ActualHeight<25&&t.ActualWidth>=40),
                    "no wrapped settings labels "+width);
                if(pick=="dark"&&width==430||pick=="system"&&width==1024||pick=="light"&&width==628)
                    await shot($"tiles-{pick}-{width}",1);
            }
        }
        try
        {
            Palette.TestContrast=new(Colors.Black,Colors.White,Colors.Yellow,Colors.Black);
            ApplyPalette();await wait(80);
            Lab.Require(themes.Values.All(b=>!b.IsVisible&&!b.IsEnabled)&&themeCaption.IsVisible,"visible contrast explanation");
            await shot("tiles-contrast",1);
        }
        finally{Palette.TestContrast=null;ApplyPalette();}
        await wait(120);
        Lab.Require(themes.Values.All(b=>b.IsVisible&&b.IsEnabled)&&themes["dark"].ChoiceIndicator&&
            preferences.Conserve==original,"choice restored unchanged");
    }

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

    // Measure rendered glyphs, not just control bounds. WPF can ellipsize a
    // short word at a fractional DPI even when its button fits in the frame.
    static IEnumerable<GlyphRun> PaintedText(Drawing? drawing)
    {
        if(drawing is GlyphRunDrawing {GlyphRun:{} run})yield return run;
        if(drawing is DrawingGroup group)
            foreach(var item in group.Children)
                foreach(var runPart in PaintedText(item))yield return runPart;
    }

    static string InspectText(TextBlock block)
    {
        var source=block.Text;
        if(string.IsNullOrWhiteSpace(source)||block.ActualWidth<1||block.ActualHeight<1)return "";
        var glyphs=PaintedText(VisualTreeHelper.GetDrawing(block)).ToArray();
        if(glyphs.Length==0)return "empty";
        if(!source.Contains('…')&&!source.Contains("...")&&glyphs.Any(g=>
            g.GlyphTypeface.CharacterToGlyphMap.TryGetValue('…',out var dots)&&g.GlyphIndices.Contains(dots)))
            return "dots";
        if(block.TextWrapping!=TextWrapping.NoWrap&&source.Length<96)
        {
            var runs=glyphs.GroupBy(g=>Math.Round(g.BaselineOrigin.Y)).OrderBy(g=>g.Key).Select(line=>
                string.Concat(line.Where(g=>g.Characters!=null).OrderBy(g=>g.BaselineOrigin.X)
                    .Select(g=>new string(g.Characters!.ToArray())))).ToArray();
            for(int i=1;i<runs.Length;i++)
            {
                string row=runs[i].Trim();
                if(row.Length is 1 or 2&&char.IsLetter(row[0])&&source.EndsWith(row)&&
                   source.Length>row.Length&&char.IsLetter(source[^(row.Length+1)]))return "orphan";
            }
        }
        return "ok";
    }

    // Sample the dominant opaque colour under each enabled text block in
    // the rendered QA frame. Record low confidence samples rather than
    // treating an image, gradient or disabled control as a solid surface.
    void TraceContrast(TextWriter file,RenderTargetBitmap image,double scale,string scheme,
                       Section page,IEnumerable<TextBlock> labels)
    {
        int width=image.PixelWidth,height=image.PixelHeight;
        int[] pixels=new int[width*height];
        image.CopyPixels(pixels,width*4,0);
        static double Y(byte r,byte g,byte b)
        {
            static double Linear(double c)=>c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);
            return .2126*Linear(r/255d)+.7152*Linear(g/255d)+.0722*Linear(b/255d);
        }
        foreach(var label in labels)
        {
            if(!label.IsEnabled||label.Foreground is not SolidColorBrush {Color:{A:255} color} brush||
               brush.Opacity<.999||string.IsNullOrWhiteSpace(label.Text))continue;
            var bounds=AtStage(label);
            if(bounds.IsEmpty||bounds.Width<6||bounds.Height<8)continue;
            double opacity=1;
            for(Visual? v=label;v!=null&&v!=stage;v=VisualTreeHelper.GetParent(v) as Visual)
                opacity*=VisualTreeHelper.GetOpacity(v);
            if(opacity<.999)continue;
            int x0=Math.Clamp((int)(bounds.Left*scale),0,width),x1=Math.Clamp((int)(bounds.Right*scale),0,width);
            int y0=Math.Clamp((int)(bounds.Top*scale),0,height),y1=Math.Clamp((int)(bounds.Bottom*scale),0,height);
            var histogram=new Dictionary<int,int>();
            int best=0,bg=0;
            for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++)
            {
                int px=pixels[y*width+x];
                if((px>>24)!=-1)continue;
                int count=histogram[px]=histogram.GetValueOrDefault(px)+1;
                if(count>best){best=count;bg=px;}
            }
            if(best==0)continue;
            double confidence=best/((x1-x0)*(double)(y1-y0));
            double a=Y(color.R,color.G,color.B);
            double b=Y((byte)((bg>>16)&255),(byte)((bg>>8)&255),(byte)(bg&255));
            double ratio=(Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
            string sample=label.Text.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ');
            double limit=label.FontSize>=24||label.FontSize>=19&&label.FontWeight.ToOpenTypeWeight()>=700?3:4.5;
            file.WriteLine(FormattableString.Invariant($"{scheme}\t{page}\t{scale*100:F0}\t{color}\t#{bg:X8}\t{confidence:F3}\t{ratio:F4}\t{limit:F1}\t{sample}"));
        }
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
        int frames=0,problems=0,symbolCount=0;
        var symbols=new HashSet<string>();
        var details=new HashSet<string>();
        using var file=new StreamWriter(Path.Combine(path,"sizes.tsv"));
        using var captionsFile=new StreamWriter(Path.Combine(path,"captions.tsv"));
        using var colors=new StreamWriter(Path.Combine(path,"color.tsv"));
        colors.WriteLine("theme\tpage\tdpi\tink\tbackground\tconfidence\tratio\ttarget\ttext");
        captionsFile.WriteLine("theme\tsection\tscale\tissue\tlabel\twidth\theight");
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
                        foreach(var icon in all.OfType<Vector>().Where(x=>x.ActualWidth>0&&x.ActualHeight>0))
                        {
                            var r=icon.TransformToAncestor(stage).TransformBounds(new Rect(icon.RenderSize));
                            if(r.Top>=h||r.Bottom<=0||r.Left>=w||r.Right<=0)continue;
                            symbols.Add(icon.Symbol);
                            symbolCount++;
                            if(VisualTreeHelper.GetDrawing(icon) is {Bounds.IsEmpty:false})continue;
                            if(details.Add($"{page} vector {icon.Symbol}"))
                                Lab.Log($"Missing glyph {scheme} {page} {pct} '{icon.Symbol}' {r}");
                            problems++;
                        }
                        foreach(var text in all.OfType<TextBlock>())
                        {
                            var r=text.TransformToAncestor(stage).TransformBounds(new Rect(text.RenderSize));
                            if(r.Top>=h||r.Bottom<=0||r.Left>=w||r.Right<=0)continue;
                            string issue=InspectText(text);
                            if(issue=="orphan"&&page==Section.Settings)problems++;
                            if(issue=="dots"&&text.Text is "SIM 1" or "SIM 2" or "SIM 1 и 2" or "CarrierPrism" or "Подключён" or "Подключено" or
                                "Каталог" or "Скачан" or "Выбор для сети" or "77 сборок" or
                                "MTN_cy" or "Vodafone_hu" or "MobiCom_mn")
                            {
                                if(details.Add($"{page} caption {text.Text}"))
                                    Lab.Log($"Check {scheme} {page} {pct} ellipsis {text.Text} {r}");
                                problems++;
                            }
                            if(issue.Length>0)captionsFile.WriteLine($"{scheme}\t{page}\t{pct}\t{issue}\t{text.Text.Replace('\t',' ').Replace('\n',' ').Replace('\r',' ')}\t{r.Width:F1}\t{r.Height:F1}");
                        }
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
                            TraceContrast(colors,bitmap,factor,scheme,page,all.OfType<TextBlock>());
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
        Lab.Log($"Symbols {symbolCount}, {symbols.Count} distinct · {string.Join(" ",symbols.Order())}");
        Lab.Log($"Scale total {frames}, flagged {problems}, unique {details.Count}");
        Lab.Require(frames==Sections.Count*2*scales.Length,"all desktop layouts checked");
        Lab.Require(problems==0,"actions within window and usable");
    }
}
#endif
