#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task ProfileNote(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var source=connected!;
        Navigate(Section.Profiles);
        profiles.Filter(ProfileFilter.All);
        var sample=source.Rows.First(x=>x.State=="cloud");
        const string board="точные настройки V53",warning="Проверьте входящие",alternate="Проверьте роуминг";
        int cases=0,broken=0;
        foreach(var (note,expected) in new (string,string)[]{
            ("",""),(board,""),(warning,warning),(warning+" · "+board,warning),
            ("★ "+warning+" · "+board+" · "+alternate,warning+" · "+alternate),
            (board+" · "+board,""),("Нет данных про "+board,"Нет данных про "+board)})
        foreach(var (width,dark) in new[]{(485,false),(1300,true)})
        {
            resize(width,width<500?559:825);theme(dark?"dark":"light",false,false);
            ChooseSim("kOne");
            var item=sample with{Compatibility=board,Notes=new(){{"kOne",note},{"kTwo",alternate+" · "+board}},
                Recommended=note.StartsWith('★')?["kOne"]:[]};
            var data=source with{Rows=source.Rows.Select(x=>x.Key==item.Key?item:x).ToArray()};
            connected=data;AcceptProfiles(data);
            var focus=profiles.Model.Row(item.Key)!;profiles.Select(focus);
            await wait(92);ViewProfile(profiles,focus);await wait(123);
            string[] Read()=>BookVisual<TextBlock>(sheet).Where(x=>x.IsVisible).Select(x=>x.Text).ToArray();
            var texts=Read();
            bool good=sheet.Active&&texts.Count(x=>x=="Совместимость")==1&&texts.Count(x=>x==board)==1&&
                (expected==""||texts.Count(x=>x==expected)==1)&&!texts.Any(x=>x.Contains(" · "+board))&&
                !texts.Contains("★ "+warning)&&!texts.Contains(board+" · "+board);
            if(note==board||note.StartsWith('★'))await shot((note==board?"plain":"paired")+width,1);
            sheet.Dismiss();await wait(100);
            ChooseSim("kTwo");ViewProfile(profiles,focus);await wait(146);
            var second=Read();
            good&=second.Count(x=>x==board)==1&&second.Count(x=>x==alternate)==1&&!second.Any(x=>x.Contains(warning));
            sheet.Dismiss();await wait(105);
            Lab.Log($"Profile note {cases++} · width {width}, valid {good}");
            if(!good)broken++;
        }
        Lab.Log($"Card facts {cases*2}, broken pairs {broken}");
        Lab.Require(cases==14&&broken==0&&plan.Count==0,"one compatibility fact, all distinct SIM notes preserved");
    }

    async Task TransferHistory(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        resize(1520,865);theme("light",false,false);Navigate(Section.Profiles);await wait(250);
        var disk=fake.Read<CatalogData>("disk");
        AcceptDownloads(disk);
        profiles.Filter(ProfileFilter.All);
        var p=profiles.Model.Rows.First(x=>x.Missing&&downloads.Model.Row(x.Key)?.Missing==true);
        var d=downloads.Model.Row(p.Key)!;
        profiles.Select(p);await wait(200);
        var target=disk.Target!;
        Lab.Require(attachedDetails&&profiles.Selected==p&&ForFirmware(target).Count()==2,"same profile in both views");
        const string privateText="PRIVATE-DEMO-0001";
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(inspectorBody).Where(t=>t.IsVisible).Select(t=>t.Text));
        DownloadResult Failed(Firmware t,string kind)=>new("failed","",t,1,0,0,0,[],
            [new(p.Key,privateText,privateText,kind)],0,"");
        bool Same(string word)=>p.ToolTipText.Contains(word)&&d.ToolTipText.Contains(word)&&TextIn().Contains(word);
        Lab.Require(ApplyTransfer(target,Failed(target,"space")),"desk readback");
        await wait(180);await shot("space",1);
        Lab.Log("Hover "+d.ToolTipText+" · detail "+TextIn());
        Lab.Require(Same("места на диске")&&!TextIn().Contains(privateText)&&!d.ToolTipText.Contains(privateText),
            "matching error stays on both rows and detail");
        resize(505,600);await wait(140);
        ViewProfile(profiles,p);await wait(190);
        var card=string.Join(" ",BookVisual<TextBlock>(sheet).Select(x=>x.Text));
        Lab.Require(card.Contains("места на диске")&&card.Contains("Освободите место")&&!card.Contains(privateText)&&
            !card.Contains("Копия в кеше не прошла проверку"),"no false claim of a corrupt local copy in narrow mode");
        await shot("small",1);sheet.Dismiss();
        resize(1520,865);await wait(255);
        Lab.Require(ApplyTransfer(target,Failed(target,"source-dropped")),"same state, new cause");
        await wait(130);
        Lab.Require(Same("Соединение с Apple прервалось")&&TextIn().Contains("Проверьте подключение")&&!TextIn().Contains("места на диске"),
            "repeated failure replaces cause on same selection");
        theme("dark",true,false);await wait(210);await shot("network",1);
        var alt=target with{Build="99A101"};
        downloads.Model.Update(disk with{Target=alt});
        Lab.Require(ApplyTransfer(alt,Failed(alt,"access")),"unrelated catalog error");
        await wait(110);
        var other=downloads.Model.Row(p.Key)!;
        Lab.Require(other.ToolTipText.Contains("доступа")&&!other.ToolTipText.Contains("Соединение с Apple")&&
            p.ToolTipText.Contains("Соединение с Apple")&&!p.ToolTipText.Contains("доступа")&&
            TextIn().Contains("Соединение с Apple")&&!TextIn().Contains("доступа"),"identical keys in distinct builds never mix");
        Lab.Require(ApplyTransfer(alt,Failed(alt,privateText))&&!other.ToolTipText.Contains(privateText)&&
            !other.ToolTipText.Contains("доступа"),"unknown reason omitted");
        profiles.Sync(()=>profiles.Model.Apply([p.Data]));
        await wait(90);
        Lab.Require(!p.ToolTipText.Contains("Соединение с Apple")&&!TextIn().Contains("Соединение с Apple"),
            "independent disk check supersedes an old failure");
        Lab.Require(ApplyTransfer(target,Failed(target,"signature")),"signature failure");
        await wait(120);
        Lab.Require(!p.Available&&p.Data.Original==false&&p.Data.Features.Count==0&&TextIn().Contains("подписи Apple"),
            "unverified facts never offered");
        var ok=p.Data with{State="saved",Original=true};
        Lab.Require(ApplyTransfer(target,new("verified","",target,1,1,1,0,[ok],[],0,"")),"retry readback");
        await wait(130);
        Lab.Require(p.Available&&!p.ToolTipText.Contains("подписи Apple")&&!TextIn().Contains("подписи Apple")&&
            other.State=="error"&&plan.Count==0&&!busy,"successful retry clears only its own cause");
    }

    async Task TransferPages(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.Downloads);await wait(235);
        AcceptDownloads(fake.Read<CatalogData>("disk"));
        int reads=fake.readAttempts;
        var m=downloads.Model;
        var all=m.Rows.Where(r=>r.CanFetch).Take(600).ToArray();
        Lab.Require(all.Length==600,"large catalog fixture");
        var keys=all.Select(r=>r.Key).ToArray();
        ActionButton? Button(string title)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==title);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text));
        FailureItem[] many=all.Take(581).Select((r,i)=>new FailureItem(r.Key,$"Пакет №{i+1:d3}",
            i==580?"Файл занят другой программой. Закройте её и попробуйте снова.":
            i==573?"Не хватает места на диске. Освободите место и повторите загрузку.":
            "Копия повреждена. Повторите загрузку.",i==580?"access":i==573?"space":"package")).ToArray();
        var result=new DownloadResult("interrupted","Загрузка прервана",m.Target!,600,0,0,0,[],many,0,"");
        resize(620,770);
        ShowTransferIssues(downloads,result,keys,false);await wait(220);
        await shot("summary",1);
        var before=TextIn();
        Lab.Log("Last cause visible "+before.Contains("Файл занят")+" disk "+before.Contains("Не хватает места")+
            " queue "+before.Contains("В очереди осталось"));
        Lab.Require(before.Contains("Файл занят")&&before.Contains("Не хватает места")&&
            !before.Contains("В очереди осталось")&&before.Contains("Не обработано 19"),"include last cause and true tail");
        var retry=Button("Продолжить (600)")!;
        var open=Button("Все ошибки (581)")!;
        int originalCount=recent.Count;
        click(open);await wait(230);
        Lab.Require(sheet.Title=="Ошибки загрузки"&&Button("Продолжить (600)")==null,"details are read only");
        var field=BookVisual<TextBox>(sheet).Single(x=>x.IsVisible);
        Lab.Require(field.IsKeyboardFocused,"search focus");
        var prev=Button("Предыдущая страница")!;
        var next=Button("Следующая страница")!;
        var back=Button("К результату")!;
        var seen=new HashSet<string>();
        int pages=0;
        while(true)
        {
            sheet.UpdateLayout();
            var displayed=BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible&&t.Text.StartsWith("Пакет №")).ToArray();
            if(displayed.Length is <1 or >12||displayed.Any(t=>!seen.Add(t.Text))||pages++>60)
                throw new Exception("bad page "+pages);
            if(!next.IsEnabled)break;
            click(next);
        }
        Lab.Require(pages==49&&seen.SetEquals(many.Select(t=>t.Title))&&TextIn().Contains("Пакет №581"),
            "all 581 failures in 49 bounded pages");
        click(prev);await wait(110);
        Lab.Require(!TextIn().Contains("Пакет №581")&&next.IsEnabled,"back one page");
        theme("dark",true,false);resize(480,535);await wait(150);
        double inputTop=AtStage(field).Top,endTop=AtStage(back).Top;
        field.Text="дискЕ";await wait(125);
        Lab.Require(TextIn().Contains("Пакет №574")&&!next.IsEnabled&&!prev.IsEnabled,"filter by reason");
        await shot("reason",1);
        field.Text="№581";await wait(115);
        Lab.Require(TextIn().Contains("Файл занят")&&!TextIn().Contains("№574"),"filter by profile");
        field.Text="невстречающийся";await wait(105);
        Lab.Require(TextIn().Contains("Совпадений нет")&&!next.IsEnabled&&!prev.IsEnabled,"empty search");
        Lab.Require(Math.Abs(inputTop-AtStage(field).Top)<1&&Math.Abs(endTop-AtStage(back).Top)<1,
            "stable controls after empty results");
        field.Text="";await wait(155);
        Lab.Require(!prev.IsEnabled&&next.IsEnabled&&TextIn().Contains("Пакет №001"),"clear returns to first page");
        await shot("page",1);
        click(retry);await wait(135);
        Lab.Require(sheet.Title=="Ошибки загрузки"&&!busy&&fake.attempts.Count==0,"hidden retry inert");
        click(back);await wait(190);
        Lab.Require(sheet.Title=="Загрузка прервана"&&Button("Продолжить (600)")!=null&&recent.Count==originalCount,
            "same summary and no duplicate events");
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        var copy=Button(CopyTitle)!;
        click(copy);await wait(60);
        Lab.Require(sent.Count==1&&sent[0]==((SupportReport)copy.Tag!).Text&&sent[0].Contains("Без проверки 19")
            &&sent[0].Contains("Нет доступа для записи — 1")&&sent[0].Contains("Недостаточно места на диске — 1")
            &&sent[0].Contains("Не удалось обработать пакет — 579")&&!sent[0].Contains("Пакет №")&&!sent[0].Contains("Копия повреждена"),
            "clipboard includes all three public causes without worker text");
        sheet.Dismiss();await wait(225);
        Lab.Require(fake.readAttempts==reads&&fake.attempts.Count==0&&!busy,"no unintended action");
    }
}
#endif
