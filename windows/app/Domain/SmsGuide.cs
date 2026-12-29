namespace CarrierSelector;

// One vocabulary for pickers, accessible names and the allowlisted summary.
internal static class SmsGuide
{
    internal static readonly string[] Types=["Не выбрано","Личное SMS","Зелёный цвет, тип неясен","iMessage, RCS или MMS","Код или уведомление","Активация iMessage или FaceTime"];
    internal static readonly string[] Networks=["Не проверено","Нет сотовой сети, есть пометка Wi-Fi","Доступны и сотовая сеть, и Wi-Fi","Нет сотовой сети и пометки Wi-Fi","Не уверен, какая SIM"];
    internal static readonly string[] Cellular=["Не проверено","Доставлено","Не доставлено"];
    internal static readonly string[] Wireless=[..Cellular,"Доставлено после возврата сети"];
    internal static string[] Values(SmsField key)=>key switch
    {
        SmsField.Kind=>Types, SmsField.Signal=>Networks, SmsField.CellIn or SmsField.CellOut=>Cellular,
        SmsField.WifiIn or SmsField.WifiOut=>Wireless, _=>[]
    };
    internal static (string Title,string Advice) Explain(SmsFinding finding)=>finding switch
    {
        SmsFinding.Type=>("Уточните тип сообщения","Зелёным отмечаются также RCS и MMS. Проверьте, указано ли SMS в поле ввода сообщения."),
        SmsFinding.Internet=>("Это другой тип сообщения","iMessage, RCS и MMS могут использовать интернет. По их доставке нельзя судить об обычных SMS."),
        SmsFinding.Service=>("Проверьте обычное SMS","Если обычные SMS приходят, уточните отправку у сервиса и ограничения у оператора. Никому не передавайте код."),
        SmsFinding.Activation=>("Активация номера","Возможна плата за международное SMS. Уточните доступ у оператора. Активация может занять до 24 часов. Не переключайте iMessage повторно."),
        SmsFinding.Line=>("Уточните линию","Сверьте в «Сообщениях», какая SIM выбрана. Проверьте пометку Wi-Fi у того же оператора в Пункте управления."),
        SmsFinding.Ambiguous=>("Доступны обе сети","Сообщение могло пройти через сотовую сеть. Сам факт доставки рядом с роутером не подтверждает SMS по Wi-Fi."),
        SmsFinding.Unmarked=>("Пометки Wi-Fi нет","Проверьте доступность вызовов по Wi-Fi у оператора для этой SIM. Подключения к роутеру недостаточно."),
        SmsFinding.CellularProblem=>("Сбой в сотовой сети","Сначала проверьте доступность обычных SMS в сотовой сети для этой линии. Сообщите оператору, какое направление не работает."),
        SmsFinding.Deferred=>("Сообщение пришло позже","Доставка после возврата сотовой сети не подтверждает SMS по Wi-Fi. Сверьте время на обоих телефонах."),
        SmsFinding.DelayedInMissingOut=>("Нет исходящего SMS","Входящее дошло после возврата сотовой сети. Проверьте отправку без Wi-Fi и сверьтесь с получателем."),
        SmsFinding.DelayedOutMissingIn=>("Нет входящего SMS","Исходящее дошло после возврата сотовой сети. Сравните с приёмом без Wi-Fi. Сверьтесь с отправителем."),
        SmsFinding.BothDelayed=>("Оба SMS пришли позже","Доставка в обе стороны отмечена только после возврата сотовой сети. Она не подтверждает работу SMS по Wi-Fi."),
        SmsFinding.Incoming=>("Нет входящего SMS","Сравните с приёмом без Wi-Fi. Даже успешный звонок по Wi-Fi не гарантирует доставку SMS."),
        SmsFinding.Outgoing=>("Нет исходящего SMS","Сравните с отправкой без Wi-Fi. Уточните у оператора, поддерживаются ли исходящие SMS по Wi-Fi."),
        SmsFinding.Neither=>("Нет доставки в обе стороны","Проверьте два направления без Wi-Fi. Уточните у оператора доступность SMS при вызовах по Wi-Fi для этой линии."),
        SmsFinding.Partial=>("Проверено одно направление","Исходящие и входящие SMS могут работать по-разному. Отметьте только то, что подтвердил получатель."),
        SmsFinding.NeedControl=>("Доставка в обе стороны","Без сотовой сети получены оба SMS. Для сравнения не хватает наблюдений в сотовой сети без Wi-Fi."),
        SmsFinding.Observed=>("Оба SMS дошли без сотовой сети","В этих условиях результат совпал с сотовой сетью. Доставку кодов и работу у других операторов нужно проверять отдельно."),
        _=>("Проверяйте одну SIM","Для сравнения нужны обычные SMS между двумя людьми. Возможна плата по тарифу. Не отключайте связь ради проверки.")
    };

    internal static string Summary(int line,SmsObservation observation)
    {
        if(line is not (1 or 2)||!observation.Any)return "";
        var rows=new List<string>{$"Проверка SMS · SIM {line} · ответы пользователя"};
        void Append(SmsField key,string name)
        {
            int value=observation.Index(key);
            var options=Values(key);
            if(observation.Enabled(key)&&value>0&&value<options.Length)rows.Add(name+" — "+options[value]);
        }
        Append(SmsField.Kind,"Сообщение");
        Append(SmsField.CellIn,"Без Wi-Fi · входящее");
        Append(SmsField.CellOut,"Без Wi-Fi · исходящее");
        Append(SmsField.Signal,"При Wi-Fi");
        Append(SmsField.WifiIn,"При Wi-Fi · входящее");
        Append(SmsField.WifiOut,"При Wi-Fi · исходящее");
        return rows.Count>1?string.Join(Environment.NewLine,rows):"";
    }
}
