using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CarrierSelector;

public sealed record AppRelease(string State,string Version,int? Revision=null,long? Size=null,string? Sha256=null)
{
    internal bool Tagged=>State is "pending" or "ready"&&Version is {Length:<=11}&&
        System.Version.TryParse(Version,out var v)&&v.Major<=999&&v.Minor<=999&&
        v.Build is >=0 and <=999&&v.Revision<0&&v.ToString(3)==Version;
    internal string ReleasePage=>"https://github.com/Joska123d/CarrierPrism/releases/"+
        (Tagged?"tag/v"+Version:"latest");
    internal ProjectArchive? WindowsZip=>Tagged&&State=="ready"&&Revision is >=1 and <=999&&
        Size is >0 and <=2147483648L&&Sha256 is {Length:64}&&Sha256.All(char.IsAsciiHexDigitLower)
        ?new(Version,Revision.Value,Size.Value,Sha256):null;
    // Build a pinned address from validated numeric fields. A server-provided
    // URL, the "latest" alias and source archives never enter the clipboard.
    internal string? PackageLink(string local)
    {
        if(WindowsZip is not {} archive||!System.Version.TryParse(local,out var current)||
           !System.Version.TryParse(archive.Version,out var release)||release<current)return null;
        return $"https://github.com/Joska123d/CarrierPrism/releases/download/v{archive.Version}/{archive.Name}";
    }
    internal (string Message,string Tone,bool Download) Describe(string local)
    {
        if(State=="offline")return ("Проверка отключена в автономном режиме.","Secondary",false);
        if(!Tagged||!System.Version.TryParse(Version,out var remote)||
           !System.Version.TryParse(local,out var current))
            return ("Не удалось проверить версию. Попробуйте позже или откройте GitHub.","Warning",false);
        if(remote<current)return ($"Ваша версия новее опубликованной на GitHub ({Version}).","Secondary",false);
        if(remote==current)return ("У вас последняя версия CarrierPrism.","Good",false);
        if(State=="pending")return ($"Версия {Version} опубликована. Архив для Windows ещё загружается.","Secondary",false);
        return ($"Доступна версия {Version} для Windows. Скачайте ZIP со страницы выпуска.","AccentInk",true);
    }
}

