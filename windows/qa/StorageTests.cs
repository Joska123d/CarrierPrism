#if QA
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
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
    }
}
#endif
