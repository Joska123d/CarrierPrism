using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One accessible in-window surface owns a decision at a time. An obsolete decision
// cannot be reused by an operation on a different set of SIMs.
internal sealed class Sheet:Grid
{
    readonly Grid underneath;
    readonly Border face;
    readonly TextBlock heading;
    readonly Border main;
    readonly WrapPanel footer;
    readonly Grid client;
    readonly ScrollViewer viewport;
    readonly Border accent;
    IInputElement? prior;
    Action? closed;
    long generation;
    public bool Active=>Visibility==Visibility.Visible;
    public string Title=>heading.Text;
    public bool Critical {get;private set;}
    public Sheet(Grid root)
    {
        underneath=root;
        Visibility=Visibility.Collapsed;
        Background=new SolidColorBrush(Color.FromArgb(95,10,17,36));
        KeyboardNavigation.SetTabNavigation(this,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(this,KeyboardNavigationMode.Cycle);
        IsManipulationEnabled=false;
        client=Rows(0,-1,0);
        face=Card(client,0,"Surface",20,"Frame").Center();
        face.MaxWidth=640;
        // Shadow lives behind the sheet so it cannot rasterize or blur its text.
        var shadow=new Border{CornerRadius=new CornerRadius(20),Background=Brushes.Black,IsHitTestVisible=false,
            Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Color.FromRgb(10,18,40),Opacity=.28,ShadowDepth=7,BlurRadius=36}}.Center();
        shadow.SetBinding(WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=face});
        shadow.SetBinding(HeightProperty,new System.Windows.Data.Binding("ActualHeight"){Source=face});
        shadow.Margin=new Thickness(5);shadow.Opacity=.26;
        this.Put(shadow);
        this.Put(face);
        var header=client.Put(Cols(0,-1,0).Pad(24,22,18,17));
        accent=header.Put(Box("info").Pad(0,0,14));
        heading=header.Put(Text("",21,"Ink",true,true),1);
        header.Put(Icon("close","Закрыть",Dismiss),2);
        main=new Border{Margin=new Thickness(25,2,14,12)};
        viewport=client.Put(Scroll(main,true),0,1);
        var bottom=client.Put(Rows(0,0),0,2);
        bottom.Put(Divider());
        footer=bottom.Put(new WrapPanel().Pad(18,10,18,16),0,1);
        footer.HorizontalAlignment=HorizontalAlignment.Right;
        SizeChanged+=(_,_)=>Resize();
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Dismiss();}};
    }
    void Resize()
    {
        face.MaxHeight=Math.Max(215,ActualHeight-44);
        face.MaxWidth=Math.Max(300,ActualWidth-40);
    }
    public void ShowContent(string title,UIElement content,IEnumerable<ActionButton> buttons,string icon="info",
                            double width=570,Action? cancel=null,bool critical=false,ActionButton? focus=null)
    {
        if(Active)Dismiss();
        generation++;
        var version=generation;
        closed=cancel;
        Critical=critical;
        prior=Keyboard.FocusedElement;
        underneath.IsEnabled=false;
        heading.Text=title;
        this.NameAs(title);
        accent.Child=Glyph(icon,20,critical?"Warning":"Accent").Center();
        accent.Paint(Border.BackgroundProperty,critical?"WarningTint":"Tint");
        main.Child=content;
        footer.Children.Clear();
        foreach(var b in buttons)
        {
            b.Margin=new Thickness(footer.Children.Count>0?9:0,6,0,0);
            footer.Children.Add(b);
        }
        face.Width=width;
        this.Show(true);
        Resize();Motion.Fade(this,false,true,130);Motion.Fade(face,true,true,180);
        viewport.ScrollToTop();
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>
        {
            if(version!=generation||!Active)return;
            if(focus!=null&&focus.IsEnabled)focus.Focus();
            else footer.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        });
    }
    public void Hide(bool cancelled=false)
    {
        if(!Active)return;
        generation++;
        this.Show(false);
        var action=closed;closed=null;
        main.Child=null;footer.Children.Clear();
        underneath.IsEnabled=true;
        if(prior is UIElement e && e.IsVisible && e.IsEnabled)e.Focus();
        prior=null;
        Critical=false;
        if(cancelled)action?.Invoke();
    }
    public void Dismiss()=>Hide(true);
#if QA
    internal void ChooseForLab()
    {
        if(!Active||footer.Children[^1] is not ActionButton b||!b.IsEnabled)throw new InvalidOperationException("No action");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
    }
#endif

    public void Explain(string title,string text,string icon="info")
    {
        var close=Btn("Понятно",Dismiss,style:"Primary");
        ShowContent(title,Body(text,14,"Secondary"),[close],icon,540,focus:close);
    }
    public Task<bool> Decide(string title,UIElement content,string positive,bool danger=false,
                             string icon="shield",double width=590,bool critical=false)
    {
        var source=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var no=Btn("Отмена",Dismiss);
        var yes=Btn(positive,()=>{Hide();source.TrySetResult(true);},style:danger?"AlertButton":"Primary");
        ShowContent(title,content,[no,yes],icon,width,()=>source.TrySetResult(false),critical,no);
        return source.Task;
    }
}
