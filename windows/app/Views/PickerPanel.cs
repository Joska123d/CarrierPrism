using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed class ChoicePicker:ComboBox
{
    public ChoicePicker() => SetResourceReference(StyleProperty,typeof(ComboBox));
    internal Action? ModelSearch {get;set;}
    internal Action? BuildSearch {get;set;}
    // Jump within the same list. No dummy rows or selection changes while
    // exploring either family. Keyboard, wheel and type-to-find stay native.
    internal void JumpFamily(bool tablet)
    {
        if(!IsDropDownOpen||GetTemplateChild("PART_Choices") is not ScrollViewer scroll)return;
        var first=Items.OfType<PhoneModel>().FirstOrDefault(m=>m.Tablet==tablet);
        if(first==null||ItemContainerGenerator.ContainerFromItem(first) is not FrameworkElement item)return;
        SmoothScroll.Cancel(scroll);
        if(Ui.Parent<ScrollContentPresenter>(item) is {} port)
            scroll.ScrollToVerticalOffset(Math.Max(0,scroll.VerticalOffset+item.TranslatePoint(new Point(),port).Y));
        else item.BringIntoView();
    }
    protected override void OnDropDownOpened(EventArgs e)
    {
        if(GetTemplateChild("PART_Families") is ContentControl bar)
        {
            bool phones=Items.OfType<PhoneModel>().Any(m=>!m.Tablet);
            bool tablets=Items.OfType<PhoneModel>().Any(m=>m.Tablet);
            if(phones&&tablets)
            {
                if(bar.Content is not Grid)
                {
                    var g=Cols(-1,-1.3,0).Pad(3,2,3,7);
                    g.MinWidth=ModelSearch!=null?293:260;
                    foreach(var tablet in new[]{false,true})
                    {
                        var text=tablet?"iPad Cellular":"iPhone";
                        var button=g.Put(Btn(text,()=>JumpFamily(tablet),tablet?"tablet":"device","QuietButton",16),tablet?1:0);
                        button.Focusable=false;
                        bool chosen=SelectedItem is PhoneModel current&&current.Tablet==tablet;
                        Ui.OnOff(button,chosen,"Tint","Subtle");
                        button.FontSize=13;
                        button.Padding=new Thickness(7,5,7,5);
                        button.Pad(tablet?3:0,0,tablet?0:3).Hint("К началу списка "+text);
                        button.NameAs("Перейти к моделям "+text);
                    }
                    if(ModelSearch!=null)
                    {
                        var lookup=g.Put(Icon("search","Поиск по номеру модели",()=>
                        {
                            if(IsEnabled&&IsDropDownOpen)ModelSearch?.Invoke();
                        }).Pad(4),2);
                        lookup.Focusable=false;
                        lookup.Hint(Locale.Choose("Название, идентификатор или номер модели · Ctrl + M",
                            "Model name, identifier or A-number · Ctrl + M"));
                    }
                    bar.Content=g;
                }
                else if(bar.Content is Grid options)
                {
                    for(int i=0;i<2;i++)
                        if(options.Children[i] is ActionButton jump)
                            Ui.OnOff(jump,SelectedItem is PhoneModel current&&current.Tablet==(i==1),"Tint","Subtle");
                }
            }
            else if((phones||tablets)&&ModelSearch!=null)
            {
                var button=Btn(Locale.Choose("Найти модель","Find a model"),()=>
                {
                    if(IsEnabled&&IsDropDownOpen)ModelSearch?.Invoke();
                },"search","SecondaryButton",16).Pad(6,1,6,6);
                button.NameAs("Поиск по номеру модели");
                button.Hint(Locale.Choose("Название, идентификатор или номер модели · Ctrl + M",
                    "Model name, identifier or A-number · Ctrl + M"));
                button.Focusable=false;
                bar.Content=button;
            }
            else if(BuildSearch!=null&&Items.Count>0)
            {
                var find=Btn(Locale.Choose("Поиск сборки","Find a build"),()=>
                {
                    if(IsEnabled&&IsDropDownOpen)BuildSearch?.Invoke();
                },"search","QuietButton",16).Pad(3,1,3,5);
                find.Name="SearchBuilds";
                find.Hint(Locale.Choose("Поиск по версии или коду сборки · Ctrl + B","Search by version or build number · Ctrl + B"));
                find.Focusable=false;
                bar.Content=find;
            }
            else bar.Content=null;
        }
        base.OnDropDownOpened(e);
    }
    protected override DependencyObject GetContainerForItemOverride()=>new PickerRow();
    protected override void PrepareContainerForItemOverride(DependencyObject element,object item)
    {
        base.PrepareContainerForItemOverride(element,item);
        if(element is PickerRow row && item is PhoneModel m)
            Ui.Hint(row,!m.Tablet&&m.Numbers==""?"":m.Help);
    }
}

