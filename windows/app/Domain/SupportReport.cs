using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CarrierSelector;

// Separate embedded public data from the live picker (USB, cached and online
// labels). A display string is not a trusted source for a public report.
internal static class BuiltInReleases
{
    static readonly Dictionary<string,IosChoice[]> Published=Read();
    // Consumers of the live model picker may replace its row arrays. The report
    // uses immutable release records from the original private dictionary.
    internal static readonly Dictionary<string,IosChoice[]> All=Published.ToDictionary(
        p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
    internal static IosChoice? PublishedChoice(string product,string version,string build)=>
        Published.GetValueOrDefault(product)?.FirstOrDefault(v=>v.Build==build&&v.Version==version);
    static Dictionary<string,IosChoice[]> Read()
    {
        using var stream=typeof(BuiltInReleases).Assembly.GetManifestResourceStream("CarrierSelector.Builds.json");
        return stream==null?[]:JsonSerializer.Deserialize<Dictionary<string,IosChoice[]>>(stream,JsonFormat.Options)??[];
    }
}

internal static class PublicVocabulary
{
    sealed record Labels(Dictionary<string,string> Models,HashSet<string> Packages);
    static readonly Lazy<Labels> Catalog=new(()=>
    {
        try
        {
            using var stream=typeof(PublicVocabulary).Assembly.GetManifestResourceStream("CarrierSelector.PublicLabels.json");
            if(stream!=null&&JsonSerializer.Deserialize<Labels>(stream,JsonFormat.Options) is {Models:not null,Packages:not null} labels)
                return labels;
        }
        catch(JsonException){}
        // Missing optional labels should never mask the original failure.
        return new([],[]);
    });

    internal static string? Model(string product)=>Catalog.Value.Models.GetValueOrDefault(product);
    internal static bool IsPackage(string name)=>Catalog.Value.Packages.Contains(name);
}

internal enum UsbPrompt { None, Unlock, Pending, Denied, Pairing }

// This is an allowlist, not a redactor. No log, raw exception, USB identity,
// operator, profile from a SIM, local file name, or UI text is ever appended.
// Only this type can produce the immutable preview and clipboard payload.
internal sealed partial class SupportReport
{
    internal static readonly string AppVersion=typeof(SupportReport).Assembly.GetName().Version!.ToString(3);
    internal UsbPrompt Prompt {get;private init;}
    internal bool NeedsUnlock=>Prompt==UsbPrompt.Unlock;
    internal string Stage {get;}
    internal string Text {get;}
    [GeneratedRegex(@"\A[1-9][0-9]\.[0-9]{1,2}(?:\.[0-9]{1,2})?\z",RegexOptions.CultureInvariant)]
    private static partial Regex NumericVersion();

