using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace CarrierSelector;

// The guide is read-only. An example never carries a session, a package key or a write action.
internal sealed record GuideLink(string Label,string Url)
{
    // Group only destinations which passed the existing allowlist.
    public string Category=>new Uri(Url).Host switch
    {
        "support.apple.com"=>"Apple",
        "github.com"=>"Исходный проект",
        "4pda.to"=>"Отзывы на 4PDA",
        "msk.t2.ru" or "5g.t2.ru" or "www.company.rt.ru" or "blog.rt.ru" or "t.me" or
        "support.mts.ru" or "moskva.mts.ru" or "www.tbank.ru" or "www.yota.ru" or
        "volte.yota.ru" or "sbermobile.ru" or "gpbmobile.ru" or "lipetsk.beeline.ru" or
        "moskva.beeline.ru"=>"Операторы",
        _=>"Дополнительные материалы"
    };
    public bool Allowed=>Uri.TryCreate(Url,UriKind.Absolute,out var link)&&link.Scheme==Uri.UriSchemeHttps&&
        link.IsDefaultPort&&link.UserInfo==""&&(link.Host is "github.com" or "support.apple.com"
        or "support.mts.ru" or "moskva.mts.ru" or "www.tbank.ru" or "www.yota.ru" or "sbermobile.ru" or "gpbmobile.ru"
        or "www.company.rt.ru" or "lipetsk.beeline.ru"||
        Url is "https://msk.t2.ru/help/article/vowifi-technology" or "https://msk.t2.ru/help/article/ios-setup"
        or "https://msk.t2.ru/help/article/iphone14-tethering-setup"
        or "https://5g.t2.ru/"
        or "https://volte.yota.ru/"
        or "https://moskva.beeline.ru/customers/products/mobile/5g/"
        or "https://moskva.beeline.ru/shop/review/kak-vklyuchit-rezhim-modema-na-iphone/"
        or "https://blog.rt.ru/b2c/kak-vklyuchit-rezhim-modema-na-iphone-i-nastroit-razdachu-interneta.htm"
        or "https://t.me/megafon_online/1159"||
        link.Host=="4pda.to"&&System.Text.RegularExpressions.Regex.IsMatch(Url,
            @"\A"+System.Text.RegularExpressions.Regex.Escape("https://4pda.to/forum/index.php?showtopic=")+@"(?:1055886|1131653|1131658)&view=findpost&p=[1-9][0-9]{0,9}\z"));
}
internal sealed record GuideChoice(string Key,string Title,string Benefit,string Risk)
{
    public string Name=>Key.Split('@')[0];
    public string Label=>Key.Length==0?Title:Key.Replace('@',' ');
}
internal readonly record struct OperatorHit(string Detail,GuideChoice? Preview=null);
internal sealed record GuideOperator(string Id,string Name,string Country,string Native,string Apn,string Aliases,
    string Goal,string Base,GuideChoice[] Choices,string Report,string Check,string[] Refs,string Alert="",string VoicePolicy="",
    AccessPointAdvice? ManualApn=null)
{
    public string Caption=>Id=="other"?Name:Name+" · "+Country;
    // Phone recommendations, anecdotes and APN values must not produce
    // operator matches on an iPad. Its package index is searched separately.
    public string TabletSearch(GuideSet set)=>ProfileRow.Normalize(string.Join(" ",Name,Aliases,Country,
        Native.Length>0&&set.Find(Native)!=null?Native:"",
        Id=="t2"||TabletApnPair.Read(set.Target,Native)!=null?"APN":""));
    public OperatorHit? Find(GuideSet set,ProfileSearch words)
    {
        if(words.Length==0)return new OperatorHit("");
        if(set.Target.Tablet)return words.Match(TabletSearch(set))?new OperatorHit(""):null;
        // A query may combine an operator with a single recommendation or
        // observation. Never combine unrelated alternatives into one result.
        string Fields(params string[] values)=>string.Join(" ",values.Select(ProfileRow.Normalize));
        string identity=Fields(Name,Aliases,Country,Native,Apn);
        if(words.Match(identity))return new OperatorHit("");
        string core=identity+" "+Fields(Goal,Base);
        if(words.Match(core))return new OperatorHit("Штатные настройки");
        foreach(var c in Choices)
            if(c.Key.Length>0&&words.Match(identity+" "+Fields(c.Key)))return new OperatorHit(c.Label,c);
        foreach(var c in Choices)
        {
            string key=identity+" "+Fields(c.Key,c.Title,c.Benefit);
            if(words.Match(key))return new OperatorHit(c.Label,c);
            if(words.Match(key+" "+Fields(c.Risk)))return new OperatorHit(c.Label+" · Что учесть",c);
        }
        foreach(var (note,section) in new[]{(VoicePolicy,"Условия оператора"),(Alert,"Предупреждение"),
                                             (Report,"Что известно по отзывам"),(Check,"Что проверить на телефоне")})
            if(note.Length>0&&words.Match(identity+" "+Fields(note)))return new OperatorHit(section);
        return null;
    }
}
internal sealed record GuideNote(string Benefit,string Risk,string[] Refs);
internal sealed record GuideManual(string Date,GuideOperator[] Entries,Dictionary<string,GuideNote> Notes,
    Dictionary<string,GuideLink> Sources,TabletFindings? TabletApn=null)
{
    public GuideOperator? ById(string id)=>Entries.FirstOrDefault(e=>e.Id==id);
    internal AccessPointAdvice? Advice(string id)=>ById(id) is {ManualApn:{} tips} op&&tips.ValidFor(op,Sources)?tips:null;
    public GuideNote? NoteFor(string name,string version)=>Notes.GetValueOrDefault(name+"@"+version)??Notes.GetValueOrDefault(name);
    public GuideOperator? ByNative(string name)=>name==""?null:Entries.FirstOrDefault(e=>e.Native.Equals(name,StringComparison.OrdinalIgnoreCase));
}

