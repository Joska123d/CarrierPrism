#if QA
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    [DllImport("user32.dll")] static extern bool GetKeyboardState([Out] byte[] states);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] states);

    // Route events only to our WPF controls on a private test desktop. No
    // SendInput. The transient Control modifier belongs only to this UI thread.
    static void Press(UIElement target, Key key, bool ctrl=false)
    {
        byte[] keep=new byte[256];
        if(!GetKeyboardState(keep))throw new InvalidOperationException("thread");
        try
        {
            var state=new byte[256];
            if(ctrl)state[0x11]=state[0xA2]=0x80;
            if(!SetKeyboardState(state))throw new InvalidOperationException("modifiers");
            var k=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(target)!,Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            target.RaiseEvent(k);
        }
        finally{SetKeyboardState(keep);}
    }

    async Task SheetFocus(Func<int,Task> wait,Func<string,double,Task> shot,
                         Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Activate();int steps=0,clipped=0;double worst=double.MaxValue;
        foreach(var (w,h) in new[]{(430,455),(500,675),(890,725)})
        {
            resize(w,h);theme(w==500?"dark":"light",false,w==430);await wait(140);
            var cells=new List<Control>();
            var stack=Ui.Stack();
            for(int i=1;i<=12;i++)
            {
                stack.Put(Ui.Body("Параметр "+i).Pad(0,14,0,6));
                Control control;
                if(i%3==0)
                {
                    var item=Picker("Выбор "+i);item.ItemsSource=new[]{"Сотовая сеть","Wi-Fi"};
                    item.SelectedIndex=0;
                    control=item;
                }
                else if(i%3==1)control=Ui.Btn("Сравнить");
                else control=new TextBox{Text="Профиль "+i,MinHeight=36};
                stack.Put(control);
                cells.Add(control);
            }
            var back=Ui.Btn("Закрыть",sheet.Dismiss);
            sheet.ShowContent("Проверка полей",stack,[back],focus:back,
                    note:Ui.Body("Результат остаётся доступен при прокрутке."));
            await wait(170);
            var port=Ui.Parent<ScrollViewer>(cells.First())!;
            Lab.Require(port.ScrollableHeight>0&&port.VerticalOffset<=1,"long modal starts at the top");
            var offsets=new List<double>();
            void Track(object sender,ScrollChangedEventArgs e)
            {
                if(e.OriginalSource==port&&Math.Abs(e.VerticalChange)>.5)offsets.Add(e.VerticalChange);
            }
            port.ScrollChanged+=Track;
            foreach(var item in cells.Concat(cells.AsEnumerable().Reverse().Skip(1)))
            {
                offsets.Clear();
                Rect Field()=>item.TransformToAncestor(stage).TransformBounds(new Rect(item.RenderSize));
                var bounds=AtStage(port);var start=Field();
                bool inView=start.Top-bounds.Top>9&&bounds.Bottom-start.Bottom>9;
                if(!item.Focus())throw new InvalidOperationException("test field refused keyboard focus");
                await wait(58);
                sheet.UpdateLayout();
                var area=AtStage(port);var box=Field();
                if(box.IsEmpty||AtStage(item).IsEmpty||!item.IsKeyboardFocusWithin)
                    throw new InvalidOperationException("field not visible while focused");
                double gap=Math.Min(box.Top-area.Top,area.Bottom-box.Bottom);
                if(inView&&offsets.Count!=0||offsets.Any(n=>n>0)&&offsets.Any(n=>n<0))
                    throw new InvalidOperationException("focus bounced or moved an already visible field");
                if(gap<5)clipped++;
                worst=Math.Min(gap,worst);
                if(w==500&&steps==31)await shot("dialog-focus",1);
                steps++;
            }
            port.ScrollChanged-=Track;
            double offset=port.VerticalOffset;
            back.Focus();await wait(88);
            Lab.Require(Math.Abs(port.VerticalOffset-offset)<=1,"footer does not move the focused list");
            sheet.Dismiss();await wait(85);

            var inner=Ui.Stack();
            for(int i=1;i<=12;i++)inner.Put(Ui.Btn("Выбор "+i).Pad(0,5));
            var scroll=Ui.Scroll(inner);scroll.Height=125;
            var outer=Ui.Stack(scroll,new Border{Height=880});
            sheet.ShowContent("Список",outer,[back=Ui.Btn("Готово",sheet.Dismiss)],focus:back);
            await wait(144);
            var view=Ui.Parent<ScrollViewer>(outer)!;
            var nested=(Control)inner.Children[10];nested.Focus();
            await wait(165);
            Lab.Require(scroll.VerticalOffset>0&&view.VerticalOffset<1&&nested.IsKeyboardFocusWithin,
                "nested control only scrolls its nearest container");
            sheet.Dismiss();await wait(75);
        }
        Lab.Require(clipped==0&&steps==69,$"keyboard margins {steps} steps, tight {clipped}, minimum {worst:F1}");
    }

    async Task KeyboardChecks(Func<int,Task> pause,Func<string,double,Task> shot)
    {
        Activate();
        await pause(120);
        for(int i=0;i<8;i++)
        {
            Press(this, Key.D1+i,true);await pause(115);
            Lab.Require(current==(Section)i,"Ctrl + "+(i+1)+" opens "+current);
        }
        Press(this,Key.J,true); await pause(190);
        Lab.Require(current==Section.Journal,"Ctrl + J");
        Press(this,Key.F,true);
        Lab.Require(findLog.IsKeyboardFocused,"journal search focus");
        findLog.Text="тест";
        Press(findLog,Key.Escape);
        Lab.Require(findLog.Text=="","clear search via Escape");
        Press(this,Key.D2,true);await pause(120);
        Press(this,Key.F,true);
        Lab.Require(downloads.QueryBox.IsKeyboardFocused,"catalog search focus");
        downloads.QueryBox.Text="Vodafone_es";await pause(195);
        Lab.Require(downloads.List.Items.Count==1,"one result");
        Lab.Require(downloads.QueryBox.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)),"keyboard traversal");
        Lab.Require(Keyboard.FocusedElement is UIElement { IsVisible:true } u && !ReferenceEquals(u,downloads.QueryBox),"next tab target visible");
        downloads.List.SelectedIndex=0;
        var item=(ListBoxItem)downloads.List.ItemContainerGenerator.ContainerFromIndex(0);
        Lab.Require(item.Focus(),"row focus");
        Press(item,Key.Space);await pause(80);
        Lab.Require(downloads.Selected is {Marked:true},"mark with Space");
        Press(item,Key.Space);await pause(85);
        Lab.Require(downloads.Selected is {Marked:false},"unmark with Space");
        Press(item,Key.Enter);await pause(165);
        Lab.Require(sheet.Active && sheet.IsKeyboardFocusWithin,"Enter opens details and moves focus");
        Press(sheet,Key.J,true);
        Lab.Require(sheet.Active && current==Section.Downloads,"no background hotkeys while details are open");
        Press(sheet,Key.Escape);await pause(130);
        Lab.Require(!sheet.Active && downloads.List.IsKeyboardFocusWithin,"Escape dismisses sheet and restores focus");
        await shot("selection",1);
        Width=550;await pause(210);
        Press(this,Key.F6);await pause(130);
        Lab.Require(drawer&&rail.IsKeyboardFocusWithin,"F6 opens narrow navigation");
        Press(this,Key.Escape);await pause(90);
        Lab.Require(!drawer&&railToggle.IsKeyboardFocused,"Escape returns to menu control");
        Width=1280;await pause(145);
        Press(this,Key.G,true);await pause(130);
        Lab.Require(current==Section.Library,"Ctrl+G opens profile guide");
        Press(this,Key.F,true);await pause(70);
        Lab.Require(bookQuery.IsKeyboardFocused,"Ctrl+F focuses guide search");
        Press(this,Key.D1,true);await pause(100);
        Press(this,Key.F5);
        await pause(170);
        Lab.Require(!busy&&Connected&&profiles.Model.Total==681,"F5 refresh");
    }
}
#endif
