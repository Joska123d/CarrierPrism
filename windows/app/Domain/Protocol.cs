using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarrierSelector;

public sealed record AppRelease(string State,string Version)
{
    internal (string Message,string Tone,bool Download) Describe(string local)
    {
        if(State=="offline")return ("Проверка отключена в автономном режиме.","Secondary",false);
        if(State is not ("pending" or "ready")||!System.Version.TryParse(Version,out var remote)||
           remote.Build<0||remote.Revision>=0||remote.ToString(3)!=Version||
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
    Dictionary<string,IosChoice[]>? VersionLists=null)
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
    PackageChange[] Items,string[] Excluded,SignatureCheck? Sigcheck=null,string[]? AutoKeys=null,bool LargeSet=false,string[]? ArchiveKeys=null);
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
    [JsonIgnore]public string Now=>($"{Profile} {Version}").Trim();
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
}
public sealed record DiskCounts(int Total,int Cached,int Missing,int Errors);
public sealed record CatalogData
{
    public Firmware? Target {get;init;}
    public string Session {get;init;}="";
    public string Handle {get;init;}="";
    public string Context {get;init;}="";
    public string Warning {get;init;}="";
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
                             long? Bytes=null,int Incomplete=0,int Outside=0)
{
    [JsonIgnore]public Firmware Target=>new(Product,Hardware,Ios,Build);
}
public sealed record FailureItem(string Key,string Title,string Reason,string Kind="package");
public sealed record UsbObservation(string Token,bool Matched,string Details,string Reason="");
public sealed record DeviceResult(string Status,string Message,string Token="",bool TrustDenied=false);
public sealed record OriginalComparison(bool Same,bool Signed,int Changed,int Count,string Fingerprint);
public sealed record OriginalArchive(int Count,string Filename,bool Reused=false);
public sealed record ArchiveCheck(int Count,int Files,int Signed,string Filename,Firmware Target,string State="pending",
    string[]? Approved=null,string Stamp="",string[]? Excluded=null);
public sealed record DownloadResult(string Status,string Message,Firmware Target,int Total,int Saved,int Existing,int Fetched,
    PackageData[] Items,FailureItem[] Issues,long Bytes,string Interruption);
public sealed record UpdateCandidate(string Slot,string Current,string Proposed,bool Resume,string[] Changes);
public sealed record UpdatePlan(string Ticket,string Action,UpdateCandidate[] Choices,string[] Blockers,string[] Notes);
public sealed record ArchiveLine(string Time,string Text,string Kind);
public sealed record ItemState(string Key,string State);
public sealed class Notification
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
    public string Prompt {get;init;}="";
    public string Summary {get;init;}="";
    public string Details {get;init;}="";
    public Dictionary<string,string[]> Targets {get;init;}=[];
    public Dictionary<string,string> Servers {get;init;}=[];
    public CatalogData? Outline {get;init;}
    public ItemState[] Items {get;init;}=[];
    public JsonElement Data {get;init;}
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
