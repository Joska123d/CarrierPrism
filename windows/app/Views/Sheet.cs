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
    readonly Grid header;
    readonly TextBlock heading;
    readonly Border main;
    readonly WrapPanel footer;
    readonly Border footerNote;
    TextBox? search;
    readonly Grid client;
    readonly ScrollViewer viewport;
    readonly Border accent;
    IInputElement? prior;
    Action? closed;
    ScrollChangedEventHandler? decisionScroll;
    long generation;
    public bool Active {get;private set;}
    internal bool Owns(UIElement content)=>Active&&IsEnabled&&ReferenceEquals(main.Child,content);
    internal bool OwnsCommand(ActionButton button)=>Active&&IsEnabled&&footer.Children.Contains(button);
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
        header=client.Put(Cols(0,-1,0).Pad(24,22,18,17));
        accent=header.Put(Box("info").Pad(0,0,14));
        heading=header.Put(Text("",21,"Ink",true,true),1);
        header.Put(Icon("close","Закрыть",Dismiss),2);
        main=new Border{Margin=new Thickness(25,2,14,12)};
        viewport=client.Put(Scroll(main,true),0,1);
        var bottom=client.Put(Rows(0,0,0),0,2);
        bottom.Put(Divider());
        footerNote=bottom.Put(new Border{Margin=new Thickness(25,11,19,0)},0,1);
        footer=bottom.Put(new WrapPanel().Pad(18,10,18,16),0,2);
        footer.HorizontalAlignment=HorizontalAlignment.Right;
        SizeChanged+=(_,_)=>Resize();
        main.GotKeyboardFocus+=RevealFocus;
        PreviewKeyDown+=PageFromFooter;
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control&&search is {IsVisible:true})
            {
                e.Handled=true;
                search.BringIntoView();search.Focus();search.SelectAll();return;
            }
            if(e.Key!=Key.Escape)return;
            e.Handled=true;
            if(Keyboard.FocusedElement is DependencyObject focus&&Ui.Parent<ComboBox>(focus) is {IsDropDownOpen:true} picker)
            {picker.IsDropDownOpen=false;return;}
            if(search is {IsKeyboardFocusWithin:true,Text.Length:>0}){search.Clear();return;}
            Dismiss();
        };
    }
    // Leave room for the focus outline between a control and either fixed
    // edge of a dialog. Keep WPF's normal scroll routing, including nested
    // scrollers, text selection and explicit requests for sub-regions.
    void RevealFocus(object sender,KeyboardFocusChangedEventArgs e)
    {
        const double margin=8;
        if(!Active||e.NewFocus is not Control item||
           item is not (System.Windows.Controls.Primitives.ButtonBase or ComboBox or TextBox)||
           !item.IsVisible||item.ActualHeight<=0||viewport.ScrollableHeight<=0||
           viewport.ViewportHeight<item.ActualHeight+2*margin||Ui.Parent<ScrollViewer>(item)!=viewport||
           Mouse.LeftButton==MouseButtonState.Pressed||item is ComboBox {IsDropDownOpen:true})return;
        if(SmoothScroll.Running(viewport))SmoothScroll.Cancel(viewport);
        item.BringIntoView(new Rect(0,-margin,item.ActualWidth,item.ActualHeight+2*margin));
    }

    // Buttons sit outside the scrolling content. Keep keyboard focus on the
    // decision while allowing the entire explanation to be read.
    void PageFromFooter(object sender,KeyEventArgs e)
    {
        if(!Active||e.Handled||Keyboard.Modifiers!=ModifierKeys.None||viewport.ScrollableHeight<=0||
            e.Key is not (Key.PageUp or Key.PageDown or Key.Home or Key.End))return;
        if(e.OriginalSource is not DependencyObject source||Ui.Parent<Control>(source) is not Button||
            Ui.Parent<ScrollViewer>(source)!=null)return;
        e.Handled=true;
        SmoothScroll.Cancel(viewport);
        switch(e.Key)
        {
            case Key.PageUp:viewport.PageUp();break;
            case Key.PageDown:viewport.PageDown();break;
            case Key.Home:viewport.ScrollToTop();break;
            case Key.End:viewport.ScrollToBottom();break;
        }
    }

    void Resize()
    {
        bool compact=ActualHeight<520;
        face.MaxHeight=Math.Max(215,ActualHeight-(compact?24:44));
        face.MaxWidth=Math.Max(300,ActualWidth-40);
        header.Margin=compact?new Thickness(24,12,18,10):new Thickness(24,22,18,17);
        footer.Margin=new Thickness(18,footerNote.Child==null?10:2,18,compact?10:16);
        footerNote.Margin=new Thickness(25,compact?7:11,19,0);
    }
    public void ShowContent(string title,UIElement content,IEnumerable<ActionButton> buttons,string icon="info",
                            double width=570,Action? cancel=null,bool critical=false,ActionButton? focus=null,
                            TextBox? query=null,UIElement? note=null,double height=double.NaN)
    {
        if(Active)Hide(true);
        // Closing visuals are inert. A subsequent dialog can replace them
        // synchronously without reviving the old action or losing focus.
        Active=true;
        IsEnabled=true;IsHitTestVisible=true;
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
        search=query;
        footerNote.Child=note;
        footerNote.Show(note!=null);
        footer.Children.Clear();
        foreach(var b in buttons)
        {
            b.Retired=false;
            b.Margin=new Thickness(footer.Children.Count>0?9:0,6,0,0);
            footer.Children.Add(b);
        }
        face.Width=width;
        // Paged results can keep a stable viewport even on a short final
        // page. Resize() always caps it to the available window height.
        face.Height=height;
        this.Show(true);
        Resize();Motion.Fade(this,false,true,155);Motion.Fade(face,true,false,195);
        SmoothScroll.Cancel(viewport);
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
        var version=++generation;
        Active=false;
        if(decisionScroll!=null){viewport.ScrollChanged-=decisionScroll;decisionScroll=null;}
        foreach(ActionButton button in footer.Children)button.Retired=true;
        SmoothScroll.Cancel(viewport);
        bool fade=Palette.Animate&&IsVisible&&!Critical;
        var action=closed;closed=null;
        Critical=false;
        // An inert backdrop catches a second click until it has faded away.
        IsHitTestVisible=fade;IsEnabled=false;
        underneath.IsEnabled=true;
        var restore=prior;prior=null;
        if(restore is UIElement e&&e.IsVisible&&e.IsEnabled)e.Focus();
        void Detach()
        {
            if(version!=generation||Active)return;
            this.Show(false);
            IsHitTestVisible=false;
            main.Child=null;footer.Children.Clear();footerNote.Child=null;search=null;
        }
        // Never defer cancellation, validation or the result of a decision.
        // Sensitive confirmations are removed from the visual tree immediately.
        Motion.To(this,OpacityProperty,0,fade?115:0,finished:Detach);
        if(cancelled)action?.Invoke();
    }
    // Owned tabs share a single sheet so that the original focus, search
    // and close semantics are not replaced with a second modal dialog.
    internal void ChangePage(UIElement owner,string title,string symbol)
    {
        if(Critical||!Owns(owner))return;
        heading.Text=title;
        this.NameAs(title);
        accent.Child=Glyph(symbol,20,"Accent").Center();
        SmoothScroll.Cancel(viewport);
        viewport.ScrollToTop();
    }
    public void Dismiss()=>Hide(true);
