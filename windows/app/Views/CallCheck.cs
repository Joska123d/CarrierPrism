using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    const string CallCheckTitle="Проверка звонков";
    static readonly string[] CallMarks=["Не проверено","Нет пункта в настройках","Нет пометки у оператора",
        "Пометка исчезает","Есть пометка Wi-Fi"];
    static readonly string[] CallResults=["Не проверено","Оба проходят","Только входящий","Только исходящий","Оба не проходят"];
    static readonly string[] CallAudio=["Не проверено","Слышно хорошо","Пропадает звук","Слышно в одну сторону","Разговор обрывается"];
    static readonly string[] WifiSituations=["Не уточняю","Рядом с роутером","Между комнатами","При выходе из зоны Wi-Fi","После перерыва"];
    static readonly string[] LineTests=["Не проверено","Эта SIM, Wi-Fi выключен","Другая SIM или не уверен","Wi-Fi включён"];
    static readonly string[] RadioTests=["Не проверено","Остался LTE или 4G","С LTE на 3G или 2G","Остался значок 5G","С 5G на LTE","Сеть пропала"];
    static readonly string[] RadioMoments=["Не заметил","До ответа","Во время разговора","После отбоя"];
    static readonly string[] DataTests=["Не проверено","Открылась","Не открылась"];

    static string VoiceReport(int line,CallCheck state,VoiceObservation voice)
    {
        if(line is not (1 or 2)||!voice.Any&&state.Cellular==CallDirection.Unchecked)return "";
        var rows=new List<string>{$"Проверка VoLTE · SIM {line} · ответы пользователя"};
        if(voice.Any)rows.Add("Интернет — "+LineTests[(int)voice.Line]);
        if(voice.CanObserve&&state.Cellular!=CallDirection.Unchecked)rows.Add("Сотовая сеть — "+CallResults[(int)state.Cellular]);
        if(voice.CanObserve&&CallCheck.Connected(state.Cellular)&&voice.Radio!=ObservedRadio.Unknown)
        {
            rows.Add("Значок сети — "+RadioTests[(int)voice.Radio]);
            if(voice.CanAskMoment&&voice.Moment!=RadioMoment.Unknown)
                rows.Add("Когда сменился значок — "+RadioMoments[(int)voice.Moment]);
            if(voice.CanCheckData&&voice.Internet!=CallInternet.Unknown)rows.Add("Новая страница — "+DataTests[(int)voice.Internet]);
        }
        return rows.Count>1?string.Join(Environment.NewLine,rows):"";
    }

    static string VoiceTitle(VoiceEvidence evidence)=>evidence switch
    {
        VoiceEvidence.DifferentLine=>"Проверьте SIM",
        VoiceEvidence.Wifi=>"Выключите Wi-Fi",
        VoiceEvidence.NoCall=>"Нет соединения",
        VoiceEvidence.Observe=>"Проверьте звонок",
        VoiceEvidence.LteOnly=>"Виден LTE",
        VoiceEvidence.LteWithData=>"LTE и интернет",
        VoiceEvidence.LteDataProblem=>"Проверьте интернет",
        VoiceEvidence.Fallback=>"Переход с LTE",
        VoiceEvidence.BeforeAnswer=>"До ответа",
        VoiceEvidence.During=>"Во время разговора",
        VoiceEvidence.After=>"После отбоя",
        VoiceEvidence.FiveUnknown=>"Виден значок 5G",
        VoiceEvidence.Lost=>"Сеть пропала",
        _=>"Проверка VoLTE"
    };

    // Keep reports independent of the connected device and of the other line.
    static string CallReport(int line,CallCheck state,WifiSituation situation=default)
    {
        if(line is not (1 or 2)||!state.Any)return "";
        var rows=new List<string>{$"Проверка звонков · SIM {line} · ответы пользователя"};
        void Row(CallField field,string title,string[] labels)
        {
            int index=state.Index(field);
            if(state.Enabled(field)&&index>0&&index<labels.Length)rows.Add(title+" — "+labels[index]);
        }
        Row(CallField.Cellular,"Сотовая сеть",CallResults);
        Row(CallField.CellularAudio,"Звук без Wi-Fi",CallAudio);
        Row(CallField.Mark,"Вызовы по Wi-Fi",CallMarks);
        Row(CallField.Wireless,"Через Wi-Fi",CallResults);
        Row(CallField.WirelessAudio,"Звук по Wi-Fi",CallAudio);
        if(state.CanLocalize&&(int)situation>0&&(int)situation<WifiSituations.Length)
            rows.Add("Условия — "+WifiSituations[(int)situation]);
        return string.Join(Environment.NewLine,rows);
    }

    void ShowCallCheck()
    {
        var lines=new CallCheck[2];
        var voices=new VoiceObservation[2];
        var situations=new WifiSituation[2];
        bool lte=false;
        int selected=0;
        bool updating=false;
        Action? refresh=null;
        var fields=new Dictionary<CallField,ComboBox>();
        var panel=Stack();
        var switches=panel.Put(new WrapPanel());
        var first=switches.Put(Btn("SIM 1",style:"FilterButton").Pad(0,0,6));
        var second=switches.Put(Btn("SIM 2",style:"FilterButton").Pad(0,0,6));
        var reset=switches.Put(Btn("Сбросить ответы",icon:"restore",style:"QuietButton"));
        var copy=Btn("Скопировать",icon:"copy");
        copy.MinWidth=176;
        AutomationProperties.SetLiveSetting(copy,AutomationLiveSetting.Polite);
        var modes=panel.Put(new WrapPanel().Pad(0,9));
        var compare=modes.Put(Btn("Wi-Fi и сотовая сеть",style:"FilterButton").Pad(0,0,6,3));
        var check=modes.Put(Btn("Проверить VoLTE",style:"FilterButton").Pad(0,0,0,3));
        var comparison=panel.Put(Stack());
        comparison.Put(Body("Позвоните одному человеку из одного места. Ответы для каждой SIM сохраняются до закрытия окна.",13.5,"Secondary").Pad(0,8));

        var (answer,heading,hint)=SurveyCard("Hint");

        ComboBox Pick(Panel owner,CallField field,string label,string hint,string[] values)
        {
            owner.Put(Text(label,13.2,"Secondary",true,true).Pad(0,11,0,5));
            var box=owner.Put(Picker(hint));
            box.ItemsSource=values;box.SelectedIndex=0;
            fields.Add(field,box);
            box.SelectionChanged+=(_,_)=>{
                if(updating)return;
                if(field==CallField.Cellular)voices[selected]=voices[selected].WithRadio(ObservedRadio.Unknown);
                var next=lines[selected].Set(field,box.SelectedIndex);
                if(next!=lines[selected]&&field is CallField.Mark or CallField.Wireless or CallField.WirelessAudio)
                    situations[selected]=default;
                lines[selected]=next;
                refresh?.Invoke();
            };
            return box;
        }

        Pick(comparison,CallField.Mark,"Что видно рядом с именем оператора в Пункте управления?","Пометка Wi-Fi у оператора",CallMarks);
        Border Pair(bool wireless)
        {
            var box=Stack();
            string title=wireless?"Звонок по Wi-Fi":"Сотовая сеть";
            BookInfo(box,wireless?"wifi":"signal",title,wireless?
                "Убедитесь, что у оператора видна пометка Wi-Fi.":"Повторите без Wi-Fi. Телефон может перейти с LTE на 3G.");
            Pick(box,wireless?CallField.Wireless:CallField.Cellular,"Входящий и исходящий",title+" · вызовы",CallResults);
            Pick(box,wireless?CallField.WirelessAudio:CallField.CellularAudio,"Качество звука",title+" · звук",CallAudio);
            return Card(box,16,"Subtle",12,null);
        }
        BookPair(comparison,Pair(false),Pair(true));
        var location=comparison.Put(Stack());
        location.Put(Text("Когда это происходит?  ·  Необязательно",13.2,"Secondary",true,true).Pad(0,12,0,5));
        var situation=location.Put(Picker("Условия сбоя Wi-Fi"));
        situation.ItemsSource=WifiSituations;
        var step=location.Put(Body("",13.5,"Secondary").Pad(0,8));
        AutomationProperties.SetLiveSetting(step,AutomationLiveSetting.Polite);
        situation.SelectionChanged+=(_,_)=>
        {
            if(updating||lte||!lines[selected].CanLocalize||situation.SelectedIndex<0)return;
            situations[selected]=(WifiSituation)situation.SelectedIndex;
            refresh?.Invoke();
        };
        var survey=panel.Put(Stack());
        survey.Put(Body("Выберите эту SIM для звонка и интернета. В зоне LTE выключите Wi-Fi, позвоните знакомому и попросите перезвонить. Сравните значок сети до ответа и во время разговора. Ответы хранятся до закрытия окна.",13.5,"Secondary").Pad(0,8));
        ComboBox Ask(Panel owner,string label,string[] options,Action<int> change)
        {
            owner.Put(Text(label,13.2,"Secondary",true,true).Pad(0,8,0,5));
            var box=owner.Put(Picker("VoLTE · "+label));
            box.ItemsSource=options;box.SelectedIndex=0;
            box.SelectionChanged+=(_,_)=>{if(!updating&&box.SelectedIndex>=0){change(box.SelectedIndex);refresh?.Invoke();}};
            return box;
        }
        var left=Stack();var right=Stack();
        var method=Ask(left,"Откуда идёт интернет?",LineTests,i=>voices[selected]=voices[selected].WithLine((TestLine)i));
        var calls=Ask(left,"Входящий и исходящий",CallResults,i=>
        {
            if(!voices[selected].CanObserve)return;
            lines[selected]=lines[selected].Set(CallField.Cellular,i);
            voices[selected]=voices[selected].WithRadio(ObservedRadio.Unknown);
        });
        var radio=Ask(right,"Значок сотовой сети",RadioTests,i=>voices[selected]=voices[selected].WithRadio((ObservedRadio)i));
        var changePanel=right.Put(Stack());
        var moment=Ask(changePanel,"Когда сменился значок?",RadioMoments,i=>voices[selected]=voices[selected].WithMoment((RadioMoment)i));
        var pagePanel=right.Put(Stack());
        var data=Ask(pagePanel,"Открылась новая страница?",DataTests,i=>voices[selected]=voices[selected].WithInternet((CallInternet)i));
        BookPair(survey,Card(left,15,"Subtle",12,null),Card(right,15,"Subtle",12,null));
        survey.Put(Body("Переключатели 2G, 3G и VoLTE зависят от модели, сети и региона. Если пропал только пункт меню, стирать телефон не нужно.",13.2,"Secondary").Pad(0,10));
        string Message()=>lte?VoiceReport(selected+1,lines[selected],voices[selected]):CallReport(selected+1,lines[selected],situations[selected]);
        void ChangeView(bool showLte)
        {
            if(lte==showLte)return;
            lte=showLte;Render();
            if(Ui.Parent<ScrollViewer>(panel) is {} view){SmoothScroll.Cancel(view);view.ScrollToTop();}
            Motion.Fade(lte?survey:comparison,false,true,Motion.Release);
        }
        void Render()
        {
            updating=true;
            try
            {
                var s=lines[selected];
                var v=voices[selected];
                OnOff(compare,!lte);OnOff(check,lte);
                comparison.Show(!lte);survey.Show(lte);
                OnOff(first,selected==0);OnOff(second,selected==1);
                reset.IsEnabled=s.Any||v.Any;
                reset.Hint("Очистить оба раздела для SIM "+(selected+1)+". Настройки телефона не изменятся.");
                copy.IsEnabled=Message().Length!=0;
                SetButton(copy,"Скопировать","copy");
                copy.Hint("Ответы на этой вкладке для SIM "+(selected+1)+". Без номера телефона и данных устройства.");
                method.SelectedIndex=(int)v.Line;
                calls.IsEnabled=v.CanObserve;
                calls.SelectedIndex=v.Any&&!v.CanObserve?0:(int)s.Cellular;
                radio.IsEnabled=v.CanObserve&&CallCheck.Connected(s.Cellular);
                radio.SelectedIndex=(int)v.Radio;
                bool changed=radio.IsEnabled&&v.CanAskMoment;
                changePanel.Show(changed);pagePanel.Show(!changed);
                moment.IsEnabled=changed;
                moment.SelectedIndex=(int)v.Moment;
                data.IsEnabled=radio.IsEnabled&&v.CanCheckData;
                data.SelectedIndex=(int)v.Internet;
                foreach(var (key,control) in fields)
                {
                    if(control.SelectedIndex!=s.Index(key))control.SelectedIndex=s.Index(key);
                    control.IsEnabled=s.Enabled(key);
                }
                location.Show(s.CanLocalize);
                situation.SelectedIndex=(int)situations[selected];
                step.Text=s.NextCheck(situations[selected]);
                step.Show(step.Text.Length>0);
                var result=s.Evaluate();
                var observation=v.Evaluate(v.CanObserve?s.Cellular:CallDirection.Unchecked);
                heading.Text=$"SIM {selected+1}   ·   "+(lte?VoiceTitle(observation.Kind):result.Headline);
                hint.Text=lte?observation.Advice:result.Advice;
                answer.NameAs(heading.Text+". "+hint.Text);
            }
            finally{updating=false;}
        }
        refresh=Render;
        first.Click+=(_,_)=>{selected=0;Render();};
        second.Click+=(_,_)=>{selected=1;Render();};
        compare.Click+=(_,_)=>ChangeView(false);
        check.Click+=(_,_)=>ChangeView(true);
        reset.Click+=(_,_)=>{lines[selected]=default;voices[selected]=default;situations[selected]=default;Render();};
        copy.Click+=(_,_)=>{
            string message=Message();
            if(message.Length==0)return;
            bool ok=TryCopy(message);
            SetButton(copy,ok?"Скопировано":"Буфер занят",ok?"check":"copy");
            if(!ok)copy.Hint("Буфер обмена занят. Нажмите ещё раз.");
        };
        Render();
        sheet.ShowContent(CallCheckTitle,panel,[copy,Btn("Готово",sheet.Dismiss,style:"Primary")],"wifi",774,focus:first,note:answer,height:808);
    }
}
