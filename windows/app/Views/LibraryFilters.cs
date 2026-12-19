using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Match only explicit file values. "No flag" is never interpreted as an enabled service.
    sealed record BookCriterion(string Label,string Field,Func<string,bool> Test)
    {
        public bool Accept(GuideFile file)=>file.Values.Length>0&&Test(file.Field(Field));
    }
    static readonly BookCriterion[] bookCriteria=[
        new("Приоритет Wi-Fi дома","Приоритет звонков",v=>v=="Wi-Fi"),
        new("Приоритет Wi-Fi в роуминге","Приоритет в роуминге",v=>v=="Wi-Fi"),
        new("VoWiFi в роуминге","VoWiFi в роуминге",v=>v=="Включено"),
        new("VoLTE по умолчанию","VoLTE по умолчанию",v=>v=="Включено"),
        new("Переключатель VoLTE","Переключатель VoLTE",v=>v=="Включено"),
        new("Кодек EVS","EVS",v=>v is "Есть" or "До SWB"),
        new("Выбор 5G в меню","Выбор 5G в меню",v=>v=="Включено"),
        new("Выбор 3G при VoLTE","Выбор 3G при VoLTE",v=>v=="Включено"),
        new("SMS через IMS в LTE","SMS через IMS в LTE",v=>v=="Включено"),
        new("USSD через IMS","USSD через IMS",v=>v=="Включено"),
        new("Правка APN интернета","APN интернета",v=>v.EndsWith(" · редактируется",StringComparison.Ordinal)),
        new("Правка APN раздачи","Режим модема",v=>v.EndsWith(" · редактируется",StringComparison.Ordinal)),
        new("Конференции по коду SIM","Сервер конференций",v=>v=="По коду сети SIM"),
        new("Настройки визуальной почты","Визуальная почта · настройки IMAP",v=>v=="Есть"),
        new("Указан сервер проверки услуг",Handbook.Server,Handbook.HasServer),
        new("Сервер услуг не указан",Handbook.Server,v=>v==Handbook.Absent)
    ];
    static readonly BookCriterion[] tabletCriteria=[
        new("Фиксированный APN раздачи","Режим модема",v=>v.EndsWith(" · фиксирован",StringComparison.Ordinal)),
        new("Автовыбор 5G","5G Авто по умолчанию",v=>v=="Включено"),
        new("Выбор 4G при 5G","Выбор 4G при 5G",v=>v=="Включено"),
        ..bookCriteria.Where(c=>c.Field is "Выбор 5G в меню" or "APN интернета" or "Режим модема" or Handbook.Server)
    ];
    readonly HashSet<BookCriterion> bookSelected=[];
    ActionButton bookFilter=null!,bookClear=null!;
    bool BookMatches(GuideFile f)=>bookSelected.All(c=>c.Accept(f));
    void BookUpdateFilter()
    {
        bool on=bookSelected.Count!=0;
        bookFilter.Show(bookPackages);
        bookClear.Show(bookPackages&&on);
        OnOff(bookFilter,on,"Tint","Field");
        bookFilter.Hint(on?"Активные фильтры · "+string.Join(", ",bookSelected.Select(c=>c.Label)):"Отбор по параметрам профиля");
        if(on)SetButton(bookClear,$"Сбросить фильтры · {bookSelected.Count}","close");
    }
    void BookClearFilter()
    {
        bookSelected.Clear();BookList(true);
    }
    void BookFilterDialog()
    {
        var active=bookSelected.ToHashSet();
        var body=Stack();
        body.Put(Body(BookSet.Title,13.8,"Secondary"));
        body.Put(Body("Должны выполняться все выбранные условия. Для фильтров по серверу учитываются только прочитанные файлы. Услуги на SIM не проверяются.",13.5).Pad(0,6,0,8));
        var count=body.Put(Text("",15,"AccentInk",true,true).Pad(0,3,0,10));
        var items=body.Put(Cols(-1,-1));
        var checks=new List<CheckBox>();
        var confirm=Btn("Показать",()=>{sheet.Hide();bookSelected.Clear();bookSelected.UnionWith(active);BookList(true);},style:"Primary");
        void Recount()
        {
            int n=BookSet.Files.Count(f=>active.All(x=>x.Accept(f)));
            count.Text=$"Подходит по параметрам   {n} из {BookSet.Files.Length}";
            if(bookActive.Pane!=null)count.Text+=$"   ·   Прочитано {BookSet.Files.Count(f=>f.Values.Length>0)}";
        }
        var criteria=BookSet.Target.Tablet?tabletCriteria:bookCriteria;
        foreach(var c in criteria)
        {
            var g=Cols(0,-1);
            var check=g.Put(new CheckBox{IsChecked=active.Contains(c),VerticalAlignment=VerticalAlignment.Center}.NameAs(c.Label));
            checks.Add(check);
            var label=g.Put(Text(c.Label,13.6,"Ink",false,true).Pad(10,4,0,4),1);
            label.Cursor=System.Windows.Input.Cursors.Hand;
            label.MouseLeftButtonUp+=(_,_)=>check.IsChecked=check.IsChecked!=true;
            check.Checked+=(_,_)=>{
                if(c.Field==Handbook.Server)
                    for(int i=0;i<checks.Count;i++)
                        if(criteria[i].Field==c.Field&&criteria[i]!=c)checks[i].IsChecked=false;
                active.Add(c);Recount();
            };
            check.Unchecked+=(_,_)=>{active.Remove(c);Recount();};
            var cell=Card(g,8,"Field",9,null).Pad(0,0,6,6);
            cell.Hint(Handbook.Tip(c.Field));items.Put(cell);
        }
        void Layout(bool small)
        {
            int cols=small?1:2;
            items.RowDefinitions.Clear();
            for(int i=0;i<items.Children.Count;i++)
            {
                if(i%cols==0)items.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                Grid.SetColumn(items.Children[i],i%cols);Grid.SetColumnSpan(items.Children[i],small?2:1);Grid.SetRow(items.Children[i],i/cols);
            }
        }
        bool narrowFilters=ActualWidth<640;
        Layout(narrowFilters);
        items.SizeChanged+=(_,e)=>{
            if(narrowFilters==(e.NewSize.Width<559))return;
            narrowFilters=!narrowFilters;
            Layout(narrowFilters);
        };
        body.Put(Body(BookSet.Target.Tablet?"Фильтры ищут явные параметры пакета iPadOS. Возможность подключения к 5G и раздачи интернета зависит от модели, сети и тарифа.":"«Приоритет Wi-Fi дома» относится к домашней сети оператора, где SIM вне роуминга. Для звонков по Wi-Fi нужны поддержка оператора и регистрация в сети.",12.9).Pad(0,6));
        if(bookQuery.Text.Trim().Length!=0)body.Put(Body("После фильтрации также учитывается строка поиска.",13,"Warning").Pad(0,5));
        Recount();
        sheet.ShowContent("Подбор по параметрам",body,[Btn("Сбросить",()=>{foreach(var c in checks)c.IsChecked=false;}),Btn("Отмена",sheet.Dismiss),confirm],"sliders",698);
    }
}
