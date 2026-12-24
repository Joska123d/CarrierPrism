using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One path from a detected line to the ordinary installation plan. This
// screen never writes to the device and never constructs a package key.
internal sealed partial class ShellWindow
{
    readonly StackPanel stepsHost=Stack();
    readonly Border setupPage=new();
    ScrollViewer setupScroll=null!;
    SetupSession? setupIdentity;
    SetupGoal? setupGoal;
    string setupKey="",setupProblem="";
    bool setupFetching;
    int setupStep=>setupGoal==null?0:setupKey==""?1:2;
    readonly Dictionary<string,ActionButton> setupActions=[];

    Grid MakeSetup()
    {
        var grid=Rows(0,-1);
        grid.Put(stepsHost.Pad(0,0,0,14));
        setupScroll=grid.Put(Scroll(setupPage,true),0,1);
        return grid;
    }
    void ResetSetup()
    {
        setupGoal=null;setupKey="";setupProblem="";setupIdentity=null;
    }
    void SetupBack()
    {
        if(setupFetching||busy)return;
        if(setupStep==2)setupKey="";
        else ResetSetup();
        setupProblem="";ShowSetup(true);
    }
    void StartSetup(SetupGoal goal)
    {
        if(!CanChange||setupFetching||sheet.Active||SetupSession.Capture(connected,slot) is not {} ctx)return;
        if(!GuidedSetup.Allows(ctx.Firmware,goal))return;
        setupIdentity=ctx;setupGoal=goal;setupKey="";setupProblem="";ShowSetup(true);
    }
    void SetupLine(string key)
    {
        if(busy||setupFetching||sheet.Active)return;
        ResetSetup();ChooseSim(key);ShowSetup(true);
    }
    void StepBar()
    {
        stepsHost.Children.Clear();
        var track=stepsHost.Put(Cols(-1,9,-1,9,-1));
        string[] labels=pocket?["Линия","Выбор","Проверка"]:["Линия и цель","Варианты","Проверка"];
        for(int i=0;i<3;i++)
        {
            bool selected=i==setupStep,past=i<setupStep;
            var pair=Cols(0,-1);
            var point=pair.Put(Card(past?Glyph("check",15,"Good").Center():
                Text((i+1).ToString(),12.5,selected?"ActionText":"Muted",true).Center(),0,
                past?"GoodTint":selected?"Action":"Hint",13,null));
            point.Width=point.Height=25;
            pair.Put(Text(labels[i],pocket?12.4:13.6,selected?"AccentInk":past?"Good":"Muted",true,true).Pad(9),1)
                .VerticalAlignment=VerticalAlignment.Center;
            var tile=track.Put(Card(pair,pocket?8:11,selected?"Tint":"Surface",12,selected?"Accent":"Stroke"),i*2);
            tile.NameAs($"Шаг {i+1} из 3. {labels[i]}"+(selected?". Текущий шаг":""));
        }
    }
    void ShowSetup(bool transition=false)
    {
        if(current!=Section.Wizard||setupScroll==null||closed||closing)return;
        if(setupIdentity is {} last&&last!=SetupSession.Capture(connected,slot))
        {
            ResetSetup();transition=true;
        }
        var content=Stack();
        content.MaxWidth=1140;
        content.HorizontalAlignment=HorizontalAlignment.Stretch;
        setupActions.Clear();
        if(!Connected||connected?.Target==null)
        {
            ResetSetup();
            SetupWelcome(content);
        }
        else if(setupGoal is {} goal&&setupIdentity is {} ctx)
        {
            var options=GuidedSetup.Options(ctx,goal,profiles.Model.Rows);
            if(setupKey!=""&&options.FirstOrDefault(o=>o.Row.Key==setupKey) is {Row.Available:true} chosen)
                SetupReview(content,ctx,goal,chosen);
            else
            {
                if(setupKey!="")setupProblem="Файл или состояние линии изменились. Выберите пакет заново.";
                setupKey="";
                SetupOptions(content,ctx,goal,options);
            }
        }
        else SetupDevice(content,connected);
        StepBar();
        setupPage.Child=content;
        if(transition)
        {
            setupScroll.ScrollToHome();
            Motion.Fade(setupPage,false,false,175);
        }
    }

