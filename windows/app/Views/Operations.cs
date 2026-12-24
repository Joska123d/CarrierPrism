using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.ComponentModel;
using System.IO;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One user operation owns the progress strip and the right to answer a challenge.
// Probe, preferences and log reads share the same adapter queue but never replace this state.
internal sealed partial class ShellWindow
{
    bool pendingSettings,saving,waitingForClose,adapterUncertain,observingRestart;
    SupportReport? deviceProblem;
    string lastReconnectPhase="";
    bool stoppedObservation;
    // The device owner can decline pairing at any stage. Keep the application
    // usable for files. A transport hiccup must not start pairing again.
    bool trustPaused;
    const string TrustPauseHint="Вы выбрали «Не доверять». Можно скачивать и сравнивать профили без USB. Для новой попытки подключите устройство заново или нажмите «Повторить».";
    string lastError="",lastAttempt="",operation="",decision="";
    Task? pendingSave;
    Preferences savedPreferences=new();
    DateTime retryAfter=DateTime.MinValue;
    int retries;
    bool Connected=>connected?.Target!=null&&!filesOnly;
    bool ConnectedTablet=>Connected&&connected?.Target?.Tablet==true;
    bool CanChange=>ready && !busy && !closing && Connected && connected!.Ready && connected.Summary!=null && connected.Handle!="" && !adapterUncertain && (!ConnectedTablet||connected.Lines is {Count:1}&&connected.Lines.Values.Single().Usable);
    static string ExplainError(Exception e)=>e switch
    {
        AdapterException x=>x.Message,
        VersionListException=>"Сведения о сборках противоречат друг другу. Повторите проверку позже.",
        InvalidDataException=>"Получены неполные или противоречивые данные. Повторите проверку.",
        UnauthorizedAccessException=>"Нет доступа к файлу. Проверьте права на папку.",
        OperationCanceledException=>"Операция отменена.",
        IOException=>"Файл занят или недоступен. Проверьте папку и свободное место.",
        _=>"Не удалось завершить действие. Откройте журнал и повторите проверку. Код "+e.GetType().Name
    };
    public void HandleFailure(Exception e)
    {
        var message=ExplainError(e);
        if(writing&&operation is not ("delete" or "delete_profiles")){adapterUncertain=true;message="Проверьте результат на устройстве. "+message;}
        if(!closed)
        {
            Record(message,"error");
            if(!busy)strip.Idle(message,"Danger");
            var report=RememberProblem(SupportReport.Failure(operation==""?"app":operation,connected?.Target,e));
            if(!sheet.Active)ExplainProblem("Не удалось выполнить действие",message,report);
        }
    }
    void Say(string text,string tone="Good")
    {
        if(closed)return;
        strip.Idle(text,tone);
        Record(text,tone=="Danger"?"error":tone=="Warning"?"warn":tone=="Good"?"good":"info");
    }
    async Task Initialize()
    {
        if(closed||closing||busy)return;
        busy=true;ready=false;
        strip.Begin("Открываем библиотеку профилей…",false);
        UpdateAccess();
        try
        {
            var startup=firstRun;firstRun=null;
            init=await (startup??bridge.Call<Initialization>("hello",new{includeVersions=true,onlyStored=LocalOnly}));
            if(closing)return;
            loadWarning=init.Warning;
            preferences=init.Settings;
            savedPreferences=preferences.Snapshot();
            favorites.Clear();
            favorites.UnionWith(preferences.Favorites);
            models=init.Models.OrderBy(m=>m.Tablet)
                .ThenByDescending(m=>int.TryParse(m.Product.Split(',')[0].Replace("iPhone","").Replace("iPad",""),out var family)?family:-1)
                .ThenBy(m=>m.Name).ToArray();
            foreach(var phone in models)
            {
                if(phone.Region!="")phone.Label=$"{phone.Name} · {phone.Region}";
                else if(phone.Name=="iPhone SE (3rd generation)")phone.Label="iPhone SE (3-го поколения)";
            }
            foreach(var group in models.GroupBy(p=>p.Label).Where(g=>g.Count()>1))
                foreach(var variant in group)variant.Label=$"{variant.Name} · {variant.Product}";
            LoadPickers(init.VersionLists);
            LoadGuide(init.Apn);
            ApplyPalette();
            ready=true;lastError="";
            StartReleases();
            PaintConnection();
            if(init.Warning!="")Say(init.Warning,"Warning");
            else strip.Idle(LocalOnly?"Автономный режим · только сохранённые данные":
                filesOnly?"Работа с файлами на компьютере":"Ожидаем подключения по USB");
        }
        catch(Exception ex)
        {
            lastError=ExplainError(ex);
            fallbackDevice="Нет доступа";
            deviceInfo=lastError;
            Say(lastError,"Danger");PaintConnection();
            var report=RememberProblem(SupportReport.Failure("hello",null,ex));
            if(!closing&&!sheet.Active)
                sheet.ShowContent("Модуль недоступен",Body(lastError,14,"Secondary"),[
                    Btn("Закрыть",sheet.Dismiss),CopyReportButton(report),
                    Btn("Повторить",()=>{sheet.Hide();_=Initialize();},"refresh","Primary")],"warning");
        }
        finally {busy=false;UpdateAccess();}
        if(!ready||closing)return;
        if(!filesOnly)
        {
            watch.Start();
            await Detect(true);
        }
        if(!busy&&!closing&&!Connected&&lastState!="one")
        {
            await LoadStorage(true);
            var prior=sets.FirstOrDefault(b=>b.Ios!="" && b.Total>0 && models.Any(m=>Fits(m,b.Target)));
            if(prior!=null && !busy&&!closing&&!manualFirmware&&!Connected)
            {
                UseTarget(prior.Target,false);
                // Inventory is lightweight. Verify an entire firmware bank only when
                // the downloads page actually needs it, keeping USB and navigation free.
                pendingCatalog=prior.Target;
                await OpenPendingCatalog();
            }
        }
        if(current==Section.Journal)JournalOpened();
        RefreshWhenIdle();
#if !QA
        if(WatchModel==null)TryRefreshVersions(true);
#endif
    }
    async Task Detect(bool initial=false)
    {
        if(filesOnly||!ready||closing||busy||probing||sheet.Active||closed)return;
        probing=true;
        try
        {
            var p=await bridge.Call<DeviceProbe>("probe");
            if(closing||busy||sheet.Active)return;
            bool changed=lastState!=p.State||lastUsb!=p.Session||(trustPaused&&p.State=="empty");
            lastUsb=p.Session;lastState=p.State;
            if(changed){retries=0;retryAfter=DateTime.MinValue;}
            if(p.State=="one")
            {
                if(trustPaused)
                {
                    if(changed)Disconnect("Нет доверия",TrustPauseHint);
                    return;
                }
                if(changed && Connected)Disconnect("Проверка…","Подключение изменилось.");
                if(changed||initial||canRetry&&DateTime.UtcNow>=retryAfter)
                {
                    if(!changed&&!initial)retries++;
                    await ReadPhone(true);
                }
                return;
            }
            if(p.State=="empty")trustPaused=false;
            if(!changed&&!initial)return;
            string label=p.State switch{"multiple"=>"Несколько устройств","service"=>"Служба Apple","busy"=>"USB занят",_=>"Не подключён"};
            string help=p.State switch
            {
                "multiple"=>"Подключено несколько устройств. Оставьте одно устройство, чтобы не перепутать линии.",
                "service"=>"Служба Apple Mobile Device недоступна. Проверьте установку Apple Devices или iTunes.",
                "busy"=>"Проверить подключение не удалось. Освободите USB и подключите устройство снова.",
                _=>"Подключите iPhone или iPad по USB, разблокируйте устройство и подтвердите доверие к компьютеру."
            };
            deviceProblem=null;
            Disconnect(label,help);
            if(p.State=="empty")strip.Idle(initial?"Готово к работе без USB":"Устройство отключено. Файлы на компьютере доступны.");
            else {deviceProblem=RememberProblem(SupportReport.Issue("probe",null,p.State),true);Say(help,"Warning");}
        }
        catch(Exception e)
        {
            if(lastState!="error"&&!closing&&!busy)
            {
                lastState="error";lastUsb="";
                deviceProblem=RememberProblem(SupportReport.Failure("probe",null,e),true);
                Disconnect("Нет связи",ExplainError(e));
                Say(deviceInfo,"Danger");
            }
        }
        finally {probing=false;}
    }
    void Disconnect(string label,string help)
    {
        ResetSetup();connected=null;slot="kOne";plan.Clear();canRetry=false;
        fallbackDevice=label;deviceInfo=help;
        profiles.OnlyMessage(false);
        profiles.Empty("Каталог ещё не загружен","Подключите устройство или выберите модель в разделе «Загрузки».","Выбрать прошивку");
        profiles.Sync(profiles.Model.Clear,true);
        if(downloads.Model.Total>0)
            downloads.Sync(()=>downloads.Model.SetLine("",null,null));
        PaintConnection();RefreshSim();RenderRecovery();UpdateAccess();
    }
    async Task RefreshExplicit()
    {
        if(closing||busy||sheet.Active)return;
        if(!ready){await Initialize();return;}
        if(filesOnly){if(SelectedTarget!=null)await OpenCatalog(true);return;}
        trustPaused=false;retries=0;
        await ReadPhone(false);
    }
    bool SamePhoneView(CatalogData next)
    {
        // Only skip redundant painting. Every refresh still obtains fresh USB
        // data, and new identities, recovery information, warnings or cache
        // changes always flow through the normal update path.
        if(connected is not {Ready:true} previous||!next.Ready||next.Summary==null||
           adapterUncertain||previous.Session!=next.Session||previous.Handle!=next.Handle||
           previous.Context!=next.Context||next.Handle==""||previous.Summary!=next.Summary||
           previous.Warning!=next.Warning||previous.Restriction!=next.Restriction||previous.Observation!=null||next.Observation!=null||
           !previous.Excluded.AsSpan().SequenceEqual(next.Excluded)||previous.Lines.Count!=next.Lines.Count)
            return false;
        foreach(var (id,line) in next.Lines)
            if(!previous.Lines.TryGetValue(id,out var old)||old!=line)return false;
        if(!profiles.Model.HasSameRows(next))return false;
        if(next.Target?.Same(SelectedTarget)==true)return downloads.Model.HasSameRows(next);
        return manualFirmware;
    }
    async Task ReadPhone(bool automatic,bool afterOperation=false)
    {
        if(filesOnly||!ready||busy||closing||trustPaused)return;
        deviceProblem=null;
        var view=await Run<CatalogData>("read","Читаем устройство и SIM",quiet:automatic);
        if(closing)return;
        if(view?.Target==null)
        {
            var cause=lastError;
            var prompt=deviceProblem?.Prompt??UsbPrompt.None;
            var label=prompt switch
            {
                UsbPrompt.Unlock=>"Разблокируйте",UsbPrompt.Denied=>"Нет доверия",
                UsbPrompt.Pending=>"Ждём ответа",UsbPrompt.Pairing=>"Нет сопряжения",
                _=>"Не прочитан"
            };
            Disconnect(label,trustPaused?TrustPauseHint:cause);
            canRetry=!trustPaused&&retries<5&&prompt is UsbPrompt.Unlock or UsbPrompt.Pending;
            retryAfter=DateTime.UtcNow.AddSeconds(Math.Min(25,3+retries*4));
            RefreshWelcome();
            return;
        }
        canRetry=false;retries=0;deviceProblem=null;
        lastState="one";lastUsb=view.Session;
        lastError="";
        if(!afterOperation&&SamePhoneView(view))
        {
            connected=view;
            deviceInfo=view.Warning;
            ReportPhone(view);
            return;
        }
        if(!view.Ready||view.Summary==null||view.Handle!=connected?.Handle)
        {
            plan.Clear();
            if(connected?.Context!=view.Context||view.Context==""||!view.Lines.ContainsKey(slot))
                slot=view.Lines.FirstOrDefault(t=>t.Value.Usable).Key??"kOne";
        }
        connected=view;
        SuggestReleasePhone();
        adapterUncertain=false;
        deviceInfo=view.Warning;
        PaintConnection();
        AcceptProfiles(view);
        if(!manualFirmware||SelectedTarget?.Same(view.Target)==true)
        {
            UseTarget(view.Target,manualFirmware);
            if(view.Ready)AcceptDownloads(view);
        }
        RenderRecovery();UpdateAccess();
        if(!view.Target.Same(SelectedTarget))ReportExceptions(view);
        if(!afterOperation)ReportPhone(view);
    }
    void ReportPhone(CatalogData view)
    {
        if(!view.Ready||view.Summary==null)deviceProblem=RememberProblem(SupportReport.Issue("read",view.Target,"catalog"),true);
        else if(!view.Lines.Values.Any(x=>x.Usable))
            deviceProblem=RememberProblem(SupportReport.Issue("read",view.Target,
                view.Restriction is "tablet-compatibility" or "tablet-return"?view.Restriction:"no-lines"),true);
        if(view.Restriction=="tablet-compatibility")Say("iPad · Доступен просмотр каталога","Warning");
        else if(view.Restriction=="tablet-return")Say("iPad · Установка недоступна","Warning");
        else if(view.Warning!="")Say(view.Warning,"Warning");
        else Say($"{deviceTitle.Text} · {view.Lines.Count(s=>s.Value.Usable)} SIM · {view.Rows.Length} {Files(view.Rows.Length)} в каталоге");
    }
    void PaintConnection()
    {
        var target=connected?.Target;
        var ok=Connected;
        deviceTitle.Text=ok?ModelName(target!.Product,models):"iPhone или iPad";
        if(LocalOnly)deviceTitle.Text="Только файлы";
        deviceStatus.Text=ok?"Подключён":LocalOnly?"Без сети и USB":filesOnly?"Без USB":fallbackDevice;
        deviceStatus.Ink(ok?"Good":"Muted");
        deviceLamp.Paint(Border.BackgroundProperty,ok?"Good":"Scroll");
        deviceOs.Text=ok?SystemTitle(target!,compact:true):"Подключение по USB";
        if(filesOnly)deviceOs.Text=LocalOnly?"Автономный режим":"Работа с файлами";
        phonePicture.Source=ok&&!target!.Tablet?PhoneImage(target!.Product):null;
        if(phonePlaceholder.Child is Vector deviceSymbol)deviceSymbol.Symbol=ConnectedTablet?"tablet":"device";
        phonePicture.Show(phonePicture.Source!=null);phonePlaceholder.Show(phonePicture.Source==null);
        deviceBox.Hint(LocalOnly?"Без сети и USB · об автономном режиме":ok?deviceTitle.Text+" · "+SystemTitle(target!)+" · Сведения об устройстве":deviceInfo!=""?deviceInfo:"Как подключить устройство");
        RefreshWelcome();
        if(current==Section.Guide)SuggestOperator();
        if(current==Section.Journal)UpdateSupport();
    }
    void DeviceDetails()
    {
        if(sheet.Active||writing)return;
        var b=Stack();
        if(connected?.Target is {} target)
        {
            b.Put(Fact("Модель",deviceTitle.Text));
            b.Put(Fact("Система",SystemTitle(target)));
            b.Put(Fact("Идентификатор модели",target.Product));
            b.Put(Fact("Плата",target.Hardware));
            foreach(var (id,sim) in connected.Lines)
            {
                b.Put(Divider(12));b.Put(Text(Slot(id)+"   ·   "+sim.DisplayName,15,"Ink",true,true));
                b.Put(Fact("По данным USB",sim.Now));
                b.Put(Fact("Состояние",sim.Status));
                b.Put(Fact("Сеть",(sim.Mcc+" "+sim.Mnc).Trim()));
                if(sim.Native!="")b.Put(Fact("По каталогу "+target.SystemName,sim.Native));
                if(sim.Original!="")b.Put(Fact("Сохранено в Data",sim.Original));
                if(sim.History!="")b.Put(Body("История · "+sim.History,13.2,"Secondary").Pad(0,7));
            }
        }
        else if(LocalOnly)b.Put(Body(OfflineDetails,14,"Secondary"));
        else if(filesOnly)b.Put(Body("В этом режиме доступна работа с файлами. Подключение по USB отключено.",14,"Secondary"));
        else if(deviceInfo==""||lastState=="empty")
            b.Put(Body("Подключите iPhone или iPad кабелем с передачей данных. Разблокируйте устройство и подтвердите доверие к компьютеру.",14,"Secondary"));
        if(deviceInfo!=""&&(Connected||lastState!="empty"))
            b.Put(Body(deviceInfo,14,"Warning").Pad(0,Connected?12:0));
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
        if(!filesOnly)
        {
            var report=deviceProblem??(Connected?SupportReport.Session(connected?.Target):
                lastState=="empty"?SupportReport.Issue("probe",null,"empty"):SupportReport.Session(null));
            var copy=CopyReportButton(report);
            buttons.Add(copy);
            AddServiceCheck(b,copy,report);
        }
        if(!busy&&!filesOnly)buttons.Add(Btn("Прочитать по USB",()=>{sheet.Hide();_=RefreshExplicit();},"device","Primary").Hint("Обновить сведения об устройстве и SIM. Данные на устройстве не изменятся."));
        sheet.ShowContent(!filesOnly&&!Connected?"Диагностика USB":"Сведения об устройстве",b,buttons,"device",626);
    }