public sealed record PhoneModel(string Product,string Hardware,string Name)
{
    [JsonIgnore] public bool Tablet=>Product.StartsWith("iPad",StringComparison.Ordinal);
    [JsonIgnore] public string SystemName=>Tablet?"iPadOS":"iOS";
    // ProductType, not the position in the menu or the current UI language,
    // distinguishes these two restore targets. Keep the actual board intact.
    [JsonIgnore] public string Region=>Product switch
    {
        "iPhone19,3"=>"США",
        "iPhone19,7"=>"Международная",
        _=>""
    };
    [JsonIgnore] public string Numbers=>Product switch
    {
        "iPhone19,3"=>"A3473",
        "iPhone19,7"=>"A3716, A3717, A3718",
        _=>""
    };
    [JsonIgnore] public string Label {get;set;}=Name;
    [JsonIgnore] public string Help=>Tablet?Label+" · Wi-Fi + Cellular\n"+Product+" · "+Hardware+"\nТолько модели с сотовым модулем.":Numbers==""?Label:
        Label+"\n"+Numbers+"\nСверьте номер модели в «Настройки → Основные → Об этом устройстве».";
    public override string ToString()=>Label;
}
public sealed record Firmware(string Product, string Hardware, string Version, string Build)
{
    [JsonIgnore] public bool Tablet=>Product.StartsWith("iPad",StringComparison.Ordinal);
    [JsonIgnore] public string SystemName=>Tablet?"iPadOS":"iOS";
    public bool Same(Firmware? other)=>other is not null && Product==other.Product && Version==other.Version
        && Build==other.Build && StringComparer.OrdinalIgnoreCase.Equals(Hardware,other.Hardware);
}
public sealed record IosChoice(string Label,string Version,string Build,string Channel="",string Released="")
{
    // Keep service data verbatim. The directory uses "beta" for its first
    // beta and explicit numbers for subsequent seeds. Never infer a channel
    // from a build suffix, ordering or a partial list of builds.
    [JsonIgnore] public string DisplayLabel
    {
        get
        {
            string label=IsOta?Label[..^6].TrimEnd():Label;
            if(string.IsNullOrWhiteSpace(label))label=Version;
            if(Channel=="beta"&&label.Equals(Version+" beta",StringComparison.OrdinalIgnoreCase))
                return Version+" beta 1";
            if(label==Version&&Channel=="beta")return Version+" beta";
            if(label==Version&&Channel=="rc")return Version+" RC";
            return label;
        }
    }
    bool IsOta=>Label?.EndsWith(" · OTA",StringComparison.Ordinal)==true;
    [JsonIgnore] public string BuildSuffix=>(string.IsNullOrWhiteSpace(Build)?"":" ("+Build+")")+(IsOta?" · OTA":"");
    public string Describe(string system)=>system+" "+this;
    public override string ToString()=>DisplayLabel+BuildSuffix;
}
public sealed record ReleaseFeed(string Product,string Hardware,IosChoice? Latest,IosChoice[] Versions,bool Fresh,
    bool Newer,string Warning,string Checked,string Apple,string Archive,bool Official,Firmware? Baseline,
    Dictionary<string,IosChoice[]>? VersionLists=null,string[]? IncompleteModels=null)
{
    [JsonIgnore] public Firmware? Target=>Latest is {} x?new(Product,Hardware,x.Version,x.Build):null;
}
public sealed record PackageChange(string Name,string Old,string New,string State);
public sealed record SignatureAnalysis(string Layout,string Fields,string Key,string Comparison,string Report,string[] Samples);
public sealed record SignatureCheck(string State,int Checked,int Groups,int Matched,string Release="",SignatureAnalysis? Analysis=null,
    int Total=0,int Verified=0,int AllGroups=0,string Fingerprint="",string[]? Unverified=null)
{
    public bool Confirmed=>State is "ready" or "rotated" or "adapted" or "ota";
    public bool Partial=>Confirmed&&Total>0&&Verified!=Total;
    public string Summary=>State switch
    {
        _ when Partial=>$"Подписи Apple проверены у {Verified} из {Total} профилей. Для остальных установка недоступна.",
        "ready" when Total>0=>$"Подписи Apple проверены у всех профилей в каталоге ({Verified}).",
        "ready"=>$"Проверены подписи контрольных профилей ({Checked}).",
        "adapted"=>$"Новый формат распознан. Подписи проверены по оригиналам Apple для этой модели ({Matched}).",
        "rotated"=>$"Новый ключ подтверждён. С прошивкой Apple сверено пакетов — {Matched}.",
        "ota"=>$"Проверены подписи всех доступных пакетов в обновлении Apple ({Checked}).",
        "format"=>"Обнаружен новый формат подписи. Можно сохранить оригинал для изучения. Запись на устройство недоступна.",
        "invalid"=>"Контрольные профили не прошли проверку. Загрузите каталог повторно.",
        "unconfirmed"=>"Ключ не удалось подтвердить по другим прошивкам Apple. Файлы можно сохранить отдельно, без установки.",
        _=>"Проверку контрольных профилей пока завершить не удалось. При загрузке каждый пакет проверяется отдельно."
    };
}
public sealed record ReleaseDiff(Firmware Target,Firmware? Baseline,int Total,int Previous,bool Compared,
    PackageChange[] Items,string[] Excluded,SignatureCheck? Sigcheck=null,string[]? AutoKeys=null,bool LargeSet=false,string[]? ArchiveKeys=null,
    int FilesCompared=0,int FilesUnknown=0,int PreviousExcluded=0,bool ManualOnly=false)
{
    // Transport IDs are opaque. The adapter resolves each ID to the chosen
    // catalog and rechecks every file even if this selection is well formed.
    internal bool ValidSuggestions(bool requested)
    {
        var cache=AutoKeys??[];
        var separate=ArchiveKeys??[];
        if(cache.Length==0&&separate.Length==0)return true;
        if(!requested||ManualOnly||cache.Length>0&&separate.Length>0||
           Sigcheck is not {Total:>0} proof||proof.Verified<0||proof.Verified>proof.Total)return false;
        var batch=cache.Length>0?cache:separate;
        if(batch.Length>12||batch.Any(x=>string.IsNullOrWhiteSpace(x)||x.Length>128||x.Any(char.IsControl))||
           batch.Distinct(StringComparer.Ordinal).Count()!=batch.Length)return false;
        if(cache.Length>0)
            return proof.Confirmed&&cache.Length<=proof.Verified&&
                   (!proof.Partial||proof.Unverified?.Length==proof.Total-proof.Verified);
        return proof.State is "format" or "unconfirmed"&&separate.Length<=proof.Total;
    }
    // A hash is scoped to the same hardware and the same catalog entry.
    // Equal version strings alone are never evidence about file contents.
    internal bool AllFilesMatch=>Compared&&Baseline is {} old&&old.Build!=Target.Build&&
        old.Product==Target.Product&&StringComparer.OrdinalIgnoreCase.Equals(old.Hardware,Target.Hardware)&&
        Previous>0&&Total==Previous&&FilesCompared==Total&&FilesUnknown==0&&Items.Length==0&&
        PreviousExcluded==0&&Excluded.Length==0;

    // Validate before replacing the UI snapshot. Renderers must never have
    // to guess which side an absent profile belongs to.
    internal bool Matches(Firmware? from,Firmware to,bool requirePair)
    {
        if(!to.Same(Target)||Baseline!=null&&from?.Same(Baseline)!=true||
           requirePair&&!Compared||Compared&&(Baseline==null||Previous<1)||
            Compared&&Baseline is {} prior&&(prior.Product!=Target.Product||
                !StringComparer.OrdinalIgnoreCase.Equals(prior.Hardware,Target.Hardware))||
           Total<1||Previous<0||PreviousExcluded<0||FilesCompared<0||FilesUnknown<0||
           (long)FilesCompared+FilesUnknown>Math.Min(Total,Previous)||
           Items==null||Excluded==null||Excluded.Any(string.IsNullOrWhiteSpace)||
           Items.Length>(long)Total+Previous)return false;
        var names=new HashSet<string>(StringComparer.Ordinal);
        int changedFiles=0;
        long before=(long)FilesCompared+FilesUnknown,after=before;
        foreach(var row in Items)
        {
            if(row==null||string.IsNullOrWhiteSpace(row.Name)||!names.Add(row.Name)||
               row.Old==null||row.New==null)return false;
            bool a=row.Old.Length>0,b=row.New.Length>0;
            if(!Compared)
            {
                if(row.State!="catalog"||a||!b)return false;
                continue;
            }
            // The "files" rows are already counted in FilesCompared. Other
            // rows consume a distinct slot on each side that they name.
            if(row.State!="files"&&((a&&++before>Previous)||(b&&++after>Total)))return false;
            if(!(row.State switch{
                "files"=>a&&row.New==row.Old&&++changedFiles<=FilesCompared,
                "unresolved"=>a||b,
                "absent"=>a&&!b,
                "added"=>!a&&b,
                "newer" or "changed"=>a&&b&&row.New!=row.Old,
                _=>false
            }))return false;
        }
        return true;
    }
}
public sealed class Preferences
{
    public bool AutoCheck {get;set;}=true;
    public bool Preview {get;set;}
    public bool Betas {get;set;}
    public bool AutoPackages {get;set;}=true;
    public string WatchProduct {get;set;}="";
    public string Theme {get;set;}="system";
    public bool Compact {get;set;}
    public bool Conserve {get;set;}
    public bool Animations {get;set;}=true;
    public List<string> Favorites {get;set;}=[];

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public Preferences? Original {get;private set;}

