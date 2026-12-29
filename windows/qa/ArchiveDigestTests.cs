#if QA
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static async Task CheckStoredArchives()
    {
        var source=Environment.GetEnvironmentVariable("CS_ARCHIVE_REF")!;
        var home=Environment.GetEnvironmentVariable("CS_QA_HOME")!;
        var folder=Directory.GetParent(home)!.FullName;
        var list=PublishedArchives.All;
        var stamped=new HashSet<string>();
        int count=ReplayFrames(folder,"archives.ndjson","ARCHIVE",row=>
        {
            using var item=JsonDocument.Parse(row);
            var file=JsonSerializer.Deserialize<AppRelease>(row,JsonFormat.Options)!.WindowsZip!;
            var current=list.Single(z=>z.Version==file.Version&&z.Revision==file.Revision);
            Lab.Require(current.Size==file.Size&&current.Sha256==file.Sha256&&stamped.Add(current.Name)&&
                item.RootElement.GetProperty("url").GetString()!.EndsWith("/"+current.Name,StringComparison.Ordinal),
                "release name and revision "+current.Title);
        });
        Lab.Require(count==list.Count&&list.Count(z=>z.EarlierName)==4&&list.Count(z=>z.Version=="8.6.1")==2,
            "both historical names and both revisions");
        var latest=list.Single(a=>a.Version=="8.10.0");
        string FileName(ProjectArchive p)=>Path.Combine(source,p.Name);
        foreach(var entry in list)
        {
            var result=await ReleaseArchive.Inspect(null,FileName(entry),CancellationToken.None);
            Lab.Require(result.Status==ZipMatch.Historical&&result.Identified==entry,"offline ZIP match "+entry.Title);
        }
        var old=list.Single(a=>a.Version=="8.6.1"&&a.Revision==2);
        var renamed=Path.Combine(home,"Другой файл (3).zip");
        File.Copy(FileName(old),renamed);
        async Task<ZipInspection> Read(ProjectArchive? release)=>await ReleaseArchive.Inspect(release,renamed,CancellationToken.None);
        Lab.Require(await Read(latest)==new ZipInspection(ZipMatch.Historical,old),"renamed old ZIP with latest online");
        Lab.Require(await Read(old)==new ZipInspection(ZipMatch.Equal,old),"live and local metadata agree");
        Lab.Require(await Read(old with{Sha256=new string('a',64)})==new ZipInspection(ZipMatch.Conflict)&&
            await Read(old with{Version="98.7.6"})==new ZipInspection(ZipMatch.Conflict),
            "conflicting metadata never relabels a published ZIP");
        using(var file=File.Open(renamed,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            Lab.Require(await Read(null)==new ZipInspection(ZipMatch.Unreadable),"locked historical ZIP");
            file.Position=file.Length/2;
            int b=file.ReadByte();file.Position--;file.WriteByte((byte)(b^1));
        }
        Lab.Require(await Read(null)==new ZipInspection(ZipMatch.Unknown)&&
            await Read(old)==new ZipInspection(ZipMatch.Content),"same size alone cannot identify a file");
        using(var file=File.OpenWrite(renamed))file.SetLength(old.Size-1);
        Lab.Require(await Read(null)==new ZipInspection(ZipMatch.Unknown)&&
            await Read(old)==new ZipInspection(ZipMatch.Length),"shortened archive cannot match");
        File.Delete(renamed);
        var valid=new AppRelease("ready","19.1.0",1,100,new string('d',64));
        foreach(var corrupt in new AppRelease?[][]{[valid,valid],[valid,valid with{Version="19.1.1"}],
                     [valid,valid with{Sha256=new string('a',64)}],[valid,null],[valid,new("pending","99.1.2")]})
            Lab.Require(PublishedArchives.Parse(corrupt).Count==0,"refuse ambiguous local reference");
        Lab.Require(count==16,"identified complete archive history · "+count);
    }

    async Task LocalArchiveStory(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var source=Environment.GetEnvironmentVariable("CS_ARCHIVE_REF")!;
        var home=Environment.GetEnvironmentVariable("CS_QA_HOME")!;
        var list=PublishedArchives.All;
        var current=list.Single(z=>z.Version=="8.10.0");
        int reads=fake.readAttempts;
        var selected=plan.ToArray();
        Navigate(Section.About);theme("light",false,false);resize(995,764);await wait(190);
        await shot("initial",1);
        Lab.Require(checkProgramZip.IsVisible&&checkProgramZip.IsEnabled&&!copyProgramZip.IsVisible&&
            publicRelease==null&&fake.appChecks==0,"a ZIP can be identified without a project request");
        string FileName(ProjectArchive p)=>Path.Combine(source,p.Name);
        foreach(var entry in list)
        {
            await CheckProgramFile(null!,FileName(entry));await wait(30);
            Lab.Require(zipResult.IsVisible&&zipResult.Text.Contains(entry.Title)&&
                zipResult.Text.Contains(entry.Product)&&zipResult.Text.Contains("встроенн")&&
                !zipResult.Text.Contains("последняя")&&!zipResult.Text.Contains(source)&&
                !zipResult.Text.Contains(entry.Name)&&fake.appChecks==0&&!copyProgramZip.IsVisible&&
                (zipResult.Text.Contains("прежнее название")==entry.EarlierName),
                "offline release description "+entry.Title);
            if(entry.EarlierName&&entry.Version=="8.4.2")await shot("old-name",1);
        }
        var mystery=Path.Combine(home,"sensitive-user-filename.zip");
        await File.WriteAllBytesAsync(mystery,[0x40,0x55]);
        await CheckProgramFile(null!,mystery);await wait(75);
        Lab.Require(zipResult.Text.Contains("не удалось определить")&&!zipResult.Text.Contains("совпадают")&&
            !zipResult.Text.Contains("sensitive")&&!zipResult.Text.Contains("повреждён"),
            "unknown file does not look corrupt or verified");
        var pending=CheckProgramFile(null!,FileName(current));
        Lab.Require(zipReading!=null&&!appCheck.IsEnabled,"checking an offline ZIP blocks overlapping refresh");
        await CheckPrism();await ChooseProgramZip();await pending;
        Lab.Require(fake.appChecks==0&&zipReading==null&&appCheck.IsEnabled&&zipResult.Text.Contains("остановлена"),
            "stop never starts another check");
        theme("dark",false,false);resize(480,615);await wait(170);
        fake.appRelease=new("ready","99.4.5",1,500,new string('d',64));
        await CheckPrism();await wait(140);
        var other=list.Single(a=>a.Version=="8.6.1"&&a.Revision==2);
        await CheckProgramFile(publicRelease!.WindowsZip!,FileName(other));await wait(170);
        Lab.Require(zipResult.Text.Contains("8.6.1")&&zipResult.Text.Contains("редакция 2")&&
            zipResult.Text.Contains("99.4.5")&&copyProgramZip.IsVisible&&!zipResult.Text.Contains("Размер отличается")&&
            fake.appChecks==1,"the older release and current download are both identifiable");
        await shot("other-release",1);
        fake.appRelease=new("ready",current.Version,1,current.Size,new string('e',64));
        await CheckPrism();await wait(120);
        await shot("metadata",1);
        Lab.Require(appUpdate.Text.Contains("расходятся")&&appUpdate.Text.Contains("Не запускайте")&&
            !appUpdate.Text.Contains("Скачайте")&&!copyProgramZip.IsVisible&&appCheck.IsEnabled&&
            publicRelease!.PackageLink("8.5.0")==null,"reject rewritten history before the first file picker");
        await CheckProgramFile(publicRelease!.WindowsZip!,FileName(current));
        Lab.Require(zipResult.Text.Contains("расходятся")&&zipResult.Text.Contains("Не запускайте")&&
            !zipResult.Text.Contains("совпадают"),"conflicting metadata is never shown as a match");
        fake.appRelease=new("limited","",RetryAt:DateTimeOffset.UtcNow.ToUnixTimeSeconds()+360);
        await CheckPrism();await wait(150);
        Lab.Require(!appCheck.IsEnabled&&checkProgramZip.IsEnabled&&!copyProgramZip.IsVisible,
            "API backoff does not prevent local inspection");
        await CheckProgramFile(null!,FileName(other));await wait(180);
        Lab.Require(zipResult.Text.Contains(other.Title)&&!appCheck.IsEnabled&&fake.appChecks==3&&
            selected.SequenceEqual(plan)&&fake.readAttempts==reads,"limited mode no side effects");
        await shot("limited-local",1);
        var oldDigest=list.Single(x=>x.Version=="8.7.0");
        publicRelease=null;
        programRetry?.Stop();
        foreach(var bad in new AppRelease[]{
            new("ready","99.4.5",1,oldDigest.Size,oldDigest.Sha256),
            new("ready","99.4.5",1,oldDigest.Size+1,oldDigest.Sha256),
            new("ready",current.Version,current.Revision,current.Size+1,current.Sha256)})
        {
            fake.appRelease=bad;
            await CheckPrism();await wait(60);
            Lab.Require(appUpdate.Text.Contains("расходятся")&&!copyProgramZip.IsVisible&&
                appPage.IsVisible&&checkProgramZip.IsEnabled&&bad.PackageLink("8.5.0")==null,
                "reused published hash or changed size cannot enable direct link");
            UpdateGuide();await wait(80);
            var guidance=string.Join(" ",BookVisual<System.Windows.Controls.TextBlock>(sheet).Select(x=>x.Text));
            Lab.Require(guidance.Contains("Не запускайте")&&!guidance.Contains("Извлечь всё"),
                "conflicting metadata never encourages installation");
            sheet.Hide();
        }
        fake.appRelease=new("ready","99.4.5",1,oldDigest.Size,new string('4',64));
        await CheckPrism();await wait(80);
        Lab.Require(copyProgramZip.IsVisible&&appUpdate.Text.Contains("Доступна версия")&&
            !appUpdate.Text.Contains("расходятся")&&checkProgramZip.IsEnabled,
            "matching size alone is not a conflict, retry clears warning");
    }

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
        var files=new Dictionary<string,ProjectArchive>(StringComparer.OrdinalIgnoreCase);
        int count=ReplayFrames(Directory.GetParent(home)!.FullName,"archives.ndjson","ARCHIVE",row=>
        {
            using var item=JsonDocument.Parse(row);
            var release=JsonSerializer.Deserialize<AppRelease>(row,JsonFormat.Options)!;
            var zip=release.WindowsZip??throw new InvalidDataException("No archive identity");
            Lab.Require(release.PackageLink(release.Version)==item.RootElement.GetProperty("url").GetString()&&
                files.TryAdd(zip.Name,zip),"exact GitHub asset URL "+zip.Title);
        });
        foreach(var zip in files.Values)
        {
            var path=Path.Combine(source,zip.Name);
            Lab.Require(await ReleaseArchive.Compare(zip,path,CancellationToken.None)==ZipMatch.Equal,
                "published ZIP matches "+zip.Title);
        }
        Lab.Require(count==files.Count&&count>=12,"published archive set · "+count);
    }
}
#endif
