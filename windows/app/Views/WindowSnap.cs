using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CarrierSelector;

// Only this caption button is handed back to Windows 11 for its native Snap menu.
// Keep the original WPF hit testing for borders, title-bar drag, minimize and close.
internal sealed partial class ShellWindow
{
    const int HitTest=0x84, MaxButton=9, NcMove=0xa0, NcPress=0xa1, NcRelease=0xa2, NcDouble=0xa3;
    bool pressedMax,hoverMax;
    HwndSource? windowSource;
    void EnableSnapLayouts()
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        if(PresentationSource.FromVisual(this) is not HwndSource src)return;
        windowSource=src;
        src.AddHook(ChromeHit);
        Closed+=(_,_)=>{if(!src.IsDisposed)src.RemoveHook(ChromeHit);windowSource=null;};
    }
    void ResetCaption()
    {
        pressedMax=false;
        if(!hoverMax)return;
        hoverMax=false;windowMax.NonClientHover(false);
    }
    bool InsideMax(nint raw)
    {
        if(!windowMax.IsVisible||!windowMax.IsEnabled||PresentationSource.FromVisual(windowMax)==null)return false;
        int x=unchecked((short)(long)raw),y=unchecked((short)((long)raw>>16));
        var point=windowMax.PointFromScreen(new Point(x,y));
        return point.X>=0&&point.X<windowMax.ActualWidth&&point.Y>=(WindowState==WindowState.Maximized?0:5)&&point.Y<windowMax.ActualHeight;
    }
    nint ChromeHit(nint hwnd,int message,nint param,nint raw,ref bool handled)
    {
        if(closed||closing||windowMax==null)return 0;
        switch(message)
        {
            case HitTest:
                if(InsideMax(raw)){handled=true;return MaxButton;}
                if(hoverMax)ResetCaption();
                break;
            case NcMove:
                if(param==MaxButton&&windowMax.IsEnabled)
                {
                    if(!hoverMax){hoverMax=true;windowMax.NonClientHover(true);}
                }
                else ResetCaption();
                break;
            case NcPress:
            case NcDouble:
                if(param==MaxButton&&InsideMax(raw)){pressedMax=true;handled=true;}
                break;
            case NcRelease:
                if(pressedMax&&param==MaxButton)
                {
                    handled=true;
                    bool toggle=InsideMax(raw);
                    ResetCaption();
                    if(toggle)Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>
                    {
                        if(!closed&&!closing&&windowMax.IsEnabled)ToggleWindow();
                    });
                }
                else pressedMax=false;
                break;
            case 0x0200: // WM_MOUSEMOVE
            case 0x02a2: // WM_NCMOUSELEAVE
            case 0x001f: // WM_CANCELMODE
            case 0x0008: // WM_KILLFOCUS
                if(hoverMax||pressedMax)ResetCaption();
                break;
        }
        return 0;
    }
}