    async Task<T?> Run<T>(string op,string title,object? args=null,bool quiet=false,Firmware? reportTarget=null,
        string? reportOperation=null,DeviceIntent? intent=null) where T:class
    {
        if(closing||!ready||busy)return null;
        bool cancellable=op is "read" or "catalog" or "disk" or "download" or "originals" or "archive_check" or "archive_import" or "compare_original";
        bool deviceChange=op is "bind" or "reset" or "restore" or "apply";
        bool change=deviceChange||op is "delete" or "delete_profiles";
        operation=op;
        if(deviceChange){lastReconnectPhase="";stoppedObservation=false;}
        if(op is "restore" or "reset" or "bind" or "apply" or "updates" or "rollback")reportTarget??=connected?.Target;
        busy=true;writing=change;lastAttempt=title;lastError="";
        long rev=++turn;
        using var cts=new CancellationTokenSource();
        activeCancel=cancellable?cts:null;
        var replies=new Progress<Notification>(msg=>
        {
            if(rev!=turn||closed||!busy)return;
            switch(msg.Type)
            {
                case "log":Record(msg.Text);break;
                case "reconnect" when deviceChange:
                    observingRestart=msg.Phase!="end";
                    if(observingRestart)lastReconnectPhase=msg.Phase;
                    activeCancel=observingRestart?cts:null;
                    strip.ObserveRestart(msg);
                    if(observingRestart)
                    {
                        deviceStatus.Text=msg.Phase switch {
                            "down"=>"Перезапуск…", "locked"=>"Разблокируйте", "lines" or "version"=>"Сверка SIM…",
                            "other" or "multiple"=>"Проверка USB", _=>"Ожидаем USB"};
                        deviceStatus.Ink("Accent");
                        deviceLamp.Paint(Border.BackgroundProperty,"Accent");
                    }
                    break;
                case "progress":strip.Report(msg);break;
                case "confirm":_=Confirm(msg,rev,intent);break;
                case "items":IndicateTransfer(msg.Items);break;
                case "outline" when op is "disk" or "catalog":ShowOutline(msg.Outline);break;
            }
        });
        if(!quiet||op!="inventory")Record(title);
        strip.Begin(title,cancellable,op=="download");
        UpdateAccess();
        try
        {
            var result=await bridge.Call<T>(op,args,replies,cts.Token);
            if(intent?.Mismatch==true)
                throw new AdapterException("unknown","Запрос не совпал с выбранным действием, SIM или профилем. Обновите данные по USB и проверьте состояние линий.");
            if(result is UpdatePlan plan && !ConfirmationCheck.ValidOffer(op,connected,plan))
                throw new AdapterException("mismatch","План не совпал с данными SIM или содержит неполные сведения. Обновите устройство по USB и повторите проверку.");
            if(result is CatalogData feed)
            {
                if(reportTarget!=null&&!reportTarget.Same(feed.Target))
                    throw new InvalidDataException("Каталог относится к другой сборке.");
                downloads.Model.Validate(feed);
                CatalogModel.ValidateInventory(feed,filtered:op=="read");
                if(profiles.Model.Target?.Same(feed.Target)==true)profiles.Model.Validate(feed);
            }
            if(!closing)
            {
                if(change||op=="read")strip.Idle("Проверяем результат…");
                else strip.Idle("Готово","Good");
            }
            return result;
        }
        catch(Exception e)
        {
            var stopped=e is OperationCanceledException or AdapterException{Code:"cancelled" or "stopped_files"};
            lastError=ExplainError(e);
            if(e is AdapterException{Code:"stopped_files"}&&!closing&&!filesOnly&&Connected)
            {
                Disconnect("Нужно обновить","После остановки модуля обновите данные устройства.");
                lastUsb="";
            }
            if(e is AdapterException{Code:"unknown"})adapterUncertain=true;
            if(!closing)
            {
                bool declined=e is AdapterException {Code:"UserDeniedPairingError"};
                Say(lastError,stopped||declined?"Muted":"Danger");
                if(!stopped)
                {
                    var report=RememberProblem(SupportReport.Failure(reportOperation??op,reportTarget,e),quiet&&!change);
                    if(op=="read")deviceProblem=report;
                    if(report.Prompt==UsbPrompt.Denied&&e is AdapterException&&
                        op is "read" or "bind" or "restore" or "reset" or "apply" or "updates" or "rollback")
                    {
                        trustPaused=true;
                        if(op!="read")
                        {
                            deviceProblem=report;
                            Disconnect("Нет доверия",TrustPauseHint);
                        }
                    }
                    if(!sheet.Active&&(!quiet||change))
                        ExplainProblem(title,lastError,report);
                }
            }
            return null;
        }
        finally
        {
            if(decision!=""&&sheet.Critical)sheet.Dismiss();
            decision="";turn++;activeCancel=null;observingRestart=false;operation="";
            busy=false;writing=false;
            if(!closing)
            {
                UpdateAccess();
                if(pendingSettings)settingsSave.Start();
                if(waitingForClose){waitingForClose=false;_=Dispatcher.BeginInvoke(Close);}
                else RefreshWhenIdle();
            }
        }
    }
    bool storageDeferred,archiveDeferred,stopTransferRequested,hadWaiting;
    void RefreshWhenIdle()
    {
        TryPendingRelease();
        TryRefreshVersions();
        if(!storageDeferred&&!archiveDeferred&&(current!=Section.Downloads||pendingCatalog==null))return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>{
            if(!ready||busy||closing||closed||waitingForClose)return;
            if(pendingCatalog!=null&&current==Section.Downloads)_=OpenPendingCatalog();
            if(storageDeferred&&current==Section.Storage)_=LoadStorage(true);
            if(archiveDeferred&&current==Section.Journal&&logPage==2)_=FetchHistory();
        });
    }
    void CancelNow()
    {
        if(!busy || activeCancel==null || activeCancel.IsCancellationRequested)return;
        strip.StopRequested();
        if(autoTransfer){StopVisibleCheck();return;}
        if(observingRestart)stoppedObservation=true;
        activeCancel.Cancel();
        if(transferring!=null){stopTransferRequested=true;hadWaiting=later.Count>0;ClearWaiting(transferring,true);}
        SetDownloadAccess();SetProfileAccess();
    }
    void UpdateAccess()
    {
        bool allow=ready&&!busy&&!closing;
        refresh.IsEnabled=menu.IsEnabled=allow&&!filesOnly;
        if(!ready&&!busy&&!closing)refresh.IsEnabled=menu.IsEnabled=true;
        if(Descendant<Vector>(menu) is {} a)Motion.Spin(a,busy&&operation=="read");
        if(refresh.Content is Vector icon)Motion.Spin(icon,busy&&operation=="read");
        ProgramCheckAccess();
        quickTheme.IsEnabled=ready&&!writing&&!Palette.Contrast;
        SetProfileAccess();
        SetDownloadAccess();
        SetStorageAccess();
        SetRepairAccess();
        if(current==Section.Journal)UpdateJournalStatus();
        if(current==Section.Library)syncBookButton?.Invoke();
        ShowSetup();
        SetReleaseAccess();
        UpdateSettingsView();
    }
    void ToggleFavorite(ProfileRow r)
    {
        if(!ready||writing)return;
        if(!favorites.Contains(r.FavoriteKey)&&favorites.Count>=2000)
        {
            const string text="Избранное заполнено. Уберите один из профилей.";
            if(busy)Record(text,"warn");else Say(text,"Warning");
            return;
        }
        if(!favorites.Remove(r.FavoriteKey))favorites.Add(r.FavoriteKey);
        foreach(var item in new[]{profiles,downloads})
            item.Sync(()=>item.Model.SetLine(ActiveSim(item)==null?"":slot,ActiveSim(item),ActiveSim(item)==null?null:plan.GetValueOrDefault(slot)));
        QueueSettings();
    }
    void ApplyPalette(FrameworkElement? source=null)
    {
        bool before=Palette.Animate;
        bool priorContrast=Palette.Contrast;
        bool changing=Palette.Dark!=Palette.UseDark(preferences);
        bool reveal=changing&&BeginThemeTransition(source);
        if(!preferences.Animations||!SystemParameters.ClientAreaAnimation||SystemParameters.HighContrast)EndThemeTransition();
        Palette.Apply(preferences);
        if(Palette.Contrast||priorContrast)
        {
            EndThemeTransition();
            if(welcomeLayout.Parent is Grid hero&&hero.Children[0] is Spectrum spectrum)spectrum.InvalidateVisual();
            LayoutShell();
            if(priorContrast==Palette.Contrast)ShowSetup();
        }
        quickTheme.IsEnabled=ready&&!writing&&!Palette.Contrast;
        quickTheme.Show(!Palette.Contrast);
        if(before!=Palette.Animate)strip.MotionChanged();
        SystemTheme();
        UpdateSettingsView();
        if(reveal)RevealTheme();
    }
    void QueueSettings()
    {
        pendingSettings=true;
        settingsSave.Stop();
        if(!busy&&!closing)settingsSave.Start();
    }
    void QuickTheme()
    {
        if(!ready||Palette.Contrast)return;
        preferences.Theme=Palette.Dark?"light":"dark";
        ApplyPalette(quickTheme);QueueSettings();
    }
    async Task FlushSettings()
    {
        settingsSave.Stop();
        if(saving&&pendingSave!=null)await pendingSave;
        // An earlier sharing violation can have cleared by the time the
        // window closes. Retry once, never restart the save timer on failure.
        if(closing&&lastSettingsError.Length>0)pendingSettings=true;
        if(!pendingSettings||!ready||closed||saving||writing||busy&&!closing)return;
        pendingSettings=false;
        saving=true;UpdateSaveNotice();
        preferences.Favorites=favorites.OrderBy(s=>s).ToList();
        var copy=preferences.Snapshot();
        async Task Save()
        {
            // A cancelled read can keep the main pipe occupied until shutdown.
            // Use a file-only channel solely for a pending change on exit.
            var writer=closing&&busy?CreateFilesWorker():bridge;
            try
            {
                await writer.Call<Preferences>("settings",copy.ChangesFrom(savedPreferences));
                // Baseline of the values shown in THIS window, not those
                // merged on disk. A restarted adapter receives the same intent.
                savedPreferences=copy;
                if(lastSettingsError.Length>0&&!closing&&!busy&&!pendingSettings)
                    Say("Настройки сохранены.","Good");
                lastSettingsError="";
            }
            catch(Exception e)
            {
                RememberProblem(SupportReport.Failure("settings",null,e),true);
                lastSettingsError=ExplainError(e);
                var msg=(current==Section.Settings?"Изменения действуют только в этом окне.":
                    "Не удалось сохранить. Откройте «Настройки».")+"\n"+lastSettingsError;
                if(!busy&&!closing)Say(msg,"Warning");else Record(msg,"warn");
            }
            finally
            {
                if(!ReferenceEquals(writer,bridge))await writer.DisposeAsync();
                saving=false;
                UpdateSaveNotice();
            }
        }
        pendingSave=Save();
        await pendingSave;
    }
    async void WindowClosing(object? sender,CancelEventArgs e)
    {
        if(allowClosing)return;
        e.Cancel=true;
        if(closing||waitingForClose)return;
        if(writing)
        {
            if(observingRestart&&activeCancel!=null)
            {
                // The adapter accepts stop only for observation. Even if a
                // transition wins this race we still await the real command.
                waitingForClose=true;CancelNow();return;
            }
            if(!sheet.Active)strip.KeepOpen();
            return;
        }
        if(busy && activeCancel!=null)
        {
            var which=turn;
            var ok=await sheet.Decide("Закрыть CarrierPrism?",Body("Текущая операция остановится. Уже скачанные и проверенные пакеты останутся на компьютере."),"Остановить и закрыть",true);
            if(!ok||closing||which!=turn&&busy)return;
            if(busy)
            {
                if(operation is "download" or "autopackages"){waitingForClose=true;CancelNow();return;}
                // These operations only read device/firmware metadata. The child gets a
                // cooperative stop, then the bounded DisposeAsync grace period. A
                // suspended server must not prevent the window from closing.
                CancelNow();
            }
        }
        closing=true;zipReading?.Cancel();watch.Stop();settingsSave.Stop();frame.IsEnabled=false;
        await StopReleases();
        await Dispatcher.Yield(DispatcherPriority.Background);
        await FlushSettings();
        await bridge.DisposeAsync();
        allowClosing=true;Close();
    }
}
