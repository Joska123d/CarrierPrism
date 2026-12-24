#if QA
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static async Task ArchiveDigestChecks()
    {
        var home=Environment.GetEnvironmentVariable("CS_QA_HOME")!;
        var folder=Directory.CreateDirectory(Path.Combine(home,"Проверка ZIP")).FullName;
        var sample=Path.Combine(folder,"Архив с пробелами (1).ZIP");
        var bytes=Enumerable.Range(0,259679).Select(i=>(byte)(i%199)).ToArray();
        await File.WriteAllBytesAsync(sample,bytes);
        var digest=Convert.ToHexStringLower(SHA256.HashData(bytes));
        var input=new AppRelease("ready","19.2.3",2,bytes.Length,digest);
        var asset=input.WindowsZip!;
        Lab.Require(asset.Name=="CarrierPrism-19.2.3-Portable-Windows-x64-r2.zip"&&
            input.ReleasePage.EndsWith("/tag/v19.2.3"),"pinned release page and file revision");
        foreach(var bad in new[]{input with{State="pending"},input with{Size=0},input with{Size=long.MaxValue},
            input with{Sha256=digest+"0"},input with{Sha256="G"+digest[1..]},input with{Revision=0},
            input with{Revision=1000},input with{Version="1.2.3/"},input with{Version="9999.2.3"}})
            Lab.Require(bad.WindowsZip==null&&bad.PackageLink("1.0.0")==null,"refuse incomplete release identity");
        Lab.Require(input.PackageLink("19.2.4")==null&&input.PackageLink("bad")==null,"no unconfirmed or older link");
        async Task<ZipMatch> Read(string path)=>await ReleaseArchive.Compare(asset,path,CancellationToken.None);
        Lab.Require(await Read(sample)==ZipMatch.Equal,"renamed local ZIP can match");
        bytes[^1]++;
        await File.WriteAllBytesAsync(sample,bytes);
        Lab.Require(await Read(sample)==ZipMatch.Content,"different last byte");
        await File.WriteAllBytesAsync(sample,bytes[..^1]);
        Lab.Require(await Read(sample)==ZipMatch.Length,"incomplete ZIP");
        using(var locked=new FileStream(sample,FileMode.Open,FileAccess.Read,FileShare.None))
            Lab.Require(await Read(sample)==ZipMatch.Unreadable,"locked does not imply mismatch");
        foreach(string value in new[]{@"\\unavailable.invalid\external\file.zip","local.zip",sample+":test.zip",sample+".exe"})
            Lab.Require(await Read(value)==ZipMatch.NotLocal,"unsupported input blocked before opening");
        try{await ReleaseArchive.Compare(asset,sample,new CancellationToken(true));
            throw new Exception("Stop was lost");}
        catch(OperationCanceledException){Lab.Log("OK cancelled comparison");}
        Lab.Require(new FileInfo(sample).Length==bytes.Length-1,"user-selected file is unchanged");
        var source=Environment.GetEnvironmentVariable("CS_ARCHIVE_REF");
        if(source==null)return;
        var manifest=Path.Combine(source,"reference.json");
        var links=Path.Combine(source,"url-items.json");
        if(File.Exists(links))
        {
            using var batch=JsonDocument.Parse(File.ReadAllBytes(links));
            foreach(var item in batch.RootElement.EnumerateArray())
            {
                var parsed=JsonSerializer.Deserialize<AppRelease>(item.GetRawText(),JsonFormat.Options)!;
                Lab.Require(parsed.PackageLink(parsed.Version)==item.GetProperty("url").GetString(),
                    "exact GitHub asset URL "+parsed.WindowsZip!.Title);
            }
        }
        foreach(var release in JsonSerializer.Deserialize<AppRelease[]>(File.ReadAllText(manifest),JsonFormat.Options)!)
        {
            var zip=release.WindowsZip!;
            var path=Path.Combine(source,zip.Name);
            Lab.Require(await ReleaseArchive.Compare(zip,path,CancellationToken.None)==ZipMatch.Equal,
                "published ZIP matches "+zip.Title);
        }
    }
}
#endif
