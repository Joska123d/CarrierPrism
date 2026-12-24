using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    DiskSet[] sets=[];
    readonly StackPanel setsPanel=Stack();
    readonly TextBlock storageTitle=Text("Файлы на компьютере",19,"Ink",true,true);
    readonly TextBlock storageNote=Body("Здесь видны файлы на диске. Откройте сборку, чтобы проверить пакеты и их подписи.");
    readonly List<ActionButton> statefulStorage=[];
    ActionButton clearSets=null!,reloadSets=null!;
    UIElement MakeStorage()
    {
        var sc=Stack();
        var icons=Line();
        pageButtons[Section.Storage]=icons;
        clearSets=icons.Put(Btn("Очистить кеш",()=>_=RemoveSet(null),"remove").Pad(0,0,9));
        reloadSets=icons.Put(Icon("refresh","Обновить список",()=>_=LoadStorage()));
        var heading=Cols(0,-1);
        heading.Put(Box("storage","Accent","Tint",48,24).Pad(0,0,17));
        heading.Put(Stack(storageTitle,storageNote.Pad(0,4)),1);
        sc.Put(Card(heading,21));
        sc.Put(setsPanel.Pad(0,15,0,12));
        return Scroll(sc);
    }
    void SetStorageAccess()
    {
        reloadSets.IsEnabled=ready&&!busy;
        clearSets.IsEnabled=ready&&!busy&&sets.Any(s=>s.HasPackages);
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
            if(strip.Tone=="Danger"&&lastError!="")
                inventoryNotice=(strip.Revision,prior,tone,true);
            return;
        }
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
        setsPanel.Children.Clear();statefulStorage.Clear();
        if(sets.Length==0)
        {
            storageTitle.Text="Сохранённых пакетов пока нет";
            storageNote.Text=LocalOnly?"Откройте встроенный справочник. Для скачивания пакетов запустите программу без --offline.":"Здесь появятся пакеты, скачанные из каталога Apple. Встроенные профили хранятся отдельно.";
            var go=setsPanel.Put(LocalOnly?Btn("Гид по профилям",()=>Navigate(Section.Library),"book","Primary"):
                Btn("Перейти к загрузкам",()=>Navigate(Section.Downloads),"download","Primary"));
            go.HorizontalAlignment=HorizontalAlignment.Left;return;
        }
        int files=sets.Sum(s=>s.Count),partial=sets.Sum(s=>s.Incomplete);
        string size=sets.All(s=>s.Bytes.HasValue)?"   ·   "+SizeString(sets.Sum(s=>s.Bytes!.Value)):"";
        bool onlyBackups=sets.All(s=>!s.HasPackages);
        storageTitle.Text=onlyBackups?"Сохранённые папки":$"{files} {Files(files)} на диске"+size;
        storageNote.Text=onlyBackups?"Скачанных пакетов нет. После ремонта остались прежние папки. Программа не использует и не очищает их.":
            (partial>0?$"Отдельно показаны неполные копии ({partial}). ":"")+
            "Нажмите «Профили», чтобы проверить файлы и выбрать копии для удаления. Встроенные профили и ZIP не учитываются.";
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
            details.Put(Text(name+"   ·   "+SystemTitle(s.Target),16,"Ink",true,true));
            string count=s.Matched is {} m?$"{m} из {s.Total} по каталогу":s.Count+" "+Files(s.Count);
            string amount=s.Bytes is {} b?SizeString(b):"Размер недоступен";
            var measure=details.Put(Text(count+"   ·   "+amount,13.4,"Secondary",false,true).Pad(0,4)).Show(s.HasPackages);
            if(s.Bytes.HasValue)measure.Hint($"{s.Bytes.Value:N0} байт с описаниями пакетов");
            if(s.HasPackages&&(s.Incomplete>0||s.Outside>0||s.Total is null))
                details.Put(Body(s.Note,13,s.Incomplete>0?"Warning":"Muted").Pad(0,4));
            if(s.Preserved>0)
                details.Put(Body($"Сохранено при ремонте · {s.Preserved} {FolderWord(s.Preserved)}. Имена начинаются с «.previous-». Эти копии в объём кеша не входят.",13,"Secondary").Pad(0,6));
            if(s.Total>0&&s.HasPackages)
            {
                var track=Card(null,0,"Field",3,null);track.Height=5;track.MaxWidth=350;track.ClipToBounds=true;
                var loaded=Card(null,0,s.Incomplete>0?"Warning":"Action",3,null);
                loaded.RenderTransform=new ScaleTransform(Math.Clamp((double)(s.Matched??0)/s.Total.Value,0,1),1);
                track.Child=loaded;
                var container=details.Put(Cols(-1,0).Pad(0,11,18));container.Put(track);
                track.HorizontalAlignment=HorizontalAlignment.Stretch;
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
                    .Hint("Открыть папку сборки в Проводнике").Pad(0,0,8)));
            if(s.Total>0&&s.HasPackages)
            {
                var open=actions.Put(Btn("Профили",()=>_=OpenStoredProfiles(s.Target),"package"))
                    .Hint("Проверить подписи и открыть скачанные профили в «Загрузках»");
                statefulStorage.Add(open);
            }
            if(s.HasPackages)
            {
                var delete=actions.Put(Icon("remove","Удалить все скачанные профили этой сборки",()=>_=RemoveSet(s)).Pad(8));
                delete.Ink("Danger");delete.VerticalAlignment=VerticalAlignment.Center;statefulStorage.Add(delete);
            }
            setsPanel.Put(Card(g,19).Pad(0,0,0,11));
        }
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
        if(!sets.Contains(set)||set.Preserved<1||StoragePath(set) is not {} path)return;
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
    string? storageConfirmation;
    async Task RemoveSet(DiskSet? choice)
    {
        if(busy||!ready||closing||storageConfirmation!=null)return;
        storageConfirmation=choice==null?"CLEAR":"DELETE_CACHE";
        DeviceResult? result;
        try{result=await Run<DeviceResult>("delete","Очистка кеша",new{all=choice==null,target=choice?.Target});}
        finally{storageConfirmation=null;}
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
            if(reread&&!closing)await OpenCatalog(true,true);
            if(!closing)await LoadStorage(true);
        }
        Say(result.Message,result.Status switch{"verified"=>"Good","cancelled"=>"Muted",_=>"Warning"});
    }
}
