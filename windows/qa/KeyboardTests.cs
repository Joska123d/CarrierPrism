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
    async Task KeyboardChecks(Func<int,Task> pause,Func<string,double,Task> shot)
    {
        void Press(UIElement target, Key key, bool ctrl=false)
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
