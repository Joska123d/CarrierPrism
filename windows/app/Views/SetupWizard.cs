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
    bool hideReviewMatches;
    int setupStep=>setupGoal==null?0:setupKey==""?1:2;
    readonly Dictionary<string,ActionButton> setupActions=[];
    readonly Dictionary<int,ActionButton> stepLinks=[];

    Grid MakeSetup()
    {
        var grid=Rows(0,-1);
        grid.Put(stepsHost.Pad(0,0,12,14));
        setupScroll=grid.Put(Scroll(setupPage,true),0,1);
        setupScroll.ScrollChanged+=(_,args)=>{
            if((args.ViewportWidthChange!=0||args.ViewportHeightChange!=0)&&
               current==Section.Wizard&&setupPage.IsKeyboardFocusWithin&&
               System.Windows.Input.Keyboard.FocusedElement is ActionButton focused)
                focused.BringIntoView();
        };
        return grid;
    }
    void ReflowSetup()
    {
        // Most size changes need only the controls' own layout pass. When the
        // structure changes, keep the same keyboard target for this session.
        string? id=setupActions.FirstOrDefault(pair=>pair.Value.IsKeyboardFocusWithin).Key;
        int? link=stepLinks.Where(entry=>entry.Value.IsKeyboardFocusWithin).Select(entry=>(int?)entry.Key).FirstOrDefault();
        var source=connected;
        var ctx=setupIdentity;
        int step=setupStep;
        ShowSetup();
        ActionButton? button=id!=null?setupActions.GetValueOrDefault(id):link is {} index?stepLinks.GetValueOrDefault(index):null;
        if(button is {IsEnabled:true}&&ReferenceEquals(source,connected)&&ctx==setupIdentity&&step==setupStep&&!sheet.Active)
        {
            button.Focus();
            button.BringIntoView();
        }
    }
    void ResetSetup()
    {
        hideReviewMatches=false;
        setupGoal=null;setupKey="";setupProblem="";setupIdentity=null;
    }
    // Move keyboard focus only during an explicit step change. A catalogue
    // reload, a modal sheet or a different section must never steal it.
    bool WizardHasFocus=>stepsHost.IsKeyboardFocusWithin||setupPage.IsKeyboardFocusWithin;
    void FocusSetup(string? key)
    {
        if(key==null||current!=Section.Wizard||sheet.Active||busy||closing||
           setupActions.GetValueOrDefault(key) is not {IsEnabled:true} button)return;
        if(button.Focus())button.BringIntoView();
    }

    void SetupBack()
    {
        if(setupFetching||busy)return;
        var target=WizardHasFocus?(setupStep==2?setupKey:setupGoal?.ToString()):null;
        if(setupStep==2)setupKey="";
        else ResetSetup();
        setupProblem="";ShowSetup(true);
        FocusSetup(target);
    }
    void StartSetup(SetupGoal goal)
    {
        if(!CanChange||setupFetching||sheet.Active||SetupSession.Capture(connected,slot) is not {} ctx)return;
        if(!GuidedSetup.Allows(ctx.Firmware,goal))return;
        bool focus=WizardHasFocus;
        setupIdentity=ctx;setupGoal=goal;setupKey="";setupProblem="";ShowSetup(true);
        if(focus)FocusSetup("back");
    }
    void SetupLine(string key)
    {
        if(busy||setupFetching||sheet.Active)return;
        bool focus=WizardHasFocus;
        bool changed=slot!=key;
        ResetSetup();ChooseSim(key);
        // Choosing another line already replaces the content via MarkerUpdate.
        if(!changed)ShowSetup(true);
        else setupScroll.ScrollToHome();
        if(focus)FocusSetup(key);
    }
    void StepBar(StackPanel host,bool transition)
    {
        stepLinks.Clear();
        stepsHost.Children.Clear();
        bool show=Connected&&connected?.Target!=null;
        stepsHost.Show(show);
        if(!show)return;
        var track=Cols(-1,pocket?10:-.38,-1,pocket?10:-.38,-1);
        stepsHost.Put(Card(track,4,"Surface",14));
        for(int i=0;i<2;i++)
        {
            bool complete=i<setupStep;
            var bridge=track.Put(Card(null,0,complete?"Good":"Frame",1,null),1+i*2);
            bridge.Height=2;
            bridge.VerticalAlignment=VerticalAlignment.Center;
        }
        string[] labels=pocket?["Линия","Выбор","Проверка"]:["Линия и цель","Варианты","Проверка"];
        for(int i=0;i<3;i++)
        {
            bool selected=i==setupStep,past=i<setupStep;
            var pair=Cols(0,-1).Center();
            var point=pair.Put(Card(past?Glyph("check",15,"Good").Center():
                Text((i+1).ToString(),12.5,selected?"ActionText":"Muted",true).Center(),0,
                past?"GoodTint":selected?"Action":"Hint",13,null));
            point.Width=point.Height=pocket?21:25;
            if(transition&&selected&&Palette.Animate)
            {
                var grow=new ScaleTransform();
                point.RenderTransformOrigin=new Point(.5,.5);
                point.RenderTransform=grow;
                Motion.To(grow,ScaleTransform.ScaleXProperty,1,Motion.Travel,.78);
                Motion.To(grow,ScaleTransform.ScaleYProperty,1,Motion.Travel,.78);
            }
            pair.Put(Text(labels[i],pocket?12.4:13.6,selected?"AccentInk":past?"Good":"Muted",true,true).Pad(pocket?5:9),1)
                .VerticalAlignment=VerticalAlignment.Center;
            if(past)
            {
                int previous=i;
                string destination=previous==0?"Вернуться к выбору линии и цели":"Вернуться к вариантам";
                var button=track.Put(Btn(destination,PageAction(host,()=>{
                    if(busy||previous>=setupStep||setupIdentity is not {} ctx||
                       ctx!=SetupSession.Capture(connected,slot))return;
                    if(previous==1)SetupBack();
                    else
                    {
                        bool focus=WizardHasFocus;
                        ResetSetup();ShowSetup(true);
                        if(focus)FocusSetup(slot);
                    }
                })),i*2);
                button.IsEnabled=!setupFetching&&!busy;
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Padding=new Thickness(pocket?2:8,7,pocket?2:8,7);
                button.Radius=new CornerRadius(10);
                button.BorderThickness=Zero;
                button.Paint(Control.BackgroundProperty,"Clear");
                button.Paint(ActionButton.HotBrushProperty,"GoodTint");
                button.Content=pair;
                stepLinks[previous]=button;
                button.Hint(destination);
                continue;
            }
            var tile=track.Put(Card(pair,0,selected?"Tint":"Clear",10,selected&&Palette.Contrast?"Accent":null),i*2);
            tile.Padding=new Thickness(pocket?2:8,7,pocket?2:8,7);
            tile.NameAs($"Шаг {i+1} из 3. {labels[i]}"+(selected?". Текущий шаг":""));
        }
    }
    void ShowSetup(bool transition=false)
    {
        CheckWishes();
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
            var options=GuidedSetup.Options(ctx,goal,profiles.Model.Rows,out var ambiguous,out var excluded);
            if(setupKey!=""&&options.FirstOrDefault(o=>o.Row.Key==setupKey) is {Row.Available:true} chosen)
                SetupReview(content,ctx,goal,chosen);
            else
            {
                if(setupKey!="")setupProblem=excluded.Any(x=>x.Key==setupKey)?"":"Файл или состояние линии изменились. Выберите пакет заново.";
                setupKey="";
                SetupOptions(content,ctx,goal,options,ambiguous,excluded);
            }
        }
        else SetupDevice(content,connected);
        var help=content.Put(FaqLink().Pad(0,8,0,4));
        help.HorizontalAlignment=HorizontalAlignment.Left;
        if(setupStep!=2)hideReviewMatches=false;
        StepBar(content,transition);
        setupPage.Child=content;
        if(transition)
        {
            setupScroll.ScrollToHome();
            Motion.Fade(setupPage,false,false,175);
        }
    }

    void SetupWelcome(StackPanel host)
    {
        bool textOnly=pocket||Palette.Contrast;
        var panel=host.Put(new Grid());
        panel.Put(new Spectrum{IsHitTestVisible=false,TextOnly=textOnly});
        var hero=panel.Put(Cols(-1.9,textOnly?0:-1));
        var intro=hero.Put(Stack().Pad(pocket?18:28,pocket?18:28,textOnly?18:4,pocket?12:22));
        intro.VerticalAlignment=VerticalAlignment.Center;
        intro.Put(Line(Glyph(filesOnly?"folder":"phoneCable",17,"White"),Text(filesOnly?"БЕЗ ПОДКЛЮЧЕНИЯ":"ПОДКЛЮЧЕНИЕ ПО USB",11.6,"White",true).Pad(9)));
        intro.Put(Text(filesOnly?"Каталог без устройства":"Подключите iPhone или iPad",pocket?22:28,"White",true,true).Pad(0,12));
        string hint=filesOnly?"Выберите модель и версию системы. Сравнить профили и сохранить их на компьютере можно без USB.":
            "Разблокируйте устройство и подключите кабель. Если появится запрос, подтвердите доверие к этому компьютеру.";
        intro.Put(Body(hint,14.4,"White").Pad(0,8));
        var actions=intro.Put(new WrapPanel().Pad(0,20));
        var retry=actions.Put(Btn(filesOnly?"В загрузки":"Проверить ещё раз",PageAction(host,()=>{
            if(filesOnly)Navigate(Section.Downloads);else _=RefreshExplicit();
        }),filesOnly?"download":"refresh").Pad(0,0,9,7));
        retry.HorizontalAlignment=HorizontalAlignment.Left;
        retry.Paint(Control.BackgroundProperty,"White").Ink("Night");
        retry.Paint(ActionButton.HotBrushProperty,"HeroHover");retry.BorderThickness=Zero;
        retry.IsEnabled=!busy&&!closing;
        if(!filesOnly)
        {
            var diagnostics=actions.Put(UsbHelpButton(PageAction(host,DeviceDetails)).Pad(0,0,0,7));
            diagnostics.Paint(Control.BackgroundProperty,"Clear").Ink("White");
            diagnostics.Paint(Control.BorderBrushProperty,"White");
            diagnostics.BorderThickness=new Thickness(1);
            diagnostics.Paint(ActionButton.HotBrushProperty,"HeroActionHot");
        }
        if(!textOnly)SetupArtwork(hero);
        if(!filesOnly&&deviceInfo!=""&&lastState!="empty")
            host.Put(BoxedInfo(deviceInfo,"warning","Warning","WarningTint").Pad(0,12));
        BookPair(host,
            SetupTile("Как выбрать профиль","Функции и ограничения для вашего оператора","book",PageAction(host,()=>Navigate(Section.Library))),
            filesOnly?SetupTile("Выпуски ОС","Сравните каталоги разных сборок","refresh",PageAction(host,()=>Navigate(Section.Releases))):
            SetupTile("Скачать без USB","Выберите устройство и версию системы","download",PageAction(host,()=>Navigate(Section.Downloads))));
        host.Put(Body(filesOnly?"В этом режиме доступны каталоги и файлы на компьютере. Подключать iPhone или iPad не нужно.":
            "Мастер читает данные устройства. Установка начнётся только после проверки плана и вашего подтверждения.",13.5).Pad(4,15,4,12));
    }

    void SetupArtwork(Grid hero)
    {
        var visual=hero.Put(new Viewbox{Stretch=Stretch.Uniform,MaxHeight=248,Margin=new Thickness(0,16,19,10),IsHitTestVisible=false},1);
        var canvas=new Canvas{Width=215,Height=235};
        visual.Child=canvas;
        void Float(UIElement el,double left,double top)
        {
            canvas.Children.Add(el);Canvas.SetLeft(el,left);Canvas.SetTop(el,top);
        }
        if(PhoneImage("iPhone18,1") is {} photo)
            Float(new Image{Source=photo,Width=127,Height=220,Stretch=Stretch.Uniform,RenderTransform=new RotateTransform(10,63,110)},44,6);
        Float(Card(Line(Glyph("wifi",18,"AccentInk"),Text("VoWiFi",14,"AccentInk",true).Pad(7)),10,"Surface",13,null),0,63);
        Float(Card(Line(Glyph("signal",17,"Good"),Text("5G",15,"Good",true).Pad(7)),10,"Surface",13,null),135,157);
    }
    static ActionButton SetupTile(string title,string detail,string icon,Action select,bool picked=false,Border? identity=null)
    {
        var b=Btn(title,select);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.VerticalContentAlignment=VerticalAlignment.Center;
        b.Padding=new Thickness(17,15,17,15);b.MinHeight=86;
        b.Radius=new CornerRadius(16);
        b.Paint(Control.BorderBrushProperty,picked?"Accent":"Stroke");
        b.BorderThickness=new Thickness(picked?1.8:1);
        b.Paint(Control.BackgroundProperty,picked?"Hint":"Surface");
        b.Paint(ActionButton.HotBrushProperty,"Tint");
        var g=Cols(0,-1,0);
        var (tone,back)=icon switch
        {
            "signal" or "book"=>("Purple","PurpleTint"),
            "compare" or "tablet"=>("International","InternationalTint"),
            "globe" or "download"=>("Good","GoodTint"),
            _=>("Accent","Tint")
        };
        g.Put(identity??Box(icon,tone,back,43,22)).VerticalAlignment=VerticalAlignment.Center;
        var labels=g.Put(Stack().Pad(13,0,11),1);
        labels.Put(Text(title,15.5,picked?"AccentInk":"Ink",true,true));
        labels.Put(Body(detail,13.3,"Secondary").Pad(0,3));
        if(picked)
        {
            var selected=g.Put(Card(Glyph("check",15,"ActionText").Center(),0,"Action",12,null).Center(),2);
            selected.Width=selected.Height=22;
        }
        else g.Put(Glyph("chevron",17,"Muted").Center(),2);
        b.Content=g;b.NameAs(title+". "+detail+(picked?". Выбрана":""));
        return b;
    }
    // A queued click must still belong to this page, device and SIM when dispatched.
    Action PageAction(StackPanel host,Action action)
    {
        var source=connected;
        var line=slot;
        return ()=>{
            if(current!=Section.Wizard||closed||closing||sheet.Active||setupFetching||writing||
               !ReferenceEquals(host,setupPage.Child)||slot!=line)return;
            // ReadPhone can retain this page after receiving equivalent USB
            // data in a new object. Reuse its full identity and contents test.
            if(!ReferenceEquals(source,connected)&&
               (source==null||connected==null||!SamePhoneView(source)||!profiles.Model.HasSameRows(connected)))return;
            action();
        };
    }
    void SetupDevice(StackPanel host,CatalogData view)
    {
        var t=view.Target!;
        var panel=Stack();
        host.Put(Card(panel,pocket?16:21,"SignalPanel",17));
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
            var option=SetupTile(label,details,"sim",PageAction(host,()=>SetupLine(key)),slot==key,CarrierMark(line,false));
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
                setupActions["tablet-catalog"]=BookAction(actions,"Открыть каталог iPad",PageAction(host,OpenTabletCatalog),"folder",true);
                BookAction(actions,"Повторить чтение",PageAction(host,()=>_=RefreshExplicit()),"refresh");
            }
            else if(!busy)BookAction(host,"Повторить чтение",PageAction(host,()=>_=RefreshExplicit()),"refresh");
            return;
        }
        var sim=view.Lines[slot];
        var network=GuidedSetup.Network(sim);
        var goals=Stack();
        host.Put(Card(goals,pocket?16:21).Pad(0,13));
        goals.Put(Text("Что хотите проверить?",20.5,"Ink",true,true));
        goals.Put(Body(ConnectedTablet?"iPad Cellular · Доступны только функции мобильных данных.":
            "Сначала сравним варианты для "+Slot(slot)+". Настройки устройства пока не изменятся.",14,"Secondary").Pad(0,4));
        ActionButton Goal(SetupGoal goal,string desc,string icon)
        {
            var b=SetupTile(GuidedSetup.Title(goal),desc,icon,PageAction(host,()=>StartSetup(goal)));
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
            var review=BookAction(buttons,"Открыть план · "+plan.Count,PageAction(host,ReviewPlan),"sim",true);
            review.IsEnabled=CanChange;
            setupActions["plan"]=review;
        }
        BookAction(buttons,"Все профили",PageAction(host,()=>Navigate(Section.Profiles)),"sim");
        BookAction(buttons,"Гид по профилям",PageAction(host,()=>Navigate(Section.Library)),"book");
    }
    void SetupHeading(StackPanel host,SetupSession ctx,SetupGoal goal)
    {
        var top=host.Put(Cols(0,-1));
        var back=top.Put(Icon("back","На шаг назад",PageAction(host,SetupBack),18).Pad(0,0,13));
        back.VerticalAlignment=VerticalAlignment.Center;
        back.IsEnabled=!setupFetching&&!busy;
        setupActions["back"]=back;
        var line=ctx.Line;
        var title=top.Put(Stack(),1);
        title.Put(Text(GuidedSetup.Title(goal)+"  ·  "+Slot(ctx.Slot)+"  ·  "+line.DisplayName,20,"Ink",true,true));
        title.Put(Body(TargetName(ctx.Firmware,models),13.3).Pad(0,3));
        SituationCard(host,ctx,goal);
    }
    void KeepCurrent(SetupSession ctx,string? expected)
    {
        if(busy||writing||setupFetching||sheet.Active||current!=Section.Wizard||setupIdentity!=ctx||
            ctx!=SetupSession.Capture(connected,slot)||expected!=plan.GetValueOrDefault(ctx.Slot))return;
        if(expected!=null)plan.Remove(ctx.Slot);
        MarkerUpdate();ResetSetup();ShowSetup(true);
        Say(Slot(ctx.Slot)+" · текущий профиль сохранён без изменений","Muted");
    }
    void SetupOptions(StackPanel host,SetupSession ctx,SetupGoal goal,IReadOnlyList<SetupOption> options,
        List<string> ambiguous,List<SetupExclusion> excluded)
    {
        SetupHeading(host,ctx,goal);
        var line=ctx.Line;
        var op=GuidedSetup.Network(line);
        var baseline=Stack();
        var card=host.Put(Card(baseline,17,"Hint",14,null).Pad(0,14));
        var top=baseline.Put(Cols(-1,0));
        top.Put(Text("Сейчас  ·  "+(line.Now!=""?line.Now:"Профиль неизвестен"),16,"Ink",true,true).Pad(0,0,10));
        var plannedKey=plan.GetValueOrDefault(ctx.Slot);
        var stay=top.Put(Btn(plannedKey!=null?"Убрать из плана":"Оставить как есть",()=>{
            if(ReferenceEquals(setupPage.Child,host))KeepCurrent(ctx,plannedKey);
        }),1);
        // A change in the recommendation swaps the button style. Keep its
        // occupied size stable so the choices below cannot jump on a click.
        stay.MinHeight=38;
        stay.Padding=new Thickness(16,9,16,9);
        stay.BorderThickness=new Thickness(1);
        setupActions["keep"]=stay;stay.IsEnabled=!busy&&!setupFetching;
        var situation=Conditions(ctx);
        if(situation.Porting)stay.Style=Ui.Style("Primary");
        var prior=SetupBaseline.Resolve(ctx,profiles.Model.Rows);
        if(prior.Ambiguous)baseline.Put(Body("Есть несколько файлов текущей версии. По данным SIM нельзя определить, какой из них используется.",13.7,"Warning").Pad(0,6));
        string why=ctx.Firmware.Tablet?
            "Для iPad важны APN и поддержка функций мобильных данных. Голосовые функции iPhone здесь не проверяются.":
            goal is SetupGoal.FiveG or SetupGoal.Both?
            "Отдельно добавить 5G нельзя. Меняется весь профиль, включая настройки звонков по Wi-Fi. Если они важны в поездках, проверьте условия роуминга.":
            goal==SetupGoal.Wifi&&!prior.Ambiguous?GuidedSetup.VoicePreference(prior.Row,ctx.Firmware,line):
            GuidedSetup.Explain(goal);
        baseline.Put(Body(why,13.7,"Secondary").Pad(0,6));
        if(!ctx.Firmware.Tablet&&goal==SetupGoal.Both&&!prior.Ambiguous)
            baseline.Put(Body(GuidedSetup.VoicePreference(prior.Row,ctx.Firmware,line),13.7,"Secondary").Pad(0,6));
        if(goal is SetupGoal.Tether or SetupGoal.Data&&op!=null&&operators.Any(e=>e.Id==op.Id))
        {
            string address=GuidedSetup.ModemCheck(op,prior.File,ctx.Firmware,situation);
            if(address!="")baseline.Put(Body(address,13.6,"Secondary").Pad(0,6));
            var view=BookAction(baseline,"Сверить APN · "+op.Name,PageAction(host,()=>{
                if(!busy&&setupIdentity==ctx&&
                   setupGoal==goal&&ctx==SetupSession.Capture(connected,slot))OpenAccessHelp(op.Id);
            }),"globe");
            view.IsEnabled=!setupFetching&&!busy;
            setupActions["apn"]=view;
        }
        if(goal is SetupGoal.FiveG or SetupGoal.Both&&op!=null&&op.Id!="other")
        {
            var view=new GuideSet(ctx.Firmware,TargetName(ctx.Firmware,models),[]);
            var network=BookAction(baseline,"От чего зависит 5G",PageAction(host,()=>{
                if(!busy&&setupIdentity==ctx&&setupGoal==goal&&ctx==SetupSession.Capture(connected,slot))ShowNetwork(view,prior.File,op);
            }),"signal");
            network.IsEnabled=!setupFetching&&!busy;
            setupActions["network"]=network;
        }
        if(setupProblem!="")host.Put(BoxedInfo(setupProblem,"warning","Warning","WarningTint").Pad(0,10));
        foreach(var skip in excluded)
            host.Put(BoxedInfo(skip.Reason,"info","Warning","WarningTint").Pad(0,10));
        if(ambiguous.Count>0)
            host.Put(BoxedInfo("В каталоге несколько файлов с одним названием и версией — "+string.Join(", ",ambiguous)+
                ". Мастер пропустил их. Источник можно проверить в разделе «Профили».","warning","Warning","WarningTint").Pad(0,10));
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
                BookAction(none,"Выбрать оператора вручную",PageAction(host,()=>{searchApn.Clear();Navigate(Section.Guide);searchApn.Focus();}),"globe");
        }
        else
        {
            var alternatives=host.Put(new WrapPanel().Pad(2,10,0,2));
            alternatives.Put(Text("Варианты для сравнения",17,"Ink",true).Pad(0,7,14)).VerticalAlignment=VerticalAlignment.Center;
            WishBar(host,ctx,goal);
            var flags=Wishes(ctx);
            var fits=options.Select(option=>{
                bool zip=RequiresArchive(profiles,option.Row);
                var match=SetupFacts.Assess(ctx,goal,situation,flags,prior.File,option.Evidence,!zip&&option.Row.State!="error");
                return (option,zip,match);
            }).OrderBy(x=>x.match.Level).ThenBy(x=>x.match.NeedsCheck).ThenBy(x=>x.match.Trip).ToArray();
            if(fits.All(x=>!x.match.Preferred))
                stay.Style=Ui.Style("Primary");
            AttachSetupTrio(host,alternatives,ctx,goal,prior,fits.Where(x=>!x.zip&&!x.option.Reference&&
                x.option.Row.CanCompare&&x.option.Row.State!="error"&&x.option.Evidence!=null)
                .Select(x=>x.option).ToArray());
            if(fits.Any(x=>x.match.Trip!=TripVoice.NotApplicable))
            {
                bool hasFit=fits.Any(x=>x.match.Trip==TripVoice.Permitted&&!x.match.NeedsCheck&&
                    x.match.Level is not (SetupBenefits.MatchLevel.Conflict or SetupBenefits.MatchLevel.Unavailable));
                host.Put(Body(hasFit?
                    "Для поездки учитывается разрешение VoWiFi в роуминге. Стоимость и доступность уточните у оператора.":
                    "Для поездки нет варианта с подтверждёнными условиями в файле. Если связь работает, сохраните текущий профиль.",
                    13.7,"Secondary").Pad(2,7));
            }
            if(flags!=LineWish.None&&!situation.Porting)
            {
                string result=SetupBenefits.Conclusion(fits.Select(x=>x.match.Level));
                host.Put(Body(result,13.7,"Secondary").Pad(2,7));
            }
            if(flags.HasFlag(LineWish.Sms)&&!ctx.Firmware.Tablet&&ctx.Slot is "kOne" or "kTwo"&&!situation.Porting)
            {
                var test=host.Put(Stack().Pad(2,8));
                test.Put(Body("Звонок по Wi-Fi не подтверждает доставку SMS. Отметьте входящие и исходящие отдельно. Программа не отправляет сообщения.",13,"Secondary"));
                var checkSms=BookAction(test,"Проверить SMS · "+Slot(ctx.Slot),PageAction(host,()=>{
                    if(CanChange&&setupStep==1&&setupGoal==goal&&ctx==SetupSession.Capture(connected,slot)&&Wishes(ctx).HasFlag(LineWish.Sms))
                        ShowCallCheck(SurveyTab.Sms,ctx.Slot=="kTwo"?1:0);
                }),"check");
                checkSms.IsEnabled=CanChange&&!setupFetching;
                setupActions["checkSms"]=checkSms;
            }
            foreach(var (option,zip,match) in fits)
            {
                var (facts,_,_,trip,losesCalls,preferred)=match;
                var row=option.Row;
                var panel=Stack();
                host.Put(Card(panel,17).Pad(0,9));
                var head=panel.Put(Cols(-1,0));
                var caption=head.Put(Stack().Pad(0,0,10));
                caption.Put(Text(row.Caption,16.3,"Ink",true,true));
                string source=zip?"Подпись не подтверждена. В «Профилях» можно сохранить ZIP.":row.State=="error"?"Проверка не пройдена":row.Bundled?"Из комплекта":row.Available?"Файл проверен":
                    row.Preview?"Из прошивки Apple · файл не сохранён":option.Reference?
                    GuidedSetup.ReferenceOrigin(ctx.Firmware)+" Пакет не загружен.":"Из каталога Apple · файл не загружен";
                caption.Put(Body(source,12.7,zip||row.State=="error"?"Warning":row.Available?"Good":"Muted").Pad(0,3));
                var displayed=row.Data;
                var action=head.Put(Btn(zip?"Только ZIP":row.Available?"Сравнить":row.State=="error"?"Повторить":"Скачать и сравнить",
                    ()=>{
                        if(!ReferenceEquals(setupPage.Child,host))return;
                        if(!ReferenceEquals(displayed,profiles.Model.Row(displayed.Key)?.Data))
                        {
                            setupProblem="Сведения о профиле изменились. Проверьте обновлённый вариант.";
                            ShowSetup();return;
                        }
                        _=SelectSetupOption(ctx,goal,row.Key);
                    },row.Available?"compare":"download",
                    preferred&&option==fits[0].option?"Primary":"Basic"),1);
                action.VerticalAlignment=VerticalAlignment.Center;
                action.IsEnabled=!zip&&CanChange&&!setupFetching&&!row.Busy&&!row.Queued;
                action.NameAs((zip?"Только ZIP ":row.Available?"Сравнить ":"Скачать и сравнить ")+row.Caption);
                setupActions[row.Key]=action;
                string detail=option.Why;
                if(goal is SetupGoal.Tether or SetupGoal.Data)detail=option.Evidence!=null?
                    "APN интернета · "+GuidedSetup.ShownValue(option.Evidence,"APN интернета")+
                    ". Режим модема · "+GuidedSetup.ShownValue(option.Evidence,"Режим модема")+".":"Сравните APN интернета и раздачи после загрузки.";
                if(goal is SetupGoal.FiveG or SetupGoal.Both)
                {
                    string item=GuidedSetup.Value(option.Evidence,"Выбор 5G в меню");
                    detail=(item=="Показать"?"В файле есть настройка показа 5G в меню. ":
                        item=="Скрыть"?"В файле отключён показ 5G в меню. ":option.Evidence==null?"Проверим настройку 5G после загрузки. ":
                        "Меню 5G · "+GuidedSetup.ShownValue(option.Evidence,"Выбор 5G в меню").TrimEnd('.')+". ")+
                        "Поддержка частот зависит от модели и сети.";
                    if(goal==SetupGoal.Both)detail+=" "+(losesCalls?SetupFacts.Voice(option.Evidence,includeRoaming:false):option.Why)+
                        " Звонки по Wi-Fi проверьте на своей линии.";
                }
                panel.Put(Body(detail,13.6,"Secondary").Pad(0,9));
                if(losesCalls)panel.Put(Body("Здесь звонки по Wi-Fi в роуминге отключены. В текущем профиле они разрешены. "+
                    "Если вы пользуетесь ими в поездках, лучше оставить профиль как есть.",13.4,"Warning").Pad(0,6));
                if(trip==TripVoice.Unknown&&!flags.HasFlag(LineWish.Roaming))
                    panel.Put(Body("В файле нет точных данных о звонках по Wi-Fi в роуминге.",13.3,"Warning").Pad(0,5));
                panel.Put(Body(option.Risk,13.3,"Warning").Pad(0,5));
                WishSummary(panel,facts);
            }
        }
        host.Put(Body("Загрузка сохраняет файлы на компьютере. На устройство ничего не записывается.",13).Pad(2,14));
        WizardFooter(host);
    }
    async Task SelectSetupOption(SetupSession ctx,SetupGoal goal,string key)
    {
        bool Current()=>!closing&&!closed&&current==Section.Wizard&&!sheet.Active&&setupGoal==goal&&
            setupIdentity==ctx&&ctx==SetupSession.Capture(connected,slot)&&CanChange;
        if(setupFetching||!Current()||
           GuidedSetup.Options(ctx,goal,profiles.Model.Rows).FirstOrDefault(o=>o.Row.Key==key) is not {} choice)return;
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
        var offers=GuidedSetup.Options(ctx,goal,profiles.Model.Rows,out _,out var excluded);
        if(excluded.Any(x=>x.Key==key))setupProblem="";
        else if(offers.FirstOrDefault(o=>o.Row.Key==key)?.Row is not {Available:true} row||!PlanPermitted(row))
            setupProblem="Профиль недоступен. Проверьте результат загрузки и состояние SIM.";
        else if(row.Data.Features.Count==0)
            setupProblem="Не удалось прочитать параметры файла. Для проверки выберите другой профиль или откройте каталог.";
        else setupKey=row.Key;
        bool focus=WizardHasFocus;
        ShowSetup(true);
        if(focus)FocusSetup(setupStep==2?"back":key);
    }

    void SetupReview(StackPanel host,SetupSession ctx,SetupGoal goal,SetupOption option)
    {
        SetupHeading(host,ctx,goal);
        var line=ctx.Line;
        var row=option.Row;
        var prior=SetupBaseline.Resolve(ctx,profiles.Model.Rows);
        var baseline=prior.Row;
        var before=prior.File;
        var after=GuideFile.From(row);
        var table=Stack();
        host.Put(Card(table,pocket?13:19).Pad(0,13));
        var stats=table.Put(new WrapPanel().Pad(0,0,0,10));
        var fields=GuidedSetup.Fields(ctx.Firmware,goal).Append(Handbook.Server).Select(field=>(
            field,result:prior.Ambiguous?GuidedSetup.Match.Unknown:GuidedSetup.Compare(field,before,after))).ToArray();
        int same=fields.Count(item=>item.result==GuidedSetup.Match.Same);
        int unknown=fields.Count(item=>item.result==GuidedSetup.Match.Unknown);
        int differences=fields.Length-same-unknown;
        var summary=stats.Put(Text($"Различия {differences}   ·   Совпадения {same}   ·   Неполные данные {unknown}",13.5,"Secondary",true,true).Pad(0,8,13,8));
        summary.VerticalAlignment=VerticalAlignment.Center;
        if(unknown>0)table.Put(Body("Для сравнения нужны два явных значения. Правила ОС, региона и отдельных SIM показаны для справки.",12.9,"Muted").Pad(0,0,0,10));
        var matched=new List<FrameworkElement>();
        if(same<1||same==fields.Length)hideReviewMatches=false;
        Grid Columns()=>pocket?Cols(-1,-1):Cols(-1.06,-1,-1);
        int first=pocket?0:1, inset=pocket?0:7;
        var header=table.Put(Columns());
        var names=table.Put(Columns().Pad(0,4,0,10));
        if(!pocket)
        {
            header.Put(Text("Параметр",13.1,"Muted",true,true));
            names.Put(Text(Slot(ctx.Slot),14.3,"Ink",true,true));
        }
        header.Put(Text(pocket?"Сейчас · "+Slot(ctx.Slot):"Сейчас",13.1,"Muted",true,true).Pad(inset),first);
        header.Put(Text("Для сравнения",13.1,"AccentInk",true,true).Pad(7),first+1);
        names.Put(Text(line.Now!=""?line.Now:"Профиль не прочитан",14.3,"Ink",true,true).Pad(inset,0,7),first).VerticalAlignment=VerticalAlignment.Top;
        names.Put(Text(row.Caption,14.3,"AccentInk",true,true).Pad(7),first+1).VerticalAlignment=VerticalAlignment.Top;
        foreach(var (field,result) in fields)
        {
            string a=prior.Ambiguous?"Несколько совпадений":GuidedSetup.ShownValue(before,field),b=GuidedSetup.ShownValue(after,field);
            var divider=table.Put(Divider());
            var cells=table.Put(Columns().Pad(0,8,0,8));
            var title=cells.Put(Text(GuidedSetup.FieldTitle(field),13.6,pocket?"Ink":"Secondary",pocket,true).Pad(0,0,5,pocket?4:0));
            if(pocket)
            {
                cells.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                cells.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                Grid.SetColumnSpan(title,2);
            }
            int r=pocket?1:0;
            title.VerticalAlignment=VerticalAlignment.Top;
            var left=cells.Put(Text(a,13.6,"Secondary",false,true).Pad(inset,0,7),first,r);
            left.VerticalAlignment=VerticalAlignment.Top;
            if(!prior.Ambiguous&&before!=null)left.Hint(FieldReading.For(before,field).Help);
            bool change=result==GuidedSetup.Match.Different;
            cells.Put(Text(b,13.6,change?"AccentInk":"Ink",change,true).Pad(7),first+1,r)
                .Hint(FieldReading.For(after,field).Help).VerticalAlignment=VerticalAlignment.Top;
            if(result==GuidedSetup.Match.Same)matched.AddRange([divider,cells]);
        }
        if(same>0&&same<fields.Length)
        {
            var toggle=stats.Put(Btn("Скрыть совпадения",style:"FilterButton"));
            toggle.MinWidth=176;
            void RefreshRows()
            {
                foreach(var child in matched)child.Show(!hideReviewMatches);
                OnOff(toggle,hideReviewMatches,"Tint","Subtle");
                SetButton(toggle,hideReviewMatches?"Показать все":"Скрыть совпадения");
                toggle.Hint("Поля с неполными данными всегда остаются в таблице.");
            }
            setupActions["showDifferences"]=toggle;
            toggle.IsEnabled=!busy&&!setupFetching;
            var change=PageAction(host,()=>{
                if(busy||ctx!=SetupSession.Capture(connected,slot)||setupKey!=row.Key)return;
                hideReviewMatches=!hideReviewMatches;
                RefreshRows();
            });
            toggle.Click+=(_,_)=>change();
            RefreshRows();
        }
        string source=prior.Ambiguous?"В каталоге несколько файлов текущей версии. Сравнение неполное.":
            before==null?"Для текущей версии нет точного файла. Сравнение неполное.":
            baseline?.Available==true&&baseline.Data.Features.Count!=0?"Сравниваются файлы на компьютере.":
            baseline?.Preview==true?"Для текущей версии взяты параметры этой модели из проверенной прошивки Apple.":
            "Текущий профиль показан по справочным данным. "+GuidedSetup.ReferenceOrigin(ctx.Firmware);
        table.Put(Body(source+" Это настройки пакетов. Доступность услуг зависит от сети.",12.9).Pad(0,5));
        var assessment=SetupFacts.Assess(ctx,goal,Conditions(ctx),Wishes(ctx),before,after,PlanPermitted(row));
        WishSummary(table,assessment.Facts);
        if(SetupFacts.RequiresService(goal,after))
            table.Put(Body("Вызовы зависят от регистрации у оператора. Профиль требует проверки услуги VoWiFi. Уточните её доступность для этой SIM.",13.4,"Warning").Pad(0,7));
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
        var proposed=row.Data;
        var initial=prior.Row?.Data;
        var plans=plan.ToArray();
        void Continue(bool another)
        {
            if(!ReferenceEquals(host,setupPage.Child)||!CanChange||sheet.Active||setupFetching||
                current!=Section.Wizard||ctx!=SetupSession.Capture(connected,slot))return;
            var actual=SetupBaseline.Resolve(ctx,profiles.Model.Rows);
            if(!ReferenceEquals(proposed,profiles.Model.Row(proposed.Key)?.Data)||
                !ReferenceEquals(initial,actual.Row?.Data)||actual.Ambiguous!=prior.Ambiguous||
                plans.Length!=plan.Count||plans.Any(p=>p.Value!=plan.GetValueOrDefault(p.Key)))
            {
                setupKey="";setupProblem="Профили или план изменились. Сравните актуальный пакет ещё раз.";
                ShowSetup(true);return;
            }
            CommitSetup(ctx,goal,row.Key,another);
        }
        bool caution=!assessment.Preferred;
        var review=BookAction(buttons,"Перейти к плану",()=>Continue(false),"shield",!caution);
        review.IsEnabled=PlanPermitted(row)&&!setupFetching;
        setupActions["continue"]=review;
        if(!ctx.Firmware.Tablet&&connected!.Lines.Any(t=>t.Key!=ctx.Slot&&t.Value.Usable))
        {
            var second=BookAction(buttons,"В план и к другой SIM",()=>Continue(true),"sim");
            second.IsEnabled=review.IsEnabled;
            setupActions["next"]=second;
        }
        BookAction(buttons,"Другой профиль",PageAction(host,SetupBack),"back");
        var plannedKey=plan.GetValueOrDefault(ctx.Slot);
        var keep=BookAction(buttons,plannedKey==null?"Оставить как есть":"Убрать из плана",()=>{
            if(ReferenceEquals(host,setupPage.Child))KeepCurrent(ctx,plannedKey);
        });
        setupActions["keep"]=keep;
        if(caution)keep.Style=Ui.Style("Primary");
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
