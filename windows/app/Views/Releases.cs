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
    readonly Border releaseBadge=Card(null,0,"Tint",12,null);
    readonly TextBlock releaseHeading=Text("",23,"Ink",true,true),releaseCaption=Body("",14,"Secondary"),
        releaseTime=Body("",12.8),releaseCaveat=Body("",13.4,"Warning"),releaseStep=Body("",13.5,"AccentInk"),
        releaseTotals=Text("",17,"Ink",true,true),releaseNotes=Body(""),changeMatched=Text("",13,"Muted"),
        releaseChannel=Text("",13,"Secondary");
    readonly Grid releaseControls=Cols(-1,0,0),releaseHero=Cols(0,-1),releaseFilter=Cols(-1,0);
    readonly StackPanel releaseRows=Stack(),releaseStatus=Stack();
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
    DateTime nextRelease;
    int firstChange;
    enum ReleaseCheck { Scheduled, Page, Manual }
    ReleaseCheck runningCheck;
    Firmware? checkingBasis;
    PhoneModel? sessionPhone;
    bool releaseEditing,miniRelease,releasePending;
    bool ReleaseRunning=>releasePending||checking is {IsCancellationRequested:false};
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
        checkButton=releaseControls.Put(Btn("Проверить сейчас",()=>{
            if(ReleaseRunning)StopVisibleCheck();
            else _=CheckReleases();
        },"refresh","Primary").Pad(9),2);
        foreach(var b in new[]{checkButton,useMatchingPhone})b.Height=38;
        var mode=tile.Put(Cols(-1,0).Pad(0,8));
        mode.Put(releaseChannel).VerticalAlignment=VerticalAlignment.Center;
        channelButton=mode.Put(Btn("Параметры",()=>Navigate(Section.Settings),"sliders","QuietButton"),1);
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
        viewSignatures=releaseButtons.Put(Btn("Анализ подписей",ShowSignatureAnalysis,"verified","Basic").Pad(0,15,12));
        updatePrism=releaseButtons.Put(Btn("Выпуски CarrierPrism",()=>OpenProject(
            "https://github.com/Joska123d/CarrierPrism/releases/latest"),"external","Basic").Pad(0,15,12));
        stack.Put(Card(releaseHero,21).Pad(0,0,0,14));
        var details=Stack();
        details.Put(releaseTotals);
        details.Put(releaseNotes.Pad(0,5,0,14));
        details.Put(releaseFilter);
        releaseFilter.Put(Search("Название пакета или оператор",out releaseQuery,_=>{firstChange=0;ShowChanges();}));
        releaseFilter.Put(changeMatched.Pad(12,0,1),1).VerticalAlignment=VerticalAlignment.Center;
        details.Put(releaseRows.Pad(0,9));
        diffCard=stack.Put(Card(details,19).Pad(0,0,0,14));
        stack.Put(Body("Проверка работает без подключения устройства. При скачивании программа сверяет каждый пакет заново. Установка профилей всегда требует вашего подтверждения.").Pad(3,0,4,12));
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
            else if(WatchModel!=null&&DateTime.UtcNow>=nextRelease)_=CheckReleases(ReleaseCheck.Scheduled);
            else TryRefreshVersions(true);
        };
        releaseScroll=Scroll(stack,reserve:true);
        RenderReleases();
        return releaseScroll;
    }
    void ArrangeReleases(double w)
    {
        miniRelease=w<586;
        // Keep the arrow in the same position while Check changes to Stop.
        checkButton.MinWidth=miniRelease?136:176;
        releaseBadge.Show(w>=515);
        releaseHeading.FontSize=w<515?20:23;
        changeMatched.Show(!miniRelease);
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
        RequestPageCheck();
    }
    void ArmCheck()
    {
        nextRelease=DateTime.UtcNow;
        releaseClock.Stop();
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
        releaseDot.Show(false);
        RequestPageCheck();
        SetReleaseAccess();
    }
    // A visible check is as current and complete as pressing F5. The periodic
    // timer can use its hourly cache and omit an unchanged catalog.
    void RequestPageCheck()
    {
        if(current!=Section.Releases||!ready||!preferences.AutoCheck||WatchModel is not {} p||
           closing||closed||waitingForClose)return;
        if(checking is {IsCancellationRequested:false})
        {
            if((runningCheck!=ReleaseCheck.Scheduled||autoTransfer)&&Equals(checkingBasis,CompareFrom(p)))return;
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
        if(!releasePending||closing||closed||waitingForClose)return;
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
    void ClearRelease()
    {
        releasePending=false;
        if(checking!=null)CancelReleaseCheck();
        feed=null;diff=null;firstChange=0;releaseIssue="";releaseSaved.Text="";
        releaseQuery.Clear();
        RenderReleases();ArmCheck();
        RequestPageCheck();
    }
    void SetReleaseOptions(bool auto,bool preview,bool? includeBetas=null)
    {
        bool beta=includeBetas??preferences.Betas;
        var changed=preview!=preferences.Preview||beta!=preferences.Betas;
        if(auto==preferences.AutoCheck&&!changed)return;
        if(!auto&&automaticVersions)CancelVersions();
        if(auto&&!preferences.AutoCheck)nextVersionCheck=DateTime.MinValue;
        preferences.AutoCheck=auto;preferences.Preview=preview;preferences.Betas=beta;
        if(changed)ClearRelease();
        else
        {
            if(!auto)
            {
                releasePending=false;
                if(checking!=null&&runningCheck!=ReleaseCheck.Manual)CancelReleaseCheck();
            }
            RenderReleases();ArmCheck();
            if(auto)RequestPageCheck();
        }
    }
    void SetReleaseAccess()
    {
        if(checkButton==null)return;
        bool enable=ready&&!closing&&!closed&&!writing;
        releasePlaceholder.Show(WatchModel==null);
        releasePhone.IsEnabled=enable;
        useMatchingPhone.Show(connected?.Target!=null&&!miniRelease);
        useMatchingPhone.IsEnabled=releasePhone.IsEnabled;
        var running=ReleaseRunning;
        checkButton.IsEnabled=running||enable&&!busy&&checking==null&&versionRequest==null&&WatchModel!=null;
        SetButton(checkButton,running?"Остановить":miniRelease?"Проверить":"Проверить сейчас",running?"close":"refresh");
        openRelease.IsEnabled=enable&&!busy&&!running&&feed?.Target!=null;
        releaseRows.IsEnabled=enable&&!busy&&!running;
        channelButton.IsEnabled=!closing;
        releaseChannel.Text=((preferences.Preview,preferences.Betas) switch
             {
                (true,true)=>"Релизы, RC и бета-версии", (true,false)=>"Релизы и RC",
                (false,true)=>"Релизы и бета-версии", _=>"Только релизы"
             })+
             (preferences.AutoCheck?"   ·   Автопроверка":"   ·   Вручную");
        releaseChannel.Hint((preferences.AutoCheck?"Проверяем при открытии раздела и смене модели. ":"")+"Повторная проверка — кнопкой «Проверить сейчас» или клавишей F5.");
        if(pendingChoices)ApplyOfferedChoices();
    }
    void StopVisibleCheck()
    {
        releasePending=false;
        nextRelease=DateTime.UtcNow.AddHours(1);
        if(checking!=null)CancelReleaseCheck();
        releaseIssue="Проверка остановлена.";
        RenderReleases();
    }
    void CancelReleaseCheck()
    {
        checking?.Cancel();
        checkButton.IsEnabled=false;
        if(releaseWorker is AdapterClient c)_=c.DisposeAsync();
    }
    async ValueTask StopReleases()
    {
        releasePending=false;releaseClock.Stop();checking?.Cancel();versionRequest?.Cancel();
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
        bool manual=reason==ReleaseCheck.Manual,visible=reason!=ReleaseCheck.Scheduled;
        if(checking!=null||versionRequest!=null||busy||closing||closed||waitingForClose||!ready||
           WatchModel is not {} p||!manual&&!preferences.AutoCheck)return;
        var basis=CompareFrom(p);
        using var cts=new CancellationTokenSource();
        checking=cts;runningCheck=reason;checkingBasis=basis;
        releaseIssue="";
        var worker=releaseWorker=CreateReleaseWorker();
        var req=new {product=p.Product,baseline=basis,force=(visible||firstReleaseRequest)&&!sharedDirectory,preview=preferences.Preview,betas=preferences.Betas,allModels=true};
        bool Live()=>!closed&&!closing&&checking==cts&&!cts.IsCancellationRequested&&WatchModel==p;
        bool catalogStep=false,downloading=false;
        var progress=new Progress<Notification>(msg=>{
            if(!Live())return;
            if(msg.Type=="progress")
            {
                var stage=downloading?"Загружаем ваши профили":catalogStep?"Получаем каталог пакетов":"Сверяем список выпусков";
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
        nextRelease=DateTime.UtcNow.AddMinutes(15);
        try
        {
            var result=await worker.Call<ReleaseFeed>("news",req,progress,cts.Token);
            if(!Live())return;
            if(result.Product!=p.Product||!StringComparer.OrdinalIgnoreCase.Equals(result.Hardware,p.Hardware))
                throw new InvalidOperationException("Модель не совпадает.");
            firstReleaseRequest=false;
            OfferVersions(result);
            bool newlyListed=result.Target is {} candidate&&newlyFound.Contains((p.Product,candidate.Build));
            readingFeed=false;SetVersionAccess();
            if(feed?.Target?.Same(result.Target)!=true)
            {
                firstChange=0;
                releaseSaved.Text="";
                releaseQuery.Clear();
            }
            feed=result with{VersionLists=null};
            if(diff!=null&&(!diff.Target.Same(result.Target)||!Equals(diff.Baseline,basis)))diff=null;
            if(result.Fresh)nextRelease=DateTime.UtcNow.AddHours(1);
            var active=result.Target;
            RenderReleases();
            if(active!=null&&result.Fresh&&(visible||result.Newer||newlyListed||!checkedReleases.Contains(active)))
            {
                catalogStep=true;
                releaseStep.Text="Получаем каталог пакетов…";
                bool auto=preferences.AutoCheck&&preferences.AutoPackages&&!completedTransfers.Contains(active)
                        &&(result.Newer||newlyListed||archivedReleases.Contains(active));
                var change=await worker.Call<ReleaseDiff>("changes",new{target=active,baseline=basis,force=manual,
                    autoPackages=auto,favorites=auto?favorites.ToArray():Array.Empty<string>()},progress,cts.Token);
                if(!Live())return;
                if(!active.Same(change.Target))throw new InvalidOperationException("Сборка не совпадает.");
                diff=change;
                if(change.Sigcheck?.Confirmed==true)
                {
                    if(archivedReleases.Remove(active))releaseSaved.Text="";
                    checkedReleases.Add(active);
                    if(!auto||change.AutoKeys is not {Length:>0 and <=12})
                        newlyFound.Remove((p.Product,active.Build));
                }
                if(change.LargeSet)releaseIssue="Для большой подборки выберите пакеты вручную в «Загрузках».";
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
                    autoTransfer=downloading=true;
                    releaseStep.Text="Загружаем ваши профили на компьютер…";
                    var stored=await worker.Call<DownloadResult>("download",
                        new{target=active,mode="selection",keys},progress,cts.Token);
                    if(!Live())return;
                    if(!MatchesDownload(active,keys,stored))
                        throw new InvalidOperationException("Результат не соответствует запрошенным профилям.");
                    if(!busy)
                    {
                        foreach(var pane in ForFirmware(active))
                            pane.Sync(()=>pane.Model.Apply(stored.Items));
                        foreach(var item in stored.Items)issues.Remove(item.Key);
                        MarkerUpdate();SetDownloadAccess();
                    }
                    bool complete=stored.Status=="verified";
                    releaseSaved.Ink(complete?"Good":"Warning");
                    releaseSaved.Text=stored.Saved>0?$"Автозагрузка · сохранено и проверено {stored.Saved} из {stored.Total}.":"";
                    if(complete)
                    {
                        completedTransfers.Add(active);
                        newlyFound.Remove((p.Product,active.Build));
                    }
                    else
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
                    autoTransfer=downloading=true;
                    releaseStep.Text="Сверяем оригиналы с Apple для отдельного ZIP…";
                    var stored=await worker.Call<OriginalArchive>("originals",
                        new{target=active,keys=archive,automatic=true},progress,cts.Token);
                    if(!Live())return;
                    if(stored.Count!=archive.Length)throw new InvalidOperationException("Состав архива не совпал.");
                    archivedReleases.Add(active);
                    releaseSaved.Ink("Warning");
                    releaseSaved.Text=$"С Apple сверено пакетов — {stored.Count}. ZIP в Data\\Originals. Подпись не подтверждена, установка недоступна.";
                    Record(releaseSaved.Text);
                }
            }
            if(Live()&&active!=null&&(visible||result.Newer)&&result.Fresh)
            {
                string message=p.Label+" · "+SystemTitle(active);
                if(diff!=null)message+=$" · {diff.Total} {Files(diff.Total)} Apple";
                Record(message);
                if(result.Newer&&!busy&&current!=Section.Releases)
                    strip.Idle("Доступна "+SystemTitle(active)+"   ·   Откройте «Выпуски ОС»","Good");
            }
        }
        catch(Exception ex)
        {
            if(Live())
            {
                if(!catalogStep&&feed!=null)feed=feed with{Fresh=false,Newer=false,Warning=""};
                releaseIssue=(downloading?"Автозагрузка прервана. ":catalogStep?"Сборка найдена. Каталог пока недоступен. ":"")+ExplainError(ex);
                if(visible||catalogStep)Record(releaseIssue,"warn");
                if(manual||visible&&current==Section.Releases)
                    RememberProblem(SupportReport.Failure(downloading?"download":catalogStep?"changes":"news",
                        catalogStep?feed?.Target:new(p.Product,"","",""),ex),!manual);
                nextRelease=DateTime.UtcNow.AddMinutes(15);
            }
        }
        finally
        {
            if(worker is AdapterClient c)await c.DisposeAsync();
            if(checking==cts)
            {
                checking=null;releaseWorker=null;checkingBasis=null;readingFeed=false;autoTransfer=false;
                if(!closing&&!closed)
                {
                    Motion.Spin(releaseIcon,false);
                    SetVersionAccess();
                    if(releasePending)TryPendingRelease();
                    else RenderReleases();
                    TryRefreshVersions();
                }
            }
        }
    }
    IAdapter CreateReleaseWorker()
    {
#if QA
        if(bridge is Demo demo)return demo;
#endif
        return new AdapterClient(true);
    }
    void RenderReleases()
    {
        var shown=feed;
        bool found=shown?.Latest!=null;
        bool newer=found&&shown is {Fresh:true,Newer:true};
        releaseDot.Show(newer&&current!=Section.Releases);
        releaseStep.Show(ReleaseRunning);
        releaseCaption.Text=WatchModel==null?preferences.AutoCheck?
            "Выберите модель в списке выше. Проверка начнётся автоматически.":
            "Выберите модель в списке выше и нажмите «Проверить сейчас».":
            releaseIssue!=""?"Чтобы повторить проверку, нажмите F5 или «Проверить сейчас».":
            preferences.AutoCheck?"Проверка начнётся при открытии раздела или смене модели.":
            "Автопроверка отключена. Нажмите «Проверить сейчас» или F5.";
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
            var start=shown.Fresh?channel:"Сохранённые данные";
            var comparison=shown.Baseline==null?"":same?"   ·   Совпадает с текущей сборкой":
                "   ·   Для сравнения — "+SystemTitle(shown.Baseline);
            releaseCaption.Text=start+comparison;
            var date=DateOnly.TryParseExact(iosOffer.Released,"yyyy-MM-dd",out var day)?day.ToString("d MMMM yyyy")+"   ·   ":"";
            var checkedText=DateTimeOffset.TryParse(shown.Checked,out var when)?
                "Проверено "+when.ToLocalTime().ToString("dd.MM.yyyy в HH:mm"):"";
            releaseTime.Text=date+checkedText;
        }
        else if(shown!=null)releaseCaption.Text="В выбранной категории пока нет подтверждённых выпусков.";
        bool failed=shown is {Fresh:true}&&diff?.Sigcheck is {Confirmed:false} or {Partial:true};
        releaseIcon.Symbol=failed?"warning":newer?"release":shown is {Fresh:true}?"verified":"release";
        releaseIcon.Ink(failed?"Warning":newer?"Accent":shown is {Fresh:true}?"Good":"Accent");
        releaseBadge.Paint(Border.BackgroundProperty,failed?"Surface":newer?"Tint":shown is {Fresh:true}?"GoodTint":"Tint");
        releaseTime.Show(found&&releaseTime.Text.Length!=0);
        releaseCaveat.Text=string.Join("\n",new[]{shown?.Warning,releaseIssue}.Where(t=>!string.IsNullOrWhiteSpace(t)));
        releaseCaveat.Show(releaseCaveat.Text.Length>0);
        releaseTrust.Text=diff?.Sigcheck?.Summary??"";
        releaseTrust.Ink(failed?"Warning":"Secondary");
        bool hint=failed&&diff?.Sigcheck?.State is "format" or "unconfirmed";
        if(hint&&Version.TryParse(diff?.Sigcheck?.Release,out var available)&&
             Version.TryParse(typeof(ShellWindow).Assembly.GetName().Version?.ToString(3),out var local)&&available>local)
            releaseTrust.Text+=" На GitHub доступна версия CarrierPrism "+available+".";
        updatePrism.Show(hint);
        viewSignatures.Show(found&&diff?.Sigcheck?.Analysis!=null);
        releaseTrust.Show(found&&releaseTrust.Text.Length>0);
        releaseSaved.Show(found&&releaseSaved.Text.Length>0);
        openRelease.Show(found);
        ShowChanges();SetReleaseAccess();
    }
    void ShowSignatureAnalysis()
    {
        if(diff?.Sigcheck is not {Analysis:{} analysis} check||sheet.Active||closing)return;
        bool ok=check.Confirmed&&!check.Partial;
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
    void ShowChanges()
    {
        diffCard.Show(diff!=null);
        releaseRows.Children.Clear();
        if(diff==null)return;
        var count=diff.Total;
        releaseTotals.Text=diff.Compared?"Изменения в пакетах":$"{count} {Files(count)} Apple";
        var text=diff.Compared?$"В каталоге Apple {diff.Previous} → {count}. Изменений по названию или версии — {diff.Items.Length}.":
            "Сравнение версий доступно, когда на компьютере есть каталог предыдущей сборки для этой модели.";
        if(diff.Compared&&diff.Baseline?.Same(diff.Target)==true)text=$"Выбрана та же сборка. В каталоге Apple {count} {Files(count)}.";
        if(diff.Excluded.Length>0)text+=$" Пропущено из-за неподдерживаемого формата — {diff.Excluded.Length}.";
        if(diff.Items.Length>0)text+=" Выберите пакет, чтобы открыть его в загрузках.";
        releaseNotes.Text=text;
        releaseFilter.Show(diff.Items.Length>0);
        if(diff.Items.Length==0)return;
        var query=ProfileRow.Normalize(releaseQuery.Text);
        var matches=diff.Items.Where(t=>query==""||ProfileRow.SearchName(t.Name).Contains(query))
            .OrderBy(ChangeRank).ThenBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
        const int size=12;
        if(firstChange>=matches.Length)firstChange=0;
        changeMatched.Text=matches.Length==0?"Нет совпадений":$"{firstChange+1} – {Math.Min(firstChange+size,matches.Length)}  из  {matches.Length}";
        if(matches.Length==0)releaseRows.Put(Body("Проверьте название пакета или введите название оператора.").Pad(1,12,1,7));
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
            line.Put(Text(change.Name,14,"Ink",true).Pad(0,0,12),1);
            var status=change.State switch
            {
                "added"=>"Новый   ·   "+change.New,
                "absent"=>"Нет в выпуске",
                "catalog"=>change.New,
                _=>change.Old+"   →   "+change.New
            };
            bool unavailable=change.State=="absent";
            line.Put(Text(status,13.4,unavailable?"Warning":"Secondary"),2);
            if(!unavailable)line.Put(Glyph("chevron",15,"Muted").Pad(14),3);
            var title=change.Name+"   ·   "+status;
            var button=Btn(title,()=>_=ShowRelease(change.Name),style:"QuietButton").Hint(title);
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
                firstChange+=delta;
                ShowChanges();
                releaseFilter.BringIntoView();
            }
            row.Put(Btn("Назад",()=>Jump(-size),"back")).IsEnabled=firstChange>0;
            row.Put(Text($"{firstChange/size+1} / {(matches.Length+size-1)/size}",13,"Muted").Center(),1);
            row.Put(Btn("Далее",()=>Jump(size),"arrow"),2).IsEnabled=firstChange+size<matches.Length;
        }
    }
    async Task ShowRelease(string? name)
    {
        if(busy||closing||checking!=null||feed?.Target is not {} target)return;
        UseTarget(target,true);
        Navigate(Section.Downloads);
        downloads.Filter(ProfileFilter.All);
        downloads.QueryBox.Text=name??"";
        await OpenCatalog(false);
        if(!closing&&name!=null&&target.Same(downloads.Model.Target))
        {
            downloads.QueryBox.Text=name;
            if(downloads.Model.Rows.FirstOrDefault(x=>x.Name==name&&x.Data.Source=="apple") is {} item)
                downloads.Select(item);
        }
    }
}
