using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    readonly Dictionary<string,ActionButton> themes=[];
    readonly Dictionary<string,TextBlock> themeTexts=[];
    readonly SlideSwitch motionCheck=new(),compactCheck=new(),conserveCheck=new();
    readonly TextBlock themeCaption=Text("",13,"Muted",false,true),motionCaption=Body("");
    bool painting;

    void CopyText(string data)
    {
        try{Clipboard.SetText(data);if(!busy)strip.Idle("Скопировано в буфер обмена","Good");}
        catch(System.Runtime.InteropServices.COMException){if(!busy)strip.Idle("Буфер обмена занят. Повторите ещё раз.","Warning");}
    }
    UIElement MakeSettings()
    {
        var stack=Stack();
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
                if(!ready||writing)return;
                preferences.Theme=id;ApplyPalette();QueueSettings();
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
        pref.Put(Text("Интерфейс",18,"Ink",true).Pad(0,0,0,15));
        void Add(string glyph,string title,TextBlock description,CheckBox c)
        {
            var g=Cols(0,-1,0);g.Cursor=Cursors.Hand;
            g.Put(Box(glyph,"Accent","Tint",37,19).Pad(0,0,15));
            g.Put(Stack(Text(title,15,"Ink",true),description.Pad(0,3)),1);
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
        pref.Put(Text("Проверка выпусков iOS и iPadOS",18,"Ink",true).Pad(0,0,0,15));
        Add("release","Автоматическая проверка",Body("Искать обновления при открытии раздела «Выпуски ОС», при смене модели и каждые четыре часа. В «Загрузках» обновлять список сборок всех моделей в фоне."),autoRelease);
        pref.Put(Divider(16));
        Add("calendar","Показывать кандидаты в релиз",Body("Учитывать сборки Release Candidate (RC) при поиске новых выпусков. Предварительные версии могут отличаться от финальных."),previewRelease);
        stack.Put(Card(pref,21).Pad(0,14));
        stack.Put(BoxedInfo("Размер интерфейса задаёт Windows для каждого экрана. Изменить его можно в разделе «Параметры → Система → Дисплей → Масштаб».","devicepc","Accent","Tint").Pad(0,14));
        var local=Stack();
        var tools=local.Put(Cols(-1,0));
        tools.Put(Text("Портативная версия",18,"Ink",true,true).Pad(0,0,12));
        tools.Put(Btn("Открыть Data",OpenData),1);
        local.Put(Body("Профили, избранное, настройки, кеш и данные для возврата хранятся рядом с программой. Для переноса закройте приложение и скопируйте всю папку вместе с Data.").Pad(0,8));
        local.Put(Body("Не публикуйте рабочую папку Data. Для передачи программы другому человеку используйте исходный архив.",13,"Muted").Pad(0,9));
        stack.Put(Card(local,21).Pad(0,14));

        return Scroll(stack);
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
            sheet.Explain("Папка Data недоступна","Проверьте, что папка Data лежит рядом с CarrierSelector.exe на локальном диске и открывается в Проводнике.");
        }
    }
    void SaveDisplay()
    {
        if(painting||!ready||writing)return;
        preferences.Animations=motionCheck.IsChecked==true;
        preferences.Compact=compactCheck.IsChecked==true;
        preferences.Conserve=conserveCheck.IsChecked==true;
        SetReleaseOptions(autoRelease.IsChecked==true,previewRelease.IsChecked==true);
        ApplyPalette();QueueSettings();LayoutShell();
    }
    void UpdateSettingsView()
    {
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
                b.IsEnabled=ready&&!writing;
            }
            themeCaption.Text=SystemParameters.HighContrast?"Windows управляет контрастностью.":preferences.Theme=="system"?
                "Приложение следует системной теме Windows.":"Выбранная тема действует только в CarrierSelector.";
            motionCaption.Text=SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast?
               "Плавная смена темы, подсветка кнопок, переходы между разделами и прокрутка.":"Эффекты движения отключены в параметрах Windows.";
            motionCheck.IsChecked=preferences.Animations;
            compactCheck.IsChecked=preferences.Compact;
            conserveCheck.IsChecked=preferences.Conserve;
            autoRelease.IsChecked=preferences.AutoCheck;
            previewRelease.IsChecked=preferences.Preview;
            autoRelease.IsEnabled=previewRelease.IsEnabled=ready&&!writing;
            motionCheck.IsEnabled=compactCheck.IsEnabled=conserveCheck.IsEnabled=ready&&!writing;
        }
        finally{painting=false;}
    }
    UIElement MakeAbout()
    {
        var stack=Stack();
        var header=Cols(0,-1,0);
        header.Put(Brand(66).Pad(0,0,19));
        header.Put(Stack(Text("CarrierSelector",25,"Ink",true),Text("Windows 10 / 11 x64   ·   Portable",14,"Muted",false,true).Pad(0,5)),1);
        header.Put(Pill("8.4.2","AccentInk","Tint").Pad(11),2);
        stack.Put(Card(header,24));
        var info=Stack();
        info.Put(Text("Об этом выпуске",18,"Ink",true));
        info.Put(Body("Обновлены анимации, прокрутка и подсветка кнопок заголовка. При первом запуске экономия памяти выключена. Приложение использует графическое ускорение, если оно доступно.",14,"Secondary").Pad(0,11));
        info.Put(Body("Экспериментальная поддержка iPad Wi-Fi + Cellular с iPadOS 18. Каталоги и проверка совместимости разделены по устройствам. Запись и возврат на физических iPad не проверялись.",14,"Secondary").Pad(0,8));
        info.Put(Body($"Оформление {WindowsDesktop.Current.FrameName}   ·   Сборка ОС {WindowsDesktop.Current.Build}   ·   Системный масштаб",13,"Muted").Pad(0,11));
        info.Put(Body("C# 15  ·  .NET 11.0.1  ·  Python 3.15.3  ·  pymobiledevice3 11.77.0").Pad(0,8));
        info.Put(Divider(18));
        info.Put(Text("Быстрые действия",16,"Ink",true));
        info.Put(Fact("Поиск в текущем разделе","Ctrl + F"));
        info.Put(Fact("Обновить данные","F5"));
        info.Put(Fact("Сведения о выделенном профиле","Enter / двойной щелчок"));
        info.Put(Fact("Выбрать пакет для загрузки","Пробел"));
        info.Put(Fact("Перейти в раздел","Ctrl + 1 … 9"));
        info.Put(Fact("Гид по профилям","Ctrl + G"));
        info.Put(Fact("Журнал","Ctrl + J",line:false));
        stack.Put(Card(info,21).Pad(0,14));
        var actions=new WrapPanel();
        actions.Put(Btn("Проект на GitHub",()=>OpenProject("https://github.com/Joska123d/CarrierSelector"),"external").Pad(0,0,9,9));
        actions.Put(Btn("Сравнение операторов",()=>OpenProject("https://github.com/Joska123d/CarrierSelector/blob/main/docs/portable/Operators.md"),"external").Pad(0,0,9,9));
        actions.Put(Btn("Совместимость iPad",()=>OpenProject("https://github.com/Joska123d/CarrierSelector/blob/main/docs/portable/iPad.md"),"external").Pad(0,0,9,9));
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
            ["Знаки операторов · источники"]="Operators",[".NET 11 · MIT"]="DotNet",["Windows Desktop · MIT"]="Desktop",["Компоненты .NET"]="DotNetThirdParty"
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