    static string Device(Firmware target)
    {
        var product=target.Product??"";
        if(PublicVocabulary.Model(product) is not {} model)return "Устройство Apple";
        var known=BuiltInReleases.PublishedChoice(product,target.Version,target.Build);
        if(known!=null)return model+" · "+known.Describe(target.SystemName);
        // Keep a future dotted OS version, but never echo an unlisted build
        // or a mutable beta/RC label, even if it looks like a serial number.
        return target.Version is {Length:<=8} v&&NumericVersion().IsMatch(v)
            ?model+" · "+target.SystemName+" "+v:model;
    }
    static string Package(PackageData? row)
    {
        if(row is not {Source:"apple",Name:{Length:>0 and <=100}}||
            !PublicVocabulary.IsPackage(row.Name))return "Пакет";
        var name=row.Name;
        return row.Version is {Length:<=8} v&&NumericVersion().IsMatch(v)?name+" "+v:name;
    }
    static string Operation(string op)=>op switch
    {
        "hello"=>"Запуск программы", "probe"=>"Подключение по USB", "read"=>"Чтение по USB",
        "catalog"=>"Получение каталога Apple", "disk"=>"Проверка кеша",
        "download"=>"Загрузка профилей", "originals"=>"Сохранение ZIP",
        "archive_check"=>"Сверка ZIP с Apple", "archive_import"=>"Добавление в кеш",
        "compare_original"=>"Сверка файлов с Apple", "inventory"=>"Чтение хранилища",
        "delete"=>"Очистка кеша", "delete_profiles"=>"Удаление скачанных профилей", "versions"=>"Получение списка выпусков",
        "news"=>"Проверка выпусков ОС", "changes"=>"Сравнение каталогов",
        "bind"=>"Установка профилей", "restore"=>"Возврат исходного профиля",
        "reset"=>"Сброс привязки", "updates"=>"Проверка обновлений профилей",
        "return_files"=>"Проверка файлов для возврата",
        "rollback"=>"Откат обновления", "apply"=>"Изменение привязок",
        "journal"=>"Журнал", "settings"=>"Настройки", "app_release"=>"Проверка обновлений CarrierPrism",
        ""=>"Сведения о программе", _=>"Работа программы"
    };
    static string? Reason(string? code)=>code switch
    {
        "PasswordRequiredError" or "PasscodeRequiredError"=>"locked",
        "PairingDialogResponsePendingError"=>"waiting-trust",
        "UserDeniedPairingError"=>"denied",
        "NotPairedError" or "NotTrustedError" or "InvalidHostIDError" or "FatalPairingError" or "PairingError"=>"pairing",
        "DeviceNotFoundError" or "empty"=>"disconnected",
        "ConnectionFailedToUsbmuxdError"=>"service",
        "ConnectionTerminatedError" or "ConnectionFailedError" or "MuxException"=>"link",
        "SignatureError" or "BundleSignatureError"=>"signature",
        _=>code
    };
    internal static string Category(string? code)=>Reason(code) switch
    {
        "space"=>"Недостаточно места на диске",
        "file-busy"=>"Файл программы занят",
        "SettingsConflict"=>"Файл настроек изменился или стал недоступен при сохранении",
        "SettingsUnreadable"=>"Не удалось обработать файл настроек",
        "path"=>"Слишком длинный путь",
        "temp-path"=>"Не удалось использовать временную папку Windows",
        "access" or "PermissionError"=>"Нет доступа для записи",
        "redirect"=>"Ссылка в пути или несколько имён файла",
        "folder" or "FileNotFoundError"=>"Папка или файл недоступны",
        "disk" or "OSError"=>"Ошибка диска",
        "extract"=>"Извлечение профиля",
        "source" or "FirmwareUnavailable"=>"Чтение прошивки Apple",
        "source-timeout"=>"Сервер Apple не ответил вовремя",
        "source-dropped"=>"Соединение с Apple прервалось",
        "source-busy"=>"Сервер Apple временно недоступен",
        "source-limit"=>"Сервер Apple ограничил число запросов",
        "source-history"=>"Список выпусков AppleDB недоступен",
        "source-range"=>"Сервер не отдал нужную часть архива",
        "source-changed"=>"Файл прошивки изменился при загрузке",
        "signature"=>"Проверка подписи Apple",
        "reference"=>"Нужна повторная сверка с Apple",
        "integrity" or "IntegrityError"=>"Проверка целостности",
        "readback"=>"Повторная проверка файлов",
        "network" or "NetworkError" or "URLError" or "OfflineCacheMiss"=>"Сетевой источник недоступен",
        "timeout" or "TimeoutError"=>"Истекло время ожидания",
        "link"=>"Связь с устройством прервана",
        "locked"=>"Нужна разблокировка устройства",
        "waiting-trust"=>"Ожидается ответ на запрос доверия",
        "denied"=>"На устройстве отклонён запрос доверия",
        "pairing"=>"Не удалось подтвердить доверие к компьютеру",
        "multiple"=>"Подключено несколько устройств",
        "other"=>"Подключение изменилось",
        "service"=>"Служба Apple Mobile Device недоступна",
        "disconnected" or "absent"=>"Устройство не найдено по USB",
        "busy"=>"Подключение занято",
        "no-history"=>"Нет сохранённого пакета для возврата",
        "ambiguous"=>"Несколько разных пакетов для одной версии",
        "unavailable"=>"Линия недоступна",
        "package"=>"Не удалось обработать пакет",
        "no-match"=>"Нет подходящего пакета для этой версии",
        "damaged"=>"Не удалось проверить сохранённые данные",
        "blocked"=>"Проверка перед изменениями не пройдена",
        "mismatch"=>"Результат не совпал с запросом",
        "IndexError" or "catalog"=>"Каталог недоступен",
        "runtime"=>"Не удалось запустить встроенный модуль",
        "runtime-clr"=>"Встроенный модуль завершился с кодом 0x80131506",
        "unknown"=>"Результат операции не подтверждён",
        "not-sent"=>"Проверка остановлена до отправки пакетов",
        "no-lines"=>"Нет доступных линий",
        "tablet-compatibility"=>"Нет подтверждённой совместимости пакетов с этим iPad",
        "tablet-return"=>"Нет подходящего исходного пакета для возврата на iPad",
        _=>"Операция не завершена"
    };
    internal static string? EventReason(string message)
    {
        string code=Classify(message);
        return code=="blocked"?null:Category(code);
    }
    static string Classify(string message)
    {
        bool Has(string x)=>message.Contains(x,StringComparison.OrdinalIgnoreCase);
        if(Has("несколько устройств")||Has("одно подключённое"))return "multiple";
        if(Has("служба Apple")||Has("службу Apple"))return "service";
        if(Has("на другом iPhone")||Has("подключение изменилось"))return "other";
        if(Has("сервер Apple не ответил вовремя"))return "source-timeout";
        if(Has("соединение с Apple прервалось")||Has("соединение с сервером Apple прервалось"))return "source-dropped";
        if(Has("сервер Apple временно недоступен"))return "source-busy";
        if(Has("ограничил число запросов")&&Has("сервер"))return "source-limit";
        if(Has("выпусков AppleDB"))return "source-history";
        if(Has("не отдал нужную часть архива"))return "source-range";
        if(Has("файл прошивки изменился при загрузке"))return "source-changed";
        if(Has("не ответил вовремя")||Has("не ответило вовремя")||Has("время ожидания"))return "timeout";
        if(Has("устройство не найдено")||Has("подключите разблокированный")||Has("нет подключения по USB"))return "disconnected";
        if(Has("не доверять")||Has("отклонён запрос доверия"))return "denied";
        if(Has("не сопряжён")||Has("не удалось подтвердить доверие"))return "pairing";
        if(Has("появился запрос")&&Has("доверять"))return "waiting-trust";
        if(Has("разблокируйте")||Has("заблокирован кодом"))return "locked";
        if(Has("доверие")||Has("доверять"))return "pairing";
        if(Has("несколько разных")||Has("неоднозначен"))return "ambiguous";
        if(Has("sim недоступна")||Has("линия недоступна"))return "unavailable";
        if(Has("не найден каталог")||Has("каталог недоступен"))return "catalog";
        if(Has("поврежд")||Has("не читаются")||Has("пакет восстановления не прошёл"))return "damaged";
        if(Has("нет точки восстановления")||Has("нет исходного baseline")||Has("не сохранён исходный")||
           Has("нет сохранённого")||Has("не сохранён пакет"))return "no-history";
        if(Has("нет пакета")||Has("нет совместимого")||Has("нет подходящего")||
           Has("пакет отката не подходит")||Has("найден только старый пакет"))return "no-match";
        if(Has("подпис"))return "signature";
        if(Has("соединение с сервером")||Has("связаться с сервером"))return "network";
        return "blocked";
    }

