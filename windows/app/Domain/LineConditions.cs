namespace CarrierSelector;

// This is explicit, optional session input. A SIM's home network is not
// a location sensor or proof of the visited network, tariff or MNP status.
internal enum UseArea { Unspecified, Moscow, RussiaElsewhere, Belarus, Abroad }
internal enum TripVoice { NotApplicable, Permitted, Unknown, Disabled }

internal readonly record struct LineConditions(UseArea Area,bool Porting)
{
    internal static string Label(UseArea area)=>area switch
    {
        UseArea.Moscow=>"Москва",
        UseArea.RussiaElsewhere=>"Другой регион России",
        UseArea.Belarus=>"Беларусь",
        UseArea.Abroad=>"Другая страна",
        _=>"Не указано"
    };
    internal LineConditions ForDevice(bool tablet)=>new(Enum.IsDefined(Area)?Area:UseArea.Unspecified,!tablet&&Porting);

    internal bool Away(GuideOperator? op)=>op?.Country switch
    {
        "Россия"=>Area is UseArea.Belarus or UseArea.Abroad,
        "Беларусь"=>Area is UseArea.Moscow or UseArea.RussiaElsewhere or UseArea.Abroad,
        _=>false
    };

    internal TripVoice CheckVoice(GuideOperator? op,SetupGoal goal,bool tablet,GuideFile? file)
    {
        if(tablet||goal is not (SetupGoal.Wifi or SetupGoal.Both)||!Away(op))return TripVoice.NotApplicable;
        return file?.Field("VoWiFi в роуминге") switch
        {
            "Включено"=>TripVoice.Permitted,
            "Выключено"=>TripVoice.Disabled,
            _=>TripVoice.Unknown
        };
    }

    internal string Location(GuideOperator? op,bool tablet,SetupGoal goal)
    {
        if(Area==UseArea.Unspecified||!Enum.IsDefined(Area))return "";
        if(op?.Country is not ("Россия" or "Беларусь"))
            return "Проверьте покрытие, тариф и доступ к услуге у своего оператора. По месту использования нельзя определить страну SIM.";
        if(Away(op))
        {
            if(tablet||goal is SetupGoal.Tether or SetupGoal.Data)
                return "SIM другой страны. Уточните у оператора стоимость передачи данных в поездке и доступность раздачи. Проверьте, какая линия выбрана для интернета.";
            if(goal==SetupGoal.FiveG)
                return "Для 5G за границей проверьте доступ у своего оператора и сети в месте поездки. Пункт 5G в меню не подтверждает регистрацию.";
            return "Вы будете за пределами страны оператора. Уточните стоимость и доступность звонков по Wi-Fi в поездке. Даже разрешение в файле не гарантирует регистрацию.";
        }
        if(Area==UseArea.Belarus)
            return "Сверяйте условия у своего оператора в Беларуси. Сведения о российских сетях не описывают эту SIM.";
        if(Area==UseArea.RussiaElsewhere)
            return "Уточните условия в своём регионе. Московские инструкции и отдельные отзывы из других городов могут не подходить.";
        if(tablet||goal is SetupGoal.Tether or SetupGoal.Data)
            return "Сверьте APN с инструкцией для вашего устройства и региона. Если всё работает, оставьте настройки как есть.";
        return "Проверьте доступ на этой линии в Москве. Результат в другом районе или на другом тарифе может отличаться.";
    }

    internal string Transfer(GuideOperator? op)
    {
        if(!Porting)return "";
        const string caution="Лучше отложить смену профиля до завершения переноса номера. ";
        return caution+(op?.Id=="t2"
            ?"При переходе на новую SIM t2 временный номер сменится у оператора. Возможны перерывы до 30 минут для исходящих звонков и отправки SMS, до 6 часов для входящих звонков и SMS."
            :"Сроки и возможные перерывы связи уточните у оператора, к которому переходите.");
    }

    internal string[] Sources(GuideOperator? op,bool tablet)
    {
        var ids=new List<string>();
        if(Porting&&!tablet)
        {
            if(op?.Id=="t2")ids.AddRange(["t2Port","t2Pause"]);
            ids.AddRange(["removeApple","dualApple","settingsApple","smsApple"]);
        }
        if(Area!=UseArea.Unspecified)
        {
            if(Away(op))ids.Add("roamingApple");
            if(!tablet)
            {
                ids.Add("wireless");
                if(op?.Id=="t2")ids.Add("t2wifi");
                if(op?.Id=="mts")ids.Add("mtsWifi");
            }
            ids.Add("apn");
        }
        return [..ids];
    }
}
