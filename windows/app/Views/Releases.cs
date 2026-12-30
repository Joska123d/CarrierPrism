using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Automation;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// Device-independent releases. Selection here never edits the current download,
// plan or active lines. Only the explicit "open" action changes the download view.
internal sealed partial class ShellWindow
{
    readonly ComboBox releasePhone=Picker("Проверять выпуски для этой модели");
    readonly TextBlock releasePlaceholder=Text("Выберите модель",13.5,"Muted");
    readonly SlideSwitch autoRelease=new(),previewRelease=new(),betaRelease=new(),packageRelease=new();
    readonly DispatcherTimer releaseClock=new();
    readonly HashSet<Firmware> checkedReleases=[],completedTransfers=[],archivedReleases=[];
    readonly TextBlock releaseTrust=Body("",13.5,"Secondary"),releaseSaved=Body("",13.5,"Good");
    bool autoTransfer,firstReleaseRequest=true;
    ActionButton updatePrism=null!,viewSignatures=null!;
    readonly Border releaseDot=Card(null,0,"Accent",5,"Rail");
    // Lifetime is one session. We never persist a history of watched models.
    readonly HashSet<(string Product,string Build,string Channel)> seenReleases=[];
    bool Unread(ReleaseFeed? data)
        =>data is {Fresh:true,Newer:true,Latest:{} build}&&
          !seenReleases.Contains((data.Product,build.Build,build.Channel));
    void AcknowledgeRelease()
    {
        if(feed is {Fresh:true,Latest:{} build})seenReleases.Add((feed.Product,build.Build,build.Channel));
    }
    readonly Border releaseBadge=Card(null,0,"Tint",12,null);
    readonly TextBlock releaseHeading=Text("",23,"Ink",true,true),releaseCaption=Body("",14,"Secondary"),
        releaseTime=Body("",12.8),releaseCaveat=Body("",13.4,"Warning"),releaseStep=Body("",13.5,"AccentInk"),
        releaseTotals=Text("",17,"Ink",true,true),releaseNotes=Body(""),changeMatched=Text("",13,"Muted"),
        releaseChannel=Text("",13,"Secondary");
    readonly Grid releaseControls=Cols(-1,0,0),releaseHero=Cols(0,-1),releaseFilter=Cols(-1,0);
    readonly StackPanel releaseRows=Stack(),releaseStatus=Stack();
    ActionButton fileChanges=null!;
    ReleaseDiff? filteredChanges;
    bool filesOnlyChanges;
    readonly WrapPanel releaseButtons=new();
    readonly Vector releaseIcon=Glyph("release",28,"Accent");
    ActionButton checkButton=null!,openRelease=null!,channelButton=null!,useMatchingPhone=null!;
    Border diffCard=null!;
    TextBox releaseQuery=null!;
    ScrollViewer releaseScroll=null!;
    ReleaseFeed? feed;
    ReleaseDiff? diff;
    CancellationTokenSource? checking;
    IAdapter? releaseWorker;
    TimeSpan nextRelease;
    int firstChange;
    enum ReleaseCheck { Scheduled, Page, Manual }
    ReleaseCheck runningCheck;
    Firmware? checkingBasis;
    PhoneModel? sessionPhone;
    bool releaseEditing,miniRelease,releasePending;
    // One automatic visit per current model and channel selection. A manual or
    // scheduled lookup fulfils it too. Stopping or failing consumes the visit,
    // but deferring behind an existing worker does not. Never persist this bit.
    bool releaseVisitDue=true;
    bool ReleaseRunning=>releasePending||checking is {IsCancellationRequested:false};
    const string CheckTitle="Проверить";
    const string RepeatCheck="Нажмите «"+CheckTitle+"» или F5.";
    string releaseIssue="";
    PhoneModel? WatchModel=>releasePhone.SelectedItem as PhoneModel;

