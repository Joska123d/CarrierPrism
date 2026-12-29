using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Independent of the selected device, firmware, iOS filters and USB session.
    static readonly TimeSpan ProgramInterval=TimeSpan.FromHours(6);
    static readonly TimeSpan ProgramRetryInterval=TimeSpan.FromMinutes(30);
    static readonly TimeSpan ProgramStartupDelay=TimeSpan.FromSeconds(5);
    readonly DispatcherTimer programClock=new(DispatcherPriority.Background);
    readonly SlideSwitch autoProgramCheck=new(),notifyProgramUpdate=new();
    readonly TextBlock programCheckHint=Body(""),programNotifyHint=Body("");
    readonly TextBlock programNoticeText=Text("",14,"AccentInk",true,true);
    Border? programBanner;
    ActionButton programDetails=null!;
    TimeSpan programDue;
    CancellationTokenSource? activeProgramCheck;
    bool automaticProgramCheck,programFileDialog;
    string announcedVersion="",hiddenVersion="";

    FrameworkElement ProgramNotice()
    {
        var row=Cols(0,-1,0,0);
        var icon=row.Put(Glyph("release",19,"Accent").Pad(6,0,11));
        row.SizeChanged+=(_,e)=>icon.Show(e.NewSize.Width>=470);
        AutomationProperties.SetLiveSetting(programNoticeText,AutomationLiveSetting.Polite);
        programNoticeText.VerticalAlignment=VerticalAlignment.Center;
        row.Put(programNoticeText.Pad(3,0,8),1);
        programDetails=row.Put(Btn("Подробнее",OpenProgramNotice,style:"Basic")
            .NameAs("Открыть сведения об обновлении CarrierPrism"),2);
        row.Put(Icon("close","Скрыть это обновление до перезапуска",DismissProgramNotice).Pad(6),3);
        programBanner=Card(row,8,"Tint",12,null).Pad(0,0,0,10).Show(false);
        programClock.Tick+=async (_,_)=>await RunDueProgramCheck();
        Closed+=(_,_)=>{programClock.Stop();activeProgramCheck?.Cancel();};
        return programBanner;
    }

    void DismissProgramNotice()
    {
        hiddenVersion=announcedVersion;
        RenderProgramNotice();
    }

    void OpenProgramNotice()
    {
        if(sheet.Active||busy||closing||closed||LocalOnly)return;
        DismissProgramNotice();
        Navigate(Section.About);
        if(pages[Section.About] is ScrollViewer scroll)
        {
            SmoothScroll.Cancel(scroll);
            scroll.ScrollToTop();
        }
    }

    void RenderProgramNotice()
    {
        if(programBanner==null)return;
        bool show=!LocalOnly&&!closing&&preferences.AutoProgramCheck&&preferences.NotifyProgramUpdate&&
            announcedVersion.Length>0&&announcedVersion!=hiddenVersion;
        programDetails.IsEnabled=!busy&&!writing;
        if(show)programNoticeText.Text="Доступен CarrierPrism "+announcedVersion;
        programBanner.Show(show);
    }

    void SyncProgramSettings()
    {
        autoProgramCheck.IsChecked=preferences.AutoProgramCheck;
        notifyProgramUpdate.IsChecked=preferences.NotifyProgramUpdate;
        autoProgramCheck.IsEnabled=ready&&!writing&&!closing;
        notifyProgramUpdate.IsEnabled=autoProgramCheck.IsEnabled&&preferences.AutoProgramCheck;
        programCheckHint.Text=(LockedOffline?"Проверка приостановлена до обычного запуска. ":
            LocalOnly?"Проверка продолжится после подключения к интернету. ":"")+
            "При запуске и затем раз в 6 часов запрашивать номер последней версии на GitHub. Скачивание и установка вручную.";
        programNotifyHint.Text=preferences.AutoProgramCheck?
            "Показывать сообщение в окне, когда выйдет новая версия CarrierPrism. Результат последней проверки можно посмотреть в разделе «О программе».":
            "Для уведомлений включите проверку обновлений CarrierPrism. Ваш выбор сохранён.";
    }

    void SetProgramPreferences()
    {
        if(painting||!ready||writing||closing||closed)return;
        bool enabled=autoProgramCheck.IsChecked==true;
        bool changed=enabled!=preferences.AutoProgramCheck;
        preferences.AutoProgramCheck=enabled;
        preferences.NotifyProgramUpdate=notifyProgramUpdate.IsChecked==true;
        if(changed)
        {
            if(!enabled&&automaticProgramCheck)InterruptProgramCheck();
            if(enabled)programDue=Uptime+ProgramStartupDelay;
            ArmProgramClock();
        }
        RenderProgramNotice();
        UpdateSettingsView();
        QueueSettings();
    }

    void InterruptProgramCheck()
    {
        activeProgramCheck?.Cancel();
        if(programLookup is AdapterClient lookup)_=lookup.ShutdownAsync();
    }

    void ProgramNetworkChanged(bool initial)
    {
        if(initial)programDue=Uptime+ProgramStartupDelay;
        if(LocalOnly)
        {
            if(programLookup!=null)programDue=TimeSpan.Zero;
            InterruptProgramCheck();
        }
        else if(programDue<=Uptime)programDue=Uptime+ProgramStartupDelay;
        RenderProgramNotice();
        ArmProgramClock();
    }

    void ArmProgramClock()
    {
        programClock.Stop();
        if(LocalOnly||!preferences.AutoProgramCheck||closed||closing)return;
        var delay=programDue-Uptime;
        if(publicRelease?.RetryTime is {} next&&next-DateTimeOffset.Now>delay)
            delay=next-DateTimeOffset.Now;
        programClock.Interval=delay<TimeSpan.FromSeconds(1)?TimeSpan.FromSeconds(5):delay;
#if !QA
        // QA advances the same code explicitly. No live checks from demo windows.
        programClock.Start();
#endif
    }

    async Task RunDueProgramCheck()
    {
        programClock.Stop();
        if(LocalOnly||!preferences.AutoProgramCheck||closed||closing)return;
        if(!ready||busy||writing||waitingForClose||sheet.Active||programFileDialog||programLookup!=null||
            zipReading!=null||Uptime<programDue||publicRelease?.RetryTime!=null)
        {
            ArmProgramClock();
            return;
        }
        await CheckPrism(automatic:true);
    }
}
