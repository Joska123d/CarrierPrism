using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One file voluntarily selected by the user. Nothing from this reader enters a
// device command, the recovery plan, clipboard, support report or local storage.
// CarrierSIM's carrier.py writes plan.json before the operation and may subsequently
// replace result.json after a rollback. A stage journal covers only one step.
internal static class AssignmentHistory
{
    internal enum Entry
    {
        Unreadable,Unsupported,TooLarge,Plan,RemovePlan,NoRemoval,Result,Unconfirmed,Rollback,
        Stage,Interrupted,RecoveryNeeded,Recovered
    }
    internal sealed record Summary(Entry Type,string[] Packages,bool Skipped=false);
    internal const int Limit=128*1024;
    static readonly Lazy<HashSet<string>> Known=new(()=>Handbook.Examples.Snapshots
        .SelectMany(s=>s.Files).Select(f=>f.Name).Where(SafeName).ToHashSet(StringComparer.Ordinal));

    static bool SafeName(string name)
    {
        if(name.Length is 0 or >80||!name.Any(char.IsAsciiLetter))return false;
        int digits=0;
        foreach(char c in name)
        {
            if(!char.IsAsciiLetterOrDigit(c)&&c is not '_' and not '-')return false;
            digits=char.IsAsciiDigit(c)?digits+1:0;
            if(digits>=4)return false;
        }
        return true;
    }

    static Summary Reject(Entry error=Entry.Unsupported)=>new(error,[]);
    static bool Filename(string leaf)=>leaf is "plan.json" or "result.json" or "journal.json";
    internal static Summary Read(string file)
    {
        try
        {
            if(file.Length<7||!char.IsAsciiLetter(file[0])||file[1]!=':'||file[2]!='\\'||file.AsSpan(2).Contains(':')||
               file.Contains('/')||!Filename(Path.GetFileName(file).ToLowerInvariant())||
               new DriveInfo(file[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))return Reject(Entry.Unreadable);
            var path=Path.GetFullPath(file);
            if(!StringComparer.OrdinalIgnoreCase.Equals(file,path))return Reject(Entry.Unreadable);
            AdapterFiles.RequireLocal(path,false);
            if((File.GetAttributes(path)&(FileAttributes.Offline|FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
                return Reject(Entry.Unreadable);
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.SequentialScan);
            AdapterFiles.RequirePrivate(stream);
            if(stream.Length>Limit)return Reject(Entry.TooLarge);
            if(stream.Length==0)return Reject();
            var data=new byte[(int)stream.Length];
            try
            {
                stream.ReadExactly(data);
                if(stream.Length!=data.Length)return Reject(Entry.Unreadable);
                return Parse(Path.GetFileName(path).ToLowerInvariant(),data);
            }
            finally{Array.Clear(data);}
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException or
            NotSupportedException or System.Security.SecurityException){return Reject(Entry.Unreadable);}
    }

    static bool Boolean(JsonElement value)=>value.ValueKind is JsonValueKind.True or JsonValueKind.False;
    static JsonElement Get(JsonElement obj,string key)=>obj.TryGetProperty(key,out var v)?v:default;
    static bool Is(JsonElement value,string text)=>value.ValueKind==JsonValueKind.String&&value.ValueEquals(text);
    static bool Shape(JsonElement obj,params ReadOnlySpan<string> keys)
    {
        if(obj.ValueKind!=JsonValueKind.Object)return false;
        foreach(var p in obj.EnumerateObject())if(!keys.Contains(p.Name))return false;
        return true;
    }
    static bool Hex(JsonElement value)=>value.ValueKind==JsonValueKind.String&&value.GetString() is {Length:64} s&&
        s.All(char.IsAsciiHexDigit);
    static bool Number(JsonElement value,out int n)
    {
        n=0;
        return value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out n)&&n>=0;
    }

    internal static Summary Parse(string name,ReadOnlyMemory<byte> data)
    {
        if(!Filename(name))return Reject();
        if(data.Length>Limit)return Reject(Entry.TooLarge);
        try
        {
            if(data.Span.StartsWith("\uFEFF"u8))data=data[3..];
            using var json=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=12,AllowDuplicateProperties=false});
            var top=json.RootElement;
            if(top.ValueKind!=JsonValueKind.Object)return Reject();
            if(name=="journal.json")return Journal(top);
            bool plan=name=="plan.json";
            if(plan)
            {
                if(!Hex(Get(top,"before"))||!Hex(Get(top,"after")))return Reject();
                if(top.TryGetProperty("action",out var action))
                {
                    if(!Shape(top,"action","removed","sims","before","after")||!Is(action,"remove-imsi")||
                        !Number(Get(top,"removed"),out int n))return Reject();
                    if(top.TryGetProperty("sims",out var sims)&&!Is(sims,"all")&&
                        ((!Is(sims,"1")&&!Is(sims,"2"))||n>1))return Reject();
                    return new(n==0?Entry.NoRemoval:Entry.RemovePlan,[]);
                }
                if(!Shape(top,"slots","before","after"))return Reject();
            }
            else
            {
                var installation=Get(top,"installation");
                if(!Shape(top,"slots","catalog_verified","installation","rolled_back")||
                   Get(top,"catalog_verified").ValueKind!=JsonValueKind.True||installation.ValueKind!=JsonValueKind.Object||
                   !Boolean(Get(installation,"ipcc_installation_completed"))||
                   top.TryGetProperty("rolled_back",out var rolled)&&!Boolean(rolled))return Reject();
            }
            return Slots(top,plan);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException){return Reject();}
    }