    void SetupWelcome(StackPanel host)
    {
        var panel=Rows(0,0);
        var art=host.Put(Card(panel,0,"Hero",18,null));
        art.ClipToBounds=true;
        var hero=panel.Put(Cols(-1.9,-1));
        var intro=hero.Put(Stack().Pad(26,26,4,26));
        intro.Put(Line(Glyph("shield",17,"White"),Text("НАЧАЛО РАБОТЫ",11.6,"White",true).Pad(9))).Opacity=Palette.Contrast?1:.86;
        intro.Put(Text(filesOnly?"Каталог без устройства":"Подключите iPhone или iPad",pocket?22:27,"White",true,true).Pad(0,12));
        string hint=filesOnly?"Без USB доступны загрузки и сравнение профилей.":
            "Разблокируйте устройство, подключите его по USB и подтвердите доверие к компьютеру. Мастер сам найдёт линии.";
        intro.Put(Body(hint,14.4,"White").Pad(0,8)).Opacity=Palette.Contrast?1:.93;
        var retry=intro.Put(Btn(filesOnly?"В загрузки":"Проверить ещё раз",()=>{
            if(filesOnly)Navigate(Section.Downloads);else _=RefreshExplicit();
        },filesOnly?"download":"refresh").Pad(0,19));
        retry.HorizontalAlignment=HorizontalAlignment.Left;
        retry.Paint(Control.BackgroundProperty,"White").Ink("Night");
        retry.Paint(ActionButton.HotBrushProperty,"HeroHover");retry.BorderThickness=Zero;
        retry.IsEnabled=!busy&&!closing;
        var visual=hero.Put(new Viewbox{Stretch=Stretch.Uniform,MaxHeight=248,Margin=new Thickness(0,16,19,10)},1);
        var canvas=new Canvas{Width=215,Height=235};
        visual.Child=canvas;
        if(Palette.Contrast){visual.Show(false);hero.ColumnDefinitions[1].Width=new GridLength(0);}
        void Float(UIElement el,double left,double top)
        {
            canvas.Children.Add(el);Canvas.SetLeft(el,left);Canvas.SetTop(el,top);
        }
        if(PhoneImage("iPhone18,1") is {} photo)
            Float(new Image{Source=photo,Width=127,Height=220,Stretch=Stretch.Uniform,RenderTransform=new RotateTransform(8,63,110)},44,6);
        Float(Card(Line(Glyph("wifi",18,"AccentInk"),Text("VoWiFi",14,"AccentInk",true).Pad(7)),10,"Surface",13,null),0,63);
        Float(Card(Line(Glyph("signal",17,"Good"),Text("5G",15,"Good",true).Pad(7)),10,"Surface",13,null),135,157);
        if(!filesOnly&&deviceInfo!=""&&lastState!="empty")
            host.Put(BoxedInfo(deviceInfo,"warning","Warning","WarningTint").Pad(0,12));
        if(!filesOnly)host.Put(UsbHelpButton(DeviceDetails).Pad(0,12,0,1));
        BookPair(host,
            SetupTile("Как выбрать профиль","Прочитайте о доступных функциях и ограничениях для вашей сети.","book",()=>Navigate(Section.Library)),
            SetupTile("Скачать без USB","Выберите модель и сборку. Файлы сохранятся на компьютере.","download",()=>Navigate(Section.Downloads)));
        host.Put(Body("На этапе подбора мастер только читает данные. Перед записью вы увидите план для каждой SIM и сможете его отменить.",13.5).Pad(4,15,4,12));
    }
    static ActionButton SetupTile(string title,string detail,string icon,Action select,bool picked=false,Border? identity=null)
    {
        var b=Btn(title,select);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.VerticalContentAlignment=VerticalAlignment.Center;
        b.Padding=new Thickness(16,14,16,14);b.MinHeight=83;
        b.Radius=new CornerRadius(14);
        b.Paint(Control.BorderBrushProperty,picked?"Accent":"Stroke");
        b.BorderThickness=new Thickness(picked?1.8:1);
        b.Paint(Control.BackgroundProperty,picked?"Hint":"Surface");
        b.Paint(ActionButton.HotBrushProperty,"Tint");
        var g=Cols(0,-1,0);
        g.Put(identity??Box(icon,"Accent","Tint",40,21)).VerticalAlignment=VerticalAlignment.Center;
        var labels=g.Put(Stack().Pad(13,0,11),1);
        labels.Put(Text(title,15.2,picked?"AccentInk":"Ink",true,true));
        labels.Put(Body(detail,13.3,"Secondary").Pad(0,3));
        g.Put(Glyph(picked?"verified":"chevron",17,picked?"Accent":"Muted").Center(),2);
        b.Content=g;b.NameAs(title+". "+detail+(picked?". Выбрана":""));
        return b;
    }
    void SetupDevice(StackPanel host,CatalogData view)
    {
        var t=view.Target!;
        var panel=Stack();
        host.Put(Card(panel,pocket?16:21));
        var top=panel.Put(Cols(-1,0));
        bool limited=t.Tablet&&view.Restriction is "tablet-compatibility" or "tablet-return";
        top.Put(Text(limited?"Профиль на iPad":"Выберите линию",20.5,"Ink",true,true));
        top.Put(Pill("Подключено","Good","GoodTint","verified"),1);
        panel.Put(Body(TargetName(t,models),14,"Secondary").Pad(0,3));
        List<ActionButton> choices=[];
        foreach(string key in Slots)
        {
            if(!view.Lines.TryGetValue(key,out var line))continue;
            string label=Slot(key)+"  ·  "+line.DisplayName;
            string details=line.Now!=""?line.Now:"Нет сведений о профиле";
            if(limited)
            {
                var summary=panel.Put(Cols(0,-1).Pad(0,16));
                summary.Put(CarrierMark(line,false)).VerticalAlignment=VerticalAlignment.Center;
                var caption=summary.Put(Stack().Pad(13),1);
                caption.Put(Text(label,15.2,"Ink",true,true));
                caption.Put(Body(details,13.3,"Secondary").Pad(0,3));
                continue;
            }
            if(!line.Usable)details=line.Status!=""?line.Status:"Линия недоступна";
            if(plan.TryGetValue(key,out string? id)&&profiles.Model.Row(id) is {} marked)details+="   →   "+marked.Caption;
            var option=SetupTile(label,details,"sim",()=>SetupLine(key),slot==key,CarrierMark(line,false));
            option.IsEnabled=!busy&&!setupFetching&&line.Usable;
            setupActions[key]=option;
            choices.Add(option);
        }
        if(choices.Count==2)BookPair(panel,choices[0],choices[1]);
        else if(choices.Count==1)panel.Put(choices[0].Pad(0,13));
        if(!CanChange||view.Lines.GetValueOrDefault(slot)?.Usable!=true)
        {
            string note=busy?"Идёт проверка. Дождитесь её завершения.":view.Lines.Count==0?"На устройстве нет активных линий. Включите SIM или eSIM и повторите проверку.":
                adapterUncertain?"Переподключите устройство и обновите данные.":ConnectedTablet&&view.Lines.Count!=1?
                "Для подбора на iPad Cellular нужна одна активная SIM или eSIM.":
                view.Warning!=""?view.Warning:!view.Ready||view.Summary==null?"Для подбора нужен каталог именно этой сборки. Обновите устройство при подключении к интернету.":
                "Выберите доступную линию. Если она заблокирована, разблокируйте SIM на устройстве.";
            host.Put(BoxedInfo(note,busy?"info":"warning",busy?"Accent":"Warning",busy?"Hint":"WarningTint").Pad(0,12));
            if(!busy&&limited&&!adapterUncertain)
            {
                var actions=host.Put(new WrapPanel());
                setupActions["tablet-catalog"]=BookAction(actions,"Открыть каталог iPad",OpenTabletCatalog,"folder",true);
                BookAction(actions,"Повторить чтение",()=>_=RefreshExplicit(),"refresh");
            }
            else if(!busy)BookAction(host,"Повторить чтение",()=>_=RefreshExplicit(),"refresh");
            return;
        }
        var sim=view.Lines[slot];
        var network=GuidedSetup.Network(sim);
        var goals=Stack();
        host.Put(Card(goals,pocket?16:21).Pad(0,13));
        goals.Put(Text("Что хотите проверить?",20.5,"Ink",true,true));
        goals.Put(Body(ConnectedTablet?"iPad Cellular · экспериментальная поддержка. Доступны только функции мобильных данных.":
            "Сначала сравним варианты для "+Slot(slot)+". Настройки устройства пока не изменятся.",14,"Secondary").Pad(0,4));
        ActionButton Goal(SetupGoal goal,string desc,string icon)
        {
            var b=SetupTile(GuidedSetup.Title(goal),desc,icon,()=>StartSetup(goal));
            setupActions[goal.ToString()]=b;
            return b;
        }
        ActionButton Cell()=>Goal(SetupGoal.FiveG,"Пункт в меню и автовыбор сети","signal");
        var modem=Goal(SetupGoal.Tether,"Раздача интернета и правка APN","globe");
        if(t.Tablet)
        {
            BookPair(goals,Goal(SetupGoal.Data,"Адрес APN для передачи данных","tablet"),modem);
            if(GuidedSetup.Allows(t,SetupGoal.FiveG))goals.Put(Cell().Pad(0,10));
            else goals.Put(BoxedInfo("У этой модели iPad модем поддерживает связь до LTE. Добавить 5G заменой профиля нельзя.","info").Pad(0,14));
        }
        else
        {
            BookPair(goals,Goal(SetupGoal.Wifi,"Вызовы дома и в роуминге","wifi"),Cell());
            BookPair(goals,Goal(SetupGoal.Both,"Сравнить обе функции сразу","compare"),modem);
        }
        if(network?.Id=="mts"&&!t.Tablet)
            goals.Put(BoxedInfo("Уже звоните по Wi-Fi? Если интересует только 5G, сравните и условия роуминга. При замене профиля меняется весь набор настроек.","info").Pad(0,14));
        WizardFooter(host);
    }
    void WizardFooter(StackPanel host)
    {
        var buttons=host.Put(new WrapPanel().Pad(0,5,0,9));
        if(plan.Count>0)
        {
            var review=BookAction(buttons,"Открыть план · "+plan.Count,ReviewPlan,"sim",true);
            review.IsEnabled=CanChange;
            setupActions["plan"]=review;
        }
        BookAction(buttons,"Все профили",()=>Navigate(Section.Profiles),"sim");
        BookAction(buttons,"Гид по профилям",()=>Navigate(Section.Library),"book");
    }
    void SetupHeading(StackPanel host,SetupSession ctx,SetupGoal goal)
    {
        var top=host.Put(Cols(0,-1));
        var back=top.Put(Icon("back","На шаг назад",SetupBack,18).Pad(0,0,13));
        back.VerticalAlignment=VerticalAlignment.Center;
        back.IsEnabled=!setupFetching&&!busy;
        setupActions["back"]=back;
        var line=ctx.Line;
        var title=top.Put(Stack(),1);
        title.Put(Text(GuidedSetup.Title(goal)+"  ·  "+Slot(ctx.Slot)+"  ·  "+line.DisplayName,20,"Ink",true,true));
        title.Put(Body(TargetName(ctx.Firmware,models),13.3).Pad(0,3));
        if(!ctx.Firmware.Tablet&&goal is SetupGoal.Wifi or SetupGoal.Both&&
           GuidedSetup.Network(line) is {VoicePolicy.Length:>0} op)
        {
            host.Put(BoxedInfo(op.VoicePolicy,"info","Warning","WarningTint").Pad(0,11));
            BookAction(host,"Условия и отзывы",()=>BookReferences(op.Refs),"external").IsEnabled=!setupFetching&&!busy;
        }
    }
    ProfileRow? SameAsLine(SimLine line)=>profiles.Model.Rows.FirstOrDefault(r=>r.Name==line.Profile&&r.Version==line.Version);
    void KeepCurrent(SetupSession ctx,string? expected)
    {
        if(busy||writing||setupFetching||sheet.Active||current!=Section.Wizard||setupIdentity!=ctx||
            ctx!=SetupSession.Capture(connected,slot)||expected!=plan.GetValueOrDefault(ctx.Slot))return;
        if(expected!=null)plan.Remove(ctx.Slot);
        MarkerUpdate();ResetSetup();ShowSetup(true);
        Say(Slot(ctx.Slot)+" · текущий профиль сохранён без изменений","Muted");
    }
    void SetupOptions(StackPanel host,SetupSession ctx,SetupGoal goal,IReadOnlyList<SetupOption> options)
    {
        SetupHeading(host,ctx,goal);
        var line=ctx.Line;
        var op=GuidedSetup.Network(line);
        var baseline=Stack();
        var card=host.Put(Card(baseline,17,"Hint",14,null).Pad(0,14));
        var top=baseline.Put(Cols(-1,0));
        top.Put(Text("Сейчас  ·  "+(line.Now!=""?line.Now:"Профиль неизвестен"),16,"Ink",true,true).Pad(0,0,10));
        var plannedKey=plan.GetValueOrDefault(ctx.Slot);
        var stay=top.Put(Btn(plannedKey!=null?"Убрать из плана":"Оставить как есть",()=>KeepCurrent(ctx,plannedKey)),1);
        setupActions["keep"]=stay;stay.IsEnabled=!busy&&!setupFetching;
        string why=ctx.Firmware.Tablet?
            "Для iPad важны APN и поддержка функций мобильных данных. Голосовые функции iPhone здесь не проверяются.":
            goal is SetupGoal.FiveG or SetupGoal.Both?
            "Отдельно добавить 5G нельзя. Меняется весь профиль, включая настройки звонков по Wi-Fi. Если они важны в поездках, проверьте условия роуминга.":
            goal==SetupGoal.Wifi?GuidedSetup.VoicePreference(SameAsLine(line),ctx.Firmware,line):
            GuidedSetup.Explain(goal);
        baseline.Put(Body(why,13.7,"Secondary").Pad(0,6));
        if(!ctx.Firmware.Tablet&&goal==SetupGoal.Both)
            baseline.Put(Body(GuidedSetup.VoicePreference(SameAsLine(line),ctx.Firmware,line),13.7,"Secondary").Pad(0,6));
        if(goal is SetupGoal.Tether or SetupGoal.Data&&op!=null&&operators.Any(e=>e.Id==op.Id))
        {
            var source=GuidedSetup.Evidence(SameAsLine(line),ctx.Firmware,line.Profile,line.Version);
            string address=GuidedSetup.ModemCheck(op,source,ctx.Firmware.Tablet);
            if(address!="")baseline.Put(Body(address,13.6,"Secondary").Pad(0,6));
            var view=BookAction(baseline,"Сверить APN · "+op.Name,()=>{
                if(!busy&&!sheet.Active&&!setupFetching&&current==Section.Wizard&&setupIdentity==ctx&&
                   setupGoal==goal&&ctx==SetupSession.Capture(connected,slot))OpenAccessHelp(op.Id);
            },"globe");
            view.IsEnabled=!setupFetching&&!busy;
            setupActions["apn"]=view;
        }
        if(goal is SetupGoal.FiveG or SetupGoal.Both&&op!=null&&op.Id!="other")
        {
            var source=GuidedSetup.Evidence(SameAsLine(line),ctx.Firmware,line.Profile,line.Version);
            var view=new GuideSet(ctx.Firmware,TargetName(ctx.Firmware,models),[]);
            var network=BookAction(baseline,"От чего зависит 5G",()=>{
                if(!busy&&!sheet.Active&&ctx==SetupSession.Capture(connected,slot))ShowNetwork(view,source,op);
            },"signal");
            network.IsEnabled=!setupFetching&&!busy;
            setupActions["network"]=network;
        }
        if(setupProblem!="")host.Put(BoxedInfo(setupProblem,"warning","Warning","WarningTint").Pad(0,10));
        if(options.Count==0)
        {
            var none=Stack();
            host.Put(Card(none,21).Pad(0,13));
            none.Put(Text("Лучше сохранить текущий профиль",17.6,"Ink",true,true));
            string note=op==null||op.Id=="other"?"Не удалось уверенно определить оператора.":
               goal is SetupGoal.Tether or SetupGoal.Data&&op.Apn!=""?"Сначала сверьте APN и возможность раздачи на тарифе. Для этого можно обойтись без смены профиля.":
               "Для этой линии и сборки в каталоге нет подходящих альтернатив с подтверждённым описанием.";
            none.Put(Body(note+" Проверьте услуги на стороне оператора. При необходимости можно изучить весь каталог.",14,"Secondary").Pad(0,7));
            if(goal is SetupGoal.Tether or SetupGoal.Data&&!setupActions.ContainsKey("apn"))
                BookAction(none,"Выбрать оператора вручную",()=>{searchApn.Clear();Navigate(Section.Guide);searchApn.Focus();},"globe");
        }
        else
        {
            host.Put(Text("Варианты для сравнения",17,"Ink",true).Pad(2,17,0,2));
            foreach(var option in options)
            {
                var row=option.Row;
                var panel=Stack();
                host.Put(Card(panel,17).Pad(0,9));
                var head=panel.Put(Cols(-1,0));
                var caption=head.Put(Stack().Pad(0,0,10));
                caption.Put(Text(row.Caption,16.3,"Ink",true,true));
                bool zip=RequiresArchive(profiles,row);
                string source=zip?"Подпись не подтверждена. В «Профилях» можно сохранить ZIP.":row.State=="error"?"Проверка не пройдена":row.Bundled?"Из комплекта":row.Available?"Файл проверен":
                    row.Preview?"Из прошивки Apple · файл не сохранён":option.Reference?"Пример этой сборки · файл не загружен":"Из каталога Apple · файл не загружен";
                caption.Put(Body(source,12.7,zip||row.State=="error"?"Warning":row.Available?"Good":"Muted").Pad(0,3));
                var action=head.Put(Btn(zip?"Только ZIP":row.Available?"Сравнить":row.State=="error"?"Повторить":"Скачать и сравнить",
                    ()=>_=SelectSetupOption(ctx,goal,row.Key),row.Available?"compare":"download",
                    option==options[0]?"Primary":"Basic"),1);
                action.VerticalAlignment=VerticalAlignment.Center;
                action.IsEnabled=!zip&&CanChange&&!setupFetching&&!row.Busy&&!row.Queued;
                action.NameAs((zip?"Только ZIP ":row.Available?"Сравнить ":"Скачать и сравнить ")+row.Caption);
                setupActions[row.Key]=action;
                string detail=option.Why;
                if(goal is SetupGoal.Tether or SetupGoal.Data)detail=option.Evidence!=null?
                    "APN интернета · "+GuidedSetup.Value(option.Evidence,"APN интернета")+
                    ". Режим модема · "+GuidedSetup.Value(option.Evidence,"Режим модема")+".":"Сравните APN интернета и раздачи после загрузки.";
                if(goal is SetupGoal.FiveG or SetupGoal.Both)
                {
                    string item=GuidedSetup.Value(option.Evidence,"Выбор 5G в меню");
                    detail=(item=="Показать"?"В файле есть настройка показа 5G в меню. ":
                        option.Evidence==null?"Проверим настройку 5G после загрузки. ":"Явного флага показа 5G нет. ")+
                        (goal==SetupGoal.Both?"Звонки по Wi-Fi нужно проверить на самой линии. ":"")+
                        "Поддержка частот зависит от модели и сети.";
                }
                panel.Put(Body(detail,13.6,"Secondary").Pad(0,9));
                panel.Put(Body(option.Risk,13.3,"Warning").Pad(0,5));
            }
        }
        host.Put(Body("Загрузка сохраняет файлы на компьютере. На устройство ничего не записывается.",13).Pad(2,14));
        WizardFooter(host);
    }
    async Task SelectSetupOption(SetupSession ctx,SetupGoal goal,string key)
    {
        bool Current()=>!closing&&!closed&&current==Section.Wizard&&!sheet.Active&&setupGoal==goal&&
            setupIdentity==ctx&&ctx==SetupSession.Capture(connected,slot)&&CanChange;
        SetupOption? Pick()=>GuidedSetup.Options(ctx,goal,profiles.Model.Rows).FirstOrDefault(o=>o.Row.Key==key);
        if(setupFetching||!Current()||Pick() is not {} choice)return;
        setupProblem="";
        if(RequiresArchive(profiles,choice.Row))
        {
            setupProblem="Для этого профиля пока доступен только архив. Выберите другой профиль.";ShowSetup();return;
        }
        if(choice.Row.CanFetch)
        {
            setupFetching=true;ShowSetup();
            try{await Fetch(profiles,[choice.Row],guided:true);}
            finally{setupFetching=false;}
        }
        if(!Current())
        {
            if(!closing&&!closed)ShowSetup();
            return;
        }
        if(Pick()?.Row is not {Available:true} row||!PlanPermitted(row))
            setupProblem="Профиль недоступен. Проверьте результат загрузки и состояние SIM.";
        else if(row.Data.Features.Count==0)
            setupProblem="Не удалось прочитать параметры файла. Для проверки выберите другой профиль или откройте каталог.";
        else setupKey=row.Key;
        ShowSetup(true);
    }

