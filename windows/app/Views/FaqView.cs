using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static string FaqTitle=>Locale.Choose("Частые вопросы (FAQ)","Frequently asked questions (FAQ)");
    static string RiskTitle=>Locale.Choose("Все действия с iPhone или iPad вы выполняете на свой страх и риск.",
        "You make changes to your iPhone or iPad at your own risk.");
    static string RiskText=>Locale.Choose("Автор не несёт ответственности за возможные последствия.",
        "The author is not responsible for any consequences.");

    static Border RiskNotice(string? firstStep=null)
    {
        var row=Cols(0,-1);
        var icon=row.Put(Glyph("warning",19,"Warning").Pad(0,1,10));
        icon.VerticalAlignment=VerticalAlignment.Top;
        var warnings=row.Put(Stack(),1);
        var copy=warnings.Put(Stack(Text(RiskTitle,13.8,"Warning",true,true),
                               Text(RiskText,13.2,"Warning",false,true).Pad(0,3)));
        Locale.Preserve(copy);
        // Keep the action-specific instruction ahead of the variable SIM list.
        if(!string.IsNullOrEmpty(firstStep))
            warnings.Put(Body(firstStep,13.4,"Ink").Pad(0,7));
        var notice=Card(row,13,"WarningTint",12,null);
        notice.Name="DeviceRisk";
        return notice;
    }

    ActionButton FaqLink(bool inHelp=false)
    {
        var button=Btn(inHelp?"FAQ":FaqTitle,icon:"question",style:inHelp?"SecondaryButton":"Basic")
            .Hint(FaqTitle+"   ·   Ctrl + F1");
        button.Name="OpenFaq";
        button.NameAs(FaqTitle);
        AutomationProperties.SetAcceleratorKey(button,"Ctrl+F1");
        button.Click+=(_,_)=>{
            if(!button.IsVisible||!button.IsEnabled||Window.GetWindow(button)!=this||closing||writing)return;
            if(sheet.Active)
            {
                if(!inHelp||sheet.Critical||!sheet.OwnsCommand(button))return;
                sheet.Hide();
            }
            ShowFaq();
        };
        return button;
    }

    void ShowFaq()
    {
        if(sheet.Active||closing||writing)return;
        HideDrawer();
        bool english=Locale.English;
        var body=Stack();
        body.Put(RiskNotice().Pad(0,0,0,14));
        var searchArea=body.Put(new Border());
        var chips=body.Put(new WrapPanel().Pad(0,8,0,0));
        var summary=body.Put(Text("",12.8,"Muted",false,true).Pad(1,5,0,7));
        AutomationProperties.SetLiveSetting(summary,AutomationLiveSetting.Polite);
        var list=body.Put(Stack());
        Locale.Preserve(list);
        var entries=new Dictionary<string,(StackPanel Panel,ActionButton Toggle,Action<bool,bool> Expand)>();
        ActionButton? first=null;
        string? selected=null;
        var search=Search(Locale.Choose("Вопрос или ключевое слово","Question or keyword"),out var input,s=>Filter(s));
        input.MaxLength=150;searchArea.Child=search;
        foreach(string chip in new[]{"USB",Locale.Choose("Две SIM","Dual SIM"),"VoWiFi","AirLift","ZIP",Locale.Choose("Без интернета","Offline")})
        {
            var choice=chips.Put(Btn(chip,()=>{
                if(!sheet.Owns(body))return;
                input.Text=chip;
                input.Focus();input.SelectAll();
            },style:"QuietButton").Pad(0,0,5,3));
            choice.Padding=new Thickness(10,4,10,4);
            choice.MinHeight=30;
            choice.NameAs(Locale.Choose("Найти · ","Find · ")+chip);
            choice.Tag=chip;
        }
        foreach(var item in Faq.Find("").Items)
        {
            var panel=Stack().Pad(0,0,0,4);
            string label=item.Question(english);
            var toggle=panel.Put(Btn(label,style:"QuietButton"));
            toggle.Name="FaqQuestion";toggle.Tag=item.Id;
            toggle.Padding=new Thickness(12,9,12,9);
            toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var caption=Cols(-1,0);
            caption.Put(Text(label,14,"Ink",true,true));
            var arrow=caption.Put(Glyph("down",16,"Muted").Pad(10),1);
            toggle.Content=caption;
            var detail=panel.Put(new Border().Show(false));
            void Expand(bool shown,bool reveal)
            {
                if(shown==(detail.Visibility==Visibility.Visible))return;
                detail.Show(shown);arrow.Symbol=shown?"up":"down";
                OnOff(toggle,shown);
                AutomationProperties.SetHelpText(toggle,shown?
                    Locale.Choose("Свернуть ответ","Collapse answer"):Locale.Choose("Показать ответ","Show answer"));
                if(!shown)return;
                detail.Child??=Body(item.Answer(english),14,"Secondary").Pad(12,6,12,12);
                if(!reveal)return;
                Motion.Fade(detail,false,true,130);
                SmoothScroll.RevealSection(toggle,detail);
            }
            AutomationProperties.SetHelpText(toggle,Locale.Choose("Показать ответ","Show answer"));
            toggle.Click+=(_,_)=>{
                if(!sheet.Owns(body)||!toggle.IsVisible)return;
                bool show=selected!=item.Id;
                if(selected!=null)entries[selected].Expand(false,false);
                selected=show?item.Id:null;
                if(show)Expand(true,true);
            };
            entries.Add(item.Id,(panel,toggle,Expand));
        }
        void Filter(string query)
        {
            var (items,layout)=Faq.Find(query);
            first=null;
            string trimmed=query.Trim();
            // Open a direct match. Clearing search returns to the first question.
            selected=items.Length==1||trimmed.Length==0&&items.Length>0&&ActualHeight>=640?items[0].Id:null;
            foreach(ActionButton c in chips.Children)
                OnOff(c,string.Equals(c.Tag as string,trimmed,StringComparison.OrdinalIgnoreCase),"Tint","Subtle");
            summary.Text=items.Length==0?Locale.Choose("Совпадений нет. Измените запрос или очистите поиск.",
                    "No matches. Try another word or clear the search."):
                Locale.Choose("Вопросы","Questions")+"  "+items.Length+" / "+Faq.Count+
                (layout?Locale.Choose("   ·   С учётом раскладки","   ·   Keyboard layout match"):"");
            list.Children.Clear();
            foreach(var item in items)
            {
                var view=entries[item.Id];
                view.Expand(item.Id==selected,false);
                list.Put(view.Panel);first??=view.Toggle;
            }
        }
        input.PreviewKeyDown+=(_,e)=>{
            if(e.Key is not (Key.Down or Key.Enter)||first==null)return;
            e.Handled=true;
            if(e.Key==Key.Enter&&!Equals(selected,first.Tag))
                first.RaiseEvent(new RoutedEventArgs(ActionButton.ClickEvent,first));
            first.Focus();
        };
        Filter("");
        var close=Btn(Locale.Choose("Закрыть","Close"),sheet.Dismiss,style:"Primary");
        sheet.ShowContent(FaqTitle,body,[GlossaryButton(),close],"question",695,query:input,height:744);
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{
            if(sheet.Owns(body))input.Focus();
        });
    }
}
