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
        sets=StorageOrder(list);
        RenderStorage();SetStorageAccess();
        if(quiet)strip.Idle(prior,tone);
        else strip.Idle("Список файлов обновлён","Good");
    }
    DiskSet[] StorageOrder(IEnumerable<DiskSet> list)
    {
        IosChoice? Known(DiskSet item)=>releases.GetValueOrDefault(item.Product)?
            .FirstOrDefault(v=>v.Build==item.Build&&(item.Ios=="—"||item.Ios==v.Version));
        return list.Select(row=>(row,release:Known(row)))
            .OrderByDescending(x=>x.row.Target.Same(connected?.Target))
            .ThenByDescending(x=>Version.TryParse(x.release?.Version??x.row.Ios,out var n)?n:null)
            .ThenByDescending(x=>x.release?.Released,StringComparer.Ordinal)
            .ThenBy(x=>x.row.Product,StringComparer.Ordinal)
            .ThenBy(x=>x.row.Build,StringComparer.Ordinal)
            .Select(x=>x.row).ToArray();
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
        int files=sets.Sum(s=>s.Count),partial=sets.Sum(s=>s.Incomplete);
        string size=sets.All(s=>s.Bytes.HasValue)?"   ·   "+SizeString(sets.Sum(s=>s.Bytes!.Value)):"";
        storageTitle.Text=$"{files} {Files(files)} на диске"+size;
        storageNote.Text=(partial>0?$"Отдельно показаны неполные копии ({partial}). ":"")+
            "Размер включает файлы пакетов и их описания. Встроенные профили и ZIP не учитываются. Для сверки подписей нажмите «Проверить».";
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
            var measure=details.Put(Text(count+"   ·   "+amount,13.4,"Secondary",false,true).Pad(0,4));
            if(s.Bytes.HasValue)measure.Hint($"{s.Bytes.Value:N0} байт с описаниями пакетов");
            if(s.Incomplete>0||s.Outside>0||s.Total is null)
                details.Put(Body(s.Note,13,s.Incomplete>0?"Warning":"Muted").Pad(0,4));
            if(s.Total>0)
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
            if(s.Total>0)
            {
                var open=actions.Put(Btn("Проверить",()=>{
                    if(busy)return;
                    UseTarget(s.Target,true,picked:true);
                    Navigate(Section.Downloads);
                    _=OpenCatalog(true);
                },"verified")).Hint("Открыть в загрузках и проверить содержимое и подписи.");
                statefulStorage.Add(open);
            }
            var delete=actions.Put(Icon("remove","Удалить файлы этой сборки",()=>_=RemoveSet(s)).Pad(8));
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
