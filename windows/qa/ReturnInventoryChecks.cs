#if QA
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class Demo
{
    internal ReturnInventory? returnSample;
}

internal sealed partial class ShellWindow
{
    void CheckReadScope()
    {
        var source=connected!;
        var a=source.Lines["kOne"] with{Identified=true,Usable=true};
        var b=source.Lines["kTwo"] with{Identified=true,Usable=true};
        var view=source with{Session=new string('a',36),Context=new string('b',36),Handle=new string('c',36),
            Lines=new(){["kOne"]=a,["kTwo"]=b}};
        var denied=view with{Context="",Handle="",Lines=new(){["kOne"]=a with{Usable=false}}};
        Lab.Require(view.ConsistentRead()&&denied.ConsistentRead()&&
            (denied with{Lines=[],Ready=false,Summary=null}).ConsistentRead(),"valid live, denied and empty read");
        var cases=new[]{view with{Lines=null!},view with{Target=null},view with{Handle=null!},
            view with{Target=source.Target! with{Product=null!}},view with{Target=source.Target! with{Hardware=""}},
            view with{Target=source.Target! with{Version=null!}},view with{Target=source.Target! with{Build=""}},
            view with{Handle=""},view with{Session=""},view with{Session=null!},view with{Context=null!},
            view with{Handle=new string('x',36)},view with{Session=new string('a',35)},view with{Context="stale"},
            view with{Ready=false},view with{Summary=null},view with{Lines=[]},view with{DownloadOnly=null!},
            view with{Lines=new(){["kThree"]=a}},view with{Lines=new(){["kOne"]=null!}},
            view with{Lines=new(){["kOne"]=a,["kTwo"]=b with{Identified=null}}},
            view with{Lines=new(){["kOne"]=a,["kTwo"]=b with{Identified=false}}},
            view with{Lines=new(){["kOne"]=a,["kTwo"]=b with{Profile="Unknown"}}},
            view with{Lines=new(){["kOne"]=a,["kTwo"]=b with{Version=""}}},
            view with{Target=source.Target! with{Product="iPad17,2"}},denied with{Context=view.Context},
            denied with{Handle=view.Handle}};
        Lab.Require(cases.All(x=>!x.ConsistentRead()),"refused inconsistent USB replies · "+cases.Length);
        var incomplete=view with{DownloadOnly=[view.Rows[0]]};
        foreach(var changed in new[]{incomplete,view with{DownloadOnly=null!}})
        foreach(bool filtered in new[]{true,false})
        {
            try{CatalogModel.ValidateInventory(changed,filtered);}
            catch(InvalidDataException){continue;}
            throw new Exception("supplement changed complete inventory");
        }
        Lab.Require(ReferenceEquals(connected,source),"checked before display or device choice");
    }

