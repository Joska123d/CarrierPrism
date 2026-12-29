using System.IO;
using System.Security.Cryptography;

namespace CarrierSelector;

// Read the selected ZIP as bytes only. No shell invocation, extraction,
// signature trust, external upload or persistent history is involved.
internal static class ReleaseArchive
{
    internal static async Task<ZipMatch> Compare(ProjectArchive published,string file,CancellationToken cancel)
        =>(await Inspect(published,file,cancel).ConfigureAwait(false)).Status;

    internal static Task<ZipInspection> Inspect(ProjectArchive? published,string file,CancellationToken cancel)
        =>Task.Run<ZipInspection>(async ()=>{
            cancel.ThrowIfCancellationRequested();
            try
            {
                if(file.Length<7||!char.IsAsciiLetter(file[0])||file[1]!=':'||file[2]!='\\'||
                   file.AsSpan(2).Contains(':')||!file.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)||
                   new DriveInfo(file[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))
                    return new(ZipMatch.NotLocal);
                var canonical=Path.GetFullPath(file);
                AdapterFiles.RequireLocal(canonical,false);
                await using var stream=new FileStream(canonical,FileMode.Open,FileAccess.Read,FileShare.Read,
                    128*1024,FileOptions.Asynchronous|FileOptions.SequentialScan);
                AdapterFiles.RequirePrivate(stream);
                var size=stream.Length;
                // Narrow by length, then read one stream once, irrespective of how
                // many revisions appear in the ledger. A name is never evidence.
                var history=PublishedArchives.All;
                if(published?.Size!=size&&!history.Any(a=>a.Size==size))
                    return new(published==null?ZipMatch.Unknown:ZipMatch.Length);
                var hash=await SHA256.HashDataAsync(stream,cancel).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                if(stream.Position!=size||stream.Length!=size)return new(ZipMatch.Unreadable);
                var digest=Convert.ToHexStringLower(hash);
                bool live=published?.Size==size&&published.Sha256==digest;
                var previous=history.FirstOrDefault(a=>a.Size==size&&a.Sha256==digest);
                if(published!=null&&PublishedArchives.Conflicts(published))
                {
                    if(live||previous!=null&&(previous.Sha256==published.Sha256||
                       previous.Version==published.Version&&previous.Revision==published.Revision))
                        return new(ZipMatch.Conflict);
                }
                if(live)return new(ZipMatch.Equal,published);
                if(previous!=null)return new(ZipMatch.Historical,previous);
                return new(published==null?ZipMatch.Unknown:published.Size==size?ZipMatch.Content:ZipMatch.Length);
            }
            catch(AdapterFiles.RedirectedPath){return new(ZipMatch.NotLocal);}
            catch(Exception e)when(e is IOException or ArgumentException or UnauthorizedAccessException
                or NotSupportedException or System.Security.SecurityException){return new(ZipMatch.Unreadable);}
        },cancel);
}
