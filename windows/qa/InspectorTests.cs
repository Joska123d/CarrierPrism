#if QA
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void FileAlerts()
    {
        var feed=connected!;
        var json=JsonFormat.Options;
        var saved=feed.Rows.First(x=>x.State=="saved"&&x.Eligible);
        const string choice="Проверьте звонки",one="Нет флага правки",two="Регистрацию нужно проверить";
        var sample=saved with{Recommended=["kOne"],Notes=new(){{"kOne","★ "+choice},{"kTwo",""}}};
        PackageData Wire(string field)
        {
            var raw=JsonSerializer.SerializeToNode(sample,json)!;
            raw["fileNotes"]=JsonSerializer.SerializeToNode(new Dictionary<string,string>{{"kOne",field},{"kTwo",two}});
            return raw.Deserialize<PackageData>(json)!;
        }
        bool Check(ProfileRow r,string? a,string? b,bool selected)
        {
            r.ForSlot("kOne",feed.Lines["kOne"],null,false);
            bool good=r.Recommended==selected&&r.Explanation==(a==null?choice:choice+" · "+a);
            r.ForSlot("kTwo",feed.Lines["kTwo"],null,false);
            good&=!r.Recommended&&r.Explanation==(b??"");
            r.ForSlot("kTwo",null,null,false);
            return good&&!r.Recommended&&r.Explanation=="";
        }
        var data=Wire(one);
        int checks=0,errors=0;
        void Result(string label,bool ok)
        {
            if(!ok){Lab.Log("stale note "+label);errors++;}
            checks++;
        }
        var entry=new ProfileRow(data);
        Result("initial",Check(entry,one,two,true));
        Result("confirmation",!data.SameEntry(Wire("Другое предупреждение"))&&data.SameEntry(Wire(one)));
        entry.Replace(sample,true);
        Result("same file",Check(entry,one,two,true));
        foreach(var next in new[]{
            sample.Rejected(),
            sample with{State="cloud",Features=[]},
            sample with{State="cloud",PreviewFacts=true},
            sample with{Features=new(){{"Режим модема","Другой APN"}}},
            sample with{BeelineIncomingRisk=sample.BeelineIncomingRisk!=true},
            sample with{AirplaneCalls=sample.AirplaneCalls!=true}})
        {
            entry.Replace(data);entry.Replace(next,true);
            Result("reset "+next.State,Check(entry,null,null,next.State!="error"));
            entry.Replace(sample,true);
            Result("no revival",Check(entry,null,null,true));
            entry.Replace(Wire(two));
            Result("reread",Check(entry,two,two,true));
        }
        Result("explicit rejection",Check(new ProfileRow(data.Rejected()),null,null,false));
        Lab.Log("alert checks "+checks+" errors "+errors);
        Lab.Require(checks==22&&errors==0,"file notices revoked, stable line advice and plan freshness");
    }

    async Task IncomingRisk(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var feed=connected!;
        Navigate(Section.Profiles);
        profiles.Filter(ProfileFilter.All);
        var sample=feed.Rows.First(x=>x.State=="cloud"&&!x.Recommended.Any());
        var options=JsonFormat.Options;
        PackageData Wire(PackageData data,bool? flag)
        {
            var raw=JsonSerializer.SerializeToNode(data,options)!;
            raw["beelineIncomingRisk"]=flag;
            return raw.Deserialize<PackageData>(options)!;
        }
        bool Alert(string text)=>text.Contains("о пропущенных входящих")||text.Contains("пропадали входящие");
        string[] Read()=>BookVisual<TextBlock>(sheet).Where(x=>x.IsVisible&&Alert(x.Text)).Select(x=>x.Text).ToArray();
        int tests=0,errors=0;
        foreach(var (width,dark) in new[]{(485,true),(1310,false)})
        {
            resize(width,width<500?559:836);theme(dark?"dark":"light",false,false);
            foreach(var (name,signal,preview,expected) in new (string,bool?,bool,bool)[]{
                ("Entel_pe",true,false,true),("SingTel_sg",true,true,true),
                ("Inland_LTE_US",true,false,true),("Algar_br",null,false,true),
                ("Ufone_pk",false,false,true),("MobiCom_mn",true,false,true),
                ("MobiCom_mn",false,false,false),("Entel_pe",null,false,false)})
            {
                var test=Wire(sample with{Key="measure-"+name,Name=name,State=preview?"cloud":"saved",PreviewFacts=preview,
                    Compatibility="точные настройки V53",Notes=new(),Features=new(){{"VoLTE","Включено"}}},signal);
                var data=feed with{Lines=new(feed.Lines){
                    ["kOne"]=feed.Lines["kOne"] with{Mcc="250",Mnc="99",Operator="Билайн"},
                    ["kTwo"]=feed.Lines["kTwo"] with{Mcc="250",Mnc="20",Operator="T2"}},
                    Rows=feed.Rows.Select(x=>x.Key==sample.Key?test:x).ToArray()};
                connected=data;ChooseSim("kOne");AcceptProfiles(data);
                var item=profiles.Model.Row(test.Key)!;
                profiles.Select(item);await wait(105);
                bool Compact(bool present)=>!attachedDetails||
                    BookVisual<TextBlock>(inspectorBody).Count(x=>Alert(x.Text))==(present?1:0);
                bool match=Compact(expected);
                ViewProfile(profiles,item);await wait(106);
                match&=sheet.Active&&Read().Length==(expected?1:0);
                if(name=="Entel_pe"&&signal==true)await shot("risk-"+width,1);
                sheet.Dismiss();await wait(96);
                ChooseSim("kTwo");await wait(72);
                match&=Compact(false);
                ViewProfile(profiles,item);await wait(110);
                match&=sheet.Active&&Read().Length==0;
                sheet.Dismiss();await wait(76);
                if(signal==true)
                {
                    var clean=Wire(test,false);
                    match&=!test.SameEntry(clean)&&item.Replace(clean,merge:true)&&item.Data.SameDetails(clean);
                    match&=item.Replace(test,merge:true)&&item.Data.SameDetails(test);
                    match&=test.Rejected().SameDetails(clean.Rejected())&&!test.Rejected().SameDetails(test);
                }
                if(!match){errors++;Lab.Log("incoming mismatch "+name+" "+width+" "+signal);}
                tests++;
            }
        }
        Lab.Log("incoming pairs "+tests+" errors "+errors);
        Lab.Require(tests==16&&errors==0,"incoming notice follows line, file, preview and invalidation");
    }

    async Task DetailFreshness(Func<int,Task> wait)
    {
        Navigate(Section.Profiles);
        var saved=connected!;
        var chosen=profiles.Model.Rows.First(x=>x.Name=="Ufone_pk"&&x.Data.Source=="apple");
        profiles.Reset();
        profiles.Select(chosen);
        await wait(240);
        Lab.Require(attachedDetails&&profiles.Selected==chosen,"selected detail attached");
        var entry=chosen.Data;
        var target=profiles.Model.Target!;
        var reference=Handbook.Reference(target);
        string id=GuideFile.Selection(chosen);
        const string normal="Гид по профилям",preview="Пакет ещё не сохранён";
        const string lookup="Сверьте название и версию в гиде",download="Скачайте этот пакет";
        const string history="о пропущенных входящих",observed="пропадали входящие";
        const string firstHost="first.invalid",secondHost="second.invalid";
        bool Shows(string text)=>BookVisual<TextBlock>(inspectorBody).Any(t=>t.Text.Contains(text));
        ActionButton[] Links(string label)=>BookVisual<ActionButton>(inspectorBody)
            .Where(b=>AutomationProperties.GetName(b)==label).ToArray();
        void Press(ActionButton button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
        void SetOperator(string title,string mnc)
        {
            connected=saved with{Lines=new(saved.Lines){[slot]=saved.Lines[slot] with{Operator=title,Mcc="250",Mnc=mnc}}};
            RenderDetail();
        }
        void Replace(PackageData data,bool merge=false){chosen.Replace(data,merge);RenderDetail();}
        bool Unread(ProfileRow row)
        {
            var live=GuideFile.From(row);
            return !row.Available&&!row.Queued&&!row.Preview&&!row.CanCompare&&
                !live.Preview&&live.Values.Length==0&&live.DeviceEvidence==null&&
                live.FieldBasis==null&&live.SystemBasis==null&&live.AirplaneCalls==null&&
                !Shows(preview)&&!Shows(Handbook.Server)&&!Shows("В авиарежиме профиль разрешает");
        }
        bool HasReference()=>Links(BeforeDownload) is [{IsEnabled:true}]&&Links(normal).Length==0&&
            Shows(lookup)&&!Shows(download)&&!Shows("сохранится один пакет");
        bool fixtureChanged=false;
        var originalPlan=plan.ToArray();
        try
        {
            // Simulate an already queued click before the text-input timer fires.
            // Neither the old row nor the first result is a valid new target.
            ActionButton SideHeart()=>BookVisual<ActionButton>(detailHeader).Single();
            var hiddenHeart=SideHeart();
            var hiddenDetails=Links("Все сведения").Single();
            bool wasStar=chosen.Favorite;
            profiles.QueryBox.Text="=MTN_cy";
            Press(hiddenHeart);
            Lab.Require(chosen.Favorite==wasStar&&profiles.Selected!=chosen&&profiles.Model.Search=="=MTN_cy"&&
                profiles.Selected?.Data.Source=="apple","delayed heart cannot edit a filtered-out favorite or retarget another profile");
            Press(hiddenDetails);
            Lab.Require(!sheet.Active&&profiles.Selected!=chosen,"detached information button is inert");
            profiles.Reset();profiles.Select(chosen);RenderDetail();
            Press(hiddenHeart);Press(hiddenDetails);
            Lab.Require(!sheet.Active&&chosen.Favorite==wasStar,"old inspector stays retired on reselecting the same row");
            var pendingDetails=Links("Все сведения").Single();
            profiles.QueryBox.Text="=MTN_cy";
            Press(pendingDetails);
            Lab.Require(!sheet.Active&&profiles.Selected?.Name=="MTN_cy","pending search supersedes the details action");
            profiles.Reset();profiles.Select(chosen);RenderDetail();
            Press(SideHeart());
            Lab.Require(chosen.Favorite!=wasStar,"visible inspector heart works");
            RenderDetail();Press(SideHeart());RenderDetail();
            Lab.Require(chosen.Favorite==wasStar&&profiles.Selected==chosen&&plan.SequenceEqual(originalPlan),
                "visible heart toggles back on its own row without plan changes");

            // Derive the expectation from the fixture and file identity, not from the
            // predicate used by RenderDetail. A different version is tested below.
            Lab.Require(reference?.Selected(id) is {Values.Length:31,Bundled:false} known&&known.Id==id,
                "fixture has an exact, non-kit reference");
            var exact=reference!.Selected(id)!;
            var caseVariant=exact with{Name=exact.Name.ToUpperInvariant()};
            var duplicate=new GuideSet(target,"Test",[exact,caseVariant]);
            Lab.Require(caseVariant.Id!=id&&!OffersReference(target,caseVariant.Id)&&
                !OffersReference(target,id+GuideFile.KitSuffix)&&duplicate.Selected(id)==null,
                "a different case, a kit suffix or indistinguishable references never authorise a match");
            SetOperator("T2","20");
            Lab.Require(!Shows(history)&&!Shows(observed),"no other network warning");
            SetOperator("Билайн","99");
            Lab.Require(Shows(history)&&!Shows(observed),"same slot new operator warning");
            SetOperator("МегаФон","02");
            Lab.Require(!Shows(history)&&!Shows(observed),"old operator warning removed");
            var facts=entry with{State="cloud",PreviewFacts=true,Original=false,
                Features=new(){["Приоритет звонков"]="A",["VoWiFi"]="B"}};
            Replace(facts);
            Lab.Require(chosen.Preview&&chosen.CanCompare&&Shows(preview)&&
                Links(BeforeDownload).Length==0&&Links(normal).Length==1,"catalog preview available");
            var body=inspectorBody.Child;
            Replace(facts with{Features=new(){["VoWiFi"]="B",["Приоритет звонков"]="A"}});
            Lab.Require(ReferenceEquals(body,inspectorBody.Child),"equivalent map preserves focus");
            Replace(facts with{Features=new(){["Приоритет звонков"]="A\nVoWiFi=B"}});
            Lab.Require(!ReferenceEquals(body,inspectorBody.Child),"delimiter value not a map");
            Replace(facts);
            body=inspectorBody.Child;
            Replace(facts with{PreviewFacts=false});
            Lab.Require(!ReferenceEquals(body,inspectorBody.Child)&&Unread(chosen)&&HasReference(),
                "preview revoked, exact reference offered without promoting live facts");

            // A change of operator must rebuild the panel even if the row, target
            // and eligibility for the reference did not change. The old button
            // must not be allowed to navigate on behalf of the replacement.
            var stale=Links(BeforeDownload).Single();
            SetOperator("Билайн","99");
            Lab.Require(Shows(history)&&!Shows(observed)&&HasReference()&&
                !ReferenceEquals(stale,Links(BeforeDownload).Single()),"same row, new operator and new command");
            Press(stale);await wait(90);
            Lab.Require(current==Section.Profiles&&profiles.Selected==chosen&&HasReference()&&
                Unread(chosen)&&Shows(history),"detached reference is inert even on the same row");

            // Keep the network and profile fixed. Exercise changed service settings,
            // then revoke a preview while the former feature map is still present.
            var risky=facts with{BeelineIncomingRisk=true,AirplaneCalls=true,
                Features=new(facts.Features){[Handbook.Server]=firstHost}};
            Replace(risky,true);
            Lab.Require(Shows(observed)&&!Shows(history)&&Shows(firstHost)&&Shows(preview)&&
                Shows("В авиарежиме профиль разрешает")&&Links(BeforeDownload).Length==0,
                "live preview displays its service settings and file warning");
            var revised=risky with{Features=new(risky.Features){[Handbook.Server]=secondHost}};
            Replace(revised,true);
            Lab.Require(Shows(secondHost)&&!Shows(firstHost)&&
                chosen.Index.Contains(ProfileRow.Normalize(secondHost))&&!chosen.Index.Contains(ProfileRow.Normalize(firstHost)),
                "changed server replaces the old one in both panel and search");
            Replace(revised with{PreviewFacts=false},true);
            Lab.Require(Unread(chosen)&&HasReference()&&Shows(history)&&!Shows(observed)&&
                !Shows(firstHost)&&!Shows(secondHost)&&!chosen.Index.Contains(ProfileRow.Normalize(secondHost)),
                "revocation leaves historical advice only and drops the hidden server from search");
            Replace(revised,true);
            Lab.Require(Shows(secondHost)&&chosen.Index.Contains(ProfileRow.Normalize(secondHost)),
                "restoring the preview restores the same server to search");
            Replace(revised with{State="checking",PreviewFacts=false},true);
            Lab.Require(Unread(chosen)&&Shows("Проверяем файлы этого пакета")&&!Shows(download)&&
                !Shows(lookup)&&Links(BeforeDownload).Length==0&&!chosen.Index.Contains(ProfileRow.Normalize(secondHost)),
                "checking is not a download offer or an archive reference");
            Replace(revised,true);
            Replace(entry with{State="cloud",Features=[],Original=false,PreviewFacts=false},true);
            Lab.Require(Unread(chosen)&&HasReference()&&!chosen.Index.Contains(ProfileRow.Normalize(secondHost))&&
                Shows(history)&&!Shows(observed),"cleared cache response resets searchable facts");
            chosen.Replace(revised.Rejected(),true);chosen.ExplainFailure("integrity");RenderDetail();
            Lab.Require(Unread(chosen)&&Shows("Последняя попытка")&&!Shows(observed),
                "failed verification cannot revive the previous preview");
            Replace(facts);
            Lab.Require(Shows(preview)&&!Shows("Последняя попытка")&&Links(BeforeDownload).Length==0,
                "new preview clears the failure message");
            var baseline=inspectorBody.Child;
            long allocated=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<80;i++)RenderDetail();
            Lab.Log("DETAIL steady average "+(GC.GetAllocatedBytesForCurrentThread()-allocated)/80);
            Lab.Require(ReferenceEquals(baseline,inspectorBody.Child),"stable detail preserved");

            Replace(facts with{PreviewFacts=false});
            var direct=Links(BeforeDownload).Single();
            Navigate(Section.Settings);await wait(90);
            Press(direct);await wait(90);
            Lab.Require(current==Section.Settings,"reference on inactive tab stays inert");
            Navigate(Section.Profiles);profiles.Select(chosen);RenderDetail();await wait(125);
            Lab.Require(HasReference(),"exact reference available after return");
            Press(Links(BeforeDownload).Single());await wait(150);
            Lab.Require(current==Section.Library&&bookActive.Pane==null&&!bookActive.Snapshot&&
                BookSet==reference&&BookSet.Target.Same(target)&&bookKey==id&&
                BookSet.Selected(id) is {Values.Length:31,Bundled:false}&&
                profiles.Model.Row(chosen.Key)==chosen&&!chosen.Available&&!chosen.CanCompare&&
                !chosen.Queued&&GuideFile.From(chosen).Values.Length==0&&plan.SequenceEqual(originalPlan),
                "button opens only the requested reference and leaves live row and SIM plan unchanged");
            Navigate(Section.Profiles);await wait(125);

            // Preserve the original row and the inventory counts. Simulate an
            // Apple cloud entry of the same name with a version absent from this
            // known guide. Never mutate the identity behind an existing row key.
            var other=saved.Rows.First(r=>r.Key!=entry.Key&&r.State=="cloud"&&!r.Recommended.Any());
            var missing=new PackageData{Key="detail-absent-version",Name=entry.Name,Version="9000.5",State="cloud"};
            var alternate=saved with{Rows=saved.Rows.Select(x=>x.Key==other.Key?missing:x).ToArray()};
            fixtureChanged=true;
            connected=alternate;AcceptProfiles(alternate);
            var unread=profiles.Model.Row(missing.Key)!;
            profiles.Select(unread);RenderDetail();await wait(130);
            Lab.Require(profiles.Selected==unread&&reference!.Selected(GuideFile.Selection(unread))==null&&
                Unread(unread)&&Shows(download)&&!Shows(lookup)&&
                Links(BeforeDownload).Length==0&&Links(normal) is [{IsEnabled:true}],
                "missing version offers download and regular guide only");
            Press(direct);await wait(90);
            Lab.Require(current==Section.Profiles&&profiles.Selected==unread&&Unread(unread)&&
                Links(BeforeDownload).Length==0&&plan.SequenceEqual(originalPlan),
                "old reference cannot change a different version of the same profile");
        }
        finally
        {
            connected=saved;
            if(current!=Section.Profiles)Navigate(Section.Profiles);
            if(fixtureChanged)AcceptProfiles(saved);
            chosen.Replace(entry);profiles.Select(chosen);RenderDetail();
        }
        Lab.Require(connected==saved&&profiles.Selected==chosen&&chosen.Data==entry&&
            profiles.Model.Row(chosen.Key)==chosen&&plan.SequenceEqual(originalPlan),"original state restored");
    }
}
#endif
