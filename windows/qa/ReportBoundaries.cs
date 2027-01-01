#if QA
using System.IO;
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void CheckEventFile(string folder)
    {
        string home=Directory.CreateDirectory(Path.Combine(folder,"Журнал тест "+Guid.NewGuid().ToString("N"))).FullName;
        string file=Path.Combine(home,"Для поддержки.TXT");
        string content=EventDigest.Format([new("14:12:53","Пример служебного поля USB","info")]);
        static void Denied(Action f)
        {
            try{f();throw new InvalidOperationException("test write should have failed");}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or InvalidDataException){}
        }
        static void Full(Stream s)
        {
            s.WriteByte(65);s.Flush();
            throw new IOException("No space left (simulated)");
        }
        Denied(()=>EventFile.Publish(file,Full));
        Lab.Require(!Directory.EnumerateFiles(home).Any(),"failed first write leaves no partial journal");
        EventFile.Save(file,content);
        byte[] before=File.ReadAllBytes(file);
        Lab.Require(before.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble)&&File.ReadAllText(file)==content,
            "Cyrillic content with UTF8 signature");
        Denied(()=>EventFile.Publish(file,Full));
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None))
            Denied(()=>EventFile.Save(file,"next"));
        Lab.Require(before.SequenceEqual(File.ReadAllBytes(file))&&Directory.GetFiles(home).Length==1,
            "interruption and real file lock preserve previous export");
        EventFile.Save(file,content+"2");
        Lab.Require(File.ReadAllText(file)==content+"2","safe replacement after retry");
        string other=Path.Combine(home,"другой.txt");
        Denied(()=>EventFile.Publish(other,s=>{s.WriteByte(65);File.WriteAllText(other,"external");}));
        Denied(()=>EventFile.Save(Path.Combine(home,"данные.json"),content));
        Denied(()=>EventFile.Save(other+":stream.txt",content));
        Lab.Require(File.ReadAllText(other)=="external"&&Directory.GetFiles(home).Length==2,
            "new unrelated file, alternate stream and wrong file type protected");
        Denied(()=>EventFile.Publish(other,s=>{
            s.WriteByte(65);
            File.WriteAllText(other,"racing writer");
        }));
        Lab.Require(File.ReadAllText(other)=="external","cannot truncate an existing document during export");
        string moved=Path.Combine(home,"предыдущий документ.txt");
        Denied(()=>EventFile.Publish(other,s=>{
            s.WriteByte(65);
            File.Move(other,moved);
            File.WriteAllText(other,"new document");
        }));
        Lab.Require(File.ReadAllText(other)=="new document"&&File.ReadAllText(moved)=="external"&&
            !Directory.GetFiles(home,"*.part").Any(),"external rename and new document survive stale export");
        using(var reader=new FileStream(other,FileMode.Open,FileAccess.Read,FileShare.Read))
            Denied(()=>EventFile.Save(other,content));
        Lab.Require(File.ReadAllText(other)=="new document","existing reader denies replacement without truncation");
        EventFile.Save(other,content);
        Lab.Require(File.ReadAllText(other)==content&&!Directory.GetFiles(home,"*.part").Any(),"save after conflict");
        string alias=Path.Combine(home,"также журнал.txt");
        Lab.Require(CreateHardLinkW(alias,other,IntPtr.Zero),"journal test shared name");
        Denied(()=>EventFile.Save(alias,"not for this destination"));
        Lab.Require(File.ReadAllText(other)==content&&File.ReadAllText(alias)==content&&
            !Directory.GetFiles(home,"*.part").Any(),"both linked names unchanged");
    }

    async Task DigestCheck(Func<int,Task> wait)
    {
        const string marker="ПримерСкрытогоПоля";
        const string local="03:44:55";
        const string old="2026-10-10T12:15:00+00:00";
        var lines=new List<ArchiveLine>{
            new(local,"Подготовка каталога "+marker,"info"),
            new(old,"Разблокируйте устройство "+marker,"warn"),
            new(marker,"сверка "+marker,marker),new("12:00:00\n"+marker,marker+"\n"+marker,"good")
        };
        lines.Add(new("13:59:59","Сверка архива ZIP с Apple "+marker,"good"));
        for(int i=lines.Count;i<1000;i++)
            lines.Add(new(marker+i,$@"C:\Users\{marker}\{i}\file.log · SIM · IMEI 123456789012345",i%2==0?"error":"warn"));
        string before=string.Join(Environment.NewLine,lines.Select(record=>$"{record.Time}   {record.Text}"));
        string after=EventDigest.Format(lines);
        Lab.Require(before.Contains(marker)&&before.Contains("123456789012345")&&!after.Contains(marker)&&
            !after.Contains("123456789012345")&&!after.Contains(@"C:\")&&!after.Contains(old),"raw path, time, custom fields, multiline and IDs omitted");
        var normalized=DateTimeOffset.Parse(old).LocalDateTime.ToString("HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
        Lab.Require(after.Contains(normalized)&&after.Contains(local)&&
            after.Contains("Каталог профилей")&&after.Contains("Предупреждение")&&
            after.Contains("Проверка подлинности")&&after.Contains("1000. —")&&
            after.Split(Environment.NewLine,StringSplitOptions.RemoveEmptyEntries).Length==1002,
            "1000 events keep order and only normalized times");
        var items=after.Split(Environment.NewLine,StringSplitOptions.RemoveEmptyEntries);
        Lab.Require(items[4]=="3. —   Событие   ·   Другое событие"&&
            items[6]=="5. 13:59:59   Готово   ·   Проверка подлинности",
            "ambiguous verification is not reported as a file check, explicit Apple ZIP comparison is");
        var invalid=EventDigest.Format([new(null!,null!,null!),null!,new("17:02:54","Проверка обновлений","good")]);
        Lab.Require(invalid.Contains("17:02:54")&&invalid.Contains("Другое событие"),"malformed rows do not reveal content");
        Navigate(Section.Journal);await wait(100);
        Record(marker+" USB · проверка","info");Record(marker+" USB · соединение","error");
        findLog.Text=marker;await wait(130);
        var subset=EventDigest.Format(visible);
        Lab.Require(visible.Count==2&&visible.All(x=>x.Text.Contains(marker))&&!subset.Contains(marker)&&
            subset.Contains("Ошибка")&&subset.Contains("Связь с устройством")&&
            System.Windows.Automation.AutomationProperties.GetHelpText(exportLog).Contains("только время"),
            "filtered local events stay intact and are exported without raw text or search query");
    }

    static void CheckReportBoundaries()
    {
        var target=new Firmware("iPhone18,1","V53AP","27.2.1","24B156");
        var item=new FailureItem("k","Заголовок","описание","space");
        var entry=new PackageData{Key="k",Name="MTN_cy",Version="73.0",State="error"};
        var original=new DownloadResult("interrupted","",target,7,0,0,0,[],[item],0,"");
        string transfer=SupportReport.Transfer(original,_=>entry).Text;
        var doc=new UpdatePlan("","rollback",[],["SIM недоступна"],[]);
        string plan=SupportReport.Plan("rollback",target,doc).Text;
        string problem=SupportReport.Issue("read",target,"space").Text;
        foreach(var (input,ru,en) in new (string,string,string)[]{
            ("SYNTH-USB-0000000 · Fixture-SIM-000","Другое событие","Other event"),
            ("simulator","Другое событие","Other event"),
            ("USB-кабель","Связь с устройством","Device connection"),
            ("eSIM и SIM-карта","Сотовая линия","Cellular line"),
            ("Ждём возврата устройства по USB","Связь с устройством","Device connection"),
            ("Сверка профилей по USB","Профили","Profiles"),
            ("Откат обновления","Восстановление","Recovery"),
            ("Удаление скачанных профилей","Локальные данные","Local data"),
            ("Сверка привязок","Привязки профилей","Profile assignments"),
            ("Сверка SIM","Сотовая линия","Cellular line"),
            ("Сверка","Другое событие","Other event"),
            ("Сверка сторон","Другое событие","Other event"),
            ("Сверка архива с Apple","Проверка подлинности","Authenticity check"),
            ("Сверка файлов профиля","Проверка подлинности","Authenticity check"),
            ("Проверка выпусков ОС","Проверка обновлений","Check for updates"),
            ("Восстановление","Восстановление","Recovery")})
        {
            ArchiveLine[] events=[new("09:41:10",input,"info")];
            Lab.Require(EventDigest.Format(events).TrimEnd().EndsWith("·   "+ru,StringComparison.Ordinal)&&
                EventDigest.Format(events,true).TrimEnd().EndsWith("·   "+en,StringComparison.Ordinal),
                "private tokens, transport retries and profile checks use different event topics");
        }
        foreach(var (phase,en) in new[]{("boot","Unlock the device after it starts up"),
                                       ("uncertain","The restart was not detected")})
        {
            var pending=SupportReport.Unconfirmed("apply",target,phase,false);
            Lab.Require(pending.Text.Contains("Результат не подтверждён")&&
                !pending.Text.Contains("не подтверждён после перезагрузки")&&
                pending.InLanguage(true).Contains("Result unconfirmed")&&pending.InLanguage(true).Contains(en)&&
                !pending.InLanguage(true).Contains("Other event"),"a request alone is not proof of a restart");
        }
        string unresolved=SupportReport.Unconfirmed("apply",target,"unlisted",false).Text;
        var partial=SupportReport.Unconfirmed("bind",target,"partial-return",false).Text;
        Lab.Require(partial.Contains("после начала отправки")&&partial.Contains("сверка обеих линий")&&
            !partial.Contains("после перезагрузки")&&!partial.Contains("SIM 1")&&!partial.Contains("SIM 2"),
            "partial return issue distinguishes attempted transfer from USB failure");
        string[] samples=[@"C:\Users\Private\test.log",@"""\\server\private\path""",
            "7 999 123 45 67","8901000000000000000","+375 (29) 000-00-00",
            "Полное имя","1234-A123-567E","user+sample@example.org","путь\nВторая строка",
            "ID\u202e1234\u202c","abc\u200Dxyz","00000000-0000000000000001", "m\0n","A\u2028B"];
        foreach(var (suffix,word) in new (string,string)[]{
            ("timeout","не ответил вовремя"),("dropped","Соединение с Apple прервалось"),
            ("busy","временно недоступен"),("limit","число запросов"),("history","AppleDB"),
            ("range","часть архива"),("changed","Файл прошивки изменился")})
        {
            string code="source-"+suffix;
            const string privateText="private01234";
            var report=SupportReport.Transfer(original with{Issues=[item with{Kind=code,Reason=privateText}]},_=>entry).Text;
            var failure=SupportReport.Failure("catalog",target,new AdapterException(code,privateText)).Text;
            Lab.Require(report.Contains(word)&&failure.Contains(word)&&!report.Contains(privateText)&&!failure.Contains(privateText),
                        "specific archive cause "+code);
        }
        Lab.Require(SupportReport.Failure("catalog",target,new AdapterException("FirmwareUnavailable","abc")).Text
                    .Contains("Чтение прошивки Apple"),"legacy network code");
        Lab.Require(!SupportReport.Transfer(original with{Issues=[item with{Kind="source-private01234"}]},_=>entry).Text
                    .Contains("private01234"),"unknown reason omitted");
        var kinds=new[]{"source-dropped","package","network","URLError","access","PermissionError","disk","space",
            "signature","SignatureError","BundleSignatureError","source-range","source-private01234"};
        var full=Enumerable.Range(0,9999).Select(i=>item with{Kind=i<kinds.Length?kinds[i]:"private01234"+i,
            Key="private01234"+i,Title="private01234",Reason="private01234"}).ToArray();
        int lookups=0;
        var many=SupportReport.Transfer(original with{Issues=full,Total=full.Length},_=>{lookups++;return entry;}).Text;
        Lab.Log("Mixed causes "+many.Replace(Environment.NewLine," / "));
        Lab.Require(many.Contains("Недостаточно места на диске — 1")&&many.Contains("Нет доступа для записи — 2")
            &&many.Contains("Проверка подписи Apple — 3")&&many.Contains("Сетевой источник недоступен — 2")
            &&many.Contains("Операция не завершена — 9987")&&many.Contains("нужную часть архива — 1")
            &&!many.Contains("private01234")&&!many.Contains("Ещё ошибок")&&lookups==5&&many.Length<650,
            "bounded anonymous digest includes rare and equivalent causes");
        var alternate=full.Select(x=>x with{Title="other",Reason="other",Key="other",
            Kind=x.Kind.Contains("private01234")?"other-private":x.Kind}).ToArray();
        Lab.Require(SupportReport.Transfer(original with{Issues=alternate,Total=alternate.Length},_=>entry).Text==many,
            "changed private fields and opaque codes do not affect a grouped report");
        int examined=0;
        foreach(string value in samples)
        foreach(string field in new[]{"IMEI","ICCID","iMSI","S/N","EID","UDID","GUID","SerialNumber","Телефон","token","account","path"})
        foreach(string glue in new[]{" = ",": ","\t","\u00a0","／","\u0000"})
        {
            string data=field+glue+value;
            var source=original with{Message=data,Target=target with{Hardware=data},Interruption=data,
                Issues=[item with{Key=data,Title=data,Reason=data}]};
            var packet=entry with{Key=data,Notes=new(){{"sensitive",data}}};
            var action=doc with{Ticket=data,Action=data,Blockers=["SIM недоступна "+data],Notes=[data]};
            if(SupportReport.Transfer(source,_=>packet).Text!=transfer||
               SupportReport.Plan("rollback",target,action).Text!=plan||
               SupportReport.Failure("read",target,new AdapterException("space",data)).Text!=problem||
               SupportReport.Unconfirmed("apply",target,data,false).Text!=unresolved)
                throw new InvalidOperationException("nonpublic diagnostics changed output at "+examined);
            examined++;
        }
        Lab.Log($"Opaque input variants {examined} · exact output comparisons {examined*4}");
        foreach(string key in new[]{"MatchingID","ActivationCode","SM-DP+ Address","Authorization","DeviceName",
                "Serial Number","UDID2","session_id","номер SIM-карты","X-Apple-Device-ID","IMEI (SIM 2)","PairingRecord"})
        foreach(string sample in new[]{"FixtureOnlyVV","{\"value\":[\"FixtureOnlyVV\"]}","O'Brien FixtureOnlyVV",
                "wrong\nFixtureOnlyVV","\\\"FixtureOnlyVV\\\"","「FixtureOnlyVV」"})
        {
            string opaque=key+"="+sample;
            var failure=SupportReport.Failure("read",target,new AdapterException("space",opaque));
            var shown=EventDigest.Format([new ArchiveLine(opaque,"USB "+opaque,"error")]);
            if(failure.Text!=problem||shown.Contains("FixtureOnlyVV")||shown.Contains(opaque))
                throw new InvalidOperationException("untrusted event entered public data");
        }
        Lab.Log("72 nested or irregular inputs kept out of the report and event export");
        Lab.Require(transfer.Contains("Проверено 0 из 7")&&transfer.Contains("Без проверки 6")&&
            transfer.Contains("MTN_cy 73.0")&&plan.Contains("Линия недоступна"),"useful public labels remain");
        const string rejected="Результат не совпал с запросом";
        foreach(var result in new[]{original with{Total=1,Saved=1},original with{Total=-1},
            original with{Issues=null!},original with{Issues=[null!]},original with{Saved=int.MinValue}})
        {
            var text=SupportReport.Transfer(result,_=>entry).Text;
            Lab.Require(text.Contains(rejected)&&!text.Contains("MTN_cy")&&!text.Contains("Проверено"),
                "inconsistent transfer does not produce a public count");
        }
        foreach(var result in new[]{doc with{Notes=null!},doc with{Blockers=null!},doc with{Blockers=[null!]},
            doc with{Notes=[null!]}})
            Lab.Require(SupportReport.Plan("rollback",target,result).Text.Contains(rejected),
                "missing plan fields stop public summary");
    }
}
#endif