    static Summary Slots(JsonElement root,bool plan)
    {
        var slots=Get(root,"slots");
        if(slots.ValueKind!=JsonValueKind.Array||slots.GetArrayLength() is <1 or >2)return Reject();
        var names=new List<string>();
        bool skipped=false;
        bool Package(JsonElement field)
        {
            if(field.ValueKind!=JsonValueKind.String||field.GetString() is not {} raw||
                !raw.EndsWith(".bundle",StringComparison.Ordinal)||raw.Length<=7)return false;
            // Keep the embedded canonical string only. Unknown names can contain private text.
            if(!Known.Value.TryGetValue(raw[..^7],out var safe))skipped=true;
            else if(!names.Contains(safe))names.Add(safe);
            return true;
        }

        int used=0;
        bool uncertain=!plan&&(Get(Get(root,"installation"),"ipcc_installation_completed").ValueKind!=JsonValueKind.True||
            Get(Get(root,"installation"),"log_error").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null));
        foreach(var row in slots.EnumerateArray())
        {
            if(plan?!Shape(row,"slot","plmn","bundle"):!Shape(row,"slot","plmn","expected","selected","verified"))return Reject();
            var slot=Get(row,"slot");
            int key=Is(slot,"kOne")?1:Is(slot,"kTwo")?2:0;
            var network=Get(row,"plmn");
            if(key==0||(used&key)!=0||network.ValueKind!=JsonValueKind.String||
                network.GetString() is not {Length:5 or 6} digits||!digits.All(char.IsAsciiDigit))return Reject();
            used|=key;
            if(plan)
            {
                if(!Package(Get(row,"bundle")))return Reject();
                continue;
            }
            var expected=Get(row,"expected");
            var selected=Get(row,"selected");
            var verified=Get(row,"verified");
            if(!Boolean(verified)||expected.ValueKind!=JsonValueKind.Null&&!Package(expected)||
                selected.ValueKind!=JsonValueKind.Null&&!Package(selected))return Reject();
            if(!verified.GetBoolean()||selected.ValueKind==JsonValueKind.Null||
                expected.ValueKind!=JsonValueKind.Null&&!expected.ValueEquals(selected.GetString()))uncertain=true;
        }
        var state=plan?Entry.Plan:Get(root,"rolled_back").ValueKind==JsonValueKind.True?Entry.Rollback:
            uncertain?Entry.Unconfirmed:Entry.Result;
        return new(state,[..names],skipped);
    }

    static Summary Journal(JsonElement root)
    {
        var target=Get(root,"target");
        var complete=Get(root,"complete");
        var stage=Get(root,"phase");
        if(!Number(Get(root,"schema"),out int v)||v!=1||!Hex(Get(root,"udid_hash"))||
            !(Is(target,"/var/mobile/Library/Carrier Bundles/iPhone")||Is(target,"/var/mobile/Library/Carrier Bundles/iPad"))||
            !Boolean(complete)||stage.ValueKind!=JsonValueKind.String||
            stage.GetString() is not ("created" or "staging" or "host-started" or "export-check" or
                "recovery-final-authorized" or "original-exported" or "backup-saved" or "final-authorized" or "placement-observed")||
            complete.GetBoolean()!=Is(stage,"placement-observed")||
            Get(root,"payload_hash").ValueKind!=JsonValueKind.Null&&!Hex(Get(root,"payload_hash"))||
            root.TryGetProperty("slots",out _)||root.TryGetProperty("action",out _))return Reject();
        foreach(string field in new[]{"source","link","exported"})
            if(Get(root,field).ValueKind!=JsonValueKind.String||Is(Get(root,field),""))return Reject();
        var recovery=Get(root,"requires_recovery");
        var books=Get(root,"books_restored");
        if(recovery.ValueKind!=JsonValueKind.Undefined&&!Boolean(recovery)||
           books.ValueKind!=JsonValueKind.Undefined&&!Boolean(books))return Reject();
        if(root.TryGetProperty("recovered_by",out var resolved))
            return resolved.ValueKind==JsonValueKind.String&&!Is(resolved,"")&&books.ValueKind==JsonValueKind.True&&
                recovery.ValueKind!=JsonValueKind.True?new(Entry.Recovered,[]):Reject();
        if(recovery.ValueKind==JsonValueKind.True||books.ValueKind==JsonValueKind.False)return new(Entry.RecoveryNeeded,[]);
        return new(complete.GetBoolean()?Entry.Stage:Entry.Interrupted,[]);
    }

    internal static string Description(Entry type)=>type switch
    {
        Entry.Plan=>Locale.Choose("План назначения профилей. Файл составлен до записи.","Profile assignment plan. This file was created before writing."),
        Entry.RemovePlan=>Locale.Choose("План снятия привязок по IMSI. Выполнение не подтверждено.","Plan to remove IMSI bindings. Completion is unconfirmed."),
        Entry.NoRemoval=>Locale.Choose("План снятия привязок по IMSI. В плане нет изменений.","IMSI removal plan. No changes were planned."),
        Entry.Result=>Locale.Choose("Результат проверки профилей в момент операции.","Profile check recorded at the time of the operation."),
        Entry.Unconfirmed=>Locale.Choose("Результат операции. Не все профили подтверждены.","Operation result. Some profiles were not confirmed."),
        Entry.Rollback=>Locale.Choose("В файле отмечен откат. Упомянутые пакеты относятся к попытке до отката.","Rollback recorded. The packages refer to the attempt before rollback."),
        Entry.Stage=>Locale.Choose("В журнале завершён один этап. Итог всей операции неизвестен.","One stage was marked complete. The overall result is unknown."),
        Entry.Interrupted=>Locale.Choose("В журнале нет отметки о завершении этапа.","The log does not show that this stage finished."),
        Entry.RecoveryNeeded=>Locale.Choose("В журнале отмечена необходимость восстановления на этом этапе. Дальнейший ход операции неизвестен.","The log indicates recovery was needed at this stage. Later events are unknown."),
        Entry.Recovered=>Locale.Choose("В журнале отмечено восстановление этапа. Какие профили выбрала система, неизвестно.","Stage recovery was recorded. The resulting profile selection is unknown."),
        Entry.TooLarge=>Locale.Choose("Размер файла превышает 128 КБ. Выберите один исходный файл журнала.","File exceeds 128 KB. Select a single original record."),
        Entry.Unreadable=>Locale.Choose("Выберите локальный plan.json, result.json или journal.json без ссылок. Проверьте доступ к файлу.","Choose a local plan.json, result.json or journal.json file without links. Check file access."),
        _=>Locale.Choose("Формат не распознан. Нужен исходный plan.json, result.json или journal.json из истории CarrierSIM. Архивы и другие форматы не поддерживаются.",
            "Unrecognized format. Choose an original CarrierSIM plan.json, result.json or journal.json file. Archives and other formats are unsupported.")
    };
}

