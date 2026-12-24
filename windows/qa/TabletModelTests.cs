#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task ModelFieldStability(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        SetReleaseOptions(false,false);
        Activate();Navigate(Section.Downloads);await wait(320);
        var old=iphone.SelectedItem;
        var saved=preferences.WatchProduct;
        MinWidth=430;MinHeight=425;
        int samples=0,invalid=0;
        double drift=0;
        ActionButton Button(string title)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==title);
        LookupModel(iphone);await wait(270);
        var field=BookVisual<TextBox>(sheet).Single(x=>x.IsVisible);
        var viewport=Ui.Parent<ScrollViewer>(field)!;
        var apply=Button("Выбрать модель");
        var cancel=Button("Отмена");
        foreach(var (w,h) in new[]{(430,425),(430,620),(480,550),(505,600),(670,590),(1100,810)})
        foreach(var style in new[]{"light","dark"})
        {
            resize(w,h);theme(style,true,false);await wait(145);
            field.Text="";viewport.ScrollToTop();sheet.UpdateLayout();
            double inputY=AtStage(field).Top,endY=AtStage(apply).Top;
            double d=0;
            void Measure(string item)
            {
                sheet.UpdateLayout();
                double delta=Math.Max(Math.Abs(AtStage(field).Top-inputY),Math.Abs(AtStage(apply).Top-endY));
                d=Math.Max(d,delta);samples++;
                if(viewport.ViewportHeight<110||AtStage(apply).IntersectsWith(AtStage(cancel))||
                    AtStage(apply).Bottom>ActualHeight||AtStage(field).Top<AtStage(viewport).Top-1||
                    AtStage(apply).Right>ActualWidth||AtStage(field).Width<135)
                    if(++invalid<4)Lab.Log($"Failed {item} at {w} {h} viewport {viewport.ViewportHeight}");
            }
            foreach(var text in new[]{"A","A3","A35","A359","A3595","359512345","Пример","","A0000"})
            {field.Text=text;Measure(text);}
            foreach(var row in Handbook.Variants)
            {
                field.Text=row.Model;Measure(row.Model);
                if(row.OtherProduct==null)continue;
                var options=row.Choices(models);
                var b0=Button(options[0].Capacity);var b1=Button(options[1].Capacity);
                double y=AtStage(b0).Top;
                foreach(var b in new[]{b1,b0})
                {
                    click(b);Measure(row.Model);
                    d=Math.Max(d,Math.Abs(y-AtStage(b).Top));
                    if(!apply.IsEnabled||!b.ChoiceIndicator||AtStage(b0).IntersectsWith(AtStage(b1)))invalid++;
                }
            }
            Lab.Log($"Model stability {style} {w} {h} · delta {d:F1}");
            drift=Math.Max(d,drift);
            if((w==505&&style=="light")||(w==480&&style=="dark"))
            {
                field.Text="A2459";await wait(120);
                await shot("choice-"+style,1);
                click(Button("1–2 ТБ"));await wait(95);await shot("chosen-"+style,1);
            }
        }
        Lab.Log($"Model geometry {samples}, failed {invalid}, movement {drift:F1}");
        Lab.Require(samples==3180&&invalid==0&&drift<=1,"stable model input and action");
        click(cancel);await wait(230);
        Lab.Require(old==iphone.SelectedItem&&saved==preferences.WatchProduct,"no effects after close");
    }

    async Task TabletPicker(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        SetReleaseOptions(false,false);
        Activate();resize(505,600);Navigate(Section.Downloads);await wait(300);
        var old=iphone.SelectedItem;
        var saved=preferences.WatchProduct;
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        TextBox Input()=>BookVisual<TextBox>(sheet).Single(x=>x.IsVisible);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text));
        async Task Open(ComboBox picker)
        {
            picker.IsDropDownOpen=true;await wait(190);
            var area=(ContentControl)picker.Template.FindName("PART_Families",picker);
            click(BookVisual<ActionButton>(area).Single(b=>AutomationProperties.GetName(b)=="Поиск по номеру модели"));
            await wait(215);
            Lab.Require(sheet.Active&&!picker.IsDropDownOpen&&Input().IsKeyboardFocused,"search in combined catalog");
        }
        await Open(iphone);
        var field=Input();
        var choose=Button("Выбрать модель")!;
        int single=0,large=0,wifi=0,rejected=0;
        foreach(var a in Handbook.Variants.Where(m=>m.Tablet))
        {
            field.Text=a.Model;
            var choices=a.Choices(models.Reverse());
            if(a.WifiOnly)
            {
                if(choose.IsEnabled||!TextIn().Contains("нет сотового модема")||choices.Length!=0)
                    throw new Exception("Wi-Fi "+a.Model);
                wifi++;
            }
            else if(a.OtherProduct==null)
            {
                if(!choose.IsEnabled||!TextIn().Contains("сборки iPadOS")||choices.Length!=1||
                    choices[0].Model.Product!=a.Product||!TextIn().Contains(choices[0].Model.Label))throw new Exception("one "+a.Model);
                single++;
            }
            else
            {
                if(choose.IsEnabled||choices.Length!=2||!TextIn().Contains("общий объём"))throw new Exception("two "+a.Model);
                foreach(var c in choices)
                {
                    if(a.Choices([c.Model]).Length!=0||a.Choices([c.Model,c.Model]).Length!=0||
                        a.Choices([choices[0].Model,choices[1].Model,c.Model]).Length!=0||
                        a.Choices([choices[0].Model,choices[1].Model with{Hardware=choices[0].Model.Hardware}]).Length!=0)
                        throw new Exception("unsafe inventory "+a.Model);
                    rejected+=4;
                    sheet.UpdateLayout();
                    click(Button(c.Capacity)!);
                    if(!choose.IsEnabled||!TextIn().Contains(c.Model.Label)||!TextIn().Contains("сборки iPadOS"))
                        throw new Exception("capacity "+a.Model+" "+c.Capacity);
                    large++;
                }
            }
        }
        Lab.Require(single==62&&large==24&&wifi==30&&rejected==96,
            $"Picker available {single}, capacity choices {large}, Wi-Fi {wifi}, rejected {rejected}");
        field.Text="A2459";await wait(165);
        await shot("capacity",1);
        var stale=Button("1–2 ТБ")!;
        click(stale);await wait(95);await shot("large",1);
        field.Text="A2301";await wait(95);click(stale);
        Lab.Require(!choose.IsEnabled&&iphone.SelectedItem==old,"new code discards capacity and previous buttons");
        click(Button("Отмена")!);await wait(225);
        Lab.Require(iphone.SelectedItem==old&&preferences.WatchProduct==saved,"no action on cancel");
        await Open(iphone);
        Input().Text="А2459";await wait(110);
        click(Button("1–2 ТБ")!);click(Button("Выбрать модель")!);await wait(285);
        Lab.Require(iphone.SelectedItem is PhoneModel {Product:"iPad13,7"}&&preferences.WatchProduct==saved,
            "large M1 chosen only for Downloads");
        theme("dark",true,false);resize(470,550);
        Navigate(Section.Releases);await wait(300);
        Lab.Require(WatchModel?.Product=="iPad13,7","releases followed explicit selection");
        await Open(releasePhone);
        Input().Text="A3595";await wait(100);
        await shot("not-cellular",1);
        Input().Text="A1934";await wait(130);
        click(Button("До 512 ГБ")!);await wait(110);
        await shot("earlier",1);
        Lab.Require(TextIn().Contains("выпуски iPadOS")&&Button("1 ТБ")!=null&&Button("1–2 ТБ")==null,
            "2018 capacity choices and system");
        click(Button("Выбрать модель")!);await wait(310);
        Lab.Require(WatchModel?.Product=="iPad8,3"&&preferences.WatchProduct=="iPad8,3"&&
            iphone.SelectedItem is PhoneModel{Product:"iPad13,7"},"watch target separate");
    }

    async Task TabletRadio(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var old=plan.ToArray();
        int reads=fake.readAttempts;
        var pad=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPad17,2");
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        resize(620,770);
        ShowNetwork(pad,pad.Find("MTS_ru"),Handbook.Manual.ById("mts"));await wait(140);
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text));
        TextBox Input()=>BookVisual<TextBox>(sheet).Single(x=>x.IsVisible);
        click(Button("Диапазоны моей модели")!);await wait(165);
        Lab.Require(TextIn().Contains("В гиде выбран iPad Pro")&&
            Button("A3358")!=null&&Button("A3359")!=null&&Button("A3357")==null&&
            Button("A3523")==null,"two Cellular choices on M5, no Wi-Fi or phone");
        click(Button("A3359")!);await wait(150);
        Lab.Require(!TextIn().Contains("другой модели")&&TextIn().Contains("Китай")&&TextIn().Contains("n79"),
            "exact tablet market, verified bands");
        await shot("china",1);
        click(Button("Сверить канал")!);await wait(160);
        Input().Text="710000";click(Button("Скопировать расчёт канала")!);
        Lab.Require(sent.Single().Contains("iPad Pro 11″ (M5) · A3359 · в списке Apple · n79")&&
            sent.Single().EndsWith("не проверялось."),"M5 channel comparison");
        click(Button("К модели iPad")!);await wait(145);
        Lab.Require(Input().Text=="A3359","retained tablet variant");
        var field=Input();
        var link=Button("Данные Apple")!;
        var channel=Button("Сверить канал")!;
        int done=0;
        foreach(var row in Handbook.Variants.Where(m=>m.Tablet))
        {
            field.Text=row.Model;
            string value=TextIn();
            if(!value.Contains(row.Name+" · "+row.Model)||!link.IsEnabled||channel.IsVisible!=row.HasSpecs||
                row.HasSpecs!=value.Contains("n79")||row.WifiOnly!=value.Contains("нет сотового модема")||
                row.LteOnly!=value.Contains("до LTE")||(row.OtherProduct!=null)!=value.Contains("объём памяти")||
                row.Matches(pad.Target.Product)==value.Contains("другой модели"))
                throw new InvalidOperationException("field carryover "+row.Model);
            done++;
        }
        Lab.Require(done==104,"104 tablet variants, no stale bands");
        field.Text="A2777";await wait(100);
        Lab.Require(TextIn().Contains("подтвердить не удалось")&&!channel.IsVisible,"A2777 separate from A3162");
        theme("dark",true,false);resize(490,605);await wait(190);
        await shot("unknown",1);
        field.Text="А3595";await wait(100);await shot("wifi",1);
        field.Text="A2459";field.Text="A2459 A3596";
        Lab.Require(!link.IsEnabled&&!channel.IsVisible&&!TextIn().Contains("n78"),"cleared after invalid input");
        field.Text="A3523";
        click(Button("К сведениям о 5G")!);await wait(160);
        Lab.Require(TextIn().Contains(pad.Title)&&TextIn().Contains("MTS_ru")&&
            reads==fake.readAttempts&&old.SequenceEqual(plan),"no selection or plan changes across families");
        sheet.Dismiss();
        int capacities=0;
        foreach(var id in new[]{"iPad13,6","iPad13,7","iPad8,3","iPad8,4"})
        {
            foreach(var model in RadioVariant.For(id))
                if(ModelContext(model,id).Contains("другой модели"))throw new InvalidOperationException("capacity "+id);
                else capacities++;
        }
        Lab.Require(capacities==12,"both M1 and 2018 capacities");
    }

    static void CheckTabletVariants()
    {
        var all=Handbook.Variants.Where(m=>m.Tablet).ToArray();
        Lab.Require(all.Length==104&&all.Count(x=>x.WifiOnly)==30&&all.Count(x=>x.LteOnly)==29&&
            all.Count(x=>x.HasSpecs)==44&&all.Sum(x=>x.Bands.Length)==1054,"tablet model coverage");
        var products=BuiltInReleases.All.Keys.Where(k=>k.StartsWith("iPad")).ToHashSet();
        Lab.Require(products.Count==34&&products.SetEquals(all.SelectMany(m=>new[]{m.Product,m.OtherProduct})
            .OfType<string>().Where(p=>p.Length!=0))&&RadioVariant.For("").Length==0&&
            RadioVariant.For("iPad19,1").Length==0&&RadioVariant.For("iPad99,1").Length==0,
            "only exact supported Cellular models");
        int forms=0,ambiguous=0;
        var n79=NrChannel.FromNumber(700000)!.Value;
        foreach(var row in all)
        {
            foreach(var text in new[]{row.Model,row.Model.ToLowerInvariant(),row.Model[1..]," А "+row.Model[1..]+" "})
            {
                if(RadioVariant.Find(text)!=row)throw new InvalidOperationException("ambiguous number "+row.Model);
                forms++;
            }
            if(row.OtherProduct!=null)ambiguous++;
            var matches=products.Where(row.Matches).ToArray();
            if(matches.Length!=(row.WifiOnly?0:row.OtherProduct==null?1:2)||row.Matches(null)||row.Matches("")||
                matches.Any(p=>!RadioVariant.For(p).Contains(row)))throw new InvalidOperationException("wrong mapping "+row.Model);
            if(row.HasSpecs?n79.ListedFor(row) is not [79]:n79.ListedFor(row)!=null)
                throw new InvalidOperationException("unverified channel "+row.Model);
        }
        Lab.Require(ambiguous==12&&RadioVariant.Find("A2459") is {Product:"iPad13,6",OtherProduct:"iPad13,7",HasSpecs:true}&&
            RadioVariant.Find("A3595") is {WifiOnly:true,HasSpecs:false}&&RadioVariant.Find("A3597") is {WifiOnly:false,HasSpecs:true}&&
            RadioVariant.Find("A2777") is {HasSpecs:false,WifiOnly:false,LteOnly:false}&&
            RadioVariant.Find("A3162") is {HasSpecs:true,Product:"iPad13,19"}&&RadioVariant.Find("A2603") is {LteOnly:true},
            "distinct modems and duplicate capacities");
        var a=RadioVariant.Find("A2459")!;
        var wifi=RadioVariant.Find("A3595")!;
        var t=RadioVariant.Find("A2603")!;
        var phone=RadioVariant.Find("A2403")!;
        var invalid=new[]{a with{Source=wifi.Source},a with{Source=a.Source+"?e=1"},a with{Source="https://www.apple.com/iphone/cellular/"},
            a with{Product="iPhone13,1"},a with{OtherProduct="iPad13,6"},a with{OtherProduct=null},
            a with{OtherProduct="iPad8,8"},a with{Product="iPad18,8",OtherProduct=null},a with{Name="iPhone 12"},
            a with{OtherProduct="iPad17,2"},a with{Bands=[78,78]},wifi with{Bands=[77,78],Source=a.Source},
            t with{Bands=[78],Source=a.Source},a with{Product="",OtherProduct=null},wifi with{Product="iPad17,2"},
            a with{Bands=null!},phone};
        foreach(var bad in invalid)
            if(RadioVariant.Checked([],[bad]).Length!=0)throw new InvalidOperationException("invalid entry "+bad);
        Lab.Require(RadioVariant.Checked([phone],[a with{Model=phone.Model}]).Length==0&&
            RadioVariant.Checked([],[a,a]).Length==0&&RadioVariant.Checked([a]).Length==0,
            "reject contradictory model tables");
        Lab.Require(forms==416&&invalid.Length==17,
            $"Tablet rows {all.Length}, forms {forms}, capacities {ambiguous}, negative {invalid.Length}");
    }
}
#endif
