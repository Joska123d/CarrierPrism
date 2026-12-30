using System.Globalization;
using System.Text;

namespace CarrierSelector;

// Each output element is selected from a closed vocabulary or reconstructed
// from numbers. Event text and context may contain user-supplied strings,
// including material from journals written by earlier releases.
internal static class EventDigest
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

    static string Topic(string text,bool issue)
    {
        if(issue&&SupportReport.EventReason(text) is {} reason)return reason;
        bool Has(string term)=>text.Contains(term,StringComparison.OrdinalIgnoreCase);
        if(Has("отмен")||Has("остановлен"))return "Остановка операции";
        if(Has("подпис")||Has("целостност")||Has("сверк"))return "Проверка подлинности";
        if(Has("обновлени")||Has("список версий")||Has("списка iOS"))return "Проверка обновлений";
        if(Has("откат")||Has("возврат")||Has("восстановл"))return "Восстановление";
        if(Has("привязк")||Has("план установ"))return "Привязки профилей";
        if(Has("перезагруз"))return "Перезагрузка";
        if(Has("портативн")||Has("папк")||Has("кеш")||Has("хранилищ"))return "Локальные данные";
        if(Has("скач")||Has("загру")||Has("очеред"))return "Загрузка";
        if(Has("каталог"))return "Каталог профилей";
        if(Has("USB")||Has("устройств")||Has("iPhone")||Has("iPad"))return "Связь с устройством";
        if(Has("SIM"))return "Сотовая линия";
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
