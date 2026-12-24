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
        if(result.Status=="cancelled"){Say(result.Message,"Muted");return;}
        if(!MatchesRemoval(target,request.Items,result))
        {
            Say("Не удалось сверить результат удаления. Нажмите «Проверить кеш».","Warning");
            return;
        }
        if(result.Items.Length>0)InvalidateCacheNotice(target);
        foreach(var view in ForFirmware(target))
            view.Sync(()=>view.Model.Apply(result.Items));
        MarkerUpdate();SetDownloadAccess();BookRefresh(target);
        if(current==Section.Storage)await LoadStorage(true);
        Say(result.Message,result.Status=="verified"?"Good":"Warning");
    }

    internal static bool MatchesRemoval(Firmware target,PackageData[] selected,ProfileRemovalResult result)
    {
        if(!target.Same(result.Target)||result.Status is not ("verified" or "changed")||
           selected.Length==0||result.Items==null)return false;
        var expected=new Dictionary<string,PackageData>(StringComparer.Ordinal);
        foreach(var item in selected)
            if(item is not {State:"saved",Source:"apple"}||!expected.TryAdd(item.Key,item))return false;
        foreach(var item in result.Items)
            if(item is not {Source:"apple",State:"cloud" or "error",Original:false}||
               !expected.Remove(item.Key,out var prior)||prior.Name!=item.Name||prior.Version!=item.Version||
               result.Status=="verified"&&item.State!="cloud")return false;
        return result.Status!="verified"||expected.Count==0;
    }

    void RemovalReview(StackPanel content,Notification msg,Removal request)
    {
        content.Put(Body(msg.Summary,14,"Secondary").Pad(0,0,0,12));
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
