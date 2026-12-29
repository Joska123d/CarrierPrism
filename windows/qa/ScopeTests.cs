#if QA
using System.Windows.Automation;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task ScopePanels(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Library);await wait(140);
        var original=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var gem=original.Find("MTN_cy")!;
        var op=Handbook.Manual.ById("t2")!;
        var option=op.Choices.First(c=>c.Name==gem.Name);
        var reads=fake.readAttempts;
        var before=plan.ToArray();
        bookChoices[op.Id]=option.Key;
        async Task Draw(GuideSet set)
        {
            bookActive=new BookSource(set,null,set.Title);
            bookCanvas.Children.Clear();
            BookOperator(op);
            await wait(88);
        }
        bool See(string text)=>BookVisual<TextBlock>(bookCanvas).Any(b=>b.Text.Contains(text));
        bool Suggests()=>See(option.Benefit)||See(option.Risk)||
            BookVisual<ActionButton>(bookCanvas).Any(x=>x.ToolTip?.ToString()?.Contains(option.Benefit)==true);
        resize(1240,880);
        await Draw(original);
        Lab.Require(See(option.Benefit)&&See(option.Risk),"reviewed advice retained");
        var signals=gem.Values.ToArray();
        signals[Array.IndexOf(Handbook.Examples.Fields,"Приоритет звонков")]="Wi-Fi";
        signals[Array.IndexOf(Handbook.Examples.Fields,"VoWiFi в роуминге")]="Выключено";
        var changed=gem with{Values=signals};
        var variant=original with{Files=[changed,original.Find(op.Native)!]};
        await Draw(variant);await shot("changed-operator",1);
        Lab.Require(!Suggests()&&See("отличаются от примера")&&See("В приоритете Wi-Fi")&&See("выключены звонки"),
            "unexpected values cannot inherit a historical carrier promise");
        await Draw(variant with{Files=[gem with{Values=[]}]});
        Lab.Require(!Suggests()&&See("Сначала прочитайте")&&!See("В приоритете Wi-Fi"),"empty record");
        await Draw(variant with{Files=[gem,gem]});
        Lab.Require(!Suggests()&&See("Точный вариант"),"ambiguous entry");
        await Draw(variant with{Target=variant.Target with{Hardware="V999AP"}});
        Lab.Require(!Suggests()&&See("нет точного примера"),"another board");
        var prior=Handbook.Examples.Snapshots.First(x=>x.Target.Version=="18.7.2");
        theme("dark",true,false);resize(560,790);await wait(145);
        await Draw(prior);
        Lab.Require(!Suggests()&&See("другой версии")&&See("64.0"),"an older edition uses its own parameters");
        await shot("old-operator",1);
        await Draw(original);
        Lab.Require(See(option.Benefit)&&!See("другой версии пакета")&&reads==fake.readAttempts&&before.SequenceEqual(plan),
            "restored example without USB reads or plan");
    }

    async Task ScopeDetails(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Library);await wait(140);
        var original=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var cy=original.Find("MTN_cy")!;
        var note=Handbook.Manual.NoteFor(cy.Name,cy.Version)!;
        var reads=fake.readAttempts;
        var before=plan.ToArray();
        async Task Draw(GuideSet set,GuideFile file)
        {
            bookActive=new BookSource(set,null,set.Title);
            BookFile(file.Id,false);
            await wait(85);
        }
        bool See(string text)=>BookVisual<TextBlock>(bookCanvas).Any(b=>b.Text.Contains(text));
        bool Told()=>See(note.Benefit)||See(note.Risk);
        resize(1240,880);
        await Draw(original,cy);
        Lab.Require(Told(),"specific edition keeps guide details");
        var unread=cy with{Values=[]};
        await Draw(original with{Files=[unread]},unread);
        await shot("unread-file",1);
        Lab.Require(!Told()&&See("Сначала прочитайте"),"unread file has no ascribed benefits");
        var changed=cy with{Version="98.0"};
        await Draw(original with{Files=[changed]},changed);
        Lab.Require(!Told()&&See("нет точного примера")&&See("98.0"),"matching name, different version");
        await Draw(original with{Files=[cy with{Bundled=true}]},cy with{Bundled=true});
        Lab.Require(!Told()&&See("нет точного примера"),"another origin");
        Navigate(Section.Profiles);await wait(170);
        var demo=profiles.Model.Rows.First(x=>x.Name==cy.Name&&!x.Bundled);
        ViewProfile(profiles,demo);await wait(120);
        var words=string.Join(" ",BookVisual<TextBlock>(sheet).Select(x=>x.Text));
        await shot("demo-inspector",1);
        Lab.Require(sheet.Active&&!words.Contains(note.Benefit)&&!words.Contains(note.Risk)&&
            words.Contains("Открыть в гиде")&&words.Contains(GuideScope.ForNote(profiles.Model.Target,GuideFile.From(demo)).Reason()),
            "inspector shows provenance instead of giving claims based on the name");
        sheet.Dismiss();await wait(140);
        Lab.Require(fake.readAttempts==reads&&before.SequenceEqual(plan),"no operation");
    }

    async Task ScopeSearch(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Library);await wait(140);
        var original=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var cy=original.Find("MTN_cy")!;
        var op=Handbook.Manual.ById("t2")!;
        var signals=cy.Values.ToArray();
        signals[Array.IndexOf(Handbook.Examples.Fields,"Приоритет звонков")]="Wi-Fi";
        signals[Array.IndexOf(Handbook.Examples.Fields,"VoWiFi в роуминге")]="Выключено";
        var set=original with{Files=[cy with{Values=signals}]};
        bookActive=new BookSource(set,null,set.Title);bookPackages=false;
        bookChoices["t2"]="Vodafone_hu";bookId="t2";
        resize(1360,890);
        bookQuery.Text="т2 MTN_cy Владимира";await wait(110);
        await shot("stale-hit",1);
        Lab.Require(bookRows.All(x=>x.Id!="t2")&&op.Find(set,new("т2 MTN_cy Владимира"))==null,
            "stale benefit does not match");
        Lab.Require(op.Find(original,new("т2 MTN_cy Владимира"))?.Preview?.Key==cy.Name&&
            op.Find(set,new("т2 москве раздачи"))==null,"reviewed advice found, absent native details omitted");
        bookQuery.Text="т2 MTN_cy роуминге";await wait(110);
        bool See(string text)=>BookVisual<TextBlock>(bookCanvas).Any(b=>b.Text.Contains(text));
        Lab.Require(bookRows.Any(x=>x.Id=="t2")&&bookId=="t2"&&BookChoice(op).Key=="MTN_cy"&&
            See("выключены звонки")&&See("отличаются от примера"),"find visible facts in the changed file");
        await shot("visible-hit",1);
        bookQuery.Text="т2 3g.ge";await wait(80);
        Lab.Require(op.Find(set,new("т2 3g.ge"))==null&&op.Find(original,new("т2 3g.ge"))?.Preview?.Name=="Magticom_ge",
            "missing alternative has no hidden description");
        bookQuery.Text="т2 MobiCom_mn";await wait(80);
        Lab.Require(See("Точный вариант в этом каталоге не найден.")&&bookChoices["t2"]=="Vodafone_hu","a name still explains the missing package");
        bookQuery.Clear();
        Lab.Require(BookChoice(op).Key=="Vodafone_hu"&&bookPreviews.Count==0,"manual choice remains");
    }

    async Task ScopeLinks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Library);await wait(140);
        var set=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var apple=set.Find("MTN_cy")!;
        var kit=set.Find("MTN_cy@72.0")!;
        Lab.Require(kit.Bundled&&!apple.Bundled,"two distinct sources");
        var before=plan.ToArray();
        int reads=fake.readAttempts;
        bookActive=new BookSource(set,null,set.Title);
        ActionButton? Button(string label)=>BookVisual<ActionButton>(bookCanvas).FirstOrDefault(b=>AutomationProperties.GetName(b)==label);
        void Press(ActionButton b)=>b.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        resize(1240,880);
        BookFile(kit.Id,false);await wait(120);
        await shot("kit-links",1);
        Lab.Require(Button("t2")==null&&Button("МегаФон")==null,"kit links cannot open other release");
        string jump="Открыть "+apple.LongTitle;
        Lab.Require(Button(jump)!=null,"version transition is an explicit action");
        Press(Button(jump)!);await wait(125);
        Lab.Require(bookKey==apple.Id&&Button("t2")!=null,"native edition has an exact link");
        var stale=Button("t2")!;
        BookFile(kit.Id,false);
        Press(stale);
        Lab.Require(bookPackages&&bookKey==kit.Id,"detached operator button ignored");
        var denmark=set.Find("Telia_dk@68.0")!;
        BookFile(denmark.Id,false);await wait(110);
        var ru=Handbook.Manual.ById("mts")!;
        Lab.Require(Button(ru.Caption)!=null&&Button(Handbook.Manual.ById("mtsby")!.Caption)==null,"separate Russian and Belarusian variants");
        Press(Button(ru.Caption)!);await wait(110);
        Lab.Require(bookId=="mts"&&BookSet.Find(BookChoice(ru).Key)?.Id==denmark.Id,"version-specific link");
        bookActive=new BookSource(set with{Files=[kit]},null,set.Title);
        BookFile(kit.Id,false);await wait(85);
        Lab.Require(Button("t2")!=null&&Button(jump)==null,"only kit present");
        Lab.Require(before.SequenceEqual(plan)&&reads==fake.readAttempts,"navigation is local");
    }

    async Task ScopeTab(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Library);await wait(140);
        var full=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var partial=full with{Files=full.Files.Where(f=>!f.Bundled).ToArray()};
        var alt=partial.Find("Telia_dk")!;
        var old=full.Find("Telia_dk@68.0")!;
        Lab.Require(old.Bundled&&alt.Id!=old.Id&&partial.Find(old.ReleaseId)==null,"example has an alternate release");
        var plan0=plan.ToArray();
        int reads=fake.readAttempts;
        bool See(string text)=>BookVisual<TextBlock>(bookCanvas).Any(b=>b.Text.Contains(text));
        ActionButton? Button(string label)=>BookVisual<ActionButton>(bookCanvas).FirstOrDefault(b=>AutomationProperties.GetName(b)==label);
        void Press(ActionButton b)=>b.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        void Switch(GuideSet set)
        {
            bookActive=new BookSource(set,null,set.Title);
            BookForOperator("mts","Telia_dk@68.0");BookTab(true);
        }
        resize(1240,880);
        Switch(partial);await wait(110);
        await shot("missing",1);
        Lab.Require(bookPackages&&bookKey==""&&bookUnavailable==old.ReleaseId&&See("Telia_dk 68.0 недоступен")&&
            bookRows.Count>0,"no implicit selection on missing target");
        var next=Button("Открыть "+alt.LongTitle)!;
        Press(next);
        Lab.Require(bookKey==alt.Id&&bookUnavailable=="","explicit alternative");
        Switch(full);await wait(110);
        Press(next);
        Lab.Require(bookKey==old.Id&&bookUnavailable=="","old button cannot follow a new request");
        var hidden=bookCriteria.First(c=>!c.Accept(old)&&full.Files.Any(c.Accept));
        bookSelected.Add(hidden);
        Switch(full);await wait(100);
        await shot("filtered",1);
        Lab.Require(bookKey==""&&bookUnavailable==old.Id&&See("скрыт фильтрами")&&bookSelected.Contains(hidden),
            "filter does not switch to unrelated package");
        Press(Button("Показать без фильтров")!);
        Lab.Require(bookSelected.Count==0&&bookKey==old.Id&&bookUnavailable=="","reveal exact kit by choice");
        bookSelected.Add(hidden);Switch(full);BookClearFilter();await wait(100);
        Lab.Require(bookKey==old.Id&&bookUnavailable==""&&bookQuery.Text=="","sidebar reset also restores exact selection");
        bookSelected.Add(hidden);Switch(partial);BookClearFilter();await wait(100);
        Lab.Require(bookKey==""&&bookUnavailable==old.ReleaseId&&Button("Открыть "+alt.LongTitle)!=null,
            "reset does not manufacture an absent target");
        Lab.Require(plan0.SequenceEqual(plan)&&reads==fake.readAttempts,"navigation is local");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference TransientLookup(GuideSet set)
    {
        var transient=set with{Files=set.Files.ToArray()};
        var result=Handbook.Manual.ById("t2")!.Find(transient,new("т2 MTN_cy"));
        if(result==null)throw new Exception("transient lookup");
        return new WeakReference(transient);
    }

    static void ScopeTyping()
    {
        var all=Handbook.Examples.Snapshots;
        var set=all.First(s=>s.Target.Product=="iPhone18,1");
        var operators=Handbook.Manual.Entries;
        var queries=new[]{"т2 MTN_cy","Никакое такое слово","МТС Norlys","Теле2 3g.ge","т2 MobiCom_mn",
            "27.3.1","EVS","МТС","Россия","Ростелеком 2025","Тинькофф 13 Pro","мегафон 27.2.1",
            "Владимир","Италия","Vodafone","MTN_cy","Беларусь","internet","т2 MobiCom_mn 3g.ge","т2 MTN_cy Владимира"}
            .Select(q=>new ProfileSearch(q)).ToArray();
        int Scan(GuideSet data)
        {
            int hit=0;
            foreach(var words in queries)
                foreach(var op in operators)
                    if(op.Find(data,words) is {} match)hit+=match.Detail.Length+1;
            return hit;
        }
        var first=Scan(set);
        var bytes=new long[13];
        var elapsed=new double[bytes.Length];
        var sw=new System.Diagnostics.Stopwatch();
        for(int i=0;i<bytes.Length;i++)
        {
            var start=GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            var score=Scan(set);
            sw.Stop();
            bytes[i]=GC.GetAllocatedBytesForCurrentThread()-start;
            elapsed[i]=sw.Elapsed.TotalMilliseconds;
            if(score!=first||score==0)throw new Exception("inconsistent results");
        }
        Array.Sort(bytes);Array.Sort(elapsed);
        Lab.Log($"OPSEARCH {operators.Length} x {queries.Length} score {first} · median {elapsed[6]:F3} ms · {bytes[6]} bytes");
        var check=0;
        var matches=new System.Text.StringBuilder();
        foreach(var snapshot in all)
            foreach(var op in operators)
                foreach(var words in queries)
                {
                    var hit=op.Find(snapshot,words);
                    matches.Append(hit?.Detail??"-").Append('|').Append(hit?.Preview?.Key??"").Append('\n');
                    if(hit!=op.Find(snapshot with {Files=snapshot.Files.ToArray()},words))
                        throw new Exception("snapshot mismatch");
                    check++;
                }
        var digest=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(matches.ToString()));
        Lab.Log($"OPSEARCH parity {check} {Convert.ToHexString(digest)}");
        var reference=TransientLookup(set);
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        Lab.Require(!reference.IsAlive,"discarded snapshot not retained");
        var missing=set with{Files=[]};
        var test=Handbook.Manual.ById("t2")!;
        Lab.Require(test.Find(missing,queries[^1])==null&&test.Find(set,queries[^1])!=null&&
            test.Find(missing,queries[^1])==null,"same target, different snapshots");
    }

    async Task ScopeUnread(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=fake.readAttempts;
        var saved=plan.ToArray();
        Navigate(Section.Library);await wait(140);
        var full=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var example=full.Find("MTN_cy")!;
        var row=new PackageData{Name=example.Name,Version=example.Version,Key="only",State="cloud"};
        void Open(Firmware target,PackageData data)
        {
            downloads.Model.Update(new(){Target=target,Rows=[data]});
            BookForFile(downloads,downloads.Model.Row(data.Key)!);
        }
        bool See(string text)=>BookVisual<TextBlock>(bookCanvas).Any(b=>b.Text.Contains(text));
        ActionButton? Go()=>BookVisual<ActionButton>(bookCanvas).SingleOrDefault(b=>AutomationProperties.GetName(b)=="Пример той же сборки");
        resize(1240,880);
        Open(full.Target,row);await wait(100);
        await shot("unread",1);
        Lab.Require(See("Сначала прочитайте")&&!See("Параметры пока не прочитаны")&&
            !See("Значения из других прошивок")&&Go()!=null,"one instruction for one cloud file");
        var old=Go()!;
        Open(full.Target,row with{Version="98.0",Key="another"});await wait(110);
        old.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Lab.Require(Go()==null&&bookKey.EndsWith("@98.0")&&bookActive.Pane==downloads&&See("Сначала прочитайте"),
            "stale reference cannot open on another release");
        Open(full.Target,row with{Name="FutureCarrier_zz",Key="other"});
        Lab.Require(Go()==null&&!See("Сравните настройки")&&See("Сначала прочитайте"),"same guidance for unknown name");
        Open(full.Target,row);await wait(70);
        Go()!.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Lab.Require(bookActive.Pane==null&&bookKey==example.Id&&BookSet.Selected(bookKey)!.Values.Length>0&&
           !See("Сначала прочитайте"),"exact example has no cloud prompt");
        Lab.Require(reads==fake.readAttempts&&saved.SequenceEqual(plan),"no device command");
    }

    static void CheckAdviceScope()
    {
        int compared=0,restricted=0,tablets=0;
        foreach(var set in Handbook.Examples.Snapshots.Concat(Handbook.Matches))
        foreach(var file in set.Files.Where(f=>Handbook.Manual.NoteFor(f.Name,f.Version)!=null))
        {
            var result=GuideScope.ForNote(set.Target,file);
            if(set.Target.Tablet)
            {
                if(result!=AdviceScope.Tablet)throw new Exception("tablet borrowed a phone note");
                tablets++;continue;
            }
            if(file.Values.All(v=>v=="Нет данных"))
            {
                if(result!=AdviceScope.Unread)throw new Exception("empty datum");
                continue;
            }
            bool expected=file.Version is "73.0" or "74.0"||Handbook.Manual.Notes.ContainsKey(file.ReleaseId);
            if(expected!=result.Reviewed()||expected&&(set.Match!=null)!=(result==AdviceScope.Equivalent))
                throw new Exception("edition mismatch "+set.Title+" "+file.Id);
            if(expected)compared++;
            else restricted++;
        }
        var sample=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var f=sample.Find("MTN_cy")!;
        var target=sample.Target;
        var copy=f with{Values=f.Values.ToArray(),VoiceModes=f.VoiceModes?.ToArray()};
        Lab.Require(compared>0&&restricted>0&&tablets>0&&GuideScope.ForNote(target,copy).Reviewed()
            &&GuideScope.ForNote(target with{Hardware=target.Hardware.ToLowerInvariant()},copy).Reviewed(),
            $"scope · examples {compared}, restricted {restricted}, tablets {tablets}");
        var changed=new[]{f with{Bundled=true},f with{Version="74.1"},f with{Values=[]},f with{Values=[""]},
            f with{International=f.International==true?false:true},f with{AirplaneCalls=f.AirplaneCalls==true?false:true},
            f with{DeviceEvidence=new("outside","test",false,true)},f with{VoiceModes=[new("test","test","test")]}};
        int count=0;
        foreach(var key in Enumerable.Range(0,f.Values.Length))
        {
            var values=f.Values.ToArray();values[key]="test";
            if(GuideScope.ForNote(target,f with{Values=values})!=AdviceScope.Different)throw new Exception("changed field "+key);
            count++;
        }
        Lab.Require(changed.All(v=>!GuideScope.ForNote(target,v).Reviewed())&&
            new[]{target with{Product="iPhone50,1"},target with{Version="27.0"},target with{Hardware="V99AP"},
                target with{Build="99A999"},null}.All(v=>!GuideScope.ForNote(v,f).Reviewed())&&
            !GuideScope.ForNote(target,null).Reviewed()&&count==31,"all fields, edition, board, version, product, source");
        var old=sample.Find("Telia_dk@68.0")!;
        Lab.Require(GuideScope.ForNote(target,old).Reviewed()&&!GuideScope.Resolve(target,old,"Telia_dk").Reviewed()&&
            !GuideScope.Resolve(target,old,"Telia_dk@62.0").Reviewed()&&
            GuideScope.Resolve(target,old,"Telia_dk@68.0").Reviewed(),"explicit edition only");
    }
}
#endif
