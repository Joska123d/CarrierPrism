namespace CarrierSelector;

// These are observations reported by the person making calls. They do not
// come from USB, a profile parameter, radio telemetry or a recording.
internal enum WifiIndicator { Unchecked, NoSetting, NoMark, Lost, Present }
internal enum WifiSituation { Unspecified, Nearby, BetweenRooms, Leaving, AfterIdle }
internal enum CallDirection { Unchecked, Both, IncomingOnly, OutgoingOnly, Neither }
internal enum CallSound { Unchecked, Clear, Intermittent, OneWay, Dropped }
internal enum CallField { Cellular, CellularAudio, Mark, Wireless, WirelessAudio }
internal enum CallFinding { Start, CheckCell, NoSetting, NoMark, Lost, BothFailed, CellFailed, WifiFailed,
    Direction, Split, CheckWifi, Rate, BothClear, CompareWifi, CompareCell, BothPoor, Interrupted, OneWay, Intermittent }
internal readonly record struct CallFindingText(CallFinding Kind,string Headline,string Advice);

internal enum TestLine { Unknown, SameWithoutWifi, OtherOrUnsure, WithWifi }
internal enum ObservedRadio { Unknown, KeptLte, Fallback, FiveOnly, FiveToLte, NoService }
internal enum RadioMoment { Unknown, BeforeAnswer, During, After }
internal enum CallInternet { Unknown, NewPage, NoPage }
internal enum VoiceEvidence { Setup, DifferentLine, Wifi, NoCall, Observe, LteOnly, LteWithData,
    LteDataProblem, Fallback, BeforeAnswer, During, After, FiveUnknown, Lost }
internal readonly record struct VoiceObservation
{
    internal TestLine Line {get;private init;}
    internal ObservedRadio Radio {get;private init;}
    internal CallInternet Internet {get;private init;}
    internal RadioMoment Moment {get;private init;}
    internal bool CanAskMoment=>CanObserve&&Radio==ObservedRadio.Fallback;
    internal bool Any=>Line!=TestLine.Unknown;
    internal bool CanObserve=>Line==TestLine.SameWithoutWifi;
    internal bool CanCheckData=>CanObserve&&Radio is ObservedRadio.KeptLte or ObservedRadio.FiveToLte;
    internal VoiceObservation WithLine(TestLine value)=>Line==value||!Enum.IsDefined(value)?
        this:new VoiceObservation{Line=value};
    internal VoiceObservation WithRadio(ObservedRadio value)=>!CanObserve||Radio==value||!Enum.IsDefined(value)?
        this:this with{Radio=value,Internet=default,Moment=default};
    internal VoiceObservation WithMoment(RadioMoment value)=>!CanAskMoment||!Enum.IsDefined(value)?
        this:this with{Moment=value};
    internal VoiceObservation WithInternet(CallInternet value)=>!CanCheckData||!Enum.IsDefined(value)?
        this:this with{Internet=value};

    internal (VoiceEvidence Kind,string Advice) Evaluate(CallDirection calls)
    {
        if(calls==CallDirection.Neither)return (VoiceEvidence.NoCall,
            "Разговор не состоялся. Сначала проверьте связь в другом месте и уточните у оператора состояние линии.");
        if(Line==TestLine.OtherOrUnsure)return (VoiceEvidence.DifferentLine,
            "Индикатор может относиться к другой SIM. Для проверки выберите одну линию для звонка и интернета.");
        if(Line==TestLine.WithWifi)return (VoiceEvidence.Wifi,
            "Повторите без Wi-Fi в зоне LTE. Иначе звонок или интернет могли пройти по Wi-Fi.");
        if(!CanObserve)return (VoiceEvidence.Setup,
            "Само отсутствие переключателя VoLTE не говорит, что услуга отключена. Для проверки нужен обычный звонок без Wi-Fi.");
        if(!CallCheck.Connected(calls))return (VoiceEvidence.Observe,
            "Сначала укажите, какие звонки прошли по сотовой сети. Наблюдайте за этой линией во время разговора.");
        return Radio switch
        {
            ObservedRadio.Fallback=>Moment switch
            {
                RadioMoment.BeforeAnswer=>(VoiceEvidence.BeforeAnswer,
                    "Звонок мог начаться в 3G или 2G. Если так происходит каждый раз при хорошем LTE, уточните у оператора, доступен ли VoLTE на этой SIM."),
                RadioMoment.During=>(VoiceEvidence.During,
                    "При слабом LTE сеть могла сохранить разговор через 3G или 2G. Если связь оборвалась, повторите звонок там, где LTE устойчив."),
                RadioMoment.After=>(VoiceEvidence.After,
                    "По значку после отбоя нельзя судить о звонке. Повторите вызов и посмотрите на сеть этой SIM, пока собеседник на линии."),
                _=>(VoiceEvidence.Fallback,
                    "Если значок LTE сменился на 3G или 2G, укажите, в какой момент. По одному значку нельзя определить, работал ли VoLTE.")
            },
            ObservedRadio.NoService=>(VoiceEvidence.Lost,
                "Пропала сеть. Проверьте покрытие в другом месте и убедитесь, что смотрите на линию звонка. По этому признаку судить о профиле нельзя."),
            ObservedRadio.FiveOnly=>(VoiceEvidence.FiveUnknown,
                "Значок 5G не определяет, как идёт голос. По нему нельзя подтвердить ни VoNR, ни VoLTE."),
            ObservedRadio.KeptLte or ObservedRadio.FiveToLte=>Internet switch
            {
                CallInternet.NewPage=>(VoiceEvidence.LteWithData,
                    "Признаки VoLTE есть. Во время разговора на этой SIM виден LTE и работает интернет. Это косвенная проверка. Наличие переключателя необязательно."),
                CallInternet.NoPage=>(VoiceEvidence.LteDataProblem,
                    "При значке LTE страница не открылась. Повторите с другим сайтом и проверьте интернет после вызова. Это не доказывает отсутствие VoLTE."),
                _=>(VoiceEvidence.LteOnly,"Виден LTE. Во время разговора откройте новую страницу через эту SIM, чтобы дополнить проверку.")
            },
            _=>(VoiceEvidence.Observe,
                "Отметьте значок сети на линии звонка, пока собеседник на связи. После завершения значок может измениться.")
        };
    }
}

