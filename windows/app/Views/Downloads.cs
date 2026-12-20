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
    void ReferenceNotice(bool show)
    {
        referenceHint=show;
        unsupported.Text=show?"Для проверки части файлов нужен интернет. Нажмите «Открыть каталог», чтобы сверить их с Apple.":excludedCaption;
        unsupported.Hint(excludedNames);
        unsupported.Show(show||excludedCaption.Length!=0);
    }
    HashSet<string> unverifiable=new(StringComparer.Ordinal);
    bool NeedsZip(ProfileRow row)=>ArchiveOnly||HasIndex&&unverifiable.Contains(row.Name);
    bool RequiresArchive(CatalogPane pane,ProfileRow row)
    {
        if(!row.CanFetch||pane.Model.Target is not {} target)return false;
        if(HasIndex&&target.Same(downloads.Model.Target))return NeedsZip(row);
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
    readonly Grid phoneField=Rows(0,0),releaseField=Rows(0,0);
    readonly TextBlock phoneLabel=Text("Модель устройства",12.5,"Muted",true),versionLabel=Text("Версия и сборка iOS",12.5,"Muted",true);
    readonly TextBlock iphonePlaceholder=Text("iPhone или iPad",13.5,"Muted");
    readonly TextBlock iosPlaceholder=Text("Список сборок",13.5,"Muted");
    readonly Grid versionHeading=Cols(-1,0),phoneHeading=Cols(-1,0);
    readonly TextBlock versionCount=Text("",12.2,"Muted");
    readonly TextBlock modelNumbers=Text("",12.2,"Muted"),markSummary=Text("",13,"Secondary");
    readonly TextBlock[] totals=new TextBlock[5];
    readonly Border firmwareCard=Card();
    readonly TextBlock unsupported=Body("",12.8,"Warning");
    readonly Dictionary<string,FailureItem> issues=[];
    readonly HashSet<string> reported=[];
    ActionButton usePhone=null!,loadVersions=null!,openFirmware=null!,verifyDisk=null!,getAll=null!,getMarked=null!,uncheck=null!,getDetails=null!;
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
        pageButtons[Section.Downloads]=usePhone.Pad(0,0,10);
        root.Put(firmwareCard.Pad(0,0,0,14));
        firmwareCard.Child=firmwareHead;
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
        iphone.DropDownClosed+=(_,_)=>Dispatcher.InvokeAsync(ApplyOfferedChoices);
        ios.DropDownClosed+=(_,_)=>Dispatcher.InvokeAsync(ApplyOfferedChoices);
        loadVersions=picking.Put(Icon("refresh","Обновить сборки",()=>_=Versions(),18).Pad(7),3);
        ToolTipService.SetShowOnDisabled(loadVersions,true);
        verifyDisk=picking.Put(Btn("Проверить кеш",()=>_=OpenCatalog(true),"storage").Pad(6),4);
        openFirmware=picking.Put(Btn("Открыть каталог",()=>_=OpenCatalog(false),"folder","Primary").Pad(9),5);
        foreach(var b in new[]{loadVersions,verifyDisk,openFirmware}){b.VerticalAlignment=VerticalAlignment.Bottom;b.Height=38;}
        firmwareHead.Put(bins.Pad(0,14));
        firmwareHead.Put(unsupported.Show(false).Pad(1,7,0,1));
        (string Label,string Symbol,string Ink,string Fill)[] labels=[
            ("В каталоге","package","AccentInk","Tint"),("Скачано","verified","Good","GoodTint"),
            ("В комплекте","storage","Purple","PurpleTint"),("Осталось","cloud","Secondary","Field"),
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
            stat.Click+=(_,_)=>{downloads.QueryBox.Clear();downloads.Filter(f);};
            bins.Put(stat,i);
        }
        root.Put(downloads,0,1);
        downloads.Empty("Выберите сборку","Выберите версию для своей модели и откройте каталог. Полная прошивка не нужна.","Обновить сборки");
        downloads.EmptyClick+=()=>{if(iphone.SelectedIndex<0){if(iphone.IsEnabled)iphone.IsDropDownOpen=true;}else if(SelectedTarget==null)_=Versions();else _=OpenCatalog(false);};
        downloads.PickChanged+=SelectedCount;
        downloads.Favorite+=ToggleFavorite;
        downloads.Selection+=_=>SelectedCount();
        downloads.Details+=r=>ViewProfile(downloads,r);
        downloads.Download+=r=>_=Fetch(downloads,[r]);
        root.Put(actionRow.Pad(0,13,0,1),0,2);
        actionRow.Put(markSummary.Pad(1,0,6));
        seeMarks=actionRow.Put(Btn("Отмеченные",ToggleMarkedView,"filter","QuietButton",15).Pad(0,0,5));
        seeMarks.HorizontalAlignment=HorizontalAlignment.Left;
        seeMarks.FontSize=12.8;seeMarks.Padding=new Thickness(7,6,7,6);
        uncheck=actionRow.Put(Icon("close","Снять все отметки",()=>{remainingSelection.Clear();downloads.Model.UnmarkAll();downloads.RefreshMarked();downloads.Touch();SelectedCount();}).Pad(0,0,8),1);
        getDetails=actionRow.Put(Icon("info","Сведения о выбранном профиле",()=>{
            if(downloads.Selected is {} r)ViewProfile(downloads,r);
        }).Pad(0,0,8),2);
        getAll=actionRow.Put(Btn("Скачать все",()=>_=Fetch(downloads,[],true),"cloud").Pad(0,0,10),3);
        getMarked=actionRow.Put(Btn("Скачать выбранные",DownloadSelection,"download","Primary"),4);
        return root;
    }

    void ArrangeDownloads(double w)
    {
        compactTransfer=w<830;
        bool low=ActualHeight<695;
        firmwareCard.Padding=new Thickness(w<760?11:17,low?10:15,w<760?11:17,low?8:12);
        firmwareCard.Margin=new Thickness(0,0,0,low?9:14);
        actionRow.Margin=new Thickness(0,low?7:13,0,1);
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
        phoneField.Margin=new Thickness(0,0,0,stacked?8:0);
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
        bins.Margin=new Thickness(0,low?6:11,0,0);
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
        openFirmware.Hint("Получить список пакетов для выбранной сборки");
        foreach(ActionButton s in bins.Children)
        {
            var g=(Grid)s.Content;
            g.Children[0].Show(w>=775&&!low);
            var statLabel=(TextBlock)((StackPanel)g.Children[1]).Children[1];
            statLabel.FontSize=w<515?11.8:12.5;
            if(Grid.GetColumn(s)==0)statLabel.Text=w<515?"Каталог":"В каталоге";
            if(Grid.GetColumn(s)==2)statLabel.Text=w<515?"Встроено":"В комплекте";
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
    // Only the background inspection of a previously opened folder may be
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
        if(pendingCatalog==null||current!=Section.Downloads||!ready||busy||closing||closed)return;
        var target=pendingCatalog;
        pendingCatalog=null;
        if(!Connected&&!manualFirmware&&!HasIndex&&target.Same(SelectedTarget))
        {
            automaticCatalog=target;
            try{await OpenCatalog(true,true);}
            finally
            {
                automaticCatalog=null;
                if(!closing&&!busy&&manualFirmware&&!HasIndex)ShowPickedTarget();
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
        loadVersions.NameAs("Обновить список сборок");
    }
    void ChangedFirmware()
    {
        if(manualFirmware||pendingCatalog?.Same(SelectedTarget)!=true)pendingCatalog=null;
        var model=iphone.SelectedItem as PhoneModel;
        RefreshModelCaptions();
        modelNumbers.Text=model?.Numbers??"";
        ShowModelNumbers();
        if(model!=null){iphone.Hint(model.Help);modelNumbers.Hint(model.Help);}
        if(!HasIndex)
        {
            remainingSelection.Clear();previousList=null;
            referenceHint=false;unsupported.Show(false);
            issues.Clear();
            if(downloads.Model.Total>0)downloads.Sync(downloads.Model.Clear,true);
            if(model==null)downloads.Empty("Выберите iPhone или iPad","В списке есть только iPad с сотовым модулем. Выберите модель и нужную сборку.","Выбрать модель");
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
        pendingCatalog=null;
        try{iphone.SelectedItem=model;manualFirmware=manual;}
        finally{loadingPickers=false;}
        LoadReleaseChoices(t);ChangedFirmware();
        SuggestReleasePhone(picked?model:null);
        TryRefreshVersions();
    }
    void CurrentPhone()
    {
        if(busy||connected?.Target is not {} target)return;
        UseTarget(target,false,picked:true);
        if(connected.Ready&&profiles.Model.Total>0)
            AcceptDownloads(connected with{Rows=profiles.Model.Rows.Select(r=>r.Data).ToArray()});
        else _=OpenCatalog(false);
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
        downloads.Sync(downloads.Model.Clear,true);
        ChangedFirmware();
    }
    async Task OpenCatalog(bool local,bool silent=false)
    {
        if(busy||closing||!ready)return;
        var target=SelectedTarget;
        if(target==null){if(!silent)await Versions();return;}
        pendingCatalog=null;
        var data=await Run<CatalogData>(local?"disk":"catalog",local?"Проверяем файлы на компьютере":"Получаем каталог Apple",
                         new{target,previewRows=downloads.Model.Total==0},silent,target);
        FinishOutline(target,data);
        if(closing||data==null||!target.Same(SelectedTarget))return;
        if(!data.Ready||data.Summary==null)
        {
            referenceHint=false;unsupported.Show(false);
            if(HasIndex)downloads.Sync(downloads.Model.Clear,true);
            downloads.Empty("Нет локального каталога","Получите перечень пакетов для этой сборки. Полная прошивка не скачивается.","Открыть каталог");
            RememberProblem(SupportReport.Issue(local?"disk":"catalog",target,"catalog"),silent);
            SetDownloadAccess();Say(data.Warning,"Warning");return;
        }
        AcceptDownloads(data);
        if(target.Same(connected?.Target)&&connected is { } phone&&(!phone.Ready||phone.Summary==null)&&!filesOnly&&!busy&&!closing)
        {
            await ReadPhone(false);
            return;
        }
        if(target.Same(profiles.Model.Target))
        {
            profiles.Sync(()=>profiles.Model.Apply(data.Rows));
            MarkerUpdate();
        }
        if(ArchiveOnly)
        {
            RememberProblem(SupportReport.Issue("catalog",target,"signature"),silent);
            Say("Подписи пока не подтверждены. Доступна сверка с Apple для отдельного ZIP.","Warning");
            return;
        }
        var counts=downloads.Model;
        Say($"{counts.Total} в каталоге   ·   Скачано {counts.Saved}   ·   В комплекте {counts.Included}   ·   Осталось {counts.Cloud}   ·   Ошибок {counts.Errors}",counts.Errors>0?"Warning":"Good");
    }
    void ReportExceptions(CatalogData data)
    {
        if(data.Excluded.Length==0)return;
        Record("Не включены из-за неподдерживаемого формата ресурсов · "+string.Join(", ",data.Excluded),"warn");
    }
    void AcceptDownloads(CatalogData data)
    {
        if(!data.Ready||data.Summary==null||data.Target?.Same(SelectedTarget)!=true)return;
        if(data.Summary is {} stats&&data.Rows.Count(d=>d.Source=="apple")!=stats.Total)
        {
            if(!HasIndex)downloads.Empty("Нужен полный каталог","В списке устройства часть пакетов скрыта из-за несовместимости.","Открыть каталог");
            return;
        }
        var check=data.Sigcheck;
        if((check is null or {State:"pending"})&&diff?.Target.Same(data.Target)==true)check=diff.Sigcheck;
        originalsOnly=check?.State is "format" or "unconfirmed" or "invalid"?data.Target:null;
        unverifiable=new(check?.Unverified??[],StringComparer.Ordinal);
        downloads.Accept(data);
        excludedCaption=data.Excluded.Length==0?"":$"Пропущено пакетов с неподдерживаемыми файлами — {data.Excluded.Length}. Список в журнале.";
        excludedNames=string.Join(", ",data.Excluded);
        ReportExceptions(data);
        referenceHint=false;
        if(originalsOnly!=null)
        {
            unsupported.Text="Подпись пока не подтверждена. Можно сохранить оригинал Apple в ZIP без установки.";
            unsupported.Hint(check?.Summary??"");unsupported.Show(true);
        }
        else if(unverifiable.Count>0)
        {
            unsupported.Text=unverifiable.Count==1
                ?$"Профиль {unverifiable.First()} не прошёл проверку подписи. Его можно сохранить отдельно в ZIP."
                :$"Профилей без подтверждённой подписи — {unverifiable.Count}. Их можно сверить и сохранить отдельно в ZIP.";
            unsupported.Hint(string.Join(", ",unverifiable.Take(20)));unsupported.Show(true);
        }
        else ReferenceNotice(data.NeedsReference&&data.Summary.Errors>0);
        issues.Clear();
        downloads.Sync(()=>downloads.Model.SetLine(slot,ActiveSim(downloads),connected?.Target?.Same(data.Target)==true?plan.GetValueOrDefault(slot):null));
        SetDownloadAccess();
        BookRefresh(data.Target);
    }
    void SetDownloadAccess()
    {
        if(getAll==null)return;
        bool allow=ready&&!busy&&!closing;
        downloads.CloudAvailable=allow||CanQueue(downloads);
        usePhone.Show(Connected);usePhone.IsEnabled=allow&&Connected;
        iphone.IsEnabled=CanPickFirmware;
        ios.IsEnabled=CanPickFirmware&&ios.Items.Count>0;
        iphonePlaceholder.Show(iphone.SelectedIndex<0);
        iosPlaceholder.Show(ios.Items.Count==0);
        SetVersionAccess();
        verifyDisk.IsEnabled=allow&&SelectedTarget!=null;
        openFirmware.IsEnabled=allow&&SelectedTarget!=null;
        if(HasIndex)openFirmware.Hint("Обновить список пакетов для текущей сборки");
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
        int[] values=[model.Total,model.Saved+progress,model.Included,model.Cloud-pending,model.Errors-repaired];
        for(int i=0;i<5;i++)
        {
            var stat=(ActionButton)bins.Children[i];
            totals[i].Text=show||outlineVisible&&i==0?values[i].ToString():"—";
            stat.IsEnabled=show&&progress==0;
            string help=i switch{
                0=>"Все позиции каталога, включая комплект",
                1=>progress>0?$"На диске. Ожидают итоговой сверки — {progress}":"Скачанные пакеты этой сборки, прошедшие проверку",
                2=>"Встроенные пакеты. Скачивать не нужно."+(show?"\n"+string.Join(", ",model.Rows.Where(r=>r.Bundled).Select(r=>r.Caption)):""),
                3=>"Ещё не скачаны. Ошибки указаны отдельно.",
                _=>"Пакеты с ошибками проверки или загрузки"
            };
            stat.Hint(help);stat.NameAs(help+" · "+totals[i].Text);
        }
        if(show&&values[0]!=values.Skip(1).Sum())throw new InvalidDataException("Состав каталога изменился.");
    }
    void SelectedCount()
    {
        if(getMarked==null)return;
        var model=downloads.Model;var picked=model.Marked;
        int n=picked.Count,hidden=picked.Count(r=>!model.View.Contains(r));
        bool can=HasIndex&&ready&&!busy&&!closing;
        uncheck.Show(n>0);
        getDetails.IsEnabled=!outlineVisible&&downloads.Selected!=null&&!writing;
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
        getMarked.Hint(remove?"Убрать из очереди":one?(queue?"Добавить в очередь · ":"Скачать только ")+downloads.Selected!.Caption:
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
            SetButton(seeMarks,caption,markedView?"back":"filter");
            seeMarks.Hint(markedView?"Вернуться к исходному списку и поиску":$"Показать выбранные пакеты · {n}. Вне текущего фильтра — {hidden}.");
        }
        markSummary.Hint(markSummary.Text);
    }
    void DownloadSelection()
    {
        var group=downloads.Model.Marked;
        if(group.Count==0&&downloads.Selected is {CanFetch:true} focused)group.Add(focused);
        if(group.Count>0)_=Fetch(downloads,group);
    }
}