    internal Preferences Snapshot()
    {
        var copy=(Preferences)MemberwiseClone();
        copy.Original=null;
        copy.Favorites=[..Favorites];
        return copy;
    }

    internal Preferences ChangesFrom(Preferences previous)
    {
        // An older window should not restore removed stars or unset options
        // changed by a different window. Send only the two star differences.
        var delta=Snapshot();
        delta.Original=previous.Snapshot();
        var comparer=StringComparer.OrdinalIgnoreCase;
        delta.Favorites=[..Favorites.Except(previous.Favorites,comparer)];
        delta.Original.Favorites=[..previous.Favorites.Except(Favorites,comparer)];
        return delta;
    }
}
public sealed record Initialization(PhoneModel[] Models,Preferences Settings,string Warning,string Apn,
    Dictionary<string,IosChoice[]>? VersionLists=null);
public sealed record Diagnostics(int Models,string Release,bool OldUi,bool FilesOnly,string Python="",string Transport="",
    string Cryptography="",string OpenSsl="",string Base="");
public sealed record DeviceProbe(int Count,string State,string Session);
public sealed record SimLine
{
    public string Operator {get;init;}="";
    public string Kind {get;init;}="";
    public string Profile {get;init;}="";
    public string Version {get;init;}="";
    public string Mcc {get;init;}="";
    public string Mnc {get;init;}="";
    public string Status {get;init;}="";
    public bool Usable {get;init;}
    [JsonPropertyName("native_profile")]public string Native {get;init;}="";
    [JsonPropertyName("baseline_profile")]public string Original {get;init;}="";
    public string History {get;init;}="";
    [JsonIgnore]public string DisplayName=>OperatorIdentity.Label(this);
    [JsonIgnore]public string Now=>($"{Profile} {Version}").Trim();
}
// Descriptions of file contents only. They are never authority to write a
// package, enable service, or conclude which codec the network negotiated.
public sealed record DeviceEvidence(string List,string Scope,bool Exact,bool Conditions)
{
    internal string Status=>List switch{
        "listed"=>"Модель указана",
        "outside"=>"Модели нет в списке",
        "none"=>"Списка моделей нет",
        _=>"Список не распознан"
    };
    internal string ScopeText=>Scope switch{
        "board"=>"Есть отдельные параметры для этой платы.",
        "other"=>"Отдельные параметры найдены только для других плат.",
        "common"=>"В файле найдены только общие параметры.",
        _=>"Набор параметров определить не удалось."
    };
    internal string Description
    {
        get
        {
            string kind=Exact?"точном":"общем";
            string list=List switch{
                "listed"=>$"Выбранная модель есть в {kind} списке пакета.",
                "outside"=>$"Выбранной модели нет в {kind} списке пакета.",
                "none"=>"В пакете нет отдельного списка устройств.",
                _=>"Сопоставить устройство с пакетом не удалось."
            };
            return list+" "+ScopeText+(Conditions?" Есть дополнительные условия для SIM.":"");
        }
    }
}
public sealed record VoiceMode(string? Band,string? Rate,string? Receive)
{
    const string Unknown="не распознано";
    internal string Width=>Band switch
    {
        null=>"не задана",
        "nb"=>"NB", "wb"=>"WB", "swb"=>"SWB", "fb"=>"FB",
        "nb-wb"=>"NB–WB", "nb-swb"=>"NB–SWB", "nb-fb"=>"NB–FB",
        "wb-swb"=>"WB–SWB", "wb-fb"=>"WB–FB", "swb-fb"=>"SWB–FB",
        _=>Unknown
    };
    internal string Bitrate=>Rate switch
    {
        null=>"не задан",
        { Length:<=13 } raw when System.Text.RegularExpressions.Regex.IsMatch(raw,
            @"\A[0-9]{1,3}(?:\.[0-9]{1,2})?(?:-[0-9]{1,3}(?:\.[0-9]{1,2})?)?\z")
            =>raw.Replace('-', '–').Replace('.', ',')+" кбит/с",
        _=>Unknown
    };
    internal string Protection=>Receive switch
    {
        null=>"не задано",
        "-1"=>"выключено",
        "0"=>"выключено в начале",
        "2" or "3" or "5" or "7"=>"смещение "+Receive,
        _=>Unknown
    };
    internal string Description=>$"Полоса {Width} · Битрейт {Bitrate} · Резервирование при приёме — {Protection}";
    internal const string Limit="Это настройки из файла. Кодек и качество конкретного звонка зависят от обоих устройств и сети.";
    internal const string Legend="NB, WB, SWB и FB обозначают полосу звука от узкой до полной. Наличие диапазона не означает, что при звонке выбрана его верхняя граница.";
    internal const string Redundancy="Для WB и SWB при 13,2 кбит/с можно передавать часть звука повторно на случай потери пакета. Смещение задаёт интервал в кадрах, если стороны согласовали режим.";
}
public sealed record PackageData
{
    public required string Key {get;init;}
    public required string Name {get;init;}
    public required string Version {get;init;}
    public required string State {get;init;}
    public string Source {get;init;}="apple";
    public bool Original {get;init;}
    public bool PreviewFacts {get;init;}
    public bool Eligible {get;init;}
    public bool? GlobalFlag {get;init;}
    public string Compatibility {get;init;}="";
    public string[] Recommended {get;init;}=[];
    public Dictionary<string,string> Notes {get;init;}=[];
    public Dictionary<string,string> Features {get;init;}=[];
    public DeviceEvidence? DeviceEvidence {get;init;}
    public VoiceMode[]? VoiceModes {get;init;}
    internal static bool EqualMap(Dictionary<string,string> a, Dictionary<string,string> b)
    {
        if(ReferenceEquals(a,b))return true;
        if(a.Count!=b.Count)return false;
        foreach(var (key,value) in a)
            if(!b.TryGetValue(key,out var current)||value!=current)return false;
        return true;
    }
    internal bool SameDetails(PackageData other)=>
        DeviceEvidence==other.DeviceEvidence&&VoiceModes.AsSpan().SequenceEqual(other.VoiceModes);
    internal PackageData Rejected()=>this with{State="error",Original=false,PreviewFacts=false,GlobalFlag=null,
        Features=[],DeviceEvidence=null,VoiceModes=null};
}
public sealed record DiskCounts([property:JsonRequired]int Total,[property:JsonRequired]int Cached,
    [property:JsonRequired]int Missing,[property:JsonRequired]int Errors);