    void SetupReview(StackPanel host,SetupSession ctx,SetupGoal goal,SetupOption option)
    {
        SetupHeading(host,ctx,goal);
        var line=ctx.Line;
        var row=option.Row;
        var baseline=SameAsLine(line);
        var before=GuidedSetup.Evidence(baseline,ctx.Firmware,line.Profile,line.Version);
        var after=GuideFile.From(row);
        var table=Stack();
        host.Put(Card(table,pocket?13:19).Pad(0,13));
        var header=table.Put(Cols(-1.06,-1,-1));
        header.Put(Text("Параметр",13.1,"Muted",true,true));
        header.Put(Text("Сейчас",13.1,"Muted",true,true).Pad(7),1);
        header.Put(Text("После выбора",13.1,"AccentInk",true,true).Pad(7),2);
        var names=table.Put(Cols(-1.06,-1,-1).Pad(0,4,0,10));
        names.Put(Text(Slot(ctx.Slot),14.3,"Ink",true,true));
        names.Put(Text(line.Now!=""?line.Now:"Неизвестно",14.3,"Ink",true,true).Pad(7,0,7),1);
        names.Put(Text(row.Caption,14.3,"AccentInk",true,true).Pad(7),2);
        foreach(var field in GuidedSetup.Fields(ctx.Firmware,goal).Append(Handbook.Server))
        {
            string a=GuidedSetup.Value(before,field),b=GuidedSetup.Value(after,field);
            table.Put(Divider());
            var cells=table.Put(Cols(-1.06,-1,-1).Pad(0,8,0,8));
            cells.Put(Text(GuidedSetup.FieldTitle(field),13.6,"Secondary",false,true).Pad(0,0,5));
            cells.Put(Text(a,13.6,"Secondary",false,true).Pad(7,0,7),1);
            bool change=before!=null&&a!=b;
            cells.Put(Text(b,13.6,change?"AccentInk":"Ink",change,true).Pad(7),2);
        }
        string source=before==null?"Для текущей версии нет точного файла. Сравнение неполное.":
            baseline?.Available==true&&baseline.Data.Features.Count!=0?"Сравниваются файлы на компьютере.":
            baseline?.Preview==true?"Для текущей версии взяты параметры этой модели из проверенной прошивки Apple.":"Текущая версия показана по примеру той же модели и сборки.";
        table.Put(Body(source+" Это настройки пакетов. Доступность услуг зависит от сети.",12.9).Pad(0,5));
        if(after.Values.Length>0)
            table.Put(Body(Handbook.ServerNotice(after.Field(Handbook.Server)),12.9,"Secondary").Pad(0,5));
        var insight=new ReviewPanel{Margin=new Thickness(0,12,0,0)};
        insight.Update(GuidedSetup.Notices(ctx,before,after,option.Risk),row.Caption);
        host.Put(insight);
        var confirm=Stack();
        host.Put(Card(confirm,17).Pad(0,11));
        confirm.Put(Text("Возврат и установка",16.5,"Ink",true));
        confirm.Put(Body("Перед записью программа проверит SIM и подготовит данные для возврата профиля в папке Data. Это не полная копия устройства. Без подтверждения запись не начнётся.",13.7,"Secondary").Pad(0,5));
        foreach(var (other,key) in plan)
        {
            if(other==ctx.Slot&&key==row.Key)continue;
            if(profiles.Model.Row(key) is not {} planned)continue;
            confirm.Put(Text(other==ctx.Slot?$"В плане {planned.Caption} будет заменён на {row.Caption}.":
                $"{Slot(other)} · {planned.Caption} уже в плане. Перед подтверждением эту строку можно убрать.",13.4,"Warning",true,true).Pad(0,7));
        }
        var buttons=confirm.Put(new WrapPanel().Pad(0,6));
        var review=BookAction(buttons,"Перейти к плану",()=>CommitSetup(ctx,goal,row.Key,false),"shield",true);
        review.IsEnabled=PlanPermitted(row)&&!setupFetching;
        setupActions["continue"]=review;
        if(!ctx.Firmware.Tablet&&connected!.Lines.Any(t=>t.Key!=ctx.Slot&&t.Value.Usable))
        {
            var second=BookAction(buttons,"В план и к другой SIM",()=>CommitSetup(ctx,goal,row.Key,true),"sim");
            second.IsEnabled=review.IsEnabled;
            setupActions["next"]=second;
        }
        BookAction(buttons,"Другой профиль",SetupBack,"back");
        var plannedKey=plan.GetValueOrDefault(ctx.Slot);
        var keep=BookAction(buttons,plannedKey==null?"Оставить как есть":"Убрать из плана",()=>KeepCurrent(ctx,plannedKey));
        setupActions["keep"]=keep;
        keep.IsEnabled=!busy&&!setupFetching;
        confirm.Margin=new Thickness(0);
        host.Put(Body("В плане можно изменить выбор. На следующем экране нажмите «Проверить план».",13).Pad(2,12,2,14));
    }
    void CommitSetup(SetupSession ctx,SetupGoal goal,string key,bool another)
    {
        if(busy||writing||setupFetching||sheet.Active||current!=Section.Wizard||setupIdentity!=ctx||
           ctx!=SetupSession.Capture(connected,slot)||setupGoal!=goal||setupKey!=key||!CanChange)return;
        var row=GuidedSetup.Options(ctx,goal,profiles.Model.Rows).FirstOrDefault(o=>o.Row.Key==key)?.Row;
        if(row==null||row.Data.Features.Count==0||!PlanPermitted(row))
        {
            setupKey="";setupProblem="Параметры изменились. Сравните актуальный пакет ещё раз.";ShowSetup(true);return;
        }
        if(plan.GetValueOrDefault(ctx.Slot)!=key)Place(row);
        if(plan.GetValueOrDefault(ctx.Slot)!=key)return;
        if(another&&connected!.Lines.FirstOrDefault(t=>t.Key!=ctx.Slot&&t.Value.Usable).Key is {} next)
            SetupLine(next);
        else ReviewPlan();
    }
}