// Optional second call. Returning to an access point and moving an ongoing
// voice call back to that network are different observations.
internal enum ExitObservation { Unknown, Continued, Dropped }
internal enum ReturnObservation { Unknown, MarkDuringCall, MarkAfterCall, NoMark, Dropped }
internal readonly record struct WifiWalk
{
    internal ExitObservation Leaving {get;private init;}
    internal ReturnObservation Back {get;private init;}
    internal bool CanReturn=>Leaving==ExitObservation.Continued;

    internal WifiWalk WithExit(int index)=>index is <0 or >2||(int)Leaving==index?this:
        new(){Leaving=(ExitObservation)index};
    internal WifiWalk WithReturn(int index)=>!CanReturn||index is <0 or >4?this:
        this with{Back=(ReturnObservation)index};
    internal string Advice=>Leaving switch
    {
        ExitObservation.Dropped=>"Разговор оборвался при выходе. Проверьте VoLTE на этой SIM и качество сотовой связи в том же месте.",
        ExitObservation.Continued=>Back switch
        {
            ReturnObservation.MarkDuringCall=>"По пометке Wi-Fi нельзя установить маршрут текущего звонка. После отбоя повторите вызов на этой SIM.",
            ReturnObservation.MarkAfterCall=>"Пометка появилась после отбоя. Это не говорит о переключении во время разговора. Проверьте следующий звонок.",
            ReturnObservation.NoMark=>"Дождитесь пометки Wi-Fi у оператора. Если она появилась, сделайте новый звонок. Одного значка сети Wi-Fi недостаточно.",
            ReturnObservation.Dropped=>"Повторите вызов на месте. Если обрыв происходит только при возвращении, сравните с другой сетью Wi-Fi.",
            _=>"При возвращении посмотрите в Пункте управления, появилась ли пометка Wi-Fi у оператора на этой SIM."
        },
        _=>"Для отдельной проверки начните разговор по Wi-Fi и отметьте, что произошло при смене сети. В роуминге проверьте стоимость сотовых звонков."
    };
}

