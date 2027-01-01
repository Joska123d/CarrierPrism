using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static Border BookCard(StackPanel host,out StackPanel inside,int pad=20)
    {
        inside=Stack();
        var result=host.Put(Card(inside,pad).Pad(0,0,0,12));
        return result;
    }
    static ActionButton BookAction(Panel parent,string label,Action? action,string icon="",bool primary=false)
    {
        var b=parent.Put(Btn(label,action,icon,primary?"Primary":"SecondaryButton",16).Pad(0,7,8));
        b.HorizontalAlignment=HorizontalAlignment.Left;
        return b;
    }
    static void BookInfo(Panel host,string icon,string label,string body,string tone="AccentInk")
    {
        var row=host.Put(Cols(0,-1));
        row.Put(Glyph(icon,18,tone).Pad(0,3,11)).VerticalAlignment=VerticalAlignment.Top;
        var text=row.Put(Stack(Text(label,14.4,tone,true,true)),1);
        text.Put(Body(body,14,"Secondary").Pad(0,4));
    }
    static Border BookSignal(string title,string text,bool caution=false)
    {
        var s=Stack();
        BookInfo(s,caution?"warning":"check",title,text,caution?"Warning":"Good");
        return Card(s,15,caution?"WarningTint":"GoodTint",12,null);
    }
    // If a recommendation was written for another edition, prefer what the
    // selected file itself says. A missing row is not a disabled service.
    static void BookObserved(Panel host,AdviceScope scope,GuideFile? file)
    {
        var content=Stack();
        if(file==null||scope is AdviceScope.Unread or AdviceScope.Missing)
        {
            BookInfo(content,"info",scope.Reason(),file==null
                ?"Проверьте выбранную модель, версию ОС и источник профиля."
                :"Откройте пакет в «Загрузках» или выберите готовый пример в гиде.");
        }
        else
        {
            BookInfo(content,"package",file.LongTitle+" · по файлу",SetupFacts.Voice(file));
            content.Put(Body(scope.Reason()+" Доступность услуг зависит от сети и тарифа.",13.2,"Secondary").Pad(0,7));
        }
        host.Put(Card(content,15,"Subtle",12,null).Pad(0,12));
    }
    static void BookPair(Panel parent,FrameworkElement first,FrameworkElement second)
    {
        var group=parent.Put(Cols(-1,-1).Pad(0,12));
        group.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        group.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        group.Put(first);group.Put(second,1);
        group.SizeChanged+=(_,_)=>{
            bool across=group.ActualWidth>=615;
            Grid.SetColumnSpan(first,across?1:2);
            Grid.SetColumnSpan(second,across?1:2);
            Grid.SetColumn(second,across?1:0);Grid.SetRow(second,across?0:1);
            first.Margin=across?new Thickness(0,0,5,0):new Thickness(0,0,0,9);
            second.Margin=across?new Thickness(5,0,0,0):new Thickness(0);
        };
    }
    static ActionButton BookOption(Panel parent,string label,Action go,bool active)
    {
        var b=parent.Put(Btn(label,go,style:"FilterButton").Pad(0,0,7,5));
        b.Padding=new Thickness(12,7,12,7);
        b.Content=Natural(label,13.8,active?"AccentInk":"Secondary",true);
        b.Radius=new CornerRadius(10);
        b.BorderThickness=new Thickness(1);
        b.Paint(Control.BorderBrushProperty,active?"Accent":"Stroke");
        OnOff(b,active,"Tint","Surface");
        if(active)System.Windows.Automation.AutomationProperties.SetItemStatus(b,"Выбрано");
        return b;
    }
    void BookPhoneAccess(GuideSet selected,GuideOperator op)
    {
        bool Current()=>current==Section.Library&&ReferenceEquals(BookSet,selected)&&
            !selected.Target.Tablet&&bookId==op.Id&&!bookPackages;
        if(sheet.Active||!Current()||operators.FirstOrDefault(x=>x.Id==op.Id) is not {} entry)return;
        if(selected.Target.Same(AccessTarget)){OpenAccessHelp(op.Id);return;}
        var card=Stack();
        bool Owns()=>Current()&&sheet.Owns(card);
        string title=TargetName(selected.Target,models);
        string text="";
        var header=card.Put(Cols(-1,0));
        header.Put(Text(title,15,"Ink",true,true));
        var copy=header.Put(Icon("copy","Скопировать настройки",()=>
        {
            if(Owns()&&text!="")CopyText(title+Environment.NewLine+text);
        }),1);
        card.Put(Body("Памятка для выбранного в гиде iPhone. Данные подключённого устройства здесь не используются.",13.4,"Secondary").Pad(0,8));
        PhoneAccess(card,entry,op,copy,value=>text=value,selected.Target,UseArea.Unspecified,Owns,true);
        sheet.ShowContent(op.Caption+" · APN для iPhone",card,[Btn("Готово",sheet.Dismiss,style:"Primary")],"device",608);
    }

    void BookTabletAccess(GuideSet selected,GuideOperator op)
    {
        bool Current()=>current==Section.Library&&ReferenceEquals(BookSet,selected)&&
            selected.Target.Tablet&&bookId==op.Id&&!bookPackages;
        if(sheet.Active||!Current())return;
        var card=Stack();
        string text="";
        var header=card.Put(Cols(-1,0));
        header.Put(Text(TabletLabel(selected.Target),15,"Ink",true,true));
        var copy=header.Put(Icon("copy","Скопировать настройки",()=>
        {
            if(sheet.Active&&card.IsVisible&&card.IsEnabled&&Current()&&text!="")CopyText(text);
        }),1);
        text=TabletAccess(card,op.Name,op.Country,op,selected.Target,copy);
        sheet.ShowContent(op.Caption+" · APN для iPad",card,[Btn("Готово",sheet.Dismiss,style:"Primary")],"tablet",592);
    }

    void BookOperator(GuideOperator op)
    {
        BookCard(bookCanvas,out var panel);
        var header=panel.Put(Cols(0,-1,0));
        header.Put(BookLogo(op.Id,50).Pad(0,0,14));
        var title=header.Put(Stack(),1);
        title.Put(Text(op.Name,23,"Ink",true,true));
        operatorHeading=MarkOperator(header,op.Id);
        if(BookSet.Target.Tablet)
        {
            title.Put(Text("iPad Wi-Fi + Cellular   ·   "+op.Country,13.4,"Muted",false,true).Pad(0,3));
            panel.Put(Divider(15));
            BookInfo(panel,"tablet","Мобильные данные на iPad",
                NetworkGuide.For(BookSet.Target.Product)==RadioClass.LteOnly?
                "У этой модели модем поддерживает связь до LTE. Сравните APN интернета и режим модема. Звонки через iPhone настраиваются отдельно.":
                "Сравните APN интернета, режим модема и пункты 5G. Доступность зависит от модели, сети и тарифа. Звонки через iPhone настраиваются отдельно.");
            var file=BookView.Find(op.Native);
            if(file!=null)
            {
                BookCommand(panel,"Открыть "+file.Caption,()=>BookFile(file.Id),"package",true);
                if(file.Values.Length>0)BookFacts(panel,file,tablet:true);
                else panel.Put(Body("Скачайте этот пакет в «Загрузках», чтобы увидеть его параметры.").Pad(0,9));
            }
            else panel.Put(Body("В каталоге нет одноимённого пакета. Штатный профиль определяет iPadOS по активной SIM.").Pad(0,9));
            var tabletSet=BookSet;
            var group=panel.Put(new WrapPanel());
            if(op.Id=="t2"||TabletApnPair.Read(tabletSet.Target,op.Native)!=null)
                BookCommand(group,"APN для iPad",()=>BookTabletAccess(tabletSet,op),"globe");
            BookCommand(group,"От чего зависит 5G",()=>ShowNetwork(tabletSet,file,op),"signal");
            BookCommand(group,"Все пакеты этой сборки",()=>BookTab(true),"arrow");
            return;
        }
        title.Put(Text(op.Id=="other"?op.Goal:op.Country+"   ·   "+op.Goal,13.4,"Muted",false,true).Pad(0,3));
        panel.Put(Divider(15));
        var native=BookView.Find(op.Native);
        string label=op.Native.Length>0?"Штатный профиль · "+op.Native:"Текущий профиль";
        BookInfo(panel,"sim",label,op.NativeSummary(BookView,native),"Ink");
        if(op.VoicePolicy.Length>0)panel.Put(BoxedInfo(op.VoicePolicy,"info","Warning","WarningTint").Pad(0,10));
        if(op.Alert.Length>0)panel.Put(BoxedInfo(op.Alert,"warning","Danger","DangerTint").Pad(0,10));
        var available=op.CatalogChoices(BookView).ToArray();
        var pick=BookChoice(op);
        panel.Put(Text(available.Length<=1?"С чего начать":"Варианты для этой SIM",15,"Ink",true,true).Pad(0,16,0,9));
        var choices=panel.Put(new WrapPanel());
        foreach(var c in available)
        {
            var b=BookSwitch(choices,c.Label,()=>{
                if(c==pick&&!bookPreviews.ContainsKey(op.Id))return;
                bookPreviews.Remove(op.Id);
                bookChoices[op.Id]=c.Key;
                BookDraw();
            },c==pick);
            var origin=GuideScope.Resolve(BookSet.Target,BookView.Find(c.Key),c.Key);
            b.Hint(c.Title+" · "+(c.Key.Length==0||origin.Reviewed()?c.Benefit:origin.Reason()));
        }
        var variant=BookView.Find(pick.Key);
        var advice=GuideScope.Resolve(BookSet.Target,variant,pick.Key);
        if(ReferenceEquals(pick,noBookChoice))
            panel.Put(Body("Вариант недоступен в этом каталоге. Проверьте модель и номер сборки.",13.5,"Secondary").Pad(0,8));
        else if(pick.Key==""||advice.Reviewed())
            BookPair(panel,BookSignal(pick.Key==""?"Почему оставить":pick.Title,pick.Benefit),
                BookSignal("Что учесть",pick.Risk,true));
        else BookObserved(panel,advice,variant);
        var tools=panel.Put(new WrapPanel().Pad(0,6));
        if(native?.Values.Length>0&&variant?.Values.Length>0)
            BookCommand(tools,"Сравнить со штатным",()=>BookCompare(native,variant),"compare",true)
                .Hint(native.Caption+" и "+variant.Caption+" · "+BookSet.Title);
        if(ProfileTrio.Create(BookView,op,variant) is {} trio)
        {
            var source=bookActive;
            BookCommand(tools,"Три профиля рядом",()=>ShowTrio(trio,op,source),"table")
                .Hint("Выберите три профиля для "+op.Caption+" из одного каталога. Первый служит основой сравнения. Данные на устройстве не меняются.");
        }
        if(variant!=null)BookCommand(tools,variant.Caption,()=>BookFile(variant.Id),"package");
        if(native!=null)BookCommand(tools,native.Caption,()=>BookFile(native.Id),"sim");
        BookCommand(tools,"От чего зависит 5G",()=>ShowNetwork(BookView,pick.Key.Length==0?native:variant,op),"signal");
        if(variant?.Values.Length>0&&native?.Values.Length==0)
            panel.Put(Body("Для сравнения нужно прочитать оба пакета. Скачайте их в разделе «Загрузки» или выберите пример из гида.",13.4,"Warning").Pad(0,10));
        var comparison=native?.Values.Length>0&&variant?.Values.Length>0?new ProfileComparison(native,variant):null;
        string evidenceLabel=comparison!=null?$"Различий в файлах — {comparison.Differences} из {comparison.Total}. ":"";
        string scope=advice.Reviewed()&&bookActive.Pane!=null?advice.Reason()+" ":"";
        panel.Put(Body(evidenceLabel+scope+"Проверьте совместимость с вашим iPhone в разделе «Профили».",12.9).Pad(0,11));
        BookCard(bookCanvas,out var evidence);
        BookInfo(evidence,"journal","Что известно по отзывам",op.Report,"Purple");
        evidence.Put(Divider(15));
        BookInfo(evidence,"verified","Что проверить на телефоне",op.Check);
        var address=Handbook.Manual.Advice(op.Id);
        bool split=address?.Diverges(op)==true;
        if(split)
            evidence.Put(Body("APN в инструкции для iPhone — "+address!.Cellular+", в справочнике — "+
                op.Apn+". Если интернет работает, менять адрес не нужно.",13.5,"Secondary").Pad(0,12));
        var links=evidence.Put(new WrapPanel().Pad(0,5));
        if(!split&&op.Apn.Length>0)
        {
            var apn=links.Put(Pill("Справочный APN  ·  "+op.Apn,"Secondary","Field").Pad(0,7,9));
            apn.Hint("Параметры для ручного ввода уточните в разделе «APN и MMS» и у своего оператора.");
        }
        if(operators.Any(x=>x.Id==op.Id))
        {
            var phoneSet=BookSet;
            BookCommand(links,"APN и MMS",()=>BookPhoneAccess(phoneSet,op),"globe");
        }
        BookCommand(links,CallCheckTitle,()=>ShowCallCheck(SurveyTab.Calls,GuideSurveyLine(op.Id)),"wifi");
        BookCommand(links,"Источники",()=>BookReferences(op.Refs),"external");
        BookStamp(bookCanvas);
    }
    int GuideSurveyLine(string network)
    {
        // The diary is local. Choose its initial tab at click time, never
        // switch the active device slot or infer a line from a foreign file.
        if(!Connected||network is "" or "other")return 0;
        bool Match(string key)=>SetupSession.Capture(connected,key) is {} session&&
            !session.Firmware.Tablet&&OperatorIdentity.Line(session.Line)==network;
        return Match("kTwo")&&(slot=="kTwo"||!Match("kOne"))?1:0;
    }

    void BookStamp(Panel host)
    {
        host.Put(Body("Гид от "+Handbook.Manual.Date+" г. Услуги зависят от тарифа, сети и версии "+BookSet.Target.SystemName+". Просмотр не меняет настройки SIM.",12.6).Pad(4,0,3,7));
    }
}