// ComboBoxItem normally focuses a row as soon as the mouse enters it. For
// a clipped row this reveals the next row under the pointer and repeats.
// Suppress only that focus request. Click, wheel and keyboard remain native.
internal sealed class PickerRow:ComboBoxItem
{
    public PickerRow() => SetResourceReference(StyleProperty,typeof(ComboBoxItem));
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        var viewport=Ui.Parent<ScrollContentPresenter>(this);
        if(viewport!=null)
        {
            double top=TranslatePoint(new Point(),viewport).Y;
            if(top<-.01||top+ActualHeight>viewport.ActualHeight+.01)
            {
                e.Handled=true;
                return;
            }
        }
        base.OnMouseEnter(e);
    }
}

public sealed class PickerPanel:StackPanel
{
    public PickerPanel()
    {
        Loaded+=(_,_)=>{if(Ui.Parent<ScrollViewer>(this) is {} viewer)SmoothScroll.Install(viewer);};
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // Do not arm the ComboBox's drag-to-select timer as a press passes
        // over the items host. The scroll bar is a sibling, outside this panel.
        if(e.StylusDevice==null)e.Handled=true;
    }
}

internal interface IPickerLines { string Caption { get; } }

// Even if the closed field is only a few characters wide, the regional
// suffix must still distinguish the two models. The popup uses the full name.
public sealed class PickerCaption:IMultiValueConverter
{
    public object Convert(object[] values,Type targetType,object parameter,CultureInfo culture)
    {
        if(values[0]==DependencyProperty.UnsetValue||values[0]==null)return "";
        if(values[0] is IPickerLines lines)return lines.Caption;
        if(values is [IosChoice release,_,string system])return release.Describe(system);
        if(values[0] is not PhoneModel m||values[1] is not double width)
            return values[0].ToString()??"";
        if(m.Tablet)
        {
            var name=m.Label;
            if(width<266)name=name.Replace("до 512 ГБ","≤512 ГБ").Replace("1–2 ТБ","≥1 ТБ");
            if(width<222&&name.Contains(" · "))name=name.Replace("iPad ","").Replace("(","").Replace(")","").Replace(" · "," ");
            if(width<175)name=name.Replace("iPad ","").Replace("2018","18").Replace("2020","20").Replace("12,9″","12,9");
            return name;
        }
        if(m.Region=="")
        {
            if(m.Product=="iPhone14,6"&&width<242)return "iPhone SE 3";
            return width<175&&m.Label.Length>14?m.Label.Replace("iPhone ",""):m.Label;
        }
        if(width>=300)return m.Label;
        var suffix=m.Region=="США"?"США":"Мир";
        if(width>=207)return $"{m.Name} · {suffix}";
        var shortName=m.Name.Replace("iPhone ","");
        if(width>=160)return $"{shortName} · {suffix}";
        return shortName+" · "+(suffix=="США"?"US":"INT");
    }
    public object[] ConvertBack(object value,Type[] targetTypes,object parameter,CultureInfo culture)=>
        throw new NotSupportedException();
}
