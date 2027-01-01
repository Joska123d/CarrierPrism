using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Runtime.CompilerServices;

namespace CarrierSelector;

// One outline vocabulary drawn in device-independent units. No symbol font or network dependency.
public sealed class Vector:FrameworkElement
{
    static readonly Dictionary<string,string> Paths=new(StringComparer.Ordinal)
    {
        ["sim"]="M6 2.8 H14.6 L19.4 7.6 V19.2 Q19.4 21.3 17.3 21.3 H6.7 Q4.6 21.3 4.6 19.2 V4.9 Q4.6 2.8 6.7 2.8 Z M8.1 11.6 Q8.1 10.3 9.4 10.3 H14.6 Q15.9 10.3 15.9 11.6 V16.8 Q15.9 18 14.6 18 H9.4 Q8.1 18 8.1 16.8 Z M12 10.3 V18 M8.1 14.2 H15.9",
        ["calendar"]="M5 5 H19 Q21 5 21 7 V18 Q21 20 19 20 H5 Q3 20 3 18 V7 Q3 5 5 5 Z M3 9.5 H21 M7.5 3 V7 M16.5 3 V7 M8 14.5 L10.8 17.2 16.4 12.5",
        ["release"]="M14.4 3.3 A9 9 0 1 0 20.7 14.5 M12 16 V8.6 M8.7 11.9 L12 8.6 15.3 11.9 M19.2 2 V7.5 M16.45 4.75 H22",
        ["wizard"]="M12 2.4 Q13.2 10.8 21.6 12 Q13.2 13.2 12 21.6 Q10.8 13.2 2.4 12 Q10.8 10.8 12 2.4 Z M19 2 V7 M16.5 4.5 H21.5 M4 17.5 V21.5 M2 19.5 H6",
        ["download"]="M12 3.2 V15 M7.2 10.4 L12 15.2 16.8 10.4 M3.6 15.5 V18.5 Q3.6 20.6 5.7 20.6 H18.3 Q20.4 20.6 20.4 18.5 V15.5",
        ["cloud"]="M6.5 17.8 H6 A4.9 4.9 0 0 1 5.8 8 A6.4 6.4 0 0 1 18.2 9.4 A4.25 4.25 0 0 1 18.2 17.9 H17.5 M12 11 V21 M8.6 17.5 L12 21 15.4 17.5",
        ["storage"]="M20.5 6.3 A8.5 3.4 0 1 1 3.5 6.3 A8.5 3.4 0 1 1 20.5 6.3 Z M3.5 6.3 V17.6 A8.5 3.4 0 0 0 20.5 17.6 V6.3 M3.5 11.85 A8.5 3.4 0 0 0 20.5 11.85",
        ["restore"]="M3 10 A9 9 0 1 1 4.6 17.1 M3 4.1 V10 H8.8 M12.1 7.8 V12.4 L15.6 14.5",
        ["back"]="M20.5 12 H4 M10.4 5.6 L4 12 10.4 18.4",
        ["globe"]="M21.5 12 A9.5 9.5 0 1 1 2.5 12 A9.5 9.5 0 1 1 21.5 12 M2.6 12 H21.4 M12 2.5 C6.5 7.6 6.5 16.4 12 21.5 C17.5 16.4 17.5 7.6 12 2.5",
        ["book"]="M12 6 Q7.4 2.7 2 4.5 V18.6 Q7.1 16.9 12 20 Q16.9 16.9 22 18.6 V4.5 Q16.6 2.7 12 6 V20",
        ["journal"]="M8 5 H5.4 Q4 5 4 6.5 V19.5 Q4 21 5.5 21 H18.5 Q20 21 20 19.5 V6.5 Q20 5 18.5 5 H16 M8 4 Q8 2.7 9.4 2.7 H14.6 Q16 2.7 16 4 V6.8 H8 Z M8 11.5 H16 M8 16 H14",
        ["settings"]="M9.6 3.7 L10 2 H14 L14.5 4.2 L17 5.7 L19.2 5 L21.2 8.5 L19.5 10.1 V13.9 L21.2 15.5 L19.2 19 L17 18.3 L14.5 19.8 L14 22 H10 L9.5 19.8 L7 18.3 L4.8 19 L2.8 15.5 L4.5 13.9 V10.1 L2.8 8.5 L4.8 5 L7 5.7 L9.5 4.2 Z M15.35 12 A3.35 3.35 0 1 1 8.65 12 A3.35 3.35 0 1 1 15.35 12",
        ["pause"]="M21.5 12 A9.5 9.5 0 1 1 2.5 12 A9.5 9.5 0 1 1 21.5 12 M9.5 8.5 V15.5 M14.5 8.5 V15.5",
        ["lock"]="M6.5 10 H17.5 Q20 10 20 12.5 V18.5 Q20 21 17.5 21 H6.5 Q4 21 4 18.5 V12.5 Q4 10 6.5 10 M7.25 10 V7.5 A4.75 4.75 0 0 1 16.75 7.5 V10 M12 14 V17",
        ["question"]="M21.5 12 A9.5 9.5 0 1 1 2.5 12 A9.5 9.5 0 1 1 21.5 12 M9.1 9.3 C9.1 5.7 15.1 5.7 15.1 9.3 C15.1 11.6 12 11.4 12 13.9 M12 17 V17.1",
        ["info"]="M21.5 12 A9.5 9.5 0 1 1 2.5 12 A9.5 9.5 0 1 1 21.5 12 M12 11 V16.3 M12 7.5 V7.7",
        ["search"]="M17.3 10 A7.3 7.3 0 1 1 2.7 10 A7.3 7.3 0 1 1 17.3 10 M15.3 15.3 L21.5 21.5",
        ["star"]="M12 2.4 L14.9 8.55 21.7 9.42 16.73 13.99 18.02 20.65 12 17.4 5.98 20.65 7.27 13.99 2.3 9.42 9.1 8.55 Z",
        ["heart"]="M12 20.7 L4 13 Q-1 7 4.2 4.2 Q8 2.3 12 6.6 Q16 2.3 19.8 4.2 Q25 7 20 13 Z",
        ["queue"]="M3 5 H18 M3 10 H10 M3 15 H7 M21.5 15 A5.5 5.5 0 1 1 10.5 15 A5.5 5.5 0 1 1 21.5 15 M16 12.2 V15 L17.9 16.3",
        ["filter"]="M3 4.5 H21 V6.5 L14 13.4 V18.1 L10 20 V13.4 L3 6.5 Z",
        ["sliders"]="M3 6 H8 M12 6 H21 M3 12 H14 M18 12 H21 M3 18 H6 M10 18 H21 M12 6 A2 2 0 1 1 8 6 A2 2 0 1 1 12 6 M18 12 A2 2 0 1 1 14 12 A2 2 0 1 1 18 12 M10 18 A2 2 0 1 1 6 18 A2 2 0 1 1 10 18",
        ["swap"]="M3 8 H21 L16 3 M21 16 H3 L8 21",
        ["compare"]="M9 5 H4 Q2.5 5 2.5 6.5 V17.5 Q2.5 19 4 19 H9 Z M15 5 H20 Q21.5 5 21.5 6.5 V17.5 Q21.5 19 20 19 H15 Z M12 2 V22",
        ["arrow"]="M4 12 H20 M14 6 L20 12 14 18",
        ["up"]="M6.75 14.6 L12 9.2 17.25 14.6",
        ["down"]="M6.75 9.4 L12 14.8 17.25 9.4",
        ["chevron"]="M9.4 6.75 L14.8 12 9.4 17.25",
        ["check"]="M4.6 12.2 L9.2 16.8 19.6 6.5",
        ["verified"]="M21.5 12 A9.5 9.5 0 1 1 2.5 12 A9.5 9.5 0 1 1 21.5 12 M7.5 12 L10.7 15.2 16.8 9.1",
        ["shield"]="M12 2 L20 5 V11.5 Q19.8 18 12 22 Q4.2 18 4 11.5 V5 Z M8.1 11.8 L10.8 14.5 16.1 9.2",
        ["refresh"]="M3.3 9.6 A9 9 0 0 1 18.4 5.6 L20.7 8 M20.7 2.9 V8 H15.6 M20.7 14.4 A9 9 0 0 1 5.6 18.4 L3.3 16 M3.3 21.1 V16 H8.4",
        ["phoneCable"]="M8 1.6 H16 Q18 1.6 18 3.6 V15.3 Q18 17.3 16 17.3 H8 Q6 17.3 6 15.3 V3.6 Q6 1.6 8 1.6 Z M10.7 4.2 H13.3 M10 17.4 V19.6 H14 V17.4 M12 20 V22.5",
        ["phoneOK"]="M17.5 9 V4 Q17.5 2 15.5 2 H6.5 Q4.5 2 4.5 4 V20 Q4.5 22 6.5 22 H13 M9.6 4.7 H12.4 M12 15.1 L15.6 18.7 L22 12.1",
        ["esim"]="M6 4 H18 Q20 4 20 6 V18 Q20 20 18 20 H6 Q4 20 4 18 V6 Q4 4 6 4 Z M8.7 8.7 H15.3 V15.3 H8.7 Z M9 1.8 V4 M15 1.8 V4 M9 20 V22.2 M15 20 V22.2 M1.8 9 H4 M1.8 15 H4 M20 9 H22.2 M20 15 H22.2",
        ["freeSlot"]="M9 3 H7 Q5 3 5 5 V8 M5 12 V16 M5 19 Q5 21 7 21 H10 M14 21 H17 Q19 21 19 19 V16 M19 12 V8 L14 3 H13 M9 12 H15",
        ["tablet"]="M6 2 H18 Q20.5 2 20.5 4.5 V19.5 Q20.5 22 18 22 H6 Q3.5 22 3.5 19.5 V4.5 Q3.5 2 6 2 Z M9.5 19.2 H14.5",
        ["device"]="M7.9 1.8 H16.1 Q18.7 1.8 18.7 4.4 V19.6 Q18.7 22.2 16.1 22.2 H7.9 Q5.3 22.2 5.3 19.6 V4.4 Q5.3 1.8 7.9 1.8 Z M10.55 4.5 H13.45 M10.1 19.4 H13.9",
        ["more"]="M4 12 H4.15 M12 12 H12.15 M20 12 H20.15",
        ["close"]="M5 5 L19 19 M19 5 L5 19",
        ["winMin"]="M4.5 12 H19.5",
        ["winMax"]="M5 5 H19 V19 H5 Z",
        ["winBack"]="M4 8 H16 V20 H4 Z M8 8 V4 H20 V16 H16",
        ["winClose"]="M5 5 L19 19 M19 5 L5 19",
        ["warning"]="M10.3 4.1 Q12 .9 13.7 4.1 L22 18 Q23 20.6 20 20.6 H4 Q1 20.6 2 18 Z M12 9 V13.5 M12 17 V17.2",
        ["table"]="M3 4 H21 V20 H3 Z M3 9 H21 M3 14.5 H21 M10 9 V20",
        ["copy"]="M10 8 H18.8 Q21 8 21 10.2 V18.8 Q21 21 18.8 21 H10.2 Q8 21 8 18.8 V10.2 Q8 8 10.2 8 Z M15.6 5 Q15.6 3 13.5 3 H5.2 Q3 3 3 5.2 V13.5 Q3 15.6 5 15.6",
        ["plus"]="M12 4 V20 M4 12 H20",
        ["minus"]="M4 12 H20",
        ["remove"]="M3 6 H21 M8.7 6 L9.5 2.8 H14.5 L15.3 6 M5.4 6 L6.5 19 Q6.7 21 8.4 21 H15.6 Q17.3 21 17.5 19 L18.6 6 M10 10 V17 M14 10 V17",
        ["folder"]="M2 6 Q2 4 4 4 H9 L11.5 6.5 H20 Q22 6.5 22 8.5 V18 Q22 20 20 20 H4 Q2 20 2 18 Z M2 10 H22",
        ["package"]="M12 2 L21 6.8 V17.2 L12 22 3 17.2 V6.8 Z M3 6.8 L12 11.6 21 6.8 M12 11.6 V22 M7.5 4.4 L16.5 9.2",
        ["signal"]="M4 18 V20 M9 13 V20 M14 8 V20 M19 3 V20",
        ["wifi"]="M2.2 8 Q12 -0.5 21.8 8 M5.8 11.6 Q12 6.2 18.2 11.6 M9.2 15 Q12 12.7 14.8 15 M12 18.5 V18.75",
        ["external"]="M11 5 H5 Q3 5 3 7 V19 Q3 21 5 21 H17 Q19 21 19 19 V13 M14 3 H21 V10 M10 14 L21 3",
        ["devicepc"]="M4 3.8 H20 Q22 3.8 22 5.8 V15 Q22 17 20 17 H4 Q2 17 2 15 V5.8 Q2 3.8 4 3.8 Z M12 17 V20.5 M8 20.5 H16",
        ["keyboard"]="M4 5 H20 Q22 5 22 7 V17 Q22 19 20 19 H4 Q2 19 2 17 V7 Q2 5 4 5 Z M5.5 9h.2 M9.8 9h.2 M14 9h.2 M18.3 9h.2 M5.5 12.2h.2 M9.8 12.2h.2 M14 12.2h.2 M18.3 12.2h.2 M8.1 15.4h7.8",
        ["sun"]="M16.4 12 A4.4 4.4 0 1 1 7.6 12 A4.4 4.4 0 1 1 16.4 12 M12 2 V4.1 M12 19.9 V22 M2 12 H4.1 M19.9 12 H22 M4.9 4.9 L6.3 6.3 M17.7 17.7 L19.1 19.1 M4.9 19.1 L6.3 17.7 M17.7 6.3 L19.1 4.9",
        ["moon"]="M20.6 15.4 A9.3 9.3 0 0 1 8.6 3.4 A9.3 9.3 0 1 0 20.6 15.4 Z",
        ["unlink"]="M7.9 10.1 L4.2 13.8 A4.25 4.25 0 0 0 10.2 19.8 L13.9 16.1 M10.1 7.9 L13.8 4.2 A4.25 4.25 0 0 1 19.8 10.2 L16.1 13.9 M3.1 7 H6.8 V3.3 M20.9 17 H17.2 V20.7",
        ["link"]="M8 12 L12 8 M12 16 L16 12 M8 9 L5 12 Q-.4 17 4.2 20 Q7.2 22.3 11 19 L14 16 M10 8 L13 5 Q16.8 1.7 19.8 4 Q24.4 7 19 12 L16 15",
        ["menu"]="M3 5 H21 M3 12 H21 M3 19 H21",
        ["bolt"]="M13 2 L4 13 H11 L10.6 22 20 10.7 H13 Z",
        ["pin"]="M6 3 H18 L16 6 V11 L20 15 H4 L8 11 V6 Z M12 15 V22",
        ["sort"]="M6.3 3 V20 M2.2 7.2 L6.3 3 10.5 7.2 M17.7 21 V4 M13.5 16.8 L17.7 21 21.8 16.8"
    };
    static readonly Dictionary<string,Geometry> icons=Paths.ToDictionary(x=>x.Key,x=>{var g=Geometry.Parse(x.Value);g.Freeze();return g;});
    public static readonly DependencyProperty SymbolProperty=DependencyProperty.Register(nameof(Symbol),typeof(string),typeof(Vector),new FrameworkPropertyMetadata("info",FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty=Control.ForegroundProperty.AddOwner(typeof(Vector),new FrameworkPropertyMetadata(Brushes.Black,FrameworkPropertyMetadataOptions.Inherits|FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FilledProperty=DependencyProperty.Register(nameof(Filled),typeof(bool),typeof(Vector),new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty WeightProperty=DependencyProperty.Register(nameof(Weight),typeof(double),typeof(Vector),
        new FrameworkPropertyMetadata(1.8d,FrameworkPropertyMetadataOptions.AffectsRender),
        value=>value is double width&&width>0&&double.IsFinite(width));
    public string Symbol { get=>(string)GetValue(SymbolProperty);set=>SetValue(SymbolProperty,value); }
    public Brush Foreground {get=>(Brush)GetValue(ForegroundProperty);set=>SetValue(ForegroundProperty,value);}
    public bool Filled {get=>(bool)GetValue(FilledProperty);set=>SetValue(FilledProperty,value);}
    public double Weight {get=>(double)GetValue(WeightProperty);set=>SetValue(WeightProperty,value);}
    // Recycled catalogue rows share frozen brushes. Cache the common pens
    // with the brush, never retaining obsolete palettes or animated colours.
    static readonly ConditionalWeakTable<Brush,Dictionary<double,Pen>> pens=new();
    static Pen Outline(Brush ink,double width)
    {
        static Pen Create(Brush brush,double thickness)=>new(brush,thickness)
        {
            StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round
        };
        if(!ink.IsFrozen)return Create(ink,width);
        var set=pens.GetValue(ink,static _=>new());
        lock(set)
        {
            if(set.TryGetValue(width,out var cached))return cached;
            var pen=Create(ink,width);
            pen.Freeze();
            if(set.Count<12)set.Add(width,pen);
            return pen;
        }
    }
    protected override void OnDpiChanged(DpiScale oldDpi,DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi,newDpi);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(!icons.TryGetValue(Symbol??"",out var shape))return;
        double size=Math.Min(ActualWidth,ActualHeight);
        if(size<=0||Foreground is not {} ink)return;
        var width=Symbol switch{"more"=>3.7,"signal"=>3.1,_=>Weight};
        // The small 12–16 DIP outlines should not dissolve into a fraction
        // of a pixel at 100%. Keep the native window glyph weights intact.
        if(width==1.8&&size<17)
            width=Math.Max(width,Math.Min(2.4,1.25*24/(size*VisualTreeHelper.GetDpi(this).DpiScaleX)));
        var transform=new MatrixTransform(size/24,0,0,size/24,(ActualWidth-size)/2,(ActualHeight-size)/2);
        transform.Freeze();
        dc.PushTransform(transform);
        dc.DrawGeometry(Filled?ink:null,Outline(ink,width),shape);
        dc.Pop();
    }
}
