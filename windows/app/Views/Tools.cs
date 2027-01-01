using System.Windows;
using System.Windows.Controls;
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
    readonly TextBlock packageCaption=Body("");
    ActionButton backToReleases=null!;
    Border releaseSettingsBlock=null!;
    bool painting;
    Border? settingsNotice;
    TextBlock? settingsHeading,settingsExplanation;
    ActionButton? saveAgain;
    string lastSettingsError="",loadWarning="";
    bool settingsConflict;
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
        bool applyConflict=settingsConflict||loadWarning.Length!=0;
        settingsConflict=false;
        pendingSettings=true;
        _=FlushSettings(applyConflict);
    }

    bool TryCopy(string data)
    {
        // CF_UNICODETEXT stops at the first NUL. Do not copy a truncated report.
        if(string.IsNullOrEmpty(data)||data.Contains('\0'))return false;
        try
        {
            var payload=new System.Windows.DataObject();
            payload.SetText(data,TextDataFormat.UnicodeText);
            submitClipboard(payload);
            return true;
        }
        catch(Exception ex) when(ex is System.Runtime.InteropServices.ExternalException or
            InvalidOperationException or System.Security.SecurityException){return false;}
    }
    void CopyText(string data)
    {
        bool copied=TryCopy(data);
        if(!busy)strip.Idle(copied?"Скопировано в буфер обмена":"Буфер обмена занят. Повторите ещё раз.",copied?"Good":"Warning");
    }
    const string IsolatedHelp="В этом окне доступны сохранённые каталоги и справочник. Сеть и USB отключены для этого запуска. Для скачивания и работы с устройством запустите CarrierPrism обычным способом.";
    // Keep visual and keyboard order intact on resize. The same cards reflow
    // without replacing controls, bindings, the focused element or scroll host.
    static Grid SettingsPair(FrameworkElement left,FrameworkElement right)
    {
        var pair=Rows(0,0);
        pair.ColumnDefinitions.Add(new ColumnDefinition{Width=Size(-1)});
        pair.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(0)});
        pair.Put(left);
        pair.Put(right,0,1).Pad(0,14);
        pair.SizeChanged+=(_,e)=>
        {
            bool wide=e.NewSize.Width>=970;
            if(wide==(Grid.GetColumn(right)==1))return;
            pair.ColumnDefinitions[1].Width=wide?Size(-1):new GridLength(0);
            Grid.SetRow(right,wide?0:1);
            Grid.SetColumn(right,wide?1:0);
            left.Margin=wide?new Thickness(0,0,7,0):new Thickness(0);
            right.Margin=wide?new Thickness(7,0,0,0):new Thickness(0,14,0,0);
        };
        return pair;
    }

    static void AddSetting(StackPanel parent,string glyph,string title,TextBlock description,SlideSwitch control,Action changed)
    {
        var g=Cols(0,-1);
        g.Put(Box(glyph,"Accent","Tint",37,19).Pad(0,0,15));
        g.Put(Stack(Text(title,15,"Ink",true,true),description.Pad(0,3)),1);
        control.Content=g;
        control.SetBinding(System.Windows.Automation.AutomationProperties.HelpTextProperty,
            new System.Windows.Data.Binding(nameof(TextBlock.Text)){Source=description,Mode=System.Windows.Data.BindingMode.OneWay});
        control.Checked+=(_,_)=>changed();
        control.Unchecked+=(_,_)=>changed();
        parent.Put(control.NameAs(title));
    }

    UIElement MakeSettings()
    {
        pageButtons[Section.Settings]=backToReleases=Btn("К выпускам",LeaveReleasePreferences,"back")
            .NameAs("Вернуться к выпускам ОС").Hint("К выпускам ОС · Esc").Show(false);
        var stack=Stack();
        var notice=Stack();
        settingsHeading=notice.Put(Text("",15,"Ink",true,true));
        settingsExplanation=notice.Put(Body("").Pad(0,5));
        saveAgain=notice.Put(Btn("Сохранить снова",RetryPreferences,"refresh","Basic").Pad(0,12));
        saveAgain.HorizontalAlignment=HorizontalAlignment.Left;
        settingsNotice=stack.Put(Card(notice,16,"WarningTint").Pad(0,0,0,14));
        UpdateSaveNotice();
        stack.Put(SettingsPair(NetworkCard(),LanguageCard()));
        var program=Stack();
        var programTitle=program.Put(Cols(-1,0).Pad(0,0,0,13));
        programTitle.Put(Text("Обновления CarrierPrism",18,"Ink",true,true).Pad(0,0,8));
        programTitle.Put(Pill(SupportReport.AppVersion),1);
        AddSetting(program,"refresh","Проверять обновления программы",programCheckHint,autoProgramCheck,SetProgramPreferences);
        program.Put(Divider(15));
        AddSetting(program,"info","Сообщать о новой версии",programNotifyHint,notifyProgramUpdate,SetProgramPreferences);
        stack.Put(Card(program,21).Pad(0,14));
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
            var block=view.Put(new ThemePreview(id){Height=85,IsHitTestVisible=false});
            var contents=view.Put(Cols(0,-1),0,1);
            contents.Margin=new Thickness(0,10,0,1);
            var icon=contents.Put(Glyph(i==0?"devicepc":i==1?"sun":"moon",17).Pad(2,0,8));
            var title=themeTexts[id]=contents.Put(Text(label,13.5,"Ink",true,true),1);
            // The localized title may wrap. Height changes must never write the source
            // language back to the control and start a translation/layout loop.
            Locale.Preserve(title);
            void UpdateThemeChoice()
            {
                double width=view.ActualWidth;
                bool small=width<132;
                string caption=id=="system"?Locale.Choose(small?"Система":label,"System"):
                    Locale.Choose(label,id=="light"?"Light":"Dark");
                icon.Show(!small);
                if(title.Text!=caption)title.Text=caption;
                title.TextAlignment=small?TextAlignment.Center:TextAlignment.Left;
                block.Height=width<100?62:85;
            }
            view.SizeChanged+=(_,args)=>{if(args.WidthChanged)UpdateThemeChoice();};
            view.Loaded+=(_,_)=>{Locale.Changed+=UpdateThemeChoice;UpdateThemeChoice();};
            view.Unloaded+=(_,_)=>Locale.Changed-=UpdateThemeChoice;
            b.Hint(label);
            row.Put(b,i*2);
        }
        var pref=Stack();
        var heading=pref.Put(Cols(-1,0).Pad(0,0,0,12));
        heading.Put(Text("Интерфейс",18,"Ink",true,true));
        heading.Put(Btn("Клавиши · F1",KeyReference,"keyboard","QuietButton").Hint("Сочетания клавиш"),1);
        if(softwareOnly)pref.Put(BoxedInfo("Программа запущена без графического ускорения. Параметр --software действует один раз. Настройка экономии памяти сохранена.","devicepc","Accent","Tint").Pad(0,0,0,14));
        void Add(string glyph,string title,TextBlock description,SlideSwitch c)=>
            AddSetting(pref,glyph,title,description,c,SaveDisplay);
        Add("bolt","Плавные переходы",motionCaption,motionCheck);
        pref.Put(Divider(16));
        Add("sliders","Компактные строки",Body("Уменьшить отступы в каталоге и меню, чтобы видеть больше строк."),compactCheck);
        pref.Put(Divider(16));
        Add("storage","Экономия памяти",Body("После перезапуска графическое ускорение отключится. Расход памяти может снизиться, а плавность анимации уменьшиться."),conserveCheck);
        appearance.Put(Divider(15));
        appearance.Put(Body("Масштаб задаёт Windows для каждого экрана. Изменить его можно в разделе «Параметры → Система → Дисплей → Масштаб».",13,"Muted"));
        stack.Put(SettingsPair(Card(appearance,21),Card(pref,21)).Pad(0,14));
        pref=Stack();
        pref.Put(Text("Выпуски iOS и iPadOS",18,"Ink",true,true));
        pref.Put(Body("В «Загрузках» всегда видны все доступные для модели сборки, включая RC и бета-версии. Программа не устанавливает ОС.",14,"Secondary").Pad(0,5,0,16));
        if(LockedOffline)pref.Put(BoxedInfo("Проверки приостановлены до обычного запуска. Здесь показаны сохранённые настройки.","storage","Accent","Tint").Pad(0,0,0,15));
        Add("release","Автоматическая проверка выпусков ОС",Body("Проверять при первом открытии раздела «Выпуски ОС», при смене модели и раз в час. При повторном входе остаётся прежний результат. Для ручной проверки нажмите F5."),autoRelease);
        pref.Put(Divider(16));
        Add("download","Автозагрузка моих профилей",packageCaption,packageRelease);
        pref.Put(Divider(16));
        Add("calendar","Учитывать сборки RC",Body("RC — кандидат на финальный выпуск. Включите для уведомлений и сравнения каталогов RC в «Выпусках ОС». Если RC и финальный выпуск совпадают, в «Загрузках» может остаться одна строка."),previewRelease);
        pref.Put(Divider(16));
        Add("filter","Учитывать бета-версии",Body("Бета — ранняя тестовая версия. Профили в ней ещё могут меняться. Включите для уведомлений и сравнения каталогов бета-версий в «Выпусках ОС»."),betaRelease);
        releaseSettingsBlock=stack.Put(Card(pref,21).Pad(0,14));
        var local=Stack();
        var tools=local.Put(Cols(-1,0));
        tools.Put(Text("Портативная версия",18,"Ink",true,true).Pad(0,0,12));
        tools.Put(Btn("Открыть Data",OpenData),1);
        local.Put(Body("В Data хранятся настройки, избранное, кеш и данные для возврата профилей. Для переноса закройте программу и скопируйте всю её папку вместе с Data.").Pad(0,8));
        local.Put(Body("В пакетах для конкретной SIM есть её идентификаторы. Не публикуйте рабочую папку Data. Для 4PDA выберите «Журнал» → «Скопировать сводку».",13,"Muted").Pad(0,9));
        local.Put(Divider(16));
        local.Put(Text("Сверка архива с Apple",15,"Ink",true));
        local.Put(networkZipHint.Pad(0,6));
        networkZipButton=local.Put(Btn("Проверить ZIP",()=>_=CheckOriginalArchive(),"verified","Basic").Pad(0,12));
        networkZipButton.HorizontalAlignment=HorizontalAlignment.Left;
        local.Put(CrossExportButton().Pad(0,8)).HorizontalAlignment=HorizontalAlignment.Left;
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
            var picker=NativeDialogs.ProfileZip(folder);
            if(picker.ShowDialog(this)!=true||busy||closing)return;
            if(!StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(Path.GetFullPath(picker.FileName)),Path.GetFullPath(folder)))
            {
                sheet.Explain("Выберите архив в Data\\Originals","Проверяются только архивы, сохранённые CarrierPrism в этой папке.");
                return;
            }
            AdapterFiles.RequireLocal(picker.FileName,false);
            filename=Path.GetFileName(picker.FileName);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or System.Runtime.InteropServices.COMException or InvalidOperationException)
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
                b.Show(!Palette.Contrast);
                OnOff(b,pick,"Hint","Surface");
                b.Paint(ActionButton.HotBrushProperty,pick?"Hint":"Hover");
                themeTexts[id].Ink(pick?"AccentInk":"Secondary");
                b.IsEnabled=ready&&!writing&&!Palette.Contrast;
            }
            themeCaption.Text=Palette.Contrast?"Сейчас цвета задаёт контрастная тема Windows. Прежняя тема приложения сохранена.":preferences.Theme=="system"?
                "Приложение следует системной теме Windows.":"Выбранная тема действует только в CarrierPrism.";
            motionCaption.Text=SystemParameters.ClientAreaAnimation&&!Palette.Contrast?
               "Плавная смена темы, подсветка кнопок, переходы между разделами и прокрутка.":"Эффекты движения отключены в параметрах Windows.";
            packageCaption.Text=LocalOnly?"В автономном режиме автозагрузка приостановлена. Выбор сохранён.":
                !preferences.AutoCheck?"Чтобы скачивать новые версии профилей, включите автоматическую проверку. Ранее выбранное значение сохраняется.":
                "Сохранять избранное и проверенные профили прошлой сборки. До 12 за раз. Удалённые пакеты пропускаются до следующей сборки. При неизвестной подписи сохраняется только сверенный ZIP в Data\\Originals. Установка всегда вручную.";
            SyncNetworkSettings();
            SyncProgramSettings();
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

    // A partial or interrupted live refresh must not erase the embedded
    // endpoints. Keep any additional public versions already seen locally.
    static (CatalogueVersion? First,CatalogueVersion? Last) CompatibilityRange(string product,IosChoice[] live)
        =>PublicBounds((BuiltInReleases.All.GetValueOrDefault(product)??[]).Concat(live));

    void Compatibility()
    {
        var panel=Stack();
        var pick=Picker("Модель для проверки совместимости");
        var details=Stack();
        var info=Body("",13.5,"Secondary");
        var catalogue=new Dictionary<string,IosChoice[]>(releases,StringComparer.Ordinal);
        const string reviewLabel="Четыре оператора России";
        var overview=Stack().Show(false);
        var toggle=overview.Put(Btn(reviewLabel,icon:"down",style:"QuietButton").Pad(0,7));
        toggle.HorizontalAlignment=HorizontalAlignment.Left;
        var card=Stack();
        var edition=card.Put(Text("",13.7,"AccentInk",true,true));
        var match=card.Put(Body("",13.5,"Ink").Pad(0,7));
        var contents=card.Put(Body("",13.5,"Ink").Pad(0,7));
        card.Put(Body(ModelReview.Common,13.5,"Ink").Pad(0,7));
        card.Put(Body(ModelReview.Scope,12.9,"Secondary").Pad(0,8));
        var preview=overview.Put(Card(card,12,"Field",11).Pad(0,6,0,3).Show(false));
        void Expand(bool open)
        {
            preview.Show(open);
            SetButton(toggle,open?"Свернуть сравнение":reviewLabel,open?"up":"down");
            OnOff(toggle,open);
            if(!open)return;
            Motion.Fade(preview,false,true,130);
            SmoothScroll.RevealSection(toggle,preview);
        }
        toggle.Click+=(_,_)=>{if(overview.IsVisible)Expand(preview.Visibility!=Visibility.Visible);};
        var desktop=WindowsDesktop.Current;
        var active=Connected?connected?.Target?.Product:null;
        var choice=models.FirstOrDefault(m=>m.Product==active)??iphone.SelectedItem as PhoneModel??WatchModel??models.FirstOrDefault();
        void Paint()
        {
            details.Children.Clear();
            if(pick.SelectedItem is not PhoneModel m)
            {
                overview.Show(false);Expand(false);
                info.Text="Список моделей пока недоступен. Закройте окно и повторите после загрузки каталога.";
                return;
            }
            var (first,last)=CompatibilityRange(m.Product,catalogue.GetValueOrDefault(m.Product)??[]);
            var review=ModelReview.For(m);
            overview.Show(review!=null);
            if(review!=null)
            {
                edition.Text=m.Label+" · "+review.Title;
                match.Text=review.List;
                contents.Text=review.Files;
            }
            else
            {
                Expand(false);
                edition.Text=match.Text=contents.Text="";
            }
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
            else details.Put(Fact("Релизы в каталоге","В каталоге пока нет обычных выпусков","Warning",line:false));
            info.Text=m.Tablet?
                "iPadOS 18 и новее. Только Wi-Fi + Cellular. Для записи нужна одна распознанная SIM или eSIM и исходный пакет для возврата.":
                "Для программы нужна iOS 18 или новее. В каталоге есть серия iPhone 12, более новые модели и iPhone SE 3-го поколения. Сверьте номер сборки в «Настройки → Основные → Об этом устройстве».";
        }
        panel.Put(Text("iPhone и iPad",16,"Ink",true));
        panel.Put(pick.Pad(0,9,0,9));
        panel.Put(Card(details,12,"Field",11));
        panel.Put(info.Pad(0,12));
        panel.Put(overview);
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
    IAdapter? programLookup;
    System.Windows.Threading.DispatcherTimer? programRetry;

    void RefreshLookupAccess()
    {
        programRetry?.Stop();
        if(closing||closed)return;
        ProgramCheckAccess();
        if(publicRelease?.RetryTime is not {} next)
        {
            if(publicRelease is {State:"limited",RetryAt:>0}&&
                publicRelease.RetryAt<=DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                appUpdate.Text="Можно снова проверить версию CarrierPrism на GitHub.";
            return;
        }
        // Only restore the button. Never make a network request on this timer.
        if(programRetry==null)
        {
            programRetry=new();
            programRetry.Tick+=(_,_)=>RefreshLookupAccess();
        }
        programRetry.Interval=TimeSpan.FromSeconds(Math.Clamp((next-DateTimeOffset.Now).TotalSeconds+.1,.1,30));
        programRetry.Start();
    }
    async Task CheckPrism(bool automatic=false)
    {
        if(LocalOnly||!ready||busy||closing||closed||zipReading!=null||programFileDialog||
           programLookup!=null||publicRelease?.RetryTime!=null||automatic&&!preferences.AutoProgramCheck)return;
        programClock.Stop();
        programRetry?.Stop();
        Action? reveal=automatic?null:FollowAboutResult(appCheck,appUpdate);
        // A slow GitHub lookup must never occupy or invalidate a USB session.
        using var request=activeProgramCheck=new CancellationTokenSource();
        automaticProgramCheck=automatic;
        if(!automatic)
        {
            publicRelease=null;
            programMetadataConflict=false;
            announcedVersion="";
            ShowZipCheck("","Secondary");
            appUpdate.Text="Проверяем последний выпуск на GitHub…";appUpdate.Ink("Secondary");
            appPage.Visibility=Visibility.Collapsed;
        }
        AppRelease? release=null;
        try
        {
            var reader=programLookup=CreateFilesWorker();
            ProgramCheckAccess();
            release=await reader.Call<AppRelease>("app_release",cancel:request.Token);
        }
        catch(Exception ex)
        {
            if(!closing&&!closed&&!request.IsCancellationRequested&&!automatic)
                RememberProblem(SupportReport.Failure("app_release",null,ex),true);
        }
        finally
        {
            if(programLookup is AdapterClient client)await client.DisposeAsync();
            programLookup=null;
            activeProgramCheck=null;
            automaticProgramCheck=false;
        }
        if(closing||closed)return;
        if(LocalOnly||request.IsCancellationRequested||automatic&&!preferences.AutoProgramCheck)
        {
            ProgramCheckAccess();
            ArmProgramClock();
            return;
        }
        programDue=Uptime+(release is {State:"ready",Tagged:true}?ProgramInterval:ProgramRetryInterval);
        // A temporary background failure must not discard a valid ZIP receipt.
        if(automatic&&publicRelease?.Tagged==true&&(release==null||release.State is "offline" or "unavailable"))
        {
            ProgramCheckAccess();
            ArmProgramClock();
            return;
        }
        var state=(release??new("unavailable","")).Describe(SupportReport.AppVersion);
        if(automatic&&publicRelease?.WindowsZip!=release?.WindowsZip&&rejectedProgramZip=="")
            ShowZipCheck("","Secondary");
        publicRelease=release;
        programMetadataConflict=release?.WindowsZip is {} candidate&&PublishedArchives.Conflicts(candidate);
        announcedVersion=automatic&&state.Download&&!programMetadataConflict?release!.Version:"";
        ProgramCheckAccess();
        appUpdate.Text=state.Message;appUpdate.Ink(state.Tone);
        if(programMetadataConflict)appUpdate.Text+=" Прямая ссылка скрыта.";
        else if(release?.WindowsZip is {} readyZip)
            appUpdate.Text+="\nZIP для Windows · "+readyZip.Title+" · "+SizeString(readyZip.Size);
        else if(release is {Tagged:true,State:"ready"})
            appUpdate.Text+="\nGitHub не передал SHA-256. Для этого выпуска нет прямой ссылки на ZIP. Доступна сверка с историей выпусков.";
        // The same version can have a later ZIP revision with updated data.
        bool sameVersion=release is {State:"ready",Tagged:true,Revision:>=1 and <=999}&&
            release.Version==SupportReport.AppVersion;
        appPage.Show(state.Download||sameVersion||state.Tone=="Warning");
        if(release is {State:"limited"})RefreshLookupAccess();
        ArmProgramClock();
        reveal?.Invoke();
    }

    FrameworkElement AboutPaths()
    {
        var grid=new Grid{Margin=new Thickness(-5,5,-5,-5)};
        void PathTo(string label,string symbol,string hint,Section destination)
        {
            if(NeedsDeviceWindow(destination))return;
            var button=grid.Put(Btn(label,()=>{
                if(current!=Section.About||closing||sheet.Active)return;
                if(destination==Section.About)Compatibility();else Navigate(destination);
            }).Pad(5,5,5,5));
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.VerticalContentAlignment=VerticalAlignment.Top;
            button.Padding=new Thickness(16,14,16,15);
            button.Radius=new CornerRadius(14);
            button.Paint(Control.BackgroundProperty,"Surface");
            button.Paint(ActionButton.HotBrushProperty,"Tint");
            var header=Cols(0,-1,0);
            header.Put(Box(symbol,"AccentInk","Tint",34,18).Pad(0,0,10));
            header.Put(Text(label,15.2,"Ink",true,true),1);
            header.Put(Glyph("arrow",16,"Muted").Pad(6),2);
            button.Content=Stack(header,Body(hint,13.7,"Secondary").Pad(0,8));
            System.Windows.Automation.AutomationProperties.SetHelpText(button,hint);
        }
        PathTo("Совместимость","tablet","Поддержка iPad Wi-Fi + Cellular с iPadOS 18 и новее. Запись и возврат на физических iPad не проверялись.",Section.About);
        PathTo("Подбор для SIM","wizard","Мастер учитывает устройство и нужные услуги. Выбирается целый профиль. Изменить только одну функцию в нём нельзя.",Section.Wizard);
        PathTo("Сравнение профилей","compare","В гиде можно сравнить штатный профиль с двумя вариантами. Поиск по настройкам и значениям — Ctrl + F.",Section.Library);
        PathTo("Перед обновлением ОС","restore","Сохраните снимок профилей в «Восстановлении», чтобы сравнить настройки после обновления. Для возврата нужен исходный пакет.",Section.Recovery);
        PathTo("После перезагрузки","sim","Проверьте обе SIM в «Профилях». Если результат не подтверждён, перечитайте устройство по USB до повторной записи.",Section.Profiles);
        PathTo("Помощь на 4PDA","journal","В журнале скопируйте сводку без номеров, идентификаторов SIM и устройства, путей и строк журнала.",Section.Journal);
        void Arrange()
        {
            int columns=grid.ActualWidth>=1030?3:grid.ActualWidth>=670?2:1;
            if(columns==grid.ColumnDefinitions.Count)return;
            grid.ColumnDefinitions.Clear();grid.RowDefinitions.Clear();
            for(int i=0;i<columns;i++)grid.ColumnDefinitions.Add(new ColumnDefinition());
            for(int i=0;i<grid.Children.Count;i++)
            {
                if(i%columns==0)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                Grid.SetColumn(grid.Children[i],i%columns);
                Grid.SetRow(grid.Children[i],i/columns);
            }
        }
        Arrange();
        grid.SizeChanged+=(_,_)=>Arrange();
        return grid;
    }

    UIElement MakeAbout()
    {
        var stack=Stack();
        var header=Cols(0,-1,0);
        header.Put(Brand(66).Pad(0,0,19));
        header.Put(Stack(Text("CarrierPrism",25,"Ink",true),Text("Windows 10 и 11 x64   ·   Без установки",14,"Muted",false,true).Pad(0,5)),1);
        header.Put(Pill(SupportReport.AppVersion,"AccentInk","Tint").Pad(11),2);
        var summary=Stack(header,Divider(15));
        appUpdate=summary.Put(Body(ProgramNetworkMessage,14,"Secondary"));
        System.Windows.Automation.AutomationProperties.SetLiveSetting(appUpdate,System.Windows.Automation.AutomationLiveSetting.Polite);
        var links=new WrapPanel();
        appCheck=links.Put(Btn("Проверить обновления",()=>_=CheckPrism(),"refresh").Pad(0,10,9,0));
        appCheck.Show(!LocalOnly);
        appPage=links.Put(Btn("Открыть выпуск",()=>OpenProject(publicRelease?.ReleasePage??
            "https://github.com/Joska123d/CarrierPrism/releases/latest"),"external","Primary").Pad(0,10,9,0));
        appPage.Visibility=Visibility.Collapsed;
        links.Put(FaqLink().Pad(0,10,9,0));
        MakeProgramCheck(summary,links);
        stack.Put(Card(summary,22));
        stack.Put(Text("Возможности и помощь",18,"Ink",true,true).Pad(1,18));
        stack.Put(AboutPaths());
        var info=Stack();
        info.Put(Text("Система и компоненты",16,"Ink",true));
        info.Put(Body($"Оформление {WindowsDesktop.Current.FrameName}   ·   Сборка ОС {WindowsDesktop.Current.Build}   ·   Системный масштаб",13,"Muted").Pad(0,11));
        info.Put(Body(BuildComponents.Summary).Pad(0,8));
        var quick=new WrapPanel();
        quick.Put(Btn("Тема на 4PDA",()=>OpenProject("https://4pda.to/forum/index.php?showtopic=1131653"),"external").Pad(0,0,9,7));
        quick.Put(Btn("История версий",()=>OpenProject("https://github.com/Joska123d/CarrierPrism/blob/main/CHANGELOG.md"),"external").Pad(0,0,9,7));
        info.Put(quick.Pad(0,15));
        quick.Put(Btn("Сочетания клавиш · F1",KeyReference,"keyboard").Pad(0,0,9,7));
        stack.Put(Card(info,21).Pad(0,14));
        var resources=Stack();
        resources.Put(Text("Проекты и материалы",16,"Ink",true,true));
        resources.Put(Body("CarrierPrism — самостоятельная сборка для Windows. Автор исходного проекта CarrierSelector — yvl86.",14,"Secondary").Pad(0,7,0,12));
        var actions=new WrapPanel();
        actions.Put(Btn("CarrierPrism на GitHub",()=>OpenProject("https://github.com/Joska123d/CarrierPrism"),"external").Pad(0,0,9,9));
        actions.Put(Btn("Сравнение операторов",()=>OpenProject("https://github.com/Joska123d/CarrierPrism/blob/main/docs/portable/Operators.md"),"external").Pad(0,0,9,9));
        actions.Put(Btn("Совместимость iPad",()=>OpenProject("https://github.com/Joska123d/CarrierPrism/blob/main/docs/portable/iPad.md"),"external").Pad(0,0,9,9));
        actions.Put(Btn("CarrierSelector на GitHub",OpenUpstream,"external").Pad(0,0,9,9));
        actions.Put(Btn("Лицензии",Licenses,"book").Pad(0,0,9,9));
        resources.Put(actions);
        stack.Put(Card(resources,21).Pad(0,14,0,9));
        stack.Put(Body("Приложение не связано с Apple или операторами связи. Перед изменениями сохраните резервную копию данных и проверьте способ возврата настроек.",13).Pad(0,5,0,16));
        return Scroll(stack);
    }
    // Archive member paths remain searchable, but shouldn't obscure the
    // actual document (for instance LICENSE.APACHE vs LICENSE.BSD).
    static string NoticeTitle(string path)
    {
        if(path=="Versions.txt")return "Версии компонентов";
        var parts=path.Split('/');
        if(parts.Length<2)return path;
        var owner=parts[0];
        string version="";
        var areas=new List<string>();
        foreach(var part in parts[1..^1])
        {
            if(part.EndsWith(".dist-info",StringComparison.Ordinal))
            {
                var name=part[..^10];
                int split=name.LastIndexOf('-');
                if(split>0&&split+1<name.Length)version=" "+name[(split+1)..];
            }
            else if(part!=owner&&part is not ("licenses" or "third_party" or "_vendor" or "src"))
                areas.Add(part);
        }
        var label=parts[^1].ToLowerInvariant() switch{
            "license" or "license.txt" or "license.md" or "licence.md" or "license.rst"=>"Лицензия",
            "notice" or "notice.md"=>"Уведомление",
            "copying" or "copying.rst" or "copying.txt"=>"Условия копирования",
            "authors" or "authors.md" or "authors.txt" or "authors.rst"=>"Авторы",
            "readme.txt"=>"Условия использования",
            "metadata.txt"=>"Сведения о компоненте",
            "license.bsd"=>"Лицензия BSD",
            "license.apache" or "license_apache"=>"Лицензия Apache",
            _=>parts[^1]
        };
        var scope=areas.Count>0?" · "+string.Join(" › ",areas):"";
        return owner+version+scope+" · "+label;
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
            {
                var label=NoticeTitle(entry.FullName);
                string candidate=label;
                for(int n=2;!options.TryAdd(candidate,"@"+entry.FullName);n++)candidate=label+" ("+n+")";
            }
        var count=Body("",13,"Muted");
        int fixedCount=0;
        string? last=null;
        bool changing=true;
        var query=Search("Поиск по компонентам",out var field,Filter);
        stack.Put(query);
        stack.Put(count.Pad(0,8,0,6));
        stack.Put(selector.Pad(0,0,0,12));
        fixedCount=stack.Children.Count;
        changing=false;
        void Filter(string text)
        {
            string[] words=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            var matches=options.Keys.Where(key=>words.All(term=>key.Contains(term,StringComparison.OrdinalIgnoreCase)||
                options[key].Contains(term,StringComparison.OrdinalIgnoreCase))).ToArray();
            changing=true;
            selector.ItemsSource=matches;
            selector.IsEnabled=matches.Length>0;
            selector.SelectedItem=matches.FirstOrDefault(x=>x==last)??matches.FirstOrDefault();
            changing=false;
            count.Text=matches.Length==0?"Ничего не найдено. Измените запрос или очистите поиск.":
                $"Документов — {matches.Length} из {options.Count}";
            DrawDocument();
        }
        void DrawDocument()
        {
            if(changing)return;
            string? selected=selector.SelectedItem as string;
            if(selected!=null&&selected==last&&stack.Children.Count>fixedCount)return;
            while(stack.Children.Count>fixedCount)stack.Children.RemoveAt(fixedCount);
            if(selected is not {} title)return;
            last=title;
            var id=options[title];
            if(!id.StartsWith('@')){Add(title,id);return;}
            stack.Put(Text(title,15,"Ink",true,true).Pad(0,5,0,4));
            using var archive=new System.IO.Compression.ZipArchive(Zip());
            using var reader=new StreamReader(archive.GetEntry(id[1..])!.Open(),Encoding.UTF8);
            stack.Put(Body(reader.ReadToEnd(),13,"Secondary").Pad(0,6,0,12));
        }
        selector.SelectionChanged+=(_,_)=>DrawDocument();
        Filter("");
        sheet.ShowContent("Лицензии",stack,[Btn("Закрыть",sheet.Dismiss,style:"Primary")],"book",710,query:field);
    }
    void OpenUpstream()=>OpenProject("https://github.com/carrierselector/CarrierSelector");
    void OpenProject(string url)
    {
        if(LocalOnly){OfferProjectLink(url,true);return;}
        try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
        catch(Exception){OfferProjectLink(url,false);}
    }
    void OfferProjectLink(string url,bool offline)
    {
        var notice=Body(offline?"Автономный режим. Адрес можно скопировать и открыть позже.":
            "Браузер не открылся. Скопируйте адрес и вставьте его в адресную строку.");
        var content=Stack(notice,Body(url,14,"AccentInk").Pad(0,10));
        System.Windows.Automation.AutomationProperties.SetLiveSetting(notice,System.Windows.Automation.AutomationLiveSetting.Polite);
        void Copy()
        {
            if(!sheet.Owns(content)||closing)return;
            if(!TryCopy(url))
            {
                notice.Text="Буфер обмена занят. Повторите копирование, когда он освободится.";
                notice.Ink("Warning");
                return;
            }
            sheet.Hide();
            if(!busy)strip.Idle("Адрес скопирован");
        }
        sheet.ShowContent("Ссылка для браузера",content,
            [Btn("Закрыть",sheet.Dismiss),Btn("Скопировать",Copy,"copy","Primary")],"external");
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