    async Task ReturnFileChecks(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,
        Func<string,double,Task> shot,Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var prior=connected!;
        var one=new ReturnLine(new("record","Tele2_ru","73.0"),new("prepared","Tele2_ru","73.0"),new("absent"));
        var two=new ReturnLine(new("missing"),new("unchecked"),new("stored","MTN_cy","72.0"));
        var pair=new ReturnInventory(new(){["kOne"]=one,["kTwo"]=two});
        int reads=fake.reads;
        var before=plan.ToArray();
        bool Has(string value)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(value));
        async Task View(ReturnInventory test)
        {
            fake.returnSample=test;
            click(checkReturns);
            await wait(()=>sheet.Active&&!busy,3500);await pause(95);
            Lab.Require(sheet.Title=="Файлы для возврата"&&!sheet.Critical&&
                BookVisual<ActionButton>(sheet).All(b=>!b.IsVisible||
                    System.Windows.Automation.AutomationProperties.GetName(b)=="Закрыть"),
                "read-only sheet has no consent or transfer action");
        }
        resize(1240,880);
        Navigate(Section.Recovery);await pause(125);
        Lab.Require(checkReturns.IsEnabled&&!repairs["restore"].IsEnabled,
                    "inventory does not require checking lines for a later transfer");
        string Help(string op)=>System.Windows.Automation.AutomationProperties.GetHelpText(repairs[op])??"";
        string Name(string op)=>System.Windows.Automation.AutomationProperties.GetName(repairs[op]);
        bool Shows(string s)=>BookVisual<TextBlock>(recoveryContent).Any(x=>x.IsVisible&&x.Text.Contains(s));
        repairs["reset"].BringIntoView();await pause(120);await shot("action-choices",1);
        var symbols=BookVisual<Vector>(automaticChoice).Where(v=>v.IsVisible).ToArray();
        Lab.Require(symbols.Any(s=>s.Symbol=="unlink"&&System.Windows.Media.VisualTreeHelper.GetDrawing(s) is {Bounds.IsEmpty:false})&&
            symbols.All(s=>s.Symbol!="remove")&&Help("reset").Contains("не удалит eSIM")&&
            Help("reset").Contains("IPCC")&&Help("reset").Contains("Снятие AirLift этим не подтверждается"),
            "reset means removing an assignment, never deleting an eSIM");
        Lab.Require(Shows("автоматический выбор")&&Shows("до обновления")&&Shows("не всегда заводской")&&
            Name("rollback")!=Name("updates")&&Help("reset").Contains("eSIM")&&Help("restore").Contains("Data"),
            "recovery explains four independent goals and gives each check button a distinct name");
        chosenLines["kOne"].IsChecked=true;
        Lab.Require(Help("reset").Contains("SIM 1")&&!Help("reset").Contains("SIM 2")&&
            Help("restore").Contains("SIM 1")&&!Help("rollback").Contains("SIM 1")&&
            Shows(Help("reset")),"selected scope is visible and announced only for scoped actions");
        chosenLines["kTwo"].IsChecked=true;
        Lab.Require(Help("restore").Contains("SIM 2")&&Help("reset").Contains("SIM 1"),"second line included");
        chosenLines["kTwo"].IsChecked=false;
        Lab.Require(!Help("restore").Contains("SIM 2")&&!Help("reset").Contains("SIM 2"),"cleared selection");
        await pause(95);await shot("action-one",1);
        await View(pair);
        Lab.Require(Has("подпись")&&Has("MTN_cy 72.0")&&Has("Снимок")&&Has("историю"),
            "readable original, local copy, snapshot and point kept distinct");
        await shot("return-files",1);
        sheet.Dismiss();await pause(85);
        await View(new(new(){["kOne"]=one with{Package=new("included","Tele2_ru","73.0")},["kTwo"]=two}));
        Lab.Require(Has("Есть в комплекте CarrierPrism")&&!Has("есть в каталоге")&&!Has("подпись и соответствие"),
            "an included file must not claim to be in the firmware or already verified");
        sheet.Dismiss();await pause(85);
        await View(new(new(){["kOne"]=one with{Package=new("both","Tele2_ru","73.0")},["kTwo"]=two}));
        Lab.Require(Has("Есть в прошивке и в комплекте")&&Has("нельзя определить источник")&&!Has("подпись и соответствие"),
            "same name and version are not enough to assign a file origin");
        sheet.Dismiss();await pause(85);
        await View(new(new(){["kOne"]=one with{Package=new("prepared","Tele2_ru","74.0")},["kTwo"]=two}));
        Lab.Require(Has("более новый пакет")&&Has("заводских")&&Has("проверяется отдельно"),
            "newer backup notice and independent point");
        sheet.Dismiss();await pause(85);
        Lab.Require(chosenLines["kOne"].IsChecked==true&&chosenLines["kTwo"].IsChecked==false&&
            fake.reads==reads&&before.SequenceEqual(plan)&&fake.answer==""&&ReferenceEquals(prior,connected),
            "no write, new selection, privilege or local plan");
        var gate=fake.previewGate=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var job=InspectReturns();await pause(65);
        Lab.Require(busy&&!writing&&activeCancel!=null&&!checkReturns.IsEnabled,"inventory allows stop");
        activeCancel!.Cancel();gate.SetResult(true);await job.WaitAsync(TimeSpan.FromSeconds(4));await pause(90);
        fake.previewGate=null;
        Lab.Require(!sheet.Active&&CanChange&&strip.Message.Contains("отмен",StringComparison.OrdinalIgnoreCase),
            "cancelled inventory cannot arrive late");
        theme("dark",false,false);resize(520,675);await pause(160);
        await View(new(new(){["kOne"]=one with{Package=new("unconfirmed"),Point=new("unsupported")},
                       ["kTwo"]=two with{Point=new("draft","MobiCom_mn","73.0")}}));
        Lab.Require(Has("не прошла проверку")&&Has("Формат неизвестен")&&Has("незавершённое"),"failed copy states");
        await shot("return-errors",1);
        sheet.Dismiss();await pause(110);
        connected=prior with{Target=prior.Target! with{Product="iPad17,2",Hardware="J818AP"},
            Lines=new(){["kOne"]=prior.Lines["kOne"]}};
        PaintConnection();RenderRecovery();UpdateAccess();await pause(90);
        Lab.Require(repairs["restore"].IsVisible&&Help("restore").Contains("iPadOS")&&
            !repairs["reset"].IsVisible&&!repairs["updates"].IsVisible&&!repairs["rollback"].IsVisible&&
            !Shows("автоматический выбор")&&!Help("restore").Contains("SIM 2"),"no unsupported actions or previous scope on tablet");
        await View(new(new(){["kOne"]=one with{Package=new("listed","Tele2_ru","73.0"),Point=new("tablet")}}));
        Lab.Require(Has("на iPad недоступен")&&Has("есть в каталоге")&&!Has("подпись")&&
            Has("проверит подлинность пакета и совместимость с этой SIM"),"exact tablet catalog, no install promise");
        await shot("return-tablet",1);
        sheet.Dismiss();await pause(90);
        fake.returnSample=pair;
        await InspectReturns();await pause(100);
        Lab.Require(!CanChange&&!checkReturns.IsEnabled&&!Has("MTN_cy 72.0")&&!Connected&&
            connected==null&&CurrentSnapshot()==null&&chosenLines.Count==0&&
            deviceStatus.Text!="Подключён"&&recoverSub.Text.Contains("USB"),
                    "wrong slot set invalidates display and stale operations");
    }

    async Task ReturnShifts(Demo fake,Func<int,Task> pause,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var source=connected!;
        Navigate(Section.Recovery);await pause(85);
        bool Has(string value)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(value));
        var saved=new ReturnLine(new("record","Tele2_ru","73.0"),new("listed","Tele2_ru","73.0"),new("absent"));
        var none=new ReturnLine(new("missing"),new("unchecked"),new("absent"));
        int checks=0,reads=fake.reads;
        var cases=new (string,ReturnLine,bool)[]{
            ("saved",saved,false),("missing",none,false),("incomplete",none with{Baseline=new("general")},false),
            ("unreadable",none with{Baseline=new("unreadable")},false),
            ("saved",none,true),("missing",saved,true),("saved",none with{Baseline=new("general")},true),
            ("saved",none with{Baseline=new("unreadable")},true),("unreadable",saved,true),
            ("incomplete",saved,true),("missing",none with{Baseline=new("changed")},true)
        };
        foreach(var (state,now,changed) in cases)
        {
            bool second=checks%2==1;
            string key=second?"kTwo":"kOne",other=second?"kOne":"kTwo";
            if(checks==5){theme("dark",false,false);resize(520,675);await pause(125);}
            var line=source.Lines[key] with{BaselineState=state,Original=state switch{
                "saved"=>"Tele2_ru 73.0","incomplete"=>"Unknown 73.0",_=>""}};
            var owner=connected=source with{Lines=new(){[key]=line,
                         [other]=source.Lines[other] with{BaselineState="missing",Original=""}}};
            PaintConnection();RefreshSim();RenderRecovery();UpdateAccess();await pause(35);
            chosenLines[other].IsChecked=true;
            if(checks==4)plan[other]="discard on detected local change";
            fake.returnSample=new(new(){[key]=now,[other]=none});
            await InspectReturns();await pause(85);
            Lab.Require(sheet.Active&&sheet.Title=="Файлы для возврата"&&!sheet.Critical&&
                Has("Запись в Data")&&Has("Пакет возврата")&&fake.answer==""&&fake.reads==reads,
                "read-only facts survive inspection "+state+" / "+now.Baseline.State);
            Lab.Require(changed?
                Has("После чтения по USB")&&Has("в Data для "+Ui.Slot(key)+".")&&
                Has("План установки сброшен")== (checks==4)&&
                !CanChange&&connected==null&&plan.Count==0&&CurrentSnapshot()==null&&
                chosenLines.Count==0&&!checkReturns.IsEnabled&&repairs.Values.All(x=>!x.IsEnabled)&&
                recoverSub.Text.Contains("Обновить"):
                !Has("После чтения по USB")&&ReferenceEquals(connected,owner)&&
                CanChange&&chosenLines[other].IsChecked==true,
                "re-read only for changed facts "+state+" / "+now.Baseline.State);
            if(checks is 4 or 5)await shot(second?"appeared":"gone",1);
            sheet.Dismiss();await pause(65);checks++;
        }
        Lab.Require(checks==11,"all local return transitions");
    }

    void ReturnWire(string folder,bool replay=true)
    {
        ReturnInventory Parse(string json)=>WorkerFrames.Parse<ReturnInventory>(Encoding.UTF8.GetBytes(
            "{\"type\":\"final\",\"id\":1,\"success\":true,\"data\":"+json+"}"),1).Result();
        if(replay)
        {
            int slots=0;
            var states=new SortedSet<string>(StringComparer.Ordinal);
            int live=ReplayFrames(folder,"return-inventory.ndjson","RETURN",item=>
            {
                var facts=Parse(item);
                if(!facts.Matches(connected))throw new InvalidDataException("Mismatched return facts");
                foreach(var line in facts.Lines.Values)
                {
                    ++slots;
                    states.Add(line.Baseline.State+"/"+line.Package.State+"/"+line.Point.State);
                }
            });
            Lab.Require(slots==2*live,"worker inventories · "+live);
            Lab.Log("Lines "+slots+" · "+string.Join(", ",states));
        }
        var original=new ReturnFact("record","MobiCom_mn","74.5.1");
        var prepared=original with{State="prepared"};
        var valid=new ReturnLine(original,prepared,new("absent"));
        string Data(object item)=>JsonSerializer.Serialize(item,JsonFormat.Options);
        string One(ReturnLine row)=>Data(new{lines=new{kOne=row}});
        int rejected=0;
        void Block(string json)
        {
            try {Parse(json);throw new Exception("unexpected inventory at index "+rejected);}
            catch(Exception e)when(e is InvalidDataException or JsonException){rejected++;}
        }
        foreach(string json in new[]{"{}","null","{\"lines\":null}","{\"lines\":{}}","{\"lines\":{\"kOne\":null}}",
                Data(new{lines=new{kThree=valid}}),Data(new{lines=new{kOne=valid},ticket="not permitted"}),
                One(valid).Replace("\"state\":\"prepared\"","\"state\":\"listed\",\"state\":\"prepared\""),
                One(valid).Replace("\"state\":\"prepared\"","\"state\":\"prepared\",\"extra\":\"item\"")})
            Block(json);
        foreach(var bad in new[]{valid with{Package=null!},valid with{Baseline=null!},valid with{Point=null!},
                valid with{Baseline=new("unreadable")},valid with{Baseline=new("invalid")},
                valid with{Point=new("absent","name")},valid with{Point=new("stored")},valid with{Point=new("tablet")},
                valid with{Package=new("present")},valid with{Package=new("listed","Other","74.5.1")},
                valid with{Package=new("prepared","MobiCom_mn","74.5")},
                valid with{Package=new("prepared","MobiCom_mn","74.5.1\n")},
                valid with{Point=new("stored","Unknown","74")},valid with{Point=new("draft","../folder","77")},
                valid with{Point=new("stored","ABC1234567","77")},valid with{Point=new("stored","A","0.0")}})
            Block(One(bad));
        var phone=connected!;
        var single=Parse(One(valid));
        var first=phone with{Lines=new(){["kOne"]=phone.Lines["kOne"]}};
        Lab.Require(single.Matches(first)&&!single.Matches(phone)&&
            !single.Matches(first with{Handle=""})&&!single.Matches(first with{Ready=false})&&
            !single.Matches(first with{Lines=new(){["kOne"]=first.Lines["kOne"] with{Usable=false}}})&&
            !single.Matches(first with{Lines=new(){["kOne"]=first.Lines["kOne"] with{BaselineState="saved",Original="Other 74.5.1"}}}),
            "inventory must address all and only visible usable lines");
        foreach(string v in new[]{"74.5.1.0","74.5.2","74.11","100.0"})
            Parse(One(valid with{Package=prepared with{Version=v}}));
        var tablet=first with{Target=first.Target! with{Product="iPad17,2"}};
        var listed=Parse(One(valid with{Point=new("tablet"),Package=prepared with{State="listed"}}));
        Lab.Require(listed.Matches(tablet)&&!listed.Matches(first)&&!single.Matches(tablet),
            "tablet has exact matches only, no phone point");
        Lab.Require(rejected==25,"inventory wire refused "+rejected);
        foreach(var status in new[]{"included","both"})
        {
            var match=valid with{Package=prepared with{State=status}};
            Lab.Require(Parse(One(match)).Matches(first),"exact phone inventory "+status);
            Block(One(match with{Point=new("tablet")}));
            Block(One(match with{Package=match.Package with{Version="74.5.2"}}));
            Block(One(match with{Package=match.Package with{Name="Unrelated"}}));
            Block(One(match with{Point=match.Package}));
        }
        Lab.Require(rejected==33,"additional inventory restrictions "+rejected);
    }
}
#endif
