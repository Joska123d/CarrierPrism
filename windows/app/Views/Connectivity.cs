using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    readonly DispatcherTimer networkClock=new(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(3)};
    readonly SlideSwitch forceOffline=new();
    readonly TextBlock networkName=Natural("",12,"Muted",true),networkSummary=Body(""),networkZipHint=Body("");
    readonly Vector networkGlyph=Glyph("globe",15,"Muted");
    readonly Border networkDot=Card(null,0,"Scroll",4,null);
    ActionButton networkBadge=null!,networkZipButton=null!;
    NetworkMode Network {get;}
    string NetworkHint=>LockedOffline?"Запустите программу без --offline.":
        preferences.ForceOffline?"Отключите автономный режим в настройках.":
        "При восстановлении соединения доступ вернётся автоматически.";
    string OfflineDetails=>LockedOffline?IsolatedHelp:"Доступны сохранённые каталоги и встроенный гид. "+NetworkHint;
    string ProgramNetworkMessage=>LocalOnly?"Для проверки обновлений нужен интернет. "+NetworkHint+" ZIP прошлых выпусков можно проверить на ПК.":
        "Проверьте версию на GitHub или выберите ZIP программы. Для распознавания прежних выпусков интернет не нужен.";

    void MakeNetworkBadge()
    {
        networkBadge=topbar.Put(Btn("Доступ к интернету",()=>{
            if(sheet.Active||closing)return;
            Navigate(Section.Settings);
            if(pages[Section.Settings] is ScrollViewer scroll)
            {
                SmoothScroll.Cancel(scroll);
                scroll.ScrollToTop();
            }
            forceOffline.Focus();
        },style:"QuietButton").Pad(0,0,9),3);
        networkBadge.VerticalAlignment=VerticalAlignment.Center;
        networkBadge.Padding=new Thickness(10,4,10,4);
        networkBadge.Radius=new CornerRadius(14);
        networkDot.Width=networkDot.Height=7;
        networkDot.VerticalAlignment=VerticalAlignment.Center;
        networkBadge.Content=Line(networkDot,networkGlyph.Pad(6),networkName.Pad(7));
        WindowChrome.SetIsHitTestVisibleInChrome(networkBadge,true);
        PaintNetwork();
    }
    void PaintNetwork()
    {
        bool local=LocalOnly;
        Title=local?"CarrierPrism · Автономный режим":"CarrierPrism";
        var caption=LockedOffline?"Только файлы":preferences.ForceOffline?"Автономно":local?"Без интернета":"В сети";
        networkName.Text=caption;
        networkName.Ink(local?"Secondary":"Muted");
        networkDot.Paint(Border.BackgroundProperty,local?"Warning":"Good");
        var tip=local?OfflineDetails:"Доступ к интернету по данным Windows. Открыть настройки сети.";
        networkBadge.NameAs(caption+" · Настройки доступа к интернету").Hint(tip);
    }
    Border NetworkCard()
    {
        var box=Stack();
        box.Put(Text("Подключение к интернету",18,"Ink",true,true).Pad(0,0,0,12));
        var row=Cols(0,-1);
        row.Put(Box("globe","Accent","Tint",37,19).Pad(0,0,15));
        row.Put(Stack(Text("Автономный режим",15,"Ink",true,true),networkSummary.Pad(0,3)),1);
        forceOffline.Content=row;
        forceOffline.SetBinding(System.Windows.Automation.AutomationProperties.HelpTextProperty,
            new System.Windows.Data.Binding(nameof(TextBlock.Text)){Source=networkSummary,Mode=System.Windows.Data.BindingMode.OneWay});
        forceOffline.Checked+=(_,_)=>SetForceOffline(true);
        forceOffline.Unchecked+=(_,_)=>SetForceOffline(false);
        box.Put(forceOffline.NameAs("Автономный режим"));
        return Card(box,21);
    }
    void SyncNetworkSettings()
    {
        forceOffline.IsChecked=LockedOffline||preferences.ForceOffline;
        forceOffline.IsEnabled=!LockedOffline&&ready&&!busy&&!writing&&!closing;
        networkSummary.Text=LockedOffline?IsolatedHelp:
            preferences.ForceOffline?"Включён вручную. Программа использует файлы на ПК. Чтобы автоматически подключаться к интернету, выключите этот режим.":
            LocalOnly?"Сейчас нет доступа к интернету. Доступны встроенный гид и кеш. Когда Windows обнаружит соединение, программа вернётся в сеть сама.":
            "Сейчас в сети. При потере связи программа перейдёт на локальные данные и сама вернётся в сеть. Включите переключатель, чтобы работать без интернета постоянно.";
        if(!LockedOffline&&busy)networkSummary.Text+=" Сменить режим можно после завершения операции.";
        networkZipHint.Text=LocalOnly?"Для сверки архива с Apple нужен интернет. "+NetworkHint:
            @"Сверьте ZIP из Data\Originals с прошивкой Apple через интернет. После проверки подписи профили можно добавить в кеш.";
        if(networkZipButton!=null)
        {
            networkZipButton.Show(!LocalOnly);
            networkZipButton.IsEnabled=ready&&!busy&&!closing&&!LocalOnly;
        }
    }

    void StartNetworkMode()
    {
        if(!LockedOffline)
        {
            Network.SetForced(preferences.ForceOffline);
            if(!networkClock.IsEnabled)
            {
                networkClock.Tick+=CheckConnectivity;
#if !QA
                networkClock.Start();
#endif
            }
        }
        ApplyNetwork(false,initial:true);
    }

    void CheckConnectivity(object? sender,EventArgs args)
    {
        if(closing||closed||!ready||LockedOffline)return;
        var before=LocalOnly;
        if(Network.Refresh()&&before!=LocalOnly)ApplyNetwork(before);
    }

    void SetForceOffline(bool value)
    {
        if(painting||!ready||closing||closed||busy||writing||LockedOffline)return;
        var before=LocalOnly;
        preferences.ForceOffline=value;
        Network.SetForced(value);
        QueueSettings();
        ApplyNetwork(before);
    }

    void ApplyNetwork(bool before,bool initial=false)
    {
        PaintNetwork();
        var local=LocalOnly;
        if(!initial&&before!=local&&local)
        {
            // Do not kill or replay a USB command, file import or removal.
            releaseClock.Stop();
            releasePending=false;
            CancelVersions();
            if(checking!=null)CancelReleaseCheck();
            if(programLookup is AdapterClient lookup)_=lookup.ShutdownAsync();
            if(!writing&&operation is "download" or "originals" or "catalog" or "compare_original" or "archive_check")
                CancelNow();
        }
        profiles.SetOffline(local);
        downloads.SetOffline(local);
        if(initial||publicRelease==null)
        {
            appUpdate.Text=ProgramNetworkMessage;
            appUpdate.Ink("Secondary");
        }
        appCheck.Show(!local);
        if(initial)return;
        if(HasIndex)UpdateDownloadNotice();
        else if(!busy)ChangedFirmware();
        if(current==Section.Storage&&!busy)RenderStorage();
        if(before!=local)
        {
            Record(local?preferences.ForceOffline?"Автономный режим включён вручную.":"Нет интернета. Используем данные с компьютера.":
                "Соединение восстановлено. Сетевые функции доступны.");
            if(!local)
            {
                releaseIssue="";
                ArmCheck();
                nextRelease=Uptime+TimeSpan.FromHours(1);
                nextVersionCheck=TimeSpan.Zero;
                if(current==Section.Releases)
                {
                    releaseVisitDue=true;
                    RequestPageCheck();
                }
                else TryRefreshVersions();
            }
        }
        RenderReleases();
        UpdateAccess();
    }
}
