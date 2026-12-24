#if QA
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task StorageMessages(Demo demo,Func<int,Task> wait,Func<Func<bool>,int,Task> until,
        Func<string,double,Task> shot,Action<string,bool,bool> theme)
    {
        SetReleaseOptions(false,false);
        Navigate(Section.Wizard);
        foreach(var mode in new[]{"light","dark"})
        {
            theme(mode,true,false);
            await wait(190);
            const string earlier="Проверьте обе линии перед установкой.";
            const string complete=earlier+"\nСначала сверяйте выбранные SIM.";
            strip.Idle(complete,"Warning");
            Navigate(Section.Storage);
            await until(()=>!busy&&sets.Length!=0,6000);
            Lab.Require(strip.Tone=="Good"&&strip.Message.Contains("обновлён"),"successful inventory is visible in storage");
            await LoadStorage();
            Navigate(Section.Wizard);await wait(100);
            await shot("storage-return-"+mode,1);
            Lab.Require(strip.Message==earlier&&strip.Tone=="Warning","inventory receipt belongs to storage");
            Lab.Require(strip.FullMessage==complete,"full multi-line status restored");

            var gate=demo.holdInventory=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Navigate(Section.Storage);
            Lab.Require(busy,"reading storage");
            Navigate(Section.Profiles);
            gate.SetResult();demo.holdInventory=null;
            await until(()=>!busy,6000);
            Lab.Require(strip.Message==earlier&&strip.Tone=="Warning","late result stays on storage");
            Navigate(Section.Storage);
            await until(()=>!busy,6000);
            strip.Idle("Более свежий результат проверки","Muted");
            Navigate(Section.Wizard);
            Lab.Require(strip.Message=="Более свежий результат проверки","keep newer status");

            demo.unavailableInventory=true;
            Navigate(Section.Storage);
            await until(()=>!busy&&sheet.Active,6000);
            sheet.Dismiss();await wait(265);
            Navigate(Section.Wizard);
            Lab.Require(strip.Tone=="Danger"&&strip.Message.Contains("список файлов"),"failed inventory remains actionable");
            demo.unavailableInventory=false;
            Navigate(Section.Storage);
            await until(()=>!busy,6000);
            Navigate(Section.Wizard);
            Lab.Require(strip.Tone=="Muted"&&strip.Message=="Более свежий результат проверки","clear resolved inventory failure");
        }
    }

    async Task StorageChecks(Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Storage);await wait(140);
        while(busy)await wait(60);
        var original=sets.Single() with{Bytes=820013};
        var fresh=original with{Build="24C69",Ios="27.3",Total=681,Matched=2,Count=2,Bytes=24115,Incomplete=1,Note="Неполных копий 1"};
        var older=original with{Build="25F9",Ios="26.9",Total=null,Matched=null,Note="Каталог недоступен",Bytes=20801};
        sets=StorageOrder([older,original,fresh]);
        Lab.Require(sets.SequenceEqual([original,fresh,older]),"device pinned then version order, not build text");
        RenderStorage();SetStorageAccess();await wait(100);
        Lab.Require(storageTitle.Text.Contains(Ui.SizeString(864929))&&storageTitle.Text.Contains("20 пакетов")
              &&storageNote.Text.Contains("(1)")&&statefulStorage.Count==5,"bytes, incomplete and checks");
        foreach(var w in new[]{1260,480,810,1080})
        {
            resize(w,w<700?670:820);theme(w==480||w==1080?"dark":"light",false,false);
            await wait(140);
            Lab.Require(statefulStorage.All(b=>b.ActualWidth>22&&b.ActualHeight>=25&&
                b.TranslatePoint(new Point(b.ActualWidth,0),setsPanel).X<=setsPanel.ActualWidth+1),"storage actions fit "+w);
            await shot("storage-"+w,1);
        }
        sets=[fresh with{Bytes=null}];RenderStorage();await wait(100);
        Lab.Require(storageTitle.Text=="2 пакета на диске"&&BookVisual<TextBlock>(setsPanel)
            .Any(t=>t.Text.Contains("Размер недоступен")),"no invented value for unreadable files");
        var saved=fresh with{Bytes=0,Count=0,Incomplete=0,Matched=0,Preserved=2};
        sets=[saved];RenderStorage();SetStorageAccess();resize(480,622);await wait(180);
        Lab.Require(statefulStorage.Count==1&&!clearSets.IsEnabled&&
            BookVisual<TextBlock>(setsPanel).Any(t=>t.Text.Contains(".previous-")),"old folders visible without delete");
        Lab.Require(StoragePath(saved) is not null&&StoragePath(saved with{Hardware="../folder"})==null&&
            StoragePath(saved with{Product="iPad12,2/"})==null&&StoragePath(saved with{Build="12A3\n"})==null,
            "only a local board folder may be opened");
        await shot("saved-separately",1);
        sets=[fresh with{Preserved=1}];RenderStorage();SetStorageAccess();await wait(100);
        Lab.Require(statefulStorage.Count==3&&clearSets.IsEnabled,"mixed retained and ordinary entries");
        await shot("mixed",1);
    }
}
#endif
