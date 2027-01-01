using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ST=CarrierSelector.SnapshotText;
namespace CarrierSelector;

// Run under the project's isolated desktop lab only. No real device, share,
// credentials, clipboard or installation engine is used.
internal sealed partial class ShellWindow
{
    async Task SnapshotHistoryChecks(string folder,Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                              Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        if(Environment.GetEnvironmentVariable("CS_QA_HOME") is not {Length:>0} owned||
            SnapshotTimeline.Folder!=Path.Combine(owned,"Data")||File.Exists(SnapshotTimeline.PathName)||
            File.Exists(SnapshotStore.Location)||File.Exists(SnapshotTimeline.LegacyCopy))
            throw new InvalidOperationException("Needs a separate empty test folder");
        var dst=Path.Combine(folder,"snap.ndjson");
        if(File.Exists(dst))throw new InvalidOperationException("Duplicate session");
        void RecordResult(string key,bool ok,object evidence)
        {
            File.AppendAllText(dst,JsonSerializer.Serialize(new{key,ok,evidence})+"\n");
            Lab.Require(ok,"history-v2 "+key);
        }
        void Need(bool ok,string key)=>Lab.Require(ok,"history-v2 prerequisite "+key);
        static bool Fail<T>(Action action) where T:Exception
        {
            try{action();return false;}catch(T){return true;}
        }
        Navigate(Section.Recovery);await wait(140);
        int reads=fake.reads;
        var initial=connected!;
        var planCopy=plan.ToArray();
        const string privateMarker="QA-ONLY-PERSONAL-MARKER";
        var when=new DateTimeOffset(2026,12,16,15,21,0,TimeSpan.Zero);
        var before=initial with{ObservedUtc=when};
        var a=before.Lines["kOne"];
        var b=before.Lines["kTwo"];
        CatalogData Read(SimLine? first,SimLine? second,int offset=1)
        {
            var lines=new Dictionary<string,SimLine>();
            if(first!=null)lines.Add("kOne",first);
            if(second!=null)lines.Add("kTwo",second);
            return before with{ObservedUtc=when.AddDays(offset),Lines=lines};
        }
        SnapshotEntry Observe(CatalogData? d)=>SnapshotEntry.Observe(d)??throw new InvalidOperationException("Invalid synthetic reading");
        var sample=Observe(before);
        var after=Read(a with{Version="74.0"},b with{Profile="MobiCom_mn",Version="74.0"}) with
            {Target=initial.Target! with{Version="27.3",Build="24C69"}};
        var changed=Observe(after);
        var stamp=sample.Seen;
        string original=SnapshotStore.Location,history=SnapshotTimeline.PathName,backup=SnapshotTimeline.LegacyCopy;
        Directory.CreateDirectory(SnapshotTimeline.Folder);
        var untouched=SnapshotTimeline.Open();
        RecordResult("empty",untouched.Book.Items.Length==0&&!File.Exists(history)&&!File.Exists(original)&&!File.Exists(backup),
            new{untouched.Bytes,filesCreated=File.Exists(history),sample.Seen.SystemLabel});
        var doc=JsonSerializer.SerializeToUtf8Bytes(stamp);
        var legacy=JsonSerializer.Serialize(stamp);
        File.WriteAllText(original,legacy.Replace("\"Product\":","\"Product\":\"bad\",\"Product\":"));
        var corrupt=File.ReadAllBytes(original);
        var refused=Fail<JsonException>(()=>SnapshotTimeline.Open());
        RecordResult("bad-legacy",refused&&corrupt.SequenceEqual(File.ReadAllBytes(original))&&!File.Exists(backup)&&!File.Exists(history),
            new{refused,unchanged=corrupt.SequenceEqual(File.ReadAllBytes(original)),noHistory=!File.Exists(history)});
        File.WriteAllBytes(original,doc);
        File.WriteAllText(backup,"pre-existing unrelated copy");
        var locked=SnapshotTimeline.Open();
        bool blocked=Fail<InvalidOperationException>(()=>SnapshotTimeline.Commit(locked,j=>j.ClearUnpinned()));
        RecordResult("conflicting-copy",locked.LegacyOnly&&blocked&&!File.Exists(history)&&File.ReadAllText(backup)=="pre-existing unrelated copy"&&
            doc.SequenceEqual(File.ReadAllBytes(original)),new{locked.LegacyOnly,blocked,sourceKept=doc.SequenceEqual(File.ReadAllBytes(original))});
        File.Delete(backup);
        using(var blocker=new FileStream(SnapshotTimeline.LockName,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))
        {
            var concurrent=SnapshotTimeline.Open();
            RecordResult("locked",concurrent.LegacyOnly&&!File.Exists(history)&&!File.Exists(backup)&&concurrent.Book.Items.Single().Seen.SameReading(stamp),
                new{concurrent.LegacyOnly,backup=File.Exists(backup),timeline=File.Exists(history)});
        }
        var controlFile=Path.Combine(SnapshotTimeline.Folder,"ReturnRecord.control");
        File.WriteAllText(controlFile,"control-do-not-change");
        var imported=SnapshotTimeline.Open();var reopened=SnapshotTimeline.Open();
        var entry=imported.Book.Items.Single();
        RecordResult("migration",entry.Pinned&&entry.Id==1&&entry.Seen.SameReading(stamp)&&entry.Seen.Taken==stamp.Taken&&
            File.ReadAllBytes(original).SequenceEqual(doc)&&File.ReadAllBytes(backup).SequenceEqual(doc)&&
            imported.RevisionTag==reopened.RevisionTag&&reopened.Book.Items.Length==1,
            new{entry.Mark,entry.Pinned,imported.Bytes,sameDate=entry.Seen.Taken==stamp.Taken,byteCopy=File.ReadAllBytes(backup).SequenceEqual(doc),
                reopenCount=reopened.Book.Items.Length});
        File.Delete(history); // simulate loss between two independent atomic commits
        var restart=SnapshotTimeline.Open();
        RecordResult("resume",restart.RevisionTag==imported.RevisionTag&&restart.Book.Items.Length==1&&
            File.ReadAllBytes(backup).SequenceEqual(doc),new{restart.Book.Revision,resumed=restart.RevisionTag==imported.RevisionTag,entries=restart.Book.Items.Length});
        var two=SnapshotTimeline.Commit(restart,x=>x.Add(changed));
        bool stale=Fail<SnapshotStore.Changed>(()=>SnapshotTimeline.Commit(reopened,x=>x.Pin(1)));
        RecordResult("stale",stale&&two.RevisionTag==SnapshotTimeline.Open().RevisionTag&&two.Book.Items.Length==2&&two.Book.Items[0].Pinned,
            new{stale,two.Book.Revision,two.Bytes,preserved=two.Book.Items[0].Pinned});
        using(var held=new FileStream(history,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            bool refusedReplace=Fail<IOException>(()=>SnapshotTimeline.Commit(two,x=>x.Pin(1)));
            int parts=Directory.GetFiles(SnapshotTimeline.Folder,"*.part").Length;
            RecordResult("replace-failure",refusedReplace&&parts==0&&SnapshotTimeline.Open().RevisionTag==two.RevisionTag,
                new{refusedReplace,parts,unchanged=SnapshotTimeline.Open().RevisionTag==two.RevisionTag});
        }
        string alias=Path.Combine(SnapshotTimeline.Folder,"history-alias.test");
        Need(CreateHardLinkW(alias,history,IntPtr.Zero),"test alias");
        try
        {
            bool refusedRead=Fail<AdapterFiles.RedirectedPath>(()=>SnapshotTimeline.Open());
            bool refusedWrite=Fail<AdapterFiles.RedirectedPath>(()=>SnapshotTimeline.Commit(two,x=>x.Pin(2)));
            RecordResult("alias",refusedRead&&refusedWrite&&File.ReadAllBytes(alias).SequenceEqual(File.ReadAllBytes(history)),
                new{refusedRead,refusedWrite,unchanged=File.ReadAllBytes(alias).SequenceEqual(File.ReadAllBytes(history))});
        }
        finally{File.Delete(alias);}
        // Simulate a non-cooperating synchronizer changing the existing
        // pathname after Commit has read the revision but before publication.
        byte[] originalBook=File.ReadAllBytes(history);
        byte[] newerBook=JsonSerializer.SerializeToUtf8Bytes(two.Book.Pin(2));
        bool conflict=Fail<SnapshotStore.Changed>(()=>SnapshotTimeline.Commit(two,beforeSave=>{
            var revised=Path.Combine(SnapshotTimeline.Folder,"outside.tmp");
            File.WriteAllBytes(revised,newerBook);
            File.Move(history,history+".previous-test");
            File.Move(revised,history);
            return beforeSave.Remove(2);
        }));
        Need(conflict&&File.ReadAllBytes(history).SequenceEqual(newerBook)&&
             SnapshotTimeline.Open().Book.Items.Single(it=>it.Id==2).Pinned&&
             !Directory.EnumerateFiles(SnapshotTimeline.Folder,"*.part").Any(),
             "outside replacement during commit survives including its pinned reading");
        File.Delete(history+".previous-test");
        File.WriteAllBytes(history,originalBook);
        var protectedOne=SnapshotTimeline.Commit(two,x=>x.Pin(2));
        bool refuseDelete=Fail<InvalidOperationException>(()=>SnapshotTimeline.Commit(protectedOne,x=>x.Remove(2)));
        var third=SnapshotTimeline.Commit(protectedOne,x=>x.Add(sample with{Mark=SnapshotMark.Check}));
        var clear=SnapshotTimeline.Commit(third,x=>x.ClearUnpinned());
        RecordResult("protection",refuseDelete&&clear.Book.Items.Select(x=>x.Id).SequenceEqual([1,2])&&
            File.ReadAllBytes(backup).SequenceEqual(doc)&&File.ReadAllText(controlFile)=="control-do-not-change",
            new{refuseDelete,before=third.Book.Items.Length,retained=clear.Book.Items.Select(x=>x.Id),control=File.ReadAllText(controlFile)});
        var none=SnapshotTimeline.Commit(clear,x=>x.Pin(1));
        none=SnapshotTimeline.Commit(none,x=>x.Pin(2));
        none=SnapshotTimeline.Commit(none,x=>x.ClearUnpinned());
        RecordResult("no-resurrection",none.Book.Items.Length==0&&SnapshotTimeline.Open().Book.Items.Length==0&&File.Exists(original)&&File.Exists(backup),
            new{none.Book.Revision,entries=SnapshotTimeline.Open().Book.Items.Length,sourceKept=File.Exists(original),backupKept=File.Exists(backup)});
        var data=SnapshotBook.Empty();
        for(int i=0;i<SnapshotBook.Limit;i++)data=data.Add(sample with{Pinned=i==0});
        bool full=Fail<InvalidDataException>(()=>data.Add(changed));
        var freed=data.Remove(2).Add(changed);
        RecordResult("limit",full&&freed.Items.Length==48&&freed.Items[0].Pinned&&freed.Items[^1].Id>SnapshotBook.Limit,
            new{full,capacity=data.Items.Length,lastId=freed.Items[^1].Id,freed.Items[0].Pinned});
        var sameProduct=Observe(Read(a,b,7));
        var exact=Observe(before with{Target=after.Target,ObservedUtc=when.AddDays(2)});
        var osdiff=SnapshotDiff.Compare(sample,exact);
        RecordResult("os-only",osdiff.DifferentOS&&osdiff.DifferentBuild&&osdiff.Pairs.All(x=>x.SameProfile)&&
            exact.Seen.SystemLabel=="iOS 27.3 (24C69)"&&sample.Seen.SystemLabel=="iOS 27.2.1 (24B156)",
            new{from=sample.Seen.SystemLabel,to=exact.Seen.SystemLabel,osdiff.DifferentOS,osdiff.DifferentBuild,same=osdiff.Pairs.Count(x=>x.SameProfile)});
        var future=Observe(Read(a,b,5) with{Target=before.Target! with{Version="38.2",Build="35B150b"}});
        var privateBuild=Observe(Read(a,b,6) with{Target=before.Target! with{Version="38.2",Build=privateMarker}});
        RecordResult("new-build",future.Seen.Build=="35B150b"&&!future.Seen.HasReference&&future.Seen.ReferenceSet()==null&&
            privateBuild.Seen.Build==""&&future.Seen.SystemLabel=="iOS 38.2 (35B150b)",new{future.Seen.SystemLabel,future.Seen.HasReference,
            unknownCleared=privateBuild.Seen.Build==""});
        var changedRows=SnapshotDiff.Compare(sample,changed);
        RecordResult("name-version",changedRows.Pairs.Single(x=>x.New!.Slot==1) is {ChangedName:false,ChangedVersion:true}&&
            changedRows.Pairs.Single(x=>x.New!.Slot==2) is {ChangedName:true,ChangedVersion:true},
            changedRows.Pairs.Select(x=>new{x.New!.Slot,x.ChangedName,x.ChangedVersion,display=ST.Change(x,changedRows)}));
        // A USB read, local catalog and history can encode the same version
        // differently. Do not lose the original reading or miss a real change.
        var leftShape=Observe(Read(a,b with{Version="73.0",CatalogIdentifier="com.apple.MegaFon_ru",
            CatalogSource="local",CatalogVersion="73.0"},0)) with{Mark=SnapshotMark.BeforeChange,Plan=1};
        var rightShape=Observe(Read(a,b with{Version="73.00.0",CatalogIdentifier="com.apple.MegaFon_ru",
            CatalogSource="local",CatalogVersion="73.0.0"}));
        var equivalent=SnapshotDiff.Compare(leftShape,rightShape).Pairs.Single(p=>p.Old!.Slot==2);
        Need(equivalent is {SameProfile:true,ChangedVersion:false,CatalogChanged:false,Outside:false}&&
             equivalent.OldContext?.CatalogVersion=="73.0"&&equivalent.NewContext?.CatalogVersion=="73.0.0"&&
             ProfileSnapshot.Compare(leftShape.Seen,rightShape.Seen).Single(x=>x.Before?.Slot==2).Outcome==LineOutcome.Match&&
             !leftShape.Seen.SameReading(rightShape.Seen)&&rightShape.Seen.Lines[1].Version=="73.00.0",
             "trailing zeros are display-only and exact readings survive");
        var realShape=SnapshotDiff.Compare(leftShape,Observe(Read(a,b with{Version="73.00.1",
            CatalogIdentifier="com.apple.MegaFon_ru",CatalogSource="local",CatalogVersion="73.0.1"})));
        Need(realShape.Pairs[0] is {Outside:true,ChangedVersion:true,CatalogChanged:true}&&
             realShape.Pairs[0].Old?.Slot==2,"real patch still triggers outside-plan warning");
        var unplanned=SnapshotDiff.Compare(sample with {Mark=SnapshotMark.BeforeChange,Plan=1},changed);
        var swapped=SnapshotDiff.Compare(sample with {Mark=SnapshotMark.BeforeChange,Plan=1},Observe(Read(b with{Version="74.0"},a)));
        RecordResult("outside",unplanned.Pairs[0] is {Outside:true,Old.Slot:2}&&swapped.Pairs[0] is {Outside:true,Old.Slot:2,New.Slot:1}&&
            swapped.Pairs[1] is {Moved:true,Outside:false}&&changedRows.Pairs.All(x=>!x.Outside),
            swapped.Pairs.Select(x=>new{before=x.Old!.Slot,after=x.New!.Slot,x.Moved,x.Outside,x.Link}));
        var twins=Observe(Read(a,a with{Profile="MTN_cy"},0));
        var moved=Observe(Read(a with{Profile="MTN_cy"},a));
        var no=SnapshotDiff.Compare(twins,moved);
        var yes=SnapshotDiff.Compare(twins,moved,new Dictionary<int,int>{{1,2},{2,1}});
        bool rejected=Fail<ArgumentException>(()=>SnapshotDiff.Compare(twins,moved,new Dictionary<int,int>{{1,1},{2,1}}));
        RecordResult("manual",no.Unpaired&&no.Pairs.Length==4&&no.Pairs.All(x=>!x.Paired)&&yes.Pairs.All(x=>x.Moved&&x.Link==SnapshotLink.Manual&&x.SameProfile)&&rejected,
            new{automatic=no.Pairs.Count(x=>x.Paired),manualMatches=yes.Pairs.Count(x=>x.SameProfile),rejected});
        var noLink=SnapshotDiff.Compare(sample,sameProduct,new Dictionary<int,int>{{1,1}});
        RecordResult("reissue",noLink.Pairs.Count(p=>p.Paired)==1&&noLink.Pairs.Count(p=>!p.Paired)==2&&noLink.Pairs.All(p=>p.Link!=SnapshotLink.Suggested),
            new{pairs=noLink.Pairs.Count(p=>p.Paired),unpaired=noLink.Pairs.Count(p=>!p.Paired),inferred=noLink.Pairs.Count(p=>p.Link==SnapshotLink.Suggested)});
        var gap=Observe(Read(a with{Usable=false,Identified=false},b) with{Handle="",Ready=false});
        var shortDiff=SnapshotDiff.Compare(sample,gap);
        RecordResult("gap",gap.Partial&&gap.Seen.Lines.Single().Slot==2&&shortDiff.Pairs.Any(p=>p.Old?.Slot==1&&p.New==null&&
            !p.ChangedName)&&shortDiff.Pairs.Count(p=>p.SameProfile)==1,new{gap.Partial,visible=gap.Seen.Lines.Single().Slot,advice=ST.Hint(shortDiff)});
        var unknown=Observe(Read(a with{Version="0.0"},b with{Version="0"}));
        var badVersion=SnapshotDiff.Compare(sample,unknown);
        var partial=SnapshotTimeline.Commit(none,x=>x.Add(unknown));
        RecordResult("zero",unknown.Partial&&badVersion.Pairs.All(x=>!x.SameProfile&&!x.ChangedVersion&&x.New!.Version=="")&&
            !ST.Summary(badVersion).Contains(" 0.0")&&SnapshotTimeline.Open().Book.Items.Single().Partial,
            new{unknown.Partial,caption=ST.Profile(unknown.Seen.Lines[0]),same=badVersion.Pairs.Count(p=>p.SameProfile),saved=partial.Bytes});
        var pad=Read(a,null) with{Target=new("iPad13,2","J308AP","27.4","24D5036h")};
        var ipad=Observe(pad);
        var cross=SnapshotDiff.Compare(sample,ipad);
        var iPadFacts=ST.Explain(cross.Pairs[^1],true).ToArray();
        RecordResult("tablet",cross.DifferentDevice&&cross.Pairs.All(x=>!x.Paired)&&iPadFacts.Length==4&&iPadFacts.All(x=>!x.Contains("SMS")&&!x.Contains("VoLTE"))&&
            SnapshotEntry.Observe(before with{Target=pad.Target})==null,new{ipad.Seen.SystemLabel,cross.DifferentDevice,numberOfFields=iPadFacts.Length,matched=cross.Pairs.Count(x=>x.Paired)});
        var cat1=Observe(Read(a with{CatalogSource="firmware",CatalogIdentifier="com.apple.Tele2_ru",CatalogVersion="73.0"},b,0));
        var cat2=Observe(Read(a with{CatalogSource="local",CatalogIdentifier="com.apple.Tele2_ru",CatalogVersion="74.0"},b));
        var refdiff=SnapshotDiff.Compare(cat1,cat2).Pairs.Single(p=>p.Old!.Slot==1);
        var absent=SnapshotDiff.Compare(cat1,sameProduct).Pairs.Single(p=>p.Old!.Slot==1);
        RecordResult("catalog",refdiff.CatalogChanged&&refdiff.SameProfile&&!absent.CatalogChanged&&absent.DifferentCatalogCoverage,
            new{refdiff.CatalogChanged,refdiff.SameProfile,first=ST.Catalog(refdiff.OldContext),second=ST.Catalog(refdiff.NewContext),absent.DifferentCatalogCoverage});
        var outOfOrder=SnapshotDiff.Compare(sample with{Plan=1,Mark=SnapshotMark.BeforeChange},changed with{Seen=changed.Seen with{Taken=when.AddDays(-1)}});
        RecordResult("chronology",outOfOrder.OutOfOrder&&outOfOrder.Pairs.All(x=>!x.Outside)&&sample.Seen.Taken==when&&Observe(before).Seen.Taken==when,
            new{outOfOrder.OutOfOrder,fixedReadTime=sample.Seen.Taken,warnings=outOfOrder.Pairs.Count(x=>x.Outside)});
        string hash(char c)=>new(c,64);
        var local1=new SnapshotFiles(new(){{"Info.plist",hash('1')},{"carrier.plist",hash('2')},{"supported_devices.plist",hash('3')}},
            [1,2,0,1,3,4,0,2,0,6,0]);
        var local2=new SnapshotFiles(new(){{"Info.plist",hash('1')},{"carrier.plist",hash('4')},{"profile.mobileconfig",hash('6')}},
            [2,2,0,1,4,5,0,1,0,7,0]);
        var fileA=Read(a with{ComparisonFiles=local1},b,0);
        var fileB=Read(a with{ComparisonFiles=local2},b);
        var filePair=SnapshotDiff.Compare(Observe(fileA),Observe(fileB)).Pairs[0];
        var missing=SnapshotDiff.Compare(Observe(fileA),sameProduct).Pairs.Single(p=>p.Old!.Slot==1);
        RecordResult("manifest",filePair.SameProfile&&filePair.Changes().Length==3&&filePair.Changes().Select(c=>c.Kind).Distinct().Count()==3&&
            !missing.CanCompareFiles&&missing.Changes().Length==0, new{diff=filePair.Changes().Select(c=>new{c.Label,kind=c.Kind.ToString()}),filePair.SameProfile,missing.CanCompareFiles});
        var facts=ST.Explain(filePair,false).ToArray();
        RecordResult("services",facts.Length==11&&facts[0].Contains("Включено → Выключено")&&facts[2].Contains("Нет подтверждения")&&
            facts[5].Contains("фиксирован")&&facts[9].Contains("Wi-Fi → Сотовая сеть"),
            new{count=facts.Length,sample=new[]{facts[0],facts[2],facts[5],facts[9]}});
        var poison=local1 with{Files=new(local1.Files){{privateMarker,hash('a')}}};
        var contaminated=Observe(Read(a with{ComparisonFiles=poison,Operator=privateMarker,Status=privateMarker,Native=privateMarker,
            Original=privateMarker,History=privateMarker},b with{Profile=privateMarker,Version=privateMarker,CatalogIdentifier="com.apple."+privateMarker}) with
            {Handle=privateMarker,Session=privateMarker,Context=privateMarker,Warning=privateMarker});
        var kept=SnapshotTimeline.Commit(partial,x=>x.Add(contaminated));
        var forbidden=File.ReadAllText(history).Contains(privateMarker)||ST.Summary(SnapshotDiff.Compare(sample,contaminated)).Contains(privateMarker);
        RecordResult("privacy",!forbidden&&contaminated.For(1)!.Local==null&&contaminated.Seen.Lines[1].Profile=="",
            new{forbidden,evidenceRejected=contaminated.For(1)!.Local==null,caption=ST.Profile(contaminated.Seen.Lines[1])});
        var posted=SnapshotTimeline.Commit(kept,x=>x.Add(Observe(fileA)));
        var raw=File.ReadAllText(history);
        int denied=0;
        foreach(var bad in new[]{raw.Replace("\"Format\":","\"Secret\":false,\"Format\":"),raw.Replace("\"Revision\":","\"Revision\":0,\"Revision\":"),
            raw.Replace("Info.plist","unsafe-name"),raw.Replace("carrier.plist",privateMarker),raw.Replace("CarrierPrism.profiles/2","CarrierPrism.profiles/3"),
            raw.Replace("\"Pinned\":false","\"Pinned\":null"),raw.Replace("\"Mark\":1","\"Mark\":256")})
        {
            Need(bad!=raw,"different invalid input");
            File.WriteAllText(history,bad);
            try{SnapshotTimeline.Open();}catch(Exception e)when(e is JsonException or InvalidDataException){denied++;}
            Need(File.ReadAllText(history)==bad,"did not rewrite a damaged timeline");
        }
        File.WriteAllText(history,raw);
        RecordResult("schema",denied==7&&SnapshotTimeline.Open().RevisionTag==posted.RevisionTag&&File.ReadAllBytes(original).SequenceEqual(doc),
            new{denied,originalPreserved=File.ReadAllBytes(original).SequenceEqual(doc),historyRead=SnapshotTimeline.Open().RevisionTag==posted.RevisionTag});
        var baseline=SnapshotTimeline.Commit(posted,x=>x.ClearUnpinned());
        Need(baseline.Book.Items.Length==0,"empty for UI");
        ActionButton Button(string label)=>BookVisual<ActionButton>(sheet).SingleOrDefault(x=>AutomationProperties.GetName(x)==label)??
            throw new InvalidOperationException("Button missing · "+label+" / "+string.Join(" | ",BookVisual<ActionButton>(sheet).Select(x=>AutomationProperties.GetName(x))));
        bool Has(string label)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(label,StringComparison.Ordinal));
        bool HasButton(string label)=>BookVisual<ActionButton>(sheet).Any(x=>AutomationProperties.GetName(x)==label);
        void Set(CatalogData? d){connected=d;PaintConnection();RenderRecovery();UpdateAccess();}
        async Task Press(string label){click(Button(label));await wait(84);}
        async Task Open(CatalogData? d)
        {
            if(sheet.Active)sheet.Dismiss();
            Set(d);await wait(94);click(openSnapshot);await wait(98);
        }
        resize(1240,880);theme("light",false,false);
        await Open(fileA);
        Need(HasButton("Сохранить снимок")&&Has("Tele2_ru 73.0")&&Has("MegaFon_ru 73.0"),"read both lines without saving");
        await Press("Сохранить снимок");await Press("До смены профиля");await Press("SIM 1");
        await Press("Защитить от очистки");await shot("snapshot-label",1);await Press("Сохранить");
        var firstStored=SnapshotTimeline.Open().Book.Items.Single();
        RecordResult("ui-label",firstStored.Plan==1&&firstStored.Pinned&&firstStored.Mark==SnapshotMark.BeforeChange&&
            firstStored.Seen.Taken==when&&plan.SequenceEqual(planCopy),new{firstStored.Plan,firstStored.Pinned,mark=firstStored.Mark.ToString(),
            installationPlanUnchanged=plan.SequenceEqual(planCopy),screen="snapshot-label.png"});
        await Open(after);
        await shot("snapshot-changes",1);
        RecordResult("ui-delta",Has("Возможно, изменилась линия вне плана")&&Has("Другой профиль")&&Has("Изменилась версия профиля")&&
            Has("MobiCom_mn 74.0")&&Has("24C69")&&Has("24B156"),new{bothBuilds=Has("24C69")&&Has("24B156"),outside=Has("Возможно, изменилась линия вне плана"),screen="snapshot-changes.png"});
        await Press("Сравнить по гиду · SIM 2");
        var guideShown=Has("Файлы с устройства не считывались");
        await Press("К снимку");
        RecordResult("guide",guideShown&&Has("MobiCom_mn 74.0")&&fake.reads==reads&&plan.SequenceEqual(planCopy),
            new{guideShown,readsBefore=reads,readsAfter=fake.reads,back=Has("MobiCom_mn 74.0")});
        await Open(fileB);await Press("Подробности · SIM 1 · t2");await shot("snapshot-files",1);
        RecordResult("ui-files",Has("Изменён · carrier.plist")&&Has("Добавлен · profile.mobileconfig")&&Has("Отсутствует во втором · supported_devices.plist")&&
            Has("Файлы с устройства не извлекались")&&Has("Пропуск не означает отключение"),new{screen="snapshot-files.png",details=sheet.Title,sourceLabel=Has("Файлы с устройства не извлекались")});
        await Press("К сравнению");await Press("Сохранить снимок");await Press("Контрольное чтение");await Press("Сохранить");
        var secondId=SnapshotTimeline.Open().Book.Items.Last().Id;
        await Open(after);await Press("Сохранить снимок");await Press("После обновления ОС");await Press("Сохранить");
        var thirdId=SnapshotTimeline.Open().Book.Items.Last().Id;
        await Open(after);
        await Press("Раньше…");await Press("Выбрать снимок "+firstStored.Id);
        await Press("Сравнить с…");await Press("Выбрать снимок "+secondId);
        RecordResult("saved-only",!HasButton("Сохранить снимок")&&!HasButton("Проверить файлы возврата")&&!HasButton("Прочитать снова")&&
            HasButton("Сводка для 4PDA")&&CanChange,new{connectedAllowed=CanChange,copy=HasButton("Сводка для 4PDA"),
            save=HasButton("Сохранить снимок"),check=HasButton("Проверить файлы возврата"),refresh=HasButton("Прочитать снова")});
        await Open(null);
        Need(!HasButton("Сохранить снимок")&&!HasButton("Проверить файлы возврата"),"offline history has no live write action");
        await Press("Раньше…");await Press("Выбрать снимок "+firstStored.Id);await Press("Сравнить с…");await Press("Выбрать снимок "+secondId);
        RecordResult("offline-pair",Has("Контрольное чтение")&&Has("До смены профиля")&&Has("Различий в проверенных файлах кеша")&&
            !Has("После обновления ОС")&&fake.reads==reads,new{first=firstStored.Id,second=secondId,excluded=thirdId,noNewRead=fake.reads==reads});
        await Press("Сопоставить вручную");await Press("SIM 1 ← SIM 2");
        bool collisionDisabled=!Button("SIM 2 ← SIM 2").IsEnabled;await Press("SIM 2 ← SIM 1");await Press("Применить к сравнению");
        var manual=Has("Пара выбрана вручную")&&HasButton("Вернуть подсказки");
        await Press("Сравнить с…");await Press("Выбрать снимок "+thirdId);
        RecordResult("ui-mapping",manual&&collisionDisabled&&!HasButton("Вернуть подсказки")&&!Has("Пара выбрана вручную"),new{collisionDisabled,manual,
            restoredSuggestions=!HasButton("Вернуть подсказки")});
        await Press("Все снимки");await Press("Очистить незащищённые");await Press("Отмена");
        bool unchanged=SnapshotTimeline.Open().Book.Items.Length==3;
        await Press("Удалить снимок "+secondId);await Press("Удалить");
        RecordResult("ui-delete",unchanged&&!HasButton("Удалить снимок "+firstStored.Id)&&SnapshotTimeline.Open().Book.Items.Select(i=>i.Id).SequenceEqual([firstStored.Id,thirdId]),
            new{cancelKeptAll=unchanged,active=SnapshotTimeline.Open().Book.Items.Select(i=>i.Id),firstProtected=!HasButton("Удалить снимок "+firstStored.Id)});
        string copied="";
        publishToClipboard=text=>copied=text;
        await Open(after);
        await Press("Сводка для 4PDA");
        var preview=BookVisual<TextBlock>(sheet).Single(x=>x.Text.StartsWith("CarrierPrism · сравнение SIM")).Text;
        await Press("Скопировать");
        bool exactRu=copied==preview;
        await Press("К сравнению");await Press("Сохранить снимок");
        var beforeStale=SnapshotTimeline.Open().RevisionTag;
        connected=null;await Press("Сохранить");
        RecordResult("changed-session",sheet.Title=="Данные изменились"&&SnapshotTimeline.Open().RevisionTag==beforeStale,
            new{dialog=sheet.Title,originalKept=SnapshotTimeline.Open().RevisionTag==beforeStale});
        await Open(after);await Press("Сводка для 4PDA");copied="";connected=null;await Press("Скопировать");
        bool staleBlocked=copied.Length==0;
        sheet.Dismiss();Locale.SetLanguage("en");theme("dark",false,false);resize(555,595);await wait(180);
        await Open(after);
        await shot("snapshot-dark-en",1);
        await Press("Summary for 4PDA");
        var en=BookVisual<TextBlock>(sheet).Single(x=>x.Text.StartsWith("CarrierPrism · SIM comparison")).Text;
        await Press("Copy");
        RecordResult("clipboard",exactRu&&copied==en&&staleBlocked&&!System.Text.RegularExpressions.Regex.IsMatch(en,"[а-яА-Я]")&&!copied.Contains(privateMarker)&&!copied.Contains(when.ToString("O")),
            new{ru=exactRu,en=copied==en,staleBlocked,ruChars=preview.Length,enChars=en.Length,
                englishText=System.Text.RegularExpressions.Regex.IsMatch(en,"[а-яА-Я]")?"review":"ok"});
        sheet.Dismiss();Locale.SetLanguage("ru");theme("light",false,false);resize(510,600);await wait(170);
        await Open(pad);
        var hidden=!HasButton("Номер в iMessage");
        await shot("snapshot-tablet",1);
        RecordResult("compact",hidden&&Has("Другая модель")&&Has("iPadOS")&&BookVisual<ActionButton>(sheet).Single(b=>sheet.OwnsCommand(b)&&AutomationProperties.GetName(b)=="Закрыть").ActualHeight>20&&
            Button("Сохранить снимок").ActualWidth>50,new{hidden,closeHeight=BookVisual<ActionButton>(sheet).Single(b=>sheet.OwnsCommand(b)&&AutomationProperties.GetName(b)=="Закрыть").ActualHeight,saveWidth=Button("Сохранить снимок").ActualWidth,
                screenshots=new[]{"snapshot-dark-en.png","snapshot-tablet.png"}});
        sheet.Dismiss();adapterUncertain=true;await Open(after);
        RecordResult("uncertain",!HasButton("Сохранить снимок")&&!HasButton("Проверить файлы возврата")&&HasButton("Все снимки")&&
            plan.SequenceEqual(planCopy)&&reads==fake.reads,
            new{save=HasButton("Сохранить снимок"),availableHistory=HasButton("Все снимки"),deviceReads=fake.reads-reads,planUnchanged=plan.SequenceEqual(planCopy)});
        sheet.Dismiss();adapterUncertain=false;
        Set(initial);await wait(80);
    }
}
