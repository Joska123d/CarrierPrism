using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    AppRelease? publicRelease;
    CancellationTokenSource? zipReading;
    ActionButton checkProgramZip=null!,copyProgramZip=null!;
    readonly TextBlock zipResult=Body("",13.5,"Secondary");

    void MakeProgramCheck(StackPanel summary,WrapPanel links)
    {
        copyProgramZip=links.Put(Btn("Скопировать ссылку на ZIP",()=>{
            if(!LocalOnly&&ready&&!busy&&!closing&&zipReading==null&&
               publicRelease?.PackageLink(SupportReport.AppVersion) is {} url)CopyText(url);
        },"copy").Pad(0,10,9,0));
        copyProgramZip.Show(false);
        checkProgramZip=links.Put(Btn("Сверить ZIP программы",()=>_=ChooseProgramZip(),"verified").Pad(0,10,9,0));
        checkProgramZip.Show(false);
        links.Put(Btn("Как обновить",UpdateGuide,"book").Pad(0,10,9,0));
        AutomationProperties.SetLiveSetting(zipResult,AutomationLiveSetting.Polite);
        summary.Put(links);
        summary.Put(zipResult.Pad(0,9,0,0).Show(false));
    }

    void UpdateGuide()
    {
        var body=Stack();
        void Step(string name,string hint)
        {
            if(body.Children.Count!=0)body.Put(Divider(13));
            body.Put(Text(name,16,"Ink",true,true));
            body.Put(Body(hint,14,"Secondary").Pad(0,5));
        }
        Step("1. Выберите архив программы",
            "Скачайте ZIP со словами Portable и Windows-x64 в имени. Архив исходников не содержит программы. Здесь можно сверить ZIP с данными GitHub.");
        Step("2. Найдите CarrierPrism.exe",
            "Щёлкните ZIP правой кнопкой → «Извлечь всё». Если Windows скрывает расширения, ищите CarrierPrism с типом «Приложение» рядом с Data и README.txt.");
        Step("3. Сохраните свою папку Data",
            "Дождитесь конца операций и закройте CarrierPrism. Сохраните копию всей папки. В рабочей папке замените только CarrierPrism.exe и README.txt. Оставьте свою Data.");
        Step("4. Откат после обновления",
            "Старые точки возврата доступны. После обновления профиля сохраните эту версию CarrierPrism и папку Data. Версия 8.9.0 не откроет новые точки отката. Не заменяйте Data старой копией.");
        sheet.ShowContent("Как обновить CarrierPrism",body,[Btn("Понятно",sheet.Dismiss,style:"Primary")],"book",626);
    }

    void ProgramCheckAccess()
    {
        if(appCheck==null||checkProgramZip==null)return;
        appCheck.IsEnabled=!LocalOnly&&ready&&!busy&&!closing&&zipReading==null;
        var archive=publicRelease?.WindowsZip;
        bool canCopy=!LocalOnly&&publicRelease?.PackageLink(SupportReport.AppVersion)!=null;
        copyProgramZip.Show(canCopy);
        copyProgramZip.IsEnabled=canCopy&&appCheck.IsEnabled;
        if(canCopy)copyProgramZip.Hint("Прямая ссылка на "+archive!.Name+" с GitHub");
        checkProgramZip.Show(archive!=null);
        checkProgramZip.IsEnabled=!closing&&archive!=null&&(zipReading!=null||ready&&!busy);
        if(archive==null)return;
        SetButton(checkProgramZip,zipReading!=null?"Остановить сверку":"Сверить ZIP программы",
            zipReading!=null?"close":"verified");
        checkProgramZip.Hint(zipReading!=null?"Завершить проверку без изменения файла":
            archive.Name+" · "+SizeString(archive.Size)+"\nСравним размер и SHA-256 с данными GitHub. Файл останется на компьютере.");
    }

    void ShowZipCheck(string note,string color)
    {
        zipResult.Text=note;zipResult.Ink(color);zipResult.Show(note!="");
    }

    async Task ChooseProgramZip()
    {
        if(zipReading!=null){zipReading.Cancel();return;}
        if(!ready||busy||closing||sheet.Active||publicRelease?.WindowsZip is not {} archive)return;
        string filename;
        try
        {
            var picker=new Microsoft.Win32.OpenFileDialog{
                Title="Выберите ZIP с программой CarrierPrism "+archive.Title,
                Multiselect=false,CheckFileExists=true,AddToRecent=false,RestoreDirectory=true,
                DereferenceLinks=false,Filter="Архив программы (*.zip)|*.zip"};
            if(picker.ShowDialog(this)!=true)return;
            filename=picker.FileName;
        }
        catch(Exception ex)when(ex is System.IO.IOException or UnauthorizedAccessException or
              System.Runtime.InteropServices.COMException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowZipCheck("Не удалось открыть окно выбора файла. Повторите попытку.","Warning");
            return;
        }
        await CheckProgramFile(archive,filename);
    }

    async Task CheckProgramFile(ProjectArchive archive,string path)
    {
        if(!ready||busy||closing||closed||zipReading!=null||publicRelease?.WindowsZip!=archive)return;
        using var cts=zipReading=new CancellationTokenSource();
        ProgramCheckAccess();
        ShowZipCheck("Сверяем ZIP на компьютере…","Secondary");
        try
        {
            var match=await ReleaseArchive.Compare(archive,path,cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if(closing||closed||publicRelease?.WindowsZip!=archive)return;
            var (note,tone)=match switch
            {
                ZipMatch.Equal=>("Размер и SHA-256 выбранного ZIP совпадают с данными GitHub.","Good"),
                ZipMatch.Length=>("Размер отличается от файла на GitHub. Проверьте версию и дождитесь окончания скачивания.","Warning"),
                ZipMatch.Content=>("SHA-256 отличается. Не запускайте программу из этого ZIP. Скачайте архив нужного выпуска заново.","Danger"),
                ZipMatch.NotLocal=>("Выберите обычный ZIP на локальном диске без ссылок и перенаправлений.","Warning"),
                _=>("Не удалось прочитать файл. Закройте программы, занявшие архив, и попробуйте снова.","Warning")
            };
            ShowZipCheck("CarrierPrism "+archive.Title+" · "+note,tone);
        }
        catch(OperationCanceledException)when(cts.IsCancellationRequested)
        {
            if(!closing&&!closed)ShowZipCheck("Сверка ZIP остановлена.","Secondary");
        }
        finally
        {
            zipReading=null;
            if(!closing&&!closed)ProgramCheckAccess();
        }
    }
}
