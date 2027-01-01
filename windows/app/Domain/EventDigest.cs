using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CarrierSelector;

// Each output element is selected from a closed vocabulary or reconstructed
// from numbers. Event text and context may contain user-supplied strings,
// including material from journals written by earlier releases.
internal static partial class EventDigest
{
    static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    static readonly string[] Stamps=["yyyy-MM-dd'T'HH:mm:ssK","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"];
    static string Clock(string? value)
    {
        if(value is {Length:8}&&TimeOnly.TryParseExact(value,"HH:mm:ss",Culture,DateTimeStyles.None,out var time))
            return time.ToString("HH:mm:ss",Culture);
        if(value is {Length:>=19 and <=33}&&DateTimeOffset.TryParseExact(value,Stamps,Culture,
                DateTimeStyles.None,out var date))
            return date.LocalDateTime.ToString("HH:mm:ss",Culture);
        return "—";
    }

    // An embedded label in an identifier or an unrelated word is not an event.
    // Keep natural spellings such as USB-C, USB-кабель, eSIM and SIM-карта.
    [GeneratedRegex(@"(?<![\p{L}\p{N}_-])(?:USB|iPhone|iPad)(?![\p{L}\p{N}_]|-\p{N})",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex DeviceWord();
    [GeneratedRegex(@"(?<![\p{L}\p{N}_-])e?SIM(?![\p{L}\p{N}_]|-\p{N})",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex LineWord();

    static string Topic(string text,bool issue)
    {
        if(issue&&SupportReport.EventReason(text) is {} reason)return reason;
        bool Has(string term)=>text.Contains(term,StringComparison.OrdinalIgnoreCase);
        if(Has("отмен")||Has("остановлен"))return "Остановка операции";
        // The worker reports transport phases using the same words as restore
        // and signature checks. Match those phrases before broad topic stems.
        if(Has("возврата устройства по USB")||Has("восстановление соединения по USB")||
           Has("соединение по USB не восстановилось"))return "Связь с устройством";
        if(Has("сверка профилей по USB")||Has("сверяем профили")||
           Has("обновления данных SIM"))return "Профили";
        if(Has("целостност")||Has("подпис")&&!Has("подписк")&&!Has("подписок")||
           Has("сверк")&&(Has("Apple")||Has("ZIP")||Has("архив")||Has("файл")))return "Проверка подлинности";
        if(Has("откат")||Has("возврат")||Has("восстановл"))return "Восстановление";
        if(Has("привязк")||Has("привязок")||Has("план установ"))return "Привязки профилей";
        if(Has("удаление скачан")||Has("сохранение ZIP"))return "Локальные данные";
        if(Has("обновлени")||Has("список версий")||Has("списка iOS")||
           Has("список выпусков")||Has("списка выпусков")||Has("проверка выпусков"))return "Проверка обновлений";
        if(Has("перезагруз"))return "Перезагрузка";
        if(Has("портативн")||Has("папк")||Has("кеш")||Has("хранилищ"))return "Локальные данные";
        if(Has("скач")||Has("загру")||Has("очеред"))return "Загрузка";
        if(Has("каталог"))return "Каталог профилей";
        if(Has("устройств")||DeviceWord().IsMatch(text))return "Связь с устройством";
        if(LineWord().IsMatch(text))return "Сотовая линия";
        if(Has("пакет")||Has("профил"))return "Профили";
        return "Другое событие";
    }

    internal static string Format(IReadOnlyList<ArchiveLine> source,bool english=false)
    {
        var buffer=new StringBuilder();
        buffer.AppendLine($"CarrierPrism {SupportReport.AppVersion} · {(english?"Activity log":"Журнал событий")} · {source.Count}");
        buffer.AppendLine(english?"Local time, type and event topic. Original messages are excluded.":
            "Местное время, тип и тема события. Исходные сообщения исключены.");
        for(int i=0;i<source.Count;i++)
        {
            var row=source[i];
            var kind=row?.Kind switch{"error"=>"Ошибка","warn"=>"Предупреждение","good"=>"Готово",_=>"Событие"};
            var topic=Topic(row?.Text??"",row?.Kind is "error" or "warn");
            if(english){kind=SupportReport.EnglishLabel(kind);topic=SupportReport.EnglishLabel(topic);}
            buffer.AppendLine($"{i+1}. {Clock(row?.Time)}   {kind}   ·   {topic}");
        }
        return buffer.ToString();
    }
}