public sealed record CatalogData
{
    public Firmware? Target {get;init;}
    public string Session {get;init;}="";
    public string Handle {get;init;}="";
    public string Context {get;init;}="";
    public string Warning {get;init;}="";
    public string Restriction {get;init;}="";
    public bool Ready {get;init;}
    public Dictionary<string,SimLine> Lines {get;init;}=[];
    public PackageData[] Rows {get;init;}=[];
    public SignatureCheck? Sigcheck {get;init;}
    public DiskCounts? Summary {get;init;}
    public bool NeedsReference {get;init;}
    public string[] Excluded {get;init;}=[];
    public UsbObservation? Observation {get;init;}
}
public sealed record DiskSet(string Product,string Hardware,string Build,string Ios,int Count,int? Total,int? Matched,string Note,
                             long? Bytes=null,int Incomplete=0,int Outside=0,int Preserved=0)
{
    [JsonIgnore]public Firmware Target=>new(Product,Hardware,Ios,Build);
    [JsonIgnore]public bool HasPackages=>Count>0||Incomplete>0;
}
public sealed record FailureItem(string Key,string Title,string Reason,string Kind="package");
public sealed record UsbObservation(string Token,bool Matched,string Details,string Reason="");
public sealed record DeviceResult(string Status,string Message,string Token="",bool TrustDenied=false,bool LocalIssue=false,bool ReturnIssue=false);
public sealed record ProfileRemovalResult(Firmware Target,string Status,string Message,PackageData[] Items);
public sealed record OriginalComparison(
    [property:JsonRequired]bool Same,[property:JsonRequired]bool Signed,
    [property:JsonRequired]int Changed,int Count,string Fingerprint,Firmware Target,string Key,PackageData? Item=null)
{
    // Both source and disk use PROFILE_COUNT. A disjoint union can have
    // more differing paths than the source contains.
    internal bool Matches(Firmware requested,string key)=>
        requested.Same(Target)&&key==Key&&!string.IsNullOrEmpty(key)&&
        Count is >0 and <=4096&&Changed>=0&&Changed<=4096+Count&&Same==(Changed==0)&&
        Fingerprint is {Length:64}&&Fingerprint.All(char.IsAsciiHexDigitLower);
}
public sealed record OriginalArchive(int Count,string Filename,bool Reused=false)
{
    internal static bool ValidName(string? value)=>value is {Length:>4 and <235}&&
        Regex.IsMatch(value,@"\A[A-Za-z0-9_.+,()-]+\.zip\z",RegexOptions.CultureInvariant);
}
public sealed record ArchiveCheck(int Count,int Files,int Signed,string Filename,Firmware Target,string State="pending",
    string[]? Approved=null,string Stamp="",string[]? Excluded=null)
{
    // The response can describe an exact copy with no usable signatures.
    // Keep that case distinct from a missing or contradictory receipt.
    internal bool Consistent()
    {
        static bool Field(string? input,string pattern)=>input is {Length:>0 and <=48}&&
            Regex.IsMatch(input,pattern,RegexOptions.CultureInvariant);
        if(Count is <1 or >2500||Files<Count||Files>32768||Signed<0||Signed>Count||
           !OriginalArchive.ValidName(Filename)||Target==null||
           !Field(Target.Product,@"\A(?:iPhone|iPad)[0-9]{1,3},[0-9]{1,3}\z")||
           !Field(Target.Hardware,@"\A[A-Za-z][A-Za-z0-9]{1,31}\z")||
           !Field(Target.Build,@"\A[0-9]{1,4}[A-Z][0-9]{1,8}[a-z]?\z")||
           !Field(Target.Version,@"\A[0-9]{1,6}(?:\.[0-9]{1,6}){0,6}\z"))return false;
        if(Approved==null||Approved.Length>Signed||(Excluded?.Length??0)!=Count-Approved.Length)return false;
        if(Approved.Length==0?Stamp!="":Stamp is not {Length:64}||!Stamp.All(char.IsAsciiHexDigitLower))return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        return Approved.Concat(Excluded??[]).All(s=>ConfirmationCheck.ValidPackageLabel(s)&&seen.Add(s));
    }
}
public sealed record DownloadResult(string Status,string Message,Firmware Target,int Total,int Saved,int Existing,int Fetched,
    PackageData[] Items,FailureItem[] Issues,long Bytes,string Interruption);
