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
        Heading("Поиск и навигация");
        Add("Ctrl + F","Перейти к поиску в разделе или в «Загрузках»");
        Add("Ctrl + M","Найти iPhone или iPad по номеру модели в «Загрузках» и «Выпусках ОС»");
        Add("Esc","Очистить запрос или закрыть окно подсказки");
        if(railToggle.IsEnabled)Add("F6",pocket?"Открыть или закрыть меню":"Свернуть или развернуть меню");
        Add("F1","Показать эту памятку");
        Add("F5",current switch{
            Section.Library=>"Обновить список источников гида",
            Section.Storage=>"Заново проверить хранилище",
            Section.Releases=>"Проверить выпуски системы",
            Section.Downloads=>"Обновить каталог выбранной сборки",
            _ when filesOnly=>"Открыть каталог выбранной сборки",
            _=>"Перечитать данные устройства по USB"
        });
        Add("PgUp / PgDn","Листать описание с кнопки внизу окна");
        content.Put(Divider(13));
        Heading("Каталог профилей");
        Add("↓ / Enter","Из строки поиска перейти к результату");
        Add("Enter","Открыть сведения о выделенной строке");
        Add("Пробел",LocalOnly?"В «Скачанных» отметить копию для удаления":"В «Загрузках» отметить пакет или снять отметку");
        Add("Del","Запросить удаление скачанной копии с ПК");
        content.Put(Divider(13));
        Heading("Переход между разделами");
        foreach(var route in Destinations)
            if(!NeedsDeviceWindow(route.Page))
                Add("Ctrl + "+route.Caption,Sections[route.Page].Label+(route.Page==Section.Journal?" (также Ctrl + 6)":""));
        var close=Btn("Закрыть",sheet.Dismiss,style:"Primary");
        sheet.ShowContent("Сочетания клавиш",content,[close],"keyboard",530,focus:close);
    }
}
