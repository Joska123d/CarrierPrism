using System.Windows;
using System.Windows.Input;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    // Keep shortcuts stable even if the sidebar is reordered.
    static readonly (Section Page,Key Key,string Caption)[] Destinations=[
        (Section.Wizard,Key.D0,"0"),(Section.Profiles,Key.D1,"1"),(Section.Downloads,Key.D2,"2"),
        (Section.Releases,Key.D9,"9"),(Section.Storage,Key.D3,"3"),(Section.Recovery,Key.D4,"4"),
        (Section.Library,Key.G,"G"),(Section.Guide,Key.D5,"5"),(Section.Journal,Key.J,"J"),
        (Section.Settings,Key.D7,"7"),(Section.About,Key.D8,"8")
    ];
    bool OpenShortcut(Key key)
    {
        if(key==Key.D){ShowGlossary();return true;}
        if(key==Key.B&&current==Section.Downloads&&CanPickFirmware&&ios.IsVisible)
        {
            HideDrawer();
            LookupBuild();
            return true;
        }
        if(key==Key.D6)key=Key.J;
        foreach(var route in Destinations)
        {
            if(key!=route.Key)continue;
            Navigate(route.Page);return true;
        }
        return false;
    }

    void KeyReference()
    {
        if(sheet.Active||closing||writing)return;
        HideDrawer();
        var content=Stack();
        void Heading(string label)=>content.Put(Text(label,15,"Ink",true,true).Pad(0,0,0,7));
        void Add(string shortcut,string label)
        {
            var row=content.Put(Cols(106,-1).Pad(0,3,0,3));
            var key=Card(Text(shortcut,13,"AccentInk",true).Center(),4,"Tint",7,"Frame");
            row.Put(key.Pad(0,0,12));
            row.Put(Text(label,14,"Secondary",false,true),1);
        }
        Heading(Locale.Choose("Поиск и навигация","Search and navigation"));
        Add("Ctrl + F1",FaqTitle);
        Add("Ctrl + D",Locale.Choose("Открыть словарь терминов без интернета","Open the offline glossary"));
        Add("Ctrl + F",Locale.Choose("Перейти к поиску в разделе или в «Загрузках»","Search here or in Downloads"));
        Add("Ctrl + M",Locale.Choose("Найти модель по названию, идентификатору или номеру в «Загрузках» и «Выпусках ОС»",
            "Search by model name, identifier or A-number in Downloads and OS releases"));
        Add("Ctrl + B",Locale.Choose("Найти сборку для выбранной модели в «Загрузках»",
            "Find a build for the selected model in Downloads"));
        Add("Esc",Locale.Choose("Очистить запрос или закрыть окно подсказки","Clear the search or dismiss a dialog"));
        if(railToggle.IsEnabled)Add("F6",pocket?Locale.Choose("Открыть или закрыть меню","Open or close the menu"):
            Locale.Choose("Свернуть или развернуть меню","Collapse or expand the menu"));
        Add("F1",Locale.Choose("Показать эту памятку","Show this shortcut guide"));
        Add("F5",current switch{
            Section.Library=>Locale.Choose("Обновить список источников гида","Refresh sources in the profile guide"),
            Section.Storage=>Locale.Choose("Заново проверить хранилище","Check storage again"),
            Section.Releases=>Locale.Choose("Проверить выпуски системы","Check for OS releases"),
            Section.Downloads=>Locale.Choose("Обновить каталог выбранной сборки","Refresh the catalog for this build"),
            _ when filesOnly=>Locale.Choose("Открыть каталог выбранной сборки","Open the catalog for this build"),
            _=>Locale.Choose("Перечитать данные устройства по USB","Read device information over USB again")
        });
        Add("PgUp / PgDn",Locale.Choose("Листать описание с кнопки внизу окна","Scroll while a footer button has focus"));
        content.Put(Divider(13));
        Heading(Locale.Choose("Каталог профилей","Profile catalog"));
        Add("↓ / Enter",Locale.Choose("Из строки поиска перейти к результату","Jump from search to the results"));
        Add("Enter",Locale.Choose("Открыть сведения о выделенной строке","Show details for the selected row"));
        Add(Locale.Choose("Пробел","Space"),LocalOnly?
            Locale.Choose("В «Скачанных» отметить копию для удаления","Mark a downloaded copy for removal"):
            Locale.Choose("В «Загрузках» отметить пакет или снять отметку","Select or clear a package in Downloads"));
        Add("Del",Locale.Choose("Запросить удаление скачанной копии с ПК","Request removal of a downloaded copy from the PC"));
        content.Put(Divider(13));
        Heading(Locale.Choose("Переход между разделами","Go to a section"));
        foreach(var route in Destinations)
            if(!NeedsDeviceWindow(route.Page))
                Add("Ctrl + "+route.Caption,Locale.Display(Sections[route.Page].Label)+
                    (route.Page==Section.Journal?Locale.Choose(" (также Ctrl + 6)"," (also Ctrl + 6)"):""));
        var close=Btn(Locale.Choose("Закрыть","Close"),sheet.Dismiss,style:"Primary");
        sheet.ShowContent(Locale.Choose("Сочетания клавиш","Keyboard shortcuts"),content,[FaqLink(true),GlossaryButton(),close],"keyboard",530,focus:close);
    }
}
