using System.Text.Json;
using System.Text.Json.Serialization;
namespace CarrierPrism;

public sealed record PhoneModel(string Product,string Hardware,string Name)
{
    [JsonIgnore] public bool Tablet=>Product.StartsWith("iPad",StringComparison.Ordinal);
    [JsonIgnore] public string SystemName=>Tablet?"iPadOS":"iOS";
    // ProductType, not the position in the menu or the current UI language,
    // distinguishes these two restore targets. Keep the actual board intact.
    internal static bool MatchesBoard(string product,string board)=>product switch
    {
        "iPhone19,3"=>StringComparer.OrdinalIgnoreCase.Equals(board,"V64AP"),
        "iPhone19,7"=>StringComparer.OrdinalIgnoreCase.Equals(board,"V64sAP"),
        _=>true
    };
    [JsonIgnore] public string Region=>!MatchesBoard(Product,Hardware)?"":Product switch
    {
        "iPhone19,3"=>"США",
        "iPhone19,7"=>"Международная",
        _=>""
    };
    [JsonIgnore] public string Numbers=>!MatchesBoard(Product,Hardware)?"":Product switch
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
public sealed record IosChoice(string Label,string Version,string Build,string Channel="",string Released="")
{
    // Transport-only hint. It says nothing about either validity or availability.
    public bool InspectLocal {get;init;}
    public IosChoice Description()=>InspectLocal?this with{InspectLocal=false}:this;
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
    [JsonIgnore] public string ReleaseDay=>
        DateOnly.TryParseExact(Released,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out var date)
        ?date.ToString("dd.MM.yyyy",System.Globalization.CultureInfo.InvariantCulture):"";
    [JsonIgnore] public string BuildSuffix=>(string.IsNullOrWhiteSpace(Build)?"":" ("+Build+")")+(IsOta?" · OTA":"");
    public string Describe(string system)=>system+" "+this;
    public override string ToString()=>DisplayLabel+BuildSuffix;
}

internal static class ProfileAttribute
{
    internal const string DeviceGroup="Модель и настройки";
    internal const string Listed="Модель в списке";
    internal const string Scope="Параметры платы";
    internal const string Conditions="Условия для SIM";
    internal const string SpeechGroup="Режимы речи EVS";
    internal const string Airplane="Звонки по Wi-Fi в авиарежиме";
}
internal static class Handbook { public const string Server="Сервер проверки услуг"; }
internal sealed record SimLine(string Operator="",string Mcc="",string Mnc="",bool Usable=false);
internal static class OperatorIdentity
{
    // Match a packet by exact Apple filename, not by substrings such as "Tele2"
    // (also used in Tele2_Sberbank_ru and in a number of foreign networks).
    static readonly Dictionary<string,string> profiles=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tele2_ru"]="t2",["T2_ru"]="t2",["MegaFon_ru"]="mega",
        ["VimpelCom_ru"]="beeline",["Beeline_ru"]="beeline",
        ["MegaFon_Yota_ru"]="yota",["Yota_ru"]="yota",
        ["Tele2_Sberbank_ru"]="sber",["Sberbank_ru"]="sber",
        ["MTS_ru"]="mts",["MTS_by"]="mtsby",["mobilkom_by"]="a1",["life_by"]="life"
    };
    public static string Profile(string name)=>profiles.GetValueOrDefault(name,"");
    public static string Line(SimLine line)
    {
        if(line.Operator==null||line.Mnc==null||line.Mcc==null)return "";
        string op=ProfileRow.Normalize(line.Operator);
        string code=line.Mcc+line.Mnc.PadLeft(2,'0');
        // Explicit SIM branding takes precedence over a host network.
        // Never deduce the operator from an installed foreign profile.
        if(line.Mcc is not ("" or "250" or "257"))return "";
        var named=op switch
        {
            "т2" or "t2" or "tele2" or "теле2" or "t2tele2" or "tele2ru" or "t2ru"=>"t2",
            "мегафон" or "megafon" or "megaphone" or "megafonru"=>"mega",
            "mts" or "мтс" or "mobiletelesystems"=>line.Mcc switch{"257"=>"mtsby","250"=>"mts",_=>""},
            "mtsrus" or "mtsru" or "мтсроссия"=>"mts",
            "билайн" or "beeline" or "vimpelcom" or "beelineru"=>"beeline",
            "йота" or "yota" or "yotaru"=>"yota",
            "сбермобайл" or "sbermobile" or "сбербанк" or "sberbank"=>"sber",
            "ростелеком" or "ростелекоммобайл" or "rostelecom" or "rtmobile"=>"rt",
            "тмобайл" or "тбанкмобайл" or "тинькоффмобайл" or "tbankmobile" or "tinkoffmobile" or "tmobileru"=>"tm",
            "tmobile" when code=="25062"&&line.Usable=>"tm",
            "втбмобайл" or "vtbmobile"=>"vtb",
            "газпромбанкмобайл" or "gpbmobile" or "гпбмобайл"=>"gpb",
            "беларусьмтсby" or "мтсбеларусь" or "мтсby" or "mtsby" or "mtsbelarus"=>"mtsby",
            "беларусьa1" or "беларусьа1" or "a1by" or "а1by" or "a1belarus" or "velcom"=>"a1",
            "life" or "лайф" or "a1" or "а1" when line.Mcc=="257"=>op is "a1" or "а1"?"a1":"life",
            "беларусьlife" or "lifeby" or "lifebelarus" or "bestby"=>"life",
            _=>""
        };
        if(named!="")
        {
            if(line.Mcc!="" && (line.Mcc=="257")!=(named is "a1" or "life" or "mtsby"))return "";
            return named;
        }
        // Avoid showing a host's logo when an unknown MVNO supplies its own name.
        if(!line.Usable)return "";
        if(op!="" && op is not ("оператор" or "неизвестно" or "неизвестныйоператор" or "unknown" or "carrier")
           && !(op.All(char.IsAsciiDigit)&&(op==code||op==line.Mcc+line.Mnc)))return "";
        return code switch
        {
            "25001"=>"mts","25002"=>"mega","25011"=>"yota","25020"=>"t2","25050"=>"sber","25099"=>"beeline",
            "25062"=>"tm",
            "25701"=>"a1","25702"=>"mtsby","25704"=>"life",_=>""
        };
    }

}
public sealed record Location(string Name,string Code,bool International,string Note,string Also)
{
    private static readonly Dictionary<string,string> countries;
    private static readonly HashSet<string> globals;
    private static readonly Dictionary<string,string[]> special;
    static Location()
    {
        using var s=typeof(Location).Assembly.GetManifestResourceStream("CarrierPrism.Assets.Regions.json")!;
        using var d=JsonDocument.Parse(s);
        countries=d.RootElement.GetProperty("COUNTRIES").Deserialize<Dictionary<string,string>>()!;
        globals=d.RootElement.GetProperty("GLOBAL_PROFILES").Deserialize<HashSet<string>>()!;
        special=d.RootElement.GetProperty("SPECIAL_REGIONS").Deserialize<Dictionary<string,string[]>>()!;
    }
    internal static Location ForName(string name,bool? global=null)
    {
        var suffix=name.Contains('_') ? name[(name.LastIndexOf('_')+1)..].ToUpperInvariant() : "";
        var text=countries.GetValueOrDefault(suffix,"");
        var code=suffix switch {"UK"=>"GB","FRANCE"=>"FR","GERMANY"=>"DE","ITALY"=>"IT",_=>suffix};
        if(global??globals.Contains(name))return new("Международный","",true,
            "Профиль для нескольких стран. Набор доступных сетей зависит от оператора и тарифа.",text);
        if(special.TryGetValue(name,out var label))return new(label[0],name=="Uros"?"SE":"",false,label[1],"");
        return text.Length>0?new(text,code,false,"",""):
            new("Без региона","",false,"Для этой версии не удалось надёжно определить регион.","");
    }

}
internal sealed class ProfileRow
{
    public string Name { get; }
    public string Version { get; }
    public string[] Values { get; }
    public Location Region { get; }
    public bool Bundled {get;}
    public string Index { get; }
    [JsonConstructor]
    public ProfileRow(string name,string version,string[] values,bool? international=null,bool bundled=false)
    {
        Name=name; Version=version; Values=values; International=international;Bundled=bundled;
        Region=Location.ForName(name,international);
        Index=Normalize(string.Join(' ',name,version,Region.Code,Region.Name,Region.Also,
            aliases.GetValueOrDefault(name,""),Region.International?"global worldwide международный":"",
            values.Length==31?values[30]:""));
    }
    public bool? International {get;}
    // Explanations stay local to the embedded data. Imported rows have their own provenance.
    [JsonIgnore] internal FieldNote[]? Notes {get;set;}
    static readonly Dictionary<string,string> aliases=new(StringComparer.OrdinalIgnoreCase)
    {
        ["MobiCom_mn"]="мобиком мобикоммн монголия",["Tele2_ru"]="теле2 t2 т2 теледва",
        ["MegaFon_ru"]="мегафон мегафона",["MTN_cy"]="мтн кипр epic",["MTS_ru"]="мтс",
        ["Vodafone_hu"]="водафон венгрия",["Beeline_ru"]="билайн",["Yota_ru"]="йота",
        ["VimpelCom_ru"]="билайн beeline вимпелком",["MegaFon_Yota_ru"]="йота yota",
        ["Tele2_Sberbank_ru"]="сбермобайл сбербанк sbermobile",["mobilkom_by"]="а1 a1 velcom велком",
        ["MTS_by"]="мтс беларусь мтсby",["life_by"]="лайф life бест"
    };
    public static string Normalize(string s)
    {
        if(s.Length==0)return string.Empty;
        // Keep the original invariant Unicode casing semantics. Typical
        // names fit on the stack, pasted input must never grow the stack.
        Span<char> buffer=s.Length<=256?stackalloc char[s.Length]:new char[s.Length];
        int length=s.AsSpan().ToLowerInvariant(buffer);
        if(length<0){buffer=s.ToLowerInvariant().ToCharArray();length=buffer.Length;}
        int count=0;
        foreach(char c in buffer[..length])if(char.IsLetterOrDigit(c))buffer[count++]=c=='ё'?'е':c;
        return count==s.Length&&buffer.SequenceEqual(s.AsSpan())?s:new string(buffer[..count]);
    }
}
