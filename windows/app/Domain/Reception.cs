namespace CarrierSelector;

// Manually reported observations, never a modem reading or a service test.
// No address, tower identifier, free text or device information is collected.
internal enum ReceptionMark { Unchecked, Offline, LteIcon, FiveIcon, ActiveNr }
internal readonly record struct ReceptionResult(string Heading,string Note);
internal readonly record struct Reception
{
    internal static readonly string[] Labels=["Не проверено","Мобильный интернет не работает",
        "Виден LTE или 4G","Виден значок 5G","В данных сети видна активная NR"];
    internal bool SameLine {get;private init;}
    internal ReceptionMark Window {get;private init;}
    internal ReceptionMark Inside {get;private init;}
    internal bool Ready=>SameLine&&Window!=0&&Inside!=0;
    internal Reception Confirm(bool value)=>value?this with{SameLine=true}:default;
    internal Reception Mark(bool window,int value)
    {
        if(!SameLine||value<0||value>=Labels.Length)return this;
        return window?this with{Window=(ReceptionMark)value}:this with{Inside=(ReceptionMark)value};
    }
    internal ReceptionResult Result
    {
        get
        {
            if(!SameLine)return new("Сначала проверьте линию",
                "Выберите одну SIM для интернета. Отключите Wi-Fi на время сравнения. Если SIM или профиль менялись, начните заново.");
            if(!Ready)return new(Window==0&&Inside==0?"Проверьте обе точки":Window==0?"Осталось проверить у окна":"Осталось проверить в комнате",
                "Откройте страницу через мобильную сеть. Отметьте то, что видно во время загрузки. Название оператора может содержать «5G» даже в LTE.");
            if(Inside==ReceptionMark.Offline&&Window==Inside)return new("В обеих точках нет интернета",
                "Сначала проверьте мобильные данные, тариф и APN. Повторите в другом месте. Отсутствие интернета не определяет диапазон.");
            if(Window==ReceptionMark.Offline||Inside==ReceptionMark.Offline)return new(
                Window==ReceptionMark.Offline?"У окна нет интернета":"В комнате нет интернета",
                "Повторите в обратном порядке. Если результат зависит от места, проверьте покрытие и Wi-Fi в комнате до смены профиля.");
            if(Window==ReceptionMark.ActiveNr&&Inside==Window)return new("Вы отметили активную NR в обеих точках",
                "Сравните стабильность в разное время. Для n78 или n79 проверьте поле Band той же активной соты. Эти ответы не определяют диапазон.");
            if(Window==ReceptionMark.ActiveNr||Inside==ReceptionMark.ActiveNr)return new(
                Window==ReceptionMark.ActiveNr?"Активная сота NR отмечена у окна":"Активная сота NR отмечена в комнате",
                "Во второй точке известен лишь значок. Повторите в обратном порядке. По одному значку нельзя подтвердить или исключить 5G.");
            if(Window!=Inside)return new("Значки сети различаются",
                "Повторите в обратном порядке. Уточните у оператора покрытие и доступ по тарифу. По значку нельзя определить частоту.");
            if(Window==ReceptionMark.FiveIcon)return new("В обеих точках виден значок 5G",
                "Проверьте сведения об активной соте. Значок не указывает диапазон, скорость или способ передачи данных.");
            return new("В обеих точках виден LTE",
                "Уточните у оператора доступ для модели, SIM и тарифа. Повторите в зоне 5G. Причину по значку не определить.");
        }
    }
    internal string Report=>Ready?
        "Проверка приёма · ответы пользователя"+Environment.NewLine+"Одна SIM для данных, Wi-Fi выключен"+
        Environment.NewLine+"У окна — "+Labels[(int)Window]+Environment.NewLine+"В комнате — "+Labels[(int)Inside]+
        Environment.NewLine+"Программа не измеряла сигнал и не проверяла подключение.":"";
}
