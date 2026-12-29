namespace CarrierSelector;

// The guide selects candidates and retains operator reports. Any claim
// about a setting on the comparison screen must come from this file.
internal static class SetupFacts
{
    internal static bool RequiresService(SetupGoal goal,GuideFile? file)=>
        goal is SetupGoal.Wifi or SetupGoal.Both&&file?.Field("VoWiFi без проверки услуги")=="Выключено";
    internal static bool GoalNeedsCheck(SetupGoal goal,GuideFile? file)=>
        file==null||RequiresService(goal,file)||
        (goal is SetupGoal.FiveG or SetupGoal.Both)&&file.Field("Выбор 5G в меню")!="Включено";

    // Choosing 5G replaces the whole profile, including the permissions
    // the subscriber relies on during trips. Require evidence on both sides.
    internal static bool RemovesTravelCalls(bool tablet,SetupGoal goal,GuideFile? current,GuideFile? candidate)=>
        !tablet&&goal is SetupGoal.FiveG or SetupGoal.Both&&
        current?.Field("VoWiFi в роуминге")=="Включено"&&candidate?.Field("VoWiFi в роуминге")=="Выключено";

    // The suggestion in the list and the action in review must both reflect
    // the same line, file contents, travel circumstances and active wishes.
    internal readonly record struct Assessment(WishFact[] Facts,SetupBenefits.MatchLevel Level,
        bool NeedsCheck,TripVoice Trip,bool LosesCalls,bool Preferred);

    internal static Assessment Assess(SetupSession session,SetupGoal goal,LineConditions conditions,
        LineWish wishes,GuideFile? current,GuideFile? candidate,bool available)
    {
        bool tablet=session.Firmware.Tablet;
        var facts=SetupBenefits.Read(tablet,wishes,current,candidate);
        var level=SetupBenefits.Evaluate(facts,available);
        var trip=conditions.CheckVoice(GuidedSetup.Network(session.Line),goal,tablet,candidate);
        bool loss=RemovesTravelCalls(tablet,goal,current,candidate);
        bool check=loss||GoalNeedsCheck(goal,candidate)||trip is TripVoice.Disabled or TripVoice.Unknown;
        if(trip==TripVoice.Disabled&&level!=SetupBenefits.MatchLevel.Unavailable)level=SetupBenefits.MatchLevel.Conflict;
        if(check&&level==SetupBenefits.MatchLevel.Complete)level=SetupBenefits.MatchLevel.NeedsCheck;
        bool preferred=available&&!conditions.Porting&&!check&&
            (wishes==LineWish.None||level==SetupBenefits.MatchLevel.Complete);
        return new(facts,level,check,trip,loss,preferred);
    }

    internal static string Voice(GuideFile? file,bool includeRoaming=true)
    {
        if(file==null)return "Для этой сборки нет точных данных. Сверьте приоритет и роуминг после загрузки.";
        var preference=file.Field("Приоритет звонков") switch
        {
            "Wi-Fi"=>"В приоритете Wi-Fi.",
            "Сотовая сеть"=>"В приоритете сотовая сеть.",
            "IMS"=>"Указан IMS. Приоритет Wi-Fi этим не задан.",
            _ when file.Values.Length==31&&FieldContext.Platform(file)==false&&
                FieldReading.For(file,"Приоритет звонков") is {Kind:ReadingSource.System,Value:"IMS"}
                =>"Профиль не выбирает сеть для звонков. В общих настройках ОС указан IMS. Это не задаёт приоритет Wi-Fi.",
            _=>"В профиле не указан приоритет звонков."
        };
        var entitlement=file.Field("VoWiFi без проверки услуги") switch
        {
            "Включено"=>" Включена настройка VoWiFi без проверки услуги. Для звонков всё равно нужен доступ у оператора.",
            "Выключено"=>" Для VoWiFi указана проверка услуги у оператора.",
            _=>""
        };
        var roaming=file.Field("VoWiFi в роуминге") switch
        {
            "Включено"=>" Профиль разрешает звонки по Wi-Fi в роуминге.",
            "Выключено"=>" В профиле выключены звонки по Wi-Fi в роуминге.",
            _=>""
        };
        return preference+entitlement+(includeRoaming?roaming:"");
    }

    // Both sides describe files. The phone may have a user's APN override
    // and a profile without an editing flag does not forbid editing.
    internal static string PlanAccess(GuideFile? previous,GuideFile? next,bool example,bool tetherShown)
    {
        if(next==null)return "";
        const string data="APN интернета",modem="Режим модема";
        string Describe(string field,string purpose,bool shown)
        {
            string? before=SetupBenefits.AccessPoint(previous,field);
            string? after=SetupBenefits.AccessPoint(next,field);
            if(after==null)return shown?"":"Сверьте APN "+purpose+" у оператора.";
            string change=before==null?"в файле "+after+". Сравнить с текущим профилем не удалось":
                StringComparer.OrdinalIgnoreCase.Equals(before,after)?"совпадает ("+after+")":
                "в файлах "+before+" → "+after;
            string rule=next.Field(field);
            string subject=shown?"APN "+purpose:"APN";
            string editing=rule.EndsWith(" · фиксирован",StringComparison.Ordinal)?"Выбранный профиль запрещает менять "+subject+".":
                rule.EndsWith(" · редактируется",StringComparison.Ordinal)?"Выбранный профиль разрешает менять "+subject+".":
                "В профиле не указано, можно ли менять "+subject+".";
            return shown?editing:"APN "+purpose+" "+change+". "+editing;
        }
        bool same=next.Field(data)==next.Field(modem)&&previous?.Field(data)==previous?.Field(modem);
        string result=same?Describe(modem,"интернета и раздачи",tetherShown):
            (Describe(data,"интернета",false)+" "+Describe(modem,"раздачи",tetherShown)).Trim();
        return example&&result.Length>0?result+" Текущий профиль сравниваем по примеру этой сборки.":result;
    }

    internal static string Risk(GuideOperator op,GuideFile? file,bool tablet,bool includeAddress=true)
    {
        if(tablet)return "Поддержка iPad экспериментальная. Проверьте APN и сохраните доступ к Wi-Fi для возврата.";
        if(file==null)return "Сведения в гиде могут относиться к другой версии. Перед заменой проверьте параметры выбранного файла.";
        string extra=(op.Id,file.Name) switch
        {
            ("t2","Vodafone_hu")=>"По отзыву абонента t2 регистрация VoWiFi иногда пропадала. Проверьте повторное подключение.",
            ("mega",_)=>"При отключённой сотовой сети проверьте входящие SMS отдельно от звонков.",
            ("mts","Telia_dk")=>"Уточните, как работает объединение звонков. Для другой версии результат может отличаться.",
            ("mts","Vodafone_ro")=>"Сверьте обе точки доступа с настройками МТС.",
            ("mts","Vodafone_tr")=>"Проверьте объединение звонков и активацию iMessage.",
            _=>"Уточните поддержку услуг у оператора."
        };
        string loss=file.Field("SMS через IMS в LTE")=="Выключено"?"В профиле выключены SMS через IMS в LTE. ":"";
        if(file.Field("Переключатель VoLTE")=="Выключено")loss+="Переключатель VoLTE скрыт. ";
        if(!includeAddress)return loss+extra;
        string address=SetupBenefits.AccessPoint(file,"Режим модема") is {} apn
            ?" Для раздачи указан APN "+apn+".":" Сверьте APN раздачи.";
        return loss+extra+address;
    }
}
