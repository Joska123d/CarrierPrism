using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    DiskSet[] sets=[];
    bool storageUnavailable;
    bool StorageValid(DiskSet[] list)
    {
        var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count=0,incomplete=0;
        long size=0;
        foreach(var row in list)
        {
            if(row==null||StoragePath(row) is not {} path||!known.Add(path)||
               !models.Any(m=>Fits(m,row.Target))||string.IsNullOrEmpty(row.Ios)||
               row.Note==null||row.Count<0||row.Matched<0||row.Total<0||row.Outside<0||
               row.Bytes<0||row.Preserved<0||row.Incomplete<0||
               !row.HasPackages&&row.Preserved==0||
               row.Total.HasValue!=row.Matched.HasValue||
               row.Matched>row.Total||row.Outside>row.Count||
               row.Matched.HasValue&&row.Matched!=row.Count-row.Outside||
               row.Total==null&&row.Outside!=0||
               row.Total!=null&&!OsNumber.IsMatch(row.Ios)||
               row.Count>int.MaxValue-count||row.Incomplete>int.MaxValue-incomplete||
               row.Bytes>long.MaxValue-size)return false;
            count+=row.Count;
            incomplete+=row.Incomplete;
            size+=row.Bytes??0;
        }
        return true;
    }
    readonly StackPanel setsPanel=Stack();
    readonly TextBlock storageTitle=Text("Файлы на компьютере",19,"Ink",true,true);
    readonly TextBlock storageNote=Body("Здесь видны файлы на диске. Откройте сборку, чтобы проверить пакеты и их подписи.");
    readonly List<ActionButton> statefulStorage=[];
    readonly List<(DiskSet Set,Border Card,string Index)> storageRows=[];
    readonly Grid storageLookup=Cols(-1,0);
    readonly TextBlock storageMatches=Text("",13,"Secondary",true);
    readonly TextBlock storageMissing=Body("Нет совпадений. Проверьте модель, версию ОС или номер сборки.");
    TextBox storageInput=null!;
    bool StorageFiltered=>!string.IsNullOrWhiteSpace(storageInput?.Text);
    bool InStorageView(DiskSet picked)=>sets.Any(s=>ReferenceEquals(s,picked))&&
        (!StorageFiltered||storageRows.Any(r=>ReferenceEquals(r.Set,picked)&&r.Card.Visibility==Visibility.Visible));

    void FilterStorage()
    {
        var terms=storageInput.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        static bool Version(string x)=>x.Contains('.')&&x.Length>=3&&x.All(c=>c=='.'||char.IsAsciiDigit(c));
        var numbers=terms.Where(Version).ToArray();
        var words=new ProfileSearch(string.Join(' ',terms.Where(x=>!Version(x))));
        int shown=0;
        foreach(var (set,card,index) in storageRows)
        {
            bool match=(!StorageFiltered||numbers.Length+words.Length>0)&&words.Match(index)&&
                numbers.All(v=>set.Ios==v||set.Ios.StartsWith(v+".",StringComparison.Ordinal));
            card.IsEnabled=match;
            card.Show(match);if(match)shown++;
        }
        bool any=sets.Length!=0&&!storageUnavailable;
        storageLookup.Show(any&&(sets.Length>1||StorageFiltered||storageInput.IsKeyboardFocused));
        storageMatches.Text=$"{shown} из {sets.Length}";
        storageMatches.NameAs($"Показано сборок · {shown} из {sets.Length}");
        storageMissing.Show(any&&shown==0);
        clearSets.Hint(StorageFiltered?"Сбросьте поиск, чтобы очистить весь кеш.":"Очистить кеш всех сборок после подтверждения");
        ToolTipService.SetShowOnDisabled(clearSets,true);
        SetStorageAccess();
    }

    void FindStorage()
    {
        if(sets.Length==0||storageUnavailable)return;
        storageLookup.Show(true);
        storageInput.Focus();storageInput.SelectAll();
        if(Ui.Parent<ScrollViewer>(setsPanel) is {} view)
        {
            SmoothScroll.Cancel(view);
            // TextBox.MakeVisible may reveal only the caret. Expose the
            // frame, clear button and number of hits as one control.
            if(storageLookup.ActualHeight<=0)view.ScrollToTop();
            else
            {
                var y=storageLookup.TranslatePoint(new Point(),view).Y;
                if(y<5||y+storageLookup.ActualHeight>view.ViewportHeight-5)
                    view.ScrollToVerticalOffset(Math.Max(0,view.VerticalOffset+y-12));
            }
        }
    }
    ActionButton clearSets=null!,reloadSets=null!;
    UIElement MakeStorage()
    {
        var sc=Stack();
        var icons=Line();
        pageButtons[Section.Storage]=icons;
        clearSets=icons.Put(Btn("Очистить кеш",()=>_=RemoveSet(null),"remove").Pad(0,0,9));
        reloadSets=icons.Put(Icon("refresh","Обновить список",()=>_=LoadStorage()));
        var heading=Cols(0,-1);
        var glyph=heading.Put(Box("storage","Accent","Tint",48,24).Pad(0,0,17));
        heading.Put(Stack(storageTitle,storageNote.Pad(0,4)),1);
        var summary=sc.Put(Card(heading,21));
        summary.SizeChanged+=(_,e)=>{
            bool compact=e.NewSize.Width<530;
            glyph.Show(!compact);
            summary.Padding=new Thickness(compact?13:21);
            storageTitle.FontSize=compact?16:19;
            storageNote.FontSize=compact?12.8:13.5;
            storageNote.LineHeight=compact?18:20;
            setsPanel.Margin=new Thickness(0,compact?9:15,0,12);
        };
        storageLookup.Put(Search("Модель, версия ОС или сборка",out storageInput,_=>FilterStorage()));
        storageInput.MaxLength=160;
        storageInput.Hint("Поиск по устройству, версии и сборке. Также можно найти неполные копии или папки после ремонта.");
        storageLookup.Put(storageMatches.Pad(13,0,1),1);
        sc.Put(storageLookup.Pad(0,13).Show(false));
        sc.Put(storageMissing.Pad(3,14).Show(false));
        sc.Put(setsPanel.Pad(0,15,0,12));
        return Scroll(sc);
    }
    void SetStorageAccess()
    {
        reloadSets.IsEnabled=ready&&!busy;
        clearSets.IsEnabled=ready&&!busy&&!StorageFiltered&&sets.Any(s=>s.HasPackages);
        foreach(var b in statefulStorage)b.IsEnabled=ready&&!busy;
    }
    // A successful listing is local to this page. Keep genuine failures
    // visible until resolved, and never replace a newer operation's status.
    (long Revision,string Previous,string Tone,bool Failed)? inventoryNotice;
    void LeaveStorage()
    {
        if(inventoryNotice is not {Failed:false} notice)return;
        inventoryNotice=null;
        if(strip.Revision==notice.Revision)strip.Idle(notice.Previous,notice.Tone);
    }
    async Task LoadStorage(bool quiet=false)
    {
        if(!ready||busy||closing)return;
        storageDeferred=false;
        string prior=strip.FullMessage,tone=strip.Tone;
        if(inventoryNotice is {} previous&&previous.Revision==strip.Revision)
            (prior,tone)=(previous.Previous,previous.Tone);
        inventoryNotice=null;
        var list=await Run<DiskSet[]>("inventory","Читаем хранилище",quiet:quiet);
        if(closing)return;
        if(list==null)
        {
            // Stale storage entries must not offer actions after a failed read.
            storageUnavailable=true;
            sets=[];
            RenderStorage();SetStorageAccess();
            if(strip.Tone=="Danger"&&lastError!="")
                inventoryNotice=(strip.Revision,prior,tone,true);
            return;
        }
        storageUnavailable=false;
        sets=StorageOrder(list);
        RenderStorage();SetStorageAccess();
        if(quiet||current!=Section.Storage)strip.Idle(prior,tone);
        else
        {
            strip.Idle("Список файлов обновлён","Good");
            inventoryNotice=(strip.Revision,prior,tone,false);
        }
    }
    DiskSet[] StorageOrder(IEnumerable<DiskSet> list)
    {
        return list.OrderByDescending(row=>row.Target.Same(connected?.Target))
            .ThenByDescending(row=>RevisionOrder(row.Target))
            .ThenBy(row=>row.Product,StringComparer.Ordinal)
            .ToArray();
    }
    void RenderStorage()
    {
        setsPanel.Children.Clear();statefulStorage.Clear();storageRows.Clear();
        storageMissing.Show(false);if(storageUnavailable||sets.Length==0)storageLookup.Show(false);
        if(storageUnavailable)
        {
            storageTitle.Text="Не удалось обновить хранилище";
            storageNote.Text="Список не прочитан. Проверьте доступ к папке Data и нажмите «Обновить список». До новой проверки очистка недоступна.";
            return;
        }
        if(sets.Length==0)
        {
            storageInput.Clear();
            storageTitle.Text="Сохранённых пакетов пока нет";
            storageNote.Text=LocalOnly?"Откройте встроенный справочник. Для скачивания пакетов запустите программу без --offline.":"Здесь появятся пакеты, скачанные из каталога Apple. Встроенные профили хранятся отдельно.";
            var go=setsPanel.Put(LocalOnly?Btn("Гид по профилям",()=>Navigate(Section.Library),"book","Primary"):
                Btn("Перейти к загрузкам",()=>Navigate(Section.Downloads),"download","Primary"));
            go.HorizontalAlignment=HorizontalAlignment.Left;return;
        }
        int files=sets.Sum(s=>s.Count),partial=sets.Sum(s=>s.Incomplete);
        int outside=sets.Sum(s=>s.Outside);
        bool anyIndex=sets.Any(s=>s.Total>0&&s.HasPackages);
        bool noIndex=sets.Any(s=>s.HasPackages&&s.Total is null or 0);
        string size=sets.All(s=>s.Bytes.HasValue)?"   ·   "+SizeString(sets.Sum(s=>s.Bytes!.Value)):"";
        bool onlyBackups=sets.All(s=>!s.HasPackages);
        storageTitle.Text=onlyBackups?"Сохранённые папки":
            (files>0?$"{files} {Files(files)} на диске":$"Неполные копии ({partial})")+size;
        var hints=new List<string>();
        if(onlyBackups)hints.Add("Скачанных пакетов нет. После ремонта остались прежние папки. Программа не использует и не очищает их.");
        else
        {
            if(partial>0&&files>0)hints.Add(size.Length>0?$"Неполные копии ({partial}) учтены только в объёме.":$"Отдельно показаны неполные копии ({partial}).");
            if(files==0)hints.Add("Полностью скачанных пакетов нет.");
            if(outside>0)hints.Add($"Из числа сохранённых пакетов вне каталога — {outside}.");
            if(anyIndex)hints.Add("Нажмите «Профили», чтобы проверить подписи и выбрать копии для удаления.");
            if(noIndex)hints.Add("Для сборок без каталога откройте «Загрузки» и выберите нужную версию ОС.");
            hints.Add("Встроенные профили и ZIP не учитываются.");
        }
        storageNote.Text=string.Join(" ",hints);
        foreach(var s in sets)
        {
            var g=Cols(0,-1,0);
            g.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            g.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var image=PhoneImage(s.Product);
            if(image!=null)
            {
                var phone=new Image{Source=image,Width=40,Height=73,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(phone,BitmapScalingMode.HighQuality);
                g.Put(phone.Pad(0,0,16));
            }
            var details=g.Put(Stack(),1);
            details.VerticalAlignment=VerticalAlignment.Center;
            string name=ModelName(s.Product,models);
            string release=SystemTitle(s.Target);
            string scope=$"{name} · {release}";
            details.Put(Text(name+"   ·   "+release,16,"Ink",true,true));
            string count=!s.HasPackages?"":s.Count==0&&s.Incomplete>0?$"Неполных копий — {s.Incomplete}":
                s.Matched is {} m?$"{m} из {s.Total} по каталогу":s.Count+" "+Files(s.Count);
            string amount=s.Bytes is {} b?SizeString(b):"Размер недоступен";
            var measure=details.Put(Text(count+"   ·   "+amount,13.4,"Secondary",false,true).Pad(0,4)).Show(s.HasPackages);
            if(s.Bytes.HasValue)measure.Hint($"{s.Bytes.Value:N0} байт с описаниями пакетов");
            if(s.HasPackages&&(s.Incomplete>0||s.Outside>0||s.Total is null or 0))
            {
                var facts=new List<string>();
                if(s.Total is null or 0)facts.Add("Локальный каталог недоступен");
                if(s.Outside>0)facts.Add($"Вне каталога — {s.Outside}");
                if(s.Incomplete>0&&s.Count>0)facts.Add($"Неполных копий — {s.Incomplete}");
                if(facts.Count>0)details.Put(Body(string.Join("   ·   ",facts),13,s.Incomplete>0?"Warning":"Muted").Pad(0,4));
            }
            if(s.Preserved>0)
                details.Put(Body($"Сохранено при ремонте · {s.Preserved} {FolderWord(s.Preserved)}. Имена начинаются с «.previous-». Эти копии в объём кеша не входят.",13,"Secondary").Pad(0,6));
            if(s.Total>0&&s.HasPackages)
            {
                var track=Card(null,0,"Field",3,null);track.Height=5;track.ClipToBounds=true;
                var loaded=Card(null,0,s.Incomplete>0?"Warning":"Action",3,null);
                loaded.RenderTransform=new ScaleTransform(Math.Clamp((double)(s.Matched??0)/s.Total.Value,0,1),1);
                track.Child=loaded;
                var container=details.Put(Cols(-1,0).Pad(0,11,18));container.Put(track);
                // Cap the column to keep the bar under the count, not in
                // the middle of the card when more space is available.
                container.ColumnDefinitions[0].MaxWidth=348; // leave room for rounding on fractional displays
                track.NameAs($"{scope} · в каталоге найдено {s.Matched} из {s.Total} пакетов");
            }
            var actions=g.Put(Line(),2);
            actions.HorizontalAlignment=HorizontalAlignment.Right;
            actions.VerticalAlignment=VerticalAlignment.Center;
            void Fit(double width)
            {
                var narrow=width<612;
                Grid.SetColumn(actions,narrow?0:2);Grid.SetColumnSpan(actions,narrow?3:1);
                Grid.SetRow(actions,narrow?1:0);
                actions.Margin=new Thickness(narrow?0:14,narrow?10:0,0,0);
            }
            Fit(ActualWidth-385);g.SizeChanged+=(_,e)=>Fit(e.NewSize.Width);
            if(s.Preserved>0)
                statefulStorage.Add(actions.Put(Btn("Папка",()=>ShowStorageLocation(s),"folder")
                    .NameAs($"Папка · {scope}").Hint($"Открыть в Проводнике · {scope}").Pad(0,0,8)));
            if(s.Total>0&&s.HasPackages)
            {
                var open=actions.Put(Btn("Профили",()=>{
                    if(InStorageView(s))_=OpenStoredProfiles(s.Target);
                },"package"))
                    .NameAs($"Профили · {scope}")
                    .Hint($"Проверить подписи и открыть скачанные профили в «Загрузках» · {scope}");
                statefulStorage.Add(open);
            }
            if(s.HasPackages)
            {
                var delete=actions.Put(Icon("remove",$"Удалить скачанные копии с ПК · {scope}",()=>_=RemoveSet(s)).Pad(8));
                delete.Ink("Danger");delete.VerticalAlignment=VerticalAlignment.Center;statefulStorage.Add(delete);
            }
            var row=setsPanel.Put(Card(g,19).Pad(0,0,0,11));
            var index=string.Join(' ',ProfileRow.Normalize(name),release,s.Product,s.Hardware,s.Build,
                s.Incomplete>0?"неполные копии":"",
                s.Preserved>0?"после ремонта сохранённые папки":"",
                s.Outside>0?"вне каталога":"",s.Total is null or 0?"без каталога":"");
            storageRows.Add((s,row,string.Join(' ',index.Split(' ').Select(ProfileRow.Normalize))));
            row.SizeChanged+=(_,e)=>{
                bool compact=e.NewSize.Width<530;
                row.Padding=new Thickness(compact?13:19);
                if(g.Children[0] is Image picture)
                {
                    picture.Width=compact?32:40;
                    picture.Height=compact?53:73;
                    picture.Margin=new Thickness(0,0,compact?11:16,0);
                }
            };
        }
        FilterStorage();
    }
    static string FolderWord(int count)=>count%100 is >=11 and <=14?"папок":(count%10) switch
        {1=>"папка",2 or 3 or 4=>"папки",_=>"папок"};

    static string? StoragePath(DiskSet set)
    {
        static bool Match(string? text,string pattern)=>text is {Length:>0 and <=32}&&
            System.Text.RegularExpressions.Regex.IsMatch(text,pattern);
        if(!Match(set.Product,@"\Ai(?:Phone|Pad)[0-9]{1,3},[0-9]{1,3}\z")||
           !Match(set.Build,@"\A[0-9]+[A-Z][0-9]+[a-z]?\z")||
           !Match(set.Hardware,@"\A[a-zA-Z][0-9]+[a-zA-Z]*\z"))return null;
        string board=set.Hardware.ToLowerInvariant();
        if(board.EndsWith("ap",StringComparison.Ordinal))board=board[..^2];
        return System.IO.Path.Combine(AdapterFiles.LocalRoot,"cdn",set.Product,set.Build,board);
    }

    void ShowStorageLocation(DiskSet set)
    {
        if(!InStorageView(set)||set.Preserved<1||StoragePath(set) is not {} path)return;
        try
        {
            AdapterFiles.RequireLocal(path,true);
            if(!System.IO.Directory.Exists(path))throw new System.IO.DirectoryNotFoundException();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true,Verb="open"});
        }
        catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Say("Папка сборки недоступна. Обновите список хранилища.","Warning");
        }
    }

    async Task OpenStoredProfiles(Firmware target)
    {
        if(busy||closing||!ready)return;
        UseTarget(target,true,picked:true);
        if(!target.Same(SelectedTarget)){Say("Модель или сборка недоступна. Обновите список выпусков.","Warning");return;}
        Navigate(Section.Downloads);
        if(!await OpenCatalog(true))return;
        if(closing||current!=Section.Downloads||!HasIndex||!target.Same(downloads.Model.Target))return;
        downloads.QueryBox.Clear();
        downloads.Filter(downloads.Model.Saved==0&&downloads.Model.Errors>0?ProfileFilter.Problems:ProfileFilter.Cached);
    }
    // Keep the outcome of the requested action separate from any follow-up
    // read. An operation can succeed while the refreshed view is unavailable.
    async Task FinishRemoval(string status,string message,bool refresh,string? catalogIssue=null,
        Func<DiskSet,bool>? clearedScope=null)
    {
        if(closing)return;
        var tone=status switch{"verified"=>"Good","cancelled"=>"Muted",_=>"Warning"};
        if(!string.IsNullOrWhiteSpace(catalogIssue))
        {
            message+=" Не удалось полностью проверить открытый каталог.\n"+catalogIssue;
            tone="Warning";
        }
        if(!refresh){Say(message,tone);return;}
        if(!ready||busy)
        {
            Say("Обновите список файлов, чтобы проверить результат.\n"+message,"Warning");
            return;
        }
        await LoadStorage(true);
        if(closing)return;
        if(!storageUnavailable)
        {
            // A second copy can finish a transfer immediately after our lock
            // was released. Only the selected directory was meant to be empty.
            if(clearedScope!=null&&(status is "verified" or "unchanged")&&
                sets.Any(s=>s.HasPackages&&clearedScope(s)))
            {
                RememberProblem(SupportReport.Issue("delete",null,"mismatch"));
                Say("В кеше по-прежнему есть файлы. Обновите список и проверьте выбранные сборки."+
                    (string.IsNullOrWhiteSpace(catalogIssue)?"":"\n"+catalogIssue),"Warning");
                inventoryNotice=(strip.Revision,"Список файлов обновлён","Muted",true);
                return;
            }
            Say(message,tone);
            return;
        }
        if(inventoryNotice is not {Failed:true} failed||failed.Revision!=strip.Revision)return;
        string problem=strip.FullMessage;
        // The first line is always visible, even when the status bar is narrow.
        strip.Idle("Не удалось обновить список файлов. "+message+"\n"+problem,"Warning");
        inventoryNotice=(strip.Revision,message,tone,true);
    }

    string? storageConfirmation;
    DiskSet? pendingDiskSet;
    bool MatchesDiskDecision(Notification msg)=>
        !storageUnavailable&&storageConfirmation==msg.KindName&&
        (pendingDiskSet is {} item?
            msg.KindName=="DELETE_CACHE"&&msg.CacheTarget==item.Target&&InStorageView(item):
            msg.KindName=="CLEAR"&&msg.CacheTarget==null&&!StorageFiltered&&sets.Any(s=>s.HasPackages));
    async Task RemoveSet(DiskSet? choice)
    {
        if(busy||!ready||closing||storageConfirmation!=null||storageUnavailable||
            (choice==null?StorageFiltered:!InStorageView(choice))||
            !sets.Any(x=>x.HasPackages&&(choice==null||ReferenceEquals(x,choice))))return;
        storageConfirmation=choice==null?"CLEAR":"DELETE_CACHE";
        pendingDiskSet=choice;
        DeviceResult? result;
        try{result=await Run<DeviceResult>("delete","Очистка кеша",new{all=choice==null,target=choice?.Target});}
        finally{pendingDiskSet=null;storageConfirmation=null;}
        if(result==null||closing)return;
        if(result.Status is "verified" or "changed" or "unchanged")
        {
            InvalidateCacheNotice(choice?.Target);
            bool reread=HasIndex&&downloads.Model.Target is {} open&&(choice==null||
                choice.Product==open.Product&&choice.Build==open.Build&&
                string.Equals(choice.Hardware,open.Hardware,StringComparison.OrdinalIgnoreCase));
            if(reread)
            {
                downloads.ClearCatalog();
                ChangedFirmware();
            }
            if(Connected&&result.Status!="unchanged")
            {
                Disconnect("Нужно обновить","После удаления пакетов обновите сведения об устройстве.");
                lastUsb="";
            }
            string? problem=null;
            if(reread&&!closing)
            {
                bool loaded=await OpenCatalog(true,true);
                if(!loaded||strip.Tone is "Danger" or "Warning")
                    problem=string.IsNullOrWhiteSpace(strip.FullMessage)?"Обновите список в «Загрузках».":strip.FullMessage;
            }
            await FinishRemoval(result.Status,result.Message,true,problem,
                s=>choice==null||string.Equals(StoragePath(s),StoragePath(choice),StringComparison.OrdinalIgnoreCase));
            return;
        }
        await FinishRemoval(result.Status,result.Message,false);
    }
}
