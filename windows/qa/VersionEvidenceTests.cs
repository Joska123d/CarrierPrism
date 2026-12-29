using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void CheckVersionEvidence()
    {
        // Loading is optional for the application but required for this build.
        using var stream=typeof(Handbook).Assembly.GetManifestResourceStream("CarrierSelector.VersionEvidence.json")!;
        var book=JsonSerializer.Deserialize<VersionEvidence>(stream,JsonFormat.Options)!;
        var labels=Handbook.Examples.Fields;
        var series=book.Series[0];
        Lab.Require(book.Valid(labels)&&!(book with{Columns=[..labels.Reverse()]}).Valid(labels)&&
            !(book with{Schema=0}).Valid(labels)&&!(book with{Notes=[["",""]]}).Valid(labels)&&
            !(book with{Series=[series,series]}).Valid(labels)&&
            !(book with{Series=[series with{Builds=[series.Scope[0]]}]}).Valid(labels)&&
            !(book with{Series=[series with{Rows=new(){["test"]=[0,24]}}]}).Valid(labels)&&
            !(book with{Series=[series with{Rows=new(){["test"]=[0,9,1,7,2]}}]}).Valid(labels)&&
            !(book with{Series=[series with{Rows=new(){["test"]=[0,30,book.Notes.Length]}}]}).Valid(labels),
            "version evidence rejects swapped fields, overlaps, duplicate scopes and damaged records");

        var sample=Handbook.Examples.Snapshots.Single(m=>m.Target.Product=="iPhone18,1"&&m.Target.Build=="24B156");
        var profile=sample.Find("MobiCom_mn")!;
        var target=sample.Target;
        var supplied=Handbook.Examples.Snapshots.SelectMany(s=>s.Files).Where(f=>f.Bundled).ToArray();
        var kit=sample.Find("MTN_cy@72.0@kit")!;
        var source=Handbook.Kits.First();
        Lab.Require(supplied.Length==6&&supplied.All(f=>KitOrigin.Explain(f)!=null)&&
            KitOrigin.Explain(kit)!.Contains("iOS 27.0 (24A437)")&&KitOrigin.Explain(profile)==null&&
            KitOrigin.Explain(kit with{Bundled=false})==null&&
            KitOrigin.Explain(kit with{ArchiveTarget=target with{Hardware="V54AP"}})==null&&
            KitOrigin.Explain(kit with{Values=[..kit.Values.Reverse()]})==null&&
            KitOrigin.Explain(kit with{FieldBasis=kit.FieldBasis+"1"})==null&&
            KitOrigin.Explain(kit with{Version="0.0"})==null&&
            !KitOrigin.Valid([source,source])&&!KitOrigin.Valid([source with{Os="0.0"}]),
            "only the right board, version and complete bundled row receive a comparison note");
        var sms=FieldReading.For(profile,labels[24]);
        var old=Handbook.AlsoSeen(profile,sms);
        Lab.Require(sms.Kind==ReadingSource.Omitted&&old is {HasValue:true}&&
            old.Text.Contains("iOS 26.0 (23A345)")&&old.Text.Contains("iOS 26.5.1 (23F81)")&&
            !old.Text.Contains("24B156")&&!sms.Display.Contains("23A345")&&!sms.ForCopy.Contains("23F81")&&
            !sms.Direct&&!sms.Indirect,"historical fallback belongs only to older SMS settings");
        var live=profile with{CatalogFamily=target,ArchiveTarget=null};
        Lab.Require(Handbook.AlsoSeen(live,sms)==old&&
            Handbook.AlsoSeen(live with{Version="0.0"},sms)==null&&
            Handbook.AlsoSeen(live with{Name="MobiCom_mn@kit"},sms)==null&&
            Handbook.AlsoSeen(live with{Bundled=true},sms)==null&&
            Handbook.AlsoSeen(live with{CatalogFamily=target with{Build="23A345"}},sms)==null&&
            Handbook.AlsoSeen(live with{CatalogFamily=target with{Hardware="V54AP"}},sms)==null&&
            Handbook.AlsoSeen(live with{CatalogFamily=target with{Product="iPad17,2"}},sms)==null&&
            Handbook.AlsoSeen(live with{Values=[]},sms)==null&&
            Handbook.AlsoSeen(live with{Values=[..profile.Values.Reverse()]},sms)==null&&
            Handbook.AlsoSeen(live with{FieldBasis=null},sms)==null&&
            Handbook.AlsoSeen(live,sms with{Label="missing"})==null&&
            Enum.GetValues<ReadingSource>().Where(kind=>kind!=ReadingSource.Omitted)
                .All(kind=>Handbook.AlsoSeen(live,sms with{Kind=kind})==null),
            "history stays separate from direct data, kits, damaged records and unrelated firmware");
        var protectedInfo=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone14,2"&&s.Target.Build=="22H124");
        var protectedFile=protectedInfo.Find("Inland_LTE_US")!;
        var hidden=FieldReading.For(protectedFile,Handbook.Server);
        var restricted=ServiceEvidence.Find(protectedFile);
        var padded=ServiceEvidence.Find(protectedInfo.Find("CarolinaWest_LTE_US")!);
        Lab.Require(restricted is {Protocol:2,Recheck:24,Update:72}&&padded is {Protocol:2,Recheck:24,Update:24}&&
            hidden.Kind==ReadingSource.Masked&&!hidden.Help.Contains('@')&&!hidden.Help.Contains("://")&&
            hidden.Help.Contains("ProvisioningRecheckPeriod 24")&&hidden.Help.Contains("UpdatePeriod 72")&&
            !hidden.ForCopy.Contains('@')&&!hidden.ForCopy.Contains("://"),
            "Independent HTTPS metadata survives full address masking");
        var withSeal=protectedFile with{CatalogFamily=protectedInfo.Target,ArchiveTarget=null};
        var differing=withSeal.Values.ToArray();
        differing[18]="edited";
        Lab.Require(ServiceEvidence.Find(withSeal)==restricted&&
            ServiceEvidence.Find(withSeal with{Values=differing})==null&&
            ServiceEvidence.Find(withSeal with{Values=[]})==null&&
            ServiceEvidence.Find(withSeal with{FieldBasis=null})==null&&
            ServiceEvidence.Find(withSeal with{CatalogFamily=protectedInfo.Target with{Hardware="other"}})==null&&
            ServiceEvidence.Find(withSeal with{Version="0.0"})==null&&
            ServiceEvidence.Find(withSeal with{Bundled=true})==null&&
            ServiceEvidence.Find(withSeal with{Name="CarolinaWest_LTE_US"})==null,
            "wrong profile content, slot, platform or release cannot borrow a service detail");
        Lab.Require(Handbook.ServiceRecords?.Count==5369&&
            new ServiceEvidence(1,[restricted!,restricted!]).Index()==null&&
            new ServiceEvidence(1,[restricted! with{Protocol=7}]).Index()==null&&
            new ServiceEvidence(1,[restricted! with{Extra=100}]).Index()==null&&
            new ServiceEvidence(1,[restricted! with{Recheck=-1}]).Index()==null&&
            new ServiceEvidence(1,[restricted! with{Seals=["bad"]}]).Index()==null,
            "service record validation rejects duplicates and values outside the domain");
        var among=Handbook.Matches.First(s=>s.Target.Product=="iPhone14,2"&&s.Files.Any(p=>p.Name=="Inland_LTE_US"));
        var liveFile=among.Find("Inland_LTE_US")! with{CatalogFamily=among.Target,ArchiveTarget=null};
        Lab.Require(ServiceEvidence.Find(liveFile)==restricted,"identical whole profile on same device, independently checked release");
        var tablet=Handbook.Examples.Snapshots.First(m=>m.Target.Product=="iPad17,2");
        var carrier=tablet.Find("Celcom_my")!;
        Lab.Require(Handbook.AlsoSeen(carrier,sms)==null&&
            Handbook.AlsoSeen(carrier,FieldReading.For(carrier,labels[10])) is {HasValue:true} tabletNote&&
            tabletNote.Text.Contains("iPadOS 26.0.1 (23A8466)")&&
            !tabletNote.Text.Contains("iOS "),"tablet uses its own market and data-only history");
    }
}
