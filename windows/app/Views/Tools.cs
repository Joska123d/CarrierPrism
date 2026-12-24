using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.IO;
using System.Diagnostics;
using System.Text;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    readonly Dictionary<string,ActionButton> themes=[];
    readonly Dictionary<string,TextBlock> themeTexts=[];
    readonly SlideSwitch motionCheck=new(),compactCheck=new(),conserveCheck=new();
    readonly TextBlock themeCaption=Text("",13,"Muted",false,true),motionCaption=Body("");
    bool painting;
    Border? settingsNotice;
    TextBlock? settingsHeading,settingsExplanation;
    ActionButton? saveAgain;
    string lastSettingsError="",loadWarning="";
    void UpdateSaveNotice()
    {
        if(settingsNotice==null||settingsHeading==null||settingsExplanation==null||saveAgain==null)return;
        bool unsaved=lastSettingsError.Length>0;
        settingsHeading.Text=unsaved?"Настройки не сохранены":"Настройки не загрузились при запуске";
        settingsExplanation.Text=unsaved?lastSettingsError:loadWarning.Length==0?"":
            loadWarning+" Чтобы применить восстановленные настройки и избранное, перезапустите программу.";
        settingsNotice.Show(unsaved||loadWarning.Length>0);
        saveAgain.Show(unsaved);
        saveAgain.IsEnabled=ready&&!busy&&!saving&&!closing&&!writing;
    }
    void RetryPreferences()
    {
        if(lastSettingsError.Length==0||!ready||busy||saving||closing||writing)return;
        pendingSettings=true;
        _=FlushSettings();
    }

    bool TryCopy(string data)
    {
        try{publishToClipboard(data);return true;}
        catch(Exception ex) when(ex is System.Runtime.InteropServices.ExternalException or
            InvalidOperationException or System.Security.SecurityException){return false;}
    }
    void CopyText(string data)
    {
        bool copied=TryCopy(data);
        if(!busy)strip.Idle(copied?"Скопировано в буфер обмена":"Буфер обмена занят. Повторите ещё раз.",copied?"Good":"Warning");
    }
    const string OfflineDetails="В этом окне доступны сохранённые каталоги и справочник. Сеть и USB отключены для этого запуска. Для скачивания и работы с устройством запустите CarrierPrism обычным способом.";
    const string OfflineCommand=@".\CarrierPrism.exe --offline";
    UIElement MakeSettings()
    {
        var stack=Stack();
        var notice=Stack();
        settingsHeading=notice.Put(Text("",15,"Ink",true,true));
        settingsExplanation=notice.Put(Body("").Pad(0,5));
        saveAgain=notice.Put(Btn("Сохранить снова",RetryPreferences,"refresh","Basic").Pad(0,12));
        saveAgain.HorizontalAlignment=HorizontalAlignment.Left;
        settingsNotice=stack.Put(Card(notice,16,"WarningTint").Pad(0,0,0,14));
        UpdateSaveNotice();
        var appearance=Stack();
        appearance.Put(Text("Оформление",19,"Ink",true));
        appearance.Put(themeCaption.Pad(0,5,0,16));
        var row=appearance.Put(Cols(-1,12,-1,12,-1));
        string[] styles=["system","light","dark"];
        for(int i=0;i<styles.Length;i++)
        {
            var id=styles[i];
            string label=i==0?"Как в Windows":i==1?"Светлая":"Тёмная";
            var b=themes[id]=Btn(label,()=>{
                if(!ready||writing||Palette.Contrast)return;
                preferences.Theme=id;ApplyPalette(themes[id]);QueueSettings();
            });
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.BorderThickness=new Thickness(2);
            b.Radius=new CornerRadius(14);
            b.Padding=new Thickness(10);
            var view=Rows(0,0);
            b.Content=view;
            var preview=Cols(-.34,-1);
            Color C(string value)=>(Color)ColorConverter.ConvertFromString("#"+value);
            Brush Dual(string day,string night)=>id=="system"?new LinearGradientBrush(new GradientStopCollection{
                new(C(day),0),new(C(day),.48),new(C(night),.485),new(C(night),1)},19):new SolidColorBrush(C(id=="dark"?night:day));
            var block=view.Put(Card(preview,10,"Clear",9,null));block.Height=85;
            block.Background=Dual("E2E9F8","171A25");
            var list=preview.Put(Stack().Pad(0,0,8));
            for(int j=0;j<4;j++)
            {
                var item=Card(null,0,"Clear",3,null);item.Height=j==1?13:8;
                item.Background=j==1?Dual("4168DD","7197FF"):Dual("B8C8E6","393F57");
                list.Put(item.Pad(0,5));
            }
            var demo=preview.Put(Rows(-1,7,-1),1);
            for(int j=0;j<2;j++)
            {
                var tile=Card(null,0,"Clear",5,null);tile.Background=Dual("FFFFFF","30374F");demo.Put(tile,0,j*2);
            }
            var contents=view.Put(Cols(0,-1),0,1);contents.Margin=new Thickness(3,11,0,1);
            contents.Put(Glyph(i==0?"devicepc":i==1?"sun":"moon",17));
            themeTexts[id]=contents.Put(Text(label,13.5,"Ink",true,true).Pad(8),1);
            row.Put(b,i*2);
        }
        stack.Put(Card(appearance,21));
        var pref=Stack();
        var heading=pref.Put(Cols(-1,0).Pad(0,0,0,12));
        heading.Put(Text("Интерфейс",18,"Ink",true));
        heading.Put(Btn("Клавиши · F1",KeyReference,"keyboard","QuietButton").Hint("Сочетания клавиш"),1);
        if(softwareOnly)pref.Put(BoxedInfo("Программа запущена без графического ускорения. Параметр --software действует один раз. Настройка экономии памяти сохранена.","devicepc","Accent","Tint").Pad(0,0,0,14));
        void Add(string glyph,string title,TextBlock description,CheckBox c)
        {
            var g=Cols(0,-1,0);g.Cursor=Cursors.Hand;
            g.Put(Box(glyph,"Accent","Tint",37,19).Pad(0,0,15));
            g.Put(Stack(Text(title,15,"Ink",true,true),description.Pad(0,3)),1);
            g.Cursor=LocalOnly&&(c==autoRelease||c==previewRelease||c==betaRelease||c==packageRelease)?Cursors.Arrow:Cursors.Hand;
            g.Put(c.Pad(18,0,5).NameAs(title),2);c.VerticalAlignment=VerticalAlignment.Center;
            g.MouseLeftButtonUp+=(_,e)=>{if(Ui.Parent<CheckBox>(e.OriginalSource as DependencyObject)==null&&c.IsEnabled)c.IsChecked=c.IsChecked!=true;};
            c.Checked+=(_,_)=>SaveDisplay();c.Unchecked+=(_,_)=>SaveDisplay();pref.Put(g);
        }
        Add("bolt","Плавные переходы",motionCaption,motionCheck);
        pref.Put(Divider(16));
        Add("sliders","Компактные строки",Body("Больше пакетов помещается в каталоге и меньше места занимает меню."),compactCheck);
        pref.Put(Divider(16));
        Add("storage","Экономия памяти",Body("Отключает графическое ускорение. Программа может расходовать меньше памяти, а анимации могут стать менее плавными. Требуется перезапуск."),conserveCheck);
        stack.Put(Card(pref,21).Pad(0,14));
        pref=Stack();
        pref.Put(Text("Проверка выпусков iOS и iPadOS",18,"Ink",true,true).Pad(0,0,0,15));
        if(LocalOnly)pref.Put(BoxedInfo("Проверки приостановлены до обычного запуска. Здесь показаны сохранённые настройки.","storage","Accent","Tint").Pad(0,0,0,15));
        Add("release","Автоматическая проверка",Body("Проверять новые выпуски при открытии «Выпусков ОС», смене модели и каждый час, пока программа открыта. Список в «Загрузках» обновляется в фоне. Выбранная сборка сохраняется."),autoRelease);
        pref.Put(Divider(16));
        Add("download","Автозагрузка моих профилей",Body("Сохранять избранное и проверенные профили прошлой сборки. До 12 за раз. Удалённые пакеты пропускаются до следующей сборки. Если новый формат подписи неизвестен, сохранять только сверенный ZIP в Data\\Originals. Установка всегда вручную."),packageRelease);
        pref.Put(Divider(16));
        Add("calendar","Показывать кандидаты в релиз",Body("Учитывать сборки Release Candidate (RC) при поиске новых выпусков. Предварительные версии могут отличаться от финальных."),previewRelease);
        pref.Put(Divider(16));
        Add("release","Уведомлять о бета-версиях",Body("Включить бета-версии в поиск новых выпусков и сравнение каталогов. В «Загрузках» они видны всегда. Программа не устанавливает систему."),betaRelease);
        stack.Put(Card(pref,21).Pad(0,14));
        stack.Put(BoxedInfo("Размер интерфейса задаёт Windows для каждого экрана. Изменить его можно в разделе «Параметры → Система → Дисплей → Масштаб».","devicepc","Accent","Tint").Pad(0,14));
        var offline=Stack(Text("Автономный режим",18,"Ink",true));
        offline.Put(Body(LocalOnly?OfflineDetails:"Для работы с сохранёнными каталогами без сети и USB выполните команду в терминале из папки программы. Режим действует только в новом окне.").Pad(0,6));
        if(!LocalOnly)
        {
            offline.Put(Body(OfflineCommand,14,"Ink").Pad(0,8)).FontFamily=new FontFamily("Consolas");
            offline.Put(Btn("Скопировать команду",()=>CopyText(OfflineCommand),"copy","Basic").Pad(0,12)).HorizontalAlignment=HorizontalAlignment.Left;
        }
        stack.Put(Card(offline,21).Pad(0,14));
        var local=Stack();
        var tools=local.Put(Cols(-1,0));
        tools.Put(Text("Портативная версия",18,"Ink",true,true).Pad(0,0,12));
        tools.Put(Btn("Открыть Data",OpenData),1);
        local.Put(Body("В Data хранятся настройки, избранное, кеш и данные для возврата профилей. Для переноса закройте программу и скопируйте всю её папку вместе с Data.").Pad(0,8));
        local.Put(Body("В пакетах для конкретной SIM есть её идентификаторы. Не публикуйте рабочую папку Data. Для 4PDA выберите «Журнал» → «Скопировать сводку».",13,"Muted").Pad(0,9));
        local.Put(Divider(16));
        local.Put(Text("Сверка архива с Apple",15,"Ink",true));
        local.Put(Body(LocalOnly?"Для сверки ZIP из Data\\Originals с прошивкой Apple откройте программу без параметра --offline. Понадобится интернет.":"Сверьте ZIP из Data\\Originals с прошивкой Apple через интернет. После проверки подписи профили можно добавить в кеш.").Pad(0,6));
        if(!LocalOnly)local.Put(Btn("Проверить ZIP",()=>_=CheckOriginalArchive(),"verified","Basic").Pad(0,12)).HorizontalAlignment=HorizontalAlignment.Left;
        stack.Put(Card(local,21).Pad(0,14));

        return Scroll(stack);
    }
    async Task CheckOriginalArchive()
    {
        if(LocalOnly||!ready||busy||closing||sheet.Active)return;
        string folder=Path.Combine(AdapterFiles.LocalRoot,"Originals");
        string filename;
        try
        {
            AdapterFiles.RequireLocal(folder,true);
            if(!Directory.Exists(folder)||!Directory.EnumerateFiles(folder,"*.zip").Any())
            {
                sheet.Explain("Сохранённых архивов пока нет","Здесь можно проверить архивы из Data\\Originals. Когда подпись нового формата не удаётся проверить, файлы сохраняются отдельно от кеша.");
                return;
            }
            var picker=new Microsoft.Win32.OpenFileDialog{Title="Сверить архив с прошивкой Apple",InitialDirectory=folder,
                CheckFileExists=true,Multiselect=false,Filter="Архивы CarrierPrism (*.zip)|*.zip",AddToRecent=false};
            if(picker.ShowDialog(this)!=true||busy||closing)return;
            if(!StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(Path.GetFullPath(picker.FileName)),Path.GetFullPath(folder)))
            {
                sheet.Explain("Выберите архив в Data\\Originals","Проверяются только архивы, сохранённые CarrierPrism в этой папке.");
                return;
            }
            AdapterFiles.RequireLocal(picker.FileName,false);
            filename=Path.GetFileName(picker.FileName);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            sheet.Explain("Не удалось открыть папку архивов","Проверьте доступ к Data\\Originals.");
            return;
        }
        var result=await Run<ArchiveCheck>("archive_check","Сверяем архив с Apple",new{filename});
        if(closing||result==null||sheet.Active)return;
        if(result.Filename!=filename){ArchiveMismatch();return;}
        ShowArchiveCheck(result);
    }

    static bool CanImport(ArchiveCheck result)=>result is
        {State:"ready" or "rotated" or "adapted",Approved:{Length:>0} list}&&
        list.Length==result.Signed&&result.Consistent();

    void ArchiveMismatch()
    {
        const string message="Не удалось подтвердить результат сверки ZIP. Файлы не добавлены в кеш. Выберите архив и повторите проверку.";
        Say(message,"Danger");
        ExplainProblem("Сверка ZIP не завершена",message,RememberProblem(SupportReport.Issue("archive_check",null,"mismatch")));
    }

    void ShowArchiveCheck(ArchiveCheck result)
    {
        if(!result.Consistent()){ArchiveMismatch();return;}
        bool verified=CanImport(result);
        var body=Stack(Text(TargetName(result.Target,models),16,"Ink",true,true));
        body.Put(BoxedInfo($"Все файлы совпали с прошивкой Apple ({result.Files}).","verified","Good","GoodTint").Pad(0,12));
        string summary=result.Signed==0?"Пока ни одна подпись не подтверждена.":
            $"Профили с проверенной подписью — {result.Signed} из {result.Count}.";
        body.Put(Body(summary,14,verified&&result.Signed==result.Count?"Secondary":"Warning").Pad(0,12));
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss,style:verified?"Basic":"Primary")};
        if(!verified||result.Signed!=result.Count)
            buttons.Insert(0,CopyReportButton(RememberProblem(SupportReport.Issue("archive_check",result.Target,"signature"))));
        if(verified)
        {
            string[] labels=result.Approved!;
            if(result.Excluded is {Length:>0} excluded)
            {
                string blocked=string.Join(", ",excluded.Take(4));
                if(excluded.Length>4)blocked+=$" и ещё {excluded.Length-4}";
                body.Put(Body("Останутся только в ZIP — "+blocked+".",14,"Warning").Pad(0,6));
            }
            if(labels.Length<=8)
                body.Put(Text(string.Join("   ·   ",labels),14,"Ink",true,true).Pad(0,8));
            else
            {
                var entries=Scroll(Text(string.Join("\n",labels),14,"Ink",true,true),true);
                entries.MaxHeight=145;
                body.Put(entries.Pad(0,8));
            }
            body.Put(Body("Добавим в кеш только перечисленные профили. Перед сохранением повторим сверку. ZIP останется на месте, настройки устройства не изменятся.").Pad(0,8));
            buttons.Add(Btn($"Добавить в кеш ({labels.Length})",()=>
            {
                if(!sheet.Owns(body))return;
                sheet.Hide();_=ImportVerifiedArchive(result);
            },"download","Primary"));
        }
        else
        {
            var reason=result.State switch
            {
                "format"=>"Обнаружен новый формат подписи. Эта версия пока не умеет его проверять.",
                "unconfirmed"=>"Пока не удалось подтвердить ключ по другим прошивкам Apple. Повторите проверку позже.",
                "invalid"=>"Контрольные подписи не прошли проверку.",
                "ready" or "rotated" or "adapted"=>"Подписи выбранных профилей не подтверждены.",
                _=>"Не удалось завершить проверку подписей. Проверьте подключение и повторите попытку."
            };
            body.Put(Body(reason+" Архив остаётся отдельно от кеша. Установка недоступна.").Pad(0,7));
        }
        sheet.ShowContent("Сверка архива",body,buttons,verified?"verified":"warning");
    }

    async Task ImportVerifiedArchive(ArchiveCheck check)
    {
        if(!ready||closing||busy||sheet.Active||!CanImport(check))return;
        var data=await Run<CatalogData>("archive_import","Проверяем подписи и сохраняем на компьютере",
            new{filename=check.Filename,stamp=check.Stamp},reportTarget:check.Target);
        if(closing||data==null||sheet.Active)return;
        var present=data.Rows.Where(x=>x.Source=="apple"&&x.State=="saved"&&x.Original)
            .Select(x=>x.Name+" "+x.Version).ToHashSet(StringComparer.Ordinal);
        if(!data.Ready||data.Summary==null||!check.Target.Same(data.Target)||data.Sigcheck?.Confirmed!=true||
            !check.Approved!.All(present.Contains))
        {
            RememberProblem(SupportReport.Issue("archive_import",check.Target,"mismatch"));
            Say("Проверьте кеш выбранной сборки. Результат отличается от запроса.","Warning");
            return;
        }
        if(check.Target.Same(SelectedTarget))AcceptDownloads(data);
        RefreshPhoneFiles(data);
        BookRefresh(check.Target);
        string message=$"В кеше проверено профилей — {check.Approved!.Length}.";
        Say(message,"Good");Record(message);
        sheet.ShowContent("Профили готовы",Body(message+" Для установки подключите устройство с этой же сборкой, выберите линию в мастере и проверьте план. Пакеты из ZIP напрямую на устройство не передаются."),
            [Btn("Закрыть",sheet.Dismiss),Btn("Загрузки",()=>{
                sheet.Hide();UseTarget(check.Target,true,picked:true);Navigate(Section.Downloads);
                if(check.Target.Same(SelectedTarget))AcceptDownloads(data);
            },"download","Primary")],"verified");
    }

    void OpenData()
    {
        try
        {
            string path=AdapterFiles.LocalRoot;
            AdapterFiles.RequireLocal(path,true);
            if(!Directory.Exists(path))throw new DirectoryNotFoundException();
            Process.Start(new ProcessStartInfo(path){UseShellExecute=true,Verb="open"});
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            sheet.Explain("Папка Data недоступна","Проверьте, что папка Data лежит рядом с CarrierPrism.exe на локальном диске и открывается в Проводнике.");
        }
    }
    void SaveDisplay()
    {
        if(painting||!ready||writing)return;
        preferences.Animations=motionCheck.IsChecked==true;
        preferences.Compact=compactCheck.IsChecked==true;
        preferences.Conserve=conserveCheck.IsChecked==true;
        bool automatic=packageRelease.IsChecked==true;
        if(!automatic&&preferences.AutoPackages&&autoTransfer)StopVisibleCheck();
        preferences.AutoPackages=automatic;
        SetReleaseOptions(autoRelease.IsChecked==true,previewRelease.IsChecked==true,betaRelease.IsChecked==true);
        packageRelease.IsEnabled=!LocalOnly&&ready&&!writing&&preferences.AutoCheck;
        ApplyPalette();QueueSettings();LayoutShell();
    }
    void UpdateSettingsView()
    {
        UpdateSaveNotice();
        painting=true;
        try
        {
            foreach(var (id,b) in themes)
            {
                var pick=id==preferences.Theme;
                b.Paint(Control.BorderBrushProperty,pick?"Accent":"Stroke");
                b.Paint(Control.BackgroundProperty,pick?"Hint":"Surface");
                b.Paint(ActionButton.HotBrushProperty,pick?"Hint":"Hover");
                themeTexts[id].Ink(pick?"AccentInk":"Secondary");
                b.IsEnabled=ready&&!writing&&!Palette.Contrast;
            }
            themeCaption.Text=Palette.Contrast?"Сейчас цвета задаёт контрастная тема Windows. Прежняя тема приложения сохранена.":preferences.Theme=="system"?
                "Приложение следует системной теме Windows.":"Выбранная тема действует только в CarrierPrism.";
            motionCaption.Text=SystemParameters.ClientAreaAnimation&&!Palette.Contrast?
               "Плавная смена темы, подсветка кнопок, переходы между разделами и прокрутка.":"Эффекты движения отключены в параметрах Windows.";
            motionCheck.IsChecked=preferences.Animations;
            compactCheck.IsChecked=preferences.Compact;
            conserveCheck.IsChecked=preferences.Conserve;
            autoRelease.IsChecked=preferences.AutoCheck;
            previewRelease.IsChecked=preferences.Preview;
            betaRelease.IsChecked=preferences.Betas;
            packageRelease.IsChecked=preferences.AutoPackages;
            packageRelease.IsEnabled=!LocalOnly&&ready&&!writing&&preferences.AutoCheck;
            autoRelease.IsEnabled=previewRelease.IsEnabled=betaRelease.IsEnabled=!LocalOnly&&ready&&!writing;
            motionCheck.IsEnabled=compactCheck.IsEnabled=conserveCheck.IsEnabled=ready&&!writing;
        }
        finally{painting=false;}
    }
    // A snapshot of the catalogue, never a request to Apple or to the USB adapter.
    // The local selection is deliberately independent of Downloads and Releases.
    sealed record CatalogueVersion(string Version,string Builds);
    static (CatalogueVersion? First,CatalogueVersion? Last) PublicBounds(IEnumerable<IosChoice> rows)
    {
        var stable=rows.Where(v=>v.Channel is "stable" or "release" or "public")
            .Where(v=>!string.IsNullOrWhiteSpace(v.Build)&&Version.TryParse(v.Version,out var parsed)&&parsed.Major>=18)
            .OrderBy(v=>Version.Parse(v.Version)).ThenBy(v=>v.Released,StringComparer.Ordinal)
            .ThenBy(v=>v.Build,StringComparer.Ordinal)
            .GroupBy(v=>Version.Parse(v.Version))
            .Select(g=>new CatalogueVersion(g.Key.ToString(),
                string.Join(", ",g.Select(v=>v.Build).Distinct(StringComparer.OrdinalIgnoreCase))))
            .ToArray();
        return (stable.FirstOrDefault(),stable.LastOrDefault());
    }

    void Compatibility()
    {
        var panel=Stack();
        var pick=Picker("Модель для проверки совместимости");
        var details=Stack();
        var info=Body("",13.5,"Secondary");
        var catalogue=new Dictionary<string,IosChoice[]>(releases,StringComparer.Ordinal);
        var desktop=WindowsDesktop.Current;
        var active=Connected?connected?.Target?.Product:null;
        var choice=models.FirstOrDefault(m=>m.Product==active)??iphone.SelectedItem as PhoneModel??WatchModel??models.FirstOrDefault();
        void Paint()
        {
            details.Children.Clear();
            if(pick.SelectedItem is not PhoneModel m)
            {
                info.Text="Список моделей пока недоступен. Закройте окно и повторите после загрузки каталога.";
                return;
            }
            var (first,last)=PublicBounds(catalogue.GetValueOrDefault(m.Product)??[]);
            string Build(CatalogueVersion v)=>$"{m.SystemName} {v.Version} ({v.Builds})";
            details.Put(Fact("Модель",m.Product+(m.Numbers==""?"":" · "+m.Numbers)));
            if(first is not null&&last is not null)
            {
                if(first==last)details.Put(Fact("Релиз в каталоге",Build(first),line:false));
                else
                {
                    details.Put(Fact("Первая версия в каталоге",Build(first)));
                    details.Put(Fact("Последняя версия в каталоге",Build(last),"AccentInk",line:false));
                }
            }
            else details.Put(Fact("Релизы в каталоге","Нет данных","Warning",line:false));
            info.Text=m.Tablet?
                "iPadOS 18 и новее. Только Wi-Fi + Cellular. Поддержка экспериментальная. Для записи нужна одна распознанная SIM или eSIM и исходный пакет для возврата.":
                "Для программы нужна iOS 18 или новее. В каталоге есть серия iPhone 12, более новые модели и iPhone SE 3-го поколения. Сверьте номер сборки в «Настройки → Основные → Об этом устройстве».";
        }
        panel.Put(Text("iPhone и iPad",16,"Ink",true));
        panel.Put(pick.Pad(0,9,0,9));
        panel.Put(Card(details,12,"Field",11));
        panel.Put(info.Pad(0,12));
        panel.Put(Body("Здесь показаны обычные релизы из локального каталога, без бета-версий и RC. Наличие сборки в списке не гарантирует, что Apple разрешает её установку или что для неё доступны все пакеты.",12.8).Pad(0,8));
        panel.Put(Divider(16));
        panel.Put(Text("Компьютер",16,"Ink",true));
        panel.Put(Fact("Сборка Windows",desktop.Build.ToString(),line:false));
        panel.Put(Body("Ориентиры для x64 — Windows 10 22H2 (19045), Enterprise LTSC 2021 (19044) или Windows 11 с 21H2 (22000). Режим Windows 10 проверен на Windows 11. Проверки на отдельном ПК с Windows 10 пока не было.",13,"Secondary"));
        pick.ItemsSource=models;
        pick.SelectedItem=choice;
        pick.IsEnabled=models.Length!=0;
        pick.SelectionChanged+=(_,_)=>Paint();
        Paint();
        sheet.ShowContent("Совместимость",panel,
            [Btn("Подробнее",()=>OpenProject("https://github.com/Joska123d/CarrierPrism/blob/main/docs/portable/Compatibility.md"),"external"),
             Btn("Закрыть",sheet.Dismiss,style:"Primary")],"device",650);
    }
    ActionButton appCheck=null!,appPage=null!;
    TextBlock appUpdate=null!;
    async Task CheckPrism()
    {
        if(LocalOnly||!ready||busy||closing||zipReading!=null)return;
        publicRelease=null;
        ShowZipCheck("","Secondary");
        ProgramCheckAccess();
        appUpdate.Text="Проверяем последний выпуск на GitHub…";appUpdate.Ink("Secondary");
        appPage.Visibility=Visibility.Collapsed;
        var release=await Run<AppRelease>("app_release","Проверяем версию CarrierPrism",quiet:true);
        if(closing||closed)return;
        var state=(release??new("unavailable","")).Describe(SupportReport.AppVersion);
        publicRelease=release;
        ProgramCheckAccess();
        appUpdate.Text=state.Message;appUpdate.Ink(state.Tone);
        if(release?.WindowsZip is {} readyZip)
            appUpdate.Text+="\nZIP для Windows · "+readyZip.Title+" · "+SizeString(readyZip.Size);
        else if(release is {Tagged:true,State:"ready"})
            appUpdate.Text+="\nGitHub не передал данные для сверки SHA-256. Ссылка на сам ZIP и сверка недоступны.";
        bool samePackage=release?.WindowsZip?.Version==SupportReport.AppVersion;
        appPage.Show(state.Download||samePackage||state.Tone=="Warning");
    }

    UIElement MakeAbout()
    {
        var stack=Stack();
        var header=Cols(0,-1,0);
        header.Put(Brand(66).Pad(0,0,19));
        header.Put(Stack(Text("CarrierPrism",25,"Ink",true),Text("Windows 10 и 11 x64   ·   Без установки",14,"Muted",false,true).Pad(0,5)),1);
        header.Put(Pill(SupportReport.AppVersion,"AccentInk","Tint").Pad(11),2);
        var summary=Stack(header,Divider(15));
        appUpdate=summary.Put(Body(LocalOnly?"Для проверки обновлений на GitHub запустите CarrierPrism без --offline.":"Можно проверить версию на GitHub. Загрузка и установка выполняются вручную.",14,"Secondary"));
        System.Windows.Automation.AutomationProperties.SetLiveSetting(appUpdate,System.Windows.Automation.AutomationLiveSetting.Polite);
        var links=new WrapPanel();
        appCheck=links.Put(Btn("Проверить обновления",()=>_=CheckPrism(),"refresh").Pad(0,10,9,0));
        appCheck.Show(!LocalOnly);
        appPage=links.Put(Btn("Открыть выпуск",()=>OpenProject(publicRelease?.ReleasePage??
            "https://github.com/Joska123d/CarrierPrism/releases/latest"),"external","Primary").Pad(0,10,9,0));
        appPage.Visibility=Visibility.Collapsed;
        MakeProgramCheck(summary,links);
        stack.Put(Card(summary,22));
        var info=Stack();
        info.Put(Text("Об этом выпуске",18,"Ink",true));
        info.Put(Body("Экспериментальная поддержка iPad Wi-Fi + Cellular с iPadOS 18 и новее. Каталоги и проверка совместимости разделены по устройствам. Запись и возврат на физических iPad не проверялись.",14,"Secondary").Pad(0,8));
        info.Put(Body("В гиде откройте «Три профиля рядом», чтобы сопоставить штатный профиль и два варианта для одной сборки. Ctrl + F ищет по параметрам и значениям.",14,"Secondary").Pad(0,8));
        info.Put(Body("Перед обновлением системы сохраните снимок профилей в разделе «Восстановление». При следующем чтении по USB можно увидеть, что изменилось. Снимок служит для сравнения и не заменяет резервную копию.",14,"Secondary").Pad(0,8));
        info.Put(Body("Мастер учитывает возможности модели и предупреждает, если выбранный профиль меняет важные для вас настройки. Отдельно включить одну функцию внутри профиля нельзя.",14,"Secondary").Pad(0,8));
        info.Put(Body("После перезагрузки программа проверяет и соседнюю SIM. Если результат не подтверждён, перечитайте устройство по USB, прежде чем повторять запись.",14,"Secondary").Pad(0,8));
        info.Put(Body("В журнале можно скопировать сводку для 4PDA. В ней нет телефонных номеров, идентификаторов SIM и устройства, путей и строк журнала.",14,"Secondary").Pad(0,8));
        info.Put(Body($"Оформление {WindowsDesktop.Current.FrameName}   ·   Сборка ОС {WindowsDesktop.Current.Build}   ·   Системный масштаб",13,"Muted").Pad(0,11));
        info.Put(Body(BuildComponents.Summary).Pad(0,8));
        var quick=new WrapPanel();
        quick.Put(Btn("Совместимость",Compatibility,"device","Primary").Pad(0,0,9,7));
        quick.Put(Btn("Тема на 4PDA",()=>OpenProject("https://4pda.to/forum/index.php?showtopic=1131653"),"external").Pad(0,0,9,7));
        quick.Put(Btn("История версий",()=>OpenProject("https://github.com/Joska123d/CarrierPrism/blob/main/CHANGELOG.md"),"external").Pad(0,0,9,7));
        info.Put(quick.Pad(0,15));
        info.Put(Divider(13));
        info.Put(Text("Быстрые действия",16,"Ink",true));
        info.Put(Fact("Поиск в текущем разделе","Ctrl + F"));
        info.Put(Fact("Очистить поиск в сравнении","Esc"));
        info.Put(Fact("Обновить данные","F5"));
        info.Put(Fact("Сведения о выделенном профиле","Enter / двойной щелчок"));
        info.Put(Fact("Отметить профиль в «Загрузках»","Пробел"));
        info.Put(Fact("Удалить копию с ПК в «Загрузках»","Del"));
        info.Put(Fact("Открыть мастер","Ctrl + 0"));
        info.Put(Fact("Перейти в раздел","Ctrl + 1 … 9"));
        info.Put(Fact("Гид по профилям","Ctrl + G"));
        info.Put(Fact("Журнал","Ctrl + J",line:false));
        stack.Put(Card(info,21).Pad(0,14));
        var actions=new WrapPanel();
        actions.Put(Btn("Проект на GitHub",()=>OpenProject("https://github.com/Joska123d/CarrierPrism"),"external").Pad(0,0,9,9));
        actions.Put(Btn("Сравнение операторов",()=>OpenProject("https://github.com/Joska123d/CarrierPrism/blob/main/docs/portable/Operators.md"),"external").Pad(0,0,9,9));
        actions.Put(Btn("Совместимость iPad",()=>OpenProject("https://github.com/Joska123d/CarrierPrism/blob/main/docs/portable/iPad.md"),"external").Pad(0,0,9,9));
        actions.Put(Btn("Исходный проект",OpenUpstream,"external").Pad(0,0,9,9));
        actions.Put(Btn("Лицензии",Licenses,"book").Pad(0,0,9,9));
        stack.Put(actions.Pad(0,14));
        stack.Put(Body("Приложение не связано с Apple или операторами связи. Перед изменениями сохраните резервную копию данных и проверьте способ возврата настроек.",13).Pad(0,5,0,16));
        return Scroll(stack);
    }
    void Licenses()
    {
        var stack=Stack();
        void Add(string header,string id)
        {
            using var stream=typeof(ShellWindow).Assembly.GetManifestResourceStream("CarrierSelector."+id);
            if(stream==null)return;
            using var reader=new StreamReader(stream,Encoding.UTF8);
            stack.Put(Text(header,16,"Ink",true).Pad(0,5,0,8));
            stack.Put(Body(reader.ReadToEnd(),13,"Secondary").Pad(0,0,0,12));
        }
        var selector=Picker("Компонент приложения");
        var options=new Dictionary<string,string>
        {
            ["CarrierSelector · MIT"]="License",["flag-icons 7.8.0 · MIT"]="FlagsLicense",
            ["Знаки операторов · источники"]="Operators",[BuildComponents.RuntimeName+" · MIT"]="DotNet",["Windows Desktop · MIT"]="Desktop",["Компоненты .NET"]="DotNetThirdParty"
        };
        Stream Zip()=>typeof(ShellWindow).Assembly.GetManifestResourceStream("CarrierSelector.Transport")!;
        using(var archive=new System.IO.Compression.ZipArchive(Zip()))
            foreach(var entry in archive.Entries)
                options[entry.FullName.Replace("/licenses/"," / ").Replace("/"," / ").Replace("  "," ")]="@"+entry.FullName;
        stack.Put(selector.Pad(0,0,0,12));
        selector.ItemsSource=options.Keys.ToArray();
        selector.SelectionChanged+=(_,_)=>{
            while(stack.Children.Count>1)stack.Children.RemoveAt(1);
            if(selector.SelectedItem is not string title)return;
            var id=options[title];
            if(!id.StartsWith('@')){Add(title,id);return;}
            using var archive=new System.IO.Compression.ZipArchive(Zip());
            using var reader=new StreamReader(archive.GetEntry(id[1..])!.Open(),Encoding.UTF8);
            stack.Put(Body(reader.ReadToEnd(),13,"Secondary").Pad(0,6,0,12));
        };
        selector.SelectedIndex=0;
        sheet.ShowContent("Лицензии",stack,[Btn("Закрыть",sheet.Dismiss,style:"Primary")],"book",710);
    }
    void OpenUpstream()=>OpenProject("https://github.com/carrierselector/CarrierSelector");
    void OpenProject(string url)
    {
        if(LocalOnly){sheet.ShowContent("Ссылка для браузера",Stack(Body("Автономный режим. Адрес можно скопировать и открыть позже."),Body(url).Pad(0,10)),
            [Btn("Закрыть",sheet.Dismiss),Btn("Скопировать",()=>{CopyText(url);sheet.Hide();},"copy","Primary")],"external");return;}
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch(Exception){sheet.Explain("Не удалось открыть браузер","Адрес проекта — "+url);}
    }
    void ArrangeTools(double w)
    {
        if(w<690)
        {
            clearSets.Padding=new Thickness(9,6,9,6);SetButton(clearSets,"Очистить","remove");
        }
        else{clearSets.ClearValue(PaddingProperty);SetButton(clearSets,"Очистить кеш","remove");}
    }
}