internal sealed partial class ShellWindow
{
    ActionButton AssignmentReportButton()
    {
        var open=Btn("",style:"SecondaryButton");
        open.Name="AssignmentReport";
        Locale.Preserve(open);
        void Update()
        {
            SetButton(open,Locale.Choose("История CarrierSIM…","CarrierSIM history…"),"folder");
            open.Hint(Locale.Choose("Открыть один файл plan.json, result.json или journal.json. Только просмотр.",
                "Open one plan.json, result.json or journal.json file for viewing only."));
        }
        Update();
        open.Loaded+=(_,_)=>{Locale.Changed+=Update;Update();};
        open.Unloaded+=(_,_)=>Locale.Changed-=Update;
        open.Click+=(_,_)=>_=ReadAssignmentReport(open);
        return open;
    }

    static OpenFileDialog AssignmentFileDialog()=>new()
    {
        Title=Locale.Choose("Выберите один файл истории CarrierSIM","Choose one CarrierSIM history file"),
        Filter=Locale.Choose("История CarrierSIM","CarrierSIM history")+" (plan.json, result.json, journal.json)|plan.json;result.json;journal.json",
        AddToRecent=false,Multiselect=false,CheckFileExists=true,DereferenceLinks=false,RestoreDirectory=true
    };

    async Task<ReadOne.Response?> ChooseAssignmentFile(Func<bool> current)
    {
        var picker=AssignmentFileDialog();
        if(picker.ShowDialog(this)!=true||!current())return null;
        string file=picker.FileName;
        return await Task.Run(()=>ReadOne.Inspect(file));
    }

