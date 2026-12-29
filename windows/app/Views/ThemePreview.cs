using System.Windows;
using System.Windows.Media;

namespace CarrierSelector;

// One scene across the split. Each preview is a single, decorative element.
internal sealed class ThemePreview(string scheme) : FrameworkElement
{
    static SolidColorBrush ColorAt(uint rgb)
    {
        var b=new SolidColorBrush(Color.FromRgb((byte)((rgb>>16)&255),(byte)((rgb>>8)&255),(byte)(rgb&255)));
        b.Freeze();
        return b;
    }

    sealed record Swatches(Brush Canvas,Brush Rail,Brush Card,Brush Text,Brush Accent);
    static readonly Swatches day=new(ColorAt(0xE2E9F8),ColorAt(0xF7F9FE),Brushes.White,ColorAt(0xB6C5DE),ColorAt(0x4065E3));
    static readonly Swatches night=new(ColorAt(0x101624),ColorAt(0x1C2637),ColorAt(0x29354C),ColorAt(0x61718C),ColorAt(0x8FAAFF));

    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<32||h<32)return;
        var bounds=new Rect(0,0,w,h);
        double gap=Math.Min(8,Math.Min(w*.055,h*.1)),rail=Math.Clamp(w*.24,13,72);
        void Paint(Swatches p)
        {
            dc.DrawRectangle(p.Canvas,null,bounds);
            dc.DrawRectangle(p.Rail,null,new Rect(0,0,rail,h));
            void Bar(Brush b,double x,double y,double width,double height,double r=2)
                =>dc.DrawRoundedRectangle(b,null,new Rect(x,y,Math.Max(width,0),height),r,r);
            for(int i=0;i<4;i++)
                Bar(i==1?p.Accent:p.Text,gap*.75,h*(.18+i*.19),rail-1.5*gap,h*(i==1?.09:.055));
            double x=rail+gap,body=w-rail-gap*2;
            Bar(p.Text,x,h*.14,body*.53,h*.065);
            for(int i=0;i<2;i++)
            {
                double y=h*(.30+i*.31);
                Bar(p.Card,x,y,body,h*.245,4);
                Bar(i==0?p.Accent:p.Text,x+gap,y+h*.09,body*.42,h*.062);
                if(body>44)Bar(p.Text,x+body-gap-10,y+h*.085,10,h*.075,4);
            }
        }
        dc.PushClip(new RectangleGeometry(bounds,8,8));
        Paint(scheme=="dark"?night:day);
        if(scheme=="system")
        {
            var split=new StreamGeometry();
            using(var g=split.Open())
            {
                g.BeginFigure(new Point(w*.59,0),true,true);
                g.LineTo(new Point(w,0),true,false);
                g.LineTo(new Point(w,h),true,false);
                g.LineTo(new Point(w*.41,h),true,false);
            }
            dc.PushClip(split);
            Paint(night);
            dc.Pop();
        }
        dc.Pop();
    }
}