internal sealed record GuideFile(string Name,string Version,bool Bundled,bool? International,string[] Values)
{
    public bool Preview { get; init; }
    internal static string PreviewNote(params GuideFile[] files)
    {
        var previews=files.Where(f=>f.Preview).Select(f=>ComparisonText.Cell(f.Caption)).Distinct().ToArray();
        return previews.Length==0?"":"Из проверенной прошивки Apple без сохранения пакета — "+string.Join(", ",previews)+".";
    }
    public DeviceEvidence? DeviceEvidence {get;init;}
    public VoiceMode[]? VoiceModes {get;init;}
    public string Id=>Name+"@"+Version;
    public string Caption=>Name+" "+Version;
    public string LongTitle=>Caption+(Bundled?" · В комплекте":"");
    public override string ToString()=>LongTitle;
    public string SortKey=>string.Join(".",Version.Split('.').Select(elt=>elt.PadLeft(8,'0')));
    public string Field(string label)
    {
        int i=Array.IndexOf(Handbook.Examples.Fields,label);
        return i>=0&&i<Values.Length?Values[i]:"Нет данных";
    }
    public Location Region=>Location.ForName(Name,International);
    public static GuideFile From(ProfileRow entry)=>new(entry.Name,entry.Version,entry.Bundled,entry.Data.GlobalFlag,
        entry.CanCompare&&entry.Data.Features.Count>0?
            Handbook.Examples.Fields.Select(k=>entry.Data.Features.GetValueOrDefault(k,"Нет данных")).ToArray():[])
        {
            Preview=entry.Preview,
            DeviceEvidence=entry.CanCompare?entry.Data.DeviceEvidence:null,
            VoiceModes=entry.CanCompare?entry.Data.VoiceModes:null
        };
}
internal sealed record GuideSet(Firmware Target,string Title,GuideFile[] Files)
{
    // An explicit version (notably Telia_dk 68.0) must never be silently replaced by the latest one.
    public GuideFile? Find(string key)
    {
        if(string.IsNullOrEmpty(key))return null;
        if(key.Contains('@'))return Files.FirstOrDefault(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Id,key));
        return Files.Where(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Name,key)).OrderBy(x=>x.Bundled)
            .ThenByDescending(x=>x.SortKey,StringComparer.Ordinal).FirstOrDefault();
    }
}
internal sealed record CountryDefaults(Firmware Target,string Russia,string Belarus);
internal sealed record GuideSamples(string[] Fields,GuideSet[] Snapshots);
internal static class Handbook
{
    static T Read<T>(string name)
    {
        using var stream=typeof(Handbook).Assembly.GetManifestResourceStream("CarrierSelector."+name+".json")
            ??throw new InvalidDataException("Справочник недоступен.");
        return JsonSerializer.Deserialize<T>(stream,JsonFormat.Options)??throw new InvalidDataException("Не удалось прочитать справочник.");
    }
    static readonly Lazy<GuideManual> manual=new(()=>Read<GuideManual>("ProfileGuide"));
    static readonly Lazy<RadioVariant[]> radio=new(()=>RadioVariant.Checked(
        Read<RadioVariant[]>("RadioVariants"),Read<RadioVariant[]>("TabletVariants")));
    internal static IReadOnlyList<RadioVariant> Variants=>radio.Value;
    static readonly Lazy<CountryDefaults[]> country=new(()=>Read<CountryDefaults[]>("CountryDefaults"));
    internal static IReadOnlyList<CountryDefaults> Countries=>country.Value;
    static readonly Lazy<GuideSamples> samples=new(()=>
    {
        var original=Read<GuideSamples>("GuideExamples");
        var extra=typeof(Handbook).Assembly.GetManifestResourceNames()
            .Where(s=>s.StartsWith("CarrierSelector.Example.",StringComparison.Ordinal)&&s.EndsWith(".json",StringComparison.Ordinal))
            .OrderBy(s=>s,StringComparer.Ordinal).Select(s=>Read<GuideSet>(s["CarrierSelector.".Length..^5]));
        var result=original with {Snapshots=[..original.Snapshots,..extra]};
        var details=Read<GuideDetails>("GuideDetails");
        foreach(var set in result.Snapshots)details.Attach(set);
        return result;
    });
    public static GuideManual Manual=>manual.Value;
    public static GuideSamples Examples=>samples.Value;
    public static GuideSet? Exact(Firmware? target)=>target==null?null:Examples.Snapshots.FirstOrDefault(x=>x.Target.Same(target));
    public static readonly (string Title,int[] Index)[] Groups=
    [
        ("Проверка услуг оператором",[30]),
        ("Звонки и звук",[0,1,6,18,19]),
        ("Звонки по Wi-Fi",[2,3,4,5,16,17]),
        ("Сеть и меню устройства",[7,8,9,10,20,21,22]),
        ("Сообщения и USSD",[11,12,23,24,13,27]),
        ("Интернет и раздача",[14,15,25,26]),
        ("Голосовая почта",[28,29])
    ];
    public const string Server="Сервер проверки услуг";
    public const string Absent="Не указан";
    public const string Hidden="Адрес скрыт";
    public static bool HasServer(string value)=>value==Hidden||value.Contains('.');
    public static string ServerNotice(string value)=>value switch
    {
        Absent=>"В разделе CarrierEntitlements нет адреса. Устройство может использовать другие службы.",
        Hidden=>"Адрес сервера указан, но безопасно показать домен не удалось.",
        "" or "Нет данных"=>"Не удалось прочитать адрес для этой модели. Наличие сервера неизвестно.",
        _=>"Устройство может обращаться к этому серверу для проверки услуг. Домен в файле не доказывает отправку данных."
    };
    public static string Tip(string key)=>key switch
    {
        string k when k.StartsWith("Режим EVS ",StringComparison.Ordinal)=>
            "Номер обозначает порядок записей в файле. "+VoiceMode.Limit+" "+VoiceMode.Redundancy,
        ProfileAttribute.Listed=>"Модель сопоставлена со списком устройств пакета. Наличие в списке не гарантирует работу услуг. Отсутствие модели и отсутствие самого списка — разные случаи.",
        ProfileAttribute.Scope=>"Профиль может содержать общие настройки и дополнения для отдельных аппаратных плат. Название модели на коробке не всегда определяет вариант платы.",
        ProfileAttribute.Conditions=>"В списке устройств найдены отдельные правила для SIM. Применимость к конкретному абоненту по этому признаку определить нельзя.",
        Server=>"Домен из CarrierEntitlements → ServerAddress. Это отдельная проверка услуг, независимо от APN. CarrierPrism к этому серверу не подключается. Отсутствие адреса не исключает других запросов.",
        "VoLTE по умолчанию"=>"Голос в LTE. Значение пакета не подтверждает регистрацию номера в сети IMS.",
        "Переключатель VoLTE"=>"Скрытый переключатель не означает, что голос в LTE отключён.",
        "VoWiFi без проверки услуги"=>"Параметр проверки со стороны iPhone. Сам оператор должен разрешить звонки по Wi-Fi.",
        "Приоритет звонков" or "Приоритет в роуминге"=>"IMS не означает принудительный Wi-Fi. Выбор зависит от профиля, iOS и условий сети. «Не задан» означает, что явного приоритета в файле нет.",
        "Передача звонка между сетями"=>"Признак передачи вызова в настройках Wi-Fi. Это не проверка SRVCC, то есть перехода текущего звонка из LTE в 2G или 3G.",
        "EVS"=>"Кодек речи. SWB означает сверхширокую полосу. Для его использования нужны совместимые устройства и сеть на обоих концах вызова.",
        "Сервер конференций"=>"Если адрес строится по SIM, в него подставляются коды сети SIM. Фиксированный адрес может быть чужим. Фактическое объединение звонков нужно проверить.",
        "VoNR по умолчанию"=>"Голос по радиосети 5G. Необходима поддержка со стороны сети и iPhone.",
        "Выбор 5G в меню" or "5G Авто по умолчанию" or "5G по умолчанию"=>"Это параметр файла. Для подключения нужны доступный диапазон, покрытие, подходящая модель, тариф и разрешение оператора.",
        "SMS через IMS в Wi-Fi"=>"Приём SMS при отсутствии сотового сигнала проверяется отдельно от VoWiFi. SMS и iMessage используют разные механизмы.",
        "SMS через IMS в LTE" or "SMS через IMS в 5G"=>"Параметр передачи обычных SMS через IMS в указанном типе сети. Не является тестом доставки.",
        "Резервная отправка SMS через 2G/3G"=>"Разрешение на возврат к сети с коммутацией каналов для SMS при VoLTE. Требуется доступное покрытие.",
        "USSD через IMS"=>"Короткие запросы к оператору. Наличие параметра не подтверждает ответ сети.",
        "APN интернета" or "Режим модема" or "APN для MMS"=>"Точка доступа в файле. Возможность изменения на устройстве зависит от оператора. Используйте данные своей SIM.",
        "Номер активации iMessage"=>"Тип адресата служебной SMS. При повторной активации возможна плата по тарифу. Номер из профиля набирать не нужно.",
        "Кнопка голосовой почты" or "Визуальная почта · настройки IMAP"=>"Кнопка вызова и визуальный автоответчик работают по-разному. Иностранный номер может тарифицироваться отдельно.",
        "Имя при Wi-Fi-звонке" or "Подпись сети LTE"=>"Подпись в настройках пакета. Название на дисплее может зависеть от SIM и текущей сети.",
        _=>"Явный параметр в файле для выбранной модели. Если записи нет, сделать вывод о работе функции нельзя."
    };
}