    SupportReport(string op,Firmware? target,params IEnumerable<string> facts)
    {
        Stage=Operation(op);
        var build=WindowsDesktop.Current.Build;
        var lines=new List<string>{$"CarrierPrism {AppVersion} · Windows {(build>=22000?11:10)} (сборка {build})"};
        if(target!=null)lines.Add(Device(target));
        if(op!="")lines.Add(Stage);
        lines.AddRange(facts);
        Text=string.Join(Environment.NewLine,lines);
    }

    SupportReport(SupportReport basis,AppleService.State status)
    {
        Stage=basis.Stage;
        Prompt=basis.Prompt;
        // A fixed label only, never raw service or driver diagnostics.
        Text=basis.Text+Environment.NewLine+"Служба Apple Mobile Device · "+AppleService.Explain(status).Title;
    }
    internal SupportReport WithService(AppleService.State state)=>new(this,state);

    SupportReport(SupportReport basis)
    {
        Stage=basis.Stage;
        Prompt=basis.Prompt;
        Text=basis.Text+Environment.NewLine+"Квитанция на ПК может быть неполной";
    }
    internal SupportReport WithReceiptWarning()=>new(this);
    internal static SupportReport CheckedProfiles(string op,Firmware? target)=>
        new(op,target,"Профили сверены по USB");

