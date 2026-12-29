namespace CarrierSelector;

// Preferences are prompts for comparison only. No weights or synthetic
// probability of service. The same rules apply to both sides of the comparison.
[Flags]
internal enum LineWish { None=0, Home=1, Roaming=2, Sms=4, Airplane=8, Tether=16 }
internal enum WishState { Unknown, Matches, Conflict, Different }
internal sealed record WishFact(LineWish Wish,WishState State,string Text);
internal static class SetupBenefits
{
    internal static readonly LineWish[] All=[LineWish.Home,LineWish.Roaming,LineWish.Sms,LineWish.Airplane,LineWish.Tether];

    internal static string Title(LineWish wish)=>wish switch
    {
        LineWish.Home=>"Приоритет Wi-Fi",
        LineWish.Roaming=>"VoWiFi за рубежом",
        LineWish.Sms=>"SMS по Wi-Fi",
        LineWish.Airplane=>"Авиарежим",
        LineWish.Tether=>"Раздача интернета",
        _=>""
    };
    internal static IEnumerable<LineWish> Allowed(bool tablet)=>All.Where(x=>!tablet||x==LineWish.Tether);
    internal static WishFact[] Read(bool tablet,LineWish flags,GuideFile? current,GuideFile? candidate)=>
        Allowed(tablet).Where(x=>(flags&x)!=0).Select(x=>ReadOne(x,current,candidate)).ToArray();

    static WishFact ReadOne(LineWish wish,GuideFile? current,GuideFile? file)
    {
        WishFact Unknown(string detail)=>new(wish,WishState.Unknown,detail);
        WishFact Yes(string detail)=>new(wish,WishState.Matches,detail);
        WishFact No(string detail)=>new(wish,WishState.Conflict,detail);
        if(file==null)return Unknown("нет точного файла");
        switch(wish)
        {
            case LineWish.Home:
                return file.Field("Приоритет звонков") switch{
                    "Wi-Fi"=>Yes("в профиле предпочтителен Wi-Fi"),
                    "Сотовая сеть"=>No("в приоритете сотовая сеть"),
                    "IMS"=>Unknown("указан IMS, выбор сети не определён"),
                    _=>Unknown("приоритет не указан")};
            case LineWish.Roaming:
                return file.Field("VoWiFi в роуминге") switch{
                    "Включено"=>Yes("разрешено профилем, уточните условия у оператора"),
                    "Выключено"=>No("запрещено профилем"),
                    _=>Unknown("нет явной настройки для роуминга")};
            case LineWish.Sms:
                return file.Field("SMS через IMS в Wi-Fi") switch{
                    "Включено"=>Yes("включено в профиле, проверьте приём обычных SMS"),
                    "Выключено"=>No("отключено в профиле"),
                    _=>Unknown("нет явной настройки SMS через IMS по Wi-Fi")};
            case LineWish.Airplane:
                return file.AirplaneCalls switch{
                    true=>Yes("профиль разрешает звонки по Wi-Fi"),
                    false=>No("профиль запрещает звонки по Wi-Fi"),
                    null=>Unknown("нет явного разрешения или запрета звонков")};
            default:
                string? previous=AccessPoint(current,"Режим модема"),next=AccessPoint(file,"Режим модема");
                if(next==null)return Unknown("проверьте APN для режима модема");
                if(previous==null)return Unknown($"в файле APN {next}, текущий адрес неизвестен");
                return StringComparer.OrdinalIgnoreCase.Equals(previous,next)
                    ?Yes($"APN совпадает ({next}), проверьте тариф")
                    :new(wish,WishState.Different,$"в файлах разные APN ({previous} и {next}), сверьте их с оператором");
        }
    }

    internal enum MatchLevel { Complete, NeedsCheck, Conflict, Unavailable }
    internal static MatchLevel Evaluate(IReadOnlyCollection<WishFact> facts,bool canUse)
    {
        if(!canUse)return MatchLevel.Unavailable;
        if(facts.Any(x=>x.State==WishState.Conflict))return MatchLevel.Conflict;
        return facts.Count>0&&facts.All(x=>x.State==WishState.Matches)
            ?MatchLevel.Complete:MatchLevel.NeedsCheck;
    }
    internal static string Conclusion(IEnumerable<MatchLevel> choices)
    {
        var usable=choices.Where(x=>x!=MatchLevel.Unavailable).ToArray();
        if(usable.Length==0)return "Сейчас нет доступных вариантов для проверки. Оставьте текущий профиль и проверьте состояние пакетов.";
        if(usable.Any(x=>x==MatchLevel.Complete))return "Сначала показаны файлы, в которых совпали все отмеченные условия. Услуги зависят от тарифа и сети.";
        if(usable.All(x=>x==MatchLevel.Conflict))return "Каждый вариант противоречит хотя бы одному пожеланию. Лучше оставить текущий профиль.";
        return "Ни один вариант не подтверждает все пожелания по файлу. Если связь устраивает, лучше оставить текущий профиль.";
    }

    internal static string? AccessPoint(GuideFile? file,string field)
    {
        if(file==null)return null;
        var raw=file.Field(field);
        int cut=raw.IndexOf(" · ",StringComparison.Ordinal);
        return cut is >0 and <=100&&raw[(cut+3)..] is ("редактируется" or "фиксирован" or "нет флага правки")&&
            raw[..cut].All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '-' or '_')?raw[..cut]:null;
    }
}
