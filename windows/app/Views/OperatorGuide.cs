using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Text.RegularExpressions;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    sealed record OperatorEntry(string Title,string Region,string Id,string[] Lines,string Keywords,ActionButton Button);
    readonly List<OperatorEntry> operators=[];
    readonly StackPanel guides=Stack(),countries=Stack();
    readonly Border guideDetails=Card(null,22);
    readonly TextBlock noApn=Text("Оператор не найден",16,"Muted",true,true).Center();
    readonly TextBlock guideIntro=Text("Настройки операторов России и Беларуси",14,"Secondary",true,true);
    readonly Dictionary<string,(StackPanel Container,UniformGrid Tiles)> guideGroups=[];
    readonly Grid guideBody=Cols(-1,-1.15);
    string guideSelection="",guideLine="";
    Firmware? guideTarget;
    UseArea guideArea;
    UseArea AccessArea(string id)=>Connected&&SetupSession.Capture(connected,slot) is {} ctx&&
        !ctx.Firmware.Tablet&&OperatorIdentity.Line(ctx.Line)==id?Conditions(ctx).Area:UseArea.Unspecified;
    Firmware? AccessTarget=>Connected?connected?.Target:null;
    bool AccessMatches(Firmware? loaded)=>loaded==null?AccessTarget==null:loaded.Same(AccessTarget);
    void SuggestOperator()
    {
        if(operators.Count==0)return;
        var id=Connected&&connected?.Lines.GetValueOrDefault(slot) is {} line?OperatorIdentity.Line(line):"";
        bool follow=guideLine!=id&&searchApn.Text.Trim().Length==0&&operators.Any(x=>x.Id==id);
        guideLine=id;
        if(follow)OpenOperator(id,false);
        else if(guideSelection!=""&&(!AccessMatches(guideTarget)||guideArea!=AccessArea(guideSelection)))
            OpenOperator(guideSelection,false);
    }
    TextBox searchApn=null!;
    readonly TextBlock networkCodeNote=Body("",13.5,"Secondary");
    bool guideVertical,guideReading;
    ActionButton guideBack=null!;
    ScrollViewer guideScroll=null!;
    double guideReturnOffset;
    void GuidePanels()
    {
        guideBack.Show(guideVertical&&guideReading&&guideBody.Visibility==Visibility.Visible);
        countries.Show(!guideVertical||!guideReading);
        guideDetails.Show(!guideVertical||guideReading);
    }
    void ReturnToNetworks()
    {
        guideReading=false;
        GuidePanels();
        SmoothScroll.Cancel(guideScroll);
        guideScroll.ScrollToVerticalOffset(guideReturnOffset);
        var picked=operators.FirstOrDefault(e=>e.Id==guideSelection);
        if(picked?.Button.IsVisible==true)picked.Button.Focus();
        else searchApn.Focus();
        if(guideVertical)Motion.Fade(countries,false,true,Motion.Release);
    }

    void FocusNetworkSearch()
    {
        if(guideVertical&&guideReading)ReturnToNetworks();
        searchApn.Focus();
        searchApn.SelectAll();
    }

    void OpenAccessHelp(string id)
    {
        if(!operators.Any(x=>x.Id==id))return;
        searchApn.Clear();
        Navigate(Section.Guide);
        OpenOperator(id,true);
    }

    UIElement MakeGuide()
    {
        var g=Rows(0,0,0,-1);
        var filter=g.Put(Cols(-1,0).Pad(0,0,0,11));
        filter.Put(guideIntro.Pad(0,0,15));
        var input=filter.Put(Search("Оператор, страна или APN",out searchApn,FilterGuide),1);
        searchApn.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key is not (Key.Down or Key.Enter)||e.KeyboardDevice.Modifiers!=ModifierKeys.None||
               e.IsRepeat||guideBody.Visibility!=Visibility.Visible)return;
            var choice=operators.FirstOrDefault(x=>x.Id==guideSelection&&x.Button.Visibility==Visibility.Visible);
            if(choice==null)return;
            e.Handled=true;
            if(e.Key==Key.Down)
            {
                if(guideVertical&&guideReading)ReturnToNetworks();
                else choice.Button.Focus();
            }
            else
            {
                OpenOperator(choice.Id,true);
                if(!guideVertical)guideDetails.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        };
        input.Width=254;
        filter.SizeChanged+=(_,_)=>{
            bool compact=filter.ActualWidth<590;
            guideIntro.Show(!compact);
            Grid.SetColumn(input,compact?0:1);
            Grid.SetColumnSpan(input,compact?2:1);
            input.Width=compact?double.NaN:254;
        };
        guideBack=g.Put(Btn("К операторам",ReturnToNetworks,"back","SecondaryButton").Pad(0,0,0,8),0,1);
        guideBack.HorizontalAlignment=HorizontalAlignment.Left;
        guideBack.Show(false);
        g.Put(networkCodeNote.Pad(3,0,3,9),0,2);
        networkCodeNote.Show(false);
        void ExplainCode()
        {
            networkCodeNote.Text=Locale.Choose(
                "Код сети помогает найти оператора. Для виртуальной сети попробуйте её название. Совпадение не гарантирует работу услуг.",
                "A network code helps find a carrier. For a virtual network, try its name. A match does not guarantee service.");
            searchApn.Hint(Locale.Choose(
                "Введите название, код сети или APN. Например, «МТС РБ», «250-20» или «internet.yota». ↓ — к результатам, Enter — к настройкам.",
                "Enter a carrier, network code or APN. Try MTS BY, 250-20 or internet.yota. Press ↓ for results or Enter for settings."));
        }
        networkCodeNote.Loaded+=(_,_)=>{Locale.Changed+=ExplainCode;ExplainCode();};
        networkCodeNote.Unloaded+=(_,_)=>Locale.Changed-=ExplainCode;
        guideScroll=g.Put(Scroll(guides,true),0,3);
        guides.Put(noApn.Pad(5,38));
        guides.Put(guideBody);
        guideBody.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        guideBody.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        guideBody.Put(countries);
        guideBody.Put(guideDetails,1);
        guideDetails.VerticalAlignment=VerticalAlignment.Top;
        guides.SizeChanged+=(_,_)=>ArrangeGuide();
        return g;
    }
    void ArrangeGuide()
    {
        double w=guides.ActualWidth;
        if(w<=0)return;
        bool wasVertical=guideVertical;
        guideVertical=w<925;
        if(guideVertical&&!wasVertical&&guideDetails.IsKeyboardFocusWithin)guideReading=true;
        GuidePanels();
        guideBody.ColumnDefinitions[1].Width=guideVertical?new GridLength(0):new GridLength(1.15,GridUnitType.Star);
        Grid.SetColumn(guideDetails,guideVertical?0:1);
        guideDetails.Margin=guideVertical?new Thickness(0,2,0,12):new Thickness(18,3,0,12);
        guideDetails.Padding=new Thickness(w<550?15:22);
        int columns=guideVertical?w>=770?4:w>=580?3:2:w>=1530?3:2;
        foreach(var (_,tiles) in guideGroups.Values)tiles.Columns=columns;
    }
    static (string Name,string Search) OperatorText(string id,string raw)=>id switch
    {
        "t2"=>("t2","теле2 т2 tele2 теледва"),"mega"=>("МегаФон","megafon"),
        "beeline"=>("билайн","beeline vimpelcom вимпелком"),"yota"=>("Yota","йота"),
        "mts"=>("МТС","mts mtsru"),"sber"=>("СберМобайл","sbermobile сбербанк"),
        "tm"=>("Т-Мобайл","тбанк тинькофф тинькоффмобайл tbank tmobile tinkoff"),
        "gpb"=>("ГПБ Мобайл","газпромбанк газпромбанкмобайл gpbmobile"),
        "vtb"=>("ВТБ Мобайл","vtbmobile"),"rt"=>("Ростелеком","rostelecom rtmobile"),
        "mtsby"=>("МТС","mts mtsby мтсby"),"a1"=>("A1","а1 велком velcom"),
        "life"=>("life:)","лайф бест"),_=>(raw,raw)
    };
    void LoadGuide(string text)
    {
        countries.Children.Clear();operators.Clear();guideGroups.Clear();
        foreach(string block in Regex.Split(text.Trim(),@"(?:\r?\n){2,}"))
        {
            string[] lines=block.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(lines.Length<2||!lines.Any(x=>x.StartsWith("Сотовые данные")))continue;
            var raw=lines[0];
            bool by=raw.StartsWith("Беларусь");
            string country=by?"Беларусь":"Россия";
            if(!guideGroups.TryGetValue(country,out var group))
            {
                var panel=countries.Put(Stack().Pad(0,1,0,13));
                panel.Put(Text(country,16,"Ink",true).Pad(3,3,0,8));
                var tiles=panel.Put(new UniformGrid{Columns=2,Margin=new Thickness(-4,0,-4,0)});
                guideGroups[country]=group=(panel,tiles);
            }
            var line=new SimLine{Operator=raw,Mcc=by?"257":"250"};
            var mark=OperatorIdentity.Line(line);
            var (name,search)=OperatorText(mark,raw);
            var key=mark==""?raw:mark;
            var b=Btn(name).NameAs(name+" · "+country).Hint(raw);
            b.Click+=(_,_)=>{
                if(current!=Section.Guide||closing||sheet.Active||!b.IsVisible||!b.IsEnabled||
                    !operators.Any(e=>e.Button==b&&e.Id==key))return;
                OpenOperator(key,true);
            };
            b.MinHeight=64;
            b.Padding=new Thickness(10,8,7,8);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.BorderThickness=new Thickness(1.5);
            b.Radius=new CornerRadius(13);
            var layout=Cols(0,-1);
            layout.Put(CarrierMark(line,true).Pad(0,0,10));
            layout.Put(Text(name,14,"Ink",true,true),1);
            b.Content=layout;
            group.Tiles.Put(b.Pad(4,4,4,4));
            var meta=Handbook.Manual.ById(key);
            var advice=Handbook.Manual.Advice(key);
            var words=ProfileRow.Normalize(string.Join(" ",raw,country,name,search,meta?.Native,meta?.Aliases,meta?.Apn,
                advice?.Cellular,advice?.Modem,by?"Белоруссия Belarus":"Russia"));
            operators.Add(new(name,country,key,lines,words,b));
        }
        ArrangeGuide();
        FilterGuide(searchApn.Text);
    }
    void FilterGuide(string input)
    {
        bool ru=false,by=false;
        var terms=new List<string>();
        string? network=null;
        // Exact matches only. Use the existing display map, never a user's SIM
        // or a profile filename. A conflicting name/country cannot widen it.
        string[] fields=input.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        for(int i=0;i<fields.Length;i++)
        {
            string part=fields[i];
            if(part is "250" or "257"&&i+1<fields.Length&&fields[i+1].Length==2&&fields[i+1].All(char.IsAsciiDigit))
                part+=fields[++i];
            if(part.Length==6&&part[3] is '-' or '–' or '‑' or '/')part=part.Remove(3,1);
            if(part.Length==5&&part[..3] is "250" or "257"&&part.All(char.IsAsciiDigit))
            {
                string id=OperatorIdentity.Line(new SimLine{Mcc=part[..3],Mnc=part[3..],Usable=true});
                network=network==null||network==id?id:"";
                continue;
            }
            switch(ProfileRow.Normalize(part))
            {
                case "ru":case "рф":case "россия":case "russia":ru=true;break;
                case "by":case "рб":case "беларусь":case "belarus":case "белоруссия":by=true;break;
                default:terms.Add(part);break;
            }
        }
        networkCodeNote.Show(network!=null);
        var query=new ProfileSearch(string.Join(" ",terms));
        foreach(var op in operators)op.Button.Show((network==null||network==op.Id)&&
            (!ru||op.Region=="Россия")&&(!by||op.Region=="Беларусь")&&query.Match(op.Keywords));
        var shown=operators.Where(x=>x.Button.Visibility==Visibility.Visible).ToList();
        foreach(var (country,section) in guideGroups)section.Container.Show(shown.Any(x=>x.Region==country));
        bool any=shown.Count>0;
        noApn.Show(!any);guideBody.Show(any);
        guideReading=false;guideReturnOffset=0;
        GuidePanels();
        if(any)
        {
            var mine=connected?.Lines.GetValueOrDefault(slot);
            var id=mine==null?"":OperatorIdentity.Line(mine);
            OpenOperator((shown.FirstOrDefault(x=>x.Id==guideSelection)??shown.FirstOrDefault(x=>x.Id==id)??shown[0]).Id,false);
        }
        if(guides.Parent is ScrollViewer s){SmoothScroll.Cancel(s);s.ScrollToTop();}
    }
    void OpenOperator(string id,bool clicked)
    {
        var entry=operators.Single(x=>x.Id==id);
        bool changing=guideSelection!=id;
        var target=guideTarget=AccessTarget;
        var area=guideArea=AccessArea(id);
        guideSelection=id;
        foreach(var p in operators)
        {
            bool active=p.Id==id;
            p.Button.Paint(Control.BorderBrushProperty,active?"Accent":"Stroke");
            p.Button.Paint(Control.BackgroundProperty,active?"Hint":"Surface");
            p.Button.NameAs(p.Title+" · "+p.Region+(active?" · выбран":""));
        }
        var card=Stack();
        var header=card.Put(Cols(-1,0));
        header.Put(Stack(Text(entry.Title,22,"Ink",true,true),Text(entry.Region,13,"Muted").Pad(0,3)));
        var op=Handbook.Manual.ById(id);
        string message="";
        bool StillHere()=>current==Section.Guide&&!closing&&!sheet.Active&&ReferenceEquals(guideDetails.Child,card)&&
            guideDetails.IsVisible&&AccessMatches(target)&&area==AccessArea(id);
        var copy=header.Put(Icon("copy","Скопировать настройки",()=>
        {
            if(StillHere()&&message!="")CopyText(message);
        }),1);
        if(target is {Tablet:true})
            message=TabletAccess(card,entry.Title,entry.Region,op,target,copy);
        else
            PhoneAccess(card,entry,op,copy,value=>message=value,target,area,StillHere);
        if(op!=null)
        {
            var book=card.Put(Btn("Гид по профилям",()=>{if(StillHere())BookFromAccess(id,target);},"book","SecondaryButton").Pad(0,16));
            book.HorizontalAlignment=HorizontalAlignment.Left;
        }
        guideDetails.Child=card;
        if(clicked)
        {
            if(!guideReading||!guideVertical)guideReturnOffset=guideScroll.VerticalOffset;
            guideReading=true;
            GuidePanels();
            SmoothScroll.Cancel(guideScroll);
            guideScroll.ScrollToTop();
            if(changing||guideVertical)Motion.Fade(card,false,true,150);
            if(guideVertical&&StillHere())
            {
                guideBack.Focus();
            }
        }
    }

    static void AccessValue(StackPanel fields,string label,string value)
    {
        fields.Put(Divider(11));
        var row=fields.Put(Cols(-1,-1.15));
        row.Put(Text(label,13.3,"Secondary",false,true).Pad(0,0,9));
        row.Put(Text(value,14,"Ink",true,true),1);
    }
    string TabletLabel(Firmware target)
    {
        var title=Handbook.Reference(target)?.Title;
        int split=title?.LastIndexOf(" · iPadOS ",StringComparison.Ordinal)??-1;
        return split>0?title![..split]:ModelName(target.Product,models);
    }

    string TabletAccess(StackPanel card,string title,string region,GuideOperator? op,Firmware target,ActionButton copy)
    {
        var system=SystemTitle(target);
        bool t2=op?.Id=="t2";
        var pair=t2?null:TabletApnPair.Read(target,op?.Native??"");
        string intro=t2?"Инструкция t2 для iPad · Москва":
            pair==null?"Значения для этой модели и сборки не подтверждены.":$"Из штатного пакета {pair.Name} {pair.Version}";
        if(pair!=null&&Handbook.Reference(target)?.Match is {} proof)
            intro+=$" · файлы совпадают с {proof.SourceLabel}";
        string caption=title+" · "+region+" · "+TabletLabel(target)+" · "+system;
        card.Put(Body("iPad Wi-Fi + Cellular · "+system,13.4,"Secondary").Pad(0,10));
        card.Put(Body(intro,14,"Ink").Pad(0,8));
        if(!t2&&pair==null)
        {
            copy.Show(false);
            card.Put(BoxedInfo("Уточните у оператора APN для мобильных данных и режима модема на iPad. Отсутствие примера не означает, что услуга недоступна.","tablet","Accent","Tint").Pad(0,16));
            return "";
        }
        string data=pair?.Cellular??"internet",modem=pair?.Modem??"internet";
        AccessValue(card,"Сотовые данные · APN",data);
        AccessValue(card,"Режим модема · APN",modem);
        if(t2)BookAction(card,"Инструкция t2",()=>BookReferences(["t2"]),"external");
        const string tip="Возможность изменить APN и доступность раздачи интернета — разные вещи. Уточните условия тарифа у оператора.";
        card.Put(BoxedInfo(tip,"tablet","Accent","Tint").Pad(0,18,0,8));
        string action="Скопировать настройки "+title+" · "+region+" для iPad";
        copy.NameAs(action).Hint(action);
        return string.Join(Environment.NewLine,caption,intro,"Сотовые данные · APN — "+data,"Режим модема · APN — "+modem,tip);
    }

    void PhoneAccess(StackPanel card,OperatorEntry entry,GuideOperator? op,ActionButton copy,Action<string> publish,
        Firmware? target,UseArea area,Func<bool> active,bool inSheet=false)
    {
        var advice=Handbook.Manual.Advice(entry.Id);
        string limitation=op!=null&&advice!=null?advice.Limitation(op,target,new(area,false)):"";
        bool caution=limitation.Length>0;
        string extra=caution&&limitation!=advice?.Scope?limitation:"";
        var selector=card.Put(new WrapPanel().Pad(0,12));
        var manual=selector.Put(Btn("По инструкции",style:"FilterButton").Pad(0,0,6,4));
        var reference=selector.Put(Btn("Из справочника",style:"FilterButton").Pad(0,0,0,4));
        selector.Show(advice!=null);
        var fields=card.Put(Stack());
        bool? showingAdvice=null;
        void Display(bool requested)
        {
            bool useAdvice=requested&&advice!=null&&op!=null;
            if(useAdvice==showingAdvice)return;
            showingAdvice=useAdvice;
            OnOff(manual,useAdvice);OnOff(reference,!useAdvice);
            fields.Children.Clear();
            string source=useAdvice?"по инструкции оператора":"из справочника";
            bool differs=advice?.Diverges(op)==true;
            string content=useAdvice?advice!.Message(op!)+(extra==""?"":Environment.NewLine+extra):string.Join(Environment.NewLine,
                new[]{entry.Title+" · "+entry.Region+" · справочник CarrierSelector",
                    "Перед вводом уточните параметры у оператора."}.Concat(entry.Lines.Skip(1)));
            if(differs)
            {
                fields.Put(Body(AccessPointAdvice.Difference,13.4,"Secondary").Pad(0,9,0,2));
                content+=Environment.NewLine+AccessPointAdvice.Difference;
            }
            publish(content);
            string action="Скопировать настройки "+entry.Title+" · "+entry.Region+" "+source;
            copy.NameAs(action).Hint(action);
            if(useAdvice&&caution)
                fields.Put(BoxedInfo(limitation,"info","Warning","WarningTint").Pad(0,8,0,3));
            if(!useAdvice||!caution||extra!="")
                fields.Put(Body(useAdvice?advice!.Scope:
                    "Справочник CarrierSelector 7.0.0. Эти значения могут отличаться от инструкции по ручному вводу. Сверьте их с оператором.",13.4,"Secondary").Pad(0,9,0,2));
            if(useAdvice)
                foreach(var field in advice!.Fields())AccessValue(fields,field.Label,field.Value);
            else foreach(string l in entry.Lines.Skip(1))
            {
                int idx=l.IndexOf(": ",StringComparison.Ordinal);
                AccessValue(fields,idx<0?"MMSC":l[..idx],idx<0?l.Replace("MMSC ",""):l[(idx+2)..]);
            }
            if(useAdvice&&!inSheet)BookAction(fields,"Инструкция оператора",()=>{
                if(active()&&!sheet.Active&&showingAdvice==true)BookReferences(advice!.Refs);
            },"external");
        }
        manual.Click+=(_,_)=>{if(active()&&(inSheet||!sheet.Active))Display(true);};
        reference.Click+=(_,_)=>{if(active()&&(inSheet||!sheet.Active))Display(false);};
        Display(advice!=null);
        card.Put(BoxedInfo("Настройки → Сотовая связь → нужная SIM → Сотовая сеть передачи данных. Доступ к редактированию зависит от профиля.","device","Accent","Tint").Pad(0,21,0,13));
    }
}