public sealed record UpdateCandidate(string Slot,string Current,string Proposed,bool Resume,string[] Changes);
public sealed record UpdatePlan(string Ticket,string Action,UpdateCandidate[] Choices,string[] Blockers,string[] Notes);
public sealed record ArchiveLine(string Time,string Text,string Kind);
public sealed record ItemState(string Key,string State);
public class Notification
{
    public string Type {get;init;}="";
    public long Id {get;init;}
    public bool Success {get;init;}
    public string Code {get;init;}="";
    public string Message {get;init;}="";
    public string Phase {get;init;}="";
    public string Text {get;init;}="";
    public int Done {get;init;}
    public int Total {get;init;}
    public int Verified {get;init;}
    public int Failures {get;init;}
    public int Remaining {get;init;}
    public bool Renew {get;init;}
    public long Bytes {get;init;}
    public string Key {get;init;}="";
    public string Label {get;init;}="";
    public string Nonce {get;init;}="";
    public string KindName {get;init;}="";
    public string[] ProfileKeys {get;init;}=[];
    public string Prompt {get;init;}="";
    public string Summary {get;init;}="";
    public string Details {get;init;}="";
    public Dictionary<string,string[]> Targets {get;init;}=[];
    public Dictionary<string,string> Servers {get;init;}=[];
    public CatalogData? Outline {get;init;}
    public Dictionary<string,IosChoice>? StableBuilds {get;init;}
    public ItemState[] Items {get;init;}=[];
}
internal sealed class AdapterException(string code,string message):Exception(message)
{
    public string Code {get;}=code;
}
internal interface IAdapter : IAsyncDisposable
{
    Task<T> Call<T>(string method,object? args=null,IProgress<Notification>? stream=null,CancellationToken cancel=default);
    Task Answer(long id,string nonce,bool approved);
}
internal static class JsonFormat
{
    public static readonly JsonSerializerOptions Options=new(JsonSerializerDefaults.Web){MaxDepth=40};
}
