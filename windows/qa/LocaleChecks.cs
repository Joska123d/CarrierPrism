#if QA
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task LocaleChecks(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click,string folder)
    {
        var readings=new Dictionary<string,string[]>();
        static IEnumerable<string> Visible(DependencyObject parent)
        {
            if(parent is UIElement {IsVisible:false} or TextBoxBase)return Array.Empty<string>();
            if(parent is TextBlock block)return [block.Text];
            return Enumerable.Range(0,VisualTreeHelper.GetChildrenCount(parent))
                .SelectMany(i=>Visible(VisualTreeHelper.GetChild(parent,i)));
        }
        resize(1248,830);
        foreach(Section section in Sections.Keys)
        {
            Navigate(section);
            await wait(235);
            readings["ru-"+section]=Visible(stage).Where(t=>t.Length!=0).Distinct().ToArray();
        }
        Navigate(Section.Settings);
        await wait(250);
        click(languageEn);
        await wait(280);
        Lab.Require(Locale.English&&preferences.Language=="en"&&pageHeading.Text=="Settings","English selection");
        foreach(Section section in Sections.Keys)
        {
            Navigate(section);
            await wait(235);
            readings["en-"+section]=Visible(stage).Where(t=>t.Length!=0).Distinct().ToArray();
            await shot("locale-en-"+section,1);
        }
        File.WriteAllText(Path.Combine(folder,"locale-ui.json"),JsonSerializer.Serialize(readings));
        Lab.Require(Sections.Keys.All(k=>navLabels[k].Text==Locale.Display(Sections[k].Label)),"all navigation labels translated");
        Navigate(Section.Profiles);
        await wait(200);
        profiles.Filter(ProfileFilter.All);
        profiles.QueryBox.Text="MTN_cy";
        await wait(430);
        var target=profiles.Model.Rows.First(r=>r.Name=="MTN_cy");
        profiles.Select(target);
        await wait(130);
        foreach(var code in new[]{"ru","en"})
        {
            Locale.SetLanguage(code);
            await wait(180);
            click(profiles.LabFilter);
            await wait(145);
            Lab.Require(profiles.FilterMenuOpen&&profiles.LabMenu!.Child.IsVisible,"visible filters "+code);
            if(code=="en")
                File.WriteAllText(Path.Combine(folder,"locale-filters.json"),JsonSerializer.Serialize(Visible(profiles.LabMenu!.Child)));
            click(profiles.LabFilter);
            await wait(95);
            Lab.Require(!profiles.FilterMenuOpen&&profiles.Model.Filter==ProfileFilter.All&&profiles.Model.Search=="MTN_cy"&&
                profiles.QueryBox.Text=="MTN_cy"&&ReferenceEquals(target,profiles.Selected),"filter, search and selected identity "+code);
        }
        var dialogText=Ui.Text("Проверить файлы");
        var dismiss=Ui.Btn("Закрыть",sheet.Dismiss);
        sheet.ShowContent("Сведения о профиле",Ui.Stack(dialogText),[dismiss],focus:dismiss);
        await wait(240);
        Lab.Require(sheet.Active&&dialogText.Text=="Verify files"&&Visible(sheet).Contains("Close"),"localized popup actions");
        dialogText.Text="Проверить обновления";
        await wait(140);
        Lab.Require(dialogText.Text=="Check for updates","localized late popup change");
        click(dismiss);
        await wait(200);
        Lab.Require(!sheet.Active&&profiles.Model.Search=="MTN_cy","popup dismiss preserves search");
        Lab.Require(Locale.Display("internet · редактируется")=="internet · editable"&&
            Locale.Display("Профили  ·  7 из 9")=="Profiles  ·  7 of 9"&&
            Locale.Display(@"C:\Папка\Профили\MTN_cy") == @"C:\Папка\Профили\MTN_cy",
            "literal APN, counters and file identities");
        Navigate(Section.Settings);
        await wait(220);
        var input=Ui.Hint(new TextBox{Text="Сеть",Width=110,Height=30},"Настройки");
        var bound=new TextBlock();
        bound.SetBinding(TextBlock.TextProperty,new Binding("Text"){Source=input,Mode=BindingMode.OneWay});
        var preserve=new TextBlock{Text="Настройки"};
        Locale.Preserve(preserve);
        var sample=new StackPanel{Opacity=0,IsHitTestVisible=false};
        sample.Children.Add(input);sample.Children.Add(bound);sample.Children.Add(preserve);
        stage.Children.Add(sample);
        await wait(120);
        input.Text="Профили";
        await wait(120);
        Lab.Require(bound.Text=="Profiles"&&input.Text=="Профили"&&preserve.Text=="Настройки"&&
            input.ToolTip is TextBlock{Text:"Settings"}&&System.Windows.Automation.AutomationProperties.GetHelpText(input)=="Settings"&&
            BindingOperations.IsDataBound(bound,TextBlock.TextProperty),"late text, binding and protected source");
        click(languageRu);
        await wait(250);
        Lab.Require(!Locale.English&&preferences.Language=="ru"&&pageHeading.Text=="Настройки"&&bound.Text=="Профили"&&
            input.ToolTip is TextBlock{Text:"Настройки"},
            "Russian selection and binding restoration");
        stage.Children.Remove(sample);
        await shot("locale-ru",1);
    }
}
#endif
