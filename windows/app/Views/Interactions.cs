using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Input;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// Accessible CheckBox semantics for a binary setting, with independent motion under WPF.
internal sealed class SlideSwitch:CheckBox
{
    TranslateTransform? offset;
    ScaleTransform? size;
    public SlideSwitch()
    {
        Style=Ui.Style("SlideSwitch");
        IsEnabledChanged+=(_,_)=>Move(false);
    }
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if(GetTemplateChild("Thumb") is not Border b)return;
        var group=new TransformGroup();
        size=new ScaleTransform();
        offset=new TranslateTransform();
        group.Children.Add(size);group.Children.Add(offset);
        b.RenderTransform=group;
        Move(false);
    }
    protected override void OnChecked(RoutedEventArgs e){base.OnChecked(e);Move(true);}
    protected override void OnUnchecked(RoutedEventArgs e){base.OnUnchecked(e);Move(true);}
    protected override void OnMouseEnter(MouseEventArgs e){base.OnMouseEnter(e);Move(true);}
    protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);Move(true);}
    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e){base.OnIsPressedChanged(e);Move(true);}
    void Move(bool animate)
    {
        if(offset==null||size==null)return;
        double to=IsChecked==true?20:0;
        double zoom=IsPressed?1.19:IsMouseOver?1.09:1;
        double old=offset.X,s=size.ScaleX;
        offset.BeginAnimation(TranslateTransform.XProperty,null);offset.X=to;
        size.BeginAnimation(ScaleTransform.ScaleXProperty,null);size.BeginAnimation(ScaleTransform.ScaleYProperty,null);
        size.ScaleX=size.ScaleY=zoom;
        if(!animate||!Palette.Animate||!IsVisible)return;
        static DoubleAnimation Fly(double a,double b,int ms)=>new(a,b,TimeSpan.FromMilliseconds(ms)){
            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
        if(Math.Abs(old-to)>.01)offset.BeginAnimation(TranslateTransform.XProperty,Fly(old,to,177));
        if(Math.Abs(s-zoom)>.01)
        {
            size.BeginAnimation(ScaleTransform.ScaleXProperty,Fly(s,zoom,115));
            size.BeginAnimation(ScaleTransform.ScaleYProperty,Fly(s,zoom,115));
        }
    }
}

internal sealed class Resonance : FrameworkElement
{
    public Resonance()
    {
        Width=144;Height=52;ClipToBounds=true;HorizontalAlignment=HorizontalAlignment.Right;
        VerticalAlignment=VerticalAlignment.Center;IsHitTestVisible=false;
        SetResourceReference(PatternProperty,"Accent");
    }
    public static readonly DependencyProperty PatternProperty=DependencyProperty.Register("Pattern",
        typeof(Brush),typeof(Resonance),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
    protected override void OnRender(DrawingContext dc)
    {
        if(SystemParameters.HighContrast||GetValue(PatternProperty) is not SolidColorBrush brush)return;
        double x=ActualWidth-11,y=ActualHeight/2;
        for(int i=1;i<=5;i++)
        {
            double r=i*18;
            dc.PushOpacity((6-i)*.024);
            dc.DrawEllipse(null,new Pen(brush,1.2),new Point(x,y),r,r);
            dc.Pop();
        }
    }
}
