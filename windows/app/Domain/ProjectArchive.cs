namespace CarrierSelector;

// Only sanitized release metadata crosses the process boundary. Never store
// the user's file path or accept a download URL supplied by a response.
internal sealed record ProjectArchive(string Version,int Revision,long Size,string Sha256)
{
    public string Title=>Revision==1?Version:Version+" · редакция "+Revision;
    public string Name=>$"CarrierPrism-{Version}-Portable-Windows-x64"+
        (Revision==1?"":"-r"+Revision)+".zip";
}

internal enum ZipMatch { Equal, Length, Content, NotLocal, Unreadable }
