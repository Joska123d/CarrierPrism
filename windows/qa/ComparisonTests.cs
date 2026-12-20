#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task ComparisonChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                               Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Activate();Navigate(Section.Profiles);
        await wait(150);
        int reads=fake.reads;
        var before=plan.ToArray();
        var original=NativeCurrent(profiles)!;
        Lab.Require(original!=null&&original.Name=="Tele2_ru","active line exact profile");
        var selected=profiles.Model.Rows.First(r=>r.Name=="MobiCom_mn");
        Compare(profiles,selected);
        await wait(160);
        var pair=BookVisual<ComboBox>(sheet).ToArray();
        Lab.Require(pair.Length==2&&pair[0].SelectedItem is BookRevision { Local.Name:"Tele2_ru" }&&
            pair[1].SelectedItem is BookRevision {Local.Name:"MobiCom_mn"},"opens with SIM and selection");
        var stored=new ProfileComparison(GuideFile.From(original!),GuideFile.From(selected),original!.Data,selected.Data);
        Lab.Require(stored.Total==16&&BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Различий   "+stored.Differences+" из 16"),
            "partial fixtures do not fabricate additional parameters");
        var extra=selected.Data with{Features=new(selected.Data.Features){["Новый параметр"]="Появился"}};
        var later=new ProfileComparison(GuideFile.From(original),GuideFile.From(selected),original.Data,extra);
        Lab.Require(later.Total==17&&later.Differences==stored.Differences+1&&later.Groups[^1].Items[0].Name=="Новый параметр",
                    "unknown future field stays visible once");
        var options=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(options.Length>=2&&options[0].IsChecked==true,"same toggles as in guide");
        options[1].IsChecked=true;
        await wait(120);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text==Handbook.Tip("EVS")),"plain language explanation");
        await shot("catalog-diff",1);
        var search=BookVisual<TextBox>(sheet).Single(t=>t.Name=="SearchBox");
        bool Visible(string field)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text==field);
        search.Text="раздача";await wait(70);
        Lab.Require(Visible("Режим модема")&&!Visible("EVS"),"search by a service synonym");
        search.Text="hotspot";await wait(55);
        string clipboard="";
        publishToClipboard=text=>clipboard=text;
        ActionButton CopyButton(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        var swap=CopyButton("Поменять местами");
        click(swap);await wait(90);
        Lab.Require(pair[0].SelectedItem is BookRevision { Local.Name:"MobiCom_mn" }&&
                pair[1].SelectedItem is BookRevision { Local.Name:"Tele2_ru" }&&search.Text=="hotspot"&&
                options[1].IsChecked==true,"swap retains search and hints");
        click(swap);
        Press(sheet,Key.F,true);await wait(60);
        Lab.Require(search.IsKeyboardFocused&&search.SelectedText=="hotspot","find in comparison");
        Press(search,Key.Escape);await wait(55);
        Lab.Require(sheet.Active&&search.Text.Length==0,"escape clears before closing");
        search.Text="hotspot";await wait(60);
        click(CopyButton("Скопировать"));await wait(55);
        var note=BookVisual<TextBlock>(sheet).Single(t=>t.Text=="Скопировано для сообщения");
        Lab.Require(Ui.Parent<ScrollViewer>(note)==null,"copy feedback remains pinned");
        Lab.Require(Visible("Скопировано для сообщения")&&clipboard.Contains("Режим модема")&&clipboard.Contains(" → ")&&
            !clipboard.Contains("hotspot")&&!clipboard.Contains("EVS")&&!clipboard.Contains("SIM 1")&&
            !clipboard.Contains('\t'),"only visible fields in message, no user search");
        click(CopyButton("В таблицу"));await wait(55);
        var cells=clipboard.Split(Environment.NewLine);
        Lab.Require(cells.Length==2&&cells.All(line=>line.Split('\t').Length==5)&&cells[1].Contains("Режим модема"),
            "filtered table consistent columns");
        foreach(var bad in new[]{" =111+1","\t+100","\u200e@bad","-1","\n＝test"})
            Lab.Require(ComparisonText.Cell(bad).StartsWith("'")&&!ComparisonText.Cell(bad).Any(char.IsControl),
                        "literal spreadsheet cell");
        publishToClipboard=_=>throw new InvalidOperationException("test");
        click(CopyButton("Скопировать"));await wait(50);
        Lab.Require(Visible("Буфер обмена занят. Повторите копирование."),"clipboard refused, no success label");
        search.Text="VoWiFi";await wait(60);
        Lab.Require(!Visible("Режим модема")&&!Visible("Приоритет звонков")&&
                    Visible("В найденных строках нет видимых различий. Часть значений может быть неизвестна."),"matching unchanged fields explained");
        Lab.Require(!CopyButton("Скопировать").IsEnabled&&!CopyButton("В таблицу").IsEnabled,"empty fields cannot export");
        var reveal=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Показать все значения");
        click(reveal);await wait(80);
        Lab.Require(options[0].IsChecked==false&&Visible("Приоритет звонков")&&!Visible("EVS"),"targeted reveal");
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("По запросу   0 из 4")),"filtered count separate");
        var unknown=ComparisonText.Format("a","b","c","s","n",[new("g",[new("f","Нет данных","Нет данных")])],false);
        Lab.Require(unknown.Contains("в обоих файлах")&&!unknown.Contains("одинаково"),"unknown never promises same behavior");
        foreach(var width in new[]{480,620,930,1240})
        {
            resize(width,width<650?630:780);theme(width is 480 or 930?"dark":"light",false,false);
            await wait(140);
            Lab.Require((Grid.GetRow(pair[1])==1)==(width<650)&&Visible("Приоритет звонков")&&
                pair[1].SelectedItem is BookRevision { Local.Name:"MobiCom_mn" }&&search.Text=="VoWiFi",
                "responsive pair retains selection and filter "+width);
            var label=BookVisual<TextBlock>(sheet).First(t=>t.Text=="Приоритет звонков");
            Lab.Require(Grid.GetColumnSpan(label)==(width<650?2:1),"layout changes at threshold "+width);
            await shot("fields-"+width,1);
        }
        search.Text="абвxyz000";await wait(60);
        Lab.Require(Visible("Параметры не найдены. Проверьте запрос."),"zero results");
        search.Text="смс";await wait(90);
        Lab.Require(Visible("SMS через IMS в LTE")&&!Visible("Режим модема"),"localized SMS");
        search.Clear();await wait(80);
        Lab.Require(Visible("EVS")&&Visible("Режим модема"),"clearing search preserves all rows");
        pair[1].SelectedIndex=pair[0].SelectedIndex;
        await wait(110);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Выберите разные профили."),"same profile prompt");
        sheet.Dismiss();await wait(100);
        Navigate(Section.Downloads);
        var row=downloads.Model.Rows.First(r=>r.Name=="MegaFon_ru");
        Compare(downloads,row);
        await wait(115);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text.StartsWith("Загрузки · ")),"catalog source visible");
        await shot("catalog-download",1);
        sheet.Dismiss();
        Lab.Require(fake.reads==reads&&before.SequenceEqual(plan),"comparison never reads USB or changes plan");
    }
}
#endif
