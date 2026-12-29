namespace CarrierSelector;

// Device radios, profile settings and service availability are three
// different questions. Never infer NR bands from an operator bundle or
// assume a ProductType identifies an A-number/market unambiguously.
internal enum RadioClass { Unlisted, LteOnly, FiveG }
internal sealed record NetworkGuide(RadioClass Radio,string Equipment,string Menu,
    string Operator,string Action,string[] Sources)
{
    internal static RadioClass For(string product)=>product switch
    {
        "iPad7,12" or "iPad8,3" or "iPad8,4" or "iPad8,7" or "iPad8,8" or "iPad8,10" or "iPad8,12" or
        "iPad11,2" or "iPad11,4" or "iPad11,7" or "iPad12,2" or "iPad13,2"=>RadioClass.LteOnly,
        "iPad13,6" or "iPad13,7" or "iPad13,10" or "iPad13,11" or "iPad13,17" or "iPad13,19" or
        "iPad14,2" or "iPad14,4" or "iPad14,6" or "iPad14,9" or "iPad14,11" or "iPad15,4" or "iPad15,6" or
        "iPad15,8" or "iPad16,2" or "iPad16,4" or "iPad16,6" or "iPad16,9" or "iPad16,11" or
        "iPad17,2" or "iPad17,4" or "iPad19,2"=>RadioClass.FiveG,
        "iPhone13,1" or "iPhone13,2" or "iPhone13,3" or "iPhone13,4" or "iPhone14,2" or "iPhone14,3" or
        "iPhone14,4" or "iPhone14,5" or "iPhone14,6" or "iPhone14,7" or "iPhone14,8" or
        "iPhone15,2" or "iPhone15,3" or "iPhone15,4" or "iPhone15,5" or "iPhone16,1" or "iPhone16,2" or
        "iPhone17,1" or "iPhone17,2" or "iPhone17,3" or "iPhone17,4" or "iPhone17,5" or
        "iPhone18,1" or "iPhone18,2" or "iPhone18,3" or "iPhone18,4" or "iPhone18,5" or
        "iPhone19,2" or "iPhone19,3" or "iPhone19,4" or "iPhone19,7"=>RadioClass.FiveG,
        _=>RadioClass.Unlisted
    };

    static string CountryNote(Firmware target,string op)
    {
        var matches=Handbook.Countries.Where(row=>row.Target.Same(target)).Take(2).ToArray();
        if(matches.Length!=1)return "";
        var sample=matches[0];
        var (label,state)=op switch
        {
            "a1" or "life" or "mtsby"=>("Беларусь",sample.Belarus),
            "t2" or "mts" or "mega" or "beeline" or "sber" or "yota" or "tm" or "rt" or "vtb" or "gpb"=>
                ("Россия",sample.Russia),
            _=>("","")
        };
        return state switch
        {
            "off"=>$"\nФайл страны «{label}» · переключатель, 5G и «5G Авто» по умолчанию выключены. Применённые системой настройки на устройстве могут отличаться.",
            "missing"=>$"\nФайл страны «{label}» · для этой платы явных значений трёх параметров 5G не найдено. Это не означает запрет.",
            _=>""
        };
    }

    internal static NetworkGuide Read(Firmware t,GuideFile? file,string operatorId)
    {
        var radio=For(t.Product);
        List<string> refs=[t.Tablet?"applePad5g":"applePhone5g"];
        const string variations="Сверьте номер модели Axxxx и нужную частоту со спецификацией Apple.";
        var hardware=radio switch
        {
            RadioClass.LteOnly=>"Эта модель iPad Wi-Fi + Cellular поддерживает LTE, но у неё нет модема 5G. Заменой профиля добавить его невозможно.",
            RadioClass.Unlisted=>"Для этой модели у нас пока нет подтверждённых сведений о модеме. "+variations,
            _=>"Модель поддерживает 5G. "+variations
        };
        switch(t.Product)
        {
            case "iPhone13,2":
                refs.Add("spec12");
                hardware="Уже у iPhone 12 есть модем 5G. Для A2403 Apple указывает n1, n78 и n79. Проверьте номер своей модели.";
                break;
            case "iPhone14,5":
                refs.Add("spec13");
                hardware="У iPhone 13 есть модем 5G. Для A2635 Apple указывает n1, n78 и n79. Проверьте номер своей модели.";
                break;
            case "iPhone14,6":
                refs.Add("specse3");
                hardware="iPhone SE третьего поколения поддерживает 5G. "+variations;
                break;
            case "iPhone19,3":
            case "iPhone19,7":
                refs.AddRange(["phoneNumbers","appleBands"]);
                var model=new PhoneModel(t.Product,t.Hardware,"iPhone 18 Pro Max");
                var variants=RadioVariant.For(t.Product);
                if(model.Numbers.Length>0&&string.Join(", ",variants.Select(v=>v.Model))==model.Numbers&&
                    variants.All(v=>v.HasSpecs&&v.Bands.Contains(1)&&v.Bands.Contains(78)&&v.Bands.Contains(79)))
                    hardware=(t.Product=="iPhone19,3"?"A3473 · США и Пуэрто-Рико. ":
                        "A3716, A3717, A3718 · сверьте свой номер в «Об этом устройстве». ")+
                        "В спецификации Apple есть n1, n78 и n79. Доступ в сети зависит от оператора и настроек системы.";
                else hardware="Не удалось подтвердить модификацию iPhone 18 Pro Max. "+variations;
                break;
        }
        var menu=file?.Values.Length>0?file.Field("Выбор 5G в меню") switch
        {
            "Включено"=>"В файле явно включён показ выбора 5G. Появление пункта на устройстве зависит и от системы.",
            "Выключено"=>"В файле явно отключён показ выбора 5G. Это настройка меню.",
            _=>"В файле не найдено явного флага показа 5G. По этому полю нельзя определить, появится ли пункт в меню."
        }:"Параметры пакета для этой модели и сборки не прочитаны. Выберите профиль с доступными данными.";
        if(file?.Field("5G Авто по умолчанию")=="Включено")
            menu+=" Включён режим «5G Авто» по умолчанию.";
        if(radio==RadioClass.FiveG)menu+=CountryNote(t,operatorId);
        if(operatorId=="mts")refs.AddRange(["mtsNr","mts5g"]);
        if(!t.Tablet&&operatorId=="beeline")refs.Add("beeNr");
        if(!t.Tablet&&operatorId=="t2")refs.Add("t2nr");
        string service=operatorId switch
        {
            "mts"=>"В России МТС сообщает о n1 (2100 МГц) и n79 (4900 МГц), в том числе в Москве. n78 (около 3500 МГц) — другой диапазон. "+
                (t.Tablet?"Проверьте доступность для вашего iPad и тарифа.":
                    "По данным оператора, на iPhone в России 5G недоступен. Название сети MTS 5G может отображаться и при передаче данных по 4G."),
            "beeline" when !t.Tablet=>"билайн не заявляет поддержку 5G на iPhone в России. По одному названию сети или изменению скорости нельзя подтвердить подключение к 5G.",
            "t2" when !t.Tablet=>"t2 предлагает проверить совместимость модели, покрытие и доступ к 5G на своём номере. Для отдельных устройств есть ограничения производителя. Уточните условия для своего тарифа.",
            "mega" when !t.Tablet=>"В списке Apple для России поддержка 5G на iPhone в сети МегаФона не указана. Уточните доступ для своей SIM. Название сети и скорость не подтверждают подключение к 5G.",
            "mtsby" or "life" or "a1"=>t.Tablet?
                "В Беларуси уточните доступ для тарифа вашего iPad Cellular. Проверка смартфона не подтверждает совместимость планшета.":
                "В списке Apple для Беларуси 5G на iPhone не указан. Сверьте у оператора поддержку модели и условия доступа для SIM. Охват сети в России к этой линии не относится.",
            "yota" or "sber" or "tm" or "rt" or "vtb" or "gpb"=>
                "Даже при покрытии 5G у базовой сети услуга может быть недоступна на вашей SIM. Проверьте условия у своего оператора, в том числе для этой модели.",
            _=>"Узнайте у своего оператора, какие частоты доступны по адресу и поддерживаются ли модель и тариф. n78 и n79 — разные диапазоны."
        };
        string action;
        if(radio==RadioClass.LteOnly)
            action="Проверьте мобильный интернет, APN и раздачу по LTE. Искать профиль ради 5G на этом iPad не нужно.";
        else if(t.Tablet)
            action="Проверьте в «Сотовых данных» активный тариф и параметры передачи данных. Программа не измеряет сигнал и не видит частоту базовой станции.";
        else
        {
            refs.Add("wireless");
            action="Выберите линию в «Сотовой связи» и проверьте «Голос и данные». Если звонки по Wi-Fi уже работают, сравните роуминг, приоритет связи и APN. Сменить только флаг 5G в подписанном пакете нельзя.";
        }
        return new(radio,hardware,menu,service,action,refs.ToArray());
    }
}
