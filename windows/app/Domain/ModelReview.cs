namespace CarrierSelector;

// One controlled comparison of four Apple bundles. No name-based guesses for
// a later model or a different firmware. This never governs an installation.
internal sealed record ModelReview(string Build,bool InList)
{
    internal string Title=>$"iOS 27.2.1 ({Build}) · профили 73.0";
    internal string List=>InList
        ?"Во всех четырёх профилях плата этой модели есть в списке устройств."
        :"Ни в одном из четырёх профилей плата этой модели не указана в списке устройств.";
    internal string Files=>InList
        ?"У МТС, МегаФона и билайна по 7 файлов. В каждом пакете есть дополнение для этой платы."
        :"У МТС, МегаФона и билайна по 4 файла. Отдельных настроек для этой платы в них нет.";
    internal const string Common="Проверили 31 вариант iPhone. Везде у t2 один и тот же пакет из 4 файлов.";
    internal const string Scope="Источник — файлы профилей и список supported_devices.plist в прошивке Apple. Упоминание модели в списке само по себе не определяет, будут ли на SIM работать VoLTE, вызовы по Wi-Fi и 5G.";

    internal static ModelReview? For(PhoneModel m)
    {
        if(m.Tablet||string.IsNullOrEmpty(m.Hardware))return null;
        var item=Checked.GetValueOrDefault(m.Product);
        if(!string.Equals(item.Board,m.Hardware,StringComparison.OrdinalIgnoreCase)||
           BuiltInReleases.All.GetValueOrDefault(m.Product)?.Count(r=>
               r.Build==item.Build&&r.Version=="27.2.1"&&r.Channel=="stable")!=1)return null;
        return new(item.Build,item.Listed);
    }

    // Exact ProductType, DeviceClass and build. See docs/portable/Compatibility.md.
    static readonly Dictionary<string,(string Board,string Build,bool Listed)> Checked=new(StringComparer.Ordinal)
    {
        ["iPhone13,1"]=("D52GAP","24B156",true),
        ["iPhone13,2"]=("D53GAP","24B156",true),
        ["iPhone13,3"]=("D53PAP","24B156",true),
        ["iPhone13,4"]=("D54PAP","24B156",true),
        ["iPhone14,2"]=("D63AP","24B156",true),
        ["iPhone14,3"]=("D64AP","24B156",true),
        ["iPhone14,4"]=("D16AP","24B156",true),
        ["iPhone14,5"]=("D17AP","24B156",true),
        ["iPhone14,6"]=("D49AP","24B156",true),
        ["iPhone14,7"]=("D27AP","24B156",false),
        ["iPhone14,8"]=("D28AP","24B156",false),
        ["iPhone15,2"]=("D73AP","24B156",false),
        ["iPhone15,3"]=("D74AP","24B156",false),
        ["iPhone15,4"]=("D37AP","24B156",false),
        ["iPhone15,5"]=("D38AP","24B156",false),
        ["iPhone16,1"]=("D83AP","24B156",false),
        ["iPhone16,2"]=("D84AP","24B156",false),
        ["iPhone17,1"]=("D93AP","24B156",false),
        ["iPhone17,2"]=("D94AP","24B156",false),
        ["iPhone17,3"]=("D47AP","24B156",false),
        ["iPhone17,4"]=("D48AP","24B156",false),
        ["iPhone17,5"]=("V59AP","24B156",false),
        ["iPhone18,1"]=("V53AP","24B156",false),
        ["iPhone18,2"]=("V54AP","24B156",false),
        ["iPhone18,3"]=("V57AP","24B156",false),
        ["iPhone18,4"]=("D23AP","24B156",false),
        ["iPhone18,5"]=("V159AP","24B156",false),
        ["iPhone19,2"]=("V63AP","24B156",false),
        ["iPhone19,3"]=("V64AP","24B156",false),
        ["iPhone19,4"]=("V68AP","24B91034",false),
        ["iPhone19,7"]=("V64SAP","24B156",false),
    };
}
