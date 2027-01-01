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
        Lab.Require(!Suggests()&&See("Вариант недоступен в этом каталоге")&&
            BookView.Find(gem.Name)==null&&ReferenceEquals(BookChoice(op),noBookChoice)&&
            !op.CatalogChoices(BookView).Any(c=>c.Name==gem.Name),"ambiguous entry has no recommendation or action");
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
        var kit=original.Selected("MTN_cy@72.0@kit")!;
        var set=original with{Files=[cy with{Values=signals},kit]};
        var prior=plan.ToArray();
        int reads=fake.readAttempts;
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
        Lab.Require(op.Find(BookView,new("т2 MobiCom_mn"))==null&&bookRows.All(x=>x.Id!="t2")&&
            !bookPreviews.ContainsKey("t2")&&bookChoices["t2"]=="Vodafone_hu","missing package never becomes a preview");
        bookQuery.Clear();
        Lab.Require(ReferenceEquals(BookChoice(op),noBookChoice)&&bookPreviews.Count==0&&
            bookChoices["t2"]=="Vodafone_hu"&&BookView.Selected(kit.Id)==null&&BookView.Files.Length==1,
            "a missing manual choice remains stored without falling back to a kit or another profile");
        bookActive=new BookSource(original,null,original.Title);
        bookId=op.Id;BookList(false);BookDraw(false);
        Lab.Require(BookChoice(op).Key=="Vodafone_hu"&&bookPreviews.Count==0&&
            BookView.Find("Vodafone_hu") is {Bundled:false}&&reads==fake.readAttempts&&prior.SequenceEqual(plan),
            "restoring the catalog restores the exact manual choice without device changes");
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
        Lab.Require(bookPackages&&bookKits&&ReferenceEquals(BookView.Selected(bookKey),kit)&&
            BookView.Files.All(f=>f.Bundled)&&Button("t2")==null&&Button("МегаФон")==null,
            "kit links cannot open another release implicitly");
        string jump="Открыть "+apple.LongTitle;
        Lab.Require(Button(jump)!=null,"version transition is an explicit action");
        Press(Button(jump)!);await wait(125);
        Lab.Require(!bookKits&&bookKey==apple.Id&&ReferenceEquals(BookView.Selected(bookKey),apple)&&
            BookView.Files.All(f=>!f.Bundled)&&Button("t2")!=null,"explicit Apple transition has an exact link");
        var stale=Button("t2")!;
        BookFile(kit.Id,false);
        Press(stale);
        Lab.Require(bookPackages&&bookKey==kit.Id,"detached operator button ignored");
        var denmark=set.Find("Telia_dk@68.0")!;
        BookFile(denmark.Id,false);await wait(110);
        var ru=Handbook.Manual.ById("mts")!;
        var by=Handbook.Manual.ById("mtsby")!;
        var appleDk=set.ByOrigin(false).Find("Telia_dk")!;
        Lab.Require(bookKits&&ReferenceEquals(BookView.Selected(bookKey),denmark)&&
            Button(ru.Caption)==null&&Button(by.Caption)==null&&Button("Открыть "+appleDk.LongTitle)!=null,
            "kit link does not route to a different edition through either operator");
        Press(Button("Открыть "+appleDk.LongTitle)!);await wait(110);
        Lab.Require(!bookKits&&ReferenceEquals(BookView.Selected(bookKey),appleDk)&&
            Button(ru.Caption)==null&&Button(by.Caption)!=null,"only the matching Belarusian operator links to this Apple edition");
        Press(Button(by.Caption)!);await wait(110);
        Lab.Require(bookId==by.Id&&!bookPackages&&!bookKits&&ReferenceEquals(BookView.Find(BookChoice(by).Key),appleDk),
            "returning to the operator preserves the exact catalog edition");
        bookActive=new BookSource(set with{Files=[kit]},null,set.Title);
        BookFile(kit.Id,false);await wait(85);
        Lab.Require(bookKits&&bookKey==kit.Id&&BookView.Files.Length==1&&BookOrigin(false).Files.Length==0&&
            Button("t2")==null&&Button(jump)==null,"a kit-only source cannot manufacture an Apple action");
        Press(bookAppleTab);await wait(75);
        Lab.Require(!bookKits&&bookKey==""&&bookRows.Count==0&&BookView.Files.Length==0&&bookKitTab.IsEnabled,
            "empty catalog remains empty while explicit access to the kit stays available");
        Press(bookKitTab);await wait(75);
        Lab.Require(bookKits&&bookRows.Count==1&&bookKey==kit.Id&&ReferenceEquals(BookView.Selected(bookKey),kit),
            "kit-only package is recoverable through the included tab");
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
        const string included="Открыть в комплекте";
        Switch(partial);await wait(110);
        await shot("missing",1);
        Lab.Require(bookPackages&&!bookKits&&bookKey==""&&bookUnavailable==old.ReleaseId&&
            See("Telia_dk 68.0 недоступен")&&bookRows.Count>0&&Button(included)==null,
            "no implicit selection or invented kit link on a missing target");
        var next=Button("Открыть "+alt.LongTitle)!;
        Press(next);
        Lab.Require(bookKey==alt.Id&&bookUnavailable==""&&!bookKits&&ReferenceEquals(BookView.Selected(alt.Id),alt),
            "explicit alternative comes from the Apple catalog");
        Switch(full);await wait(110);
        Press(next);
        Lab.Require(bookKey==""&&bookUnavailable==old.ReleaseId&&!bookKits&&
            Button(included)!=null&&Button("Открыть "+alt.LongTitle)!=null&&BookView.Selected(old.Id)==null,
            "stale button is ignored and both exact destinations require an explicit action");
        var openKit=Button(included)!;
        Press(openKit);await wait(90);
        Lab.Require(bookKits&&bookKey==old.Id&&bookUnavailable==""&&ReferenceEquals(BookView.Selected(bookKey),old)&&
            BookView.Selected(alt.Id)==null&&bookQuery.Text==old.Name,"explicit link reveals the exact kit version");

        // Hide the exact Apple package before entering Profiles. Neither
        // a different Apple row nor the included name is a fallback.
        var hidden=bookCriteria.First(c=>!c.Accept(alt)&&!c.Accept(old)&&partial.Files.Any(c.Accept));
        void HiddenApple()
        {
            BookForOperator("mtsby",alt.Name);
            bookSelected.Add(hidden);
            BookTab(true);
        }
        HiddenApple();await wait(100);
        await shot("filtered",1);
        Lab.Require(!bookKits&&bookKey==""&&bookUnavailable==alt.Id&&See("скрыт фильтрами")&&
            bookSelected.SetEquals(new[]{hidden})&&Button(included)==null&&bookRows.Count>0,
            "filter does not switch to a different edition in either source");
        Press(Button("Показать без фильтров")!);
        Lab.Require(bookSelected.Count==0&&bookKey==alt.Id&&bookUnavailable==""&&!bookKits&&
            ReferenceEquals(BookView.Selected(bookKey),alt),"explicit reveal opens the exact catalog package");
        HiddenApple();BookClearFilter();await wait(100);
        Lab.Require(bookKey==alt.Id&&bookUnavailable==""&&bookQuery.Text==""&&!bookKits,
            "sidebar reset also restores the exact filtered selection");

        bookSelected.Add(hidden);Switch(full);await wait(75);
        Lab.Require(!bookKits&&bookKey==""&&bookUnavailable==old.ReleaseId&&bookSelected.Contains(hidden)&&
            Button(included)!=null,"an Apple filter cannot make an included row part of the catalog");
        Press(Button(included)!);await wait(75);
        Lab.Require(bookKits&&bookSelected.Count==0&&bookKey==old.Id&&ReferenceEquals(BookView.Selected(bookKey),old),
            "changing source explicitly clears the other source's filter");
        Switch(partial);bookSelected.Add(hidden);BookClearFilter();await wait(100);
        Press(openKit);
        Lab.Require(bookKey==""&&!bookKits&&bookUnavailable==old.ReleaseId&&Button(included)==null&&
            Button("Открыть "+alt.LongTitle)!=null,"neither a reset nor a stale kit link revives an absent target");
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
