using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CarrierSelector;

// Only this caption button is handed back to Windows 11 for its native Snap menu.
// Keep the original WPF hit testing for borders, title-bar drag, minimize and close.
internal sealed partial class ShellWindow
{
    const int HitTest=0x84, MaxButton=9, NcMove=0xa0, NcPress=0xa1, NcRelease=0xa2, NcDouble=0xa3;
    // A non-client hit bypasses WPF MouseLeave. Ask the window manager for
    // one leave notification, including when the pointer leaves the window.
    [StructLayout(LayoutKind.Sequential)]
    struct MouseTracking
    {
        public uint Size,Flags;
        public nint Window;
        public uint HoverTime;
    }
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern bool TrackMouseEvent(ref MouseTracking tracking);
    bool pressedMax,hoverMax;
    void EnterMax(nint hwnd,bool pressed)
    {
        if(!hoverMax)
        {
            const uint leave=2,nonClient=16;
            var tracking=new MouseTracking{Size=(uint)Marshal.SizeOf<MouseTracking>(),Flags=leave|nonClient,Window=hwnd};
            TrackMouseEvent(ref tracking);
        }
        hoverMax=true;
        pressedMax=pressed;
        windowMax.NonClientHover(true,pressed);
    }
    HwndSource? windowSource;
    void EnableSnapLayouts()
    {
        if(!WindowsDesktop.Current.ModernFrame)return;
        if(PresentationSource.FromVisual(this) is not HwndSource src)return;
        windowSource=src;
        src.AddHook(ChromeHit);
        Deactivated+=(_,_)=>ResetCaption();
        windowMax.IsEnabledChanged+=(_,_)=>{if(!windowMax.IsEnabled)ResetCaption();};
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
                    if(!hoverMax)EnterMax(hwnd,false);
                }
                else ResetCaption();
                break;
            case NcPress:
            case NcDouble:
                if(param==MaxButton&&InsideMax(raw)){EnterMax(hwnd,true);handled=true;}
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
                else ResetCaption();
                break;
            case 0x0200: // WM_MOUSEMOVE
            case 0x0215: // WM_CAPTURECHANGED
            case 0x02a2: // WM_NCMOUSELEAVE
            case 0x001f: // WM_CANCELMODE
            case 0x0008: // WM_KILLFOCUS
                if(hoverMax||pressedMax)ResetCaption();
                break;
        }
        return 0;
    }
}
