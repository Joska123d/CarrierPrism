using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using CarrierPrism;
using CarrierPrism.Transfer;

// Synthetic local files and the explicitly generated examples, never a user's history.
internal static class Boundary
{
    static void Pass(string name,bool ok,string note)
    {
        if(!ok)throw new InvalidDataException(name);
        Console.WriteLine(name+" | "+note);
    }
    static void Reject(string name,Func<object> test,string note,Fault? wanted=null)
    {
        try{test();}
        catch(Rejected e)when(wanted==null||wanted==e.Reason){Pass(name,true,note+" · "+e.Reason);return;}
        throw new InvalidDataException("unexpected acceptance · "+name);
    }
    static void Denied(string name,Action test,string note)
    {
        try{test();}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException)
        {Pass(name,true,note+" · "+e.GetType().Name);return;}
        throw new InvalidDataException("unexpected success · "+name);
    }
    static byte[] Frame(byte[] json)=>[.. "CPRX/1\n"u8,.. SHA256.HashData(json),..json];

    public static void Run(string root)
    {
        var folder=Directory.CreateTempSubdirectory("CrossLab-");
        try{Catalogs(root,folder.FullName);History(folder.FullName);}
        finally{folder.Delete(true);}
    }

    static void Catalogs(string root,string folder)
    {
        byte[] Bytes(string shortName)=>File.ReadAllBytes(Path.Combine(root,shortName+".cprx"));
        var pair=Bytes("Pair");var tablet=Bytes("Tablet");
        var first=ReferenceReview.Parse(pair);
        Pass("manifest",first.Count==2&&first.LocalRows==0&&first.Length==pair.Length,
            $"строк {first.Count} · {first.Length} байт · UTC {first.Document.CreatedUtc} · SHA-256 {first.Sha256}");
        var all=ReferenceReview.Parse(Bytes("Full"));
        var sets=ReferenceReview.Samples(all);
        Pass("expanded",sets.Length==19&&all.Count==12183&&all.LocalRows==0&&sets.Select(s=>s.Target.Product).Distinct().Count()>10,
            $"каталогов {sets.Length} · моделей {sets.Select(s=>s.Target.Product).Distinct().Count()} · строк {all.Count} · неизвестных строк {all.LocalRows}");
        var sample=ReferenceReview.Samples(first).Single();
        var a=Library.Profiles(sample,"25020").Single();var b=Library.Profiles(sample,"=MobiCom_mn").Single();
        var diff=Library.Compare(a,b,true);
        Pass("common",a.Name=="Tele2_ru"&&b.Name=="MobiCom_mn"&&diff.Length>0&&Library.Compare(a,b,false).Length==31,
            sample.Title+" · "+a.Name+" "+a.Version+" и "+b.Name+" "+b.Version+" · индексы различий "+string.Join(",",diff));
        var both=Library.Profiles(sets[0],"@CY =MTN_cy");
        Pass("bundled",both.Length==2&&both.Single(x=>x.Bundled).Version=="72.0"&&both.Single(x=>!x.Bundled).Version=="73.0",
            "MTN_cy 72.0 из комплекта, MTN_cy 73.0 из каталога");
        var ios=sets.Where(s=>s.Target.Build=="24D5036h").ToArray();
        Pass("os",ios.Any(s=>s.Target.Product.StartsWith("iPad"))&&ios.Any(s=>s.Target.Product.StartsWith("iPhone"))&&
            ios.All(s=>s.Title.Contains("27.4 beta 1 (24D5036h)")),"24D5036h · отдельные наборы "+string.Join(", ",ios.Select(s=>s.Target.Product)));
        var bad=(byte[])pair.Clone();bad[^1]^=1;
        Reject("integrity",()=>ReferenceReview.Parse(bad),"инвертирован последний бит",Fault.Changed);
        JsonNode Doc()=>JsonNode.Parse(pair.AsSpan(39))!;
        JsonNode Set(JsonNode doc)=>doc["data"]!["snapshots"]![0]!;
        JsonNode Item(JsonNode doc)=>Set(doc)["files"]![0]!;
        static byte[] Repack(JsonNode node)=>Frame(JsonSerializer.SerializeToUtf8Bytes(node));
        byte[] Change(Action<JsonNode> edit)
        {
            var j=Doc();edit(j);return Repack(j);
        }
        Reject("schema",()=>ReferenceReview.Parse(Change(d=>d["format"]=2)),"неизвестный формат с пересчитанной суммой",Fault.Unsupported);
        Reject("fields",()=>ReferenceReview.Parse(Change(d=>d["data"]!["fields"]![0]=d["data"]!["fields"]![5]!.DeepClone())),
            "заголовок VoLTE подменён названием другого поля",Fault.Unsupported);
        Reject("tamper",()=>ReferenceReview.Parse(Change(d=>Item(d)["values"]![0]="Выключено"==Item(d)["values"]![0]!.GetValue<string>()?"Включено":"Выключено")),
            "допустимое значение другого профиля в известной строке, сумма пересчитана",Fault.UnknownRow);
        Reject("extra",()=>ReferenceReview.Parse(Change(d=>Set(d)["commands"]="PRIVATE_MARKER")),
            "незапрашиваемый ключ команд",Fault.Corrupt);
        var duplicate=Encoding.UTF8.GetString(pair,39,pair.Length-39).Replace("\"format\":1,","\"format\":1,\"format\":1,");
        Reject("duplicate-property",()=>ReferenceReview.Parse(Frame(Encoding.UTF8.GetBytes(duplicate))),"повтор ключа format",Fault.Corrupt);
        Reject("duplicate-row",()=>ReferenceReview.Parse(Change(d=>Set(d)["files"]!.AsArray().Add(Item(d).DeepClone()))),
            "две записи с одинаковым ключом",Fault.Corrupt);
        Reject("duplicate-target",()=>ReferenceReview.Parse(Change(d=>d["data"]!["snapshots"]!.AsArray().Add(Set(d).DeepClone()))),
            "каталог той же модели и сборки повторён",Fault.Corrupt);
        Reject("hidden",()=>ReferenceReview.Parse(Frame([..pair[39..],32,32,32,10])),"данные за канонической записью",Fault.Corrupt);
        void Future(JsonNode d)
        {
            var target=Set(d)["target"]!;
            target["version"]="28.0";target["build"]="25A123";
            Set(d)["title"]="iPhone 17 Pro · iOS 28.0 (25A123)";
            Item(d)["version"]="80.0";
        }
        void MismatchedArchive(JsonNode d)
        {
            var known=Library.Archive.For("iPhone18,1").Single(x=>x.Build=="24D5036l");
            var target=Set(d)["target"]!;
            target["version"]=known.Release.Version;target["build"]=known.Build;
            Set(d)["title"]=known.Title;
        }
        Reject("known-archive",()=>ReferenceReview.Parse(Change(MismatchedArchive)),
            "те же имена из 24B156 не принимаются за верные для 24D5036l",Fault.UnknownRow);
        var actual=ReferenceReview.Parse(Change(d=>{
            MismatchedArchive(d);
            var page=Library.Archive.For("iPhone18,1").Single(c=>c.Build=="24D5036l");
            var list=Set(d)["files"]!.AsArray();
            foreach(var entry in list)
            {
                var f=Library.Archive.Find(page,entry!["name"]!.GetValue<string>())!;
                entry["version"]=f.Version;
                entry["international"]=f.International;
                entry["values"]=JsonSerializer.SerializeToNode(f.Values);
            }
        }));
        Pass("known-confirmed",actual.LocalRows==0&&actual.Count==2&&
            ReferenceReview.Samples(actual)[0].Files.All(r=>r.Notes?.Length==31),
            "точное совпадение вне 19 примеров сверено по архиву, подмена сборки выше отклонена");
        var futureBytes=Change(Future);
        var future=ReferenceReview.Parse(futureBytes);
        Pass("future",future.LocalRows==2&&ReferenceReview.Samples(future)[0].Target.Build=="25A123"&&
            ReferenceReview.Samples(future)[0].Files.All(r=>r.Notes==null),
            "синтетическая iOS 28.0 (25A123) · 2 локальные строки, 0 совпадений с эталоном");
        Reject("board",()=>ReferenceReview.Parse(Change(d=>{Future(d);Set(d)["target"]!["hardware"]="V64AP";})),
            "будущая сборка для iPhone 17 Pro с чужой платой",Fault.UnknownRow);
        Reject("private",()=>ReferenceReview.Parse(Change(d=>{Future(d);Item(d)["values"]![16]="PRIVATE_PHONE_000";})),
            "новое значение подписи сети с личным маркером",Fault.UnknownRow);
        Reject("wrong-column",()=>ReferenceReview.Parse(Change(d=>{Future(d);Item(d)["values"]![0]="Сотовая сеть";})),
            "значение другого поля вместо признака VoLTE",Fault.UnknownRow);
        Reject("unlisted",()=>ReferenceReview.Parse(Change(d=>{Future(d);Item(d)["name"]="Fictional_bundle";})),
            "неизвестное имя профиля в будущем наборе",Fault.UnknownRow);

        var path=Path.Combine(folder,"Справочник.CPRX");
        ReferencePack.SaveNew(path,pair);
        Denied("no-overwrite",()=>ReferencePack.SaveNew(path,tablet),"запись поверх выбранного файла запрещена");
        var store=new ReferenceStore(Path.Combine(folder,"набор"));
        var initial=store.Load();
        var p=store.PreviewFile(path,initial.Token);
        Pass("before",!File.Exists(store.StatePath)&&p.Info?.Sha256==first.Sha256&&File.ReadAllBytes(path).SequenceEqual(pair),
            "после просмотра нет контейнера, сохранён исходный SHA-256");
        File.WriteAllBytes(path,tablet);
        var s1=store.Apply(p);
        Pass("snapshot",s1.Active?.Sha256==first.Sha256&&store.Load().Active?.Sha256==first.Sha256,
            "между просмотром и применением исходный файл заменён, применён только просмотренный набор");
        var previous=store.Previous(s1.Token);
        Pass("builtin",previous.Returning&&previous.Info==null,"первый возврат ведёт к встроенным каталогам");
        var same=store.Apply(store.PreviewFile(Path.Combine(root,"Pair.cprx"),s1.Token));
        Pass("idempotent",same.Token==s1.Token&&store.Previous(same.Token).Info==null,"повторное применение не заменяет точку возврата");
        var second=store.PreviewFile(path,s1.Token);
        second.Bytes![^1]^=1;
        Reject("candidate",()=>store.Apply(second),"изменены байты в памяти после предпросмотра",Fault.Changed);
        var s2=store.Apply(store.PreviewFile(path,s1.Token));
        Reject("stale",()=>store.Apply(previous),"из другого окна уже применён новый набор",Fault.Stale);
        var restart=new ReferenceStore(Path.Combine(folder,"набор"));
        var before=restart.Load();
        var restored=restart.Apply(restart.Previous(before.Token));
        Pass("rollback",before.Active?.Count==1&&before.Token==s2.Token&&restored.Active?.Sha256==first.Sha256&&
            restart.Previous(restored.Token).Info?.Count==1,"после повторного открытия iPad → точная пара iPhone → доступен возврат к iPad");
        var token=restored.Token;
        var proposal=store.PreviewFile(path,token);
        if(OperatingSystem.IsWindows())
        {
            using(var locked=new FileStream(store.StatePath,FileMode.Open,FileAccess.Read,FileShare.Read))
                Denied("commit-locked",()=>store.Apply(proposal),"Windows удерживает старый контейнер без разрешения замены");
            Pass("intact",store.Load().Token==token&&!Directory.EnumerateFiles(Path.GetDirectoryName(store.StatePath)!,"*.part").Any(),
                "после отказа старый контейнер цел, временных файлов нет");
        }
        var raw=File.ReadAllBytes(store.StatePath);raw[^1]^=1;
        File.WriteAllBytes(store.StatePath,raw);
        Reject("backup-damage",()=>store.Load(),"повреждён хвост резервного слота, контейнер отклонён целиком",Fault.Changed);
        Reject("blocked-overwrite",()=>store.Apply(proposal),"повреждённый контейнер не затёрт при повторном применении",Fault.Changed);
        Pass("no-device",!Directory.EnumerateDirectories(folder,"Data",SearchOption.AllDirectories).Any(),
            "файлы смены набора не создали рабочую папку Data");
    }

    static void History(string folder)
    {
        HistoryBoundary.Check(folder);
    }
}
