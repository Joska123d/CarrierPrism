using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    void SuggestOperator()
    {
        if(connected?.Lines.GetValueOrDefault(slot) is not {} line||searchApn.Text.Trim().Length!=0)return;
        var id=OperatorIdentity.Line(line);
        if(guideLine==id||!operators.Any(x=>x.Id==id))return;
        guideLine=id;
        OpenOperator(id,false);
    }
    TextBox searchApn=null!;
    bool guideVertical;

    UIElement MakeGuide()
    {
        var g=Rows(0,-1);
        var filter=g.Put(Cols(-1,0).Pad(0,0,0,11));
        filter.Put(guideIntro.Pad(0,0,15));
        var input=filter.Put(Search("Название оператора",out searchApn,FilterGuide),1);
        input.Width=254;
        filter.SizeChanged+=(_,_)=>{
            bool compact=filter.ActualWidth<590;
            guideIntro.Show(!compact);
            Grid.SetColumn(input,compact?0:1);
            Grid.SetColumnSpan(input,compact?2:1);
            input.Width=compact?double.NaN:254;
        };
        g.Put(Scroll(guides,true),0,1);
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
        guideVertical=w<925;
        guideBody.ColumnDefinitions[1].Width=guideVertical?new GridLength(0):new GridLength(1.15,GridUnitType.Star);
        Grid.SetColumn(guideDetails,guideVertical?0:1);
        Grid.SetRow(guideDetails,guideVertical?1:0);
        guideDetails.Margin=guideVertical?new Thickness(0,6,0,12):new Thickness(18,3,0,12);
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
        "life"=>("Life","лайф бест"),_=>(raw,raw)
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
            var b=Btn(name,()=>OpenOperator(key,true)).NameAs(name+" · "+country).Hint(raw);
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
            var words=ProfileRow.Normalize(raw+" "+country+" "+name+" "+search+" "+(by?"by":"ru"));
            operators.Add(new(name,country,key,lines,words,b));
        }
        ArrangeGuide();
        FilterGuide(searchApn.Text);
    }
    void FilterGuide(string input)
    {
        string find=ProfileRow.Normalize(input);
        foreach(var op in operators)op.Button.Show(op.Keywords.Contains(find));
        var shown=operators.Where(x=>x.Button.Visibility==Visibility.Visible).ToList();
        foreach(var (country,section) in guideGroups)section.Container.Show(shown.Any(x=>x.Region==country));
        bool any=shown.Count>0;
        noApn.Show(!any);guideBody.Show(any);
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
        var copy=header.Put(Icon("copy","Скопировать все настройки",()=>CopyText(string.Join(Environment.NewLine,entry.Lines))),1);
        copy.NameAs("Скопировать настройки "+entry.Title+" · "+entry.Region);
        foreach(string l in entry.Lines.Skip(1))
        {
            var idx=l.IndexOf(": ",StringComparison.Ordinal);
            string label=idx<0?"MMSC":l[..idx];
            string value=idx<0?l.Replace("MMSC ",""):l[(idx+2)..];
            card.Put(Divider(14));
            card.Put(Text(label,13,"Muted",false,true));
            card.Put(Text(value,14.4,"Ink",true,true).Pad(0,6));
        }
        card.Put(BoxedInfo("Настройки → Сотовая связь → нужная SIM → Сотовая сеть передачи данных. Доступ к редактированию зависит от профиля.","device","Accent","Tint").Pad(0,21,0,13));
        card.Put(Body("Источник — справочник CarrierSelector 7.0.0. Уточните параметры своего тарифа у оператора. Заполнить параметры на устройстве можно вручную, если это разрешено профилем.",12.7));
        if(Handbook.Manual.ById(id)!=null)
        {
            var book=card.Put(Btn("Гид по профилям",()=>BookForOperator(id),"book","SecondaryButton").Pad(0,16));
            book.HorizontalAlignment=HorizontalAlignment.Left;
        }
        guideDetails.Child=card;
        if(clicked)
        {
            if(changing)Motion.Fade(card,false,true,150);
            if(guideVertical)Dispatcher.InvokeAsync(()=>guideDetails.BringIntoView(new Rect(0,0,1,Math.Min(380,guideDetails.ActualHeight))));
        }
    }
}
