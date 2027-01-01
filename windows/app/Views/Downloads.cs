using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    Firmware? originalsOnly;
    bool referenceHint;
    string excludedCaption="",excludedNames="";
    string ReferenceMessage=>LocalOnly?
        "Для сверки файлов с Apple нужен интернет. "+NetworkHint:
        ActualHeight<650?"Для сверки нужен интернет. Нажмите «Выбор», затем кнопку с папкой.":
        "Для проверки части файлов нужен интернет. Нажмите «Открыть каталог», чтобы сверить их с Apple.";
    void ReferenceNotice(bool show)
    {
        referenceHint=show;
        unsupported.Text=show?ReferenceMessage:excludedCaption;
        unsupported.Hint(excludedNames);
        unsupported.Show(show||excludedCaption.Length!=0);
        RefreshDownloadHeader();
    }
    HashSet<string> unverifiable=new(StringComparer.Ordinal);
    bool NeedsZip(ProfileRow row)=>ArchiveOnly||HasIndex&&unverifiable.Contains(row.Name);
    bool RequiresArchive(CatalogPane pane,ProfileRow row)
    {
        if(!row.CanFetch||pane.Model.Target is not {} target)return false;
        if(HasIndex&&target.Same(downloads.Model.Target))
        {
            if(NeedsZip(row))return true;
            // Another pane can still hold an older snapshot for this build.
            // A missing physical file there cannot clear a restriction here.
            var peer=downloads.Model.Row(row.Key);
            if(peer!=null&&peer.Name==row.Name&&peer.Version==row.Version&&
               peer.Data.Source==row.Data.Source)return false;
        }
        if(pane!=profiles||!target.Same(connected?.Target))return false;
        var check=connected?.Sigcheck;
        if((check is null or {State:"pending"})&&diff?.Target.Same(target)==true)check=diff.Sigcheck;
        return check?.State is "format" or "unconfirmed" or "invalid"||
            check?.Unverified?.Contains(row.Name,StringComparer.Ordinal)==true;
    }
    bool ArchiveOnly=>HasIndex&&originalsOnly?.Same(downloads.Model.Target)==true;
    readonly ComboBox iphone=Picker("Модель устройства"),ios=Picker("Версия и сборка iOS");
    readonly Grid picking=Cols(-1,13,-1,0,0,0),bins=Cols(-1,-1,-1,-1,-1),actionRow=Cols(-1,0,0,0,0);
    readonly StackPanel firmwareHead=Stack();
    readonly StackPanel downloadsStats=Stack();
    ScrollViewer firmwareScroll=null!;
    ActionButton toggleSummary=null!;
    bool lowDownloads,showSummary;
    string lastWarning="";
    double downloadPanelWidth;
    bool NeedShortHeader=>ActualHeight<525||ActualHeight<650&&unsupported.Visibility==Visibility.Visible;
    readonly Grid phoneField=Rows(0,0),releaseField=Rows(0,0);
    readonly TextBlock phoneLabel=Text("Модель устройства",12.5,"Muted",true),versionLabel=Text("Версия и сборка iOS",12.5,"Muted",true);
    readonly TextBlock iphonePlaceholder=Text("iPhone или iPad",13.5,"Muted");
    readonly TextBlock iosPlaceholder=Text("Список сборок",13.5,"Muted");
    readonly Grid versionHeading=Cols(-1,0),phoneHeading=Cols(-1,0);
    readonly TextBlock versionCount=Natural("",12.2,"Muted");
    readonly TextBlock modelNumbers=Text("",12.2,"Muted"),markSummary=Text("",13,"Secondary");
    readonly TextBlock[] totals=new TextBlock[5];
    readonly Border firmwareCard=Card();
    readonly TextBlock unsupported=Body("",12.8,"Warning");
    readonly HashSet<string> reported=[];
    ActionButton usePhone=null!,loadVersions=null!,openFirmware=null!,verifyDisk=null!,getAll=null!,getMarked=null!,uncheck=null!,getDetails=null!,kitDetails=null!;
    bool loadingPickers,manualFirmware,compactTransfer;
    Firmware? transferring;
    ActionButton seeMarks=null!;
    (ProfileFilter Filter,string Query)? previousList;
    void ToggleMarkedView()
    {
        if(!HasIndex)return;
        if(downloads.Model.Filter==ProfileFilter.Marked)
        {
            var back=previousList??(ProfileFilter.All,"");
            previousList=null;
            downloads.QueryBox.Text=back.Item2;
            downloads.Filter(back.Item1);
        }
        else
        {
            previousList=(downloads.Model.Filter,downloads.QueryBox.Text);
            downloads.QueryBox.Clear();
            downloads.Filter(ProfileFilter.Marked);
        }
        SelectedCount();
    }
    Firmware? SelectedTarget=>iphone.SelectedItem is PhoneModel p && ios.SelectedItem is IosChoice version
        ?new Firmware(p.Product,p.Hardware,version.Version,version.Build):null;
    static bool Fits(PhoneModel p,Firmware t)=>p.Product==t.Product&&StringComparer.OrdinalIgnoreCase.Equals(p.Hardware,t.Hardware);
    string TargetName(Firmware t,PhoneModel[] phones)=>ModelName(t.Product,phones)+" · "+SystemTitle(t);
    bool outlineVisible;
    bool HasIndex=>!outlineVisible&&SelectedTarget?.Same(downloads.Model.Target)==true&&downloads.Model.Total>0;

    UIElement MakeDownloads()
    {
        var root=Rows(0,-1,0);
        usePhone=Btn("Моё устройство",CurrentPhone,"device","Basic").Hint("Выбрать модель и сборку подключённого iPhone или iPad");
        toggleSummary=Btn("Сводка",()=>{showSummary=!showSummary;DisplayDownloadHeader();},"package","QuietButton").Show(false);
        pageButtons[Section.Downloads]=Line(toggleSummary.Pad(0,0,7),usePhone.Pad(0,0,10));
        root.Put(firmwareCard.Pad(0,0,0,14));
        firmwareCard.Child=firmwareScroll=Scroll(firmwareHead);
        firmwareHead.Put(picking);
        picking.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        picking.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var phones=picking.Put(phoneField);
        phones.Put(phoneHeading.Pad(1,0,2,6));
        phoneHeading.Put(phoneLabel);
        phoneHeading.Put(modelNumbers,1);
        phoneHeading.SizeChanged+=(_,_)=>ShowModelNumbers();
        phones.Put(iphone,0,1);phones.Put(iphonePlaceholder.Pad(11,0,33),0,1);
        iphonePlaceholder.IsHitTestVisible=false;
        var builds=picking.Put(releaseField,2);
        builds.Put(versionHeading.Pad(1,0,2,6));
        versionHeading.Put(versionLabel);
        versionHeading.Put(versionCount,1);
        versionHeading.SizeChanged+=(_,_)=>{RefreshModelCaptions();ShowVersionCount();};
        builds.Put(ios,0,1);
        builds.Put(iosPlaceholder.Pad(11,0,33),0,1);
        iosPlaceholder.IsHitTestVisible=false;
        ((ChoicePicker)iphone).ModelSearch=()=>LookupModel(iphone);
        ((ChoicePicker)ios).BuildSearch=LookupBuild;
        iphone.SelectionChanged+=(_,_)=>{
            if(loadingPickers||!CanPickFirmware)return;
            manualFirmware=true;
            LoadReleaseChoices(null);
            FirmwarePicked();
            SuggestReleasePhone(iphone.SelectedItem as PhoneModel);
            TryRefreshVersions();
        };
        ios.SelectionChanged+=(_,_)=>{
            if(loadingPickers||!CanPickFirmware)return;
            manualFirmware=true;
            RememberBuild();
            FirmwarePicked();
        };
        iphone.DropDownClosed+=(_,_)=>Dispatcher.InvokeAsync(PickerClosed);
        ios.DropDownClosed+=(_,_)=>Dispatcher.InvokeAsync(PickerClosed);
        loadVersions=picking.Put(Icon("refresh","Обновить список сборок",ToggleVersionLookup,18).Pad(7),3);
        ToolTipService.SetShowOnDisabled(loadVersions,true);
        verifyDisk=picking.Put(Btn("Проверить кеш",()=>_=OpenCatalog(true),"storage").Pad(6),4);
        openFirmware=picking.Put(Btn("Открыть каталог",()=>_=OpenCatalog(false),"folder","Primary").Pad(9),5);
        foreach(var b in new[]{loadVersions,verifyDisk,openFirmware}){b.VerticalAlignment=VerticalAlignment.Bottom;b.Height=38;}
        firmwareHead.Put(downloadsStats);
        downloadsStats.Put(unsupported.Show(false).Pad(1,7,0,1));
        downloadsStats.Put(bins.Pad(0,14));
        (string Label,string Symbol,string Ink,string Fill)[] labels=[
            ("В каталоге","package","AccentInk","Tint"),("Скачано","verified","Good","GoodTint"),
            ("Комплект","storage","Purple","PurpleTint"),("Осталось","cloud","Secondary","Field"),
            ("Ошибки","warning","Warning","WarningTint")];
        for(int i=0;i<5;i++)
        {
            var (label,symbol,tone,fill)=labels[i];
            var section=Cols(0,-1);
            var stat=Btn(label,style:"QuietButton");stat.Content=section;stat.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            stat.Radius=new CornerRadius(10);stat.Padding=new Thickness(10,6,6,6);
            section.Put(Box(symbol,tone,fill,34,19).Pad(0,0,11));
            var amount=Text("—",20,"Ink",true);totals[i]=amount;
            amount.SetValue(System.Windows.Documents.Typography.NumeralAlignmentProperty,FontNumeralAlignment.Tabular);
            section.Put(Stack(amount,Text(label,12.5,"Muted")),1);
            var f=i switch{1=>ProfileFilter.Cached,2=>ProfileFilter.Included,3=>ProfileFilter.Remote,4=>ProfileFilter.Problems,_=>ProfileFilter.All};
            stat.Tag=f;
            stat.Click+=(_,_)=>{
                if(!HasIndex||!stat.IsEnabled)return;
                // Toggling a category off only relaxes the filter. Preserve any
                // search the user typed inside that category, including pending input.
                if(f!=ProfileFilter.All&&downloads.Model.Filter==f)
                    downloads.Filter(ProfileFilter.All);
                else
                {
                    if(f!=ProfileFilter.Included&&!downloads.Model.InKit)downloads.QueryBox.Clear();
                    downloads.Filter(f);
                }
            };
            // The very last tile opens a different source. It is not part of
            // the firmware sum. Keep keyboard order aligned with the visual one.
            int column=i switch{2=>4,3=>2,4=>3,_=>i};
            stat.TabIndex=column;
            bins.Put(stat,column);
        }
        root.Put(downloads,0,1);
        downloads.Empty("Выберите сборку","Выберите версию для своей модели и откройте каталог. Полная прошивка не нужна.","Обновить сборки");
        downloads.EmptyClick+=()=>{
            if(iphone.SelectedIndex<0){if(iphone.IsEnabled)iphone.IsDropDownOpen=true;}
            else if(LocalOnly&&(SelectedTarget==null||missingLocalCatalog))Navigate(Section.Storage);
            else if(SelectedTarget==null)_=Versions();
            else _=OpenCatalog(false);
        };
        downloads.PickChanged+=SelectedCount;
        downloads.Favorite+=ToggleFavorite;
        downloads.Selection+=_=>SelectedCount();
        downloads.Details+=r=>ViewProfile(downloads,r);
        downloads.Download+=r=>_=Fetch(downloads,[r]);
        downloads.RemoveRequested+=RemoveDownloaded;
        root.Put(actionRow.Pad(0,13,0,1),0,2);
        // Reserve the tallest action, including when a local-only operation
        // replaces the primary download action.
        actionRow.MinHeight=40;
        actionRow.Put(markSummary.Pad(1,0,6));
        seeMarks=actionRow.Put(Btn("Отмеченные",ToggleMarkedView,"filter","QuietButton",15).Pad(0,0,5));
        seeMarks.HorizontalAlignment=HorizontalAlignment.Left;
        seeMarks.FontSize=12.8;seeMarks.Padding=new Thickness(7,6,7,6);
        uncheck=actionRow.Put(Icon("close","Снять все отметки",()=>{
            if(downloads.SelectingCached)downloads.Model.ClearRemoval();
            else{remainingSelection.Clear();downloads.Model.UnmarkAll();downloads.RefreshMarked();}
            downloads.Touch();SelectedCount();
        }).Pad(0,0,8),1);
        getDetails=actionRow.Put(Icon("info","Сведения о выбранном профиле",()=>{
            if(downloads.CommandRow() is {} r)ViewProfile(downloads,r);
        }).Pad(0,0,8),2);
        getAll=actionRow.Put(Btn("Скачать все",()=>_=Fetch(downloads,[],true),"cloud").Pad(0,0,10),3);
        getMarked=actionRow.Put(Btn("Скачать выбранные",DownloadSelection,"download","Primary"),4);
        showCatalog=actionRow.Put(Btn("Все профили",()=>{
            if(downloads.Model.InKit)downloads.Filter(ProfileFilter.All);
            else downloads.Reset();
        },"back").Pad(0,0,10).Show(false),3);
        kitDetails=actionRow.Put(Btn("Сведения",()=>{
            if(!closing&&!writing&&!outlineVisible&&downloads.Model.InKit&&
               downloads.CommandRow() is {Data.Source:"app"} r)ViewProfile(downloads,r);
        },"info","Primary").Show(false),4);
        kitDetails.Hint("Сведения о выбранном профиле");
        eraseDownloaded=actionRow.Put(RemovalButton(RemoveDownloaded).Show(false),4);
        return root;
    }

    void DisplayDownloadHeader()
    {
        bool summary=lowDownloads&&showSummary;
        picking.Show(!summary);
        downloadsStats.Show(!lowDownloads||summary);
        if(lowDownloads)
        {
            bool warn=unsupported.Visibility==Visibility.Visible;
            SetButton(toggleSummary,summary?"Выбор":warn?"Важно":"Сводка",summary?"device":warn?"warning":"package");
            toggleSummary.Ink(!summary&&warn?"Warning":"AccentInk");
            toggleSummary.Hint(summary?"Выбрать модель и версию ОС":warn?unsupported.Text:"Показать счётчики и фильтры каталога");
        }
    }

    void RefreshDownloadHeader()
    {
        if(downloadPanelWidth<=0)return;
        if(lowDownloads!=NeedShortHeader||lastWarning!=DownloadWarning)ArrangeDownloads(downloadPanelWidth);
    }

    string DownloadWarning=>unsupported.Visibility==Visibility.Visible?unsupported.Text:"";

    void ArrangeDownloads(double w)
    {
        downloadPanelWidth=w;
        compactTransfer=w<830;
        bool low=ActualHeight<695;
        if(referenceHint&&unsupported.Visibility==Visibility.Visible)unsupported.Text=ReferenceMessage;
        string warning=DownloadWarning;
        if(NeedShortHeader!=lowDownloads||lastWarning!=warning)showSummary=NeedShortHeader&&warning!="";
        lowDownloads=NeedShortHeader;
        lastWarning=warning;
        toggleSummary.Show(lowDownloads);
        unsupported.Margin=new Thickness(1,lowDownloads?0:7,0,1);
        firmwareScroll.MaxHeight=!lowDownloads?double.PositiveInfinity:ActualHeight<525?81:156;
        DisplayDownloadHeader();
        firmwareCard.Padding=new Thickness(w<760?11:17,lowDownloads?3:low?10:15,w<760?11:17,lowDownloads?3:low?8:12);
        firmwareCard.Margin=new Thickness(0,0,0,lowDownloads?4:low?9:14);
        actionRow.Margin=new Thickness(0,lowDownloads?3:low?7:13,0,1);
        // Preserve the build number even when the window is only 480 DIP
        // wide. Stack inputs before the system name would crowd the model.
        bool stacked=w<682;
        Grid.SetColumnSpan(phoneField,stacked?6:1);
        Grid.SetColumn(releaseField,stacked?0:2);
        Grid.SetColumnSpan(releaseField,stacked?3:1);
        Grid.SetRow(releaseField,stacked?1:0);
        foreach(var button in new[]{loadVersions,verifyDisk,openFirmware})
            Grid.SetRow(button,stacked?1:0);
        picking.ColumnDefinitions[2].MinWidth=stacked?0:258;
        phoneField.Margin=new Thickness(0,0,0,stacked?lowDownloads?4:8:0);
        iphone.FontSize=ios.FontSize=w<515?13:14;
        RefreshModelCaptions();
        if(w<586)
        {
            usePhone.Content=Glyph("device",17);
            usePhone.Padding=new Thickness(9,7,9,7);
        }
        else
        {
            SetButton(usePhone,"Моё устройство","device");
            usePhone.ClearValue(PaddingProperty);
        }
        phoneHeading.Show(ActualHeight>=665);versionHeading.Show(ActualHeight>=665);
        bins.Margin=new Thickness(0,lowDownloads?0:low?6:11,0,0);
        loadVersions.Width=34;
        if(w<830)
        {
            verifyDisk.Content=Glyph("storage",17);verifyDisk.Width=40;
            verifyDisk.Padding=Zero;verifyDisk.Hint("Проверить кеш без скачивания");
            if(w<586){openFirmware.Content=Glyph("folder",18);openFirmware.NameAs("Открыть каталог");}
            else SetButton(openFirmware,w<660?"Открыть":"Каталог","folder");
            openFirmware.Padding=new Thickness(11,5,11,5);
        }
        else
        {
            SetButton(verifyDisk,"Проверить кеш","storage");
            verifyDisk.ClearValue(WidthProperty);verifyDisk.ClearValue(PaddingProperty);
            SetButton(openFirmware,"Открыть каталог","folder");
            openFirmware.ClearValue(PaddingProperty);
        }
        CatalogHint();
        foreach(ActionButton s in bins.Children)
        {
            var g=(Grid)s.Content;
            g.Children[0].Show(w>=775&&!low);
            var statLabel=(TextBlock)((StackPanel)g.Children[1]).Children[1];
            statLabel.FontSize=w<515?11.8:12.5;
            if(Grid.GetColumn(s)==0)statLabel.Text=w<515?"Каталог":"В каталоге";
            if(s.Tag is ProfileFilter.Included)
            {
                statLabel.Text="Комплект";
                s.Margin=new Thickness(w<515?1:w<775?5:10,0,0,0);
            }
            s.Padding=new Thickness(w<775?5:10,low?2:6,3,low?2:6);
            s.MinHeight=low?31:45;
        }
        foreach(var t in totals)t.FontSize=low?16:20;
        SetDownloadAccess();
    }
    void LoadPickers(Dictionary<string,IosChoice[]>? cached)
    {
        LoadInitialVersions(cached);
        loadingPickers=true;
        try
        {
            iphone.ItemsSource=models;
            iphone.SelectedIndex=-1;
        }
        finally{loadingPickers=false;}
        LoadReleaseChoices(null);
        ChangedFirmware();
    }
    Firmware? pendingCatalog,automaticCatalog;
    // Keep only identifiers, never rows or their verification status. A
    // directory refresh may already have started when a catalog is opened.
    readonly LinkedList<Firmware> recentCatalogs=new();
    void RememberCatalog(Firmware target)
    {
        recentCatalogs.Remove(target);
        recentCatalogs.AddFirst(target);
        if(recentCatalogs.Count>32)recentCatalogs.RemoveLast();
    }
    // Only background inspection of a possible local catalog may be
    // superseded by the pickers. A transfer or phone operation keeps its lock.
    bool CanPickFirmware=>ready&&!closing&&!waitingForClose&&(!busy||operation=="disk"&&automaticCatalog!=null);
    void FirmwarePicked()
    {
        if(automaticCatalog is {} previous&&!previous.Same(SelectedTarget)&&busy&&operation=="disk")
        {
            outlineVisible=false;
            CancelNow();
        }
        ChangedFirmware();
        if(!busy&&!HasIndex)ShowPickedTarget();
        QueueLocalInspection();
    }
    void PickerClosed()
    {
        ApplyOfferedChoices();
        if(pendingCatalog!=null)_=OpenPendingCatalog();
    }
    void QueueLocalInspection()
    {
        pickerSettled.Stop();
        if(!manualFirmware||HasIndex||closing||closed||SelectedTarget is not {} target||
           !localIndexes.Contains(target)&&!recentCatalogs.Contains(target)&&!target.Same(connected?.Target)&&
           !sets.Any(s=>s.Total>0&&target.Same(s.Target)))return;
        pendingCatalog=target;
        pickerSettled.Start();
    }
    void ShowPickedTarget()
    {
        if(SelectedTarget is {} target)strip.Idle(TargetName(target,models));
        else strip.Idle("Выберите сборку");
    }
    void ShowModelNumbers()=>modelNumbers.Show(modelNumbers.Text!=""&&phoneHeading.ActualWidth>=
        (modelNumbers.Text.Length>5?234:155));
    async Task OpenPendingCatalog()
    {
        if(pendingCatalog==null||current!=Section.Downloads||!ready||busy||closing||closed||waitingForClose||
           pickerSettled.IsEnabled||sheet.Active||ios.IsDropDownOpen||iphone.IsDropDownOpen||automaticCatalog!=null)return;
        var target=pendingCatalog;
        pendingCatalog=null;
        if(!HasIndex&&target.Same(SelectedTarget)&&(manualFirmware||!Connected||target.Same(connected?.Target)))
        {
            automaticCatalog=target;
            try{await OpenCatalog(true,true);}
            finally
            {
                automaticCatalog=null;
                if(!closing&&!busy&&manualFirmware&&!HasIndex&&!target.Same(SelectedTarget))ShowPickedTarget();
            }
        }
    }
    void RefreshModelCaptions()
    {
        bool tablet=(iphone.SelectedItem as PhoneModel)?.Tablet==true;
        phoneLabel.Text=tablet?"Модель iPad · Cellular":"Модель устройства";
        var system=tablet?"iPadOS":"iOS";
        versionLabel.Text=(versionHeading.ActualWidth<240?"Сборка ":"Версия и сборка ")+system;
        if(iphone.SelectedItem==null)versionLabel.Text="Версия и сборка";
        ios.NameAs(versionLabel.Text);
        loadVersions.NameAs(VersionButtonLabel);
    }
    void ChangedFirmware()
    {
        if(pendingCatalog?.Same(SelectedTarget)!=true)pendingCatalog=null;
        var model=iphone.SelectedItem as PhoneModel;
        RefreshModelCaptions();
        modelNumbers.Text=model?.Numbers??"";
        ShowModelNumbers();
        if(model!=null){iphone.Hint(model.Help);modelNumbers.Hint(model.Help);}
        if(!HasIndex)
        {
            remainingSelection.Clear();previousList=null;
            referenceHint=false;unsupported.Show(false);
            if(downloads.Model.Total>0||downloads.OtherKitRetry(SelectedTarget))downloads.ClearCatalog();
            missingLocalCatalog=false;
            if(model==null)downloads.Empty("Выберите iPhone или iPad","В списке есть только iPad с сотовым модулем. Выберите модель и нужную сборку.","Выбрать модель");
            else if(LocalOnly)downloads.Empty(SelectedTarget==null?"Нет сохранённых версий":"Откройте каталог с ПК",
                "В автономном режиме доступны ранее сохранённые каталоги. Найти их можно в разделе «Хранилище».",
                SelectedTarget==null?"Хранилище":"Открыть каталог");
            else downloads.Empty(SelectedTarget==null?"Выберите версию "+model.SystemName:"Откройте каталог",
                model.Tablet?"Пакеты для iPad Wi-Fi + Cellular. Сравните настройки интернета, 5G и режима модема.":"Можно скачать один пакет или отметить несколько. Настройки устройства останутся прежними.",
                SelectedTarget==null?"Обновить сборки":"Открыть каталог");
        }
        SetDownloadAccess();
    }
    void UseTarget(Firmware t,bool manual,bool picked=false)
    {
        var model=models.FirstOrDefault(p=>Fits(p,t));
        if(model==null)return;
        loadingPickers=true;
        pickerSettled.Stop();
        pendingCatalog=null;
        try{iphone.SelectedItem=model;manualFirmware=manual;}
        finally{loadingPickers=false;}
        LoadReleaseChoices(t);ChangedFirmware();
        SuggestReleasePhone(picked?model:null);
        TryRefreshVersions();
    }
    // The device view can be filtered down to zero rows. The complete
    // on-disk catalog belongs to the tablet, not to the last manual choice.
    void OpenTabletCatalog()
    {
        if(!ready||busy||closing||connected is not {Target:{Tablet:true} target,Ready:true})return;
        UseTarget(target,false,picked:true);
        Navigate(Section.Downloads);
        if(!target.Same(SelectedTarget))
        {
            Say("Не удалось выбрать сборку подключённого iPad. Проверьте модель и версию iPadOS.","Warning");
            return;
        }
        if(!HasIndex)_=OpenCatalog(true);
    }
    void CurrentPhone()
    {
        if(busy||connected?.Target is not {} target)return;
        UseTarget(target,false,picked:true);
        // A fresh file inspection can include more rows and newer signature
        // restrictions than the last USB read. Re-selecting this device only
        // changes the picker; do not revert the inventory to the older view.
        if(!target.Same(SelectedTarget))
        {
            Say("Проверьте модель и версию подключённого устройства. Выбор не изменён.","Warning");
            return;
        }
        if(HasIndex)return;
        // After visiting another firmware, the last USB response may no
        // longer describe newly fetched or removed files. An incomplete
        // phone index is never an instruction to pair again or go online.
        pendingCatalog=target;
        _=OpenPendingCatalog();
    }
    void ShowOutline(CatalogData? outline)
    {
        if(closing||closed||outlineVisible||downloads.Model.Total!=0||outline?.Target?.Same(SelectedTarget)!=true||
           outline.Rows is not {Length:>0}||outline.Rows.Any(x=>x is not {State:"checking",Eligible:false})||
           outline.Ready||outline.Summary!=null||outline.Handle!="")return;
        try{downloads.Model.Validate(outline);}
        catch(System.IO.InvalidDataException){return;} // Optional preview, still wait for the full read.
        outlineVisible=true;
        downloads.Accept(outline);
        SetDownloadAccess();
    }
    void FinishOutline(Firmware expected,CatalogData? result)
    {
        if(!outlineVisible)return;
        outlineVisible=false;
        if(!closing&&expected.Same(SelectedTarget)&&result is {Ready:true,Summary:{} stats}&&
           expected.Same(result.Target)&&result.Rows.Count(x=>x.Source=="apple")==stats.Total&&
           result.Rows.All(x=>x.State is "saved" or "included" or "error" or "cloud"))return;
        if(closing)return;
        downloads.ClearCatalog(retry:true);
        ChangedFirmware();
    }
    bool missingLocalCatalog;
    async Task<bool> OpenCatalog(bool local,bool silent=false)
    {
        local|=LocalOnly;
        if(busy||closing||!ready)return false;
        var target=SelectedTarget;
        if(target==null)
        {
            if(!silent)
            {
                if(local)Say("Для проверки кеша выберите модель и сборку.","Warning");
                else await Versions();
            }
            return false;
        }
        pendingCatalog=null;
        pickerSettled.Stop();
        bool loadDetails=!local&&!silent&&(!HasIndex||downloads.Model.Rows.Any(x=>x.State=="cloud"&&!x.Preview));
        var data=await Run<CatalogData>(local?"disk":"catalog",local?"Проверяем файлы на компьютере":"Получаем каталог Apple",
                         new{target,previewRows=downloads.Model.Total==0,loadDetails},silent,target);
        FinishOutline(target,data);
        if(closing||data==null||!target.Same(SelectedTarget))return false;
        if(!data.Ready||data.Summary==null)
        {
            if(local){recentCatalogs.Remove(target);localIndexes.Remove(target);}
            referenceHint=false;unsupported.Show(false);
            if(HasIndex)downloads.ClearCatalog(retry:true);
            if(LocalOnly)
            {
                missingLocalCatalog=true;
                downloads.Empty("Каталога нет на этом ПК","В «Хранилище» можно выбрать сохранённую сборку. Для загрузки нужен интернет. "+NetworkHint,"Хранилище");
                SetDownloadAccess();Say("Нет сохранённого каталога этой сборки.","Secondary");return false;
            }
            downloads.Empty(local?"На компьютере нет каталога":"Каталог недоступен",
                local?"Откройте каталог через интернет. Полная прошивка не скачивается.":"Повторите запрос или выберите другую сборку.",
                local?"Открыть каталог":"Повторить");
            // A file can disappear between the directory scan and selection.
            // Do not turn a background cache miss into a support incident.
            if(!local||!silent)RememberProblem(SupportReport.Issue(local?"disk":"catalog",target,"catalog"),silent);
            var message=string.IsNullOrWhiteSpace(data.Warning)?
                (local?"На компьютере нет каталога этой сборки.":"Не удалось получить каталог. Повторите запрос."):data.Warning;
            SetDownloadAccess();Say(message,local&&silent?"Muted":"Warning");return false;
        }
        if(!AcceptDownloads(data))return false;
        RememberCatalog(target);
        missingLocalCatalog=false;
        // A disk inspection must never retry pairing or request a fresh phone
        // catalogue. Only an explicit online request can fill this gap.
        bool incomplete=target.Same(connected?.Target)&&connected is { } phone&&(!phone.Ready||phone.Summary==null);
        if(incomplete&&!local&&!silent&&!filesOnly&&!busy&&!closing)
        {
            await ReadPhone(false);
            return true;
        }
        if(!incomplete)RefreshPhoneFiles(data);
        if(ArchiveOnly)
        {
            RememberProblem(SupportReport.Issue("catalog",target,"signature"),silent);
            Say("Подписи пока не подтверждены. Доступна сверка с Apple для отдельного ZIP.","Warning");
            return true;
        }
        var counts=downloads.Model;
        if(incomplete)
        {
            if(!silent)Say($"Проверено на ПК · скачано {counts.Saved}, ошибок {counts.Errors}. Для работы с устройством обновите его данные.","Warning");
            return true;
        }
        Say($"{counts.Dynamic} в каталоге   ·   Скачано {counts.Saved}   ·   Осталось {counts.Cloud}   ·   Ошибок {counts.Errors}",counts.Errors>0?"Warning":"Good");
        return true;
    }
    void ReportExceptions(CatalogData data)
    {
        if(data.Excluded.Length==0)return;
        Record("Не включены из-за неподдерживаемого формата ресурсов · "+string.Join(", ",data.Excluded),"warn");
    }
    bool AcceptDownloads(CatalogData data)
    {
        data=data.ForDownloads();
        if(!data.Ready||data.Summary==null||data.Target?.Same(SelectedTarget)!=true)return false;
        if(data.Summary is {} stats&&data.Rows.Count(d=>d.Source=="apple")!=stats.Total)
        {
            if(!HasIndex)downloads.Empty("Нужен полный каталог","В списке устройства часть пакетов скрыта из-за несовместимости.","Открыть каталог");
            return false;
        }
        var check=data.Sigcheck;
        if((check is null or {State:"pending"})&&diff?.Target.Same(data.Target)==true)check=diff.Sigcheck;
        originalsOnly=check?.State is "format" or "unconfirmed" or "invalid"?data.Target:null;
        unverifiable=new(check?.Unverified??[],StringComparer.Ordinal);
        downloads.Accept(data);
        excludedCaption=data.Excluded.Length==0?"":$"Пропущено пакетов с неподдерживаемыми файлами — {data.Excluded.Length}. Список в журнале.";
        excludedNames=string.Join(", ",data.Excluded);
        ReportExceptions(data);
        signatureNote=check?.Summary??"";
        // A pending reference may share a catalog with a stronger restriction.
        // Never let a layout refresh replace the ZIP or per-profile warning.
        referenceHint=originalsOnly==null&&unverifiable.Count==0&&data.NeedsReference&&data.Summary.Errors>0;
        UpdateDownloadNotice();
        downloads.Sync(()=>downloads.Model.SetLine(slot,ActiveSim(downloads),connected?.Target?.Same(data.Target)==true?plan.GetValueOrDefault(slot):null));
        SetDownloadAccess();
        BookRefresh(data.Target);
        return true;
    }
    string signatureNote="";
    void UpdateDownloadNotice()
    {
        if(originalsOnly!=null)
        {
            unsupported.Text=LocalOnly?"Подпись не подтверждена. "+NetworkHint:
                "Подпись пока не подтверждена. Можно сохранить оригинал Apple в ZIP без установки.";
            unsupported.Hint(signatureNote);unsupported.Show(true);
        }
        else if(unverifiable.Count>0)
        {
            unsupported.Text=LocalOnly?$"Профилей без подтверждённой подписи — {unverifiable.Count}. "+NetworkHint:unverifiable.Count==1
                ?$"Профиль {unverifiable.First()} не прошёл проверку подписи. Его можно сохранить отдельно в ZIP."
                :$"Профилей без подтверждённой подписи — {unverifiable.Count}. Их можно сверить и сохранить отдельно в ZIP.";
            unsupported.Hint(string.Join(", ",unverifiable.Take(20)));unsupported.Show(true);
        }
        else ReferenceNotice(referenceHint);
    }
    void CatalogHint()=>openFirmware.Hint(LocalOnly?"Проверить файлы и открыть сохранённый каталог":HasIndex?
        "Обновить каталог и получить недостающие параметры профилей с серверов Apple":
        "Открыть каталог и получить параметры для сравнения. Нужен интернет.");
    void SetDownloadAccess()
    {
        if(getAll==null)return;
        RefreshDownloadHeader();
        bool allow=ready&&!busy&&!closing;
        downloads.CloudAvailable=!LocalOnly&&(allow||CanQueue(downloads));
        verifyDisk.Show(!LocalOnly);
        usePhone.Show(Connected);usePhone.IsEnabled=allow&&Connected;
        iphone.IsEnabled=CanPickFirmware;
        ios.IsEnabled=CanPickFirmware&&ios.Items.Count>0;
        iphonePlaceholder.Show(iphone.SelectedIndex<0);
        iosPlaceholder.Show(ios.Items.Count==0);
        SetVersionAccess();
        verifyDisk.IsEnabled=allow&&!LocalOnly&&SelectedTarget!=null;
        openFirmware.IsEnabled=allow&&SelectedTarget!=null;
        CatalogHint();
        DisplayTotals();SelectedCount();
    }
    void DisplayTotals()
    {
        var model=downloads.Model;bool show=HasIndex;
        // Change the visible category exactly once, including a successfully
        // repaired file. The underlying row stays unavailable until final readback.
        int pending=0,repaired=0;
        if(transferring?.Same(model.Target)==true)
        {
            foreach(var key in reported)
            {
                if(model.Row(key) is not {Busy:true,ReadBack:true} row)continue;
                if(row.State=="cloud")pending++;
                else if(row.State=="error")repaired++;
            }
        }
        int progress=pending+repaired;
        int[] values=[model.Dynamic,model.Saved+progress,model.Included,model.Cloud-pending,model.Errors-repaired];
        bool kit=show&&model.Portable>0;
        bins.ColumnDefinitions[4].Width=kit?new GridLength(1,GridUnitType.Star):new GridLength(0);
        for(int i=0;i<5;i++)
        {
            var stat=(ActionButton)bins.Children[i];
            totals[i].Text=show||outlineVisible&&i==0?values[i].ToString():"—";
            if(i==2)stat.Show(kit);
            stat.IsEnabled=show&&progress==0&&(i!=2||kit);
            string help=i switch{
                0=>"Только профили выбранной прошивки. Встроенные файлы в это число не входят.",
                1=>progress>0?$"На диске. Ожидают итоговой сверки — {progress}":"Показать скачанные профили и выбрать копии для удаления с ПК",
                2=>"Отдельный список встроенных профилей. Для возврата к прошивке нажмите «Все».",
                3=>"Ещё не скачаны. Ошибки указаны отдельно.",
                _=>"Пакеты с ошибками проверки или загрузки"
            };
            stat.Hint(help);stat.NameAs(help+" · "+totals[i].Text);
        }
        if(show&&(values[0]!=(long)values[1]+values[3]+values[4]||model.Total!=(long)values[0]+values[2]))throw new InvalidDataException("Состав каталога изменился.");
    }
    void SelectedCount()
    {
        if(getMarked==null)return;
        var model=downloads.Model;var picked=model.Marked;
        foreach(ActionButton stat in bins.Children)
        {
            bool selected=HasIndex&&stat.Tag is ProfileFilter category&&category==model.Filter;
            if(selected!=stat.ChoiceIndicator)OnOff(stat,selected);
        }
        int n=picked.Count,hidden=model.HiddenMarks(picked);
        bool can=HasIndex&&ready&&!busy&&!closing;
        getDetails.Show(!model.InKit);
        getDetails.IsEnabled=!model.InKit&&!outlineVisible&&downloads.Selected!=null&&!writing;
        kitDetails.Show(model.InKit);
        kitDetails.IsEnabled=model.InKit&&!outlineVisible&&downloads.Selected is {Data.Source:"app"}&&!writing;
        getAll.IsEnabled=can&&model.Cloud+model.Errors>0;
        SetButton(getAll,compactTransfer?"Все":"Скачать все","cloud");
        getAll.Hint("Скачать все недостающие пакеты выбранной сборки");
        if(ArchiveOnly)
        {
            SetButton(getAll,compactTransfer?"Весь ZIP":"Все в ZIP","cloud");
            getAll.Hint("Сверить оригиналы с Apple и сохранить отдельным архивом");
        }
        else if(HasIndex&&unverifiable.Count>0)
        {
            SetButton(getAll,compactTransfer?"Доступные":"Скачать доступные","cloud");
            getAll.IsEnabled=can&&model.Rows.Any(row=>row.CanFetch&&!NeedsZip(row));
            getAll.Hint("Скачать в кеш только пакеты с подтверждёнными подписями");
        }
        // Keep multi-file and details targets still while travelling between
        // included, stored and remote items with the arrow keys.
        bool single=!model.InKit&&HasIndex&&n==0&&!downloads.SelectingCached&&!LocalOnly&&!CanQueue(downloads);
        actionRow.ColumnDefinitions[4].MinWidth=single?(compactTransfer?156:166):0;
        bool smallGroup=!model.InKit&&n>0&&downloadPanelWidth<515&&!downloads.SelectingCached;
        if(smallGroup)
        {
            // Give the hidden selection count room beside the longest resume label.
            string all=ArchiveOnly?"Весь ZIP":unverifiable.Count>0?"Доступные":"Все";
            if(all=="Все")SetButton(getAll,all);
            else getAll.Content=Glyph("cloud",17);
            getAll.NameAs(System.Windows.Automation.AutomationProperties.GetHelpText(getAll));
            getAll.Padding=new Thickness(9,8,9,8);
            getMarked.Padding=new Thickness(9,8,9,8);
        }
        else
        {
            getAll.ClearValue(PaddingProperty);
            getMarked.ClearValue(PaddingProperty);
        }
        if(ShowRemovalActions(n,can))return;
        if(model.InKit)
        {
            // Marks belong to Apple. They survive switching views, but a button
            // in the included list must never download or remove a hidden file.
            getAll.Show(false);getAll.IsEnabled=false;
            getMarked.IsEnabled=false;
            getMarked.Show(false);
            showCatalog.Show(true);showCatalog.IsEnabled=true;
            SetButton(showCatalog,"К прошивке","back");
            showCatalog.Hint("Вернуться к профилям выбранной прошивки");
            uncheck.Show(false);seeMarks.Show(false);markSummary.Show(true);
            markSummary.Text=downloads.Selected?.Caption??"Комплект CarrierPrism";
            markSummary.Hint("Встроенные файлы хранятся отдельно от профилей прошивки.");
            getDetails.Hint("Сведения о выбранном профиле");
            previousList=null;
            return;
        }
        if(LocalOnly)
        {
            uncheck.Show(false);seeMarks.Show(false);markSummary.Show(true);
            markSummary.Text=compactTransfer?"Автономно · только с ПК":"Автономный режим · доступны файлы на ПК";
            markSummary.Hint(NetworkHint);
            return;
        }
        uncheck.Show(n>0);
        var one=n==0&&downloads.Selected is {CanFetch:true,Busy:false};
        bool saveZip=ArchiveOnly||HasIndex&&(n>0?picked.All(NeedsZip):one&&NeedsZip(downloads.Selected!));
        bool split=n>1&&!saveZip&&picked.Any(NeedsZip);
        bool queue=CanQueue(downloads);
        bool remove=queue&&one&&downloads.Selected!.Queued;
        getMarked.IsEnabled=(can||queue&&hidden==0&&!split&&!saveZip)&&(n>0||one);
        var label=remove?(compactTransfer?"Убрать":"Убрать из очереди"):
            queue?(n>0?$"В очередь ({n})":"В очередь"):
            n>0?$"Скачать ({n})":one?"Скачать пакет":compactTransfer?"Скачать":"Скачать выбранные";
        bool resume=can&&!saveZip&&n>0&&n==remainingSelection.Count&&picked.All(r=>remainingSelection.Contains(r.Key));
        if(resume)label=$"Продолжить ({n})";
        if(split)label=$"Разделить ({n})";
        if(saveZip)label=n>0?$"В ZIP ({n})":"Сохранить ZIP";
        SetButton(getMarked,label,remove?"minus":queue?"queue":"download");
        getMarked.Hint(resume?$"Скачать оставшиеся пакеты ({n}) · вне фильтра {hidden}":remove?"Убрать из очереди":one?(queue?"Добавить в очередь · ":"Скачать только ")+downloads.Selected!.Caption:
            n>0?$"Отмечено {n} · вне фильтра {hidden}":"Отметьте пакеты флажками");
        markSummary.Text=outlineVisible?"Сверяем файлы. Уже можно искать профили.":queue&&hidden>0?"Сбросьте фильтр, чтобы добавить отмеченные в очередь":!HasIndex?"Файлы сохраняются на компьютере":n>0?$"Выбрано {n}"+(hidden>0?$" · вне фильтра {hidden}":""):
            one?downloads.Selected!.Caption:pocket?queue?"Облако добавит в очередь":"Выберите пакеты":queue?"Добавьте ещё пакеты в очередь кнопкой в строке":"Скачайте один пакет или отметьте несколько строк";
        if(split)getMarked.Hint("Отдельно выбрать загрузку в кеш или сохранение оригиналов в ZIP");
        if(saveZip)getMarked.Hint("Сохранить выбранные оригиналы Apple отдельно от проверенного кеша");
        if(resume)
        {
            markSummary.Text=hidden==0?"Остались отмечены незавершённые пакеты":$"Осталось {n} · вне фильтра {hidden}";
            getMarked.Hint($"Продолжить по вашему выбору. Осталось {n}, вне фильтра {hidden}.");
        }
        bool markedView=model.Filter==ProfileFilter.Marked;
        if(!markedView)previousList=null;
        bool showPicks=HasIndex&&(markedView||n>0);
        seeMarks.Show(showPicks);
        markSummary.Show(!showPicks);
        if(showPicks)
        {
            string caption=markedView?"Назад":compactTransfer?$"Выбор · {n}":hidden>0?$"Показать выбор · {n}  ({hidden} скрыто)":$"Показать выбор · {n}";
            if(!markedView&&hidden>0&&compactTransfer)caption=$"Скрыто {hidden}";
            seeMarks.Padding=new Thickness(smallGroup?4:7,6,smallGroup?4:7,6);
            SetButton(seeMarks,caption,smallGroup?"":markedView?"back":"filter");
            if(!markedView&&hidden>0)seeMarks.NameAs($"Показать выбор · {n}, скрыто {hidden}");
            seeMarks.Ink(!markedView&&hidden>0?"Warning":"Secondary");
            seeMarks.Hint(markedView?"Вернуться к исходному списку и поиску":$"Показать выбранные пакеты · {n}. Вне текущего фильтра — {hidden}.");
        }
        var versions=downloads.Selected?.OriginNote;
        string details=string.IsNullOrEmpty(versions)?"":"\n"+versions;
        getDetails.Hint("Сведения о выбранном профиле"+details);
        markSummary.Hint(markSummary.Text+details);
    }
    void DownloadSelection()
    {
        if(downloads.Model.InKit)return;
        var group=downloads.Model.Marked;
        if(group.Count==0)
        {
            if(downloads.CommandRow() is not {CanFetch:true} focused)return;
            group.Add(focused);
        }
        else
        {
            downloads.CommitPendingSearch();
            if(busy&&downloads.Model.HiddenMarks(group)>0)return;
        }
        if(group.Count>0)_=Fetch(downloads,group);
    }
}
