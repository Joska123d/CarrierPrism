using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Match only explicit file values. "No flag" is never interpreted as an enabled service.
    sealed record BookCriterion(string Label,string Field,Func<string,bool> Test,
        Func<GuideFile,bool>? Requires=null,string? Explanation=null)
    {
        public bool Accept(GuideFile file)=>file.Values.Length>0&&Test(file.Field(Field))&&
            (Requires==null||Requires(file));
        internal string Help=>Explanation??Handbook.Tip(Field);
    }
    static readonly BookCriterion[] bookCriteria=[
        new("Приоритет Wi-Fi дома","Приоритет звонков",v=>v=="Wi-Fi"),
        new("Приоритет Wi-Fi в роуминге","Приоритет в роуминге",v=>v=="Wi-Fi",
            f=>f.Field("VoWiFi в роуминге")=="Включено",
            "В профиле звонки по Wi-Fi в роуминге явно разрешены и для них выбран приоритет Wi-Fi. Условия и стоимость уточните у оператора."),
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
    static readonly BookCriterion[] lteCriteria=tabletCriteria.Where(c=>!c.Field.Contains("5G",StringComparison.Ordinal)).ToArray();
    static BookCriterion[] CriteriaFor(Firmware t)=>!t.Tablet?bookCriteria:
        NetworkGuide.For(t.Product)==RadioClass.LteOnly?lteCriteria:tabletCriteria;
    readonly HashSet<BookCriterion> bookSelected=[];
    void AdaptCriteria(Firmware before,Firmware after)
    {
        if(before.Tablet!=after.Tablet)bookSelected.Clear();
        else bookSelected.IntersectWith(CriteriaFor(after));
    }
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
        bookSelected.Clear();BookRefilter();
    }
    void BookRefilter()
    {
        if(bookPackages&&bookUnavailable!="")
        {
            if(BookView.Selected(bookUnavailable) is {} f&&BookMatches(f)&&BookTextMatches(f,new(bookQuery.Text)))
            {
                bookKey=f.Id;bookUnavailable="";
            }
            BookList(false);BookDraw(false);BookReveal();
            return;
        }
        BookList(true);
    }
    void BookFilterDialog()
    {
        if(closing||sheet.Active||current!=Section.Library||!bookPackages)return;
        var source=bookActive;
        var view=BookView;
        var active=bookSelected.ToHashSet();
        var criteria=CriteriaFor(source.Set.Target);
        string initial=bookQuery.Text;
        var query=new ProfileSearch(initial);
        var searched=view.Files.Where(f=>BookTextMatches(f,query)).ToArray();
        var body=Stack();
        body.Put(Body(bookKits?"Комплект CarrierPrism":BookSet.Title,13.8,"Secondary"));
        body.Put(Body("Должны выполняться все выбранные условия. Для фильтров по серверу учитываются только прочитанные файлы. Услуги на SIM не проверяются.",13.5).Pad(0,6,0,8));
        var count=body.Put(Text("",15,"AccentInk",true,true).Pad(0,3,0,10));
        bool clearSearch=false;
        var checks=new List<CheckBox>();
        var confirm=Btn("Показать",()=>{
            if(closing||!sheet.Owns(body))return;
            sheet.Hide();
            if(current!=Section.Library||!bookPackages||!ReferenceEquals(view,BookView)||!source.Set.Target.Same(BookSet.Target)||
               bookActive.Pane!=source.Pane||initial!=bookQuery.Text)
            {
                Say("Источник изменился. Откройте фильтры ещё раз.","Warning");
                return;
            }
            if(clearSearch)BookResetQuery();
            bookSelected.Clear();bookSelected.UnionWith(active);BookRefilter();
        },style:"Primary");
        void Recount()
        {
            var scope=clearSearch?view.Files:searched;
            int n=scope.Count(f=>active.All(x=>x.Accept(f)));
            count.Text=query.Length==0||clearSearch?$"Подходит по параметрам   {n} из {scope.Length}":
                $"С учётом поиска   {n} из {scope.Length}";
            if(source.Pane!=null)count.Text+=$"   ·   Прочитано {scope.Count(f=>f.Values.Length>0)}";
            count.Ink(n==0?"Warning":"AccentInk");
        }
        if(query.Length!=0)
        {
            var any=body.Put(new CheckBox{
                Content=Body(bookKits?"Очистить поиск и применить фильтры ко всему комплекту":"Очистить поиск и применить фильтры ко всему каталогу",13.3,"Secondary").Pad(6),
                HorizontalAlignment=HorizontalAlignment.Left
            }.NameAs(bookKits?"Применить фильтры ко всему комплекту":"Применить фильтры ко всему каталогу").Pad(1,0,1,10));
            any.Checked+=(_,_)=>{clearSearch=true;Recount();};
            any.Unchecked+=(_,_)=>{clearSearch=false;Recount();};
        }
        var items=body.Put(Cols(-1,-1));
        foreach(var c in criteria)
        {
            var check=new CheckBox{IsChecked=active.Contains(c),MinHeight=32,
                Content=Text(c.Label,13.6,"Ink",false,true).Pad(8,3,0,3)}.NameAs(c.Label);
            checks.Add(check);
            System.Windows.Automation.AutomationProperties.SetHelpText(check,c.Help);
            check.Checked+=(_,_)=>{
                // A fixed APN cannot also be editable. An operator server
                // cannot be both present and absent.
                for(int i=0;i<checks.Count;i++)
                    if(criteria[i].Field==c.Field&&criteria[i]!=c)checks[i].IsChecked=false;
                active.Add(c);Recount();
            };
            check.Unchecked+=(_,_)=>{active.Remove(c);Recount();};
            var cell=Card(check,6,"Field",9,null).Pad(0,0,6,6);
            cell.Hint(c.Help);items.Put(cell);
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
        body.Put(Body(criteria==lteCriteria?"Модель поддерживает связь до LTE. Здесь доступны фильтры по APN, раздаче и серверу проверки услуг.":
            BookSet.Target.Tablet?"Фильтры ищут явные параметры пакета iPadOS. Возможность подключения к 5G и раздачи интернета зависит от модели, сети и тарифа.":"«Дома» означает в сети своего оператора. Для приоритета Wi-Fi в роуминге ищем в файле и разрешение звонков, и приоритет Wi-Fi. Услугу уточните у оператора.",12.9).Pad(0,6));
        Recount();
        sheet.ShowContent("Подбор по параметрам",body,[Btn("Сбросить",()=>{foreach(var c in checks)c.IsChecked=false;}),Btn("Отмена",sheet.Dismiss),confirm],"sliders",698);
    }
}