internal readonly record struct CallCheck
{
    internal WifiIndicator Mark {get;private init;}
    internal CallDirection Cellular {get;private init;}
    internal CallSound CellularAudio {get;private init;}
    internal CallDirection Wireless {get;private init;}
    internal CallSound WirelessAudio {get;private init;}
    internal static bool Connected(CallDirection direction)=>direction is
        CallDirection.Both or CallDirection.IncomingOnly or CallDirection.OutgoingOnly;
    internal bool CanLocalize=>Mark==WifiIndicator.Lost||WirelessAudio is CallSound.Intermittent or CallSound.Dropped;
    internal bool CanWalk=>Mark==WifiIndicator.Present&&Connected(Wireless);
    internal string NextCheck(WifiSituation situation)=>!CanLocalize?"":situation switch
    {
        WifiSituation.Nearby=>"Повторите звонок на этой SIM в другой сети Wi-Fi. Профиль пока оставьте прежним.",
        WifiSituation.BetweenRooms=>"Если есть несколько точек Wi-Fi, позвоните рядом с каждой. Затем пройдите между ними во время разговора и сравните звук.",
        WifiSituation.Leaving when Mark==WifiIndicator.Lost=>"Вне зоны Wi-Fi пометка исчезает. Проверьте, возвращается ли она после подключения к сети.",
        WifiSituation.Leaving=>"Для продолжения звонка по LTE нужен VoLTE на этой SIM. Проверьте звонок с выключенным Wi-Fi в том же месте.",
        WifiSituation.AfterIdle=>"Сравните пометку до и после паузы. Повторите в другой сети Wi-Fi, подождав столько же времени.",
        _=>""
    };
    internal bool Any=>Mark!=WifiIndicator.Unchecked||Cellular!=CallDirection.Unchecked;
    internal bool Enabled(CallField field)=>field switch
    {
        CallField.Cellular or CallField.Mark=>true,
        CallField.CellularAudio=>Connected(Cellular),
        CallField.Wireless=>Mark==WifiIndicator.Present,
        CallField.WirelessAudio=>Mark==WifiIndicator.Present&&Connected(Wireless),
        _=>false
    };
    internal int Index(CallField field)=>field switch
    {
        CallField.Cellular=>(int)Cellular,
        CallField.CellularAudio=>(int)CellularAudio,
        CallField.Mark=>(int)Mark,
        CallField.Wireless=>(int)Wireless,
        CallField.WirelessAudio=>(int)WirelessAudio,
        _=>0
    };
    internal CallCheck Set(CallField field,int index)
    {
        if(!Enabled(field)||index is <0 or >4||Index(field)==index)return this;
        return field switch
        {
            CallField.Cellular=>this with{Cellular=(CallDirection)index,CellularAudio=default},
            CallField.Mark=>this with{Mark=(WifiIndicator)index,Wireless=default,WirelessAudio=default},
            CallField.Wireless=>this with{Wireless=(CallDirection)index,WirelessAudio=default},
            CallField.CellularAudio=>this with{CellularAudio=(CallSound)index},
            CallField.WirelessAudio=>this with{WirelessAudio=(CallSound)index},
            _=>this
        };
    }

    // Completing call setup does not imply that the call held. Keep the
    // missing direction as a second observation, even when sound was rated.
    string FailedDirections()
    {
        static string Detail(string access,CallDirection call)=>call switch
        {
            CallDirection.IncomingOnly=>access+" не прошёл исходящий. ",
            CallDirection.OutgoingOnly=>access+" не прошёл входящий. ",
            CallDirection.Neither=>access+" нет соединения. ",
            _=>""
        };
        return Detail("Без Wi-Fi",Cellular)+Detail("По Wi-Fi",Wireless);
    }

    string Where(CallSound symptom)=>CellularAudio==WirelessAudio?"в обоих режимах":
        CellularAudio==symptom?"без Wi-Fi":"по Wi-Fi";

    string OtherSound()
    {
        if(CellularAudio==CallSound.Intermittent)return "Без Wi-Fi пропадает звук. ";
        if(WirelessAudio==CallSound.Intermittent)return "По Wi-Fi пропадает звук. ";
        return "";
    }

    CallFindingText SpeechGaps()
    {
        if(Cellular==CallDirection.Both&&Wireless==CallDirection.Both)
        {
            if(WirelessAudio==CallSound.Clear)return new(CallFinding.CompareWifi,"В этом месте лучше слышно по Wi-Fi",
                "Без Wi-Fi пропадает звук. Сравните с тем же собеседником в другое время.");
            if(CellularAudio==CallSound.Clear)return new(CallFinding.CompareCell,"В этом месте лучше слышно без Wi-Fi",
                "По Wi-Fi пропадает звук. Повторите рядом с роутером, затем в другой сети Wi-Fi.");
        }
        string also=FailedDirections();
        bool both=CellularAudio==WirelessAudio;
        string next=also.Length>0?"Сначала повторите оба вызова.":
            both?"Позвоните другому абоненту без гарнитуры. Сравните в другой сети. По названию кодека причину не узнать.":
            "Повторите без гарнитуры. Для сравнения оцените звук в обоих режимах.";
        return new(both?CallFinding.BothPoor:CallFinding.Intermittent,
            "Пропадает звук "+Where(CallSound.Intermittent),also+next);
    }

    CallFindingText Disconnected()
    {
        string also=FailedDirections()+OtherSound();
        if(CellularAudio==CallSound.OneWay)also+="Без Wi-Fi слышно в одну сторону. ";
        if(WirelessAudio==CallSound.OneWay)also+="По Wi-Fi слышно в одну сторону. ";
        string check=also.Length==0
            ?"Повторите звонок на месте. Проверьте, связан ли обрыв с переходом между сетями."
            :"Повторите оба вызова на месте.";
        return new(CallFinding.Interrupted,"Обрыв разговора "+Where(CallSound.Dropped),also+check);
    }

    internal CallFindingText Evaluate()
    {
        if(!Any)return new(CallFinding.Start,"Проверьте одну линию",
            "Позвоните знакомому абоненту, затем попросите его перезвонить. Оцените, как вас слышно в обе стороны.");
        if(CellularAudio==CallSound.Dropped||WirelessAudio==CallSound.Dropped)return Disconnected();
        if(CellularAudio==CallSound.OneWay||WirelessAudio==CallSound.OneWay)
        {
            string gaps=OtherSound();
            return new(CallFinding.OneWay,"Слышно в одну сторону "+Where(CallSound.OneWay),
                FailedDirections()+gaps+(gaps.Length>0?"Повторите без гарнитуры.":
                "Повторите звонок без гарнитуры. Уточните, кто кого не слышит."));
        }
        if(CellularAudio==CallSound.Intermittent||WirelessAudio==CallSound.Intermittent)return SpeechGaps();
        if(Cellular==CallDirection.Neither&&Wireless==CallDirection.Neither)
            return new(CallFinding.BothFailed,"Звонки не проходят в обоих режимах",
                "Уточните у оператора состояние линии и ограничения на звонки. Для сравнения повторите в месте с уверенным покрытием.");
        if(Cellular==CallDirection.Neither&&Wireless==CallDirection.Unchecked)
            return new(CallFinding.CellFailed,"Без Wi-Fi оба вызова не прошли",
                "Попробуйте в другом месте. Если звонки не пройдут, свяжитесь с оператором. Звонки по Wi-Fi ещё не проверены.");
        if(Wireless==CallDirection.Neither&&Cellular==CallDirection.Unchecked)
            return new(CallFinding.WifiFailed,"По Wi-Fi оба вызова не прошли",
                "Проверьте звонки без Wi-Fi, затем в другой сети Wi-Fi. Сообщите оператору, если при наличии пометки вызовы не проходят.");
        static bool Partial(CallDirection d)=>d is CallDirection.IncomingOnly or CallDirection.OutgoingOnly;
        if(Partial(Cellular)&&Partial(Wireless)&&Cellular!=Wireless)
            return new(CallFinding.Split,"В разных сетях проходят разные вызовы",
                "Повторите на той же SIM с тем же собеседником. Сообщите оператору, какой вызов не прошёл в каждой сети.");
        if(Partial(Cellular)||Partial(Wireless))
        {
            string where=Partial(Cellular)&&Partial(Wireless)?"В обеих сетях":Partial(Cellular)?"Без Wi-Fi":"По Wi-Fi";
            bool missingIncoming=(Partial(Cellular)?Cellular:Wireless)==CallDirection.OutgoingOnly;
            if(Cellular==CallDirection.Neither||Wireless==CallDirection.Neither)
                return new(CallFinding.Direction,where+(missingIncoming?" не прошёл входящий":" не прошёл исходящий"),
                    (Cellular==CallDirection.Neither?"Без":"По")+" Wi-Fi нет соединения. Повторите оба вызова с той же SIM в другом месте.");
            return missingIncoming
                ?new(CallFinding.Direction,where+" не прошёл входящий",
                    "Попросите кого-то из контактов перезвонить. Проверьте блокировки, фокусирование и переадресацию.")
                :new(CallFinding.Direction,where+" не прошёл исходящий",
                    "Проверьте выбор SIM. Позвоните другому абоненту. Если не получится, уточните ограничения у оператора.");
        }
        if(Mark==WifiIndicator.NoSetting)return new(CallFinding.NoSetting,"Нет пункта «Вызовы по Wi-Fi»",
            "Проверьте нужную линию в настройках сотовой связи. Уточните у оператора поддержку этой модели, услуги и тарифа.");
        if(Mark==WifiIndicator.NoMark)return new(CallFinding.NoMark,"Звонок через Wi-Fi не подтверждён",
            "Значка самой сети Wi-Fi недостаточно. Проверьте пометку рядом с именем оператора в Пункте управления. Повторите в другой сети Wi-Fi.");
        if(Mark==WifiIndicator.Lost)return new(CallFinding.Lost,"Пометка Wi-Fi исчезает",
            "Если пометка исчезла до звонка, сравните две сети Wi-Fi после простоя. При хорошем сигнале телефон может выбрать сотовую сеть.");
        if(Cellular==CallDirection.Unchecked)return new(CallFinding.CheckCell,"Для сравнения нужен обычный звонок",
            "Проверьте входящий и исходящий без Wi-Fi в той же комнате. При таком звонке телефон может перейти с LTE на 3G или 2G.");
        if(Mark==WifiIndicator.Unchecked)return new(CallFinding.CheckWifi,"Проверьте пометку оператора",
            "Включите «Вызовы по Wi-Fi» для этой линии, если услуга доступна. Посмотрите на название оператора в Пункте управления.");
        if(Wireless==CallDirection.Unchecked)return new(CallFinding.CheckWifi,"Проверьте вызовы по Wi-Fi",
            "Убедитесь, что рядом с названием оператора есть пометка Wi-Fi. На этой же линии повторите оба звонка.");
        if(Cellular==CallDirection.Neither)return new(CallFinding.CellFailed,"Звонки прошли только через Wi-Fi",
            "Проверьте сотовую связь в другом месте. Отдельно проверьте SMS и мобильный интернет на этой линии.");
        if(Wireless==CallDirection.Neither)return new(CallFinding.WifiFailed,"Прошли только обычные звонки",
            "Повторите вызов в другой сети Wi-Fi. Если он не проходит при наличии пометки оператора, уточните у оператора работу услуги.");
        if(CellularAudio==CallSound.Clear&&WirelessAudio==CallSound.Clear)return new(CallFinding.BothClear,
            "В обоих режимах слышно хорошо","По этой проверке причин менять профиль нет. Сравните ещё раз там, где обычно теряется связь.");
        return new(CallFinding.Rate,
            "В обоих режимах звонки проходят","Оцените звук "+Where(CallSound.Unchecked)+
            ". Проверьте, как слышно каждому собеседнику. Значка сети для сравнения недостаточно.");
    }
}