    // Copy and preview use the same immutable output. Resolve only closed labels
    // from the shipped dictionary, never retranslate editable UI/tooltip content.
    static readonly Lazy<Dictionary<string,string>> Phrases=new(()=>{
        using var s=typeof(SupportReport).Assembly.GetManifestResourceStream("CarrierSelector.LocaleEnglish.json");
        if(s==null)return [];
        try{return JsonSerializer.Deserialize<Dictionary<string,string>>(s)??[];}
        catch(JsonException){return [];}
    });
    internal static string EnglishLabel(string allowed)
    {
        if(Phrases.Value.TryGetValue(allowed,out var translated)&&!string.IsNullOrWhiteSpace(translated)&&
           translated.Length<=360&&!translated.Any(char.IsControl))return translated;
        return "Other event";
    }
    static string EnglishPart(string part)
    {
        if(part=="Последний этап")return "Last stage";
        if(part=="Служба Apple Mobile Device")return "Apple Mobile Device Service";
        if(part.StartsWith("Проверено ",StringComparison.Ordinal))return part.Replace("Проверено ","Checked ").Replace(" из "," of ");
        if(part.StartsWith("Ошибок ",StringComparison.Ordinal))return part.Replace("Ошибок ","Errors ");
        if(part.StartsWith("Без проверки ",StringComparison.Ordinal))return part.Replace("Без проверки ","Not checked ");
        int split=part.LastIndexOf(" — ",StringComparison.Ordinal);
        if(split>0&&part[(split+3)..].All(char.IsAsciiDigit))
            return (part[..split]=="Ещё ошибок"?"More errors":EnglishLabel(part[..split]))+part[split..];
        return part.Any(x=>x is >= '\u0400' and <= '\u04ff')?EnglishLabel(part):part;
    }
    static string EnglishLine(string line)
    {
        if(line.StartsWith("CarrierPrism ",StringComparison.Ordinal))return line.Replace(" (сборка "," (build ");
        if(line.StartsWith("iPhone ",StringComparison.Ordinal)||line.StartsWith("iPad ",StringComparison.Ordinal))
            return line.Replace("3-го поколения","3rd generation").Replace("12,9″","12.9″")
                .Replace("до 512 ГБ","up to 512 GB").Replace(" ТБ"," TB");
        if(line=="Ожидание остановлено вручную · результат не подтверждён")return EnglishLabel(line);
        return string.Join(" · ",line.Split(" · ",StringSplitOptions.None).Select(EnglishPart));
    }
    string? englishText;
    internal string InLanguage(bool english)=>english
        ?englishText??=string.Join(Environment.NewLine,Text.Split(Environment.NewLine,StringSplitOptions.None).Select(EnglishLine))
        :Text;

