#if QA
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task VariantPicker(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        SetReleaseOptions(false,false);
        Activate();resize(505,600);Navigate(Section.Downloads);await wait(250);
        var old=iphone.SelectedItem;
        var saved=preferences.WatchProduct;
        int reads=fake.readAttempts;
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        TextBox Input()=>BookVisual<TextBox>(sheet).Single(x=>x.IsVisible);
        async Task Search(ComboBox picker)
        {
            picker.IsDropDownOpen=true;await wait(165);
            var area=(ContentControl)picker.Template.FindName("PART_Families",picker);
            var lookup=BookVisual<ActionButton>(area).SingleOrDefault(b=>AutomationProperties.GetName(b)=="Поиск по номеру модели");
            Lab.Require(lookup!=null&&lookup.IsVisible,"lookup in picker");
            click(lookup!);await wait(195);
            Lab.Require(!picker.IsDropDownOpen&&sheet.Active&&Input().IsKeyboardFocused,"popup closed and search focused");
        }
        await Search(iphone);
        var choose=Button("Выбрать модель")!;
        foreach(var item in Handbook.Variants.Where(m=>!m.Tablet))
        {
            Input().Text=item.Model;
            if(!choose.IsEnabled||!BookVisual<TextBlock>(sheet).Any(t=>t.Text==models.Single(m=>m.Product==item.Product).Label))
                throw new InvalidOperationException("model not visible "+item.Model);
        }
        Input().Text="A3473";Input().Text="A3473 A3717";
        Lab.Require(!choose.IsEnabled&&iphone.SelectedItem==old,"no partial selection");
        click(Button("Отмена")!);await wait(250);
        var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,Environment.TickCount,Key.M)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent};
        ProcessKey(args,ModifierKeys.Control);await wait(220);
        Lab.Require(sheet.Active&&args.Handled&&Input().Text==""&&iphone.SelectedItem==old,"shortcut and cancellation");
        Input().Text="А3473";await shot("choose-us",1);
        click(Button("Выбрать модель")!);await wait(245);
        Lab.Require(iphone.SelectedItem is PhoneModel {Product:"iPhone19,3"}&&preferences.WatchProduct==saved,"US variant for current session");
        Navigate(Section.Releases);await wait(245);
        Lab.Require(WatchModel?.Product=="iPhone19,3","release follows explicit download");
        await Search(releasePhone);
        Input().Text="3717";await shot("choose-global",1);
        click(Button("Выбрать модель")!);await wait(225);
        Lab.Require(WatchModel?.Product=="iPhone19,7"&&preferences.WatchProduct=="iPhone19,7"&&
            iphone.SelectedItem is PhoneModel{Product:"iPhone19,3"}&&reads==fake.readAttempts,"global variant changes watch only");
    }

    async Task ChannelVariant(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        var reads=fake.readAttempts;
        var original=Handbook.Examples.Snapshots[1];
        resize(620,770);
        ShowRadioModel(original,()=>{});await wait(140);
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        TextBox Input()=>BookVisual<TextBox>(sheet).Single(x=>x.IsVisible);
        Input().Text="A2403";
        Lab.Require(Button("Сверить канал")?.IsVisible==true,"compare channel from model");
        click(Button("Сверить канал")!);await wait(150);
        void Check(string key,string needle)
        {
            Input().Text=key;click(Button("Скопировать расчёт канала")!);
            Lab.Require(sent.Last().Contains(needle)&&sent.Last().EndsWith("не проверялось."),"intersection "+key);
        }
        Check("636667","По сетке 3GPP · n48, n77, n78"+Environment.NewLine+"iPhone 12 · A2403 · в списке Apple · n77, n78");
        await shot("intersection",1);
        Check("404000","совпадений со списком Apple нет");
        Lab.Require(sent.Last().Contains("Проверьте номер модели")&&!sent.Last().Contains("подходит один"),"no ambiguous recommendation");
        Check("726667","в списке Apple · n79");
        Check("600001","нет совпадения с сеткой");
        Lab.Require(!sent.Last().Contains("списком Apple")&&!sent.Last().Contains("n79"),"uncovered is unknown");
        click(Button("К модели iPhone")!);await wait(130);
        Lab.Require(Input().Text=="A2403","selected variant retained");
        Input().Text="A2891";Lab.Require(!Button("Сверить канал")!.IsVisible,"unknown bands");
        Input().Text="A3523";click(Button("Сверить канал")!);await wait(150);
        Check("636667","iPhone 17 Pro · A3523 · в списке Apple · n48, n77, n78");
        Lab.Require(reads==fake.readAttempts,"no extra reads");
        int checks=0;
        foreach(var model in Handbook.Variants)
        foreach(int n in new[]{152000,174000,361000,366000,404000,422000,425000,514200,524000,537999,
            538000,600001,620000,636667,646667,653333,680000,693334,710000,733333,2016667,3279165})
        {
            var value=NrChannel.FromNumber(n)!.Value;
            var actual=value.ListedFor(model);
            if((actual==null)!=(!model.HasSpecs)||actual!=null&&!actual.SequenceEqual(model.Bands.Where(b=>value.Bands.Contains(b))))
                throw new InvalidOperationException(model.Model+" "+n);
            checks++;
        }
        Lab.Require(checks==5104,"5104 variant-channel pairs");
    }

    async Task ModelLookup(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var original=Handbook.Examples.Snapshots[1];
        var old=plan.ToArray();
        int reads=fake.readAttempts;
        resize(1240,880);
        ShowNetwork(original,original.Find("Tele2_ru"),Handbook.Manual.ById("t2"));await wait(170);
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text));
        var entry=Button("Диапазоны моей модели");
        Lab.Require(entry!=null,"variant lookup from guide");
        click(entry!);await wait(170);
        var field=BookVisual<TextBox>(sheet).Single(x=>x.IsVisible&&AutomationProperties.GetName(x)=="Номер модели iPhone или iPad");
        var link=Button("Данные Apple")!;
        Lab.Require(!link.IsEnabled&&field.Text==""&&Button("A3523")!=null&&Button("A3473")==null,"only matching model shortcuts");
        click(Button("A3523")!);await wait(145);
        Lab.Require(link.IsEnabled&&TextIn().Contains("iPhone 17 Pro · A3523")&&TextIn().Contains("n78, n79")&&
            !TextIn().Contains("другой модели")&&TextIn().Contains("другие страны и регионы"),"correct region");
        await shot("bands-17",1);
        field.Text="А2410";await wait(100);
        Lab.Require(TextIn().Contains("другой модели")&&!TextIn().Contains("n71"),"unrelated device warning");
        field.Text="2406";Lab.Require(TextIn().Contains("n71"),"no grouping with adjacent model");
        resize(490,605);theme("dark",true,false);field.Text="A2891";await wait(155);
        Lab.Require(!TextIn().Contains("n79")&&TextIn().Contains("подтвердить не удалось")&&link.IsEnabled,"identification only");
        await shot("bands-unknown",1);
        field.Text="A0000";Lab.Require(!link.IsEnabled&&!TextIn().Contains("n79"),"no invented support");
        click(Button("К сведениям о 5G")!);await wait(150);
        Lab.Require(TextIn().Contains("Tele2_ru")&&TextIn().Contains(original.Title),"retained original guide");
        var pad=Handbook.Examples.Snapshots[3];
        ShowNetwork(pad,pad.Find("MTS_ru"),Handbook.Manual.ById("mts"));await wait(145);
        Lab.Require(Button("Диапазоны моей модели")!=null&&reads==fake.readAttempts&&old.SequenceEqual(plan),"iPad entry, no writes");
        sheet.Dismiss();
    }
    static void CheckRadioVariants()
    {
        var all=Handbook.Variants.Where(x=>!x.Tablet).ToList();
        Lab.Require(all.Count==128&&all.Count(x=>x.HasSpecs)==123&&all.Sum(x=>x.Bands.Length)==2857,"all Apple model rows");
        var products=BuiltInReleases.All.Keys.Where(k=>k.StartsWith("iPhone")).ToHashSet();
        Lab.Require(products.Count==31&&products.SetEquals(all.Select(v=>v.Product))&&
            RadioVariant.For("iPhone99,1").Length==0,"all phone models, no future guesses");
        foreach(var v in all)
            foreach(var text in new[]{v.Model,v.Model.ToLowerInvariant(),v.Model[1..]," А "+v.Model[1..]+" "})
                if(RadioVariant.Find(text)!=v)throw new InvalidOperationException("ambiguous number "+v.Model);
        Lab.Require(RadioVariant.Find("A3473")?.Product=="iPhone19,3"&&
            RadioVariant.For("iPhone19,7").Select(x=>x.Model).SequenceEqual(["A3716","A3717","A3718"])&&
            RadioVariant.Find("A2410")!.Bands.Contains(71)==false&&RadioVariant.Find("A2406")!.Bands.Contains(71),
            "exact variant and grouped specs");
        Lab.Require(new[]{"A2784","A2883","A2887","A2891","A2895"}.All(k=>RadioVariant.Find(k) is {HasSpecs:false})&&
            new[]{"1131653","A1","A0000","A 2403x","A-2403","A２４０３","A2403\n","A2403 A2399"}.All(s=>RadioVariant.Find(s)==null),
            "unconfirmed or invalid model");
        var entry=RadioVariant.Find("A2403")!;
        foreach(var item in new[]{entry with{Source=entry.Source+"?e=1"},entry with{Source="https://support.apple.com.example/en-us/111876"},
            entry with{Source="https://token@support.apple.com/en-us/111876"},entry with{Bands=[1,1]},entry with{Bands=[77,7]},
            entry with{Bands=[0]},entry with{Bands=[]},entry with{Product="iPad17,2"},entry with{Market="\r"}})
            if(RadioVariant.Checked([item]).Length!=0)throw new InvalidOperationException("non-canonical model source");
        Lab.Require(RadioVariant.Checked([entry,entry]).Length==0,"no duplicates in model source");
    }
    async Task ChannelOrigin(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        var sample=Handbook.Examples.Snapshots[1];
        resize(480,600);
        ShowNetwork(sample,sample.Find("MTS_ru"),Handbook.Manual.ById("mts"));await wait(140);
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        click(Button("Канал 5G")!);await wait(150);
        var field=BookVisual<TextBox>(sheet).Single(t=>AutomationProperties.GetName(t)=="NR-ARFCN");
        click(Button("633333")!);await wait(120);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Учебный пример"&&t.IsVisible),"example attribution");
        var copy=Button("Скопировать расчёт канала")!;
        click(copy);
        Lab.Require(sent.Single().StartsWith("Учебный пример · NR-ARFCN 633333")&&sent[0].Contains("n77, n78"),"example in report");
        await shot("nr-example",1);
        field.Text="DL NR-ARFCN=633333";click(copy);
        Lab.Require(sent.Last().StartsWith("Расчёт по номеру")&&!sent.Last().Contains("DL ")&&!sent.Last().Contains("MTS"),"manual only");
        field.Text="IMEI 123456789012345";click(copy);
        Lab.Require(!copy.IsVisible&&sent.Count==2,"no invalid clipboard");
        field.Text="422001";click(copy);
        Lab.Require(sent.Last().Contains("нет совпадения")&&!sent.Last().Contains("n77"),"unmatched channel no stale bands");
        field.Text="425000";click(Button("425000")!);click(Button("425000")!);click(copy);
        Lab.Require(sent.Last().Contains("Учебный пример")&&sent.Last().Contains("n1, n65, n66")&&sent.All(x=>x.Contains("не проверялось")),
            "same number sample is marked");
        sheet.Dismiss();copy.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,copy));
        Lab.Require(sent.Count==4&&reads==fake.readAttempts,"closing cannot copy");
    }
    async Task ChannelPanel(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var old=plan.ToArray();
        var sample=Handbook.Examples.Snapshots[1];
        resize(1240,880);
        ShowNetwork(sample,sample.Find("MTS_ru"),Handbook.Manual.ById("mts"));await wait(190);
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text));
        Lab.Require(Button("Канал 5G")!=null,"channel tool reachable");
        click(Button("Канал 5G")!);await wait(190);
        TextBox Input()=>BookVisual<TextBox>(sheet).Single(x=>x.IsVisible&&AutomationProperties.GetName(x)=="NR-ARFCN");
        var field=Input();
        Lab.Require(field.Text==""&&TextIn().Contains("Введите номер"),"empty channel is not a measurement");
        click(Button("633333")!);await wait(110);
        Lab.Require(TextIn().Contains("3499,995 МГц")&&TextIn().Contains("n77, n78"),"multiple downlink options");
        await shot("n78",1);
        click(Button("726667")!);await wait(55);
        Lab.Require(TextIn().Contains("4900,005 МГц")&&TextIn().Contains("n79")&&!TextIn().Contains("n78"),"clear old channel");
        var pasted=new DataObject(DataFormats.UnicodeText,"633333\n726667");
        var e=new DataObjectPastingEventArgs(pasted,false,DataFormats.UnicodeText);
        field.RaiseEvent(e);await wait(75);
        Lab.Require(e.CommandCancelled&&field.Text==""&&!TextIn().Contains("n79")&&TextIn().Contains("Проверьте ввод"),"multiline paste ignored");
        field.Text="EARFCN: 633333";await wait(70);
        Lab.Require(!TextIn().Contains("3499")&&TextIn().Contains("GSCN"),"wrong LTE field");
        resize(490,600);theme("dark",true,false);field.Text="633333";await wait(170);
        await shot("nr-small",1);
        Press(field,System.Windows.Input.Key.Escape);await wait(85);
        Lab.Require(sheet.Active&&field.Text=="","escape clears number before close");
        click(Button("К сведениям о 5G")!);await wait(130);
        Lab.Require(TextIn().Contains("MTS_ru")&&TextIn().Contains(sample.Title),"back to same profile");
        click(Button("Канал 5G")!);await wait(160);
        Lab.Require(Input().Text==""&&reads==fake.readAttempts&&old.SequenceEqual(plan),"no stored numbers or USB");
        sheet.Dismiss();
    }
    static void CheckRadioInput()
    {
        var accepted=new[]{"633333","NR‐ARFCN=633333","NR-ARFCN: 633333",
            "  NR ARFCN 633 333  ","NRARFCN=633333","DL NR_ARFCN : 633333","NR‑ARFCN 633\u00a0333","nr-arfcn 633\u202f333"};
        foreach(string value in accepted)
            Lab.Require(NrInput.Parse(value,out var found)==ChannelInput.Valid&&found is {Frequency:"3499,995 МГц",Options:"n77, n78"},"NR format "+value);
        string[] wrong=["EARFCN: 633333","LTE 633333","GSCN 633333","SSB NR-ARFCN 633333","PCI: 633333","3500 МГц","3.5GHz"];
        string[] bad=["НР-ARFCN: 633333","-1","+1","1.0","1,5","1e5","0x200","633333 633333","633333\n"," 63 3333","NR-ARFCN633333",
            "1234567890","63\u200b3333","\t633333","6\u000033333","١٢٣٤٥٦","00000000","600000²","Ⅶ","1  000","633333;sim=1",new string('7',32768)];
        foreach(var value in wrong.Concat(bad))
            if(NrInput.Parse(value,out var found)!=(wrong.Contains(value)?ChannelInput.WrongField:ChannelInput.Malformed)||found!=null)
                throw new InvalidOperationException("unexpected input classification");
        Lab.Require(NrInput.Parse(null,out _)==ChannelInput.Empty&&NrInput.Parse(" ",out _)==ChannelInput.Empty&&
            NrInput.Parse("3 279 166",out _)==ChannelInput.Outside&&NrInput.Parse("3 279 165",out var top)==ChannelInput.Valid&&
            top is {Frequency:"99999,96 МГц",Options:""}&&NrInput.Parse("422000",out var exact)==ChannelInput.Valid&&
            exact is {Frequency:"2110 МГц",Options:"n1, n65, n66"},"NR boundaries and formatting");
        var original=System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            foreach(var name in new[]{"tr-TR","en-US","ru-RU","de-DE","ar-SA"})
            {
                System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo(name);
                for(int n=0;n<=NrChannel.Maximum;n+=997)
                {
                    var input=n.ToString("#,0",System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');
                    if(NrInput.Parse(input,out var p)!=ChannelInput.Valid||p?.Number!=n||p.Value.Frequency.Contains('.'))
                        throw new InvalidOperationException("locale-specific NR interpretation");
                }
            }
        }finally{System.Globalization.CultureInfo.CurrentCulture=original;}
        Lab.Log($"NR valid={accepted.Length} rejected={bad.Length+wrong.Length} locale samples={5*(NrChannel.Maximum/997+1)}");
    }
    static void CheckRadioNumbers()
    {
        Lab.Require(NrChannel.FromNumber(-1)==null&&NrChannel.FromNumber(int.MinValue)==null&&
            NrChannel.FromNumber(3279166)==null&&NrChannel.FromNumber(int.MaxValue)==null,"NR input bounds");
        // Expected bytes are generated independently by enumerating the
        // downlink sets from TS 38.104. Little-endian kHz + sorted base-101 band IDs.
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer=new byte[65536];int offset=0,any=0,several=0,previous=-1;
        for(int i=0;i<3_279_166;i++)
        {
            var sample=NrChannel.FromNumber(i)!.Value;
            if(sample.Number!=i||sample.Kilohertz<=previous)throw new InvalidOperationException("non-monotone NR raster");
            previous=sample.Kilohertz;
            int packed=0;
            foreach(var band in sample.Bands)packed=checked(101*packed+band);
            if(packed>0)any++;
            if(sample.Bands.Length>1)several++;
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset),previous);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset+4),packed);
            offset+=8;
            if(offset==buffer.Length){sha.AppendData(buffer);offset=0;}
        }
        sha.AppendData(buffer.AsSpan(0,offset));
        string digest=Convert.ToHexStringLower(sha.GetHashAndReset());
        Lab.Log($"NR channels 3279166 matched {any} ambiguous {several} SHA256 {digest}");
        Lab.Require(previous==99_999_960&&any==118766&&several==48433&&
            digest=="89fe45275745aab0bcb05f76586cd6ad9195bed384788478778d4eeff7b521cc","full downlink raster");
        Lab.Require(NrChannel.FromNumber(633333) is {Kilohertz:3499995,Bands:[77,78]}&&
            NrChannel.FromNumber(726667) is {Kilohertz:4900005,Bands:[79]}&&
            NrChannel.FromNumber(636667) is {Bands:[48,77,78]}&&
            NrChannel.FromNumber(422000) is {Bands:[1,65,66]}&&
            NrChannel.FromNumber(422001) is {Bands:[]}&&NrChannel.FromNumber(499200) is {Bands:[41,90]},
            "n78 n79 and alternate steps");
    }
}
#endif
