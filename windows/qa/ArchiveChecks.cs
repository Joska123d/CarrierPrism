using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void ArchiveLocations(ArchiveLibrary book)
    {
        if(Handbook.OsLibrary is not {} rules||Handbook.Markets is not {} directory)
            throw new Exception("Unreadable OS contexts");
        Lab.Require(rules.Valid()&&rules.Source==book.Source&&
            !(rules with{Schema=0}).Valid()&&!(rules with{Targets=[]}).Valid()&&
            !(rules with{Targets=new(){{"other|board|build|version",0}}}).Valid()&&
            !(rules with{Groups=[..rules.Groups,rules.Groups[0]]}).Valid(),
            "edition and board checks");
        var first=rules.Groups.First(g=>g.Areas.Count>0);
        var invalid=new Dictionary<string,string[]>(first.Areas);
        var allowed=directory.Items.Select(r=>r.Key).ToHashSet(StringComparer.Ordinal);
        invalid["Russia"]=["---","--"];
        Lab.Require(!(first with{Areas=invalid}).Valid(allowed,false)&&
            !(first with{Policy=first.Policy[1..]}).Valid(allowed,false)&&
            !(first with{Survey=first.Survey with{Count=200}}).Valid(allowed,false)&&
            !(first with{Details="unknown"}).Valid(allowed,false),
            "reject partial observations");
        var baseline=Handbook.Examples.Snapshots.Where(s=>s.Target.Tablet).ToArray();
        Lab.Require(baseline.Length>0&&baseline.All(s=>
            Handbook.ContextFor(s.Target,Handbook.SystemFor(s.Target)) is {Regions:true} obs&&
            obs.Country("Russia")==null&&obs.Country("Belarus")==null&&
            s.Files.All(file=>!FieldReading.For(file,book.Fields[7]).Detail.Contains("HomeBundleIdentifier в профиле ссылается на Russia.bundle"))),
            "iPad reference files never copy iPhone regional rules");
        int verified=0,phone=0,pad=0,tabletRules=0,legacy=0;
        var perKind=new Dictionary<(int,bool),int>();
        foreach(var (label,id) in rules.Targets)
        {
            var names=label.Split('|');
            Firmware f=new(names[0],names[1],names[3],names[2]);
            var row=rules.Groups[id];
            if(row!=rules.For(f)||rules.For(f with{Build="missing"})!=null||
               rules.For(f with{Hardware="not_this_board"})!=null||
               rules.For(f with{Version="unknown"})!=null||Handbook.EditionContext(f,row.Policy+"-")!=null||
               Handbook.SystemFor(f)!=row.Policy||Handbook.EditionContext(f,row.Policy) is not {} observation||
               observation.Tablet!=f.Tablet||observation.EditionRegions!=row.Areas||
               observation.Survey?.Count!=225||observation.Russia!=row.Extra("Russia")||
               observation.Belarus!=row.Extra("Belarus")||Handbook.ContextFor(f,row.Policy)==null)
                throw new Exception("OS source conflict "+label);
            if(!perKind.TryGetValue((id,f.Tablet),out int quantity))
            {
                var files=directory.Select("",true,f.Tablet,observation);
                var stated=files.Select(r=>r.Key).ToHashSet(StringComparer.Ordinal);
                if(!stated.SetEquals(row.Areas.Keys)||directory.Select("",false,f.Tablet,observation).Length!=225)
                    throw new Exception("Incorrect territory list "+label);
                foreach(var area in directory.Items)
                {
                    var flags=directory.Policy(area,f.Tablet,observation).ToArray();
                    var raw=observation.Country(area.Key);
                    if(raw==null&&flags.Length>0||raw!=null&&
                      (flags.Length!=raw[0].Count(c=>c!='-')+raw[1].Count(c=>c!='.')||
                       flags.Count(x=>x.Active)!=raw[0].Count(c=>c=='1')+raw[1].Count(c=>c=='+')))
                        throw new Exception("Country cross-over "+label+" "+area.Key);
                }
                quantity=perKind[(id,f.Tablet)]=files.Length;
            }
            if(f.Tablet){pad++;if(quantity>0)tabletRules++;}
            else{phone++;if(quantity!=18)legacy++;}
            verified++;
        }
        Lab.Require(verified==rules.Targets.Count&&phone==378&&pad==373&&tabletRules==50&&tabletRules<pad&&legacy>0,
            "region rules vary on iPhone and iPad and remain independent");
        Lab.Log($"Region data {verified} targets, {phone} phones, {pad} tablets, {tabletRules} with regional rules, {legacy} alternative phone counts");
    }

    static void CheckReferenceOrigins()
    {
        int references=0,verified=0,tablets=0,linkedTablets=0,profiles=0,sections=0;
        foreach(var catalog in Handbook.Examples.Snapshots.Concat(Handbook.Matches))
        {
            references++;
            if(catalog.Match!=null)verified++;
            if(catalog.Target.Tablet){tablets++;if(catalog.Match!=null)linkedTablets++;}
            var native=catalog.Files.Where(f=>!f.Bundled).ToArray();
            var all=EligiblePeers(catalog,"");
            if(!all.SequenceEqual(native)||!EligiblePeers(catalog,native[0].Name.ToUpperInvariant())
                .SequenceEqual(native.Skip(1)))throw new Exception("Missing reference peers "+catalog.Title);
            profiles+=all.Length;
            foreach(var referenceFile in all)
            {
                var expected=catalog.Match?.Source??catalog.Target;
                if(!expected.Same(Handbook.FileOrigin(catalog,referenceFile)))throw new Exception("Wrong reference source");
                if(!catalog.Target.Tablet)continue;
                var supplement=TabletFileEntry.Read(catalog,referenceFile);
                if(supplement.Length!=22||!supplement.SequenceEqual(TabletFileEntry.Read(expected,referenceFile)))
                    throw new Exception("Missing tablet reference "+catalog.Title+" · "+referenceFile.Id);
                sections++;
            }
            // A copied GuideSet, even one carrying a copied Match object, is
            // not entitled to use the verification of an embedded reference.
            var clone=catalog with{};
            var selected=native[0];
            if(EligiblePeers(clone,"").Length!=0||TabletFileEntry.Read(clone,selected).Length!=0||
                TabletFileEntry.Read(catalog,selected with{}).Length!=0)
                throw new Exception("Unverified reference copy "+catalog.Title);
            var live=selected with{CatalogFamily=catalog.Target,ArchiveTarget=null};
            var wrong=live with{CatalogFamily=catalog.Target with{Build="other"}};
            var unbound=live with{CatalogFamily=null};
            var conflicting=live with{ArchiveTarget=catalog.Target with{Hardware="other"}};
            var liveSet=new GuideSet(catalog.Target,"test",[live]);
            foreach(var rejected in new[]{liveSet with{Files=[live,live with{Values=[]}]},
                liveSet with{Files=[wrong]},liveSet with{Files=[unbound]},liveSet with{Files=[conflicting]}})
                if(EligiblePeers(rejected,"").Length!=0||TabletFileEntry.Read(rejected,rejected.Files[0]).Length!=0)
                    throw new Exception("Mixed live identity "+catalog.Title);
            if(EligiblePeers(liveSet,"").Single()!=live||
               TabletFileEntry.Read(liveSet,live).Length!=(catalog.Target.Tablet?22:0))
                throw new Exception("Exact live identity "+catalog.Title);
        }
        Lab.Require(references==41&&verified==22&&profiles==26412&&tablets==4&&linkedTablets==2&&sections==1246,
            "all embedded guides retain peers and tablet file sections without borrowing live data");
    }

    void ArchiveEvidence(bool deep,string folder)
    {
        ArchiveReadout? display=deep?new ArchiveReadout():null;
        var clock=Stopwatch.StartNew();
        var pageBook=ProfileArchive.Open();
        ArchiveLocations(pageBook);
        CheckReferenceOrigins();
        var first=pageBook.Pages.First();
        var bad=first with{Ids=[first.Ids[0],first.Ids[0]]};
        Lab.Require(pageBook.Valid()&&!(pageBook with{Schema=0}).Valid()&&
            !(pageBook with{Fields=[..pageBook.Fields.Reverse()]}).Valid()&&
            !(pageBook with{Pages=[first,first]}).Valid()&&!(pageBook with{Pages=[bad]}).Valid()&&
            !(pageBook with{Inputs=["another_target"]}).Valid()&&
            !(pageBook with{Rows=[[0,0,pageBook.Variants.Length]]}).Valid()&&
            !(pageBook with{Traces=["bad"]}).Valid()&&!(pageBook with{Values=[[""]]}).Valid()&&
            !(pageBook with{Names=["https://invalid"]}).Valid(),
            "archive rejects invalid identities, dimensions, duplicate indices and unknown evidence");
        var facts=pageBook.Services.Where(s=>s!=null).Cast<ServiceRecord>().ToArray();
        var sample=facts.First(r=>r.Protocol==2);
        foreach(var changed in new[]{sample with{Seals=["unrelated"]}, sample with{Extra=100},
            sample with{Transfer=2},sample with{NoAddress=true},sample with{ProtocolNumber=true,Protocol=0},
            sample with{UpdateText=true,Update=2}})
        {
            Lab.Require(!(pageBook with{Services=[..pageBook.Services,changed]}).Valid(),
                "invalid service evidence rejected");
        }
        var firstModel=models.Single(m=>first.Fits(m));
        foreach(var attempt in new Action[]{
            ()=>pageBook.Show(firstModel with{Hardware="not_this_board"},first),
            ()=>pageBook.Show(firstModel,first with{Build="copy"})})
        {
            try{attempt();throw new Exception("Unbound page accepted");}catch(InvalidDataException){}
        }
        var stats=new Dictionary<ReadingSource,long>();
        int pages=0,files=0,fields=0,matched=0,apps=0,withPeers=0,withValue=0;
        int contacts=0,updateText=0,protocolNumber=0,exceptions=0,checks=0,extra=0,emptyPeers=0;
        int fullBoard=0,missingCode=0,withMms=0,withName=0,byStatus=0,withoutName=0,added=0;
        int matchesSim=0,suffixes=0,contextual=0;
        int appendixCount=0,appendixWritten=0,appendixBoards=0,appendixCenters=0;
        var operatorTerms=new HashSet<string>(StringComparer.Ordinal);
        var cells=new Dictionary<int,int>();
        var seen=new HashSet<(string,bool)>();
        foreach(var page in pageBook.Pages)
        {
            var model=models.Single(m=>page.Fits(m));
            int priorPages=files;
            var group=pageBook.Show(model,page);
            var prior=Handbook.Reference(page.Target);
            var approved=prior?.Files.Where(f=>!f.Bundled).ToDictionary(f=>f.Id);
            var visible=Handbook.ForDevice(model.Tablet).SelectMany(g=>g.Index).ToArray();
            if(group.Files.Length!=page.Ids.Length||visible.Length!=(model.Tablet?9:31)||
                approved!=null&&approved.Count!=group.Files.Length)
                throw new Exception("Inconsistent archive "+group.Title);
            if(approved!=null)matched++;
            foreach(var file in group.Files)
            {
                if(file.Bundled||file.Preview||!group.Target.Same(file.CatalogFamily)||
                    FileTrace.Read(file).Trace is not {} meta||file.Values.Length!=31)
                    throw new Exception("Invalid archive row "+group.Title+" · "+file.Id);
                files++;
                var tabletRows=TabletFileEntry.Read(page.Target,file);
                if(tabletRows.Length!=(model.Tablet?22:0))
                    throw new Exception("iPad technical section "+group.Title);
                if(model.Tablet)
                {
                    int number=pageBook.Variants[pageBook.Rows[page.Ids[files-1-priorPages]][2]][6];
                    if(!visible.Concat(tabletRows.Select(row=>row.Index)).Order().SequenceEqual(Enumerable.Range(0,31)))
                        throw new Exception("iPad duplicate or missing fields");
                    foreach(var tabletEntry in tabletRows)
                    {
                        appendixCount++;
                        if(tabletEntry.Explicit!=((number&(1<<tabletEntry.Index))!=0)||
                            FieldReading.Empty(tabletEntry.Value)||tabletEntry.Value.Contains("Нет данных")||
                            tabletEntry.Value.Contains("://")||tabletEntry.Value.Contains('@')||
                            tabletEntry.Source==""||tabletEntry.Path==""||tabletEntry.Title!=pageBook.Fields[tabletEntry.Index])
                            throw new Exception($"Tablet reading {group.Title}/{file.Id} column {tabletEntry.Index}");
                        if(tabletEntry.Context)
                        {
                            contextual++;
                            if(tabletEntry.Explicit)throw new Exception("Indirect tablet evidence exposed as direct");
                            if(tabletEntry.Index==25&&tabletEntry.Source=="Для части SIM"&&
                               meta.SimRules?.GetValueOrDefault(25)==tabletEntry.Value)matchesSim++;
                            if(tabletEntry.Index==16&&tabletEntry.Path=="WiFiOperatorNameSuffix"&&
                               tabletEntry.Value==meta.WifiSuffix)suffixes++;
                        }
                        if(!tabletEntry.Explicit)continue;
                        appendixWritten++;
                        if(tabletEntry.Index==26)
                        {
                            appendixCenters++;
                            if(tabletEntry.Value!=Handbook.Center(meta)?.Lookup||tabletEntry.Note!=Handbook.Center(meta)?.Details)
                                throw new Exception("Tablet MMS appendix");
                        }
                        else if(tabletEntry.Value!=file.Values[tabletEntry.Index])throw new Exception("Tablet file literal");
                        if(tabletEntry.Source=="Для этой платы")appendixBoards++;
                    }
                }
                var mark=file.OperatorMark;
                if(mark.Source=="CarrierName")
                {
                    if(mark.Text==""||mark.Text!=Handbook.BaseName(meta))throw new Exception("CarrierName mapping");
                    withName++;
                    if(Handbook.NumberTag(meta,"brand")>=572)added++;
                }
                else if(mark.Source=="StatusBarCarrierName")
                {
                    if(mark.Text!="Movistar"||file.Name!="movistar_ec")throw new Exception("Wrong status-bar name");
                    byStatus++;
                }
                else
                {
                    if(file.Name is not ("ATT_Dish_MVNO_US" or "Dish_MVNO_US" or "BootstrapCAM_ATT_US" or
                       "BootstrapCAM_Orange_France" or "BootstrapCAM_Telstra_au")||file.OperatorCaption.Length!=0)
                        throw new Exception("Missing or fabricated carrier name for "+file.Name);
                    if(file.KnownIdentifier!="com.apple."+file.Name||
                       !BookTextMatches(file,new ProfileSearch(file.KnownIdentifier))||
                       (file with{ArchiveTarget=null}).KnownIdentifier!="")
                        throw new Exception("Verified iPhone identifier "+file.Name);
                    withoutName++;
                }
                if(mark.Text.Length>0&&operatorTerms.Add(mark.Text))
                {
                    if(!file.OperatorCaption.Contains(mark.Text,StringComparison.Ordinal)||
                       !BookTextMatches(file,new ProfileSearch(mark.Text)))throw new Exception("Operator search "+file.Name);
                }
                if(approved!=null)
                {
                    if(!approved.TryGetValue(file.Id,out var original)||!file.Values.SequenceEqual(original.Values)||
                       file.International!=original.International||file.DeviceEvidence!=original.DeviceEvidence||
                       file.AirplaneCalls!=original.AirplaneCalls||file.FieldBasis!=original.FieldBasis||
                       !file.VoiceModes.AsSpan().SequenceEqual(original.VoiceModes))
                        throw new Exception("Changed reference "+group.Title+" · "+file.Id);
                    apps++;
                }
                if(file.DeviceEvidence?.Partial==true)
                {
                    bool found=file.DeviceEvidence.List=="literal-in";
                    if(found)fullBoard++;else missingCode++;
                    string written=ProfileAttribute.Available(model.Tablet,file).Single(a=>a.Name==ProfileAttribute.Listed).Value(file);
                    var cell=FieldReading.For(file,ProfileAttribute.Listed,written);
                    if(!model.Tablet||file.Name!="MTS_ca"||file.DeviceEvidence.Conditions||!file.DeviceEvidence.Exact||
                       cell.Kind!=ReadingSource.File||!cell.Detail.Contains(DeviceEvidence.Incomplete)||
                       cell.Source!="Точное написание"||cell.Value!=(found?"Полный код найден":"Полного кода нет")||
                       (model.Hardware.StartsWith("J172a",StringComparison.OrdinalIgnoreCase)&&found))
                        throw new Exception("Partial iPad list misreported "+page.Product+" · "+file.Id);
                }
                var contact=ServiceEvidence.Find(file);
                if(Handbook.HasServer(file.Values[30])!=(contact is {NoAddress:false}))
                    throw new Exception("Unbound service reading "+group.Title+" · "+file.Id);
                if(contact!=null)
                {
                    contacts++;
                    bool unusual=contact.UpdateText||contact.ProtocolNumber||contact.NoAddress;
                    if(contact.UpdateText)updateText++;
                    if(contact.ProtocolNumber)protocolNumber++;
                    if(contact.NoAddress)exceptions++;
                    if(unusual||contacts%103==1)
                    {
                        var reading=FieldReading.For(file,pageBook.Fields[30]);
                        if(!reading.Detail.Contains(contact.Connection,StringComparison.Ordinal)||
                           contact.NoAddress&&(reading.Kind!=ReadingSource.Omitted||reading.Detail.Contains("указан HTTPS")||
                            reading.Display.Contains("нет CarrierEntitlements"))||
                           contact.UpdateText&&!reading.Detail.Contains("«24» (текст)")||
                           contact.ProtocolNumber&&!reading.Detail.Contains("2 (число)"))
                            throw new Exception("Lost service evidence "+group.Title+" · "+file.Id);
                        string old=file.Values[20];
                        file.Values[20]="modified";
                        if(ServiceEvidence.Find(file)!=null||ServiceEvidence.Find(file with{Version="unknown"})!=null)
                            throw new Exception("Changed row kept evidence");
                        file.Values[20]=old;
                        if(!ReferenceEquals(contact,ServiceEvidence.Find(file)))throw new Exception("Unstable service identity");
                        checks++;
                    }
                }
                if(!deep&&!seen.Add((file.Name,model.Tablet)))continue;
                foreach(var attribute in ProfileAttribute.Available(model.Tablet,file))
                {
                    var r=FieldReading.For(file,attribute.Name,attribute.Value(file));
                    if(r.Path==""||r.Detail==""||r.Source==""||FieldReading.Empty(r.Value)||r.Kind==ReadingSource.Unavailable||
                       r.Display.Contains("Нет данных")||r.ForCopy.Contains("Нет данных")||r.Help.Contains("Нет данных"))
                        throw new Exception($"Missing auxiliary {group.Title}/{file.Id} {attribute.Name}");
                    display?.Record(r,false);
                    extra++;
                }
                if(!model.Tablet)
                {
                    int n=file.VoiceModes?.Length??0;
                    foreach(string name in new[]{ProfileAttribute.Airplane,"Режим EVS "+(n+1)})
                    {
                        if(name==ProfileAttribute.Airplane&&file.AirplaneCalls.HasValue||name!=ProfileAttribute.Airplane&&n==8)continue;
                        var r=FieldReading.For(file,name,"Нет данных");
                        if(r.Kind!=ReadingSource.Omitted||r.Display.Contains("Нет данных")||r.ForCopy.Contains("Нет данных"))
                            throw new Exception($"Missing asymmetric auxiliary {group.Title}/{file.Id} {name}");
                        emptyPeers++;
                    }
                }
                foreach(int i in visible)
                {
                    var r=FieldReading.For(file,pageBook.Fields[i]);
                    if(r.Path==""||r.Source==""||r.Detail==""||FieldReading.Empty(r.Value)||r.Value==Handbook.Absent||
                       r.Kind==ReadingSource.Unavailable||r.Display.Contains("Нет данных")||
                       r.ForCopy.Contains("Нет данных")||r.Detail.Contains("Нет данных")||
                       r.Direct&&r.Value!=file.Values[i]||r.Kind==ReadingSource.Board&&meta.Sources[i]!='b')
                        throw new Exception($"Archive evidence {group.Title}/{file.Id} {i} {r.Kind}");
                    if(r.Kind==ReadingSource.Omitted&&string.IsNullOrWhiteSpace(r.Summaries))
                        throw new Exception($"Missing context for {group.Title}/{file.Id} column {i}");
                    if(Handbook.AlsoSeen(file,r) is {} priorRelease)
                    {
                        if(r.Kind!=ReadingSource.Omitted||priorRelease.Text.Contains("Нет данных")||
                           priorRelease.Text.Contains("("+page.Build+")")||!priorRelease.Text.Contains(page.Target.SystemName+" ")||
                           priorRelease.Text.Contains('@')||priorRelease.Text.Contains("://")||
                           Handbook.AlsoSeen(file with{ArchiveTarget=page.Target with{Hardware="unknown"}},r)!=null)
                            throw new Exception($"Scope error {group.Title}/{file.Id} {i}");
                        withPeers++;
                        if(priorRelease.HasValue){withValue++;cells[i]=cells.GetValueOrDefault(i)+1;}
                    }
                    stats[r.Kind]=stats.GetValueOrDefault(r.Kind)+1;
                    var center=i==26&&r.Direct?Handbook.Center(meta):null;
                    if(i==26&&r.Direct)
                    {
                        if(center==null||r.Secondary!=center.Summary||!r.Detail.Contains(center.Details))
                            throw new Exception("MMS center evidence "+group.Title+"/"+file.Id);
                        withMms++;
                    }
                    display?.Record(r,center:center);
                    fields++;
                }
                display?.Row(pageBook,page.Ids[files-1-priorPages],file,model.Tablet);
            }
            display?.Page(page,model);
            if(++pages%40==0)Lab.Log($"Verified {pages} pages · {files} entries · {fields} fields");
        }
        Lab.Require(pages==pageBook.Pages.Length&&pages==751&&files==372920&&matched==41&&apps==26412&&
            fields==(deep?9025328:25379)&&pageBook.Samples==168573&&pageBook.Distinct==84756&&
            pageBook.Names.Length==733&&pageBook.Inputs.Length==288&&Handbook.OsLibrary is {Targets.Count:751}&&
            pageBook.Pages.All(p=>Handbook.OsLibrary?.For(p.Target)!=null),
            "all archived device/build identities and public fields");
        Lab.Log($"Tablet appendix {appendixCount} literal {appendixWritten} board {appendixBoards} MMS {appendixCenters}");
        Lab.Log($"Additional entries {contextual} SIM {matchesSim} suffix {suffixes}");
        Lab.Require(matchesSim==449&&suffixes==698,"tablet related conditions remain distinct from explicit values");
        Lab.Require(appendixCount==2535192&&appendixWritten==31341&&appendixBoards==2086&&appendixCenters==746,
            "all 22 extra iPad fields without affecting the nine service rows");
        Lab.Require(fullBoard==39&&missingCode==10,"all literal iPad matches and absences, no inferred board names");
        Lab.Require(withName==371935&&byStatus==139&&withoutName==846&&added==750&&
            (!deep||withMms==157198),"operator identities and every exact MMS address");
        Lab.Log($"Names {withName} historical {added} distinct {operatorTerms.Count} status {byStatus} silent {withoutName} MMS {withMms}");
        Lab.Log($"Archived {pages} pages · {files} entries · {fields} fields · {matched} references · {apps} matches · {clock.ElapsedMilliseconds} ms");
        Lab.Require(updateText==12&&protocolNumber==13&&exceptions==1&&contacts==150608&&checks==1489,"legacy service formats and mutation tests");
        display?.Complete(pageBook,folder,fields,extra);
        Lab.Log($"Services {contacts} text {updateText} numeric {protocolNumber} without-address {exceptions} check {checks}");
        Lab.Log($"Supplemental {extra} observations, {emptyPeers} unmatched optional entries");
        Lab.Log("Fields "+string.Join(" ",stats.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value)));
        Lab.Log($"Other builds {withPeers} matches {withValue} "+string.Join(" ",cells.OrderBy(p=>p.Key).Select(p=>p.Key+"="+p.Value)));
    }

    async Task ArchiveScreen(Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var original=SelectedTarget;
        var prior=plan.ToArray();
        Lab.Require(models.Length==65&&filesOnly&&!Connected,"real offline adapter, 65 models, no device");
        Navigate(Section.Library);await wait(190);
        var selected=BookSet;
        var pending=OpenArchive();
        sheet.Dismiss();
        await pending;
        Lab.Require(BookSet==selected&&!sheet.Active,"cancel while reading does not replace the guide");
        var archive=ProfileArchive.Open();
        var samples=archive.Pages.OrderByDescending(p=>p.Build=="24B156").ToArray();
        foreach(bool tablet in new[]{false,true})
        {
            var pick=samples.First(p=>p.Target.Tablet==tablet&&Handbook.Reference(p.Target)==null);
            var m=models.Single(v=>pick.Fits(v));
            theme(tablet?"dark":"light",false,false);resize(tablet?620:1160,tablet?610:812);
            await wait(140);
            Lab.Require(allModels.IsVisible&&allModels.IsEnabled&&allModels.ActualWidth>=28,
                "all models action reachable "+tablet);
            await OpenArchive();
            await wait(140);
            ComboBox PickerByName(string name)=>BookVisual<ComboBox>(sheet)
                .Single(c=>AutomationProperties.GetName(c)==name);
            var choose=PickerByName("Модель устройства в архиве");
            var list=PickerByName("Выпуск в архиве");
            foreach(PhoneModel item in choose.Items)
            {
                choose.SelectedItem=item;
                if(!list.Items.Cast<ArchivedPage>().SequenceEqual(archive.Editions(item))||
                    list.SelectedItem is not ArchivedPage current||!current.Fits(item))
                    throw new InvalidDataException("Mixed archived builds "+item.Label);
            }
            choose.SelectedItem=m;
            list.SelectedItem=pick;
            await shot(tablet?"archive-select-ipad":"archive-select-phone",1);
            var btn=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Открыть в гиде");
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,btn));
            for(int i=0;i<60&&sheet.Active;i++)await wait(65);
            await wait(225);
            Lab.Require(!sheet.Active&&bookActive.Archive&&bookActive.Pane==null&&BookSet.Target.Same(pick.Target)&&
                BookSet.Files.Length==pick.Ids.Length&&bookSource.Items.OfType<BookSource>().Count(s=>s.Archive)==1,
                "one isolated archive source with correct count "+m.Product);
            string key=tablet?"MTS_ru":"MegaFon_ru";
            BookFile(BookSet.Files.Any(f=>f.Name==key)?key:BookSet.Files[0].Name,false);
            await shot(tablet?"archive-card-ipad":"archive-card-phone",1);
            var active=BookSet;
            BookRefresh(pick.Target);
            Lab.Require(ReferenceEquals(active,BookSet)&&bookActive.Archive,
                "passive refresh preserves open archive page");
            if(tablet)
            {
                BookFile("Telekom_si",false);
                await wait(120);
                var extra=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="Другие поля файла iPadOS");
                bool HasNote(string text)=>BookVisual<TextBlock>(bookCanvas).Any(t=>t.Text==text&&t.IsVisible);
                var raw=BookSet.Find("Telekom_si")!;
                Lab.Require(!HasNote(TabletFileEntry.Limit)&&
                    TabletFileEntry.Read(BookSet.Target with{Build="different"},raw).Length==0,
                    "tablet raw file starts closed and is bound to the exact build");
                extra.BringIntoView();await wait(190);
                extra.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,extra));
                await wait(320);
                var center=Handbook.Center(FileTrace.Read(raw).Trace)!;
                Lab.Require(HasNote(TabletFileEntry.Limit)&&HasNote(center.Lookup)&&HasNote(center.Details),
                    "tablet MMS record explained without making a service claim");
                await shot("archive-file-ipad",1);
                var more=BookVisual<CheckBox>(bookCanvas).Single(b=>AutomationProperties.GetName(b).StartsWith("Показать остальные поля"));
                more.IsChecked=true;await wait(70);
                Lab.Require(HasNote(archive.Fields[12]),"tablet appendix includes explicit absences");
                more.IsChecked=false;
                extra.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,extra));
                await wait(100);
                Lab.Require(!HasNote(TabletFileEntry.Limit)&&ReferenceEquals(active,BookSet),
                    "second press collapses without changing model or source");
            }
        }
        var directory=Handbook.Markets!;
        foreach(var tag in new[]{"iPad13,10|J523AP|24C101","iPhone14,2|D63AP|22H217"})
        {
            string[] identity=Handbook.OsLibrary!.Targets.Keys.Single(s=>s.StartsWith(tag+"|",StringComparison.Ordinal)).Split('|');
            Firmware f=new(identity[0],identity[1],identity[3],identity[2]);
            var os=Handbook.EditionContext(f,Handbook.SystemFor(f))!;
            bool tablet=f.Tablet;
            theme(tablet?"light":"dark",false,false);resize(tablet?548:1180,tablet?684:830);
            RegionBrowser(f,os,directory,null);
            await wait(180);
            ActionButton Action(string name)=>BookVisual<ActionButton>(sheet)
                .Single(c=>AutomationProperties.GetName(c)==name);
            var btn=Action("Регион · С правилами");
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,btn));
            await wait(130);
            bool ShowsText(string value)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(value));
            Lab.Require(ShowsText(tablet?"Найдено файлов · 2":"1–8 из 14")&&
                (!tablet||ShowsText("Russia.bundle")&&ShowsText("Belarus.bundle")&&
                ShowsText("Выбор 5G в меню")&&!ShowsText("VoWiFi без проверки услуги")),
                "model-specific region panel "+f.Product);
            await shot(tablet?"archive-areas-ipad":"archive-areas-phone",1);
            btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,btn));
            await wait(110);
            Lab.Require(ShowsText("1–8 из 225"),"filter resets without carrying over the previous device");
            sheet.Dismiss();await wait(190);
        }
        var route=archive.Pages.OrderByDescending(p=>p.Build=="24B156").First(p=>!p.Target.Tablet&&
            Handbook.Reference(p.Target)==null&&Handbook.OsLibrary?.For(p.Target)!=null);
        var edition=archive.Show(models.Single(m=>route.Fits(m)),route);
        var record=edition.Find("MegaFon_ru")??edition.Files[0];
        ProfileRow Load(string version)
        {
            string key="probe-"+version;
            downloads.Model.Update(new(){Target=route.Target,Rows=[new(){Name=record.Name,Version=version,Key=key,State="cloud"}]});
            return downloads.Model.Row(key)!;
        }
        ActionButton Link(DependencyObject root)=>BookVisual<ActionButton>(root).Single(b=>
            AutomationProperties.GetName(b)==BeforeDownload);
        void Press(ActionButton b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        async Task Finish(ActionButton b)
        {
            for(int i=0;i<60&&!b.IsEnabled;i++)await wait(65);
            await wait(160);
            Lab.Require(b.IsEnabled,"archive lookup completes");
        }
        resize(1050,824);
        var row=Load(record.Version);
        BookForFile(downloads,row);await wait(120);
        var go=Link(bookCanvas);
        var live=BookSet;
        Lab.Require(bookActive.Pane==downloads&&live.Selected(record.Id)?.Values.Length==0,"cloud entry still separate");
        Press(go);await Finish(go);
        Lab.Require(bookActive.Archive&&BookSet.Target.Same(route.Target)&&bookKey==record.Id&&
            row.State=="cloud"&&!row.Available&&!row.Queued&&live.Selected(record.Id)?.Values.Length==0,
            "open the exact reference with no download, cache status or SIM change");
        bool blocked=false;
        try
        {
            downloads.Model.Update(new(){Target=route.Target,Rows=[new(){Name=record.Name,Version="9000.5",Key=row.Key,State="cloud"}]});
        }
        catch(InvalidDataException){blocked=true;}
        Lab.Require(blocked&&downloads.Model.Row(row.Key)==row&&row.Version==record.Version,"reject changed version on an existing row");
        BookForFile(downloads,Load("9000.5"));await wait(145);
        var wrong=Link(bookCanvas);
        Press(wrong);await Finish(wrong);
        Lab.Require(bookActive.Pane==downloads&&bookKey==record.Name+"@9000.5"&&
            BookVisual<TextBlock>(bookCanvas).Any(t=>t.Text.Contains("нет точного совпадения")),
            "no substitution when the requested package version is missing");
        row=Load(record.Version);
        BookForFile(downloads,row);await wait(125);
        Press(wrong);await wait(106);
        Lab.Require(bookActive.Pane==downloads,"inactive reference button stays inert");
        ViewProfile(downloads,row);await wait(126);
        var direct=Link(sheet);
        Lab.Require(!BookVisual<ActionButton>(sheet).Any(b=>AutomationProperties.GetName(b)=="Открыть в гиде")&&
            BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Встроенный справочник"),
            "cloud details have one unambiguous guide action");
        await shot("archive-inspector",1);
        Press(direct);await Finish(direct);
        Lab.Require(!sheet.Active&&bookActive.Archive&&bookKey==record.Id&&BookSet.Target.Same(route.Target)&&
            downloads.Model.Row("probe-"+record.Version)==row&&row.State=="cloud"&&!row.CanCompare,"inspector opens the guide only");
        foreach(string product in new[]{"iPhone17,2","iPad13,2"})
        {
            var device=models.Single(m=>m.Product==product);
            var expected=archive.Editions(device)
                .Where(x=>x.Ids.Any(i=>archive.Names[archive.Rows[i][0]]=="MegaFon_ru")).ToArray();
            var choosePage=expected.First(p=>Handbook.Reference(p.Target)==null&&Handbook.OsLibrary!.For(p.Target)!=null);
            var one=archive.Show(device,choosePage);
            if(!device.Tablet)
            {
                var centers=NearbyFiles(EligiblePeers(one,"MegaFon_ru"),archive.Fields[26]);
                int expectedCenters=one.Files.Count(f=>f.Name!="MegaFon_ru"&&Handbook.Center(FileTrace.Read(f).Trace)!=null);
                Lab.Require(centers.Length>100&&centers.Sum(g=>g.Choices.Length)==expectedCenters&&
                    centers.All(g=>g.Direct&&!g.Value.Contains("://")&&!g.Value.Contains('@')&&g.Value!="Есть"&&
                        g.Choices.All(x=>Handbook.Center(FileTrace.Read(x.File).Trace)?.Lookup==g.Value)),
                    "nearby MMS values keep the actual service and size");
                Lab.Log($"MMS search {centers.Length} different settings in {expectedCenters} profiles");
            }
            var label=one.Find("MegaFon_ru")!.Id;
            bool small=device.Tablet;
            theme(small?"dark":"light",false,false);resize(small?590:1252,small?648:850);
            SelectArchive(one,true,label);await wait(128);
            ActionButton CompareHistory()=>BookVisual<ActionButton>(bookCanvas).Single(b=>
                AutomationProperties.GetName(b)=="Сравнить выпуски");
            var inactive=CompareHistory();
            Press(inactive);
            BookFile(one.Files.First(f=>f.Name!="MegaFon_ru").Id,false);
            await Finish(inactive);
            Lab.Require(!sheet.Active&&bookKey!=label,"stale revision lookup never reopens a different file");
            BookFile(label,false);await wait(128);
            var compare=CompareHistory();
            Press(compare);
            for(int i=0;i<80&&!sheet.Active;i++)await wait(65);
            await wait(172);
            Lab.Require(sheet.Active&&!compare.IsEnabled&&
                (bool)compare.ReadLocalValue(UIElement.IsEnabledProperty),
                "history has completed, modal blocks the underlying view");
            var boxes=BookVisual<ComboBox>(sheet).Where(c=>c.SelectedItem is BookRevision).ToArray();
            Lab.Require(sheet.Active&&boxes.Length==2&&boxes[0].SelectedIndex+1==boxes[1].SelectedIndex&&
                boxes.Any(c=>((BookRevision)c.SelectedItem).Source==bookActive),"archive and adjacent release");
            var versions=boxes[0].Items.Cast<BookRevision>().ToArray();
            var ids=versions.Select(r=>r.Source!.Set.Target.Build).ToHashSet(StringComparer.Ordinal);
            Lab.Require(ids.Count==versions.Length&&expected.Length>=3&&expected.All(e=>ids.Contains(e.Build))&&
                versions.All(r=>r.Source!.Set.Target.Product==product&&r.File.Name=="MegaFon_ru"&&
                    r.File.Values.Length==31&&!r.File.Bundled&&r.Title.Contains("("+r.Source.Set.Target.Build+")")&&
                    r.Source.Set.Target.Hardware.Equals(device.Hardware,StringComparison.OrdinalIgnoreCase)&&
                    (r.Source.Archive?ArchiveStory.FromArchive(r.File):Handbook.Reference(r.Source.Set.Target)!=null)),
                 "history includes every exact release for "+product+" with no duplicates");
            var choices=versions.Where(r=>r.Source?.Archive==true).ToArray();
            boxes[0].SelectedItem=choices[0];
            boxes[1].SelectedItem=choices[^1];
            await wait(145);
            Lab.Require(choices.Length>1&&BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("Оба выпуска из архива")),
                "explicit hardware archive, "+ids.Count+" releases for "+product);
            await shot(small?"archive-history-ipad":"archive-history-phone",1);
            sheet.Dismiss();await wait(112);
            Lab.Require(ReferenceEquals(one,BookSet)&&bookKey==label&&compare.IsEnabled,"comparison does not navigate away and re-enables its button");
            ActionButton Lookup()=>BookVisual<ActionButton>(bookCanvas).Single(b=>
                AutomationProperties.GetName(b)==SurveyTitle);
            var dormant=Lookup();
            Press(dormant);
            sheet.Dismiss();await wait(140);
            Lab.Require(!sheet.Active&&BookSet==one,"survey can be closed during lookup");
            Press(Lookup());
            ComboBox? Fields()=>BookVisual<ComboBox>(sheet).SingleOrDefault(c=>AutomationProperties.GetName(c)==SurveyPicker);
            for(int i=0;i<80&&sheet.Active&&Fields()==null;i++)await wait(65);
            var fields=Fields()??throw new InvalidDataException("Field survey is unavailable");
            await wait(141);
            var names=Handbook.ForDevice(small).SelectMany(g=>g.Index).ToArray();
            var columns=fields.Items.Cast<SurveyColumn>().ToArray();
            Lab.Require(sheet.Active&&columns.Select(c=>c.Index).SequenceEqual(names)&&
                columns.All(c=>c.Same.Examined==expected.Length-1&&c.Others.Examined>0&&c.Others.Boards>1),
                "archive survey counts each supported edition of this platform except current");
            foreach(var c in columns)
            {
                fields.SelectedItem=c;
                foreach(var (side,own)in new[]{(c.Same,true),(c.Others,false)})
                {
                    if(side.Declared+side.Withheld+side.Assisted+side.Absent!=side.Examined||
                       side.Entries.Sum(x=>x.Count)!=side.Declared||
                       side.Entries.Any(x=>x.Target.Tablet!=small||(x.Target.Product==product)!=own||
                           own&&x.Target.Build==one.Target.Build||x.Count<1||
                           x.Value.Contains('@')||x.Value.Contains("://")||FieldReading.Empty(x.Value)))
                        throw new Exception($"Invalid archive cross-reference {small} {c.Index}");
                    foreach(var sample in side.Related)
                    {
                        if(sample.Count<=0||sample.Target.Tablet!=small||(sample.Target.Product==product)!=own||
                           sample.Target.Same(one.Target)||sample.Value.Contains('@')||sample.Value.Contains("://")||
                           sample.Value.Contains("Нет данных")||FieldReading.Empty(sample.Value))
                            throw new Exception("Invalid supplementary source");
                        var page=archive.Pages.Single(p=>p.Target.Same(sample.Target));
                        var id=page.Ids.Single(i=>archive.Names[archive.Rows[i][0]]=="MegaFon_ru");
                        var policy=Handbook.SystemFor(page.Target);
                        var archived=archive.Entry(id,page.Target,policy,Handbook.ContextFor(page.Target,policy));
                        var proof=FieldReading.For(archived,c.Name);
                        if((!proof.Indirect&&proof.Kind!=ReadingSource.Omitted)||sample.Source!=proof.Source||
                           sample.Value!=proof.Value||sample.Kind!=proof.Kind||sample.Path!=proof.Path||
                           sample.Edition!=page.ToString()||sample.Revision!=archived.Version)
                            throw new Exception("Survey does not match the edition");
                    }
                }
                if(!BookVisual<TextBlock>(sheet).Any(t=>t.Text==FieldReading.For(one.Selected(label)!,c.Name).Path))
                    throw new Exception("Stale field choice "+c.Name);
            }
            Lab.Require(!columns.Any(c=>c.Index==12&&c.Same.Declared>0),"SMS via Wi-Fi remains separate from calls");
            var total=columns.Sum(c=>c.Same.Assisted+c.Others.Assisted);
            Lab.Require(total>0&&columns.Any(c=>c.Same.Absent>0),"separate indirect and absent values for "+product);
            Lab.Log($"Search {product} · additional records {total}");
            var switches=columns.FirstOrDefault(c=>c.Same.Assisted>0&&c.Same.Absent>0);
            if(switches!=null)
            {
                fields.SelectedItem=switches;
                await wait(97);
                var toggle=BookVisual<CheckBox>(sheet).First(t=>AutomationProperties.GetName(t).StartsWith("Где параметр не задан"));
                var number=BookVisual<TextBlock>(sheet).Count();
                toggle.IsChecked=true;
                Lab.Require(BookVisual<TextBlock>(sheet).Count()>number,"survey shows the exact scope of omissions");
                toggle.IsChecked=false;
                Lab.Require(BookVisual<TextBlock>(sheet).Count()==number,"survey folds to the same observations");
            }
            fields.SelectedItem=columns.First(c=>c.Index==(small?9:3));
            await wait(107);
            await shot(small?"archive-survey-ipad":"archive-survey-phone",1);
            if(!small)
            {
                fields.SelectedItem=columns.First(c=>c.Index==12);await wait(88);
                await shot("archive-sms-phone",1);
            }
            sheet.Dismiss();await wait(115);
            Lab.Require(ReferenceEquals(one,BookSet)&&bookKey==label,"archive survey never changes the chosen package");
            var toggleNote=BookVisual<CheckBox>(bookCanvas).Single(t=>AutomationProperties.GetName(t)=="Пояснения");
            toggleNote.IsChecked=true;await wait(81);
            var buttons=BookVisual<ActionButton>(bookCanvas).Where(b=>
                AutomationProperties.GetName(b).StartsWith("Найти в архиве · ")).ToArray();
            int desired=small?14:12;
            Lab.Require(buttons.Length==names.Length,"one search per visible field");
            var exact=buttons.Single(b=>AutomationProperties.GetName(b)=="Найти в архиве · "+archive.Fields[desired]);
            exact.BringIntoView();await wait(216);
            Lab.Require(exact.IsVisible&&exact.ActualWidth>0,"row search reachable");
            await shot(small?"archive-hints-ipad":"archive-hints-phone",1);
            Press(exact);
            for(int i=0;i<80&&sheet.Active&&Fields()==null;i++)await wait(65);
            await wait(114);
            Lab.Require(Fields()?.SelectedItem is SurveyColumn choice&&choice.Index==desired&&
                BookVisual<ActionButton>(sheet).Count(b=>AutomationProperties.GetName(b).StartsWith("Справка к параметру · "))==1,
                "selected row, selected scope and one matching public reference");
            if(!small)
                Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("В сообщении МегаФона об авиарежиме")),
                    "Moscow operator note is separate from IMS proof");
            ActionButton ActionNamed(string name)=>BookVisual<ActionButton>(sheet)
                .Single(x=>AutomationProperties.GetName(x)==name);
            ComboBox? PickByName(string name)=>BookVisual<ComboBox>(sheet)
                .SingleOrDefault(x=>AutomationProperties.GetName(x)==name);
            var openPeers=ActionNamed(ExploreTitle);
            var chosenColumn=(SurveyColumn)Fields()!.SelectedItem;
            Press(openPeers);Press(openPeers);await wait(88);
            Lab.Require(PickByName(ExploreValue)==null&&PickByName(ExploreProfile)==null,"second click cancels the optional list");
            Press(openPeers);
            for(int i=0;i<80&&PickByName(ExploreValue)==null;i++)await wait(54);
            await wait(97);
            var values=PickByName(ExploreValue)??throw new InvalidDataException("Lookup by setting not found");
            var peers=PickByName(ExploreProfile)!;
            int directCount=0,other=0;
            var checkedFiles=new HashSet<string>();
            foreach(EvidenceList block in values.Items)
            {
                if(block.Direct)directCount+=block.Choices.Length;else other+=block.Choices.Length;
                foreach(var value in block.Choices)
                {
                    if(!checkedFiles.Add(value.File.Id)||value.File.Bundled||value.File.Name=="MegaFon_ru"||
                       !value.File.CatalogFamily!.Same(one.Target)||!ReferenceEquals(value.File,one.Selected(value.File.Id))||
                       block.Direct!=value.Reading.Direct||block.Value!=value.ShownValue||
                       !EligibleValue(value.Reading)||value.Reading!=FieldReading.For(value.File,chosenColumn.Name))
                        throw new Exception("Leaked source or invalid reading");
                }
            }
            Lab.Require(checkedFiles.Count==one.Comparable().Count(f=>f.Name!="MegaFon_ru"&&
                EligibleValue(FieldReading.For(f,chosenColumn.Name)))&&(small?directCount>0:directCount==0&&other>0),
                "reverse lookup is exhaustive and source-specific");
            Lab.Log($"Lookup {chosenColumn.Name} · directCount={directCount} · extra={other}");
            values.SelectedIndex=values.Items.Count-1;
            peers.SelectedIndex=peers.Items.Count-1;
            var wanted=(EvidenceChoice)peers.SelectedItem;
            var openSide=ActionNamed(ExploreCompare);
            openSide.BringIntoView();await wait(178);
            await shot(small?"archive-pairs-ipad":"archive-pairs-phone",1);
            Press(openSide);await wait(183);
            var both=BookVisual<ComboBox>(sheet).Where(x=>x.SelectedItem is BookRevision)
                .Select(x=>((BookRevision)x.SelectedItem).File).ToArray();
            Lab.Require(both.Length==2&&ReferenceEquals(both[0],one.Selected(label))&&ReferenceEquals(both[1],wanted.File)&&
                BookVisual<TextBox>(sheet).Any(t=>t.Text==chosenColumn.Name)&&
                BookVisual<CheckBox>(sheet).Single(c=>AutomationProperties.GetName(c)=="Только отличия").IsChecked==false,
                "exact pair with selected field including equal values");
            await shot(small?"archive-pair-ipad":"archive-pair-phone",1);
            Press(ActionNamed("К поиску"));await wait(109);
            Lab.Require(ReferenceEquals(Fields()?.SelectedItem,chosenColumn)&&ReferenceEquals(PickByName(ExploreProfile)?.SelectedItem,wanted)&&
                ReferenceEquals(one,BookSet)&&bookKey==label,"back retains row and selected comparison");
            fields=Fields()!;
            fields.SelectedItem=fields.Items.Cast<SurveyColumn>().First(x=>x.Index!=desired);await wait(99);
            Lab.Require(fields.SelectedItem is SurveyColumn nextChoice&&nextChoice.Index!=desired&&
                PickByName(ExploreProfile)==null,"changing the row detaches the old list");
            Press(openSide);await wait(77);
            Lab.Require(Fields()==fields&&PickByName(ExploreProfile)==null,"superseded pair is inert");
            sheet.Dismiss();await wait(95);
            toggleNote.IsChecked=false;await wait(87);
            Press(exact);await wait(53);
            Lab.Require(!sheet.Active&&ReferenceEquals(one,BookSet),"hidden search cannot take over the screen");
        }
        Lab.Require(filesOnly&&!Connected&&plan.SequenceEqual(prior)&&SelectedTarget==original,
            "archive leaves the disconnected device, selection and plan unchanged");
    }
}
