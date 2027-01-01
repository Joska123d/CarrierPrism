using System.Text;
using System.Text.Json;

namespace CarrierPrism;

// Only inspect the supplied bytes. The caller owns the buffer. No storage,
// device lookup, profile actions or arbitrary strings are exposed by this API.
internal static class ImportedHistory
{
    enum Entry
    {
        Unsupported,TooLarge,Plan,RemovePlan,NoRemoval,Result,Unconfirmed,Rollback,
        Stage,Interrupted,RecoveryNeeded,Recovered
    }
    sealed record Summary(Entry Type,string[] Packages,bool Skipped=false);
    public const int Limit=128*1024;
    static readonly Lazy<HashSet<string>> Known=new(()=>ReferenceReview.Names()
        .Where(SafeName).ToHashSet(StringComparer.Ordinal));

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
    static readonly UTF8Encoding StrictUtf8=new(false,true);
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

    static Summary Parse(string name,ReadOnlyMemory<byte> data)
    {
        if(!Filename(name))return Reject();
        if(data.Length>Limit)return Reject(Entry.TooLarge);
        try
        {
            if(data.Span.StartsWith("\uFEFF"u8))data=data[3..];
            _=StrictUtf8.GetCharCount(data.Span);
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
                   !Shape(installation,"ipcc_installation_completed","log_error","nr_data_verified")||
                   installation.TryGetProperty("nr_data_verified",out var nr)&&!Boolean(nr)||
                   installation.TryGetProperty("log_error",out var error)&&error.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)||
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
                expected.ValueKind==JsonValueKind.Null||!expected.ValueEquals(selected.GetString()))uncertain=true;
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
        if(!Shape(root,"schema","target","phase","payload_hash","udid_hash","complete","source","link","exported",
               "requires_recovery","books_restored","recovered_by","operation_error")||
            root.TryGetProperty("operation_error",out var error)&&error.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)||
            !Number(Get(root,"schema"),out int v)||v!=1||!Hex(Get(root,"udid_hash"))||
            !(Is(target,"/var/mobile/Library/Carrier Bundles/iPhone")||Is(target,"/var/mobile/Library/Carrier Bundles/iPad"))||
            !Boolean(complete)||stage.ValueKind!=JsonValueKind.String||
            stage.GetString() is not ("created" or "staging" or "host-started" or "export-check" or
                "recovery-final-authorized" or "original-exported" or "backup-saved" or "final-authorized" or "placement-observed")||
            complete.GetBoolean()!=Is(stage,"placement-observed")||
            Get(root,"payload_hash").ValueKind!=JsonValueKind.Null&&!Hex(Get(root,"payload_hash"))||
            root.TryGetProperty("slots",out _)||root.TryGetProperty("action",out _))return Reject();
        foreach(string field in new[]{"source","link","exported"})
            if(Get(root,field).ValueKind!=JsonValueKind.String||string.IsNullOrWhiteSpace(Get(root,field).GetString()))return Reject();
        var recovery=Get(root,"requires_recovery");
        var books=Get(root,"books_restored");
        if(recovery.ValueKind!=JsonValueKind.Undefined&&!Boolean(recovery)||
           books.ValueKind!=JsonValueKind.Undefined&&!Boolean(books))return Reject();
        if(root.TryGetProperty("recovered_by",out var resolved))
            return resolved.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(resolved.GetString())&&books.ValueKind==JsonValueKind.True&&
                recovery.ValueKind!=JsonValueKind.True?new(Entry.Recovered,[]):Reject();
        if(recovery.ValueKind==JsonValueKind.True||books.ValueKind==JsonValueKind.False)return new(Entry.RecoveryNeeded,[]);
        return new(complete.GetBoolean()?Entry.Stage:Entry.Interrupted,[]);
    }

    public static (string Title,string Detail,string[] Packages) Inspect(
        string leaf, ReadOnlyMemory<byte> data, bool english)
    {
        // Leaf names only. Do not recover a basename from a path or a URL.
        var info=leaf is {Length: >=9 and <=12} && leaf.All(c=>char.IsAsciiLetter(c)||c=='.')
            ?Parse(leaf.ToLowerInvariant(),data):Reject();
        string T(string ru,string en)=>english?en:ru;
        var (title,detail)=info.Type switch
        {
            Entry.Plan=>(T("План назначения профилей","Profile assignment plan"),
                T("Файл составлен до записи. Указанные профили могли не примениться.",
                  "This plan was saved before the operation. The listed profiles may never have been applied.")),
            Entry.RemovePlan=>(T("План снятия привязок","Removal plan"),
                T("CarrierSIM запланировал снятие привязок по IMSI. Выполнение не подтверждено.",
                  "CarrierSIM planned to remove IMSI assignments. This file does not show whether it did so.")),
            Entry.NoRemoval=>(T("План без изменений","No changes planned"),
                T("План CarrierSIM не предусматривал снятия привязок по IMSI.",
                  "CarrierSIM did not plan to remove any IMSI assignments.")),
            Entry.Result=>(T("Результат проверки профилей","Profile check result"),
                T("По записи CarrierSIM проверка профилей прошла в момент операции. Позднее настройки могли измениться.",
                  "CarrierSIM recorded a successful profile check at the time of the operation. Settings may have changed since.")),
            Entry.Unconfirmed=>(T("Неподтверждённый результат","Unconfirmed result"),
                T("Файл не подтверждает успешную установку всех профилей. Среди упомянутых пакетов могут быть как ожидаемые, так и выбранные.",
                  "This record does not confirm that all profiles were applied. It may mention both expected and selected packages.")),
            Entry.Rollback=>(T("В файле отмечен откат","Rollback recorded"),
                T("Упомянутые пакеты относятся к попытке до отката. Этот файл не указывает, какой профиль активен сейчас.",
                  "The packages refer to the attempt before rollback. This file does not identify the currently active profile.")),
            Entry.Stage=>(T("Этап завершён","Stage completed"),
                T("Журнал подтверждает только один этап. Итог всей операции неизвестен.",
                  "The journal marks one stage as complete. The overall outcome is unknown.")),
            Entry.Interrupted=>(T("Завершение этапа не отмечено","Stage completion unknown"),
                T("В журнале нет отметки об окончании этапа. Дальнейший ход операции неизвестен.",
                  "The journal does not show that the stage finished. Later events are unknown.")),
            Entry.RecoveryNeeded=>(T("Требовалось восстановление","Recovery was needed"),
                T("Запись относится к одному этапу. По ней нельзя узнать, потребовалось ли восстановление позднее.",
                  "This entry refers to one stage. It does not show whether recovery was still needed later.")),
            Entry.Recovered=>(T("Отмечено восстановление этапа","Stage recovery recorded"),
                T("В журнале отмечено восстановление одного этапа. Итоговый выбор профилей неизвестен.",
                  "The journal records recovery of one stage. The final choice of profiles is unknown.")),
            Entry.TooLarge=>(T("Слишком большой файл","File too large"),
                T("Выберите один исходный файл CarrierSIM размером до 128 КБ.",
                  "Choose one original CarrierSIM record no larger than 128 KB.")),
            _=>(T("Формат не распознан","Unrecognized format"),
                T("Нужен один исходный файл CarrierSIM в UTF-8. Поддерживаются plan.json, result.json и journal.json.",
                  "Choose one original UTF-8 CarrierSIM file named plan.json, result.json or journal.json."))
        };
        if(info.Skipped)detail+=T(" Названия вне встроенного справочника скрыты.",
                                    " Names outside the built-in guide are hidden.");
        if(info.Type is not (Entry.TooLarge or Entry.Unsupported))
            detail+=T(" История CarrierSIM не показывает, осталась ли привязка AirLift на устройстве.",
                      " CarrierSIM history cannot tell whether an AirLift assignment remains on the device.");
        return (title,detail,info.Packages);
    }

    public static void SelfTest()
    {
        const string marker="HIDDEN_FIELD_123456789012345";
        string a=new('a',64), b=new('b',64);
        var plan=Encoding.UTF8.GetBytes($$"""
            {"before":"{{a}}","after":"{{b}}","slots":[
            {"slot":"kOne","plmn":"25020","bundle":"MTN_cy.bundle"},
            {"slot":"kTwo","plmn":"25002","bundle":"{{marker}}.bundle"}]}
            """);
        var result=Encoding.UTF8.GetBytes($$"""
            {"catalog_verified":true,"installation":{"ipcc_installation_completed":true},
             "slots":[{"slot":"kOne","plmn":"25020","expected":"MTN_cy.bundle",
             "selected":"MTN_cy.bundle","verified":true}],"rolled_back":true}
            """);
        var log=Encoding.UTF8.GetBytes($$"""
            {"schema":1,"udid_hash":"{{a}}","target":"/var/mobile/Library/Carrier Bundles/iPad",
             "source":"{{marker}}","link":"x","exported":"y","payload_hash":null,"phase":"created","complete":false}
            """);
        foreach(bool english in new[]{false,true})
        {
            var p=Inspect("plan.json",plan,english);
            var r=Inspect("result.json",result,english);
            var j=Inspect("journal.json",log,english);
            if(p.Packages is not ["MTN_cy"] || r.Packages is not ["MTN_cy"] || j.Packages.Length!=0 ||
               !r.Title.Contains(english?"Rollback":"откат") || p.Title==j.Title ||
               Inspect("result.json",plan,english).Packages.Length!=0 ||
               Inspect("x/plan.json",plan,english).Packages.Length!=0 ||
               Inspect("plan.json",new byte[Limit+1],english).Packages.Length!=0)
                throw new InvalidDataException("CarrierSIM history check failed.");
            foreach(var s in new[]{p,r,j})
                if(!s.Detail.Contains("AirLift")||s.Detail.Contains(marker)||s.Title.Contains(marker)||
                    s.Detail.Contains("25020")||s.Detail.Contains(a))
                    throw new InvalidDataException("Unsafe CarrierSIM history summary.");
        }
    }
}

