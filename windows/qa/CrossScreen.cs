#if QA
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task VerifyCrossSelector(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ActionButton> click)
    {
        Navigate(Section.Settings);await wait(140);
        var original=plan.ToArray();
        foreach(var lang in new[]{"ru","en"})
        {
            Lab.Log("Language "+lang);Locale.SetLanguage(lang);theme(lang=="ru"?"light":"dark",false,false);
            resize(lang=="ru"?1190:590,lang=="ru"?866:640);await wait(120);
            Lab.Require(lang=="ru"?themeTexts["system"].Text is "Система" or "Как в Windows":
                themeTexts["system"].Text=="System","stable system theme language "+lang);
            var expected=lang=="ru"?"Справочник для Cross":"Export for Cross";
            var title=BookVisual<TextBlock>(stage).Single(t=>t.Text==expected+"…");
            title.BringIntoView();await wait(125);
            var launch=BookVisual<ActionButton>(stage).Single(b=>BookVisual<TextBlock>(b).Any(t=>t==title));
            Lab.Log("Export "+lang);click(launch);await wait(260);
            var picker=BookVisual<ExportList>(sheet).Single();
            var field=BookVisual<TextBox>(sheet).First(x=>x.IsVisible&&!x.IsReadOnly);
            int total=picker.Items.Count;
            Lab.Require(total>1000&&picker.SelectedItems.Count==0&&sheet.Active&&!sheet.Critical,"empty local export "+lang);
            int realized=BookVisual<ListBoxItem>(picker).Count();
            Lab.Require(realized>0&&realized<60,$"realized {realized} of {total} rows {lang}");
            field.Text="MTN_cy";await wait(280);
            Lab.Require(picker.Items.Count>0&&picker.Items.Count<total,"bounded export selection "+lang);
            picker.SelectedIndex=0;
            var keep=(ExportRow)picker.SelectedItem;await wait(90);
            field.Text="Tele2_ru";await wait(230);
            Lab.Require(picker.SelectedItems.Count==0,"hidden export row is not confused with visible items "+lang);
            field.Text="MTN_cy";await wait(220);
            Lab.Require(picker.SelectedItems.OfType<ExportRow>().Single().Key==keep.Key,"restore exact export choice "+lang);
            var outer=Ui.Parent<ScrollViewer>(picker);
            Lab.Log($"outer {outer?.ScrollableHeight} list {picker.ActualHeight}");
            Lab.Require(outer!=null&&outer.ScrollableHeight<2&&picker.ActualHeight>=95,"single scrolling region "+lang);
            await shot("export-browser-"+lang,1);
            sheet.Dismiss();await wait(170);
            Lab.Require(!sheet.Active&&plan.SequenceEqual(original),"cancel export without affecting plan "+lang);
        }
    }
}
#endif