#if QA
    internal void TrackLabContent(List<WeakReference> bodies,List<WeakReference> actions)
    {
        if(!Active||main.Child==null||footer.Children.Count==0)
            throw new InvalidOperationException("No visible detail content");
        bodies.Add(new WeakReference(main.Child));
        foreach(UIElement item in footer.Children)actions.Add(new WeakReference(item));
    }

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
                             string icon="shield",double width=590,bool critical=false,UIElement? pinned=null)
    {
        var source=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var no=Btn("Отмена",Dismiss);
        var yes=Btn(positive,style:danger?"AlertButton":"Primary");
        yes.Click+=(_,_)=>{
            if(yes.Retired||!yes.IsEnabled||!OwnsCommand(yes)||!Owns(content))return;
            Hide();source.TrySetResult(true);
        };
        ScrollChangedEventHandler? listener=null;
        if(pinned!=null)
        {
            var more=Text(Locale.Choose("↓ Ниже есть подробности","↓ More details below"),12,"Secondary",true,true);
            more.Name="DecisionMore";
            more.Visibility=Visibility.Collapsed;
            void UpdateScroll(object? sender,ScrollChangedEventArgs args)
            {
                if(!Owns(content)||args.OriginalSource!=viewport)return;
                more.Visibility=viewport.ScrollableHeight<=1?Visibility.Collapsed:
                    viewport.ScrollableHeight-viewport.VerticalOffset>1?Visibility.Visible:Visibility.Hidden;
            }
            listener=UpdateScroll;
            pinned=Stack(more,pinned);
        }
        ShowContent(title,content,[no,yes],icon,width,()=>source.TrySetResult(false),critical,no,note:pinned);
        if(listener!=null)
        {
            decisionScroll=listener;
            viewport.ScrollChanged+=listener;
        }
        return source.Task;
    }
}
