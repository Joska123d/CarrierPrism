using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// A second pass checks presence in the main OS file and in each country
// file. Unknown is never promoted to an explicit false. For APNs a match
// means the service role bit was present, not merely an APN array.
internal sealed record LayerSurvey(string General,string Countries,int Count,bool ImsApn)
{
    public bool WifiPair {get;init;}
    internal bool ValidFor(string policy,bool full,bool tablet)
    {
        if(Count!=(full?225:2)||!SystemEvidence.Flags(General,31)||!SystemEvidence.Flags(Countries,31)||
           General.Contains('.')||Countries.Contains('.')||(ImsApn||WifiPair)&&tablet||!FileTrace.ValidSystem(policy))return false;
        for(int i=0;i<31;i++)
        {
            if(policy[i]!='-'&&General[i]!='+')return false;
            if((policy[i+32]!='-'||policy[i+64]!='-')&&Countries[i]!='+')return false;
        }
        return true;
    }
    internal bool Omitted(int i)=>i is >=0 and <31&&General[i]=='-'&&Countries[i]=='-';
    internal string Scope=>Count==2?"файлах России и Беларуси":$"{Count} региональных файлах";
    internal string ScopeFact(int i)
    {
        if(!Omitted(i))return "";
        string what=i is 14 or 15 or 25?"такой роли APN":i==6?"списка AudioCodecs":"этого параметра";
        return $"В Default.bundle и {Scope} {what} нет.";
    }
}

// Device and OS observations never contribute to a profile's feature map.
// Only a matching product, board, version, build and policy may use a record.
internal sealed record SystemEvidence(int Schema,string[] Keys,string[] Additional,
    SystemEvidence.Row[] Sets,Dictionary<string,string[]> Regions)
{
    internal sealed record Row(Firmware Target,string Policy,string Details,string Russia,string Belarus,bool Regions,LayerSurvey? Survey=null);
    internal static readonly string[] ExpectedKeys=[
        "Enable4GByDefault","Show4GSwitch","IMSConfig.SMS.enableInNonVoLTEMode",
        "ShowWiFiCallingWarningUnsupportedCarrier","SupportsSupplementaryServicesOver3GPP",
        "Enable5GStandaloneByDefault","Show5GStandaloneSwitch","ShowVolteWarningUnsupportedCarrier"
    ];
    internal static readonly string[] ExpectedAdditional=["SupportsNRNSAInboundRoaming","IMSConfig.AllowWiFiCallingInAirplaneMode"];
    internal static bool Flags(string? value,int n)=>value!=null&&value.Length==n&&value.All(x=>x is '+' or '-' or '.');
    internal OsObservations? Lookup(Firmware? target,string? policy)
    {
        if(target==null||Schema!=1||Sets is not {Length:>0 and <=1024}||
            Keys==null||!Keys.SequenceEqual(ExpectedKeys)||Additional==null||!Additional.SequenceEqual(ExpectedAdditional)||
            !FileTrace.ValidSystem(policy))return null;
        Row? match=null;
        foreach(var row in Sets)
        {
            if(row?.Target==null||!target.Same(row.Target))continue;
            if(match!=null||row.Policy!=policy||!Flags(row.Details,8)||!Flags(row.Russia,2)||!Flags(row.Belarus,2))return null;
            match=row;
        }
        if(match==null)return null;
        var survey=match.Survey?.ValidFor(match.Policy,match.Regions,target.Tablet)==true?match.Survey:null;
        return new(target.Tablet,NetworkGuide.For(target.Product),match.Details,match.Russia,match.Belarus,match.Regions,survey);
    }
}
internal static partial class Handbook
{
    static readonly Lazy<SystemEvidence?> observations=new(()=>
    {
        try{return Read<SystemEvidence>("SystemEvidence");}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return null;}
    });
    internal static OsObservations? ContextFor(Firmware? model,string? policy)=>
        observations.Value?.Lookup(model,policy)??EditionContext(model,policy);
}

internal sealed record OsObservations(bool Tablet,RadioClass Radio,string Details,string Russia,string Belarus,bool Regions,LayerSurvey? Survey=null)
{
    internal IReadOnlyDictionary<string,string[]>? EditionRegions {get;init;}
    internal string[]? Country(string key)=>EditionRegions==null?
        (Tablet?null:Handbook.RegionalSettings?.GetValueOrDefault(key)):EditionRegions.GetValueOrDefault(key);

    internal string Services(int i)
    {
        if(Survey is not {} survey||!survey.Omitted(i))return "";
        if(i==6&&survey.ImsApn)return "ОС · есть APN для IMS";
        if(i==18&&Status(4) is {} flag)return "ОС · доп. услуги 3GPP "+flag;
        if(i==27&&Status(2) is {} sms)return "ОС · SMS вне VoLTE "+sms;
        return i switch
        {
            28 or 29 or 30=>survey.Count==2?"В ОС, РФ и РБ тоже не задано":$"Проверены ОС и {survey.Count} регионов",
            _=>""
        };
    }
    internal string Corroboration(int i,string value)
    {
        if(Survey is not {ImsApn:true}||i!=6||value!="ОС · есть APN для IMS")return "";
        return "В общих настройках у APN ims есть роль IMS (type-mask 131072). По этой записи нельзя выбрать или подтвердить кодек.";
    }

    internal string? Status(int index)=>index>=0&&index<Details.Length?Details[index] switch
    {
        '+'=>"вкл.",'-'=>"выкл.",_=>null
    }:null;
    internal string Extra(int i)
    {
        string Title(int column,string display)=>Status(column) is {} state?"В Default.bundle поле "+
            SystemEvidence.ExpectedKeys[column]+" ("+display+") — "+state:"";
        return i switch
        {
            0 or 1=>Title(7,"предупреждение о неподдерживаемом VoLTE"),
            2 or 5=>Title(3,"предупреждение о неподдерживаемых вызовах по Wi-Fi"),
            7 or 8 when Radio==RadioClass.LteOnly=>"Модем этой модели поддерживает сети до LTE. Ключ 5G в пакете не меняет возможности модема.",
            7 or 8=>Title(5,"отдельный режим 5G SA"),
            9=>Title(6,"показ меню 5G SA"),
            10 or 20=>Title(1,"общий переключатель 4G"),
            11 or 12 or 23 or 24=>Title(2,"SMS вне режима VoLTE"),
            18 when Title(4,"дополнительные услуги 3GPP") is {Length:>0} conf=>
                conf+" Это отдельная группа услуг, по ней нельзя определить сервер конференций.",
            27 when Title(2,"SMS вне режима VoLTE") is {Length:>0} sms=>
                sms+" Это правило доставки, адрес активации iMessage задаётся отдельно.",
            13=>Title(4,"общая настройка дополнительных услуг 3GPP") is {Length:>0} note
                ?note+" Это отдельная настройка, по ней нельзя судить о доступности USSD через IMS.":"",
            21=>Title(0,"4G по умолчанию"),
            _=>""
        };
    }
    internal string Hint(int i)=>i switch
    {
        7 or 8 or 9 or 10 when Radio==RadioClass.LteOnly=>"Модем этой модели · до LTE",
        7 or 8 when Status(5) is {} flag=>"ОС · отдельный режим 5G SA "+flag,
        9 when Status(6) is {} flag=>"ОС · меню 5G SA "+flag,
        10 or 20 when Status(1) is {} flag=>"ОС · общий выбор 4G "+flag,
        13 when Status(4) is {} flag=>"ОС · доп. услуги 3GPP "+flag,
        21 when Status(0) is {} flag=>"ОС · 4G по умолчанию "+flag,
        _=>""
    };
}
