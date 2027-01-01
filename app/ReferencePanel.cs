using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CarrierPrism.Transfer;
using System.Globalization;

namespace CarrierPrism;
public sealed partial class MainWindow
{
    readonly ReferenceStore store;
    Sample[] catalogs=Library.Book.Snapshots;
    Saved saved=new("",null,false);
    Candidate? pending;
    int transferRevision;
    bool readingPack,writingPack,loadingSaved;
    Fault? transferIssue;
    bool failedLoad,choosingFile;
    bool usingExamples;
    internal Preview? CurrentReference=>usingExamples?null:saved.Active;
    internal bool ReferenceBusy=>readingPack||writingPack;
    internal Preview? PendingReference=>pending?.Info;

    void Switch(Saved state,Sample[] available)
    {
        saved=state;catalogs=available;usingExamples=false;
        pending=null;guide=new ProfileCursor();
        failedLoad=false;transferIssue=null;
    }
    void ExitTransfer()
    {
        // Leaving the preview cancels a picker, never the load of the active set.
        if(writingPack||loadingSaved)return;
        if(page==4){StopFeed();transferRevision++;choosingFile=readingPack=false;pending=null;transferIssue=null;}
    }
    async Task Work(Func<Candidate?> load,bool committing=false,bool loading=false)
    {
        if(ReferenceBusy||closed)return;
        loadingSaved=loading;
        if(committing)writingPack=true;else readingPack=true;
        var id=++transferRevision;
        transferIssue=null;pending=null;
        ClearFeed();
        if(page==4)Build();
        try
        {
            if(committing||loading)
            {
                var ready=await Task.Run(()=>{
                    var state=loading?store.Load():store.Apply(load()??throw new InvalidDataException());
                    return (state,rows:ReferenceReview.Samples(state.Active));
                });
                if(closed||transferRevision!=id)return;
                Switch(ready.state,ready.rows);
                if(committing)page=0;
            }
            else
            {
                var candidate=await Task.Run(load);
                if(!closed&&id==transferRevision&&page==4)pending=candidate;
            }
        }
        catch(Exception ex)when(ex is not OutOfMemoryException)
        {
            if(!closed&&id==transferRevision)
            {
                if(loading)failedLoad=true;
                transferIssue=ex is Rejected r?r.Reason:Fault.Path;
            }
        }
        finally
        {
            if(!closed&&id==transferRevision)
            {
                readingPack=writingPack=loadingSaved=false;
                Build();
            }
        }
    }
    internal Task ReloadReference()=>Work(()=>null,loading:true);
    internal Task OpenReference(string path)
    {
        string token=saved.Token;
        return Work(()=>store.PreviewFile(path,token));
    }
    internal Task OpenPrevious()
    {
        string token=saved.Token;
        return Work(()=>store.Previous(token));
    }
    internal Task ApplyReference()
    {
        var request=pending;
        return request==null?Task.CompletedTask:Work(()=>request,committing:true);
    }
    internal static string? SingleFile(IReadOnlyList<IStorageFile> files)
    {
        try
        {
            if(files.Count==0)return null;
            if(files.Count!=1||!files[0].Path.IsFile||files[0].Path.IsUnc||
               files[0].TryGetLocalPath() is not string path)throw new Rejected(Fault.Path);
            return ReferencePack.Local(path);
        }
        finally{foreach(var file in files)file.Dispose();}
    }
    async Task PickReference()
    {
        if(ReferenceBusy||closed)return;
        ClearFeed();
        var id=++transferRevision;pending=null;transferIssue=null;readingPack=choosingFile=true;Build();
        string? path=null;
        try
        {
            if(!StorageProvider.CanOpen)throw new NotSupportedException();
            path=SingleFile(await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{
                Title=T("Открыть справочник Cross","Open Cross reference"),AllowMultiple=false,
                FileTypeFilter=[new FilePickerFileType("CarrierPrism Cross"){Patterns=["*.cprx","*.CPRX"]}]}));
        }
        catch(Exception ex)when(ex is not OutOfMemoryException)
        {if(!closed&&id==transferRevision)transferIssue=Fault.Path;}
        if(closed||id!=transferRevision||page!=4)return;
        choosingFile=readingPack=false;
        if(path!=null)await OpenReference(path);else Build();
    }
    string SourceBadge()=>failedLoad&&CurrentReference==null?T("Не удалось открыть сохранённые данные · встроенные примеры","Saved set unavailable · built-in examples"):
        CurrentReference==null?T("Встроенные примеры","Built-in examples"):
        (failedLoad?T("Не удалось перечитать · прошлый набор","Reload failed · previous local set"):T("Локальный файл","Local file"))+
        (CurrentReference.LocalRows==0?T(" · строки сверены · автор не подтверждён"," · rows matched · author unverified"):
            T(" · есть несверенные строки · автор не подтверждён"," · unverified rows and author"));
    Control ReferencePage()
    {
        Button Command(string ru,string english,Action action,bool primary=false)
        {
            var b=ActionButton(T(ru,english),action,primary);
            b.IsEnabled=!ReferenceBusy;return b;
        }
        string Sources(int total,int kit)=>T($"Прошивка  {total-kit:N0}   ·   Комплект  {kit:N0}",
            $"Firmware  {total-kit:N0}   ·   Bundled  {kit:N0}");
        Control Details(Preview? p,bool comparing=false)
        {
            if(p==null)
            {
                var samples=Library.Book.Snapshots;
                var count=samples.Sum(s=>s.Files.Length);
                var kit=samples.Sum(s=>s.Files.Count(f=>f.Bundled));
                return Stack(6,Text(T($"Встроенные примеры   ·   каталогов {samples.Length}   ·   записей {count:N0}",
                              $"Built-in examples   ·   {samples.Length} catalogs   ·   {count:N0} entries"),14,Muted),
                              Text(Sources(count,kit),14,Ink,true));
            }
            var d=p.Document;
            var date=DateTime.ParseExact(d.CreatedUtc,"yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
            var sets=d.Data.Snapshots;
            var kitCount=sets.Sum(s=>s.Files.Count(f=>f.Bundled));
            var rows=Stack(7,Text(d.Source+"   ·   "+date.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)+" UTC",15,Ink,true),
                Text(T($"Каталогов {sets.Length}   ·   Профилей {p.Count:N0}   ·   {p.Length:N0} байт",
                    $"{sets.Length} catalogs   ·   {p.Count:N0} profiles   ·   {p.Length:N0} bytes"),14,Muted),
                Text(Sources(p.Count,kitCount),14,Ink,true),
                Text(T("Формат CPRX 1 совместим. SHA-256 совпадает. Источник и дата указаны в файле. Авторство не подтверждено.",
                    "Compatible CPRX 1 format. SHA-256 matches. Source and date are self-reported. Authorship is unverified."),14,Muted),
                Text(p.LocalRows==0?T("Все строки совпадают с проверенными образцами.","All rows match reference examples."):
                    T($"Совпадают с образцами {p.Count-p.LocalRows} из {p.Count}. Остальные проверены только по структуре и словарю.",
                      $"{p.Count-p.LocalRows} of {p.Count} match reference examples. Remaining rows passed only structure and vocabulary checks."),14,Accent,true),
                Text("SHA-256   "+p.Sha256,12,Muted));
            foreach(var catalog in sets)
            {
                var title=Library.ModelName(catalog.Title,en)+"   ·   "+catalog.Target.Hardware;
                var parts=Sources(catalog.Files.Length,catalog.Files.Count(f=>f.Bundled));
                var label=Row("*,Auto",Text(title,14,Ink,true),Text(parts,13,Muted));
                label.Margin=new(0,5,0,2);
                rows.Children.Add(label);
                if(!comparing)continue;
                string Name(Entry x)=>x.Name+" "+x.Version+(x.Bundled?T(" (из комплекта)"," (bundled)"):"");
                if(catalog.Files.Length<=4)rows.Children.Add(Text(string.Join("   ·   ",catalog.Files.Select(Name)),13,Muted));
                else
                {
                    var toggle=new Expander{Header=T("Показать профили","Show profiles"),Padding=new(4),
                        HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch};
                    Avalonia.Automation.AutomationProperties.SetName(toggle,T("Профили · ","Profiles · ")+title);
                    toggle.PropertyChanged+=(_,eventArgs)=>{
                        if(eventArgs.Property!=Expander.IsExpandedProperty)return;
                        if(!toggle.IsExpanded){toggle.Content=null;return;}
                        var items=Choices(T("Состав каталога","Catalog contents"));
                        items.MaxHeight=148;
                        items.ItemsSource=catalog.Files.Select(Name).ToArray();
                        toggle.Content=items;
                    };
                    rows.Children.Add(toggle);
                }
            }
            return rows;
        }
        var body=Stack(13,Row("*,Auto",Text(T("Перенос справочника","Reference transfer"),22,Ink,true),
           Command("К профилям","Back to profiles",()=>Navigate(0,en,dark))));
        if(pending==null)
            body.Children.Add(Text(T("Открой файл .cprx из CarrierPrism для Windows или проверь обновления на GitHub. Локальный файл доступен без интернета. Подключать устройство не нужно.",
                "Open a .cprx file from CarrierPrism for Windows or check GitHub for updates. Local files work offline. No device is needed."),15,Muted));
        if(ReferenceBusy&&feedJob==null)
            body.Children.Add(Text(writingPack?T("Сохраняю…","Saving…"):choosingFile?T("Выбери файл в открывшемся окне…","Choose a file in the open dialog…"):T("Проверяю…","Checking…"),15,Accent));
        if(transferIssue!=null||failedLoad)
        {
            string reason=transferIssue switch{
                Fault.Unsupported=>T("Файл несовместим или больше 24 МиБ.","Incompatible file or larger than 24 MiB."),
                Fault.Stale or Fault.Busy=>T("Набор изменён или занят. Прочитайте его заново.","Set changed or busy. Reload it."),
                Fault.Changed or Fault.Corrupt=>T("Нарушена целостность файла или его структура.","File integrity or structure check failed."),
                Fault.UnknownRow=>T("Есть незнакомые значения или расхождение с образцом.","Unknown values or mismatch with a reference example."),
                _=>T("Не удалось открыть или сохранить локальный файл.","Could not open or save the local file.")};
            body.Children.Add(Box(Text(reason+" "+T("Сохранённый набор не заменён.","The saved set was not replaced."),15,Ink,true),14,Tint));
        }
        if(pending is {} item)
        {
            if(pendingAsset is {} receipt)
                body.Children.Add(Box(Text(T($"Справочник {receipt.Version} из выпуска GitHub. Размер и SHA-256 совпали. Это проверка содержимого для просмотра.",
                    $"Guide {receipt.Version} from the GitHub release. Size and SHA-256 matched. These are reference data only."),14,Accent,true),13,Tint));
            body.Children.Add(Box(Stack(12,Text(item.Returning?T("Перед возвратом","Review previous set"):T("Перед импортом","Review import"),18,Ink,true),
                Details(item.Info,true))));
            // Keep the decision visible and reachable even after the last row in a full catalog.
            var oldCount=saved.Active?.Count??Library.Book.Snapshots.Sum(s=>s.Files.Length);
            var newCount=item.Info?.Count??Library.Book.Snapshots.Sum(s=>s.Files.Length);
            var summary=T($"Записей в наборе   {oldCount:N0}  →  {newCount:N0}",$"Example entries   {oldCount:N0}  →  {newCount:N0}");
            var note=item.Info?.LocalRows is >0?T("Часть строк без подтверждения. Только для просмотра.","Some rows are unverified. For viewing only."):
                T("Меняются только примеры. Архив и устройство останутся без изменений.","Only examples change. The archive and device are unaffected.");
            var bar=Box(Row("*,Auto",Stack(4,Text(summary,15,Ink,true),Text(note,13,Muted)),
                Line(10,Command("Отмена","Cancel",()=>{pending=null;ClearFeed();Build();}),
                Command("Применить набор","Apply set",()=>_=ApplyReference(),true))),13);
            bar.Margin=new(0,10,0,0);
            return Column("*,Auto",Scroll(body),bar);
        }
        else
        {
            var actions=Line(10,Command("Выбрать файл…","Choose file…",()=>_=PickReference(),true));
            if(saved.HasBackup)actions.Children.Add(Command("Предыдущий набор…","Previous set…",()=>_=OpenPrevious()));
            actions.Children.Add(Command("Перечитать","Reload",()=>_=ReloadReference()));
            body.Children.Add(actions);
            if(saved.Active!=null)
                body.Children.Add(Command("Встроенные примеры…","Built-in examples…",()=>{ClearFeed();pending=new(null,null,saved.Token,true);Build();}));
        }
        if(pending==null&&(feedJob!=null||!ReferenceBusy))body.Children.Add(FeedPanel());
        body.Children.Add(Box(Stack(9,Text(failedLoad?T("Последний доступный набор","Last available set"):T("Сейчас сохранено","Saved set"),17,Ink,true),Details(saved.Active))));
        return Scroll(body);
    }
}
