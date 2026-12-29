using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void CheckFieldEvidence()
    {
        CheckVersionEvidence();
        var labels=Handbook.Examples.Fields;
        var seen=new Dictionary<ReadingSource,int>();
        int cards=0,cells=0,display=0,xml=0,supplemental=0;
        var source=Handbook.Examples.Snapshots;
        int linked=0;
        foreach(var set in source.Concat(Handbook.Matches))
        {
            bool original=source.Contains(set);
            var active=Handbook.ForDevice(set.Target.Tablet).SelectMany(g=>g.Index).ToHashSet();
            foreach(var file in set.Files)
            {
                var (metadata,system)=FileTrace.Read(file);
                if(metadata==null||system==null||file.Values.Length!=31)
                    throw new Exception($"Missing basis {set.Title}/{file.Caption}");
                if(!original)continue;
                cards++;
                for(int i=0;i<31;i++)
                {
                    var r=FieldReading.For(file,labels[i]);
                    if(r.Path==""||r.Label!=labels[i]||r.Source==""||r.Detail==""||r.Value==""||
                        r.Kind==ReadingSource.Unavailable||FieldReading.Empty(r.Value)||r.Value==Handbook.Absent||
                        r.Short.Contains("Нет данных")||r.ForCopy.Contains("Нет данных")||r.ForCopy.Length==0)
                        throw new Exception($"Unresolved {set.Title}/{file.Caption} {i} {r.Source}/{r.Value}");
                    if(r.Kind==ReadingSource.Board&&metadata.Sources[i]!='b')
                        throw new Exception("Board source mismatch "+file.Name);
                    if(r.Indirect&&!r.Short.Contains(r.Source))throw new Exception("Missing context "+r.Path);
                    if(r.Direct&&r.Value!=file.Values[i])throw new Exception("Substituted observation "+file.Name);
                    if(r.Kind==ReadingSource.Companion&&r.Path.StartsWith("carrier.ims"))xml++;
                    if(active.Contains(i))display++;
                    if(r.Secondary.Length>0)linked++;
                    if(r.Kind==ReadingSource.Conditional)supplemental++;
                    cells++;seen[r.Kind]=seen.GetValueOrDefault(r.Kind)+1;
                }
            }
        }
        foreach(var (sourceType,n) in seen)Lab.Log($"Origin {sourceType} {n}");
        Lab.Log($"Linked settings {linked}");
        Lab.Log($"Profile evidence rows {cards} values {cells} visible {display} wlan {xml} apn {supplemental}");
        Lab.Require(cards==12183&&cells==377673&&display==363967&&xml==210&&supplemental==5126,"all embedded rows and per-device witnesses");
        var data=source.First(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24C69");
        var special=data.Find("2degrees_nz")!;
        var regular=data.Find("MobiCom_mn")!;
        var example=data.Find("Cellcom_LTE_US")!;
        var sister=data.Find("Vodafone_hu")!;
        var earlier=source.Single(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24B156");
        var references=Handbook.Manual;
        var phoneSlots=Enumerable.Range(0,31);
        var tabletSlots=Handbook.ForDevice(true).SelectMany(r=>r.Index).OrderBy(n=>n);
        foreach(bool pad in new[]{false,true})
        {
            string tag=pad?"iPad":"iPhone";
            var assignedFields=references.FieldLinks.Where(x=>x.Platform==tag&&x.Name=="").SelectMany(x=>x.Fields).OrderBy(i=>i);
            Lab.Require(assignedFields.SequenceEqual(pad?tabletSlots:phoneSlots),"one public reference per visible field");
        }
        Lab.Require(references.FieldLinks.Length==805&&references.FieldLinks.Count(x=>x.Highlight)==763&&
            references.FieldLinks.Where(x=>x.Travel).Select(x=>x.Name).Distinct().Count()==12&&
            references.FieldLinks.All(group=>
            references.Sources.GetValueOrDefault(group.Source)?.Allowed==true),"allowlisted operator and Apple references");
        var native=earlier.Find("Tele2_ru")!;
        var speech=FieldReading.For(native,labels[6]);
        var talk=FieldReading.For(native,labels[18]);
        var sim=FieldReading.For(earlier.Find("MobiCom_mn")!,labels[18]);
        var fixedNetwork=FieldReading.For(earlier.Find("MegaFon_ru")!,labels[18]);
        Lab.Require(speech.Kind==ReadingSource.Omitted&&speech.Detail.Contains("В гиде проверены все примеры этого профиля")&&
            speech.Detail.Contains("225 региональных файлах")&&speech.Secondary=="t2 · есть услуга VoLTE"&&
            talk.Kind==ReadingSource.Omitted&&talk.Secondary=="t2 · до 6 участников"&&
            references.SourceFor(native,false,18)?.Url.EndsWith("/article/conference-call")==true&&
            references.SourceFor(native with{Bundled=true},false,18)?.Category=="Apple"&&
            sim.Direct&&sim.Detail.Contains("шаблон с кодами")&&fixedNetwork.Direct&&
            fixedNetwork.Detail.Contains("фиксированными кодами"),"a published service and a server declaration are independent");
        var firstMms=FieldReading.For(native,labels[26]);
        var secondMms=FieldReading.For(earlier.Find("MegaFon_ru")!,labels[26]);
        Lab.Require(firstMms.Direct&&firstMms.Secondary.StartsWith("http://mmsc.tele2.ru")&&
            firstMms.Detail.Contains("MaxMessageSize")&&secondMms.Secondary.StartsWith("http://mmsc:8002")&&
            !firstMms.ForCopy.Contains("://")&&!secondMms.ForCopy.Contains("://"),
            "checked public MMSC routes are visible and never leaked as links in diagnostics");
        var centers=new ProfileComparison(native,earlier.Find("MegaFon_ru")!);
        var centerField=centers.Groups.SelectMany(g=>g.Items).Single(x=>x.Name==labels[26]);
        Lab.Require(!centerField.Changed&&centers.VisibleChange(centerField)&&
            centers.Filter(true,new("mmsc.tele2.ru")).SelectMany(g=>g.Items).Contains(centerField),
            "different confirmed centers are searchable regardless of the common presence flag");
        var otherCarrier=earlier.Find("MegaFon_ru")!;
        var option=earlier.Find("MobiCom_mn")!;
        var three=new ProfileTrio(native,[otherCarrier,option],0,1);
        var centerRow=three.Rows(0,1).Single(r=>r.Label==labels[26]);
        var readCenter=three.Read(centerRow,0,1);
        Lab.Require(readCenter.Delta&&!readCenter.DifferentCenter(0)&&readCenter.DifferentCenter(1)&&
            readCenter.DifferentCenter(2),"MMSC is highlighted for each changed column");
        foreach(bool tableCopy in new[]{true,false})
        {
            string duo=ComparisonText.Format("Гид",native.Caption,otherCarrier.Caption,"Проверка","Гид",
                [new("MMS",[centerField])],tableCopy,native,otherCarrier);
            string trioText=three.Export("Гид",0,1,[centerRow],tableCopy);
            foreach(string clip in new[]{duo,trioText})
                Lab.Require(clip.Contains("адрес А · 1\u202f048\u202f576 Б")&&clip.Contains("адрес Б · 307\u202f200 Б")&&
                    !clip.Contains("://")&&!clip.Contains("mmsc",StringComparison.OrdinalIgnoreCase)&&!clip.Contains("одинаково"),
                    "MMSC limits and unequal addresses without private links "+tableCopy);
            Lab.Require(trioText.Contains("адрес В · 307\u202f200 Б"),"equal limit never implies equal address");
        }
        var samples=source.SelectMany(s=>s.Files).ToArray();
        Lab.Require(samples.Count(f=>FileTrace.Read(f).Trace?.Notes!=null)==12044,
            "supplemental settings preserved on 12044 records including six bundled iPhone profiles");
        var modem=FieldReading.For(otherCarrier,labels[15]);
        var roaming=FieldReading.For(option,labels[15]);
        Lab.Require(modem.Detail.Contains("Лимит подключений по Bluetooth в профиле — 5")&&
            modem.Detail.Contains("адрес сайта и номер для связи")&&
            roaming.Detail.Contains("Лимит подключений по Bluetooth в профиле — 5")&&
            !roaming.Detail.Contains("адрес сайта")&&!roaming.Detail.Contains("номер для связи")&&
            !modem.ForCopy.Contains("Bluetooth")&&!modem.Detail.Contains("://")&&
            FieldReading.For(otherCarrier,labels[14]).Detail.Contains("AllowAttachAPNEditing")&&
            !FieldReading.For(option,labels[14]).Detail.Contains("AllowAttachAPNEditing"),
            "Bluetooth is scoped to the modem, no contacts copied and no APN authority inferred");
        Lab.Require(FieldReading.For(otherCarrier,labels[0]).Detail.Contains("3XX, 4XX, 5XX, 6XX")&&
            FieldReading.For(option,labels[0]).Detail.Contains("403, 500, 503, 380")&&
            !FieldReading.For(option,labels[17]).Detail.Contains("403, 500")&&
            FieldReading.For(earlier.Find("Ufone_pk")!,labels[0]).Detail.Contains("нестандартная запись"),
            "SIP fallback at call setup is separate from ongoing calls, unusual tokens are identified");
        foreach(var file in new[]{native,otherCarrier,option})
            Lab.Require(FieldReading.For(file,labels[3]).Help.Split("IMS не означает принудительный Wi-Fi.").Length==2,
                "one explanation of priority per tooltip");
        string rich="1|"+new string('-',31)+"|||||0=on|B3-----D2----1M1-----T------T2-----t3-1---";
        string noBits="A"+new string('-',39);
        string header="1|"+new string('-',31)+"|||||||";
        string combo="A0100111---0-------------------111---11-.l5.640.s7200.20000.s15000.60.2.-380,3XX,403,503";
        var check=FileTrace.Parse(header+combo)?.Notes;
        Lab.Require(check!=null&&check.Describe(12).Contains("RCS по умолчанию — нет")&&
            check.Describe(12).Contains("переключатель RCS — да")&&check.Describe(12).Contains("SupportsE2EE) — нет")&&
            check.Describe(15).Contains("значение в списке")&&check.Describe(25).Contains("640 байт")&&
            check.Describe(0).Contains("7200 с")&&check.Describe(13).Contains("20000 мс")&&check.Describe(18).Contains("15000 мс")&&
            check.Describe(22).Contains("NRCA")&&check.Describe(30).Contains("TransferSIMService")&&
            check.Describe(30).Contains("SIM на eSIM — нет")&&check.Describe(30).Contains("отдельно")&&
            check.Describe(NetworkNotes.AirplaneRow).Contains("авиарежима — нет")&&check.Describe(27)=="",
            "supplemental trace contract and exact language including explicit false");
        var guarded=option with{FieldBasis=header+combo};
        Lab.Require(FieldReading.For(guarded,ProfileAttribute.Airplane).Detail.Contains("авиарежима — нет")&&
            FieldReading.For(guarded,labels[12]).Detail.Contains("RCS по умолчанию")&&
            !FieldReading.For(guarded,labels[11]).Detail.Contains("RCS по умолчанию")&&
            ProfileAttribute.Airplane!=labels[12]&&
            FileTrace.Parse(rich+"|"+combo) is {Notes:not null,SimRules:not null,AccessRules.Length:>0}&&
            FileTrace.Parse(rich)?.Notes==null&&FileTrace.Parse(header+noBits+".n0.......")!=null,
            "old IP and SIM information preserved, new notes require the optional section");
        foreach(var brokenNote in new[]{"",noBits+"........",noBits+".n01.......",noBits+".l-1.......",
                noBits+".n256.......",noBits+"..65536......",noBits+"...86401.....",noBits+"....600001....",
                noBits+".....s0003...",noBits+"......3601..",noBits+".......5.",noBits+"........invite",
                noBits+"........+380",noBits+"........3XX,",noBits+"........4xx",noBits+"........000",
                noBits+"........200",noBits+"........400\n",noBits+"........5XX,-",noBits+"........5XX,100100",
                combo+"|",combo.Replace("111---","010---"),combo.Replace("A01","B01"),combo.Replace("A01","A1"),
                combo.Replace("7200","٧٢٠٠"),combo.Replace("15000","secret")})
            Lab.Require(FileTrace.Parse(header+brokenNote)==null,"reject untrusted or non-canonical service annotations");
        var network=FieldReading.For(otherCarrier,labels[15]);
        Lab.Require(network.Detail.Contains("APN раздачи — IPv4 и IPv6, роуминг — IPv4.")&&
            !network.Detail.Contains("AttachAPN")&&network.Value==otherCarrier.Values[15]&&
            FieldReading.For(otherCarrier,labels[14]).Detail.Contains("APN интернета — IPv4 и IPv6")&&
            FieldReading.For(earlier.Find("Vodafone_hu")!,labels[14]).Detail.Contains("APN интернета — IPv4."),
            "protocol masks refer to each service, including home and roaming, never replace APN names");
        var trioRules=FileTrace.Parse(rich);
        var shared=AccessProtocols.Describe(trioRules,15);
        var internet=AccessProtocols.Describe(trioRules,14);
        Lab.Require(trioRules?.SimRules?[0]=="Включено"&&shared.Contains("маски IP не указаны в этом варианте / IPv6")&&
            shared.Contains("configuration — IPv4 и IPv6, роуминг — IPv4")&&!shared.Contains("AttachAPN")&&
            internet.Contains("APN интернета — IPv6, XLAT464 вкл.")&&internet.Contains("список AttachAPN")&&
            AccessProtocols.Describe(trioRules,25).Contains("APN для MMS — IPv4.")&&AccessProtocols.Describe(trioRules,2)=="",
            "different tuples are preserved and mixed evidence stays local to the same role");
        foreach(string brokenPolicy in new[]{"","D1-","C1-----","D------","D4-----","Dx----2","D1-----D1-----","A1-----B1-----",
                "D1-----B------","D1-----|t3-----","T----1r","T------D1-----","username=x",new string('x',175)})
            Lab.Require(FileTrace.Parse("1|"+new string('-',31)+"||||||"+brokenPolicy)==null,"no unbounded or ambiguous policy fields");
        var unusual=FileTrace.Parse("1|"+new string('-',31)+"||||||T0-x---");
        Lab.Require(AccessProtocols.Describe(unusual,15).Contains("версия IP не определяется")&&
            !AccessProtocols.Describe(unusual,15).Contains("IPv4"),"unknown numeric values are never mapped to IPv4");
        var same=ComparisonText.Values(labels[26],(native,"Есть"),(otherCarrier,"Есть"),(native,"Есть"));
        Lab.Require(same[0]==same[2]&&same[0]!=same[1],"alias reuse within one comparison only");
        var absent=ComparisonText.Values(labels[26],(native with{FieldBasis=null},"Есть"),(null, "http://intranet.invalid"));
        Lab.Require(!absent[0].Contains("адрес А")&&absent[1]=="Скрыто","no inferred alias with no evidence");
        string z=new string('-',26)+"p----";
        FileTrace? Code(string token)=>FileTrace.Parse("1|"+z+"|"+token+"|||");
        var allEndings=new[]{"WiFiCall","WiFi","Wi-Fi","WLAN Call","WiFi Call","VoWiFi","WiFi Calling"};
        for(int n=0;n<allEndings.Length;n++)
        {
            var item=Code("W"+(n+1));
            Lab.Require(item?.WifiSuffix==allEndings[n]&&item.Tags.SetEquals(["suffix"])&&
                FieldSupport.Companion(item,16)?.Value==allEndings[n]&&
                FieldSupport.Companion(item,13)==null,"literal Wi-Fi suffix only in its own row");
        }
        foreach(string malformed in new[]{"W0","W8","W01","W4,W3","suffix,W2","W1,suffix",
            "X----","X1","X1114","X11111","X1--1,X0111","stack,X100-","X100-,stack",
            "L","Lq","Lw,Ls","Lw,wb","swb,Lw"})
            Lab.Require(Code(malformed)==null,"ambiguous or malformed field record "+malformed);
        FileTrace? Lists(string token,string? sketch=null)=>FileTrace.Parse("1|"+(sketch??new string('p',31))+"|"+token+"|||");
        var demoLists=Lists("amr,C1,D001--,msg,-sms2,-sms3,+sms4,P300004");
        Lab.Require(demoLists is {OnlyAmr:true,SmsDomains:"001--",Access:{Roles:3,Primary:0,Options:4}}&&
            demoLists.Tags.SetEquals(["amr","clist","domains","msg","-sms2","-sms3","+sms4","routes3"])&&
            FieldSupport.ListFacts(demoLists,12).Contains("GSM выкл., UMTS выкл., LTE вкл.")&&
            FieldSupport.ListFacts(demoLists,6).Contains("PayloadTypeItem")&&
            FieldSupport.ListFacts(demoLists,25).Contains("в configuration — 4")&&
            FieldSupport.Absence(demoLists,25,"other").EndsWith("0 из 4")&&
            FieldSupport.Absence(demoLists,14,"other")=="other"&&
            FieldSupport.ListFacts(demoLists,20)==""&&FieldSupport.ListFacts(null,14)=="",
            "literal codec, independent SMS flags and enumerated APNs stay separate");
        Lab.Require(Lists("R140")?.Access is {Roles:1,Primary:64,Options:0}&&
            Lists("P740200")?.Access is {Roles:7,Primary:64,Options:512}&&
            Lists("R302")?.Tags.SetEquals(["roles3"])==true&&Lists("clist,domains,roles1")?.Access==null,
            "APN count bounds, no guesses in historical traces");
        foreach(string badList in new[]{"R701","R100","R141","R1FF","R1a","R10A","P310000","P100201","R304,P200002",
            "roles3,R201","P200001,routes2","P200001,techonly","cap,R203","D001--","D---1-,msg","D-----,msg",
            "D0--11,msg,+sms2,+sms5,+smse","D--0--,msg,-sms4,+sms2","D--0--,msg,-sms4,domains","amr,C2","amr,C1,clist",
            "C1","amr,amrwb,C1","pcmu,C1,amr"})
            Lab.Require(Lists(badList)==null,"ambiguous or malformed record "+badList);
        Lab.Require(Code("R201")==null&&Code("P301002")==null&&Code("C1,amr")==null,"same source required for the marker");
        var separate=Code("W4,X10-1,Ls");
        Lab.Require(separate is {EvsRate:true,Xcap:"10-1",WifiSuffix:"WLAN Call"}&&
            separate.Tags.SetEquals(["stack","suffix","swb"])&&Code("Lw")?.Tags.SetEquals(["wb"])==true&&
            FieldSupport.XcapFacts(separate).Contains("ожидание вызова — нет")&&
            FieldSupport.XcapFacts(separate).Contains("запрет вызовов — да")&&
            !FieldSupport.XcapFacts(separate).Contains("скрытие номера")&&
            FieldSupport.XcapFacts(Code("stack"))==""&&Code("suffix,wb") is {EvsRate:false,WifiSuffix:""},
            "partial data, old vocabulary and absent features stay independent");
        var suffix=FieldReading.For(earlier.Find("Hutchison_at")!,labels[16]);
        var full=FieldReading.For(earlier.Find("TMobile_nl")!,labels[16]);
        var rate=FieldReading.For(earlier.Find("Unicom_hk")!,labels[6]);
        Lab.Require(suffix.Kind==ReadingSource.Companion&&suffix.Path=="WiFiOperatorNameSuffix"&&
            suffix.Value=="WLAN Call"&&suffix.Short=="Суффикс · WLAN Call"&&
            full.Direct&&full.Value=="WLAN Call"&&full.Detail.Contains("«WiFiCall»")&&
            !rate.Direct&&rate.Detail.Contains("EVSHardBrLimit")&&rate.Detail.Contains("5,9–24,4")&&
            rate.Detail.Contains("не подтверждает использование EVS"),"suffix is not the whole name and a limit is not the codec");
        var frenchIsland=earlier.Find("Vini_pf")!;
        var share=FieldReading.For(frenchIsland,labels[15]);
        var simly=earlier.Find("Simly")!;
        var roamingSim=FieldReading.For(simly,labels[27]);
        var hotspot=FieldReading.For(simly,labels[15]);
        Lab.Require(simly.International==true&&roamingSim.Kind==ReadingSource.Omitted&&
            roamingSim.Secondary.StartsWith("Simly ·")&&roamingSim.Detail.Contains("нет телефонного номера")&&
            references.OperatorReference(simly,false,27)?.Travel==true&&
            references.OperatorReference(simly with{Bundled=true},false,27)==null&&
            references.OperatorReference(simly,true,27)==null&&
            references.OperatorReference(simly with{Name="SIMLY"},false,27)==null&&
            references.OperatorReference(simly with{International=null},false,27)?.Travel==true&&
            !hotspot.Direct&&hotspot.Detail.Contains("разрешает делиться подключением")&&
            references.SourceFor(simly,false,15)?.Url.Contains("/9823958-")==true,
            "same travel provider only, international hint does not become an APN or a local phone number");
        var rogers=earlier.Find("Rogers_ca")!;
        Lab.Require(FieldReading.For(rogers,labels[3]).Detail.Contains("в Канаде")&&
            !FieldReading.For(native,labels[3]).Detail.Contains("Rogers")&&
            FieldReading.For(earlier.Find("Tele2_kz")!,labels[12]).Detail.Contains("Tele2 Казахстан")&&
            !FieldReading.For(native,labels[12]).Detail.Contains("Казахстан"),
            "foreign service descriptions stay with the native provider");
        var smsHome=FieldReading.For(earlier.Find("MegaFon_ru")!,labels[12]);
        var smsTravel=FieldReading.For(earlier.Find("MobiCom_mn")!,labels[12]);
        Lab.Require(smsHome.Detail.Contains("SupportedDomains — LTE выкл.")&&
            smsTravel.Detail.Contains("SupportedDomains — GSM выкл., UMTS выкл., LTE вкл.")&&
            !smsHome.Direct&&!smsTravel.Direct&&
            !FieldReading.For(native,labels[12]).Detail.Contains("SupportedDomains — "),
            "carrier LTE and SMS domains, no fabricated Wi-Fi flag");
        var amr=earlier.Find("Claro_br")!;
        Lab.Require(FieldReading.For(amr,labels[6]).Value=="В списке только AMR"&&
            FieldReading.For(amr,labels[6]).Detail.Contains("PayloadTypeItem"),"single closed AMR record");
        var oneLine=earlier.Find("Vodafone_hu")!;
        var hungary=FieldReading.For(oneLine,labels[3]);
        var publicNetwork=Handbook.Manual.Sources["oneWifi"];
        Lab.Require(share.Kind==ReadingSource.Omitted&&share.Secondary=="У Vini · APN internet"&&
            share.Detail.Contains("Французской Полинезии")&&
            hungary.Direct&&hungary.Value=="IMS"&&hungary.Detail.Contains("One в Венгрии")&&
            references.SourceFor(oneLine,false,3)==publicNetwork&&publicNetwork.Category=="Операторы"&&
            publicNetwork.Allowed&&!(publicNetwork with{Url=publicNetwork.Url+"?next=1"}).Allowed&&
            !(publicNetwork with{Url="https://www.one.hu.example.org/"}).Allowed&&
            references.OperatorReference(oneLine with{Bundled=true},false,3)==null&&
            references.OperatorReference(oneLine with{International=true},false,3)==null&&
            references.OperatorReference(oneLine,true,3)==null,"literal fields and service terms are independent and scoped");
        var air=source.First(s=>s.Target.Product=="iPad13,2");
        foreach(var file in air.Files)
        foreach(int slot in new[]{7,8,9,10})
        {
            var reading=FieldReading.For(file,labels[slot]);
            if(!reading.Detail.Contains("Меню 5G на нём искать не нужно")||
               reading.Detail.Contains("собственной SIM указана услуга «5G»")||
               reading.Kind==ReadingSource.Omitted&&reading.Value!="iPad без 5G")
                throw new Exception("Inapplicable 5G advice on an LTE iPad");
        }
        Lab.Require(Handbook.Manual.OperatorReference(air.Find("Telia_dk")!,true,14)?.Source=="norlysApn"&&
            Handbook.Manual.OperatorReference(air.Find("Telia_dk")!,true,25)==null,"iPad instructions have their own scope");
        Lab.Require(Code("mms,Z00")==null&&Code("Z00,Z01")==null&&Handbook.Center(Code("Z00"))!=null&&
            Handbook.Center(Code("Zzz"))==null&&Handbook.Center(Code("mms"))==null&&
            FileTrace.Parse("1|"+new string('-',31)+"|Z00|||")==null&&
            !new MessageCenter("http://secret@host.test",0,0,0,0,false).Valid&&
            !new MessageCenter("https://mmsc.test/path?tag=1",0,0,0,0,false).Valid,
            "old, forged, conflicting and out-of-scope center indices fail closed");
        var none=FieldReading.For(native,labels[29]);
        var without=FieldReading.For(earlier.Find("Sasktel_ca")!,labels[29]);
        var both=FieldReading.For(earlier.Find("Sky_ie")!,labels[29]);
        Lab.Require(none.Kind==ReadingSource.Omitted&&none.Value.Contains("none")&&none.Detail.Contains("«none»")&&
            without.Kind==ReadingSource.Omitted&&without.Value.Contains("Тип IMAP")&&without.Detail.Contains("«IMAP»")&&
            both.Direct&&both.Value=="Есть"&&both.Detail.Contains("«none»")&&both.Detail.Contains("проверен отдельно"),
            "service choice and account block can coexist, be absent, or differ");
        var testTablet=source.First(s=>s.Target.Tablet&&s.Target.Build=="24C69");
        var german=earlier.Find("1and1_de")!;
        var five=FieldReading.For(german,labels[19]);
        var kiwi=testTablet.Find("2degrees_nz")!;
        var tabletFive=FieldReading.For(kiwi,labels[10]);
        Lab.Require(five.Kind==ReadingSource.Omitted&&five.Detail.Contains("собственной SIM")&&
            five.Detail.Contains("нельзя установить поддержку VoNR")&&
            FieldContext.ReadingLink(german,19,five)?.Network.Article=="108048"&&
            FieldContext.ReadingLink(german with{Bundled=true},19,five)==null&&
            FieldContext.ReadingLink(german with{International=true},19,five)==null&&
            FieldContext.ReadingLink(german,19,five with{Kind=ReadingSource.File})==null&&
            FieldContext.ReadingLink(kiwi,10,tabletFive)?.Network.Article=="106344"&&
            FieldContext.ReadingLink(kiwi,19,tabletFive)==null,
            "positive offers are scoped to the exact device, user network and evidence type");
        var homeMts=earlier.Find("MTS_ru")!;
        var homeMega=earlier.Find("MegaFon_ru")!;
        Lab.Require(FieldReading.For(native,labels[12]).Detail.Contains("исключает iPhone")&&
            FieldReading.For(homeMega,labels[12]).Detail.Contains("авиарежиме")&&
            FieldReading.For(homeMts,labels[12]).Detail.Contains("SMSoIP")&&
            FieldReading.For(homeMts,labels[13]).Detail.Contains("запроса остатка")&&
            firstMms.Detail.Contains("http://mms ")&&firstMms.Secondary.StartsWith("http://mmsc.tele2.ru")&&
            references.SourceFor(native,false,26)?.Url.EndsWith("iphone14-tethering-setup")==true&&
            references.SourceFor(homeMega,false,12)?.Url=="https://t.me/megafon_online/2068"&&
            new GuideLink("x","https://t.me/megafon_online/2068?extra=1").Allowed==false&&
            references.SourceFor(homeMega,true,12)==null&&
            FieldContext.Declaration(native with{Bundled=true},12)=="",
            "operator instructions never replace the automatic setting or cross device families");
        var turkish=earlier.Find("Vodafone_tr")!;
        var armenian=earlier.Find("MTS_am")!;
        var ordinary=earlier.Find("MobiCom_mn")!;
        var primary=FieldReading.For(turkish,labels[2]);
        var counterpart=FieldReading.For(armenian,labels[2]);
        var standard=FieldReading.For(ordinary,labels[2]);
        Lab.Require(primary.Detail.Contains("Оба раздела совпадают с настройками MTS_ru")&&
            counterpart.Detail.Contains("Полного совпадения")&&
            standard.Detail.Contains("есть в Default.bundle этой сборки")&&
            !FieldReading.For(ordinary with{SystemBasis=null},labels[2]).Detail.Contains("есть в Default.bundle этой сборки")&&
            !FieldReading.For(testTablet.Find("MTS_ru")!,labels[2]).Detail.Contains("IKE")&&
            !primary.ForCopy.Contains("ChildSAs")&&!standard.ForCopy.Contains("ChildSAs"),
            "public connection settings are separate from successful registration, system and diagnostics");
        Lab.Require(Code("Tmm,tech")==null&&Code("Tmm,Txx")==null&&Code("Tss")==null&&
            Code("Txx")?.Tags.SetEquals(["tech"])==true&&Code("T--")?.ConnectionId=="--"&&
            ServiceFacts.Connection(turkish,Code("tech"),true)==""&&
            ServiceFacts.Connection(turkish,Code("Txm"),true).Contains("Раздел ChildSAs")&&
            ServiceFacts.Connection(turkish,Code("Tx-"),true).Contains("ChildSAs отсутствует"),
            "complete, partial and legacy transport evidence never impersonate each other");
        Lab.Require(primary.Detail.Contains("в обоих разделах AES-128")&&
            counterpart.Detail.Contains("в обоих разделах AES-128")&&
            !primary.Detail.Contains("В общих настройках iOS (EncryptionAlgorithm)")&&
            FieldReading.For(homeMega,labels[2]).Detail.Contains("в обоих разделах AES-256")&&
            standard.Detail.Contains("В общих настройках iOS (EncryptionAlgorithm)")&&
            standard.Detail.Contains("для ChildSAs — AES-128 и AES-256")&&
            !standard.Detail.Contains("В профиле (EncryptionAlgorithm)")&&
            !standard.ForCopy.Contains("AES-")&&!primary.ForCopy.Contains("AES-")&&
            !FieldReading.For(ordinary with{SystemBasis=null},labels[2]).Detail.Contains("AES-")&&
            !ServiceFacts.Connection(turkish,Code("Txx"),true).Contains("AES-")&&
            ServiceFacts.Connection(turkish,Code("TBC"),true).Contains("для IKE AES-256, для ChildSAs AES-128 и AES-256")&&
            ServiceFacts.Connection(turkish,Code("TAB"),true).Contains("для IKE AES-128, для ChildSAs AES-256")&&
            Code("TXx")==null&&Code("TAB,TBC")==null,"declarations stay separate from defaults, summaries and older metadata");
        var turk=testTablet.Find("AVEA_tr")!;
        var plan=FieldReading.For(turk,labels[30]);
        const string tabletService="Apple · у оператора есть eSIM для iPad";
        Lab.Require(plan.Kind==ReadingSource.Omitted&&plan.Secondary=="eSIM · варианты подключения"&&
            plan.Detail.Contains(tabletService)&&plan.Detail.Contains("статья 101586")&&
            FieldContext.Citation(turk,30,tabletService)?.Network.Article=="101586"&&
            FieldContext.Citation(turk,6,tabletService)==null&&
            FieldContext.Citation(turk with{Bundled=true},30,tabletService)==null&&
            references.SourceFor(turk,true,30)?.Url=="https://support.apple.com/en-us/119577"&&
            FieldReading.For(testTablet.Find("MTS_ru")!,labels[30]).Secondary.Contains("одна сеть")&&
            FieldReading.For(testTablet.Find("MegaFon_ru")!,labels[30]).Secondary.Contains("несколько сетей"),
            "iPad references are platform specific, and network criteria are retained");
        var planePhone=earlier.Find("Zain_sa")!;
        var planePad=testTablet.Find("Zain_sa")!;
        var ePhone=FieldReading.For(planePhone,labels[30]);
        var ePad=FieldReading.For(planePad,labels[30]);
        Lab.Require(references.SourceFor(planePhone,false,30)?.Url=="https://support.apple.com/en-us/101569"&&
            ePhone.Detail.Contains("быстрый перенос с другого iPhone")&&!ePad.Detail.Contains("быстрый перенос")&&
            ePad.Detail.Contains("от 23.12.2026 для iPad")&&
            references.OperatorReference(planePhone with{Bundled=true},false,30)==null&&
            references.OperatorReference(planePhone with{International=true},false,30)==null&&
            references.OperatorReference(planePhone with{Name="Zain_sa2"},false,30)==null&&
            references.OperatorReference(planePhone,false,29)==null,"eSIM methods require the exact platform, operator and scope");
        Lab.Require(FieldReading.For(native,labels[23]).Detail.Contains("24 часа")&&
            FieldReading.For(native,labels[30]).Detail.Contains("новый QR-код")&&
            FieldReading.For(earlier.Find("MegaFon_ru")!,labels[30]).Detail.Contains("личном кабинете")&&
            FieldReading.For(earlier.Find("Cyta_cy")!,labels[17]).Detail.Contains("уже начатого разговора")&&
            FieldReading.For(earlier.Find("MTN_ng")!,labels[6]).Detail.Contains("В перечне Apple нет отметки VoLTE")&&
            FieldReading.For(earlier.Find("Oi_BrT_br")!,labels[6]).Detail.Contains("2022 году"),
            "regional and historical references preserve the limits of each claim");
        var future=native with{Observed=null,SystemBasis=null,CatalogFamily=earlier.Target with {Build="99A999"}};
        var badFamily=native with{CatalogFamily=source.First(s=>s.Target.Tablet).Target};
        Lab.Require(FieldContext.History(future,6).Contains("17 из 17")&&
            FieldContext.History(badFamily,6)==""&&FieldContext.Declaration(badFamily,6)==""&&
            FieldContext.History(future with{Bundled=true},6)==""&&
            !FieldReading.For(future,labels[6]).Detail.Contains("225 региональных"),
            "catalogue history can be used without importing another version's OS evidence");
        int filesChecked=0;
        foreach(var release in source.Concat(Handbook.Matches))
        {
            var set=release.Files.First();
            var observer=set.Observed??throw new InvalidOperationException("survey missing observation");
            var survey=observer.Survey??throw new InvalidOperationException("survey missing");
            var area=set.SystemBasis!;
            Lab.Require(survey.ValidFor(area,observer.Regions,observer.Tablet)&&
                !(survey with{General="?"}).ValidFor(area,observer.Regions,observer.Tablet)&&
                !(survey with{Count=8}).ValidFor(area,observer.Regions,observer.Tablet)&&
                !(survey with{General=new string('-',31)}).ValidFor(area,observer.Regions,observer.Tablet),
                "scope, declarations and identity agree with the OS flags");
            filesChecked+=survey.Count+1;
        }
        Lab.Require(filesChecked==8151,"each OS and territory, counted per release");
        var cy=FieldReading.For(data.Find("MTN_cy")!,labels[16]);
        Lab.Require(cy.Kind==ReadingSource.Omitted&&cy.Secondary.EndsWith(" · epic")&&cy.Help.Contains("CarrierName")&&
            FieldReading.For(regular,labels[16]).Display.EndsWith(" · MobiCom")&&
            FieldReading.For(sister,labels[16]).Secondary.EndsWith(" · One HU")&&
            FieldReading.For(earlier.Find("Vodafone_hu")!,labels[16]).Secondary.EndsWith(" · vodafone HU")&&
            !FieldReading.For(regular,labels[16]).Direct,"Apple carrier names are per file, not calls observed on a SIM");
        Lab.Require(Handbook.BaseName(FileTrace.Parse("1|"+new string('-',31)+"|tech|||"))==""&&
            FieldSupport.OtherExamples(regular,false,-1)=="","no index, negative index");
        foreach(string fake in new[]{"brand0004","brand9999","brand4,brand5","brand-1","brandAK","brand"})
            Lab.Require(Handbook.BaseName(FileTrace.Parse("1|"+new string('-',31)+"|"+fake+"|||"))=="","brand format guard");
        var on=FieldReading.For(data.Find("TMobile_Germany")!,labels[19]);
        var off=FieldReading.For(data.Find("Viettel_vn")!,labels[19]);
        Lab.Require(on.Kind==ReadingSource.Omitted&&off.Kind==ReadingSource.Omitted&&
            on.Secondary=="Поддержка VoNR, Переключатель VoNR · вкл."&&
            off.Secondary=="Поддержка VoNR, Переключатель VoNR · выкл.","separate default and switch flags");
        FileTrace Signals(string csv)=>FileTrace.Parse("1|"+new string('-',31)+"|"+csv+"|||")!;
        Lab.Require(ServiceFacts.MailType(Signals("vno,vim"))==""&&ServiceFacts.MailType(Signals("vvm"))==""&&
            ServiceFacts.MailType(Signals("vno"))=="none"&&ServiceFacts.MailType(Signals("vim"))=="IMAP",
            "ambiguous and legacy tags never give an explicit mail type");
        var modes=Signals("widem8,wides012,narrowm7,narrows0247,+srvcc,regcount10");
        string audio=ServiceFacts.Describe(modes,6);
        Lab.Require(audio.Contains("AMR-WB — 8.")&&audio.Contains("AMR-NB — 0, 2, 4, 7.")&&
            ServiceFacts.Describe(modes,17).Contains("SRVCC")&&ServiceFacts.Describe(modes,27).Contains("10."),
            "canonical audio modes, service-number count and registration, without raw identifiers");
        Lab.Require(ServiceFacts.Describe(Signals("narrows8,widem2,widem7,wides20"),6)==""&&
            ServiceFacts.Describe(Signals("regcount22"),27)==""&&
            ServiceFacts.Describe(Signals("regcount1,regcount2"),27)=="","invalid lists are not evidence");
        Lab.Require(FileTrace.Parse("1|"+new string('-',31)+"|"+string.Join(",",Enumerable.Range(0,65).Select(n=>"t"+n))+"|||")==null,
            "tag budget bounded even for short values");
        Lab.Require(FieldSupport.Companion(Signals("-uims"),13)?.Value=="Выключено"&&
            FieldSupport.Companion(Signals("+uims"),13)?.Path=="IMSConfig.ussdEnabled"&&
            FieldSupport.Companion(Signals("+uims"),12)==null,"alternative USSD is confined to its own row");
        int ussdRecords=0, tagged=0, reviewed=0;
        foreach(var family in source)
        {
            foreach(var file in family.Files)
            {
                if(file.Observed==null)throw new Exception("Missing device observation "+family.Title);
                if(file.Observed.Radio==RadioClass.LteOnly&&file.Observed.Tablet)tagged++;
                foreach(var fieldName in labels)
                {
                    var entry=FieldReading.For(file,fieldName);
                    if(entry.Path=="IMSConfig.ussdEnabled")ussdRecords++;
                    if(entry.Secondary.Contains("ОС ·"))reviewed++;
                    if(entry.Display.Contains("Нет данных")||entry.Display.Trim()==""||
                       GuidedSetup.ShownValue(file,fieldName).Contains("Нет данных"))
                        throw new Exception("Incomplete UI value "+family.Title+"/"+file.Caption+"/"+fieldName);
                }
            }
        }
        Lab.Log($"Supplemental evidence UI {tagged} LTE-only, alternate USSD {ussdRecords}, OS comparisons {reviewed}");
        Lab.Require(tagged==308&&reviewed>=10000&&Handbook.ContextFor(data.Target with{Build="99A999"},regular.SystemBasis)==null&&
            Handbook.ContextFor(data.Target,new string('-',95))==null,"context requires correct device, build and policy");

        int referenceCount=0, blanks=0, taggedAddresses=0, statusNames=0, minimal=0;
        var fallbackCounts=new Dictionary<int,int>();
        int domains=0,rolesCount=0,soleAmr=0,domainHints=0,roleHints=0,travelFacts=0;
        int allWitnesses=0,separateRule=0,otherExample=0,radioAPN=0,typedAccess=0,onRecord=0,linkedService=0,tabletPlans=0;
        foreach(var inspected in source)
        {
            foreach(var entry in inspected.Files)
            {
                var trace=FileTrace.Read(entry).Trace!;
                if(Handbook.Markets!.Home(trace)!=null)referenceCount++;
                if(trace.Tags.Contains("triinfo"))minimal++;
                if(FieldContext.StatusLabel(trace)=="Movistar")statusNames++;
                for(int n=0;n<labels.Length;n++)
                {
                    if(inspected.Target.Tablet&&n is not (7 or 8 or 9 or 10 or 14 or 15 or 20 or 22 or 30))continue;
                    var item=FieldReading.For(entry,labels[n]);
                    if(item.Kind==ReadingSource.Masked)
                    {
                        if(n!=30||item.Value!=Handbook.Hidden||!item.Secondary.StartsWith("Есть адрес")||
                            item.ForCopy.Contains('@')||item.Help.Contains("://"))throw new Exception("Address not minimized");
                        if(entry.Name=="CarolinaWest_LTE_US"&&
                            (!item.Detail.Contains("Carolina West Wireless")||!item.Detail.Contains("eSIM")))
                            throw new Exception("Missing separate public activation note");
                        taggedAddresses++;
                    }
                    if(item.Kind==ReadingSource.System&&item.Secondary!="")
                    {
                        if(n!=0||item.Value!="Выключено"||item.Source!="В ОС"||!item.Detail.Contains("HomeBundleIdentifier")||
                           !item.Secondary.StartsWith("Файл региона · ")||!item.Secondary.EndsWith(" · включено"))
                            throw new Exception("Leaked regional setting");
                        separateRule++;
                    }
                    if(Handbook.Manual.OperatorReference(entry,inspected.Target.Tablet,n)?.Travel==true)travelFacts++;
                    if(item.Detail.Contains("Все флаги в IMSConfig.SMS.SupportedDomains"))
                    {
                        if(n is not (11 or 12 or 23 or 24)||trace.SmsDomains.Length!=5)
                            throw new Exception("SMS count on wrong row");
                        domains++;
                        if(item.Kind==ReadingSource.Omitted)domainHints++;
                    }
                    if(item.Detail.Contains("Проверено записей с type-mask"))
                    {
                        if(n is not (14 or 15 or 25)||trace.Access==null)
                            throw new Exception("APN count on wrong row");
                        rolesCount++;
                        if(item.Kind==ReadingSource.Omitted)roleHints++;
                    }
                    if(item.Detail.Contains("В AudioCodecs одна запись."))
                    {
                        if(n!=6||!trace.OnlyAmr||item.Kind!=ReadingSource.Omitted)
                            throw new Exception("Single AMR record on wrong row");
                        soleAmr++;
                    }
                    if(item.Kind!=ReadingSource.Omitted)continue;
                    if(item.Detail.Contains("Для сравнения в гиде"))allWitnesses++;
                    if(item.Secondary.StartsWith("Проверены ОС")||item.Secondary.StartsWith("В ОС, РФ"))
                        throw new Exception($"Scope without finding {entry.Name}/{n}");
                    if(item.Secondary.StartsWith("Apple ·")&&inspected.Target.Tablet)
                    {
                        if(n!=30||!item.Detail.Contains("Справка Apple для iPad")||
                            FieldContext.Citation(entry,n,item.Secondary)?.Network.Offers.Contains('e')!=true)
                            throw new Exception("No verified tablet listing");
                        tabletPlans++;
                    }
                    else if(item.Secondary.StartsWith("Apple ·"))
                    {
                        if(n is not (6 or 18 or 28 or 29)||inspected.Target.Tablet||
                            !item.Detail.Contains("Справка Apple для iPhone")||!item.Detail.Contains("собственной SIM"))
                            throw new Exception("No verified public listing");
                        linkedService++;
                    }
                    if(item.Secondary.StartsWith("В гиде · задано"))
                    {
                        if(!item.Detail.Contains("Для сравнения в гиде")||!item.Detail.Contains("не применяется"))
                            throw new Exception("An example must specify its actual origin");
                        otherExample++;
                    }
                    if(item.Secondary=="Варианты APN · интернет и раздача"&&n==25)radioAPN++;
                    if(item.Secondary=="Есть APN только с маской технологии"&&n==26)typedAccess++;
                    if(item.Secondary.EndsWith("APN для визуальной почты")&&n is 28 or 29)onRecord++;
                    if(item.Secondary=="")
                    {
                        if(blanks<12)Lab.Log($"No supporting detail {entry.Caption} {n} {item.Value}");
                        blanks++;
                    }
                    if(item.Secondary.StartsWith("В гиде ·"))fallbackCounts[n]=fallbackCounts.GetValueOrDefault(n)+1;
                }
            }
        }
        Lab.Log($"Missing declaration with separate primary example {allWitnesses}");
        Lab.Require(allWitnesses==5993,"independent direct witnesses retained in the details");
        Lab.Log($"Scoped lists {domains}, {domainHints}, {rolesCount}, {roleHints}, {soleAmr}, travel {travelFacts}");
        Lab.Require(domains==14728&&domainHints==8197&&rolesCount==18643&&roleHints==4814&&soleAmr==118&&travelFacts==1837,
            "exact counted APN entries, SMS domains, AMR and provider-specific travel support");
        Lab.Log($"Regional overrides separated {separateRule}, alternate APNs {radioAPN}, technology only {typedAccess}, visual mail {onRecord}, listings {linkedService}, history samples {otherExample}");
        Lab.Require(separateRule==96&&radioAPN==103&&typedAccess==17&&linkedService==294&&tabletPlans==14&&otherExample==0&&onRecord==68&&fallbackCounts.Count==0,
            "unrelated flags never overwrite source, explicit findings retain their exact provenance");
        Lab.Log($"Region references {referenceCount}, masked {taggedAddresses}, status names {statusNames}, technical {minimal}, without supporting fact {blanks}");
        Lab.Log("Cross-checks per field "+string.Join(" ",fallbackCounts.OrderBy(k=>k.Key).Select(p=>p.Key+"="+p.Value)));
        Lab.Require(referenceCount==11505&&taggedAddresses==2&&statusNames==1&&minimal==6&&blanks==0,
            "all omissions have a separate, named observation, including technical and privacy cases");
        int origins=0,extended=0,covered=0,brandCount=0;
        foreach(var set in source.Concat(Handbook.Matches))
        {
            var how=set.Files.MaxBy(f=>f.VoiceModes?.Length??0)!;
            var plane=set.Files.FirstOrDefault(f=>f.AirplaneCalls.HasValue)??how;
            var cond=set.Files.FirstOrDefault(f=>f.DeviceEvidence?.Conditions==true)??how;
            var extras=ProfileAttribute.Available(set.Target.Tablet,how,plane,cond).ToArray();
            foreach(var file in set.Files)
            {
                if(source.Contains(set)&&Handbook.BaseName(FileTrace.Read(file).Trace)!="")brandCount++;
                foreach(var test in extras)
                {
                    var r=FieldReading.For(file,test.Name,test.Value(file));
                    if(r.Path==""||r.Detail==""||r.Kind==ReadingSource.Unavailable||FieldReading.Empty(r.Value)||
                       r.ForCopy.Contains("Нет данных")||r.Display.Contains("Нет данных"))
                        throw new Exception($"Missing detail {test.Name} for {set.Title}/{file.Caption}");
                    extended++;
                }
                origins+=set.Target.Tablet?9:31;
                covered++;
            }
        }
        Lab.Log($"Labels {brandCount} rows {covered} visible {origins} supplementary {extended}");
        Lab.Require(brandCount==12142&&covered==26418&&origins==791546&&extended>=52836,"all 41 complete datasets");
        var file3=FieldReading.For(special,labels[14]);
        Lab.Require(file3.Kind==ReadingSource.Conditional&&file3.Value=="internet"&&
            FieldReading.For(example,labels[12]).Source.Contains("WLAN")&&
            FieldReading.For(regular,labels[3]).Kind==ReadingSource.System&&
            FieldReading.For(regular,labels[7]).Kind==ReadingSource.Region,"real conditional APN, IMS file, defaults and regional policy");
        Lab.Require(FieldSupport.OtherExamples(example,false,12).Contains("WLAN в carrier.ims"),
            "other versions include independently observed SMS flags");
        var sms=FileTrace.Parse("1|"+new string('-',31)+"|+sms3,-sms5,+sms4|||");
        Lab.Require(FieldSupport.NearValue(sms,12)=="LTE, 3G · вкл. / 5G · выкл."&&
            !FieldSupport.NearValue(sms,11).Contains("LTE")&&!FieldSupport.NearValue(sms,23).Contains("5G"),
            "only explicitly named other networks are shown");
        var edited=special with {Name="comparison",FieldBasis=special.FieldBasis!.Replace("internet","other-apn")};
        var pair=new ProfileComparison(special,edited);
        var rows=pair.Filter(true,new("other-apn")).SelectMany(g=>g.Items).ToArray();
        Lab.Require(rows.Length==2&&rows.All(r=>!r.Changed&&pair.VisibleChange(r))&&
            pair.Differences==2,"conditional values searchable, separate from install checks");
        var trio=new ProfileTrio(special,[edited,regular],0,1);
        var field=trio.Rows(0,1).Single(r=>r.Label==labels[14]);
        Lab.Require(trio.Read(field,0,1).Delta&&trio.Read(field,0,1).Match(new("other-apn")),
            "additional access point distinction in manual comparison");
        Lab.Require(FileTrace.Parse("1|"+new string('-',31)+"|||||0=on;14=web.example")?.SimRules is {} valid&&
            valid[0]=="Включено"&&valid[14]=="web.example","bounded variant flags and names");
        foreach(var value in new[]{"27=12345","16=user@host.net","14=sim.123456","4=on;4=off","33=on","1=external","21=off,off"})
            Lab.Require(FileTrace.Parse("1|"+new string('-',31)+"|||||"+value)==null,"reject unexpected per-SIM fact");
        var invalid=special with{FieldBasis="not-a-record",SystemBasis="0"};
        Lab.Require(FileTrace.Read(invalid)==(null,null)&&!FieldReading.For(invalid,labels[14]).Indirect,
            "context is optional, malformed input cannot introduce facts");
        foreach(string value in new[]{"x|name","x@ex.org","00498765432111111","-cmd","d/../home","a,b,c,d"})
        {
            var broken="1|"+new string('-',31)+"||"+value+"||";
            Lab.Require(FileTrace.Parse(broken)==null,"reject unsafe conditional name");
        }
        Lab.Require(!FileTrace.ValidSystem(new string('1',95))&&FileTrace.Parse(
            "1|"+new string('-',31)+"|+ims,-ims|||")==null,"reject fake default groups and contradictory markers");
    }

    async Task SourcesOnScreen(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int prior=demo.reads,updates=demo.newsCalls;var choices=plan.ToArray();
        Navigate(Section.Library);await wait(180);
        var example=Handbook.Examples.Snapshots.First(m=>m.Target.Product=="iPhone18,1"&&m.Target.Build=="24C69");
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(b=>ReferenceEquals(b.Set,example));
        foreach(var (label,width,query,check,mode) in new[]{
            ("MobiCom_mn",1320,"Приоритет звонков","IMS","default"),
            ("2degrees_nz",1220,"APN интернета","internet","conditional"),
            ("Cellcom_LTE_US",1024,"SMS через IMS в Wi-Fi","WLAN в carrier.ims","modem"),
            ("Tele2_ru",720,"5G по умолчанию","Правило РФ и РБ","region"),
            ("MegaFon_ru",480,"EVS","До SWB","narrow")})
        {
            resize(width,width<900?770:875);theme(mode is "default" or "narrow"?"dark":"light",false,false);
            BookFile(label);await wait(112);
            var search=BookVisual<TextBox>(bookCanvas).Single(b=>b.Name=="SearchBox");
            CheckBox Toggle(string key)=>BookVisual<CheckBox>(bookCanvas).Single(b=>AutomationProperties.GetName(b)==key);
            ActionButton? Topic(string text)=>BookVisual<ActionButton>(bookCanvas)
                .SingleOrDefault(b=>AutomationProperties.GetName(b)=="Подробнее · "+text);
            async Task<ActionButton> OpenTopic(string name)
            {
                var button=Topic(name)??throw new InvalidOperationException("Topic "+name+" absent on "+label);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
                await wait(150);return button;
            }
            bool Shows(string text)=>BookVisual<TextBlock>(bookCanvas).Any(t=>t.IsVisible&&t.Text.Contains(text));
            if(mode is "default" or "narrow")
            {
                Toggle("Пояснения").IsChecked=false;
                Topic("eSIM")!.BringIntoView();await wait(180);
                var simTopic=await OpenTopic("eSIM");
                string simFact=mode=="default"?"Mobicom (Монголия)":"МегаФон предлагает получить новый QR-код";
                Lab.Require(Shows(simFact)&&simTopic.ChoiceIndicator&&Topic("RCS")==null&&
                    AutomationProperties.GetItemStatus(simTopic)=="Выбрано","official eSIM entry with no implied RCS support");
                await wait(240);
                var source=BookVisual<ActionButton>(bookCanvas).Single(b=>b.IsVisible&&
                    AutomationProperties.GetName(b).StartsWith("Откуда сведения · ",StringComparison.Ordinal));
                double y=source.TranslatePoint(new Point(),bookCards).Y;
                Lab.Require(y>0&&y+source.ActualHeight<=bookCards.ViewportHeight+1&&
                    simTopic.TranslatePoint(new Point(),bookCards).Y>=-1,"topic and source are visible without another scroll");
                await shot("quick-"+mode,1);
                var bt=await OpenTopic("Bluetooth");
                Lab.Require(!simTopic.ChoiceIndicator&&bt.ChoiceIndicator&&!Shows(simFact)&&
                    Shows("Лимит подключений по Bluetooth в профиле — 5"),"topic switched without the old suggestion");
                var call=await OpenTopic("Начало звонка");
                Lab.Require(!bt.ChoiceIndicator&&Shows(mode=="default"?"403, 500, 503, 380":"3XX, 4XX, 5XX, 6XX"),
                    "CSFB is displayed separately for the selected file");
                await OpenTopic("Начало звонка");
                Lab.Require(!call.ChoiceIndicator&&AutomationProperties.GetItemStatus(call)==""&&!Shows("CSFB относится")&&
                    search.Text==""&&!Toggle("Пояснения").IsChecked!.Value,"collapse keeps presets");
                search.Text=mode=="default"?"ChildSAs":"AllowedProtocolMask";await wait(105);
                Lab.Require(!Toggle("Пояснения").IsChecked!.Value&&
                    BookVisual<TextBlock>(bookCanvas).Any(t=>t.IsVisible&&t.Text.Contains(search.Text)),
                    "explanation match automatically surfaced without changing the preset");
                var explanation=BookVisual<TextBlock>(bookCanvas).First(t=>t.IsVisible&&t.Text.Contains(search.Text)&&t.Text!=search.Text);
                explanation.BringIntoView();await wait(180);
                Lab.Require(mode!="default"||!explanation.Text.Contains("HomeBundleIdentifier"),"focus keeps only matching paragraphs");
                await shot("deep-"+mode,1);
                search.Clear();await wait(80);
                Lab.Require(!BookVisual<TextBlock>(bookCanvas).Any(t=>t.IsVisible&&t.Text.Contains("Совпадение в пояснениях")),
                    "explanation match dismissed");
            }
            search.Text=query;await wait(75);
            Toggle("Пояснения").IsChecked=true;
            Toggle("Другие выпуски").IsChecked=true;await wait(65);
            var notes=Toggle("Пояснения");
            notes.BringIntoView();
            var value=BookVisual<TextBlock>(bookCanvas).First(t=>t.IsVisible&&t.Text==check);
            value.BringIntoView();bookCards.ScrollToEnd();await wait(105);
            Lab.Require(!BookVisual<TextBlock>(bookCanvas).Any(t=>t.IsVisible&&t.Text.Contains("Нет данных")),
                "no placeholders on card "+label);
            await shot("evidence-"+mode,1);
            if(mode=="default")
            {
                search.Text="Резервная отправка SMS";await wait(100);
                int Markers()=>BookVisual<TextBlock>(bookCanvas).Count(t=>t.IsVisible&&t.Text.Contains("iOS 26.0 (23A345)"));
                Lab.Require(Markers()==1,"history is not duplicated when both panels are open");
                notes.IsChecked=false;await wait(60);
                var jump=BookVisual<TextBlock>(bookCanvas).Single(t=>t.IsVisible&&t.Text.Contains("iOS 26.5.1 (23F81)"));
                jump.BringIntoView();await wait(100);
                Lab.Require(Markers()==1&&jump.Text.Contains("профиль 70.0")&&jump.ActualWidth<=bookCards.ActualWidth,
                    "history remains visible on its own");
                await shot("history-model",1);
                Toggle("Другие выпуски").IsChecked=false;
                Lab.Require(Markers()==0,"no hidden history leaking into rows");
                notes.IsChecked=true;await wait(60);
                Lab.Require(Markers()==1,"history also available from explanations");
                Toggle("Другие выпуски").IsChecked=true;
            }
            search.Clear();await wait(65);
            Toggle("Только из профиля").IsChecked=true;
            Lab.Require(BookVisual<TextBlock>(bookCanvas).Count(t=>t.IsVisible)>0&&Toggle("Другие выпуски").IsChecked==false,
                "direct observations retained");
            Toggle("Другие выпуски").IsChecked=true;
            Lab.Require(Toggle("Только из профиля").IsChecked==false,"comparison can reveal non-primary values");
        }
        BookFile("KDDI_Povo_NR_jp");await wait(135);
        var messages=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="Подробнее · RCS");
        messages.BringIntoView();await wait(160);
        messages.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,messages));await wait(370);
        Lab.Require(messages.ChoiceIndicator&&
            BookVisual<TextBlock>(bookCanvas).Any(t=>t.IsVisible&&t.Text.Contains("RCS по умолчанию")),"RCS only on explicit file data");
        await shot("quick-messages",1);
        resize(1240,880);await wait(150);
        var native=example.Find("MegaFon_ru")!;
        var foreign=example.Find("MobiCom_mn")!;
        var t2=example.Find("Tele2_ru")!;
        async Task OpenSide(string key)
        {
            var target=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Подробнее · "+key);
            target.BringIntoView();await wait(120);
            target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,target));await wait(375);
        }
        bool Presented(string key)=>BookVisual<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text.Contains(key));
        ShowComparison([new(native),new(foreign)],0,1,false,"Проверка настройки звонков",product:example.Target.Product);
        await wait(155);await OpenSide("Начало звонка");
        Lab.Require(Presented("3XX, 4XX, 5XX, 6XX")&&Presented("403, 500, 503, 380"),"distinct call setup rules for both records");
        await shot("quick-two",1);
        await OpenSide("Начало звонка");
        Lab.Require(!Presented("Ответы на INVITE"),"comparison collapses on second press");
        sheet.Dismiss();await wait(110);
        ShowTrio(new ProfileTrio(t2,[native,foreign],0,1){Manual=true},null,new BookSource(example,profiles,"Пример"));
        await wait(160);await OpenSide("eSIM");
        Lab.Require(Presented("МегаФон предлагает получить новый QR-код")&&Presented("Mobicom (Монголия)")&&
            BookVisual<ActionButton>(sheet).Count(b=>b.IsVisible&&AutomationProperties.GetName(b).StartsWith("Откуда сведения · ",StringComparison.Ordinal))==3,
            "three independent references anchored to the correct providers");
        await shot("quick-three",1);
        await OpenSide("APN");
        Lab.Require(Presented("Интернет · internet.tele2.ru · редактируется")&&Presented("Раздача · internet · нет флага правки")&&
            Presented("Для ручной настройки iPhone 14")&&Presented("По инструкции MobiCom"),"APN for both roles and separate operator advice");
        await shot("quick-apn",1);
        var links=BookVisual<ActionButton>(sheet).Where(b=>b.IsVisible&&AutomationProperties.GetName(b)
            .StartsWith("Откуда сведения · ",StringComparison.Ordinal)).ToArray();
        Lab.Require(links.Length==3&&links[2].TranslatePoint(new Point(),sheet).X-links[0].TranslatePoint(new Point(),sheet).X>510,
            "wide comparison has three independent columns");
        resize(565,800);await wait(300);
        Lab.Require(links.All(b=>b.IsVisible)&&links[2].TranslatePoint(new Point(),sheet).Y-links[0].TranslatePoint(new Point(),sheet).Y>210&&
            Math.Abs(links[2].TranslatePoint(new Point(),sheet).X-links[0].TranslatePoint(new Point(),sheet).X)<4,
            "narrow comparison stacks the same source controls");
        links[1].BringIntoView();await wait(175);await shot("quick-apn-narrow",1);
        resize(1240,880);await wait(180);
        await OpenSide("Начало звонка");
        Lab.Require(Presented("сведения есть для 2 из 3")&&!Presented("Mobicom (Монголия)"),"only packages with a rule are reported");
        await OpenSide("Начало звонка");
        var filter=BookVisual<TextBox>(sheet).Single(b=>b.Name=="SearchBox");
        filter.Text="APN интернета";await wait(100);
        var explain=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Пояснения в трёх профилях");
        explain.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,explain));await wait(180);
        var referenceButtons=BookVisual<ActionButton>(sheet).Where(b=>b.IsVisible&&
            AutomationProperties.GetName(b).StartsWith("Источник · ",StringComparison.Ordinal)).ToArray();
        Lab.Require(explain.ChoiceIndicator&&referenceButtons.Any(b=>AutomationProperties.GetName(b).Contains("MobiCom"))&&
            referenceButtons.Any(b=>AutomationProperties.GetName(b).Contains("t2 · "))&&Presented("AllowedProtocolMask"),
            "field proof in triple view uses sources for the exact columns");
        referenceButtons[0].BringIntoView();await wait(140);await shot("apn-sources",1);
        explain.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,explain));await wait(140);
        Lab.Require(!explain.ChoiceIndicator&&filter.Text=="APN интернета"&&referenceButtons.All(b=>!b.IsVisible),
            "second press collapses sources and preserves query");
        sheet.Dismiss();await wait(95);
        resize(505,790);await wait(170);
        BookFile("MTN_cy@72.0@kit",false);await wait(195);
        Lab.Require(BookVisual<TextBlock>(bookCanvas).Count(t=>t.IsVisible&&t.Text.Contains("В общих настройках ОС указан IMS"))==1,
            "priority explanation states where IMS is set");
        TextBlock[] KitNotices()=>BookVisual<TextBlock>(bookCanvas).Where(t=>t.IsVisible&&t.Text.Contains("При подготовке выпуска файлы совпали")).ToArray();
        var note=KitNotices().Single();
        Lab.Require(note.Text.Contains("MTN_cy 72.0")&&note.Text.Contains("iOS 27.0 (24A437)"),
            "source release for the exact kit in a narrow window");
        bookCards.ScrollToHome();await wait(225);
        Lab.Require(note.TranslatePoint(new Point(),bookCards).Y>=0&&
            note.TranslatePoint(new Point(0,note.ActualHeight),bookCards).Y<bookCards.ActualHeight,
            "kit source entirely visible above main controls");
        await shot("bundled-origin",1);
        BookFile("MTN_cy",false);await wait(180);
        Lab.Require(KitNotices().Length==0,"no misleading reference on a firmware file with the same name");
        resize(1240,880);await wait(165);
        Lab.Require(prior==demo.reads&&updates==demo.newsCalls&&plan.SequenceEqual(choices),"no device, feed or plan change");
    }
}
