using System.IO;
using System.Security.Cryptography;

namespace CarrierSelector;

// Read the selected ZIP as bytes only. No shell invocation, extraction,
// signature trust, external upload or persistent history is involved.
internal static class ReleaseArchive
{
    internal static Task<ZipMatch> Compare(ProjectArchive published,string file,CancellationToken cancel)
        =>Task.Run(async ()=>{
            cancel.ThrowIfCancellationRequested();
            try
            {
                if(file.Length<7||!char.IsAsciiLetter(file[0])||file[1]!=':'||file[2]!='\\'||
                   file.AsSpan(2).Contains(':')||!file.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)||
                   new DriveInfo(file[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))
                    return ZipMatch.NotLocal;
                var canonical=Path.GetFullPath(file);
                AdapterFiles.RequireLocal(canonical,false);
                await using var stream=new FileStream(canonical,FileMode.Open,FileAccess.Read,FileShare.Read,
                    128*1024,FileOptions.Asynchronous|FileOptions.SequentialScan);
                AdapterFiles.RequirePrivate(stream);
                if(stream.Length!=published.Size)return ZipMatch.Length;
                var hash=await SHA256.HashDataAsync(stream,cancel).ConfigureAwait(false);
                cancel.ThrowIfCancellationRequested();
                return stream.Position==published.Size&&Convert.ToHexStringLower(hash)==published.Sha256
                    ?ZipMatch.Equal:ZipMatch.Content;
            }
            catch(AdapterFiles.RedirectedPath){return ZipMatch.NotLocal;}
            catch(Exception e)when(e is IOException or ArgumentException or UnauthorizedAccessException
                or NotSupportedException or System.Security.SecurityException){return ZipMatch.Unreadable;}
        },cancel);
}
