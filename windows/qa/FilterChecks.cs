#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task FilterChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Require(bool ok,string text)=>Lab.Require(ok,"scope: "+text);
        bool Has(string part)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(part));
        CheckBox Box(string name)=>BookVisual<CheckBox>(sheet).Single(c=>AutomationProperties.GetName(c)==name);
        void Apply()=>click(BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)=="Показать"));
        int reads=fake.reads;
        Navigate(Section.Library);await wait(140);
        var sources=bookSource.Items.OfType<BookSource>().Where(x=>x.Pane==null).ToArray();
        void Set(string product)=>bookSource.SelectedItem=sources.First(s=>s.Set.Target.Product==product);
        theme("light",true,false);resize(1220,815);
        bookSource.SelectedIndex=0;
        BookTab(true);BookFile("MobiCom_mn",false);
        bookQuery.Text="ьщишсщь";await wait(130);
        Require(bookRows.Count==1&&bookRows[0].Id=="MobiCom_mn@73.0","alternate query resolves the packaged sample");
        BookFilterDialog();await wait(120);
        Require(Has("С учётом поиска   1 из 1"),"count includes text and layout spelling");
        const string reset="Применить фильтры ко всему каталогу",home="Приоритет Wi-Fi дома";
        Box(home).IsChecked=true;
        Require(Has("С учётом поиска   0 из 1"),"incompatible criterion result count");
        await shot("count-query",1);
        Box(reset).IsChecked=true;
        Require(Has("58 из 681"),"show catalog count while retaining criterion");
        sheet.Dismiss();await wait(110);
        Require(bookQuery.Text=="ьщишсщь"&&bookSelected.Count==0&&bookRows.Count==1,"cancel leaves text and filter intact");
        BookFilterDialog();await wait(110);
        Box(home).IsChecked=true;Box(reset).IsChecked=true;
        Apply();await wait(115);
        Require(bookQuery.Text==""&&bookSelected.Count==1&&bookTotal.Text.Contains("58 из 681")&&
            bookRows.All(x=>BookSet.Find(x.Id)!.Field("Приоритет звонков")=="Wi-Fi"),"clear on confirm only");
        BookClearFilter();
        Set("iPad17,2");BookFile("MTS_ru",false);bookQuery.Clear();await wait(140);
        BookFilterDialog();await wait(120);
        Require(BookVisual<CheckBox>(sheet).Count()==8,"all eight controls on 5G iPad");
        var locked=Box("Фиксированный APN раздачи");
        var editable=Box("Правка APN раздачи");
        locked.IsChecked=true;editable.IsChecked=true;
        Require(locked.IsChecked==false&&editable.IsChecked==true,"editable excludes fixed APN");
        locked.IsChecked=true;Box("Автовыбор 5G").IsChecked=true;
        Require(locked.IsChecked==true&&editable.IsChecked==false,"fixed excludes editable APN");
        Apply();await wait(120);
        Require(bookSelected.Count==2,"both independent filters applied");
        Set("iPad13,2");await wait(110);
        Require(bookSelected.Count==1&&bookSelected.Single().Label=="Фиксированный APN раздачи","retain applicable conditions only");
        theme("dark",true,false);resize(540,665);await wait(145);
        BookFilterDialog();await wait(110);
        Require(BookVisual<CheckBox>(sheet).Count()==5&&Has("до LTE")&&
            BookVisual<CheckBox>(sheet).All(c=>!AutomationProperties.GetName(c).Contains("5G")),"LTE five data controls");
        await shot("lte-filters",1.25);
        sheet.Dismiss();await wait(120);
        BookClearFilter();
        // Exercise an explicit 5G setting on an LTE-only model without
        // presenting it as an actual carrier file in the release evidence.
        var plain=BookSet.Files.First() with{Name="Тест А"};
        var filed=plain with{Name="Тест Б",Values=[..plain.Values]};
        filed.Values[Array.IndexOf(Handbook.Examples.Fields,"Выбор 5G в меню")]="Включено";
        ShowComparison([new(plain),new(filed)],0,1,false,"Проверка интерфейса · условные данные",product:BookSet.Target.Product);await wait(130);
        Require(Has("поддерживает связь до LTE")&&!Has("Включён показ 5G")&&Has("Выбор 5G в меню"),"LTE retains raw fields without 5G advice");
        await shot("lte-comparison",1);
        sheet.Dismiss();await wait(100);
        BookFilterDialog();await wait(135);Box("Правка APN раздачи").IsChecked=true;
        Set("iPad17,2");
        Apply();await wait(100);
        Require(bookSelected.Count==0&&strip.Message.Contains("Источник изменился"),"stale filter dialog ignored");
        bookSource.SelectedIndex=0;resize(1220,820);await wait(80);
        // Keep the selected package at the top even as the last page becomes visible.
        BookFile("Zong_pk",false);bookQuery.Clear();await wait(120);
        Require(bookRows.Count==33&&bookRows[0].Id=="Zong_pk@73.0"&&
            ReferenceEquals(bookIndex.Children[0],bookRows[0].Button)&&bookRows.Skip(1).All(x=>x.Id!="Zong_pk@73.0"),
            "a result from the last page is pinned");
        int pages=1;
        while(bookLimit<BookSet.Files.Length&&pages<29)
        {
            click(bookIndex.Children.OfType<ActionButton>().Single(b=>AutomationProperties.GetName(b)=="Показать ещё"));
            pages++;
        }
        await wait(190);
        Require(bookRows.Count==681&&bookRows.Select(x=>x.Id).Distinct().Count()==681&&pages==22&&bookKey.StartsWith("Zong_pk@")&&
                bookRows.Select(x=>x.Button).SequenceEqual(bookIndex.Children.OfType<ActionButton>()),
            "pinned appears exactly once over 22 pages");
        Require(fake.reads==reads&&plan.Count==0&&!busy,"no USB or plan change");
    }
}
#endif
