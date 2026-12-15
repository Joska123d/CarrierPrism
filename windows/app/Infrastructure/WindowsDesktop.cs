using System.Runtime.InteropServices;
using System.Windows;

namespace CarrierSelector;

// One portable build. Select features by the Windows build reported to the
// Windows 10/11-aware application manifest, never by registry product names.
internal readonly record struct WindowsDesktop(int Build)
{
    internal static WindowsDesktop Current { get; }=Detect();
    internal bool ModernFrame=>Build>=22000;
    internal bool PerMonitorMetrics=>Build>=14393;
    internal string BodyFont=>ModernFrame?"Segoe UI Variable Text, Segoe UI, Arial":"Segoe UI, Arial";
    internal string TitleFont=>ModernFrame?"Segoe UI Variable Display, Segoe UI, Arial":"Segoe UI, Arial";
    internal string FrameName=>ModernFrame?"Windows 11":"Windows 10";
    internal bool UseDwmColors(bool highContrast)=>ModernFrame&&!highContrast;

    static WindowsDesktop Detect()
    {
#if QA
        if(int.TryParse(Environment.GetEnvironmentVariable("CS_QA_WINDOWS_BUILD"),out int test))
            return new WindowsDesktop(test);
#endif
        return new WindowsDesktop(Environment.OSVersion.Version.Build);
    }

    [DllImport("user32.dll",ExactSpelling=true)]
    static extern int GetSystemMetricsForDpi(int index,uint dpi);

    // Maximized WindowChrome extends the invisible resize frame off the monitor.
    // Keep controls inside the usable area in DIPs, including at fractional scales.
    internal static Thickness Insets(DpiScale dpi,Func<int,uint,int> metric)
    {
        const int horizontal=32,vertical=33,padded=92;
        double Edge(int index,double scale)
        {
            if(!double.IsFinite(scale)||scale<=0)return 8;
            var resolution=(uint)Math.Round(96*scale);
            int frame=metric(index,resolution),extra=metric(padded,resolution);
            return frame>0&&extra>=0?(frame+extra)/scale:8;
        }
        double x=Edge(horizontal,dpi.DpiScaleX),y=Edge(vertical,dpi.DpiScaleY);
        return new Thickness(x,y,x,y);
    }
    internal Thickness MaximizedInsets(DpiScale dpi)
    {
        if(PerMonitorMetrics)
        {
            try{return Insets(dpi,GetSystemMetricsForDpi);}
            catch(EntryPointNotFoundException){}
            catch(DllNotFoundException){}
        }
        return new Thickness(8);
    }
}
