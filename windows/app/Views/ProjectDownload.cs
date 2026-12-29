using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    AppRelease? publicRelease;
    bool programMetadataConflict;
    string rejectedProgramZip="";
    sealed class UpdateSteps:StackPanel
    {
        internal readonly TextBlock Summary=Body("",14,"Secondary").Pad(0,5);
        internal readonly StackPanel Instructions=Stack();
    }
    WeakReference<UpdateSteps>? updateSteps;
    CancellationTokenSource? zipReading;
    ActionButton checkProgramZip=null!,copyProgramZip=null!;
    readonly TextBlock zipResult=Body("",13.5,"Secondary");

    void MakeProgramCheck(StackPanel summary,WrapPanel links)
    {
        copyProgramZip=links.Put(Btn("Скопировать ссылку на ZIP",()=>{
            if(!LocalOnly&&!programMetadataConflict&&ready&&!busy&&!closing&&zipReading==null&&
               publicRelease?.PackageLink(SupportReport.AppVersion) is {} url)CopyText(url);
        },"copy").Pad(0,10,9,0));
        copyProgramZip.Show(false);
        checkProgramZip=links.Put(Btn("Распознать ZIP программы",()=>_=ChooseProgramZip(),"verified").Pad(0,10,9,0));
        links.Put(Btn("Как обновить",UpdateGuide,"book").Pad(0,10,9,0));
        AutomationProperties.SetLiveSetting(zipResult,AutomationLiveSetting.Polite);
        summary.Put(links);
        summary.Put(zipResult.Pad(0,9,0,0).Show(false));
    }

    // The executing release cannot contain its own final ZIP digest. Always
    // describe the embedded history separately from a live GitHub response.
    static readonly Lazy<string> archiveRange=new(()=>
    {
        var versions=PublishedArchives.All.Select(a=>System.Version.Parse(a.Version)).Distinct().Order().ToArray();
        return versions.Length switch
        {
            0=>"Встроенная история выпусков недоступна.",
            1=>"Без сети можно распознать выпуск "+versions[0]+".",
            _=>"Без сети можно распознать выпуски из истории с "+versions[0]+" по "+versions[^1]+"."
        };
    });

    string CurrentArchiveHelp(bool completed=false)
    {
        if(programMetadataConflict)return "Не запускайте этот ZIP. Данные GitHub и встроенной истории расходятся. Сверьте номер версии и редакцию на странице выпуска.";
        if(!completed&&zipReading!=null)return "Сейчас идёт сверка ZIP. Дождитесь результата или нажмите «Остановить сверку».";
        if(rejectedProgramZip!="")return rejectedProgramZip;
        if(LocalOnly||publicRelease?.State=="offline")
            return "Для проверки нового выпуска запустите CarrierPrism с доступом к сети без параметра --offline.";
        if(programLookup!=null)return "Дождитесь ответа GitHub. После проверки выберите свой ZIP.";
        if(publicRelease?.RetryTime is {} next)
            return $"GitHub временно ограничил запросы. Повторите проверку после {next:HH:mm:ss} ({next:dd.MM}, местное время).";
        if(publicRelease is {Tagged:true} release)
        {
            if(System.Version.Parse(release.Version)<System.Version.Parse(SupportReport.AppVersion))
                return "Выпуск "+release.Version+" на GitHub старше вашей версии. Обновлять программу этим файлом не нужно.";
            if(release.State=="pending")return "Архив для Windows ещё не готов. Проверьте обновления позже.";
            if(release.WindowsZip is {} file)return "Выберите «Сверить ZIP программы». Выпуск на GitHub · "+file.Title+".";
            return "GitHub не передал SHA-256. Для сверки свежего ZIP повторите проверку позже.";
        }
        return "Чтобы сверить свежий ZIP, нажмите «Проверить обновления» и выберите файл ещё раз.";
    }

    void RefreshArchiveHelp(UpdateSteps page)
    {
        bool blocked=programMetadataConflict||rejectedProgramZip!="";
        string local=publicRelease?.WindowsZip==null&&zipReading==null&&programLookup==null&&PublishedArchives.All.Count>0?
            " Для этого выберите «Распознать ZIP программы».":"";
        page.Summary.Text=CurrentArchiveHelp()+" "+archiveRange.Value+local;
        page.Summary.Ink(blocked?"Danger":"Secondary");
        if(blocked)page.Children.Remove(page.Instructions);
        else if(!page.Children.Contains(page.Instructions))page.Put(page.Instructions);
    }

    void UpdateGuide()
    {
        var page=new UpdateSteps();
        updateSteps=new(page);
        page.Put(Text("Проверка ZIP",16,"Ink",true,true));
        AutomationProperties.SetLiveSetting(page.Summary,AutomationLiveSetting.Polite);
        page.Put(page.Summary);
        var body=page.Instructions;
        void Step(string name,string hint)
        {
            body.Put(Divider(13));
            body.Put(Text(name,16,"Ink",true,true));
            body.Put(Body(hint,14,"Secondary").Pad(0,5));
        }
        Step("1. Найдите архив Windows",
                "В имени архива есть Portable и Windows-x64. Исходники поставляются отдельно без готовой программы. Сравнение размера и SHA-256 проходит на компьютере. Файл никуда не отправляется.");
        Step("2. Извлеките файлы в новую папку",
                "После успешной сверки щёлкните ZIP правой кнопкой → «Извлечь всё». Если Windows скрывает расширения, ищите CarrierPrism с типом «Приложение» рядом с Data и README.txt.");
        Step("3. Сохраните данные",
                "Дождитесь конца операций и закройте CarrierPrism. Создайте резервную копию всей папки. Замените в рабочей папке только CarrierPrism.exe и README.txt. Оставьте свою Data.");
        Step("4. Что нужно для возврата профиля", ReturnCompatibility);
        RefreshArchiveHelp(page);
        sheet.ShowContent("Как обновить CarrierPrism",page,[Btn("Понятно",sheet.Dismiss,style:"Primary")],"book",626);
    }

    void ProgramCheckAccess()
    {
        if(appCheck==null||checkProgramZip==null)return;
        if(updateSteps!=null&&updateSteps.TryGetTarget(out var page)&&sheet.Owns(page))RefreshArchiveHelp(page);
        appCheck.IsEnabled=!LocalOnly&&ready&&!busy&&!closing&&zipReading==null&&programLookup==null&&publicRelease?.RetryTime==null;
        var archive=publicRelease?.WindowsZip;
        bool canCopy=!LocalOnly&&!programMetadataConflict&&publicRelease?.PackageLink(SupportReport.AppVersion)!=null;
        copyProgramZip.Show(canCopy);
        copyProgramZip.IsEnabled=canCopy&&appCheck.IsEnabled;
        if(canCopy)copyProgramZip.Hint("Прямая ссылка на "+archive!.Name+" с GitHub");
        checkProgramZip.IsEnabled=!closing&&programLookup==null&&(zipReading!=null||ready&&!busy);
        SetButton(checkProgramZip,zipReading!=null?"Остановить сверку":
            archive==null?"Распознать ZIP программы":"Сверить ZIP программы",
            zipReading!=null?"close":"verified");
        checkProgramZip.Hint(zipReading!=null?"Завершить проверку без изменения файла":
            programMetadataConflict?"Данные GitHub и истории расходятся. Файл останется на компьютере.":
            archive==null?archiveRange.Value+" Сверяем размер и SHA-256 на компьютере.":
            archive.Name+" · "+SizeString(archive.Size)+"\nСравним размер и SHA-256 с данными GitHub. Файл останется на компьютере.");
    }

    void ShowZipCheck(string note,string color,bool rejected=false)
    {
        rejectedProgramZip=rejected?note:"";
        zipResult.Text=note;zipResult.Ink(color);zipResult.Show(note!="");
    }

    async Task ChooseProgramZip()
    {
        if(zipReading!=null){zipReading.Cancel();return;}
        if(!ready||busy||closing||closed||sheet.Active||programLookup!=null)return;
        var archive=publicRelease?.WindowsZip;
        string filename;
        try
        {
            var picker=new Microsoft.Win32.OpenFileDialog{
                Title=archive==null?"Выберите ZIP с программой":"Выберите ZIP с программой CarrierPrism "+archive.Title,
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

    // Reveal a result next to the button the reader actually used. Do not
    // follow it if they have scrolled, changed pages or started another check.
    long aboutReveal;
    Action FollowAboutResult(ActionButton source,FrameworkElement result)
    {
        long sequence=++aboutReveal;
        if(current!=Section.About||!source.IsVisible||pages[Section.About] is not ScrollViewer scroll||
            SmoothScroll.Running(scroll))return ()=>{};
        double top=source.TranslatePoint(new Point(),scroll).Y;
        if(top>=scroll.ViewportHeight||top+source.ActualHeight<=0)return ()=>{};
        double initial=scroll.VerticalOffset;
        long epoch=SmoothScroll.Epoch(scroll);
        return ()=>Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,()=>{
            if(sequence!=aboutReveal||closing||closed||sheet.Active||current!=Section.About||
                !result.IsVisible||epoch!=SmoothScroll.Epoch(scroll)||
                Math.Abs(initial-scroll.VerticalOffset)>1)return;
            double y=result.TranslatePoint(new Point(),scroll).Y;
            double bottom=y+result.ActualHeight;
            if(y<0||result.ActualHeight>scroll.ViewportHeight)
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset+y-8);
            else if(bottom>scroll.ViewportHeight)
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset+bottom-scroll.ViewportHeight+8);
        });
    }

    async Task CheckProgramFile(ProjectArchive? archive,string path)
    {
        if(!ready||busy||closing||closed||zipReading!=null||programLookup!=null||publicRelease?.WindowsZip!=archive)return;
        var reveal=FollowAboutResult(checkProgramZip,zipResult);
        using var cts=zipReading=new CancellationTokenSource();
        ProgramCheckAccess();
        ShowZipCheck("Сверяем ZIP на компьютере…","Secondary");
        try
        {
            var result=await ReleaseArchive.Inspect(archive,path,cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if(closing||closed||publicRelease?.WindowsZip!=archive)return;
            if(result is {Status:ZipMatch.Historical,Identified:{} saved})
            {
                string text=saved.Product+" "+saved.Title+(saved.EarlierName?" (прежнее название CarrierPrism)":"")+
                    ". Размер и SHA-256 совпадают со встроенной историей выпусков.";
                if(programMetadataConflict)text+=" Данные GitHub для сверки использовать нельзя.";
                else if(archive!=null)text+=" На GitHub выбран другой комплект · "+archive.Title+".";
                ShowZipCheck(text,archive==null?"Ink":"Warning");
                return;
            }
            if(result.Status==ZipMatch.Conflict)programMetadataConflict=true;
            var (note,tone)=result.Status switch
            {
                ZipMatch.Equal=>("CarrierPrism "+archive!.Title+" · Размер и SHA-256 выбранного ZIP совпадают с данными GitHub.","Good"),
                ZipMatch.Conflict=>("Данные GitHub и встроенной истории выпусков расходятся. Не запускайте файл. Проверьте номер версии и редакцию на странице выпуска.","Danger"),
                ZipMatch.Unknown=>("Версию ZIP не удалось определить по встроенной истории. "+
                    CurrentArchiveHelp(completed:true),"Warning"),
                ZipMatch.Length=>("Размер отличается от файла на GitHub. Проверьте версию и дождитесь окончания скачивания.","Warning"),
                ZipMatch.Content=>("SHA-256 отличается. Не запускайте программу из этого ZIP. Скачайте архив нужного выпуска заново.","Danger"),
                ZipMatch.NotLocal=>("Выберите обычный ZIP на локальном диске без ссылок и перенаправлений.","Warning"),
                _=>("Не удалось прочитать файл. Закройте программы, занявшие архив, и попробуйте снова.","Warning")
            };
            ShowZipCheck(note,tone,result.Status is ZipMatch.Content or ZipMatch.Length);
        }
        catch(OperationCanceledException)when(cts.IsCancellationRequested)
        {
            if(!closing&&!closed)ShowZipCheck("Сверка ZIP остановлена.","Secondary");
        }
        finally
        {
            zipReading=null;
            if(!closing&&!closed){ProgramCheckAccess();reveal();}
        }
    }
}
