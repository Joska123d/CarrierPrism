using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    ActionButton allModels=null!;
    BookSource? archiveSelection;
    const string ArchiveTitle="Все модели";

    void FitArchiveButton(double w)
    {
        bool expanded=w>=828;
        if(expanded)SetButton(allModels,ArchiveTitle,"device");
        else if(allModels.Content is not Vector)allModels.Content=Glyph("device",17);
        allModels.NameAs(ArchiveTitle);
        bookSource.Width=Math.Clamp(w-(ActualWidth<610?139:309)-(expanded?137:50),160,348);
    }

    const string BeforeDownload="Параметры без загрузки";

    // Enter an explicitly labelled reference, never give a live row a
    // comparison status, a download marker or new eligibility.
    void SelectArchive(GuideSet set,bool historical,string? id=null)
    {
        if(closing||id!=null&&set.Selected(id)==null)return;
        if(historical)archiveSelection=new(set,null,"Архив · "+set.Title,Archive:true);
        if(current!=Section.Library)Navigate(Section.Library);
        if(current!=Section.Library)return;
        BookSources();
        var source=bookSource.Items.OfType<BookSource>().FirstOrDefault(s=>s.Pane==null&&!s.Snapshot&&s.Set==set);
        if(source==null)return;
        bookSource.SelectedItem=source;
        if(id==null)
        {
            if(!bookPackages||bookKits)BookTab(true);
            return;
        }
        bookReturn="";
        BookFile(id,false);
    }

    bool OffersReference(Firmware target,string id)=>Handbook.Reference(target) is {} source
        ?source.Selected(id) is {Values.Length:31,Bundled:false} exact&&exact.Id==id
        :Handbook.OsLibrary?.For(target)!=null;

    bool CanReadArchived(CatalogPane pane,ProfileRow row)=>
        row.Missing&&!row.CanCompare&&pane.Model.Target is {} reading&&OffersReference(reading,GuideFile.Selection(row));

    void ReferenceButton(Panel panel,Firmware target,string id,Func<bool> active,bool inSheet)
    {
        if(!OffersReference(target,id))return;
        var hint=Body("",12.8,"Secondary").Show(false);
        var button=BookAction(panel,BeforeDownload,null,"book");
        button.Hint("Открыть справочную копию для этой модели и сборки. Пакет не будет скачан или добавлен в план.");
        panel.Put(hint.Pad(0,6));
        button.Click+=async (_,_)=>{
            if(!button.IsEnabled||!active()||closing||writing)return;
            button.IsEnabled=false;
            void Note(string message)
            {
                hint.Text=message;
                hint.Show(true);
                if(!inSheet)hint.MaxWidth=324;
            }
            Note("Сверяем название и версию со встроенным каталогом…");
            try
            {
                var known=Handbook.Reference(target);
                var model=models.FirstOrDefault(m=>m.Product==target.Product&&
                    string.Equals(m.Hardware,target.Hardware,StringComparison.OrdinalIgnoreCase));
                var set=known;
                if(known==null&&model!=null)
                {
                    set=await Task.Run(()=>
                    {
                        var archive=ProfileArchive.Open();
                        var item=archive.Pages.FirstOrDefault(p=>p.Fits(model)&&p.Target.Same(target));
                        return item==null?null:archive.Show(model,item);
                    });
                }
                if(!active()||closing||writing)return;
                if(set==null||!set.Target.Same(target)||set.Selected(id) is not {Values.Length:31,Bundled:false} match||match.Id!=id)
                {
                    Note("В справочнике нет точного совпадения имени и версии. Другой пакет не выбран.");
                    return;
                }
                if(inSheet)sheet.Hide();
                SelectArchive(set,known==null,id);
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException)
            {
                if(active()&&!closing)Note("Не удалось прочитать встроенный справочник. Выбор сохранён.");
            }
            finally
            {
                button.IsEnabled=true;
            }
        };
    }

    // The full archive is loaded on demand, off the UI thread. Opening a
    // comparison is a read operation and cannot replace a live source.
    void VersionButton(Panel panel,GuideFile file)
    {
        if(file.Bundled||file.Values.Length==0)return;
        var model=models.FirstOrDefault(m=>m.Product==BookSet.Target.Product&&
            StringComparer.OrdinalIgnoreCase.Equals(m.Hardware,BookSet.Target.Hardware));
        var target=BookSet.Target;
        var prefix=target.Product+"|"+target.Hardware.ToUpperInvariant()+"|";
        var known=BookHistory(file);
        if(model==null||Handbook.OsLibrary is not {} rules||
           !rules.Targets.Keys.Any(s=>s.StartsWith(prefix,StringComparison.Ordinal)&&
                !known.Any(k=>s==prefix+k.Source!.Set.Target.Build+"|"+k.Source.Set.Target.Version)))
        {
            if(known.Length>1)
                BookCommand(panel,"Сравнить выпуски",()=>BookCompareVersions(file),"calendar");
            return;
        }

        var origin=bookActive;
        var token=bookPage;
        var compare=BookAction(panel,"Сравнить выпуски",null,"calendar");
        compare.Hint("Сопоставить тот же пакет на этой модели по сборкам из открытых каталогов и архива.");
        bool Active()=>current==Section.Library&&bookPackages&&ReferenceEquals(origin,bookActive)&&!closing&&
            !writing&&!sheet.Active&&bookCanvas.IsVisible&&bookKey==file.Id&&ReferenceEquals(token,bookPage);
        compare.Click+=async (_,_)=>{
            if(!compare.IsEnabled||!Active())return;
            compare.IsEnabled=false;
            SetButton(compare,"Читаем архив…","calendar");
            try
            {
                var history=await Task.Run(()=>ProfileArchive.Open().Revisions(model,file.Name,target.Build));
                if(!Active())return;
                var all=BookHistory(file,history);
                if(all.Length>1)PresentHistory(all);
                else sheet.Explain("Сравнение выпусков","Для "+file.Caption+" на этой модели нет второго выпуска с прочитанным пакетом. Выбранная сборка сохранена.");
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException)
            {
                if(!Active())return;
                if(known.Length>1)
                {
                    Say("Архив не прочитан. Показаны доступные каталоги и примеры.","Warning");
                    BookCompareVersions(file);
                }
                else sheet.Explain("Сравнение выпусков","Не удалось прочитать встроенный архив. Текущий профиль остался открытым.");
            }
            finally
            {
                SetButton(compare,"Сравнить выпуски","calendar");
                compare.IsEnabled=true;
            }
        };
    }

    async Task OpenArchive()
    {
        if(current!=Section.Library||sheet.Active||bookActive==null)return;
        var panel=Stack();
        var status=panel.Put(Body("Читаем встроенные каталоги…",13.5,"Secondary"));
        var model=Picker("Модель устройства в архиве");
        var build=Picker("Выпуск в архиве");
        var descriptor=panel.Put(Stack().Show(false));
        descriptor.Put(Text("Устройство",13.5,"Ink",true).Pad(0,14));
        descriptor.Put(model.Pad(0,6));
        descriptor.Put(Text("Версия и сборка",13.5,"Ink",true).Pad(0,12));
        descriptor.Put(build.Pad(0,6));
        var details=descriptor.Put(Body("",13.5,"AccentInk").Pad(0,12));
        descriptor.Put(Body("Здесь можно изучить параметры и сравнить профили без подключения устройства. Выбор в «Загрузках» и план установки сохранятся.",13,"Secondary").Pad(0,8));
        var accept=Btn("Открыть в гиде",style:"Primary");
        accept.IsEnabled=false;
        sheet.ShowContent("Каталоги для всех моделей",panel,
            [Btn("Отмена",sheet.Dismiss),accept],"book",572);
        try
        {
            // The first read may decompress many shared rows. Selection events,
            // closing the dialog and navigation must stay on the UI thread.
            var book=await Task.Run(ProfileArchive.Open);
            if(!sheet.Owns(panel)||current!=Section.Library)return;
            var options=models.Where(m=>book.Pages.Any(p=>p.Fits(m))).ToArray();
            if(options.Length==0)throw new InvalidDataException();
            status.Text=$"Каталоги из прошивок Apple · {book.Pages.Length}. Доступны без интернета.";
            model.ItemsSource=options;
            var prior=BookSet.Target;
            void Update()
            {
                bool exact=model.SelectedItem is PhoneModel m&&build.SelectedItem is ArchivedPage p&&p.Fits(m);
                accept.IsEnabled=exact;
                details.Text=exact&&build.SelectedItem is ArchivedPage page?
                    $"Проверено профилей — {page.Ids.Length}. "+
                    (page.Product=="iPad13,2"&&page.Build=="22C5125e"?
                     "Ещё один пакет MySIM исключён, его подпись не подтверждена.":
                     page.Target.Tablet?"Только модели Wi-Fi + Cellular.":"Проверены файлы именно этой модели."):"";
            }
            void Pick()
            {
                if(model.SelectedItem is not PhoneModel m){build.ItemsSource=null;Update();return;}
                var versions=book.Editions(m);
                build.ItemsSource=versions;
                build.SelectedItem=versions.FirstOrDefault(p=>p.Target.Same(prior))??
                    versions.FirstOrDefault(p=>p.Release?.Channel is "stable" or "release" or "public")??versions.FirstOrDefault();
                Update();
            }
            model.SelectionChanged+=(_,_)=>Pick();
            build.SelectionChanged+=(_,_)=>Update();
            model.SelectedItem=options.FirstOrDefault(m=>prior.Product==m.Product)??options[0];
            descriptor.Show(true);
            accept.Click+=async (_,_)=>
            {
                if(!sheet.Owns(panel)||current!=Section.Library||model.SelectedItem is not PhoneModel target||
                   build.SelectedItem is not ArchivedPage page||!page.Fits(target)||!accept.IsEnabled)return;
                // Prefer the richer, independently checked example for the exact
                // same board and build. Never reuse a neighbouring device's set.
                var known=Handbook.Reference(page.Target);
                var message=status.Text;
                model.IsEnabled=build.IsEnabled=accept.IsEnabled=false;
                status.Text="Готовим параметры и историю профилей…";
                bool Here()=>sheet.Owns(panel)&&!closing&&current==Section.Library;
                try
                {
                    var set=known??await Task.Run(()=>book.Show(target,page));
                    if(!Here()||!ReferenceEquals(model.SelectedItem,target)||!ReferenceEquals(build.SelectedItem,page)||writing)return;
                    sheet.Dismiss();
                    SelectArchive(set,known==null);
                }
                catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException)
                {
                    message="Не удалось прочитать выпуск. Попробуйте другую сборку.";
                }
                finally
                {
                    if(Here())
                    {
                        model.IsEnabled=build.IsEnabled=true;
                        status.Text=message;
                        Update();
                    }
                }
            };
            model.Focus();
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException)
        {
            if(!sheet.Owns(panel))return;
            status.Text="Не удалось проверить встроенный архив. Уже открытый каталог сохранён. Распакуйте официальный ZIP программы в отдельную папку.";
            accept.IsEnabled=false;
        }
    }
}
