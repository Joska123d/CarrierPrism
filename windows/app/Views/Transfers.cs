using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void IndicateTransfer(ItemState[] items)
    {
        if(transferring is not {} target)return;
        foreach(var item in items)
        {
            if(item.State!="saved"||!reported.Add(item.Key))continue;
            foreach(var pane in ForFirmware(target))
                if(pane.Model.Row(item.Key) is {Busy:true} r)r.ReadBack=true;
            if(target.Same(downloads.Model.Target)&&downloads.Model.Row(item.Key)?.State=="cloud")freshCount++;
        }
        // While the operation is running keep the list view and its scroll anchor stable.
        // Never allow provisional readbacks in a phone plan.
        DisplayTotals();
    }
    IEnumerable<CatalogPane> ForFirmware(Firmware t)
    {
        if(t.Same(downloads.Model.Target))yield return downloads;
        if(t.Same(profiles.Model.Target))yield return profiles;
    }
    async Task ArchiveOriginals(Firmware target,IReadOnlyList<ProfileRow> choices)
    {
        if(choices.Count==0||closing||busy||!choices.All(NeedsZip)||!target.Same(SelectedTarget))return;
        var keys=choices.Select(x=>x.Key).ToArray();
        var body=Stack(Text(TargetName(target,models),16,"Ink",true,true));
        body.Put(Body($"Выбрано пакетов — {keys.Length}. Дважды получим их из прошивки Apple и побайтно сверим файлы.").Pad(0,10));
        body.Put(BoxedInfo("Проверить подпись пока не удалось. Архив останется в Data\\Originals отдельно от рабочего кеша. Повторить проверку и перенести подтверждённые профили в кеш можно через «Настройки → Проверить ZIP».","warning","Warning").Pad(0,12));
        if(!await sheet.Decide("Сохранить оригиналы отдельно?",body,"Сверить и сохранить ZIP",icon:"download"))return;
        if(!target.Same(SelectedTarget)||closing||busy||keys.Any(k=>downloads.Model.Row(k) is not {CanFetch:true} r||!NeedsZip(r)))return;
        var result=await Run<OriginalArchive>("originals","Сверяем оригиналы с прошивкой Apple",new{target,keys});
        if(closing||result==null)return;
        if(result.Count!=keys.Length)
        {
            Say("Число профилей в архиве не соответствует выбору.","Warning");return;
        }
        Say("Сверено с прошивкой Apple · "+result.Count+" · сохранено в Data\\Originals","Good");
        sheet.ShowContent("Сохранено в отдельный ZIP",Body(
            "Файлы совпали с повторно полученным оригиналом. Для повторной проверки подписи откройте «Настройки → Проверить ZIP».\n\nData\\Originals\\"+result.Filename),
            [Btn("Закрыть",sheet.Dismiss),Btn("Открыть Data",OpenData,"folder","Primary")],"folder");
    }

    async Task Fetch(CatalogPane origin,IReadOnlyList<ProfileRow> choices,bool all=false,bool queued=false,bool guided=false)
    {
        if(!ready||closing||origin.Model.Target is not {} target)return;
        if(busy)
        {
            if(!all&&!queued&&!sheet.Active)ChangeWaiting(origin,choices);
            return;
        }
        if(sheet.Active&&!queued)return;
        if(all&&origin!=downloads||!all&&choices.Count==0||all&&choices.Count!=0)return;
        if(choices.Any(r=>!r.CanFetch||origin.Model.Row(r.Key)!=r))return;
        if(all&&(!HasIndex||!target.Same(SelectedTarget)))return;
        if(origin==downloads&&(ArchiveOnly||unverifiable.Count>0&&HasIndex))
        {
            var chosen=all?origin.Model.Rows.Where(x=>x.CanFetch).ToList():choices;
            if(chosen.Any(NeedsZip))
            {
                if(all&&!ArchiveOnly)
                {
                    var eligible=chosen.Where(r=>!NeedsZip(r)).ToArray();
                    if(eligible.Length>0)await Fetch(origin,eligible);
                    return;
                }
                if(!chosen.All(NeedsZip))
                {
                    sheet.Explain("Разделите подборку","Некоторые подписи не подтверждены. Выберите эти профили отдельно для сохранения в ZIP. Остальные можно скачать в кеш.");
                    return;
                }
                await ArchiveOriginals(target,chosen);
                return;
            }
        }
        int n=all?origin.Model.Dynamic:choices.Count;
        if(n==0)return;
        // In the wizard one explicitly named row is visible independently of
        // the catalog's filters. Bulk/hidden selections still require review.
        int hidden=guided&&choices.Count==1&&!all&&origin==profiles&&current==Section.Wizard
            ?0:choices.Count(r=>!origin.Model.View.Contains(r));
        if(!queued&&(all||hidden>0||choices.Count>=15))
        {
            var review=Stack(Text(TargetName(target,models),16,"Ink",true,true));
            if(all)
            {
                review.Put(Body($"В прошивке {n} {Files(n)}. На компьютере уже проверено {origin.Model.Saved}. Программа запросит недостающие данные у Apple и перепроверит файлы.").Pad(0,10));
                review.Put(Body("Загрузка всех пакетов может занять много времени. Один пакет можно скачать кнопкой в его строке.").Pad(0,8));
            }
            else
            {
                review.Put(Body($"Отмечено {n}. Вне текущего фильтра — {hidden}.",14,hidden>0?"Warning":"Secondary").Pad(0,7));
                var list=Stack();
                foreach(var c in choices)list.Put(Text(c.Caption,13.3,"Secondary").Pad(4,3));
                var scroll=Scroll(list);scroll.MaxHeight=190;review.Put(scroll.Pad(0,10));
            }
            review.Put(BoxedInfo("Пакеты сохранятся на компьютере. Настройки устройства не изменятся.","devicepc").Pad(0,15));
            if(!await sheet.Decide(all?"Скачать все пакеты?":"Проверить выбор",review,all?"Скачать все":$"Скачать ({n})",icon:"download"))return;
            if(busy||closing||!target.Same(origin.Model.Target))return;
        }
        var keys=choices.Select(r=>r.Key).Distinct().ToArray();
        if(keys.Length!=choices.Count)return;
        var marked=all?origin.Model.Rows.Where(x=>x.CanFetch).Select(x=>x.Key).ToHashSet():keys.ToHashSet();
        void Mark(bool v)
        {
            foreach(var pane in ForFirmware(target))
                foreach(var key in marked)if(pane.Model.Row(key) is {} row)
                {
                    if(!v)row.ReadBack=false;
                    row.Busy=v;
                }
            downloads.Touch();
        }
        Mark(true);transferring=target;freshCount=0;reported.Clear();
        var label=!all&&n==1?"Скачиваем "+choices[0].Caption:$"Загружаем {n} {Files(n)}";
        DownloadResult? result=null;
        stopTransferRequested=false;
        try
        {
            result=await Run<DownloadResult>("download",label,new{target,mode=all?"all":"selection",keys});
        }
        finally
        {
            Mark(false);transferring=null;freshCount=0;reported.Clear();
            if(result?.Status!="verified"||closing||waitingForClose)ClearWaiting(target,!closing&&!waitingForClose);
            if(!closing){DisplayTotals();SelectedCount();}
        }
        if(closing||result==null)return;
        if(!target.Same(result.Target)||n!=result.Total||result.Saved!=result.Items.Length||
            result.Items.Any(d=>d.State!="saved"||!all&&!marked.Contains(d.Key)))
        {ClearWaiting(target,true);Say("Результат не совпал с запросом. Проверьте кеш выбранной сборки.","Danger");return;}
        foreach(var r in result.Items)issues.Remove(r.Key);
        foreach(var failed in result.Issues)issues[failed.Key]=failed;
        foreach(var pane in ForFirmware(target))
        {
            var errors=result.Issues.Select(f=>pane.Model.Row(f.Key))
                .OfType<ProfileRow>().Select(r=>r.Data with {State="error",Features=[],Original=false,PreviewFacts=false});
            pane.Sync(()=>pane.Model.Apply([..result.Items,..errors]));
        }
        foreach(var key in plan.Keys.ToArray())
            if(profiles.Model.Row(plan[key]) is not {Available:true})plan.Remove(key);
        MarkerUpdate();SetDownloadAccess();
        var note=result.Status switch
        {
            "verified" when !all&&n==1=>choices[0].Caption+(result.Fetched>0?" · скачан и проверен":" · уже на компьютере, проверка пройдена"),
            "verified"=>$"Проверено {result.Saved} из {n}   ·   Скачано {result.Fetched}   ·   Уже было {result.Existing}",
            _=>$"{result.Message}   ·   Проверено {result.Saved} из {n}   ·   Ошибок {result.Issues.Length}"
        };
        if(stopTransferRequested&&result.Status=="verified")note+="   ·   Очередь остановлена";
        Say(note,result.Status switch{"verified"=>"Good","cancelled"=>"Muted",_=>"Warning"});
        if(later.Count>0)
        {
            var next=TakeWaiting(target,origin,out var source);
            if(next.Length>0&&!waitingForClose)
            {
                await Fetch(source,next,queued:true);
                return;
            }
        }
        if(current==Section.Storage&&!waitingForClose)await LoadStorage(true);
        if(result.Issues.Length>0&&!sheet.Active)
            ShowTransferIssues(origin,result,keys,all);
    }

    static string FailureLabel(string kind)=>kind switch
    {
        "space"=>"Недостаточно места на диске",
        "path"=>"Слишком длинный путь",
        "access"=>"Нет доступа для записи",
        "redirect"=>"Перенаправление папки",
        "folder"=>"Папка недоступна",
        "disk"=>"Ошибка диска",
        "extract"=>"Извлечение профиля",
        "source"=>"Чтение прошивки Apple",
        "signature"=>"Проверка подписи Apple",
        "integrity"=>"Проверка целостности",
        "readback"=>"Повторная проверка файлов",
        _=>"Обработка профиля"
    };

    // Build a short public summary from the release catalog only. Never
    // include a raw exception, user path, SIM, phone label, USB ID or log.
    string DownloadSummary(CatalogPane origin,DownloadResult result)
    {
        var build=Environment.OSVersion.Version.Build;
        var appVersion=typeof(ShellWindow).Assembly.GetName().Version?.ToString(3);
        var lines=new List<string>{
            $"CarrierPrism {appVersion} · Windows {(build>=22000?11:10)} (сборка {build})",
            TargetName(result.Target,models),
            $"Проверено {result.Saved} из {result.Total} · Ошибок {result.Issues.Length}"};
        foreach(var problem in result.Issues.Take(5))
        {
            var row=origin.Model.Row(problem.Key);
            string name=row is {Data.Source:"apple"}
                &&System.Text.RegularExpressions.Regex.IsMatch(row.Name,@"\A[A-Za-z0-9_+.-]{1,100}\z")
                &&System.Text.RegularExpressions.Regex.IsMatch(row.Version,@"\A[0-9]{1,4}(\.[0-9]{1,4}){0,4}\z")
                ?row.Caption:"Пакет";
            lines.Add(name+" · "+FailureLabel(problem.Kind));
        }
        if(result.Issues.Length>5)lines.Add($"Ещё ошибок — {result.Issues.Length-5}");
        return string.Join(Environment.NewLine,lines);
    }

    void ShowTransferIssues(CatalogPane origin,DownloadResult result,string[] keys,bool all)
    {
        var target=result.Target;
        var report=Stack(Body(TargetName(target,models),14,"Secondary"));
        if(result.Total>1)
            report.Put(Body($"Проверено {result.Saved} из {result.Total}   ·   Ошибок — {result.Issues.Length}",13,"Secondary").Pad(0,4));
        foreach(var problem in result.Issues.Take(14))
        {
            report.Put(Text(problem.Title,14,"Ink",true,true).Pad(0,14));
            report.Put(Body(problem.Reason,13.5).Pad(0,4));
            Record(problem.Title+" · "+problem.Reason,"error");
        }
        if(result.Issues.Length>14)report.Put(Body("Остальные ошибки — в журнале.").Pad(0,12));
        // Only a shared interruption (e.g. disk full) leaves a resumable,
        // unprocessed tail. Never add other choices to a manual retry.
        bool interrupted=result.Status=="interrupted";
        var requested=interrupted
            ? all ? origin.Model.Rows.Select(r=>r.Key) : keys.AsEnumerable()
            : result.Issues.Select(f=>f.Key);
        var retry=requested.Distinct().Select(origin.Model.Row).OfType<ProfileRow>()
            .Where(r=>r.CanFetch).ToArray();
        if(interrupted&&retry.Length>1)
            report.Put(Body($"Осталось скачать {retry.Length} {Files(retry.Length)}. Проверенные пакеты повторно не скачиваются.",13,"Secondary").Pad(0,14));
        var summary=DownloadSummary(origin,result);
        var copy=Btn("Скопировать сводку",()=>CopyText(summary),"copy").Hint(summary);
        report.Put(Body("Сводку можно приложить к сообщению на 4PDA. В ней нет данных SIM, идентификаторов устройства и путей к файлам.",12.8,"Muted").Pad(0,15));
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss),copy};
        if(retry.Length>0)
        {
            var caption=retry.Length==1?"Повторить":(interrupted?"Продолжить":"Повторить")+$" ({retry.Length})";
            buttons.Add(Btn(caption,()=>{
                sheet.Hide();
                if(target.Same(origin.Model.Target))_=Fetch(origin,retry);
            },"refresh","Primary"));
        }
        string heading=result.Total==1?"Не удалось скачать пакет":interrupted?"Загрузка прервана":"Загрузка не завершена";
        sheet.ShowContent(heading,report,buttons,"warning",600);
    }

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
        clearSets.IsEnabled=ready&&!busy&&sets.Length>0;
        foreach(var b in statefulStorage)b.IsEnabled=ready&&!busy;
    }
    async Task LoadStorage(bool quiet=false)
    {
        if(!ready||busy||closing)return;
        storageDeferred=false;
        string prior=strip.Message;string tone=strip.Tone;
        var list=await Run<DiskSet[]>("inventory","Читаем хранилище",quiet:quiet);
        if(list==null||closing)return;
        sets=list.OrderByDescending(s=>s.Target.Same(connected?.Target)).ThenByDescending(s=>s.Build).ToArray();
        RenderStorage();SetStorageAccess();
        if(quiet)strip.Idle(prior,tone);
        else strip.Idle($"Сборки на компьютере   ·   {sets.Length}     Пакеты на диске   ·   {sets.Sum(s=>s.Count)}","Good");
    }
    void RenderStorage()
    {
        setsPanel.Children.Clear();statefulStorage.Clear();
        if(sets.Length==0)
        {
            storageTitle.Text="Сохранённых пакетов пока нет";
            storageNote.Text="Здесь появятся пакеты, скачанные из каталога Apple. Встроенные профили хранятся отдельно.";
            var go=setsPanel.Put(Btn("Перейти к загрузкам",()=>Navigate(Section.Downloads),"download","Primary"));
            go.HorizontalAlignment=HorizontalAlignment.Left;return;
        }
        int files=sets.Sum(s=>s.Count);
        storageTitle.Text=$"{files} {Files(files)} на диске";
        storageNote.Text="Показаны файлы без встроенных пакетов. Откройте сборку, чтобы проверить содержимое и подписи.";
        foreach(var s in sets)
        {
            var g=Cols(0,-1,0,0);
            var image=PhoneImage(s.Product);
            if(image!=null)
            {
                var phone=new Image{Source=image,Width=44,Height=78,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(phone,BitmapScalingMode.HighQuality);
                g.Put(phone.Pad(0,0,17));
            }
            var details=g.Put(Stack(),1);
            details.VerticalAlignment=VerticalAlignment.Center;
            string name=ModelName(s.Product,models);
            details.Put(Text(name+"   ·   "+SystemTitle(s.Target),16,"Ink",true,true));
            string count=s.Matched is {} m?$"{m} из {s.Total}":s.Count+" "+Files(s.Count);
            details.Put(Text(count+"   ·   "+s.Note,13,s.Total==s.Matched&&s.Total>0?"Good":"Muted",false,true).Pad(0,5));
            if(s.Total>0)
            {
                var line=Card(null,0,"Field",3,null);line.Height=5;line.MaxWidth=350;line.ClipToBounds=true;
                var loaded=Card(null,0,"Action",3,null);
                loaded.RenderTransform=new ScaleTransform((double)(s.Matched??0)/s.Total.Value,1);
                line.Child=loaded;
                var container=details.Put(Cols(-1,0).Pad(0,11,18));container.Put(line);line.HorizontalAlignment=HorizontalAlignment.Stretch;
            }
            if(s.Total>0)
            {
            var open=g.Put(Btn("Проверить",()=>{if(busy)return;UseTarget(s.Target,true,picked:true);Navigate(Section.Downloads);_=OpenCatalog(true);},"verified").Pad(14),2);
                open.VerticalAlignment=VerticalAlignment.Center;
                statefulStorage.Add(open);
            }
            var delete=g.Put(Icon("remove","Удалить файлы этой сборки",()=>_=RemoveSet(s)).Pad(8),3);
            delete.Ink("Danger");delete.VerticalAlignment=VerticalAlignment.Center;statefulStorage.Add(delete);
            setsPanel.Put(Card(g,19).Pad(0,0,0,11));
        }
    }
    async Task RemoveSet(DiskSet? choice)
    {
        if(busy||!ready||closing)return;
        var result=await Run<DeviceResult>("delete","Очистка кеша",new{all=choice==null,target=choice?.Target});
        if(result==null||closing)return;
        if(result.Status=="verified")
        {
            if(choice==null||choice.Target.Same(downloads.Model.Target))
            {
                downloads.Sync(downloads.Model.Clear,true);
                ChangedFirmware();
            }
            if(Connected)
            {
                Disconnect("Нужно обновить","После удаления пакетов обновите сведения об устройстве.");
                lastUsb="";
            }
            await LoadStorage(true);
        }
        Say(result.Message,result.Status switch{"verified"=>"Good","cancelled"=>"Muted",_=>"Warning"});
    }
}
