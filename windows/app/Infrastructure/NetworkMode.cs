using System.Runtime.InteropServices;
using System.Net.NetworkInformation;

namespace CarrierSelector;

// Shared by the foreground adapter and its isolated file workers. Windows
// already maintains this hint. No reachability pings or third-party probes.
internal sealed class NetworkMode
{
    volatile bool local;
    public bool Local=>local;
    public bool Forced {get;private set;}
    public bool Disconnected {get;private set;}
    int contrary;

    [StructLayout(LayoutKind.Sequential)]
    struct ConnectivityHint
    {
        internal int Level,Cost;
        internal byte NearLimit,OverLimit,Roaming;
    }
    [DllImport("iphlpapi.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern uint GetNetworkConnectivityHint(out ConnectivityHint hint);

    internal static bool? IsDisconnected(int level)=>level switch
    {
        1 or 2 or 4=>true, // none, local only, captive portal
        3=>false,          // internet
        _=>null            // not measured, e.g. NCSI disabled by policy
    };

    static bool? Read()
    {
        try
        {
            if(GetNetworkConnectivityHint(out var hint)==0&&IsDisconnected(hint.Level) is bool result)
                return result;
        }
        catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException) {}
        try{return !NetworkInterface.GetIsNetworkAvailable();}
        catch(NetworkInformationException){return null;}
    }

    internal void Initialize(bool force)
    {
        Disconnected=Read()??false;
        SetForced(force);
    }
    internal void SetForced(bool force)
    {
        Forced=force;
        local=force||Disconnected;
    }
    internal bool Refresh()=>Observe(Read());
    // Disregard a transient NCSI indication while switching networks.
    internal bool Observe(bool? disconnected)
    {
        if(!disconnected.HasValue||Disconnected==disconnected.Value){contrary=0;return false;}
        if(++contrary<2)return false;
        contrary=0;
        Disconnected=disconnected.Value;
        local=Forced||Disconnected;
        return true;
    }
}
