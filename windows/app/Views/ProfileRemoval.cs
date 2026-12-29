using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    ActionButton eraseDownloaded=null!,showCatalog=null!;
    sealed record Removal(CatalogPane Pane,Firmware Target,PackageData[] Items)
    {
        public string[] Keys=>Items.Select(r=>r.Key).ToArray();
        public bool Current=>Target.Same(Pane.Model.Target)&&Items.Length>0&&
            Items.All(item=>Pane.Model.Row(item.Key) is {CanRemove:true} row&&ReferenceEquals(row.Data,item));
    }
    Removal? removal;

    static ActionButton RemovalButton(Action click)
    {
        var b=Btn("Удалить с ПК",click,"remove","SecondaryButton");
        b.Ink("Danger");b.Paint(Control.BackgroundProperty,"DangerTint");
        b.Paint(ActionButton.HotBrushProperty,"Hover");
        return b;
    }

    // The download queue retains its own check marks even while viewing local copies.
    bool ShowRemovalActions(int downloadCount,bool can)
    {
        bool cached=HasIndex&&downloads.SelectingCached;
        // The empty state already offers a way back to the full catalog.
        // Keep the space while filtering. Collapsing the row would also
        // move the catalog's scrollbar under the pointer.
        actionRow.Visibility=!cached||downloads.Model.View.Count>0?Visibility.Visible:Visibility.Hidden;
        var selection=downloads.Model.RemovalSelection;
        var focus=downloads.Selected is {CanRemove:true} row?row:null;
        bool show=cached||HasIndex&&downloadCount==0&&focus!=null&&!CanQueue(downloads);
        showCatalog.Show(cached);
        getAll.Show(!cached&&!LocalOnly);
        eraseDownloaded.Show(show);
        getMarked.Show(!show&&!LocalOnly);
        if(LocalOnly){getAll.IsEnabled=false;getMarked.IsEnabled=false;}
        showCatalog.IsEnabled=cached&&downloads.Model.View.Count>0;
        if(!show)
        {
            eraseDownloaded.IsEnabled=false;
            return false;
        }
        int n=selection.Count;
        SetButton(showCatalog,compactTransfer?"Все":"Все профили","back");
        showCatalog.Hint("Вернуться ко всем профилям");
        if(cached)getAll.IsEnabled=false;
        getMarked.IsEnabled=false;
        seeMarks.Show(false);uncheck.Show(n>0);
        markSummary.Show(true);
        markSummary.Text=n>0?$"Выбрано для удаления · {n}":focus==null?"Скачанные профили":
            cached&&!compactTransfer?"Выберите строку или отметьте несколько профилей":focus.Caption;
        markSummary.Hint(markSummary.Text);
        string title=n>0?$"Удалить ({n})":"Удалить с ПК";
        SetButton(eraseDownloaded,title,"remove");
        // A stored package can simply be the first item of a fresh catalog.
        // Only emphasize deletion in the dedicated selection mode.
        eraseDownloaded.Paint(Control.BackgroundProperty,cached?"DangerTint":"Surface");
        eraseDownloaded.Paint(ActionButton.HotBrushProperty,cached?"Hover":"DangerTint");
        eraseDownloaded.IsEnabled=can&&(n>0||focus!=null);
        eraseDownloaded.Hint(n>0?$"Удалить отмеченные копии с ПК · {n}":
            focus!=null?"Удалить с ПК только "+focus.Caption+" · Del":"Выберите скачанный профиль");
        return true;
    }

    void RemoveDownloaded()
    {
        if(busy||!ready||closing||!HasIndex||sheet.Active||!eraseDownloaded.IsVisible||!eraseDownloaded.IsEnabled)return;
        if(downloads.CommitPendingSearch())
        {
            Say("Список обновился. Проверьте выбор перед удалением.","Muted");
            return;
        }
        var rows=downloads.Model.RemovalSelection;
        if(rows.Count==0&&downloads.Selected is {CanRemove:true} selected)rows.Add(selected);
        if(rows.Count>0)_=RemoveProfiles(downloads,rows);
    }

    async Task RemoveProfiles(CatalogPane pane,IReadOnlyList<ProfileRow> rows)
    {
        if(busy||!ready||closing||removal!=null||pane.Model.Target is not {} target||
           pane==downloads&&!HasIndex||rows.Count==0)return;
        var request=new Removal(pane,target,rows.Select(r=>r.Data).ToArray());
        var keys=request.Keys;
        if(!request.Current||keys.Distinct(StringComparer.Ordinal).Count()!=keys.Length)
        {Say("Список изменился. Выберите скачанные профили заново.","Warning");return;}
        ProfileRemovalResult? result;
        removal=request;
        try
        {
            result=await Run<ProfileRemovalResult>("delete_profiles","Проверяем выбранные копии",new{target,keys},reportTarget:target);
        }
        finally{removal=null;}
        if(closing||result==null)return;
        var panes=ForFirmware(target).ToArray();
        bool valid=request.Current&&MatchesRemoval(target,request.Items,result);
        if(valid)
        {
            // A partial removal is still an atomic update of both presentations.
            // Never change the first view before the second has accepted the rows.
            try{foreach(var view in panes)view.Model.ValidatePatch(result.Items);}
            catch(System.IO.InvalidDataException){valid=false;}
        }
        if(!valid)
        {
            InvalidateCacheNotice(target);
            RememberProblem(SupportReport.Issue("delete_profiles",target,"mismatch"));
            Say("Не удалось сверить результат удаления. Нажмите «Проверить кеш».","Warning");
            return;
        }
        if(result.Status=="cancelled"){Say(result.Message,"Muted");return;}
        if(result.Items.Length>0)InvalidateCacheNotice(target);
        foreach(var view in panes)
            view.Sync(()=>view.Model.Apply(result.Items));
        MarkerUpdate();SetDownloadAccess();BookRefresh(target);
        await FinishRemoval(result.Status,result.Message,current==Section.Storage);
    }

    internal static bool MatchesRemoval(Firmware target,PackageData[] selected,ProfileRemovalResult result)
    {
        if(!target.Same(result.Target)||result.Status is not ("verified" or "changed" or "cancelled")||
           string.IsNullOrWhiteSpace(result.Message)||selected.Length==0||result.Items==null||
           result.Items.Length>selected.Length)return false;
        var expected=new Dictionary<string,PackageData>(StringComparer.Ordinal);
        foreach(var item in selected)
            if(item is not {State:"saved",Source:"apple"}||!item.ValidEntry()||!expected.TryAdd(item.Key,item))return false;
        if(result.Status=="cancelled")return result.Items.Length==0;
        foreach(var item in result.Items)
            if(item is not {Source:"apple",State:"cloud" or "error",Original:false}||!item.ValidEntry()||
               !expected.Remove(item.Key,out var prior)||prior.Name!=item.Name||prior.Version!=item.Version||
               result.Status=="verified"&&item.State!="cloud")return false;
        return result.Status!="verified"||expected.Count==0;
    }

    void ShowLocalScope(StackPanel content,Notification msg)
    {
        string title=msg.CacheTarget is {} target?TargetName(target,models):"Все модели и версии ОС";
        var details=Stack();
        details.Put(Text(title,15,"Ink",true,true));
        string summary=msg.Summary.Trim();
        if(summary.StartsWith(title+"\n",StringComparison.Ordinal))summary=summary[(title.Length+1)..];
        foreach(string line in summary.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
            details.Put(Body(line,13.4,"Secondary").Pad(0,4));
        content.Put(Card(details,14,"Field",11,null).Pad(0,0,0,12));
        if(msg.Details.Trim()!=msg.Summary.Trim()&&msg.Details.Trim().Length!=0)
            content.Put(Body(msg.Details,13,"Muted").Pad(0,0,0,9));
    }

    void RemovalReview(StackPanel content,Removal request)
    {
        var list=Stack();
        foreach(var item in request.Items)
            list.Put(Fact(item.Name,item.Version));
        var scroll=Scroll(list);scroll.MaxHeight=204;
        content.Put(Card(scroll,12,"Field",10,null).Pad(0,0,0,12));
        if(request.Target.Same(profiles.Model.Target)&&request.Items.Any(i=>plan.ContainsValue(i.Key)))
            content.Put(BoxedInfo("Выбранные копии также исчезнут из плана установки. Остальные строки плана сохранятся.",
                                  "info","Warning","WarningTint").Pad(0,0,0,8));
    }
}
