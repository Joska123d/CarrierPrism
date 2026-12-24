using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    Border? themeCover;
    ScaleTransform? themeScale;

    // Interpolating dark text to light text over a background that changes in
    // the opposite direction makes them indistinguishable midway. Reveal the
    // new palette spatially instead. Only this window is drawn, once, in RAM.
    bool BeginThemeTransition(FrameworkElement? source)
    {
        bool repeated=themeCover!=null;
        EndThemeTransition();
        if(repeated||source is not {IsVisible:true}||!ready||busy||closing||sheet.Active||!IsVisible||
            softwareOnly||preferences.Conserve||!Palette.Animate||!preferences.Animations||
            SystemParameters.HighContrast||!SystemParameters.ClientAreaAnimation||
            WindowState==WindowState.Minimized)return false;
        var scale=VisualTreeHelper.GetDpi(stage);
        double w=stage.ActualWidth,h=stage.ActualHeight;
        int width=(int)Math.Ceiling(w*scale.DpiScaleX),height=(int)Math.Ceiling(h*scale.DpiScaleY);
        if(width<=0||height<=0||(long)width*height>3_000_000||width>8192||height>8192)return false;
        try
        {
            var origin=source.TranslatePoint(new Point(source.ActualWidth/2,source.ActualHeight/2),stage);
            if(!double.IsFinite(origin.X)||!double.IsFinite(origin.Y))return false;
            var previous=new RenderTargetBitmap(width,height,scale.PixelsPerInchX,scale.PixelsPerInchY,PixelFormats.Pbgra32);
            previous.Render(stage);
            previous.Freeze();
            var cover=new Border{Background=new ImageBrush(previous){Stretch=Stretch.Fill},IsHitTestVisible=false,
                Focusable=false,ClipToBounds=true};
            var radius=new System.Windows.Vector(Math.Max(origin.X,w-origin.X),Math.Max(origin.Y,h-origin.Y));
            double r=Math.Sqrt(radius.X*radius.X+radius.Y*radius.Y)+2;
            var transform=new ScaleTransform(0,0,origin.X,origin.Y);
            var mask=new GeometryGroup{FillRule=FillRule.EvenOdd};
            mask.Children.Add(new RectangleGeometry(new Rect(0,0,w,h)));
            mask.Children.Add(new EllipseGeometry(origin,r,r){Transform=transform});
            cover.Clip=mask;
            Panel.SetZIndex(cover,100);
            stage.Children.Add(cover);
            themeCover=cover;themeScale=transform;
            return true;
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or NotSupportedException or
              System.Runtime.InteropServices.COMException or OutOfMemoryException)
        {
            EndThemeTransition();return false;
        }
    }

    void RevealTheme()
    {
        if(themeScale is not {} scale)return;
        Motion.To(scale,ScaleTransform.ScaleXProperty,1,245,0,soft:true);
        Motion.To(scale,ScaleTransform.ScaleYProperty,1,245,0,()=>{
            if(themeScale==scale)EndThemeTransition();
        },true);
    }

    void EndThemeTransition()
    {
        if(themeCover is not {} layer)return;
        themeCover=null;
        if(themeScale is {} scale)
        {
            themeScale=null;
            Motion.To(scale,ScaleTransform.ScaleXProperty,1,0);
            Motion.To(scale,ScaleTransform.ScaleYProperty,1,0);
        }
        stage.Children.Remove(layer);
        layer.Background=null;layer.Clip=null;
    }
}
