namespace CarrierSelector;

// Directional, field-based observations. No inference from the country,
// missing flags, a SIM number, coverage, or the user's search text.
internal sealed record ChangeNote(string Key,string Text,bool Attention=false);

internal static class PlanReview
{
    internal static ChangeNote[] Check(ComparisonGroup[] groups,bool tablet,RadioClass radio=RadioClass.Unlisted)
    {
        var fields=groups.SelectMany(g=>g.Items).Where(r=>r.Changed)
            .ToDictionary(r=>r.Name,StringComparer.Ordinal);
        List<ChangeNote> notes=[];
        const string Yes="Включено", No="Выключено";
        bool Move(string name,string from,string to)=>
            fields.TryGetValue(name,out var r)&&r.Left==from&&r.Right==to;
        bool To(string name,string value)=>fields.TryGetValue(name,out var r)&&r.Right==value;
        bool Known(string name)=>fields.TryGetValue(name,out var r)&&
            !Missing(r.Left)&&!Missing(r.Right);
        static bool Missing(string text)=>text is "" or "Нет данных" or "Не задан" or "Неизвестно";
        void Add(string id,string label,bool warn=false)=>notes.Add(new(id,label,warn));

        if(!tablet)
        {
            if(To("VoWiFi в роуминге",No))
                Add("roaming-off","Звонки по Wi-Fi в роуминге отключены в настройках профиля. Учитывайте это, если звоните из-за границы.",true);
            else if(Move("VoWiFi в роуминге",No,Yes))
                Add("roaming-on","В профиле разрешены звонки по Wi-Fi в роуминге. Доступ и стоимость зависят от оператора.");
            if(To("VoLTE по умолчанию",No))
                Add("volte","VoLTE по умолчанию отключён. Проверьте голосовые вызовы в LTE.",true);
            if(To("SMS через IMS в Wi-Fi",No))
                Add("sms","Отключены SMS через IMS по Wi-Fi. Проверьте приём обычных SMS без сотового сигнала.",true);
            if(To("Приоритет звонков","Сотовая сеть"))
                Add("cellular","Приоритет у сотовой сети. При хорошем сигнале звонок может пройти по LTE.");
            else if(To("Приоритет звонков","Wi-Fi"))
                Add("wifi","Приоритет у Wi-Fi. Для звонков по Wi-Fi нужна регистрация в сети оператора.");
            else if(Move("Приоритет звонков","Wi-Fi","IMS"))
                Add("ims","Вместо приоритета Wi-Fi указан IMS. Это не гарантирует выбор Wi-Fi при хорошем сигнале LTE.");
        }

        if(radio!=RadioClass.LteOnly)
        {
            if(To("Выбор 5G в меню",Yes))
                Add("menu-5g","Включён показ 5G в меню. Для подключения нужны подходящий диапазон, покрытие и доступ на вашей SIM.");
            else if(Move("Выбор 5G в меню",Yes,No))
                Add("menu-off","Отключён показ выбора 5G. Если этот пункт нужен, проверьте его после смены профиля.",true);
            else if(To("5G Авто по умолчанию",Yes))
                Add("auto-5g","Включён автоматический выбор 5G. Это не подтверждает доступ к сети.");
        }
        bool data=Known("APN интернета"),share=Known("Режим модема");
        if(data||share)
        {
            var service=(data,share) switch
            {
                (true,true)=>"интернета и режима модема",
                (true,_)=>"интернета",
                _=>"режима модема"
            };
            Add("apn",$"Различаются настройки {service}. Сохраните APN своего оператора перед заменой.");
        }
        if(!tablet&&Known("Номер активации iMessage"))
            Add("imessage","Для активации iMessage указаны разные типы адресата. За повторную активацию по SMS возможна плата.");
        if(!tablet&&Known("Сервер конференций")&&
            fields["Сервер конференций"].Right.StartsWith("Задан в файле",StringComparison.Ordinal))
            Add("conference","Сервер конференций задан самим пакетом. Если объединяете звонки, проверьте эту функцию.");
        return [..notes.OrderByDescending(n=>n.Attention)];
    }
}