    UIElement MakeReleases()
    {
        var stack=Stack();
        var tile=Stack();
        tile.Put(Text("Модель устройства · iPhone или iPad Cellular",12.5,"Muted",true).Pad(1,0,0,7));
        tile.Put(releaseControls);
        releaseControls.Put(releasePhone);
        releaseControls.Put(releasePlaceholder.Pad(11,0,33)).IsHitTestVisible=false;
        useMatchingPhone=releaseControls.Put(Icon("device","Выбрать подключённое устройство",()=>{
            if(connected?.Target is {} target)releasePhone.SelectedItem=models.FirstOrDefault(x=>Fits(x,target));
        }).Pad(9),1);
        checkButton=releaseControls.Put(Btn(CheckTitle,()=>{
            if(ReleaseRunning)StopVisibleCheck();
            else _=CheckReleases();
        },"refresh","Primary").Pad(9),2);
        foreach(var b in new[]{checkButton,useMatchingPhone})b.Height=38;
        var mode=tile.Put(Cols(-1,0).Pad(0,8));
        mode.Put(releaseChannel).VerticalAlignment=VerticalAlignment.Center;
        channelButton=mode.Put(Btn("Параметры",OpenReleasePreferences,"sliders","QuietButton")
            .NameAs("Параметры проверки выпусков ОС").Hint("Настроить автопроверку, загрузку профилей и показ предварительных версий"),1);
        stack.Put(Card(tile,17).Pad(0,0,0,14));
        releaseBadge.Child=releaseIcon;
        releaseBadge.Width=releaseBadge.Height=54;
        releaseHero.Put(releaseBadge.Pad(0,1,16)).VerticalAlignment=VerticalAlignment.Top;
        releaseHero.Put(releaseStatus,1);
        releaseStatus.Put(releaseHeading);
        releaseStatus.Put(releaseCaption.Pad(0,5));
        releaseStatus.Put(releaseTime.Pad(0,9));
        releaseStatus.Put(releaseStep.Pad(0,10));
        releaseStatus.Put(releaseTrust.Pad(0,10));
        releaseStatus.Put(releaseSaved.Pad(0,7));
        releaseStatus.Put(releaseCaveat.Pad(0,10));
        releaseStatus.Put(releaseButtons);
        openRelease=releaseButtons.Put(Btn("Открыть в загрузках",()=>_=ShowRelease(null),"folder","Basic").Pad(0,15,12));
        pickPair=releaseButtons.Put(Btn("Сравнить выпуски",PickPair,"compare").Pad(0,15,12));
        releaseStatus.Put(pairNotice.Pad(0,9));
        viewSignatures=releaseButtons.Put(Btn("Анализ подписей",ShowSignatureAnalysis,"verified","Basic").Pad(0,15,12));
        updatePrism=releaseButtons.Put(Btn("Выпуски CarrierPrism",()=>OpenProject(
            "https://github.com/Joska123d/CarrierPrism/releases/latest"),"external","Basic").Pad(0,15,12));
        stack.Put(Card(releaseHero,21).Pad(0,0,0,14));
        var details=Stack();
        var diffHeader=details.Put(Cols(-1,0));
        diffHeader.Put(releaseTotals);
        leavePair=diffHeader.Put(Icon("close","Вернуться к последнему выпуску",()=>{ClearPair();RenderReleases();}).Pad(6),1);
        details.Put(releaseNotes.Pad(0,5,0,14));
        fileChanges=details.Put(Btn("Изменения файлов",()=>{
            filesOnlyChanges=!filesOnlyChanges;firstChange=0;ShowChanges();
        },"filter","QuietButton").Pad(0,0,0,9));
        fileChanges.HorizontalAlignment=HorizontalAlignment.Left;
        details.Put(watchPane);
        details.Put(releaseFilter);
        releaseFilter.Put(Search("Пакет, регион или версия",out releaseQuery,_=>{firstChange=0;ShowChanges();}));
        releaseQuery.Hint("Поиск по названию, оператору, региону и обеим версиям пакета. Например «МТС Беларусь 74.0».");
        releaseFilter.Put(changeMatched.Pad(12,0,1),1).VerticalAlignment=VerticalAlignment.Center;
        details.Put(releaseRows.Pad(0,9));
        diffCard=stack.Put(Card(details,19).Pad(0,0,0,14));
        if(!LockedOffline)stack.Put(Body("Проверка работает без подключения устройства. При скачивании программа сверяет каждый пакет заново. Установка профилей всегда требует вашего подтверждения.").Pad(3,0,4,12));
        ((ChoicePicker)releasePhone).ModelSearch=()=>LookupModel(releasePhone);
        releasePhone.SelectionChanged+=(_,_)=>{
            if(releaseEditing||!ready||WatchModel==null)return;
            sessionPhone=WatchModel;
            preferences.WatchProduct=WatchModel.Product;
            QueueSettings();
            ClearRelease();
        };
        releaseClock.Tick+=(_,_)=>{
            releaseClock.Interval=TimeSpan.FromSeconds(45);
            if(!ready||busy||closing||closed||!preferences.AutoCheck||checking!=null||versionRequest!=null||sheet.Active)return;
            if(releasePending)TryPendingRelease();
            else if(WatchModel!=null&&Uptime>=nextRelease)_=CheckReleases(ReleaseCheck.Scheduled);
            else TryRefreshVersions(true);
        };
        releaseScroll=Scroll(stack,reserve:true);
        RenderReleases();
        return releaseScroll;
    }
    void OpenReleasePreferences()
    {
        if(current!=Section.Releases||closing||sheet.Active||!channelButton.IsEnabled)return;
        backToReleases.Show(true);
        Navigate(Section.Settings);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            if(current!=Section.Settings||!backToReleases.IsVisible||sheet.Active||drawer||closing)return;
            var scroll=(ScrollViewer)pages[Section.Settings];
            SmoothScroll.Cancel(scroll);
            if(autoRelease.IsEnabled)autoRelease.Focus();else backToReleases.Focus();
            if(scroll.Content is UIElement content)
            {
                var heading=releaseSettingsBlock.TranslatePoint(new Point(),content);
                // Keep the first switch completely visible when the description
                // wraps to additional lines in a compact or localized window.
                var first=autoRelease.TranslatePoint(new Point(),content).Y;
                double bottom=first+autoRelease.ActualHeight+8;
                double reveal=Math.Min(first-4,bottom-scroll.ViewportHeight);
                scroll.ScrollToVerticalOffset(Math.Max(0,Math.Max(heading.Y-4,reveal)));
            }
        });
    }

    void LeaveReleasePreferences()
    {
        if(current!=Section.Settings||!backToReleases.IsVisible||closing||sheet.Active)return;
        Navigate(Section.Releases);
        if(current==Section.Releases&&channelButton.Focus())channelButton.BringIntoView();
    }

    void ArrangeReleases(double w)
    {
        var oldCompact=miniRelease;
        miniRelease=w<586;
        // Keep the arrow in the same position while Check changes to Stop.
        checkButton.MinWidth=136;
        releaseBadge.Show(w>=515);
        releaseHeading.FontSize=w<515?20:23;
        changeMatched.Show(!miniRelease);
        if(oldCompact!=miniRelease&&(diff!=null||chosenPair!=null))ShowChanges();
        SetReleaseAccess();
    }
    void StartReleases()
    {
        releaseEditing=true;
        try
        {
            releasePhone.ItemsSource=models;
            releasePhone.SelectedItem=models.FirstOrDefault(x=>x.Product==preferences.WatchProduct);
        }
        finally{releaseEditing=false;}
        SuggestReleasePhone();
        RenderReleases();
        ArmCheck();
        // Filling the Downloads selector and opening this page are independent.
        // Leave the first model-specific search to the first visit. Subscribers
        // who never open Releases still receive the hourly background check.
        nextRelease=Uptime+TimeSpan.FromHours(1);
        RequestPageCheck();
    }
    void ArmCheck()
    {
        nextRelease=Uptime;
        releaseClock.Stop();
        if(LocalOnly)return;
#if QA
        if(Environment.GetEnvironmentVariable("TEST_MODE") is not "autonews")return;
#endif
        if(!ready||closing||closed||!preferences.AutoCheck)return;
        releaseClock.Interval=TimeSpan.FromSeconds(15);
        releaseClock.Start();
    }
    void SuggestReleasePhone(PhoneModel? picked=null)
    {
        // The last explicit choice wins this session, even with another phone
        // connected. Only a choice inside Releases changes the saved preference.
        if(picked!=null)sessionPhone=picked;
        if(!ready||releaseEditing||releasePhone.IsDropDownOpen)return;
        var basis=connected?.Target??SelectedTarget;
        var pick=sessionPhone??models.FirstOrDefault(x=>x.Product==preferences.WatchProduct)
                 ??models.FirstOrDefault(x=>basis!=null&&Fits(x,basis))??iphone.SelectedItem as PhoneModel;
        if(pick==null||ReferenceEquals(pick,WatchModel))return;
        releaseEditing=true;
        try{releasePhone.SelectedItem=pick;}
        finally{releaseEditing=false;}
        ClearRelease();
    }
    void ReleasesOpened()
    {
        SuggestReleasePhone();
        AcknowledgeRelease();
        releaseDot.Show(false);
        if(!releaseVisitDue&&feed!=null&&!ReleaseRunning)
            RenderReleaseStatus();
        RequestPageCheck();
        SetReleaseAccess();
    }
    // Navigation alone must never restart an active check or cancel a transfer.
    void RequestPageCheck()
    {
        if(!releaseVisitDue||releasePending||LocalOnly||current!=Section.Releases||!ready||!preferences.AutoCheck||WatchModel is not {} p||
           closing||closed||waitingForClose)return;
        if(checking is {IsCancellationRequested:false})
        {
            if(autoTransfer||comparingPair||Equals(checkingBasis,CompareFrom(p)))return;
            CancelReleaseCheck();
        }
        releasePending=true;
        releaseIssue="";
        TryPendingRelease();
    }
    // A single pending intent follows the latest selection. It is resumed by
    // the owner of the busy operation, never by polling or a fixed delay.
    void TryPendingRelease(bool sharedDirectory=false)
    {
        if(LocalOnly||!releasePending||closing||closed||waitingForClose)return;
        if(current!=Section.Releases||!preferences.AutoCheck||WatchModel==null)
        {
            releasePending=false;
            RenderReleases();
            return;
        }
        if(!ready||busy||checking!=null||versionRequest!=null)
        {
            releaseStep.Text=busy?"Проверим выпуски после текущей операции…":
                versionRequest!=null?"Обновляем общий список сборок…":"Переключаемся на выбранную модель…";
            RenderReleases();
            return;
        }
        releasePending=false;
        _=CheckReleases(ReleaseCheck.Page,sharedDirectory);
    }
    // The automatic save notice belongs to the displayed release. A separate
    // reference ZIP lives outside the cache and survives both kinds of cleanup.
    void InvalidateCacheNotice(Firmware? removed)
    {
        if(feed?.Target is not {} active||archivedReleases.Contains(active))return;
        if(removed!=null&&(active.Product!=removed.Product||active.Build!=removed.Build||
            !StringComparer.OrdinalIgnoreCase.Equals(active.Hardware,removed.Hardware)))return;
        releaseSaved.Text="";
        releaseSaved.Show(false);
    }
    void ClearRelease()
    {
        releaseVisitDue=true;
        releasePending=false;
        if(checking!=null)CancelReleaseCheck();
        feed=null;diff=null;firstChange=0;releaseIssue="";releaseSaved.Text="";
        ClearPair();
        RenderReleases();ArmCheck();
        RequestPageCheck();
    }
    void SetReleaseOptions(bool auto,bool preview,bool? includeBetas=null)
    {
        bool beta=includeBetas??preferences.Betas;
        var changed=preview!=preferences.Preview||beta!=preferences.Betas;
        if(auto==preferences.AutoCheck&&!changed)return;
        if(!auto&&automaticVersions)CancelVersions();
        if(auto&&!preferences.AutoCheck){nextVersionCheck=TimeSpan.Zero;releaseVisitDue=true;}
        preferences.AutoCheck=auto;preferences.Preview=preview;preferences.Betas=beta;
        if(changed)ClearRelease();
        else
        {
            if(!auto)
            {
                releasePending=false;
                if(autoTransfer)StopVisibleCheck();
                else if(checking!=null&&runningCheck!=ReleaseCheck.Manual)CancelReleaseCheck();
            }
            RenderReleases();ArmCheck();
            if(auto)RequestPageCheck();
        }
    }
    string OfflinePairHint=>"Для сравнения нужны два сохранённых каталога одной модели. "+NetworkHint;
    bool HistoryAvailable=>!LocalOnly||WatchModel!=null&&HistoryChoices(WatchModel).Length>=2;
    void SetReleaseAccess()
    {
        if(checkButton==null)return;
        bool enable=ready&&!closing&&!closed&&!writing;
        releasePlaceholder.Show(WatchModel==null);
        releasePhone.IsEnabled=enable;
        useMatchingPhone.Show(connected?.Target!=null&&!miniRelease);
        useMatchingPhone.IsEnabled=releasePhone.IsEnabled;
        var running=ReleaseRunning;
        checkButton.Show(!LocalOnly||running);
        checkButton.IsEnabled=running||!LocalOnly&&enable&&!busy&&checking==null&&versionRequest==null&&WatchModel!=null;
        SetButton(checkButton,running?"Остановить":CheckTitle,running?"close":"refresh");
        openRelease.IsEnabled=enable&&!busy&&!running&&feed?.Target!=null;
        pickPair.Show(WatchModel!=null&&HistoryAvailable);
        pickPair.IsEnabled=HistoryAvailable&&enable&&!busy&&!running&&checking==null&&versionRequest==null;
        pairNotice.Show(pairNotice.Text.Length>0);
        releaseRows.IsEnabled=enable&&!busy&&!running;
        watchPane.IsEnabled=enable&&!busy&&!running&&checking==null&&versionRequest==null;
        channelButton.IsEnabled=!closing;
        releaseChannel.Text=LocalOnly?"Автономный режим · только с ПК":((preferences.Preview,preferences.Betas) switch
             {
                (true,true)=>"Релизы, RC и бета-версии", (true,false)=>"Релизы и RC",
                (false,true)=>"Релизы и бета-версии", _=>"Только релизы"
             })+
             (preferences.AutoCheck?"   ·   Автопроверка":"   ·   Вручную");
        releaseChannel.Hint(running?"Чтобы прервать операцию, нажмите «Остановить».":LocalOnly?OfflineDetails:
            WatchModel==null?"Сначала выберите модель устройства.":
            !checkButton.IsEnabled?"Проверка станет доступна после текущей операции.":
            (preferences.AutoCheck?"Автопроверка при первом входе и смене модели. ":"")+RepeatCheck);
        if(pendingChoices)ApplyOfferedChoices();
    }
    const string LookupStopped="Проверка остановлена.";
    void StopVisibleCheck()
    {
        if(comparingPair)
        {
            CancelReleaseCheck();
            pairNotice.Text="Сравнение остановлено.";
            RenderReleases();
            return;
        }
        releaseVisitDue=false;
        bool sharedLookup=releasePending&&versionRequest!=null;
        releasePending=false;
        if(sharedLookup||readingFeed)PauseDirectoryRefresh();
        else nextRelease=Uptime+TimeSpan.FromHours(1);
        if(sharedLookup)CancelVersions();
        if(checking!=null)CancelReleaseCheck();
        releaseIssue=autoTransfer?"Автозагрузка остановлена. Уже сохранённые пакеты останутся на компьютере.":
            LookupStopped;
        if(!busy&&!sheet.Active&&!autoTransfer)Say(LookupStopped,"Muted");
        RenderReleases();
    }
    void CancelReleaseCheck()
    {
        if(autoTransfer)strip.StopRequested();
        checking?.Cancel();
        checkButton.IsEnabled=false;
        if(releaseWorker is AdapterClient c)_=c.ShutdownAsync();
    }
    async ValueTask StopReleases()
    {
        releasePending=false;releaseClock.Stop();programRetry?.Stop();checking?.Cancel();versionRequest?.Cancel();
        if(programLookup is AdapterClient appReader)await appReader.DisposeAsync();
        if(versionWorker is AdapterClient v)await v.DisposeAsync();
        if(releaseWorker is AdapterClient c)await c.DisposeAsync();
    }
    Firmware? CompareFrom(PhoneModel m)
    {
        if(connected?.Target is {} a&&Fits(m,a))return a;
        if(SelectedTarget is {} b&&Fits(m,b))return b;
        return sets.FirstOrDefault(x=>x.Total>0&&x.Ios!=""&&Fits(m,x.Target))?.Target;
    }
    async Task CheckReleases(ReleaseCheck reason=ReleaseCheck.Manual,bool sharedDirectory=false)
    {
        if(LocalOnly)return;
        bool manual=reason==ReleaseCheck.Manual,visible=reason!=ReleaseCheck.Scheduled;
        if(checking!=null||versionRequest!=null||busy||closing||closed||waitingForClose||!ready||
           WatchModel is not {} p||!manual&&!preferences.AutoCheck)return;
        releaseVisitDue=false;
        var basis=CompareFrom(p);
        using var cts=new CancellationTokenSource();
        checking=cts;runningCheck=reason;checkingBasis=basis;
        releaseIssue="";
        var worker=releaseWorker=CreateFilesWorker();
        var req=new {product=p.Product,baseline=basis,force=(visible||firstReleaseRequest)&&!sharedDirectory,
                     preview=preferences.Preview,betas=preferences.Betas,allModels=true,earlyList=true,historySizes=HistorySizes};
        bool Live()=>!closed&&!closing&&checking==cts&&!cts.IsCancellationRequested&&WatchModel==p;
        bool catalogStep=false,downloading=false;
        bool StillRelevant()
        {
            if(!Live())return false;
            // A phone can report another build while the independent file
            // worker is looking up releases. Discard its old comparison before
            // offering a download, even if the device model never changed.
            if(downloading||Equals(basis,CompareFrom(p)))return true;
            feed=null;diff=null;releaseSaved.Text="";
            releaseVisitDue=true;
            releasePending=current==Section.Releases&&preferences.AutoCheck&&!waitingForClose;
            releaseIssue=releasePending?"":"Исходная сборка изменилась. Проверьте выпуски ещё раз.";
            nextRelease=Uptime;
            return false;
        }
        string? announced=null;
        const string starsChanged="Список избранного изменился. При следующей проверке подберём профили заново.";
        const string transferStopped="Автозагрузка остановлена";
        const string transferFailed="Автозагрузка прервана · подробнее в «Выпусках ОС»";
        string previous="",tone="";
        // Reading release metadata is independent of the USB worker. Saving
        // packages or a detached ZIP must own the same write slot as a click.
        void BeginSaving(string caption)
        {
            previous=strip.Message;tone=strip.Tone;
            autoTransfer=downloading=busy=true;
            operation="autopackages";activeCancel=cts;turn++;
            releaseStep.Text=caption;
            strip.Begin(caption,true,true);
            UpdateAccess();
        }
        var progress=new Progress<Notification>(msg=>{
            if(!Live())return;
            if(msg.Type=="progress")
            {
                if(readingFeed&&msg.StableBuilds!=null&&OfferCurrent(msg)&&
                   msg.StableBuilds.TryGetValue(p.Product,out var current)&&
                   releases.GetValueOrDefault(p.Product)?.Any(x=>x.Build==current.Build&&x.Version==current.Version)==true)
                    announced="Apple · "+current.Describe(p.SystemName);
                if(downloading)strip.Report(msg);
                var stage=downloading?"Загружаем ваши профили":catalogStep?"Получаем каталог пакетов":
                    announced??"Сверяем список выпусков";
                releaseStep.Text=stage+(msg.Bytes>0?"   ·   "+SizeString(msg.Bytes):"…");
            }
            else if(msg.Type=="log")
            {
                if(catalogStep&&msg.Text.Length is >0 and <150&&
                     (msg.Text.StartsWith("Проверяем профили")||msg.Text.StartsWith("Проверяем подписи")||msg.Text.StartsWith("Сверяем оригинал")||
                      msg.Text.StartsWith("Проверяем, изменился")||msg.Text.StartsWith("Сверяем содержимое")))
                    releaseStep.Text=msg.Text.Trim();
                if(manual||downloading)Record(msg.Text);
            }
        });
        releaseStep.Text="Проверяем доступные версии "+p.SystemName+"…";
        releaseStep.Show(true);releaseCaveat.Show(false);
        readingFeed=true;SetVersionAccess();
        RenderReleases();Motion.Spin(releaseIcon,true);
        nextRelease=Uptime+TimeSpan.FromMinutes(15);
        try
        {
            var result=await worker.Call<ReleaseFeed>("news",req,progress,cts.Token);
            if(!StillRelevant())return;
            if(result.Product!=p.Product||!StringComparer.OrdinalIgnoreCase.Equals(result.Hardware,p.Hardware))
                throw new InvalidOperationException("Модель не совпадает.");
            if(!result.Answers(basis,req.preview,req.betas))throw new VersionListException();
            firstReleaseRequest=false;
            OfferVersions(result);
            bool newlyListed=result.Target is {} candidate&&newlyFound.Contains((p.Product,candidate.Build));
            readingFeed=false;SetVersionAccess();
            if(feed?.Target?.Same(result.Target)!=true)
            {
                releaseSaved.Text="";
                if(chosenPair==null)
                {
                    firstChange=0;
                    releaseQuery.Clear();
                }
            }
            feed=result with{VersionLists=null};
            if(diff!=null&&(!diff.Target.Same(result.Target)||!Equals(diff.Baseline,basis)))diff=null;
            if(result.Fresh)nextRelease=Uptime+TimeSpan.FromHours(1);
            var active=result.Target;
            RenderReleases();
            if(active!=null&&result.Fresh&&(visible||result.Newer||newlyListed||!checkedReleases.Contains(active)))
            {
                catalogStep=true;
                releaseStep.Text="Получаем каталог пакетов…";
                bool auto=preferences.AutoCheck&&preferences.AutoPackages&&!completedTransfers.Contains(active)
                        &&(result.Newer||newlyListed||archivedReleases.Contains(active));
                var selectedStars=auto?favorites.ToArray():Array.Empty<string>();
                var change=await worker.Call<ReleaseDiff>("changes",new{target=active,baseline=basis,force=manual,
                    autoPackages=auto,favorites=selectedStars,watch=FocusNames(active)},progress,cts.Token);
                if(!StillRelevant())return;
                if(change?.Matches(basis,active,false)!=true)
                    throw new InvalidOperationException("Список изменений неполный или относится к другой сборке.");
                if(!change.ValidSuggestions(auto))
                    throw new InvalidOperationException("Список для автозагрузки не прошёл проверку. Выберите пакеты вручную в «Загрузках».");
                bool stale=auto&&!favorites.SetEquals(selectedStars);
                diff=stale?change with{AutoKeys=[],ArchiveKeys=[],LargeSet=false}:change;
                if(releaseSaved.Text==starsChanged)releaseSaved.Text="";
                // A verified subset isn't a completed release. The provider
                // selects only missing profiles on the next ordinary check.
                bool fullEvidence=change.FullCoverage;
                if(!fullEvidence||stale)
                {
                    checkedReleases.Remove(active);
                    if(auto)newlyFound.Add((p.Product,active.Build));
                }
                else
                {
                    if(archivedReleases.Remove(active))releaseSaved.Text="";
                    checkedReleases.Add(active);
                    if(!auto||change.AutoKeys is not {Length:>0 and <=12})
                        newlyFound.Remove((p.Product,active.Build));
                }
                if(stale)
                {
                    // The comparison remains valid. Only its selection has
                    // expired. Re-evaluate without starting a second job here.
                    auto=false;
                    releaseSaved.Text=starsChanged;releaseSaved.Ink("Secondary");
                    Record(starsChanged);
                }
                if(change.ManualOnly)releaseIssue="Не удалось проверить исключения автозагрузки. Скачайте нужные профили вручную.";
                if(auto&&change.Sigcheck?.Confirmed==true&&change.AutoKeys is {Length:>0 and <=12} keys&&
                    preferences.AutoPackages&&preferences.AutoCheck&&!busy&&!sheet.Active&&!waitingForClose)
                {
                    // A release may only have been discovered through an earlier
                    // reference ZIP. Keep it eligible until the worker confirms
                    // the whole selection. No immediate loop on failure: the next
                    // release check re-evaluates the cache and the user's choices.
                    newlyFound.Add((p.Product,active.Build));
                    releaseSaved.Text="";
                    RenderReleases();
                    BeginSaving("Загружаем ваши профили на компьютер…");
                    var stored=await worker.Call<DownloadResult>("download",
                        new{target=active,mode="selection",keys,automatic=true},progress,cts.Token);
                    if(!Live())return;
                    if(!MatchesDownload(active,keys,stored)||!ApplyTransfer(active,stored))
                        throw new InvalidOperationException("Результат не соответствует запрошенным профилям.");
                    bool complete=stored.Status=="verified";
                    releaseSaved.Ink(complete?"Good":"Warning");
                    releaseSaved.Text=stored.Saved>0?$"Автозагрузка · сохранено и проверено {stored.Saved} из {stored.Total}.":"";
                    if(complete&&fullEvidence)
                    {
                        completedTransfers.Add(active);
                        newlyFound.Remove((p.Product,active.Build));
                    }
                    else if(!complete)
                    {
                        releaseIssue="Автозагрузка не завершена. При следующей проверке программа снова проверит недостающие пакеты.";
                        Record(releaseIssue,"warn");
                        if(stored.Issues.Length>0)
                            RememberProblem(SupportReport.Transfer(stored,key=>ForFirmware(active)
                                .Select(view=>view.Model.Row(key)?.Data).FirstOrDefault(data=>data!=null)),!manual);
                    }
                    if(releaseSaved.Text.Length>0)Record(releaseSaved.Text,complete?"good":"warn");
                }
                else if(auto&&change.Sigcheck?.State is "format" or "unconfirmed"&&
                        change.ArchiveKeys is {Length:>0 and <=12} archive&&preferences.AutoPackages&&
                        preferences.AutoCheck&&!busy&&!sheet.Active&&!waitingForClose&&!archivedReleases.Contains(active))
                {
                    // A detached ZIP is not a completed download. Continue to
                    // retry the ordinary signed path as new references arrive.
                    RenderReleases();
                    BeginSaving("Сверяем оригиналы с Apple для отдельного ZIP…");
                    var stored=await worker.Call<OriginalArchive>("originals",
                        new{target=active,keys=archive,automatic=true},progress,cts.Token);
                    if(!Live())return;
                    if(!stored.Matches(active,archive,automatic:true))
                        throw new InvalidOperationException("Не удалось подтвердить состав ZIP для выбранной сборки.");
                    archivedReleases.Add(active);
                    releaseSaved.Ink("Warning");
                    releaseSaved.Text=$"С Apple сверено пакетов — {stored.Count}. ZIP в Data\\Originals. Подпись не подтверждена, установка недоступна.";
                    Record(releaseSaved.Text);
                }
            }
            if(Live()&&active!=null&&(visible||Unread(result))&&result.Fresh)
            {
                string message=p.Label+" · "+SystemTitle(active);
                if(diff!=null)message+=$" · {diff.Total} {Files(diff.Total)} Apple";
                Record(message);
                if(Unread(result)&&(!busy||downloading)&&!sheet.Active&&current!=Section.Releases)
                {
                    var hint="Доступна "+SystemTitle(active)+"   ·   Откройте «Выпуски ОС»";
                    if(downloading){previous=hint;tone="Good";}
                    else strip.Idle(hint,"Good");
                }
            }
        }
        catch(Exception ex)
        {
            if(StillRelevant())
            {
                if(!catalogStep&&feed!=null)feed=feed with{Fresh=false,Newer=false,Warning=""};
                if(catalogStep&&!downloading&&feed?.Target is {} target)
                {
                    // This refresh did not reproduce the earlier result, even if
                    // the build number is the same. Retry the catalog separately.
                    diff=null;
                    checkedReleases.Remove(target);
                }
                releaseIssue=(downloading?"Автозагрузка прервана. ":catalogStep?"Выпуск найден. Не удалось обновить каталог. ":"")+ExplainError(ex);
                if(visible||catalogStep)Record(releaseIssue,"warn");
                if(manual||visible&&current==Section.Releases)
                    RememberProblem(SupportReport.Failure(downloading?"download":catalogStep?"changes":"news",
                        catalogStep?feed?.Target:new(p.Product,"","",""),ex),!manual);
                nextRelease=Uptime+TimeSpan.FromMinutes(15);
            }
        }
        finally
        {
            if(worker is AdapterClient c)await c.DisposeAsync();
            if(checking==cts)
            {
                checking=null;releaseWorker=null;checkingBasis=null;readingFeed=false;autoTransfer=false;
                if(downloading)
                {
                    operation="";activeCancel=null;turn++;busy=false;
                }
                if(!closing&&!closed)
                {
                    if(downloading)
                    {
                        if(cts.IsCancellationRequested)strip.Idle(transferStopped);
                        else if(releaseIssue!="")strip.Idle(transferFailed,"Warning");
                        else if(previous is transferFailed or transferStopped)
                            strip.Idle(releaseSaved.Text.Length>0?releaseSaved.Text:"Автозагрузка завершена",
                                diff?.FullCoverage==true?"Good":"Warning");
                        else strip.Idle(previous,tone);
                        UpdateAccess();
                        if(pendingSettings)settingsSave.Start();
                        if(waitingForClose)FinishCloseWhenIdle();
                    }
                    Motion.Spin(releaseIcon,false);
                    SetVersionAccess();
                    if(releasePending)TryPendingRelease();
                    else RenderReleases();
                    TryRefreshVersions();
                    if(downloading)RefreshWhenIdle();
                }
            }
        }
    }
    IAdapter CreateFilesWorker()
    {
#if QA
        if(bridge is Demo demo)return demo;
#endif
        return new AdapterClient(true,LockedOffline,(bridge as AdapterClient)?.Network);
    }
    void RenderReleases()
    {
        RenderReleaseStatus();
        ShowChanges();SetReleaseAccess();
    }
    // Returning only needs a new caption when the comparison baseline changed.
    // Rebuilding the rows would lose keyboard focus, scroll and selection.
    void RenderReleaseStatus()
    {
        var shown=feed;
        bool found=shown?.Latest!=null;
        bool otherBasis=found&&chosenPair==null&&!comparingPair&&WatchModel is {} model&&
            !Equals(shown!.Baseline,CompareFrom(model));
        bool newer=found&&!otherBasis&&shown is {Fresh:true,Newer:true};
        if(current==Section.Releases)AcknowledgeRelease();
        releaseDot.Show(Unread(shown)&&current!=Section.Releases);
        releaseStep.Show(ReleaseRunning);
        releaseCaption.Text=LocalOnly?(WatchModel==null?"Выберите модель, для которой сохранили каталоги.":!HistoryAvailable?OfflinePairHint:"Сохранённые каталоги можно сравнить без интернета."):
            WatchModel==null?preferences.AutoCheck?
            "Выберите модель в списке выше. Проверка начнётся автоматически.":
            "Выберите модель в списке выше. "+RepeatCheck:
            releaseIssue!=""?"Можно повторить проверку. "+RepeatCheck:
            preferences.AutoCheck?"Автопроверка при первом входе и смене модели. "+RepeatCheck:
            "Автопроверка отключена. "+RepeatCheck;
        releaseCaption.Show(found||!ReleaseRunning);
        releaseHeading.Text=WatchModel==null?"iOS, iPadOS и пакеты операторов":"Выпуски для "+WatchModel.Label;
        if(shown?.Latest is {} iosOffer)
        {
            var same=shown.Target?.Same(shown.Baseline)==true;
            var channel=iosOffer.Channel=="beta"?"Бета-версия":iosOffer.Channel=="rc"?"Кандидат в релиз":shown.Official?"Релиз Apple":"Релиз по данным AppleDB";
            releaseHeading.Text=(newer?"Доступна ":"")+(shown.Target?.SystemName??"iOS")+" "+iosOffer.DisplayLabel;
            var buildText=new System.Windows.Documents.Run(iosOffer.BuildSuffix){FontSize=16,FontWeight=System.Windows.FontWeights.Normal};
            buildText.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"Secondary");
            releaseHeading.Inlines.Add(buildText);
            var start=shown.Unsaved?"Сохранение не завершено":shown.Fresh?channel:"Сохранённые данные";
            var comparison=shown.Baseline==null||chosenPair!=null||comparingPair?"":same&&!otherBasis?"   ·   Совпадает с текущей сборкой":
                "   ·   Для сравнения — "+SystemTitle(shown.Baseline);
            releaseCaption.Text=start+comparison;
            var date=DateOnly.TryParseExact(iosOffer.Released,"yyyy-MM-dd",out var day)?day.ToString("d MMMM yyyy"):"";
            var checkedText=!shown.Unsaved&&DateTimeOffset.TryParse(shown.Checked,out var when)?
                "Проверено "+when.ToLocalTime().ToString("dd.MM.yyyy в HH:mm"):"";
            releaseTime.Text=date.Length!=0&&checkedText.Length!=0?date+"   ·   "+checkedText:date+checkedText;
        }
        else if(shown!=null)releaseCaption.Text="В выбранной категории пока нет подтверждённых выпусков.";
        bool failed=diff is {Sigcheck:not null,FullCoverage:false};
        bool stopped=releaseIssue==LookupStopped;
        bool warn=failed||!stopped&&releaseIssue.Length!=0||!string.IsNullOrWhiteSpace(shown?.Notice);
        releaseCaveat.Ink(warn?"Warning":"Secondary");
        bool verified=!stopped&&!otherBasis&&shown is {Fresh:true}&&diff?.FullCoverage==true&&!ReleaseRunning;
        releaseIcon.Symbol=warn?"warning":newer||!verified?"release":"verified";
        releaseIcon.Ink(warn?"Warning":newer||!verified?"Accent":"Good");
        releaseBadge.Paint(Border.BackgroundProperty,warn?"Surface":newer||!verified?"Tint":"GoodTint");
        releaseTime.Show(found&&releaseTime.Text.Length!=0);
        string? selectionNote=diff?.LargeSet==true
            ?"За раз автоматически загружаются до 12 профилей. Остальные можно выбрать вручную в «Загрузках»."
            :null;
        string? changedNote=otherBasis&&!ReleaseRunning&&!LocalOnly&&!stopped&&releaseIssue.Length==0
            ?"Исходная сборка изменилась. Для нового сравнения нажмите «Проверить» или F5.":null;
        releaseCaveat.Text=string.Join("\n",new[]{shown?.Notice,releaseIssue,selectionNote,changedNote}.Where(t=>!string.IsNullOrWhiteSpace(t)));
        releaseCaveat.Show(releaseCaveat.Text.Length>0);
        releaseTrust.Text=diff?.Sigcheck?.Summary??"";
        if(releaseTrust.Text.Length>0&&shown is {Fresh:false})
            releaseTrust.Text="При предыдущей проверке · "+releaseTrust.Text;
        releaseTrust.Ink(failed?"Warning":"Secondary");
        bool hint=failed&&diff?.Sigcheck?.State is "format" or "unconfirmed";
        if(hint&&Version.TryParse(diff?.Sigcheck?.Release,out var available)&&
             Version.TryParse(typeof(ShellWindow).Assembly.GetName().Version?.ToString(3),out var local)&&available>local)
            releaseTrust.Text+=" На GitHub доступна версия CarrierPrism "+available+".";
        updatePrism.Show(hint);
        viewSignatures.Show(found&&diff?.Sigcheck?.Analysis is {Displayable:true});
        releaseTrust.Show(found&&releaseTrust.Text.Length>0);
        releaseSaved.Show(found&&releaseSaved.Text.Length>0);
        openRelease.Show(found);
    }
    void ShowSignatureAnalysis()
    {
        if(diff?.Sigcheck is not {Analysis:{Displayable:true} analysis} check||sheet.Active||closing)return;
        bool ok=diff.FullCoverage;
        var title=feed?.Latest is {} offer&&feed.Target?.Same(diff.Target)==true?
            ModelName(diff.Target.Product,models)+" · "+offer.Describe(diff.Target.SystemName):TargetName(diff.Target,models);
        var content=Stack(Text(title,16,"Ink",true,true));
        content.Put(BoxedInfo(check.Summary,ok?"verified":"warning",ok?"Good":"Warning",
                                 ok?"GoodTint":"WarningTint").Pad(0,12));
        if(check.Total>0)
            content.Put(Fact("Изучено профилей",check.Total+" · проверено подписей — "+check.AllGroups).Pad(0,11));
        if(check.Unverified is {Length:>0} refused)
            content.Put(Body("Без подтверждения · "+string.Join(", ",refused.Take(4).Select(n=>n.Replace(".bundle","")))+
                        (refused.Length>4?" и ещё "+(refused.Length-4):""),13,"Warning").Pad(0,5));
        content.Put(Body(analysis.Comparison,14,"Ink").Pad(0,13));
        if(analysis.Layout.Length>0)content.Put(Fact("Способ проверки",analysis.Layout).Pad(0,10));
        if(analysis.Key.Length==64)
        {
            content.Put(Text("Отпечаток открытого ключа · SHA-256",12.5,"Muted",true).Pad(0,13));
            var stamp=content.Put(Body(analysis.Key[..32]+"\n"+analysis.Key[32..],13.6,"Secondary").Pad(0,4));
            stamp.FontFamily=new FontFamily("Consolas");
        }
        content.Put(Divider(14));
        content.Put(Text("Контрольные профили",14,"Ink",true));
        foreach(var sample in analysis.Samples)content.Put(Body(sample,13.3).Pad(0,5));
        content.Put(Body("Значение подписи может меняться при каждом выпуске. Ключ и формат сравниваются отдельно. При скачивании проверяется и выбранный пакет, включая файлы для конкретной модели.",13,"Secondary").Pad(0,11));
        if(analysis.Report.Length>0)
            content.Put(Body("Отчёт без номеров SIM и серийных номеров сохранён в Data\\Diagnostics\\Signatures.",12.8,"Muted").Pad(0,9));
        sheet.ShowContent("Анализ подписей Apple",content,[
            Btn("Открыть Data",OpenData,"folder"),Btn("Готово",sheet.Dismiss,style:"Primary")],ok?"verified":"warning",675);
    }
    int ChangeRank(PackageChange change)
    {
        if(connected?.Lines.Values.Any(x=>x.Profile==change.Name||x.Native==change.Name)==true)return 0;
        if(favorites.Contains(change.Name))return 1;
        if(change.Name is "MobiCom_mn" or "MTN_cy" or "Tele2_ru" or "MegaFon_ru")return 2;
        if(OperatorIdentity.Profile(change.Name)!="")return 3;
        return change.State=="added"?4:5;
    }
    readonly Dictionary<PackageChange,string> changeSearch=[];
    string ChangeIndex(PackageChange item)
    {
        if(changeSearch.TryGetValue(item,out var known))return known;
        var place=CarrierSelector.Location.ForName(item.Name);
        string fields=string.Join(' ',ProfileRow.SearchName(item.Name),ProfileRow.Normalize(place.Name),
            ProfileRow.Normalize(place.Also),ProfileRow.Normalize(place.Code),
            ProfileRow.Normalize(item.Old),ProfileRow.Normalize(item.New));
        return changeSearch[item]=fields;
    }

    void ShowChanges()
    {
        var diff=chosenPair??this.diff;
        if(!ReferenceEquals(diff,filteredChanges))
        {
            filteredChanges=diff;
            changeSearch.Clear();
            filesOnlyChanges=false;
            firstChange=0;
        }
        RenderFocus(diff);
        leavePair.Show(chosenPair!=null);
        diffCard.Show(diff!=null&&!comparingPair);
        releaseRows.Children.Clear();
        if(diff==null){releaseTotals.Inlines.Clear();return;}
        var count=diff.Total;
        if(chosenPair is {Baseline:{} prior} pair)PairLinks(pair,prior);
        else releaseTotals.Text=diff.Compared?"Изменения в пакетах":$"{count} {Files(count)} Apple";
        var changedFiles=diff.Items.Count(x=>x.State=="files");
        var unresolved=diff.Items.Count(x=>x.State=="unresolved");
        var text=diff.Compared?RText($"В каталоге Apple {diff.Previous} → {count}. Изменений по названию или версии — {diff.Items.Length-changedFiles-unresolved}.",
            $"Apple catalog · {diff.Previous} → {count}. Name or version changes — {diff.Items.Length-changedFiles-unresolved}."):
            "Сравнение версий доступно, когда на компьютере есть каталог предыдущей сборки для этой модели.";
        if(diff.Compared&&diff.Baseline?.Same(diff.Target)==true)text=$"Выбрана та же сборка. В каталоге Apple {count} {Files(count)}.";
        else if(diff.AllFilesMatch)
        {
            text=$"{ModelName(diff.Target.Product,models)} · проверено профилей — {count}. Версии и файлы всех профилей совпадают."+
                "\nПосле обновления проверьте, остался ли выбранный профиль активным. У другой модели файлы могут отличаться.";
        }
        else if(diff.Compared&&diff.Items.Length==0&&diff.Total==diff.Previous&&diff.FilesUnknown>0&&
                diff.FilesUnknown+diff.FilesCompared==count&&diff.PreviousExcluded==0&&diff.Excluded.Length==0)
        {
            text=$"{ModelName(diff.Target.Product,models)} · названия и версии совпадают. Проверка по файлам — {diff.FilesCompared} из {count}."+
                "\nДля полной сверки данных недостаточно. При одной и той же версии файлы могут различаться.";
        }
        else if(diff.Compared&&(diff.FilesCompared>0||diff.FilesUnknown>0))
        {
            text+=$"\nПри одинаковой версии пакета сверено по файлам — {diff.FilesCompared}. Различий — {changedFiles}.";
            if(diff.FilesUnknown>0)text+=$" Без данных для сверки — {diff.FilesUnknown}.";
            if(changedFiles>0)text+=" Изменение файлов само по себе не означает, что изменились услуги.";
        }
        if(diff.BundleCount!=count)
            text+=$"\nНазваний — {count}. С учётом вариантов — {diff.BundleCount} {Files(diff.BundleCount)}.";
        if(diff.Excluded.Length>0||diff.PreviousExcluded>0)
            text+=diff.Compared?$"\nНераспознанный формат в каталогах — {diff.PreviousExcluded} → {diff.Excluded.Length}.":
                $" Пропущено из-за неподдерживаемого формата — {diff.Excluded.Length}.";
        if(diff.Items.Any(x=>x.New.Length>0))text+=" Выберите доступный пакет, чтобы открыть его в загрузках.";
        releaseNotes.Text=text;
        fileChanges.Show(changedFiles>0&&changedFiles<diff.Items.Length);
        SetButton(fileChanges,filesOnlyChanges?"Показать все изменения":$"Без смены версии · {changedFiles}",
            filesOnlyChanges?"close":"filter");
        fileChanges.Hint(filesOnlyChanges?"Убрать фильтр по файлам":"Только пакеты с тем же номером версии, у которых изменились файлы");
        OnOff(fileChanges,filesOnlyChanges);
        releaseFilter.Show(diff.Items.Length>0);
        if(diff.Items.Length==0)return;
        var terms=releaseQuery.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        static bool Dotted(string term)=>term.Length>=3&&term.Contains('.')&&term.All(c=>c=='.'||char.IsAsciiDigit(c));
        var versions=terms.Where(Dotted).Distinct().ToArray();
        var query=new ProfileSearch(string.Join(' ',terms.Where(term=>!Dotted(term))));
        bool VersionMatches(PackageChange item)
        {
            if(versions.Length==0)return true;
            var available=(item.Old+"/"+item.New).Split('/',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            return versions.All(v=>available.Contains(v,StringComparer.Ordinal));
        }
        var matches=diff.Items.Where(t=>(!filesOnlyChanges||t.State=="files")&&
                                      (query.Length==0||query.Match(ChangeIndex(t)))&&VersionMatches(t))
            .OrderBy(ChangeRank).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
        const int size=12;
        if(firstChange>=matches.Length)firstChange=0;
        changeMatched.Text=matches.Length==0?"Нет совпадений":$"{firstChange+1} – {Math.Min(firstChange+size,matches.Length)}  из  {matches.Length}";
        if(matches.Length==0)releaseRows.Put(Body(filesOnlyChanges?
            "В этой группе нет совпадений. Откройте все изменения или измените запрос.":
            "Попробуйте название оператора, регион или один из номеров версии пакета.").Pad(1,12,1,7));
        foreach(var change in matches.Skip(firstChange).Take(size))
        {
            var line=Cols(0,-1,0,0);
            var id=OperatorIdentity.Profile(change.Name);
            if(OperatorIdentity.Image(id) is {} picture)line.Put(OperatorIdentity.Tile(picture,27).Pad(0,0,11));
            else
            {
                var place=CarrierSelector.Location.ForName(change.Name);
                var tile=Card(null,0,"Clear",6,null);
                tile.Width=tile.Height=27;
                if(place.Flag is {} flag)
                {
                    tile.Child=new Image{Source=flag,Width=24,Height=18,Stretch=Stretch.Uniform};
                    RenderOptions.SetBitmapScalingMode(tile,BitmapScalingMode.HighQuality);
                }
                else if(place.International)tile.Child=Glyph("globe",19,"Muted");
                line.Put(tile.Pad(0,0,11)).Hint(place.Name);
            }
            var label=line.Put(Stack(),1);
            label.Put(Text(change.Name,14,"Ink",true,true).Pad(0,0,12));
            var status=change.State switch
            {
                "added"=>"Новый   ·   "+change.New,
                "files"=>"Файлы изменились · "+change.New,
                "absent"=>"Нет в каталоге",
                "unresolved"=>"Не удалось сравнить",
                "catalog"=>change.New,
                _=>change.Old+"   →   "+change.New
            };
            bool unavailable=change.State=="absent"||string.IsNullOrEmpty(change.New);
            var info=Text(status,13.4,unavailable?"Warning":"Secondary",false,true);
            if(miniRelease)label.Put(info.Pad(0,2));
            else {info.MaxWidth=230;line.Put(info,2);}
            if(!unavailable)line.Put(Glyph("chevron",15,"Muted").Pad(14),3);
            var title=change.Name+"   ·   "+status;
            var button=Btn(title,()=>{
                if(current==Section.Releases&&line.IsVisible&&line.IsEnabled&&
                   ReferenceEquals(filteredChanges,diff)&&!sheet.Active)
                    _=ShowRelease(change.Name,diff.Target,change.New);
            },style:"QuietButton").Hint(title);
            button.Content=line;button.IsEnabled=!unavailable;
            button.Padding=new Thickness(9,8,9,8);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            releaseRows.Put(button);
        }
        if(matches.Length>size)
        {
            var row=releaseRows.Put(Cols(0,-1,0).Pad(0,9));
            void Jump(int delta)
            {
                if(current!=Section.Releases||!row.IsVisible||!row.IsEnabled||sheet.Active||
                   !ReferenceEquals(row.Parent,releaseRows)||!ReferenceEquals(filteredChanges,diff))return;
                int next=firstChange+delta;
                if(next<0||next>=matches.Length)return;
                firstChange=next;
                ShowChanges();
                releaseFilter.BringIntoView();
            }
            row.Put(Btn("Назад",()=>Jump(-size),"back")).IsEnabled=firstChange>0;
            row.Put(Text($"{firstChange/size+1} / {(matches.Length+size-1)/size}",13,"Muted").Center(),1);
            row.Put(Btn("Далее",()=>Jump(size),"arrow"),2).IsEnabled=firstChange+size<matches.Length;
        }
    }
    async Task ShowRelease(string? name,Firmware? requested=null,string? version=null)
    {
        if(busy||closing||checking!=null||(requested??feed?.Target) is not {} target)return;
        UseTarget(target,true);
        Navigate(Section.Downloads);
        downloads.Filter(ProfileFilter.All);
        downloads.QueryBox.Text=name??"";
        if(!await OpenCatalog(false))return;
        // A release link supplies an initial search, never a delayed command
        // to clear a query or a filter the user has since changed.
        if(!closing&&current==Section.Downloads&&name!=null&&target.Same(downloads.Model.Target)&&
           downloads.QueryBox.Text==name&&downloads.Model.Filter==ProfileFilter.All)
        {
            downloads.CommitPendingSearch();
            // A release change groups physical files by name. Do not select
            // a bundled copy, an earlier version, or an arbitrary first match.
            var matches=downloads.Model.Rows.Where(x=>x.Name==name&&x.Data.Source=="apple").ToArray();
            var requestedVersions=version?.Split('/',StringSplitOptions.TrimEntries);
            bool group=requestedVersions is {Length:>1};
            var exact=version==null||group?matches:matches.Where(x=>x.Version==version).ToArray();
            if(!group&&exact.Length==1)downloads.Select(exact[0]);
            else
            {
                downloads.List.UnselectAll();
                if(exact.Length==0||group&&!requestedVersions!.ToHashSet().SetEquals(matches.Select(x=>x.Version)))
                    Say("Состав каталога изменился. Проверьте версии перед загрузкой.","Warning");
                else Say($"У {name} несколько вариантов. Выберите строку в каталоге.","Secondary");
            }
        }
    }
}
