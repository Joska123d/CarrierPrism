#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Measure the painted frame, not just the hit region. Two rectangles that
    // both lost the same pixel to an ancestor's clip can otherwise compare equal.
    static void CheckFrame(FrameworkElement root, ActionButton button, string where)
    {
        var frame = (Border)button.Template.FindName("Frame", button);
        var bounds = frame.TransformToAncestor(root).TransformBounds(new Rect(frame.RenderSize));
        if (bounds.IsEmpty || bounds.Height < 10 || bounds.Width < 10)
            throw new Exception($"{where} empty frame");
        for (Visual? node = frame; node != null && node != root; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (VisualTreeHelper.GetClip(node) is not { } clip) continue;
            var visible = node.TransformToAncestor(root).TransformBounds(clip.Bounds);
            visible.Inflate(.01,.01);
            if (!visible.Contains(bounds))
                throw new Exception($"{where} {node.GetType().Name} clips {bounds} to {visible}");
        }
    }

    // Exercise the actual Settings card on a detached WPF root, without changing
    // the user's Windows scale. Reuse one tree to catch accumulated rounding.
    static void RenderCard(FrameworkElement root, ActionButton zip, double scale, string where)
    {
        var image = new RenderTargetBitmap((int)Math.Round(root.ActualWidth * scale),
            (int)Math.Round(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(root);
        var frame = (Border)zip.Template.FindName("Frame", zip);
        var bounds = frame.TransformToAncestor(root).TransformBounds(new Rect(frame.RenderSize));
        int x = (int)Math.Round(bounds.Left * scale), y = (int)Math.Round(bounds.Top * scale);
        int width = (int)Math.Round(bounds.Width * scale), height = (int)Math.Round(bounds.Height * scale);
        var color = ((SolidColorBrush)frame.BorderBrush).Color;
        var bg = ((SolidColorBrush)frame.Background).Color;
        // A 1 px rounded stroke may be antialiased. Require at least 65% of
        // the expected contrast in every channel, allowing quantization.
        static bool IsInk(byte actual, byte ink, byte background) =>
            Math.Abs(actual-ink) <= .35 * Math.Abs(background-ink) + 1;
        void Pixel(int px, int py)
        {
            var bytes = new byte[4];
            image.CopyPixels(new Int32Rect(px,py,1,1),bytes,4,0);
            if (!IsInk(bytes[0],color.B,bg.B) || !IsInk(bytes[1],color.G,bg.G) ||
                !IsInk(bytes[2],color.R,bg.R) || bytes[3]!=255)
                throw new Exception($"{where} missing border at ({px},{py}) {Convert.ToHexString(bytes)} expected {color}");
        }
        for (int i = 1; i <= 3; i++)
        {
            Pixel(x+width*i/4,y);
            Pixel(x+width*i/4,y+height-1);
        }
        Pixel(x,y+height/2);
        Pixel(x+width-1,y+height/2);
    }

    async Task ArchiveLayoutTests(Func<int,Task> wait, Func<string,double,Task> shot,
        Action<string,bool,bool> theme, Action<double,double> resize, Action<ButtonBase> click)
    {
        theme("light",false,false);
        Navigate(Section.Settings);
        await wait(180);
        var viewer = (ScrollViewer)pages[Section.Settings];
        var zip = RenderedItems<ActionButton>(viewer).Single(b=>AutomationProperties.GetName(b)=="Проверить ZIP");
        var local = (StackPanel)zip.Parent;
        Lab.Require(local.Children.OfType<TextBlock>().Any(x => x.Text.Contains("идентификаторы")
            && x.Text.Contains("Data") && x.Text.Contains(CopyTitle)), "SIM privacy and report route");
        var card = (Border)local.Parent;
        var stack = (StackPanel)card.Parent;
        var open = RenderedItems<ActionButton>(card).Single(b=>AutomationProperties.GetName(b)=="Открыть Data");
        var scale = VisualTreeHelper.GetDpi(stage).DpiScaleX;
        int rendered = 0;
        foreach (var skin in new[] {"light","dark"})
        {
            theme(skin,false,skin=="dark");
            foreach (var width in new[] {1536, 745, 480})
            {
                resize(width,width==1536?912:550);
                await wait(100);
                viewer.ScrollToEnd();
                await wait(100);
                string label = $"{skin}-{width}";
                var slot = LayoutInformation.GetLayoutSlot(zip);
                foreach (var (over,down) in new[] {(false,false),(true,false),(true,true),(false,false)})
                {
                    zip.NonClientHover(over,down);
                    await wait(18);
                    CheckFrame(stage,zip,label);
                    CheckFrame(stage,open,label);
                    if (slot!=LayoutInformation.GetLayoutSlot(zip)) throw new Exception(label+" moving frame");
                }
                if (width!=745) await shot("zip-"+label,scale);
                click(zip);
                await wait(100);
                Lab.Require(sheet.Active && sheet.Title=="Сохранённых архивов пока нет",label+" empty archive");
                var close = RenderedItems<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Понятно");
                CheckFrame(stage,close,label+" dialog");
                if (width==480) await shot("zip-empty-"+skin,scale);
                click(close);
                await wait(70);
                Lab.Require(!sheet.Active && AtStage(zip).Height>30,label+" returned to Settings");
                if (width==480)
                {
                    var target = new Firmware("iPhone17,5","V59AP","27.4","24D5036h");
                    var model = new ArchiveCheck(2,12,2,"Test.zip",target,"ready",
                        ["MTN_cy 74.5.1","MobiCom_mn 74.5.1"],new string('a',64));
                    ShowArchiveCheck(model);
                    await wait(120);
                    var actions = RenderedItems<ActionButton>(sheet).ToArray();
                    Lab.Require(sheet.Active && actions.Length==3,label+" archive result and footer");
                    foreach (var action in actions) CheckFrame(stage,action,label+" result");
                    await shot("zip-result-"+skin,scale);
                    sheet.Dismiss();
                    await wait(70);
                }
            }

            int index = stack.Children.IndexOf(card);
            stack.Children.RemoveAt(index);
            var root = new Border { UseLayoutRounding=true, SnapsToDevicePixels=true, Child=card };
            TextOptions.SetTextFormattingMode(root,TextFormattingMode.Display);
            try
            {
                foreach (int percent in new[] {100,125,150,175,200,225,250,300,350,400,125,100})
                {
                    double factor = percent/100d;
                    VisualTreeHelper.SetRootDpi(root,new DpiScale(factor,factor));
                    foreach (double w in new double[] {390,1244.8})
                    {
                        string label = skin+" "+percent+"% "+w;
                        root.InvalidateMeasure();
                        root.Measure(new Size(w,double.PositiveInfinity));
                        root.Arrange(new Rect(0,0,w,root.DesiredSize.Height));
                        root.UpdateLayout();
                        if (VisualTreeHelper.GetDpi(zip).DpiScaleX != factor)
                            throw new Exception(label+" unexpected DPI");
                        CheckFrame(root,zip,label);
                        CheckFrame(root,open,label);
                        RenderCard(root,zip,factor,label);
                        rendered++;
                    }
                }
            }
            finally
            {
                root.Child=null;
                stack.Children.Insert(index,card);
                await wait(60);
            }
        }
        Lab.Require(rendered==48,$"{rendered} card renders with all four edges, repeated DPI changes and both themes");
    }
}
#endif
