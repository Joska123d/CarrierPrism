#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task HistoryChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.Library);await wait(140);
        int reads=fake.reads;
        var before=SelectedTarget;
        var old=plan.ToArray();
        void Require(bool ok,string text)=>Lab.Require(ok,"dates: "+text);
        int ota=0,total=0,wrong=0;
        var sample=Handbook.Examples.Snapshots.First(x=>x.Target.Product=="iPhone14,2");
        var profile=sample.Find("MTS_ru")!;
        // The small USB fixture predates iPad support. Include every product
        // from the shipped model directory when checking release label order.
        var supported=BuiltInReleases.All.Keys.Select(k=>models.FirstOrDefault(m=>m.Product==k)??
            new PhoneModel(k,"",PublicVocabulary.Model(k)!)).ToArray();
        foreach(var model in supported)
        {
            var builds=BuiltInReleases.All[model.Product];
            // Leave no remote labels. Test the exact embedded fallback, even
            // when a partially cached index knows just one local build.
            releases[model.Product]=[new(builds[0].Version,builds[0].Version,builds[0].Build,"local")];
            Firmware AsTarget(IosChoice row)=>new(model.Product,model.Hardware,row.Version,row.Build);
            var expected=builds.Select(AsTarget).ToArray();
            Require(expected.OrderByDescending(RevisionOrder).SequenceEqual(expected),"release matrix "+model.Product);
            for(int i=0;i<builds.Length;i++)
            {
                var choice=builds[i];
                var target=expected[i];
                if(i>0&&builds[i-1].Version==choice.Version&&
                   StringComparer.Ordinal.Compare(builds[i-1].Released,choice.Released)>0&&
                   StringComparer.Ordinal.Compare(builds[i-1].Build,choice.Build)<0)wrong++;
                if(SystemTitle(target)!=choice.Describe(model.SystemName))throw new InvalidDataException("Title mismatch");
                total++;
                if(!choice.Label.EndsWith(" · OTA",StringComparison.Ordinal))continue;
                var source=new BookSource(new GuideSet(target,"Устройство · выпуск · OTA",[profile]),null,"");
                var rev=new BookRevision(profile,source,ReferenceOs:SystemTitle(target));
                if(!rev.Header.StartsWith(model.SystemName+" ")||!rev.Title.Contains("("+choice.Build+") · OTA")||
                   !rev.ToString().Contains(choice.DisplayLabel))throw new InvalidDataException("OTA name lost");
                ota++;
            }
        }
        Lab.Log($"release samples {total} across {supported.Length} models, OTA {ota} misleading build pairs {wrong}");
        Require(supported.Length==65&&total>=7400,"all phone and tablet release labels checked");
        Require(ota>=180,"full OTA names in revision pickers");
        Require(wrong>=400,"chronology instead of build string order");
        var row=new Firmware("iPhone14,2","D63AP","18.7.2","22H124");
        Require(SystemTitle(row)=="iOS 18.7.2 (22H124) · OTA"&&SystemTitle(row with{Version="—"})==SystemTitle(row)&&
                SystemTitle(row with{Version="28.0"})=="iOS 28.0 (22H124)"&&
                SystemTitle(row with{Product="iPhone19,3"})=="iOS 18.7.2 (22H124)",
                "no channel inferred from another build, version or model");
        var manual=new IosChoice("18.7.2","18.7.2",row.Build,"stable","2026-01-03");
        releases[row.Product]=[manual];
        Require(SystemTitle(row)=="iOS 18.7.2 (22H124)","live nonlocal label takes precedence");
        releases[row.Product]=[];
        // The real reference for iPhone 13 Pro is shipped with a shorter heading.
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().Single(x=>x.Set==sample);
        var exact=BookHistory(profile).Single(x=>x.Source!.Set==sample);
        Require(exact.Header=="iOS 18.7.2"&&exact.Title=="iOS 18.7.2 (22H124) · OTA · профиль "+profile.Version,
                "reference uses metadata independent of its heading");
        var host=supported.Single(x=>x.Product=="iPad11,2");
        var test=BuiltInReleases.All[host.Product].Where(x=>x.Version=="26.4").ToArray();
        DiskSet Pack(IosChoice item)=>new(host.Product,host.Hardware,item.Build,item.Version,1,1,1,"");
        var sorted=StorageOrder(test.Select(Pack).Reverse());
        Require(sorted[0].Build=="23E246"&&sorted[1].Build=="23E244"&&sorted[2].Build=="23E5234a",
            "iPad beta RC stable order");
        Require(sorted.Select(x=>x.Build).SequenceEqual(test.Select(x=>x.Build)),"beta reissues ordered by date");
        var rc=sample with{Target=row with{Build="22H123"},Title="Устройство · длинное имя · OTA"};
        var entry=new BookSource(rc,null,rc.Title);
        var content=new[]{new BookRevision(profile,entry,ReferenceOs:SystemTitle(rc.Target)),exact};
        resize(1120,790);
        ShowComparison(content,0,1,true,origin:"Тест подписей выпусков · условные данные двух каталогов");
        await wait(140);
        var labels=BookVisual<ComboBox>(sheet).Select(x=>x.SelectedItem!.ToString()).ToArray();
        Require(labels.Length==2&&labels[0]!.StartsWith("iOS 18.7.2 RC (22H123) · OTA")&&
            labels[1]!.StartsWith("iOS 18.7.2 (22H124) · OTA"),"two OTA pickers unambiguous");
        await shot("ota-identities",1);sheet.Dismiss();
        Require(fake.reads==reads&&before==SelectedTarget&&old.SequenceEqual(plan),"no USB, change of selection or write");
    }
}
#endif