    Task ReadAssignmentReport(ActionButton open)=>WithReport(open,ChooseAssignmentFile);

    async Task WithReport(ActionButton open,Func<Func<bool>,Task<ReadOne.Response?>> choose)
    {
        bool retired=false;
        void Revoke()=>retired=true;
        bool Current()=>!retired&&current==Section.Recovery&&!closing&&!closed&&!writing&&!busy&&!waitingForClose&&
            !open.Retired&&open.IsVisible&&open.IsEnabled&&sheet.Active&&!sheet.Critical&&sheet.IsAncestorOf(open);
        if(!Current()||programFileDialog)return;
        var owner=connected;
        var rows=AssignmentReading.Capture(owner);
        var english=Locale.English;
        ReadOne.Response report;
        programFileDialog=true;
        Locale.Changed+=Revoke;
        try
        {
            if(await choose(Current) is not { } obtained)return;
            report=obtained;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException
            or System.Security.SecurityException)
        {
            report=new(ReadOne.Failure.Access);
        }
        finally{Locale.Changed-=Revoke;programFileDialog=false;}
        if(!Current()||Locale.English!=english)return;
        bool fresh=ReferenceEquals(connected,owner)&&rows()&&!filesOnly&&!trustPaused&&!adapterUncertain;
        ShowPriorRecord(report,fresh?owner:null);
    }

    void ShowAssignmentReport(AssignmentHistory.Summary report)
    {
        var body=Stack(Text(AssignmentHistory.Description(report.Type),15,"Ink",true,true));
        Locale.Preserve(body);
        bool error=report.Type is AssignmentHistory.Entry.Unreadable or AssignmentHistory.Entry.Unsupported or AssignmentHistory.Entry.TooLarge;
        if(!error)
        {
            if(report.Packages.Length!=0)
            {
                body.Put(Body(Locale.Choose("Пакеты, упомянутые в файле","Packages mentioned in the file")).Pad(0,14));
                foreach(var name in report.Packages)body.Put(Text(name,14,"AccentInk",true,true).Pad(0,4));
            }
            if(report.Skipped)body.Put(Body(Locale.Choose("Названия за пределами встроенного справочника скрыты.",
                "Names outside the built-in guide are hidden.")).Pad(0,8));
            body.Put(BoxedInfo(Locale.Choose("Это история из одного файла. Она не подтверждает текущую привязку SIM и не разрешает запись или сброс.",
                "This is a historical record from one file. It cannot confirm the current SIM binding or authorize a write or reset."),
                "info","Accent","Hint").Pad(0,14,0,0));
        }
        var close=Btn(Locale.Choose("Закрыть","Close"),sheet.Dismiss,style:"Primary");
        sheet.ShowContent(Locale.Choose("История CarrierSIM","CarrierSIM history"),body,[close],error?"warning":"folder",545,focus:close);
    }
}
