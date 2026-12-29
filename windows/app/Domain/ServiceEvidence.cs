using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// Facts from the signed CarrierEntitlements block are tied to the complete
// public reading, including file identity, model, board and firmware. The
// embedded data only describes the file. It cannot change a choice or a URL.
internal sealed record ServiceRecord(int Protocol,int Update,int Recheck,int Extra,
    int Transfer,int Preflight,int Actions,string[] Seals)
{
    public bool NoAddress {get;init;}
    public bool UpdateText {get;init;}
    public bool ProtocolNumber {get;init;}
    internal bool Structure=>Protocol is 0 or 2&&Update is >=0 and <=9999&&
        Recheck is >=0 and <=9999&&Extra is >=0 and <=99&&Actions is >=0 and <=99&&
        Transfer is >=-1 and <=1&&Preflight is >=-1 and <=1&&
        (!NoAddress||Protocol==0&&Update==0&&Recheck==0&&Extra==0&&Transfer==0&&Preflight==0&&Actions==0)&&
        (!UpdateText||Update==24)&&(!ProtocolNumber||Protocol==2);
    internal bool Valid=>Structure&&!NoAddress&&!UpdateText&&!ProtocolNumber&&Seals is {Length:>0 and <=32768};

    internal string Connection
    {
        get
        {
            if(NoAddress)return "Раздел проверки услуг есть. В нём только два параметра — SupportedAuthorizationTokens и SupportedEntitlements. Адрес сервера не указан.";
            var text=new List<string>{"Для проверки услуг в профиле указан HTTPS."};
            if(Protocol!=0)text.Add($"Версия протокола проверки — {Protocol}"+(ProtocolNumber?" (число).":"."));
            if(Extra!=0)text.Add($"Дополнительных адресов — {Extra}.");
            if(Actions!=0)text.Add($"Записей в перечне действий — {Actions}.");
            if(Update!=0||Recheck!=0)
            {
                var periods=new List<string>();
                if(Update!=0)periods.Add(UpdateText?$"UpdatePeriod «{Update}» (текст)":$"UpdatePeriod {Update}");
                if(Recheck!=0)periods.Add($"ProvisioningRecheckPeriod {Recheck}");
                text.Add("Интервалы в записи профиля · "+string.Join(", ",periods)+".");
            }
            return string.Join(" ",text);
        }
    }

    internal string Moving
    {
        get
        {
            string cross=Transfer switch
            {
                1=>"Включён флаг переноса SIM между платформами. Для переноса eSIM нужны два совместимых устройства и поддержка оператора.",
                -1=>"В файле отключён флаг переноса SIM между платформами.",
                _=>""
            };
            string before=Preflight switch
            {
                1=>"Предусмотрена предварительная проверка на исходном устройстве.",
                -1=>"Флаг предварительной проверки на исходном устройстве выключен.",
                _=>""
            };
            return (cross+" "+before).Trim();
        }
    }
}

internal sealed record ServiceEvidence(int Schema,ServiceRecord[] Groups)
{
    internal Dictionary<string,ServiceRecord>? Index()
    {
        if(Schema!=1||Groups is not {Length:>0 and <=2048})return null;
        var index=new Dictionary<string,ServiceRecord>(StringComparer.Ordinal);
        foreach(var group in Groups)
        {
            if(group==null||!group.Valid||index.Count+group.Seals.Length>65536)return null;
            foreach(string seal in group.Seals)
                if(seal is not {Length:64}||!seal.All(char.IsAsciiHexDigitLower)||!index.TryAdd(seal,group))
                    return null;
        }
        return index;
    }

    internal static ServiceRecord? Find(GuideFile file)
    {
        if(ArchiveStory.FromArchive(file))return ArchiveStory.Service(file);
        if(file.Values is not {Length:31}||file.Values[30] is not {Length:>0} value||
           !Handbook.HasServer(value)||file.FieldBasis is not {Length:>0 and <=1200} basis||
           (file.CatalogFamily??file.ArchiveTarget) is not {} actual||
           file.ArchiveTarget!=null&&!actual.Same(file.ArchiveTarget)||
           string.IsNullOrEmpty(actual.Product)||string.IsNullOrEmpty(actual.Build)||
           string.IsNullOrEmpty(actual.Hardware)||FieldContext.Platform(file)!=actual.Tablet||
           Handbook.ServiceRecords is not {} index)return null;
        var target=actual;
        if(file.CatalogFamily!=null)
        {
            if(Handbook.Reference(actual) is not {} verified)return null;
            if(verified.Match is {} link)
            {
                if(file.Bundled)return null;
                target=link.Source;
            }
        }
        static bool Unsafe(string? v)=>v==null||v.Length>4096||v.Contains('\n')||v.Contains('\r');
        if(file.Values.Any(Unsafe)||Unsafe(file.Name)||Unsafe(file.Version)||Unsafe(basis)||
           Unsafe(target.Product)||Unsafe(target.Hardware)||Unsafe(target.Build))return null;
        string raw=string.Join('\n',target.Product,target.Hardware.ToUpperInvariant(),target.Build,
            file.Name,file.Version,file.Bundled?"1":"0",basis,string.Join('\n',file.Values));
        string id=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        return index.GetValueOrDefault(id);
    }
}

internal static partial class Handbook
{
    static readonly Lazy<Dictionary<string,ServiceRecord>?> services=new(()=>
    {
        try{return Read<ServiceEvidence>("ServiceRecords")?.Index();}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return null;}
    });
    internal static IReadOnlyDictionary<string,ServiceRecord>? ServiceRecords=>services.Value;
}
