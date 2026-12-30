using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    sealed class PickerResults<T> where T:class
    {
        readonly ListBox list=new(){Name="PickerMatches",IsTextSearchEnabled=false};
        readonly TextBlock status=Body("",13);
        readonly Func<T,string> caption;
        readonly Func<T,string>? subtitle;
        readonly TextBlock navigation=Natural("↑ ↓   ·   PgUp  PgDn   ·   Enter",12,"Muted");
        readonly Action<T?> selection;
        public readonly Grid View=Rows(0,-1);
        public PickerResults(Func<T,string> caption,Action<T?> selection,Func<T,string>? subtitle=null)
        {
            this.caption=caption;this.selection=selection;this.subtitle=subtitle;
            list.SetResourceReference(StyleProperty,"FlatList");
            list.SelectionChanged+=(_,_)=>selection((list.SelectedItem as ListBoxItem)?.Tag as T);
            View.Height=176;
            var head=View.Put(Cols(-1,0).Pad(3,0,6,6));
            AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
            head.Put(status);
            head.Put(navigation.Pad(0,0,3,0),1);
            navigation.VerticalAlignment=VerticalAlignment.Center;
            head.SizeChanged+=(_,_)=>navigation.Show(head.ActualWidth>=335&&list.Items.Count>0);
            View.Put(list,0,1);
        }
        public void Show(T[] matches,bool selectSingle=true)
        {
            list.Items.Clear();
            selection(null);
            status.Text=matches.Length==0?Locale.Choose("Совпадений нет. Esc очистит поиск.","No matches. Press Esc to clear."):
                Locale.Choose("Найдено · ","Matches · ")+matches.Length;
            navigation.Show(View.ActualWidth>=344&&matches.Length>0);
            list.NameAs(status.Text);
            foreach(var m in matches)
            {
                var name=caption(m);
                var extra=subtitle?.Invoke(m)??"";
                FrameworkElement content;
                if(extra!="")
                {
                    content=Stack(Text(name,13.5,"Ink",true,true),Text(extra,12.4,"Secondary",false,true)).Pad(6,3);
                    name+=" · "+extra;
                }
                else content=Text(name,13.5,"Ink",false,true).Pad(6,5);
                content.VerticalAlignment=VerticalAlignment.Center;
                var row=new ListBoxItem {Content=content,Tag=m,Height=double.NaN,MinHeight=38}.NameAs(name);
                row.SetResourceReference(StyleProperty,"CatalogItem");
                list.Items.Add(row);
            }
            if(selectSingle&&matches.Length==1)list.SelectedIndex=0;
            if(matches.Length!=0)list.ScrollIntoView(list.Items[0]);
            list.IsEnabled=matches.Length!=0;
        }
        public void Keys(TextBox text,ActionButton apply,Func<bool>? singleNumber=null)
        {
            void Press(object sender,KeyEventArgs e)
            {
                if(e.Handled||Keyboard.Modifiers!=ModifierKeys.None)return;
                if(!View.IsVisible&&!(e.Key==Key.Enter&&sender==text&&singleNumber?.Invoke()==true))return;
                if(e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown && list.Items.Count>0 && sender==text)
                {
                    // Navigate from the edit field without giving up the caret.
                    // Estimate a page in visible rows, not display pixels.
                    int last=list.Items.Count-1;
                    bool forward=e.Key is Key.Down or Key.PageDown;
                    int pageHeight=(int)list.ActualHeight;
                    var first=(ListBoxItem)list.Items[0];
                    int page=Math.Max(1,(int)(pageHeight/Math.Max(first.ActualHeight,first.MinHeight)));
                    int step=e.Key is Key.PageUp or Key.PageDown?page:1;
                    int next=list.SelectedIndex<0?(forward?0:last):Math.Clamp(list.SelectedIndex+(forward?step:-step),0,last);
                    list.SelectedIndex=next;list.ScrollIntoView(list.Items[next]);
                    e.Handled=true;
                }
                else if(e.Key==Key.Enter&&apply.IsEnabled&&!e.IsRepeat)
                {
                    e.Handled=true;apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,apply));
                }
            }
            text.PreviewKeyDown+=Press;
            list.PreviewKeyDown+=Press;
        }
    }

    void LookupBuild()
    {
        if(iphone.SelectedItem is not PhoneModel source||sheet.Active||current!=Section.Downloads||
           !CanPickFirmware||!ios.IsVisible||!ios.IsEnabled)return;
        ios.IsDropDownOpen=false;
        IosChoice? pick=null;
        var choices=ios.Items.OfType<IosChoice>().ToArray();
        bool SameModel()=>!closing&&!closed&&current==Section.Downloads&&CanPickFirmware&&
            ReferenceEquals(iphone.SelectedItem,source)&&ios.IsVisible;
        bool StillHere()=>SameModel()&&ios.Items.OfType<IosChoice>().SequenceEqual(choices);
        var apply=Btn(Locale.Choose("Выбрать сборку","Select build"),style:"Primary");
        apply.IsEnabled=false;
        string intro=source.Label+" · "+source.SystemName;
        var heading=Body(intro,14,"Secondary");
        AutomationProperties.SetLiveSetting(heading,AutomationLiveSetting.Polite);
        var results=new PickerResults<IosChoice>(x=>x.ToString(),x=>{pick=x;apply.IsEnabled=x!=null;});
        void Describe(string value)
        {
            var matches=PickerSearch.Versions(choices,source.SystemName,value);
            results.Show(matches,matches.Length==1&&PickerSearch.ExactVersion(matches[0],source.SystemName,value));
        }
        var search=Search(Locale.Choose("Версия, номер сборки, beta или RC","Version, build number, beta or RC"),out var field,Describe);
        GuardNumber(field,Describe,PickerSearch.Limit);
        results.Keys(field,apply);
        var panel=Stack(heading,search.Pad(0,12),results.View.Pad(0,12));
        apply.Click+=(_,_)=>
        {
            if(!sheet.Owns(panel)||pick==null)return;
            if(!StillHere())
            {
                // A background catalog refresh can remove or replace a target.
                // Keep the search, but require a new explicit selection.
                if(SameModel()&&ios.Items.Count>0)
                {
                    choices=ios.Items.OfType<IosChoice>().ToArray();
                    heading.Text=Locale.Choose("Список обновился. Выберите сборку ещё раз.","The list changed. Select a build again.");
                    results.Show(PickerSearch.Versions(choices,source.SystemName,field.Text),false);
                    field.Focus();
                    return;
                }
                heading.Text=Locale.Choose("Список обновился. Откройте поиск заново.","The list changed. Reopen search.");
                apply.IsEnabled=false;field.IsEnabled=false;results.View.IsEnabled=false;
                return;
            }
            sheet.Dismiss();
            if(!StillHere()||!ios.IsEnabled)return;
            ios.SelectedItem=pick;
            ios.Focus();
        };
        Describe("");
        sheet.ShowContent(Locale.Choose("Поиск сборки","Find a build"),
            panel,
            [Btn("Отмена",sheet.Dismiss),apply],"search",520,query:field);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,()=>
        {
            if(sheet.Owns(panel)&&field.IsVisible&&field.IsEnabled)field.Focus();
        });
    }
}