    internal static SupportReport Session(Firmware? target)=>new("",target);
    internal static SupportReport Issue(string op,Firmware? target,string? code)=>new(op,target,Category(code))
    {
        Prompt=Reason(code) switch
        {
            "locked"=>UsbPrompt.Unlock,"waiting-trust"=>UsbPrompt.Pending,
            "denied"=>UsbPrompt.Denied,"pairing"=>UsbPrompt.Pairing,_=>UsbPrompt.None
        }
    };
    internal static SupportReport Failure(string op,Firmware? target,Exception error)
    {
        string code=error switch
        {
            AdapterException{Code:"BuildError" or "DynamicError" or "ValueError"} e=>Classify(e.Message),
            AdapterException a=>a.Code,
            TimeoutException=>"timeout", UnauthorizedAccessException=>"access",
            IOException=>"disk", _=>""
        };
        return Issue(op,target,code);
    }
    internal static SupportReport Rejected(string op,Firmware? target,string message)=>Issue(op,target,Classify(message));
    internal static bool MissingHistory(string note)=>Classify(note)=="no-history";
    internal static SupportReport Plan(string op,Firmware? target,UpdatePlan plan)
    {
        if(plan.Blockers==null||plan.Notes==null||plan.Blockers.Any(x=>x==null)||plan.Notes.Any(x=>x==null))
            return Issue(op,target,"mismatch");
        var facts=plan.Blockers.Select(Classify).Distinct().Take(3).Select(Category).ToList();
        if(op=="rollback"&&plan.Notes.Any(MissingHistory))
            facts.Add(Category("no-history"));
        if(facts.Count==0)facts.Add("Нет доступных изменений");
        return new(op,target,facts.Distinct());
    }
    internal static SupportReport Unconfirmed(string op,Firmware? target,string? phase,bool stopped)
    {
        if(phase=="partial-return")
            return new(op,target,"Установка остановлена после начала отправки",
                "Не удалось подтвердить пакет для возврата одной из SIM. Требуется сверка обеих линий.");
        string last=phase switch
        {
            "locked" or "other" or "multiple" or "absent" or "denied"=>Category(phase),
            "version"=>"Версия или имя профиля отличается от выбранного",
            "profile-unknown"=>"Недостаточно данных о профиле выбранной SIM",
            "companion-changed"=>"Изменился профиль SIM вне плана",
            "companion-unknown"=>"Недостаточно данных о профиле SIM вне плана",
            "local-receipt"=>"Не удалось подтвердить сохранение данных на ПК",
            "identity"=>"Устройство или состав SIM не подтверждены",
            "catalog"=>"Не удалось повторно проверить каталог",
            "targets"=>"Не получены данные для сверки",
            "lines"=>"Сверка профилей по USB", "down"=>"Ожидание начала перезагрузки",
            "boot"=>"После включения разблокируйте устройство",
            "uncertain"=>"Не удалось зафиксировать перезагрузку",
            "retry"=>"Восстановление соединения по USB", _=>"Повторное чтение по USB"
        };
        return new(op,target,stopped?"Ожидание остановлено вручную · результат не подтверждён":
            "Результат не подтверждён","Последний этап · "+last);
    }
    internal static SupportReport Transfer(DownloadResult result,Func<string,PackageData?> resolve)
    {
        var facts=new List<string>();
        var issues=result.Issues;
        if(result.Total is <=0 or >9999||result.Saved<0||result.Saved>result.Total||
            issues==null||issues.Length>result.Total-result.Saved||issues.Any(i=>i==null))
            return Issue("download",result.Target,"mismatch");
        int left=result.Total-result.Saved-issues.Length;
        facts.Add($"Проверено {result.Saved} из {result.Total} · Ошибок {issues.Length}"+(left>0?$" · Без проверки {left}":""));
        string Example(FailureItem issue)=>Package(string.IsNullOrEmpty(issue.Key)?null:resolve(issue.Key));
        const int cap=5;
        if(issues.Length>cap)
        {
            // Count by the closed public vocabulary, never by an arbitrary
            // worker string. A late disk or network failure must stay visible.
            var groups=issues.GroupBy(i=>Category(i.Kind)).OrderByDescending(g=>g.Count()).ToArray();
            if(groups.Length>1)
            {
                int examples=0;
                foreach(var group in groups)
                {
                    var line=$"{group.Key} — {group.Count()}";
                    if(examples++<cap&&Example(group.First()) is {} name&&name!="Пакет")
                        line+=" · "+name;
                    facts.Add(line);
                }
                return new("download",result.Target,facts);
            }
        }
        foreach(var issue in issues.Take(cap))facts.Add(Example(issue)+" · "+Category(issue.Kind));
        if(issues.Length>cap)facts.Add($"Ещё ошибок — {issues.Length-cap}");
        return new("download",result.Target,facts);
    }
}
