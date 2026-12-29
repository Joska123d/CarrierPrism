using System.Windows.Media;
using System.Text.RegularExpressions;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Both Apple and AppleDB publish a shared directory. One read supplies all
    // model pickers, even if the user switches models before the reply arrives.
    readonly Dictionary<string,IosChoice[]> releases=new(StringComparer.Ordinal);
    readonly Dictionary<string,IosChoice> pickedBuilds=new(StringComparer.Ordinal);
    readonly HashSet<Firmware> localIndexes=[];
    // A background refresh can merge tomorrow's build for every model before
    // its Releases tab opens. Preserve that event across both pickers.
    readonly HashSet<(string Model,string Build)> newlyFound=[];
    TimeSpan nextVersionCheck;
    CancellationTokenSource? versionRequest;
    IAdapter? versionWorker;
    bool automaticVersions,pendingChoices,readingFeed;
    string versionHint="";
    bool ListingVersions=>versionRequest!=null||readingFeed;

    void LoadInitialVersions(Dictionary<string,IosChoice[]>? cached)
    {
        // A new portable copy has never downloaded an index. Ship only public
        // menu text, never URLs, claims of availability or device state.
        releases.Clear();
        localIndexes.Clear();
        recentCatalogs.Clear();
        StoreVersionLists(BuiltInReleases.All,false);
        if(cached!=null)StoreVersionLists(cached,!LockedOffline,withIndexes:true);
        if(LockedOffline)
            foreach(var key in releases.Keys.ToArray())
                if(cached==null||!cached.TryGetValue(key,out var rows)||rows.Length==0||!ValidChoices(rows))
                    releases.Remove(key);
    }

    static readonly Dictionary<string,int> HistorySizes=BuiltInReleases.All
        .ToDictionary(pair=>pair.Key,pair=>pair.Value.Length);

    void StoreVersionLists(Dictionary<string,IosChoice[]> lists,bool retain,bool validated=false,
                            string[]? incomplete=null,bool withIndexes=false)
    {
        if(withIndexes)localIndexes.Clear();
        foreach(var model in models)
        {
            if(!lists.TryGetValue(model.Product,out var rows)||!validated&&!ValidChoices(rows)||rows.Length==0)continue;
            // Separate metadata from the file inventory before merging older
            // labels. A startup seed or a quick Apple reply is not a new scan.
            if(rows.Any(row=>row.InspectLocal))
            {
                if(withIndexes)foreach(var row in rows.Where(row=>row.InspectLocal))
                    localIndexes.Add(new(model.Product,model.Hardware,row.Version,row.Build));
                rows=rows.Select(row=>row.Description()).ToArray();
            }
            // A partial local index has only the numeric version. Do not lose a
            // known beta or RC name when this cache is the only source left.
            IEnumerable<IosChoice> choices=rows;
            if(releases.TryGetValue(model.Product,out var saved)&&rows.Any(x=>x.Channel=="local"))
                choices=rows.Select(x=>x.Channel!="local"?x:
                    saved.FirstOrDefault(s=>s.Channel!="local"&&s.Version==x.Version&&s.Build==x.Build)??x);
            if((retain||incomplete?.Contains(model.Product)==true)&&saved!=null)
            {
                var ids=rows.Select(v=>(v.Version,v.Build)).ToHashSet();
                if(saved.Any(v=>!ids.Contains((v.Version,v.Build))))
                {
                    // A partial offline source can know just the installed build.
                    // Prefer described releases to a bare local build number.
                    choices=choices.Where(v=>v.Channel!="local").Concat(saved).Concat(rows.Where(v=>v.Channel=="local"))
                        .DistinctBy(v=>v.Build,StringComparer.Ordinal)
                        .OrderByDescending(v=>Version.TryParse(v.Version,out var parsed)?parsed:null)
                        .ThenByDescending(v=>ChannelOrder(v.Channel))
                        .ThenByDescending(v=>v.Released,StringComparer.Ordinal);
                }
            }
            releases[model.Product]=choices.DistinctBy(v=>v.Build,StringComparer.Ordinal).ToArray();
        }
    }

    static readonly Regex OsNumber=new(@"\A(?:1[89]|[2-9][0-9]|[1-9][0-9]{2})(?:\.[0-9]{1,3}){1,3}\z",RegexOptions.CultureInvariant);
    static readonly Regex OsBuild=new(@"\A[0-9]{1,3}[A-Z][0-9]{1,6}[a-z]?\z",RegexOptions.CultureInvariant);
    static readonly Regex SeedNumber=new(@"\A [1-9][0-9]{0,2}(?:\.[0-9]{1,3})?\z",RegexOptions.CultureInvariant);

    // Label is public display text, never an identity. Its suffix must agree
    // with the envelope, including when a channel has no published seed.
    static bool ValidTitle(IosChoice row)
    {
        if(row.Label is not {Length:>0 and <=96}||!row.Label.StartsWith(row.Version,StringComparison.Ordinal))
            return false;
        var suffix=row.Label.AsSpan(row.Version.Length);
        if(suffix.EndsWith(" · OTA",StringComparison.Ordinal))
        {
            if(row.Channel=="local")return false;
            suffix=suffix[..^6];
        }
        if(suffix.IsEmpty)return true;
        string? prefix=row.Channel switch{"beta"=>" beta","rc"=>" RC",_=>null};
        if(prefix==null||!suffix.StartsWith(prefix,StringComparison.Ordinal))return false;
        return suffix.Length==prefix.Length||SeedNumber.IsMatch(suffix[prefix.Length..]);
    }

    static bool ValidChoices(IosChoice[] rows)
    {
        if(rows is null)return false;
        var identities=new Dictionary<string,IosChoice>(rows.Length,StringComparer.Ordinal);
        foreach(var row in rows)
        {
            if(row is null||row.Version is null||!OsNumber.IsMatch(row.Version)||
               row.Build is null||!OsBuild.IsMatch(row.Build)||
               row.Channel is not ("beta" or "rc" or "stable" or "public" or "release" or "local")||
               !ValidTitle(row)||row.Released is null||row.Released!=""&&
               !DateOnly.TryParseExact(row.Released,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
                                    System.Globalization.DateTimeStyles.None,out _))return false;
            var id=row.Build;
            if(!identities.TryAdd(id,row)&&identities[id]!=row)return false;
        }
        return true;
    }
    sealed class VersionListException : Exception { }

    // Never use the lexical order of Apple build IDs to infer the age of a
    // release. e.g. a beta can compare greater than its release candidate.
    static int ChannelOrder(string? value)=>value switch
    {
        "stable" or "public" or "release"=>3, "rc"=>2, "beta"=>1, _=>0
    };

    IosChoice? DescriptionOf(Firmware target)
    {
        bool missing=string.IsNullOrWhiteSpace(target.Version)||target.Version=="—";
        bool Match(IosChoice row)=>row.Build==target.Build&&(missing||row.Version==target.Version);
        var live=releases.GetValueOrDefault(target.Product)?.FirstOrDefault(Match);
        if(live!=null&&live.Channel!="local")return live;
        return BuiltInReleases.All.GetValueOrDefault(target.Product)?.FirstOrDefault(Match)??live;
    }

    (Version? Number,int Channel,DateOnly Date) RevisionOrder(Firmware target)
    {
        var row=DescriptionOf(target);
        return (Version.TryParse(row?.Version??target.Version,out var parsed)?parsed:null,
            ChannelOrder(row?.Channel),DateOnly.TryParseExact(row?.Released,"yyyy-MM-dd",out var date)?date:default);
    }

    // A cached folder may have no index, but it always has a product/build
    // identity. Never borrow the channel from another model or a nearby OS.
    string SystemTitle(Firmware target,bool compact=false)
    {
        bool missing=string.IsNullOrWhiteSpace(target.Version)||target.Version=="—";
        var choice=DescriptionOf(target);
        var version=choice?.DisplayLabel??(missing?"· версия неизвестна":target.Version);
        var suffix=choice?.BuildSuffix??(string.IsNullOrEmpty(target.Build)?"":" ("+target.Build+")");
        return target.SystemName+" "+version+(compact?"":suffix);
    }

    string PickerText(IosChoice pick)=>pick.Describe((iphone.SelectedItem as PhoneModel)?.SystemName??"iOS")+
        (pick.ReleaseDay is {Length:>0} day?" · "+day:"");

    void RememberBuild()
    {
        if(iphone.SelectedItem is PhoneModel m&&ios.SelectedItem is IosChoice pick)
        {
            pickedBuilds[m.Product]=pick;
            ios.Hint(PickerText(pick)+"\n"+versionHint);
        }
    }

    void LoadReleaseChoices(Firmware? target)
    {
        var product=(iphone.SelectedItem as PhoneModel)?.Product??"";
        var list=releases.GetValueOrDefault(product)??[];
        var previous=pickedBuilds.GetValueOrDefault(product);
        // The current phone or a local package can refer to an unlisted build.
        // Keep the exact selection, including its RC/beta label when available.
        if(target!=null&&(previous==null||previous.Build!=target.Build||previous.Version!=target.Version))
            previous=new IosChoice(target.Version,target.Version,target.Build,"local");
        var selected=previous==null?null:list.FirstOrDefault(x=>x.Build==previous.Build&&x.Version==previous.Version);
        bool conflict=false;
        if(selected==null&&previous!=null)
        {
            // A refreshed directory can disagree with the phone or the exact
            // selection. Never silently change that target or list the same
            // build under two versions. Do not edit the shared history.
            selected=previous;
            conflict=list.Any(choice=>choice.Build==previous.Build);
            list=conflict?[previous,..list.Where(choice=>choice.Build!=previous.Build)]:[previous,..list];
        }
        // The user has never chosen a build for this model. Prefer a public
        // release with matching files, not a random newer RC or an empty index.
        // A stored package is still verified from disk after this selection.
        if(selected==null&&sets.Length!=0&&iphone.SelectedItem is PhoneModel device)
        {
            foreach(var set in sets)
            {
                if(set.Matched is not >0||!Fits(device,set.Target))continue;
                selected=list.FirstOrDefault(v=>v.Build==set.Build&&v.Version==set.Ios&&
                    v.Channel is "release" or "stable" or "public");
                if(selected!=null)break;
            }
        }
        selected??=list.FirstOrDefault(v=>v.Channel is "release" or "stable" or "public")??list.FirstOrDefault();
        loadingPickers=true;
        try
        {
            string system=(iphone.SelectedItem as PhoneModel)?.SystemName??"iOS";
            if(!Equals(ios.Tag,system))
            {
                ios.Tag=system;
                ios.ItemTemplate=(System.Windows.DataTemplate)FindResource(system+"Choice");
            }
            if(ios.ItemsSource is not IosChoice[] shown||!shown.SequenceEqual(list))ios.ItemsSource=list;
            if(ios.SelectedItem as IosChoice!=selected)ios.SelectedItem=selected;
            RememberBuild();
        }
        finally{loadingPickers=false;}
        var stable=list.Count(x=>x.Channel is "stable" or "public" or "release");
        int rc=list.Count(x=>x.Channel=="rc"),beta=list.Count(x=>x.Channel=="beta");
        var other=list.Length-stable-rc-beta;
        int n=list.Length;
        var units=n%100 is >=11 and <=14?"сборок":(n%10) switch{1=>"сборка",2 or 3 or 4=>"сборки",_=>"сборок"};
        versionCount.Text=conflict?"Сверьте ОС":n==0?"":$"{n} {units}";
        versionCount.Ink(conflict?"Warning":"Muted");
        versionHint=list.Length==0?"":$"Релизы — {stable}\nКандидаты в релиз (RC) — {rc}\nБета-версии — {beta}"+
            (other>0?$"\nДругие сборки на устройстве или в кеше — {other}":"");
        if(conflict)versionHint="В каталоге для этой сборки указана другая версия ОС. Сохранили ваш выбор. Сверьте его с устройством и обновите список.\n"+versionHint;
        ios.Hint(selected==null?"Список сборок":PickerText(selected)+"\n"+versionHint);
        versionCount.Hint(versionHint);versionLabel.Hint(versionHint);
        ShowVersionCount();
    }

    void ShowVersionCount()=>versionCount.Show(versionHeading.ActualWidth>=222&&ios.Items.Count>0);

    // A current Apple restore list is a menu hint only. The history,
    // comparison and any automatic download still await the final reply.
    bool OfferCurrent(Notification notice)
    {
        if(LocalOnly||notice is not {Type:"progress",Phase:"versions",StableBuilds:{Count:>0} table}||
           table.Count>models.Length)return false;
        var entries=new Dictionary<string,IosChoice[]>();
        foreach(var (product,row) in table)
        {
            if(row is not {Channel:"stable",Released:""}||row.Label!=row.Version||
               !ValidChoices([row])||!models.Any(x=>x.Product==product))return false;
            var saved=releases.GetValueOrDefault(product)??[];
            if(saved.Any(x=>x.Build==row.Build&&
               (x.Channel=="stable"||x.Version!=row.Version)))continue;
            entries[product]=[row];
        }
        if(entries.Count==0)return true;
        foreach(var (product,rows) in entries)newlyFound.Add((product,rows[0].Build));
        StoreVersionLists(entries,true,validated:true);
        pendingChoices=true;
        ApplyOfferedChoices();
        return true;
    }

    void OfferVersions(ReleaseFeed response)
    {
        var tables=response.VersionLists??new Dictionary<string,IosChoice[]>{{response.Product,response.Versions}};
        // The per-model list and the shared directory are one response. A
        // locally retained build may appear only in the latter. Never publish
        // an announcement based on two incompatible descriptions of a build.
        var supported=models.Select(m=>m.Product).ToHashSet(StringComparer.Ordinal);
        var partial=response.IncompleteModels??[];
        if(!response.SourcesConsistent||!supported.Contains(response.Product)||tables.Count>supported.Count||
           tables.Any(pair=>!supported.Contains(pair.Key)||!ValidChoices(pair.Value))||
           partial.Length>supported.Count||partial.Distinct(StringComparer.Ordinal).Count()!=partial.Length||
           partial.Any(id=>!supported.Contains(id))||!ValidChoices(response.Versions)||
           response.Latest is {} latest&&!response.Versions.Contains(latest))
            throw new VersionListException();
        if(response.Versions.Length>0&&(!tables.TryGetValue(response.Product,out var listed)||
           !listed.Select(row=>row.Description()).ToHashSet().IsSupersetOf(response.Versions.Select(row=>row.Description()))))
            throw new VersionListException();
        if(response.Archive!="offline"||response.Apple=="live")
        {
            foreach(var (product,rows) in tables)
            {
                var known=releases.GetValueOrDefault(product)?.Select(x=>x.Build).ToHashSet()??[];
                foreach(var row in rows)
                    if(!known.Contains(row.Build)&&row.Channel!="local")newlyFound.Add((product,row.Build));
            }
        }
        var target=SelectedTarget;
        bool alreadyListed=target!=null&&localIndexes.Contains(target);
        StoreVersionLists(tables,response.Unsaved||response.Archive=="offline",validated:true,incomplete:response.IncompleteModels,
            withIndexes:response.VersionLists!=null);
        if(!alreadyListed&&target!=null&&localIndexes.Contains(target)&&!target.Same(automaticCatalog)&&
           !busy&&current==Section.Downloads)QueueLocalInspection();
        if(!response.Unsaved&&response.Archive=="live"&&response.IncompleteModels is not {Length:>0})
            nextVersionCheck=Uptime+TimeSpan.FromHours(1);
        pendingChoices=true;
        ApplyOfferedChoices();
    }

    void ApplyOfferedChoices()
    {
        if(!pendingChoices||!ready||busy||closing||closed||ios.IsDropDownOpen||iphone.IsDropDownOpen)return;
        pendingChoices=false;
        if(Connected)PaintConnection();
        if(current==Section.Storage&&sets.Length!=0){sets=StorageOrder(sets);RenderStorage();}
        if(iphone.SelectedItem==null)return;
        // Always snapshot the selection at commit time, never at request time.
        var prior=SelectedTarget;
        LoadReleaseChoices(prior);
        if(prior==null){ChangedFirmware();QueueLocalInspection();}
        else SetVersionAccess();
    }

    string VersionButtonLabel=>versionRequest switch
    {
        {IsCancellationRequested:true}=>"Останавливаем обновление списка сборок…",
        not null=>"Остановить обновление списка сборок",
        _=>readingFeed?"Идёт проверка в разделе «Выпуски ОС»":"Обновить список сборок"
    };

    void ToggleVersionLookup()
    {
        if(versionRequest==null){_=Versions();return;}
        if(versionRequest.IsCancellationRequested)return;
        // Stop the separate file reader only. The cached choices, user
        // selection and any independent package operation remain intact.
        PauseDirectoryRefresh();
        CancelVersions();
        if(!busy&&!sheet.Active&&current==Section.Downloads)
            Say("Обновление списка остановлено. Можно выбрать сборку или повторить проверку.","Muted");
    }

    // Both pages read the same remote directory. Neither timer should
    // immediately reopen it after an explicit stop on the other page.
    // A user-initiated check or a new selection still takes precedence.
    void PauseDirectoryRefresh()
    {
        nextRelease=nextVersionCheck=Uptime+TimeSpan.FromHours(1);
    }

    void SetVersionAccess()
    {
        bool updating=ListingVersions;
        loadVersions.Show(!LocalOnly);
        bool canStop=versionRequest is {IsCancellationRequested:false};
        loadVersions.IsEnabled=!LocalOnly&&ready&&!busy&&!closing&&!closed&&
            (canStop||iphone.SelectedIndex>=0&&!updating);
        loadVersions.NameAs(VersionButtonLabel).Hint(VersionButtonLabel);
        if(loadVersions.Content is Vector icon)
        {
            Motion.Spin(icon,readingFeed&&versionRequest==null);
            Motion.IconChange(icon,versionRequest!=null?"close":"refresh",false);
        }
        iosPlaceholder.Text=updating?"Ищем версии…":"Список сборок";
    }

    void TryRefreshVersions(bool background=false)
    {
        if(LocalOnly||(!background&&current!=Section.Downloads)||!preferences.AutoCheck||Uptime<nextVersionCheck||
           !ready||closing||closed||waitingForClose||busy||checking!=null||versionRequest!=null||
           models.Length==0)return;
#if QA
        if(Environment.GetEnvironmentVariable("TEST_MODE") is not ("versionpicker" or "actualversions" or "actualclean" or "actualcleanweb" or "releaseflow" or "actualreleaseweb"))return;
#endif
        _=Versions(false);
    }

    void CancelVersions()
    {
        if(versionRequest is not {IsCancellationRequested:false} request)return;
        var client=versionWorker as AdapterClient;
        request.Cancel();
        if(client!=null)_=client.ShutdownAsync();
        if(!closing&&!closed)SetVersionAccess();
    }

    async Task Versions(bool manual=true)
    {
        if(LocalOnly||!ready||busy||closing||closed||ListingVersions)return;
        var model=iphone.SelectedItem as PhoneModel;
        // The metadata files cover every supported product. Preload without
        // implicitly choosing a phone or a firmware on a clean installation.
        if(!manual)model??=WatchModel??models.FirstOrDefault();
        if(model==null)
        {
            if(iphone.IsEnabled)iphone.IsDropDownOpen=true;
            return;
        }
        using var cts=new CancellationTokenSource();
        versionRequest=cts;automaticVersions=!manual;
        var worker=versionWorker=CreateFilesWorker();
        bool Live()=>!closing&&!closed&&!cts.IsCancellationRequested&&versionRequest==cts;
        void Notice(string message,bool warning)
        {
            if(!Live())return;
            if(manual&&current==Section.Downloads&&!busy&&!sheet.Active)Say(message,warning?"Warning":"Good");
            else if(manual||warning)Record(message,warning?"warn":"info");
        }
        SetVersionAccess();SetReleaseAccess();
        nextVersionCheck=Uptime+TimeSpan.FromMinutes(2);
        bool sharedDirectory=false,acceptEarly=true;
        try
        {
            var args=new{product=model.Product,force=true,allModels=true,earlyList=true,
                         historySizes=HistorySizes,preview=preferences.Preview,betas=preferences.Betas};
            var progress=new Progress<Notification>(note=>{
                if(Live()&&acceptEarly)OfferCurrent(note);
            });
            var response=await worker.Call<ReleaseFeed>("news",args,progress,cts.Token);
            acceptEarly=false;
            if(!Live())return;
            if(response.Product!=model.Product||!StringComparer.OrdinalIgnoreCase.Equals(model.Hardware,response.Hardware))
                throw new InvalidOperationException("Модель не совпадает.");
            OfferVersions(response);
            // If Releases opened during this exact refresh, both model-wide
            // files are already current. Compute its own baseline and catalog
            // from those files; a partial or offline result still needs a retry.
            bool incomplete=response.IncompleteModels is {Length:>0};
            sharedDirectory=response is {Apple:"live",Archive:"live"}&&!incomplete;
            if(response.Unsaved)Notice(response.Notice,true);
            else if(incomplete)
                Notice("Для части моделей получена неполная история. Прежние сборки остались в списке.",true);
            else if(response.Apple=="live"&&response.Archive!="live")
                Notice("Список Apple получен. История выпусков показана по сохранённым данным.",true);
            else if(response.Archive=="live"&&response.Apple!="live")
                Notice("История обновлена из AppleDB. Свежего ответа Apple для выбранной модели нет.",true);
            else if(response.Archive!="live")
                Notice("Показаны сохранённые сборки. В этом запросе новых данных из сети нет.",true);
            else if(!string.IsNullOrWhiteSpace(response.Warning))
                Notice(response.Warning,true);
            else if(manual)
                Notice("Список сборок обновлён для всех доступных моделей.",false);
        }
        catch(Exception ex)
        {
            if(Live())
            {
                if(manual)RememberProblem(SupportReport.Failure("versions",new(model.Product,"","",""),ex));
                Notice("Список сборок не обновлён. "+ExplainError(ex),true);
            }
        }
        finally
        {
            acceptEarly=false;
            if(worker is AdapterClient client)await client.DisposeAsync();
            if(versionRequest==cts)
            {
                versionRequest=null;versionWorker=null;automaticVersions=false;
                if(!closing&&!closed){SetVersionAccess();SetReleaseAccess();TryPendingRelease(sharedDirectory);}
            }
        }
    }
}
