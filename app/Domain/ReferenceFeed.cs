using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CarrierPrism.Transfer;

namespace CarrierPrism;

// No request on startup or page entry. Manual lookup, explicit download,
// local review, then a separate confirmation. This is data, never an installer.
internal sealed record GuideAsset(Version Version,int Bytes,string Digest)
{
    internal string Tag=>"cross-v"+Version;
    internal string FileName=>"CarrierPrism-Cross-Guide-"+Version+".cprx";
    internal Uri FileUrl=>new("https://github.com/"+ReferenceFeed.Repository+"/releases/download/"+Tag+"/"+FileName);
}
internal enum FeedError { Unavailable, Quota, Unexpected, Checksum, TooLarge, Incompatible, Cancelled }
internal sealed class FeedFailure(FeedError error):Exception
{
    internal FeedError Error {get;}=error;
}

internal sealed class ReferenceFeed(HttpClient client)
{
    internal const string Repository="Joska123d/CarrierPrism";
    const string Prefix="cross-v";
    const int MaxMetadata=4*1024*1024;
    static readonly Uri Releases=new("https://api.github.com/repos/"+Repository+"/releases?per_page=50");
    internal static readonly Version Included=new(8,14,1);
    internal static ReferenceFeed GitHub {get;}=new(new HttpClient(new SocketsHttpHandler{
        AllowAutoRedirect=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(15),
        PooledConnectionLifetime=TimeSpan.FromMinutes(3),MaxResponseHeadersLength=64,
        Credentials=null,AutomaticDecompression=DecompressionMethods.None
    }){Timeout=TimeSpan.FromSeconds(45)});

    static void Assert(bool condition,FeedError error=FeedError.Unexpected)
    {
        if(!condition)throw new FeedFailure(error);
    }
    static string String(JsonElement record,string name)=>record.TryGetProperty(name,out var p)&&
        p.ValueKind==JsonValueKind.String?p.GetString()!:"";
    static bool UrlSafe(Uri target)=>target.IsAbsoluteUri&&target.Scheme==Uri.UriSchemeHttps&&
        target.IsDefaultPort&&target.UserInfo==""&&target.Fragment==""&&
        (target.IdnHost=="release-assets.githubusercontent.com"||target.IdnHost=="objects.githubusercontent.com");
    static bool ValidDigest(string s)=>s.Length==64&&s.All(char.IsAsciiHexDigit);
    internal static GuideAsset? Select(ReadOnlyMemory<byte> data)
    {
        Assert(data.Length<=MaxMetadata,FeedError.TooLarge);
        using var document=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=20,AllowDuplicateProperties=false});
        var list=document.RootElement;
        Assert(list.ValueKind==JsonValueKind.Array&&list.GetArrayLength()<=50);
        GuideAsset? best=null;
        foreach(var release in list.EnumerateArray())
        {
            if(release.ValueKind!=JsonValueKind.Object)continue;
            string tag=String(release,"tag_name");
            if(!tag.StartsWith(Prefix,StringComparison.Ordinal)||tag.Length>40||
                !Version.TryParse(tag.AsSpan(Prefix.Length),out var version)||version.Build<0||version.Revision>=0||
                tag!=Prefix+version||version<Included)continue;
            if(!release.TryGetProperty("draft",out var draft)||draft.ValueKind!=JsonValueKind.False||
                !release.TryGetProperty("prerelease",out var preview)||preview.ValueKind!=JsonValueKind.False)continue;
            if(!release.TryGetProperty("assets",out var files)||files.ValueKind!=JsonValueKind.Array)continue;
            var expected=new GuideAsset(version,0,"");
            var matched=files.EnumerateArray().Where(a=>a.ValueKind==JsonValueKind.Object&&String(a,"name")==expected.FileName).Take(2).ToArray();
            if(matched.Length==0)continue;
            Assert(matched.Length==1);
            var f=matched[0];
            Assert(String(f,"state")=="uploaded"&&String(f,"browser_download_url")==expected.FileUrl.AbsoluteUri);
            string hash=String(f,"digest");
            Assert(hash.StartsWith("sha256:",StringComparison.Ordinal)&&ValidDigest(hash[7..]));
            Assert(f.TryGetProperty("size",out var size)&&size.ValueKind==JsonValueKind.Number);
            Assert(size.TryGetInt32(out int length)&&length>39&&length<=ReferencePack.Limit,FeedError.TooLarge);
            if(best!=null&&best.Version==version)throw new FeedFailure(FeedError.Unexpected);
            if(best==null||version>best.Version)best=expected with{Bytes=length,Digest=hash[7..].ToUpperInvariant()};
        }
        return best;
    }
    async Task<byte[]> Get(Uri address,bool listing,int limit,CancellationToken cancel)
    {
        for(int hops=0;hops<2;hops++)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,address);
            request.Headers.UserAgent.ParseAdd("CarrierPrism-Cross/8.14.1");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(listing?"application/vnd.github+json":"application/octet-stream"));
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel).ConfigureAwait(false);
            if(response.StatusCode is HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect)
            {
                var location=response.Headers.Location;
                Assert(!listing&&hops==0&&location!=null&&UrlSafe(location));
                address=location!;
                continue;
            }
            if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new FeedFailure(FeedError.Quota);
            Assert(response.StatusCode==HttpStatusCode.OK,FeedError.Unavailable);
            if(response.Content.Headers.ContentLength is long n)
            {
                Assert(n>0&&n<=limit,FeedError.TooLarge);
                Assert(listing||n==limit,FeedError.Checksum);
            }
            using var input=await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            using var output=new MemoryStream(listing?65536:limit);
            byte[] buffer=new byte[65536];
            while(true)
            {
                cancel.ThrowIfCancellationRequested();
                int read=await input.ReadAsync(buffer,cancel).ConfigureAwait(false);
                if(read==0)break;
                Assert(output.Length+read<=limit,FeedError.TooLarge);
                output.Write(buffer,0,read);
            }
            Assert(listing||output.Length==limit,FeedError.Checksum);
            return output.Length==output.Capacity?output.GetBuffer():output.ToArray();
        }
        throw new FeedFailure(FeedError.Unexpected);
    }
    internal async Task<GuideAsset?> Check(CancellationToken cancel)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var metadata=await Get(Releases,true,MaxMetadata,timeout.Token).ConfigureAwait(false);
        timeout.Token.ThrowIfCancellationRequested();
        return Select(metadata);
    }
    internal async Task<Candidate> Download(GuideAsset entry,string token,CancellationToken cancel)
    {
        Assert(entry.Bytes is >39 and <=ReferencePack.Limit&&ValidDigest(entry.Digest)&&
            entry.Version>=Included&&entry.Version.Build>=0&&entry.Version.Revision<0);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var data=await Get(entry.FileUrl,false,entry.Bytes,timeout.Token).ConfigureAwait(false);
        Assert(ReferencePack.Hash(data)==entry.Digest,FeedError.Checksum);
        timeout.Token.ThrowIfCancellationRequested();
        var report=ReferenceReview.Parse(data);
        timeout.Token.ThrowIfCancellationRequested();
        return new Candidate(data,report,token,false);
    }
}
