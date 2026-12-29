using System.Windows;
using System.Windows.Media;

namespace CarrierSelector;

// One immutable vector image per theme, in relative units. It is shared
// by the line selector across refreshes and never starts a render timer.
internal static class SignalArt
{
    internal static DrawingBrush Lines(bool night)
    {
        const double w=960,h=210;
        Color Tone(string light,string dark)=>(Color)ColorConverter.ConvertFromString("#"+(night?dark:light));
        var art=new DrawingGroup();
        using(var dc=art.Open())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0,0,w,h)));
            var basePaint=new LinearGradientBrush(new GradientStopCollection {
                new(Tone("FFFFFF","1C2232"),0),
                new(Tone("F8FAFF","1C253B"),.5),
                new(Tone("EBF1FF","243355"),1)
            },0);
            dc.DrawRectangle(basePaint,null,new Rect(0,0,w,h));
            var halo=new RadialGradientBrush(Tone("3FA7E9FF","2342DDF7"),Tone("00AEE5FF","001FC0EF"));
            dc.DrawEllipse(halo,null,new Point(.85*w,h*.03),w*.26,h*.65);
            var pen=new Pen(new LinearGradientBrush(Tone("00425BE2","006585FF"),Tone("2E4163D8","305790F9"),0),1.1);
            // The broad arcs sit on the unlabelled side. Text and controls
            // are drawn after the artwork, in the normal WPF visual tree.
            for(int i=0;i<10;i++)
            {
                double d=i/9d;
                var path=new StreamGeometry();
                using(var g=path.Open())
                {
                    g.BeginFigure(new Point(310,112+17*d),false,false);
                    g.BezierTo(new Point(630,-65+105*d),new Point(675,225-137*d),new Point(1010,-160+170*d),true,true);
                }
                dc.DrawGeometry(null,pen,path);
            }
            dc.Pop();
        }
        var brush=new DrawingBrush(art){Stretch=Stretch.Fill};
        brush.Freeze();
        return brush;
    }
}
