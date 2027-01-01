using CarrierPrism;
using CarrierPrism.Transfer;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class HistoryBoundary
{
    static void Pass(string name,bool check,string message)
    {
        if(!check)throw new InvalidDataException(name);
        Console.WriteLine(name+" | "+message);
    }
    static void ExpectIO(string name,Action action,string message)
    {
        try{action();}catch(Exception e)when(e is IOException or UnauthorizedAccessException)
        {Pass(name,true,message+" · "+e.GetType().Name);return;}
        throw new InvalidDataException(name);
    }
    static string A=>new('a',64);
    static string B=>new('b',64);
    static object Row(int slot,string name)=>new{slot=slot==1?"kOne":"kTwo",plmn="25020",bundle=name+".bundle"};
    static byte[] Json(object obj)=>JsonSerializer.SerializeToUtf8Bytes(obj);
    public static byte[] Plan(string profile)=>Json(new{before=A,after=B,slots=new[]{Row(1,profile)}});
    static string[] Inspect(string leaf,byte[] content,string enTitle,string[]? expected=null)
    {
        var ru=ImportedHistory.Inspect(leaf,content,false);
        var en=ImportedHistory.Inspect(leaf,content,true);
        string text=string.Join("|",ru.Title,ru.Detail,en.Title,en.Detail,string.Join(",",ru.Packages),string.Join(",",en.Packages));
        if(en.Title!=enTitle||!ru.Packages.SequenceEqual(expected??[])||!en.Packages.SequenceEqual(expected??[])||
            text.Contains("PRIVATE")||text.Contains("25020")||text.Contains(A)||text.Contains(B)||
            enTitle is not ("File too large" or "Unrecognized format")&&(!ru.Detail.Contains("AirLift")||!en.Detail.Contains("AirLift")))
            throw new InvalidDataException("Title mismatch or unsuitable output · "+en.Title);
        return [ru.Title,en.Title];
    }
    public static void Check(string folder)
    {
        string directory=folder;
        while(directory.Length<310)directory=Path.Combine(directory,"Проверка длинного пути");
        Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"PLAN.JSON");
        byte[] source=[0xef,0xbb,0xbf,..Plan("MTN_cy")];
        File.WriteAllBytes(path,source);
        byte[] read=new byte[ImportedHistory.Limit+1];
        (string Leaf,int Length) Open(string path)=>MainWindow.ReadRecord(path,read).GetAwaiter().GetResult();
        var key=Open(path);
        string summary=Inspect(key.Leaf,read[..key.Length],"Profile assignment plan",["MTN_cy"])[0];
        Pass("long-path",key.Length==source.Length&&key.Leaf=="plan.json"&&File.ReadAllBytes(path).SequenceEqual(source),
            $"{path.Length} знаков · UTF-8 BOM · имя в верхнем регистре · {summary}");
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
            ExpectIO("history-busy",()=>Open(path),"файл занят без права чтения");
        var alias=Path.Combine(directory,"unexpected.json");
        File.WriteAllBytes(alias,source);
        using(var file=new FileStream(alias,FileMode.Open,FileAccess.Read,FileShare.None))
            Pass("filename",Open(alias)==("",0),"неразрешённое имя отклонено до открытия занятого файла");
        ExpectIO("unc",()=>ReferencePack.Local(@"\\outside.invalid\example\plan.json"),"сетевой путь отвергнут до открытия");
        if(OperatingSystem.IsWindows())ExpectIO("stream",()=>ReferencePack.Local(path+":plan.json"),"дополнительный поток NTFS отклонён");
        byte[] exact=new byte[ImportedHistory.Limit];Array.Fill<byte>(exact,32);source.CopyTo(exact,0);
        File.WriteAllBytes(path,exact);var edge=Open(path);
        Inspect(edge.Leaf,read[..edge.Length],"Profile assignment plan",["MTN_cy"]);
        File.WriteAllBytes(path,[..exact,32]);var over=Open(path);
        var large=Inspect(over.Leaf,read,"File too large");
        Pass("history-size",edge.Length==131072&&over.Length==131073,"131 072 байта принимаются · при следующем байте "+large[0]);
        File.WriteAllBytes(path,[]);
        ExpectIO("empty",()=>Open(path),"нулевая длина не считается завершённой операцией");
        const string no="Unrecognized format";
        Inspect("plan.json",source[..^3],no);
        Inspect("plan.json",[0x7b,0x22,0xff,0x22,0x3a,0x31,0x7d],no);
        var dup=Encoding.UTF8.GetString(Plan("MTN_cy")).Replace("\"slot\":\"kOne\"","\"slot\":\"kTwo\",\"slot\":\"kOne\"");
        Inspect("plan.json",Encoding.UTF8.GetBytes(dup),no);
        Pass("json",true,"обрыв структуры, неверный UTF-8 и повтор поля slot не дают карточку профиля");
        var removal=Inspect("plan.json",Json(new{before=A,after=B,action="remove-imsi",removed=1,sims="2"}),"Removal plan");
        var noRemoval=Inspect("plan.json",Json(new{before=A,after=B,action="remove-imsi",removed=0,sims="all"}),"No changes planned");
        Pass("removal",removal[0]!=noRemoval[0],removal[0]+" · "+noRemoval[0]+" · без подтверждения текущего состояния AirLift");
        byte[] unknown=Json(new{before=A,after=B,slots=new[]{Row(1,"BootstrapCAM_ATT_US"),Row(2,"PRIVATE_192837465")}});
        Inspect("plan.json",unknown,"Profile assignment plan",["BootstrapCAM_ATT_US"]);
        Pass("canonical",true,"каноническое имя BootstrapCAM_ATT_US из дополнительных каталогов сохранено, личное имя скрыто в обоих языках");
        Inspect("plan.json",Json(new{before=A,after=B,slots=new[]{Row(1,"MTN_cy"),Row(1,"Tele2_ru")}}),no);
        Inspect("result.json",source,no);
        Pass("ambiguity",true,"две записи одной линии и план под именем результата не интерпретируются");
        var result=JsonNode.Parse(Json(new{catalog_verified=true,installation=new{ipcc_installation_completed=true},
            slots=new[]{new{slot="kOne",plmn="25020",expected="MTN_cy.bundle",selected="MTN_cy.bundle",verified=true}}}))!;
        var success=Inspect("result.json",Json(result),"Profile check result",["MTN_cy"]);
        result["rolled_back"]=true;
        var back=Inspect("result.json",Json(result),"Rollback recorded",["MTN_cy"]);
        Pass("historical",success[0]!=back[0],success[0]+" · "+back[0]+" · в обоих случаях только исторические данные");
        result["rolled_back"]=false;
        result["slots"]![0]!["expected"]=null;
        var target=Inspect("result.json",Json(result),"Unconfirmed result",["MTN_cy"]);
        Pass("no-target",true,"при verified=true и неизвестном ожидаемом профиле · "+target[0]);
        result["slots"]![0]!["expected"]="MTN_cy.bundle";
        result["installation"]!["log_error"]="PRIVATE_ERROR";
        var log=Inspect("result.json",Json(result),"Unconfirmed result",["MTN_cy"]);
        result["installation"]!["log_error"]=null;
        result["installation"]!["ipcc_installation_completed"]=false;
        Inspect("result.json",Json(result),"Unconfirmed result",["MTN_cy"]);
        Pass("unfinished",true,"ошибка ведения журнала и отдельно незавершённое действие дают статус «"+log[0]+"» без исходного текста");
        result["installation"]!["ipcc_installation_completed"]=true;
        result["installation"]!["unknown_operation"]=true;
        Inspect("result.json",Json(result),no);
        Pass("unknown-result",true,"неизвестное поле вложенного результата не позволяет показать успешное завершение");
        var journal=JsonNode.Parse(Json(new{schema=1,udid_hash=A,target="/var/mobile/Library/Carrier Bundles/iPad",
            source="PRIVATE",link="PRIVATE",exported="PRIVATE",payload_hash=(string?)null,phase="created",complete=false}))!;
        var incomplete=Inspect("journal.json",Json(journal),"Stage completion unknown");
        journal["phase"]="placement-observed";journal["complete"]=true;
        var stage=Inspect("journal.json",Json(journal),"Stage completed");
        journal["complete"]=false;Inspect("journal.json",Json(journal),no);
        Pass("stage",true,incomplete[0]+" · "+stage[0]+" · противоречие между фазой и complete отклонено");
        journal["phase"]="backup-saved";journal["requires_recovery"]=true;
        var needs=Inspect("journal.json",Json(journal),"Recovery was needed");
        journal["requires_recovery"]=false;journal["books_restored"]=true;journal["recovered_by"]="   ";
        Inspect("journal.json",Json(journal),no);
        journal["recovered_by"]="PRIVATE";
        var fixedRecord=Inspect("journal.json",Json(journal),"Stage recovery recorded");
        Pass("journal-fix",true,needs[0]+" · "+fixedRecord[0]+" · пробельная отметка отклонена, данные не выведены");
        journal["installation"]=true;Inspect("journal.json",Json(journal),no);
        Pass("mixed",true,"журнал с дополнительным действием установки отклонён");
    }
}
