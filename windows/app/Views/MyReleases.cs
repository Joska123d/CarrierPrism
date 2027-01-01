using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    readonly StackPanel watchPane=Stack();
    ReleaseDiff? paintedFocus;
    bool watchOpen,watchAttention;
    ActionButton? watchFilter;
    string paintedNames="";
    bool paintedLanguage;
    static string RText(string ru,string en)=>Locale.Choose(ru,en);
    string[] FocusNames(Firmware target)=>FocusPool(target).Take(12).ToArray();
    string[] FocusPool(Firmware target)
    {
        IEnumerable<string> Names()
        {
            if(!filesOnly&&!trustPaused&&!adapterUncertain&&connected?.Target is {} phone&&target.Product==phone.Product&&
               StringComparer.OrdinalIgnoreCase.Equals(target.Hardware,phone.Hardware))
            {
                var ready=connected.Lines.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value)
                    .Where(line=>line?.Identified==true).ToArray();
                // Reading the line is sufficient for comparison. No permission to write is inferred.
                foreach(var line in ready)yield return line.Profile;
                foreach(var line in ready)yield return line.Native;
            }
            foreach(var name in favorites.Order(StringComparer.OrdinalIgnoreCase))yield return name;
        }
        return Names().Where(ReleaseFocus.Named).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    static string FileStatus(ReleaseSample s)=>s.State switch{
        "checked"=>RText("проверен на ПК","verified on this PC"),
        "missing"=>RText("нужно скачать","download needed"),
        "failed"=>RText("проверка не пройдена","verification failed"),
        "incomplete"=>RText("сведений недостаточно","not enough evidence"),
        "absent"=>RText("в каталоге нет","absent from catalog"),
        "multiple"=>RText("несколько вариантов","multiple variants"),
        "unknown"=>RText("версия неизвестна","unknown version"),
        _=>RText("нет каталога","no catalog")
    };
    static string ShortVerdict(ReleaseFocus f,bool tablet=false)
    {
        bool settings=f.ComparedFields(tablet,false).Length!=0;
        bool oneSide=f.ComparedFields(tablet,true).Length!=0;
        if(f.NumberChanged)
        {
            string v=f.Old.Version+" → "+f.New.Version;
            if(!f.Pair)return v+RText("   ·   Файлы сверены не полностью","   ·   Incomplete file check");
            if(settings)return v+RText("   ·   Изменились параметры","   ·   Settings changed");
            if(oneSide)return v+RText("   ·   Часть полей видна только в одном выпуске","   ·   Some fields appear in just one release");
            if(f.OnlyMetadata)return v+RText("   ·   Изменились только сведения о пакете или подписи","   ·   Only metadata or signatures changed");
            if(f.Sections is {Length:>0})return v+RText("   ·   Изменился carrier.plist","   ·   carrier.plist changed");
            return v+RText("   ·   Другая версия в каталоге","   ·   Catalog version changed");
        }
        if(!f.Pair)return f.Old.State switch{
            "absent" when f.New.Version!=null=>RText("Появился в каталоге","Added to catalog"),
            "noCatalog"=>RText("Нет предыдущего каталога","No earlier catalog"),
            _ when f.New.State=="absent"&&f.Old.Version!=null=>RText("Больше нет в каталоге","No longer listed"),
            _=>RText("Сравнение неполное","Partial comparison")
        };
        if(settings)return RText("Изменились параметры","Settings changed");
        if(oneSide)return RText("Часть полей видна только в одном выпуске","Some fields appear in just one release");
        if(f.Parts.Length==0)return RText("Версия и файлы совпали","Same version and files");
        if(f.OnlyMetadata)
            return RText("Изменились только сведения о пакете или подписи","Only package metadata or signatures changed");
        return RText("Файлы отличаются при той же версии","Files differ at the same version");
    }
    void RenderFocus(ReleaseDiff? pair,bool force=false)
    {
        var pool=pair==null?[]:FocusPool(pair.Target);
        var names=pool.Take(12).ToArray();
        var key=pool.Length+":"+string.Join("/",names);
        var lang=Locale.English;
        if(!force&&ReferenceEquals(pair,paintedFocus)&&paintedNames==key&&paintedLanguage==lang)return;
        if(!ReferenceEquals(pair,paintedFocus)){watchOpen=false;watchAttention=false;}
        paintedFocus=pair;paintedNames=key;paintedLanguage=lang;
        watchFilter=null;
        watchPane.Children.Clear();
        if(pair==null||names.Length==0||!ReleaseFocus.Valid(pair.Watch,pair.Compared))return;
        var list=pair.Watch??[];
        var rows=list.Where(p=>names.Contains(p.Name,StringComparer.OrdinalIgnoreCase)).OrderBy(x=>x.Rank).ToArray();
        if(rows.Length==0&&pair.Baseline==null)return;
        var unchanged=rows.Count(x=>x.Pair&&!x.Differs);
        var changed=rows.Count(x=>x.Differs);
        var pairs=rows.Count(x=>x.Pair);
        var missing=rows.Count(x=>x.New.CanLocate||x.Old.CanLocate);
        var top=Stack();
        var box=watchPane.Put(Card(top,13,"Tint",12,null).Pad(0,0,0,13));
        string title=RText("Мои профили","My profiles")+" · "+rows.Length;
        var toggle=top.Put(Btn(title,()=>{if(!ReferenceEquals(paintedFocus,pair)||!box.IsVisible)return;
            watchOpen=!watchOpen;RenderFocus(pair,true);
            if(watchPane.Children.Count>0&&watchPane.Children[0] is Border{Child:StackPanel s}&&s.Children.Count>0)
                (s.Children[0] as UIElement)?.Focus();},watchOpen?"close":"filter","Basic"));
        toggle.HorizontalAlignment=HorizontalAlignment.Left;
        toggle.Hint(watchOpen?RText("Скрыть подробности","Hide details"):RText("Показать только интересующие профили","Review watched profiles"));
        var summary=RText($"Различия — {changed}  ·  Совпадения — {unchanged}  ·  Файлы сверены у {pairs} из {rows.Length}.",
                         $"Changed — {changed}  ·  Matched — {unchanged}  ·  Files compared for {pairs} of {rows.Length}.");
        if(!pair.Compared)summary=RText("Для сравнения нужен каталог другой сборки.","You need a second catalog for comparison.");
        else if(pair.Baseline?.Same(pair.Target)==true)summary=RText("Выбрана одна и та же сборка.","The same build was selected twice.");
        if(rows.Length==0)summary=RText("Для текущего выбора ещё нет результата. Повторите проверку по двум каталогам на ПК.",
            "No results for the current selection. Recheck both catalogs on this PC.");
        else if(names.Length>rows.Length)summary+=" "+RText($"Без результата — {names.Length-rows.Length}.",$"No result for {names.Length-rows.Length}.");
        if(pool.Length>names.Length)summary+=" "+RText($"Вне первых 12 — {pool.Length-names.Length}.",$"Outside the first 12 — {pool.Length-names.Length}.");
        if(missing>0)summary+=" "+RText($"Требуют проверки в загрузках — {missing}.",$"To review in Downloads — {missing}.");
        top.Put(Body(summary,13.5,"Secondary").Pad(1,7,1,1));
        if(!watchOpen)return;
        top.Put(Body(RText("До 12 профилей с устройства этой модели и из избранного. Здесь показаны файлы на ПК на момент проверки. По ним нельзя подтвердить работу сети.",
            "Up to 12 profiles from the matching device model and your favorites. Files reflect the last check on this PC. They cannot confirm network service."),13,"Muted").Pad(1,5,1,6));
        if(pair.Baseline is {} baseline&&baseline.Build!=pair.Target.Build&&pair.Compared)
        {
            var recheck=top.Put(Btn(RText("Проверить файлы на ПК","Recheck local files"),()=>{
                if(ReferenceEquals(paintedFocus,pair)&&WatchModel is {} model&&!sheet.Active&&current==Section.Releases&&
                   box.IsVisible&&!busy&&!closing&&!waitingForClose&&checking==null)
                    _=ComparePair(model,baseline,pair.Target,true);
            },"refresh","Basic").Pad(0,3,0,8));
            recheck.HorizontalAlignment=HorizontalAlignment.Left;
            recheck.Hint(RText("Повторить сравнение по двум каталогам на ПК без обращения к сети.","Use only the two catalogs on this PC. This check does not access the network."));
        }
        if(names.Length>rows.Length)top.Put(Body(RText("Некоторые названия не найдены однозначно. Обновите сравнение или проверьте каталог вручную.",
            "Some names could not be matched. Refresh the comparison or check the catalog manually."),13,"Warning").Pad(1,0,1,6));
        if(unchanged>0&&rows.Length>1)
        {
            var line=top.Put(Cols(-1,0).Pad(0,0,0,6));
            var filter=line.Put(Btn(watchAttention?RText("Показать все","Show all"):RText("Скрыть совпадения","Hide matches"),()=>{
                if(!ReferenceEquals(paintedFocus,pair)||!box.IsVisible||sheet.Active||closing)return;
                watchAttention=!watchAttention;RenderFocus(pair,true);
                watchFilter?.Focus();
            },"filter","Basic"));
            watchFilter=filter;
            filter.Name="WatchReview";
            filter.HorizontalAlignment=HorizontalAlignment.Left;
            if(watchAttention&&unchanged==rows.Length)
                top.Put(Body(RText("Версии и проверенные файлы совпали.","Versions and verified files match."),13.5,"Secondary"));
        }
        else watchAttention=false;
        foreach(var item in rows.Where(row=>!watchAttention||row.NeedsReview))
        {
            var line=Cols(-1,0);
            var label=line.Put(Stack());
            label.Put(Text(item.Name,14,"Ink",true,true));
            label.Put(Body(ShortVerdict(item,pair.Target.Tablet),13.5,item.Pair?"Secondary":"Warning").Pad(0,3,7));
            line.Put(Glyph("chevron",14,"Muted"),1).VerticalAlignment=VerticalAlignment.Center;
            var button=top.Put(Btn(item.Name+" · "+ShortVerdict(item,pair.Target.Tablet),()=>{
                if(current==Section.Releases&&ReferenceEquals(paintedFocus,pair)&&line.IsVisible&&!sheet.Active&&
                    !closing&&!busy&&checking==null)ShowFocusDetails(pair,item);
            },style:"QuietButton").Pad(0,2));
            button.Content=line;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new Thickness(9,8,9,8);
        }
    }

    static string PropertyName(int i)=>RText(
        new[]{"VoWiFi без проверки услуги","VoLTE по умолчанию","SMS через IMS по Wi-Fi","SMS через IMS в LTE","Режим модема","APN интернета","VoWiFi в роуминге","5G по умолчанию","Выбор 5G","Приоритет звонков","Приоритет в роуминге"}[i],
        new[]{"VoWiFi without entitlement check","VoLTE by default","SMS over IMS on Wi-Fi","SMS over IMS on LTE","Hotspot","Internet APN","VoWiFi while roaming","5G by default","5G selection","Call preference","Roaming preference"}[i]);
    static string PropertyValue(int i)=>i switch{
        1=>RText("включено","on"),2=>RText("выключено","off"),3=>RText("можно править","editable"),
        4=>RText("задано профилем","fixed"),5=>RText("нет флага правки","edit flag missing"),
        6=>"Wi-Fi",7=>RText("сотовая сеть","cellular"),8=>"IMS",_=>RText("не определено","unknown")
    };
    static string SectionName(int i)=>RText(
        new[]{"точки доступа APN","APN при подключении","изменение APN","службы мобильного интернета","IMS","SMS","MMS","проверка услуг оператором","перенос учётной записи","пуш-уведомления","совместимые SIM","подключения Bluetooth","5G","передача данных в роуминге","голосовая почта","вызовы по Wi-Fi","радиосеть 5G","имя оператора","другие поля"}[i],
        new[]{"APNs","attach APN","APN editing","mobile data services","IMS","SMS","MMS","carrier entitlements","account transfer","push notifications","supported SIMs","Bluetooth connections","5G","data roaming","voicemail","Wi-Fi calling","5G radio","carrier name","other fields"}[i]);
    void ShowFocusDetails(ReleaseDiff pair,ReleaseFocus item)
    {
        var content=Stack();
        content.Put(Text(ShortVerdict(item,pair.Target.Tablet),17,"Ink",true,true).Pad(0,0,0,9));
        void Row(Firmware? os,ReleaseSample sample)
        {
            if(os==null)return;
            string label=SystemTitle(os)+"   ·   "+(sample.Version is {} v?v+"   ·   ":"")+FileStatus(sample);
            content.Put(Body(label,14,sample.Checked?"Secondary":"Warning").Pad(0,3));
            if(!sample.CanLocate)return;
            if(LocalOnly)
            {
                content.Put(Body(RText("Выйдите из автономного режима, когда захотите загрузить этот пакет.","Leave offline mode to download this package."),13,"Muted").Pad(0,4));return;
            }
            var open=content.Put(Btn(RText("Найти в загрузках","Find in Downloads"),()=>{
                if(!ReferenceEquals(pair,paintedFocus)||!sheet.Owns(content)||busy||closing||checking!=null||LocalOnly||
                    current!=Section.Releases||!FocusNames(pair.Target).Contains(item.Name,StringComparer.OrdinalIgnoreCase))return;
                sheet.Dismiss();_=ShowRelease(item.Name,os,sample.Version);
            },"folder","Basic").Pad(0,4,0,6));
            open.HorizontalAlignment=HorizontalAlignment.Left;
        }
        Row(pair.Baseline,item.Old);Row(pair.Target,item.New);
        if(item.Pair)
        {
            var a=item.Old.Evidence!;var b=item.New.Evidence!;
            bool tablet=pair.Target.Tablet;
            var changes=item.ComparedFields(tablet,false);
            var oneSide=item.ComparedFields(tablet,true);
            if(changes.Length>0)content.Put(Text(RText("Параметры профиля","Profile settings"),15,"Ink",true,true).Pad(0,15,0,4));
            foreach(int i in changes)
                content.Put(Body(PropertyName(i)+"  ·  "+PropertyValue(a.Facts[i])+"  →  "+PropertyValue(b.Facts[i]),14,"Secondary").Pad(0,3));
            if(oneSide.Length>0)
            {
                content.Put(Text(RText("Значение есть только в одном выпуске","Value available in one release only"),15,"Ink",true,true).Pad(0,15,0,4));
                content.Put(Body(RText("Прочерк означает, что сравнить значение нельзя. Проверьте услугу у оператора.",
                    "A dash means there is no value to compare. Check service availability with your carrier."),13,"Muted").Pad(0,0,0,5));
                static string Known(int fact)=>fact==0?"—":PropertyValue(fact);
                foreach(int i in oneSide)
                    content.Put(Body(PropertyName(i)+"  ·  "+Known(a.Facts[i])+"  →  "+Known(b.Facts[i]),14,"Secondary").Pad(0,3));
            }
            if(item.Sections is {Length:>0} sections)
            {
                content.Put(Text(RText("Изменённые разделы carrier.plist","Changed sections in carrier.plist"),15,"Ink",true,true).Pad(0,15,0,4));
                content.Put(Body(string.Join(" · ",sections.Select(SectionName)),14,"Secondary"));
            }
            var files=item.Parts;
            if(files.Length>0)content.Put(Text(RText("Изменения файлов","File changes")+" · "+files.Length,15,"Ink",true,true).Pad(0,15,0,4));
            foreach(var part in files)
            {
                string action=part.Kind switch{
                    SnapshotFileChange.Added=>RText("добавлен","added"),SnapshotFileChange.Removed=>RText("удалён","removed"),
                    _=>RText("изменён","changed")};
                string id=part.Label.StartsWith("part-",StringComparison.Ordinal)?RText("Компонент ","Component ")+part.Label[5..17]:part.Label;
                content.Put(Body(id+"  ·  "+action,13.5,"Secondary").Pad(0,3));
            }
        }
        content.Put(Body(RText("Детали файлов доступны для проверенных пакетов на этом ПК. Отсутствующее поле не означает, что услуга отключена. Здесь ничего не устанавливается.",
            "File details are available for packages verified on this PC. A missing field does not mean a service is disabled. Nothing is installed here."),13.5,"Muted").Pad(0,15,0,1));
        sheet.ShowContent(item.Name,content,[Btn(RText("Закрыть","Close"),sheet.Dismiss)],"compare",590);
    }
}
