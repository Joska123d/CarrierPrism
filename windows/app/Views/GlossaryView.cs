using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static string GlossaryCaption=>Locale.Choose("Словарь","Glossary");
    static string GlossaryLabel=>Locale.Choose("Словарь терминов","Glossary of terms");
    static string GlossaryHint=>GlossaryLabel+"   ·   Ctrl + D";

    ActionButton GlossaryShortcut()
    {
        var action=Btn(GlossaryLabel,()=>ShowGlossary(),"book","QuietButton",17);
        action.Padding=new Thickness(10,4,10,4);
        action.VerticalAlignment=VerticalAlignment.Center;
        action.FontSize=13;
        AutomationProperties.SetAcceleratorKey(action,"Ctrl+D");
        void Update()
        {
            SetButton(action,GlossaryLabel,"book");
            action.Hint(GlossaryHint);
        }
        action.Loaded+=(_,_)=>{Locale.Changed+=Update;Update();};
        action.Unloaded+=(_,_)=>Locale.Changed-=Update;
        return action;
    }
    static ActionButton GlossaryButton(string term="")
    {
        var open=Btn(GlossaryCaption,icon:"book",style:"SecondaryButton",size:16).Hint(GlossaryHint);
        open.IsVisibleChanged+=(_,_)=>{
            if(!open.IsVisible)return;
            SetButton(open,GlossaryCaption,"book");open.Hint(GlossaryHint);
        };
        open.Click+=(_,_)=>
        {
            if(!open.IsVisible||!open.IsEnabled||Window.GetWindow(open) is not ShellWindow shell)return;
            // Only the explicit help shortcuts may replace another sheet.
            if(shell.sheet.Active)
            {
                if(shell.sheet.Critical||!shell.sheet.OwnsCommand(open))return;
                shell.sheet.Hide();
            }
            shell.ShowGlossary(term);
        };
        return open;
    }

    // Display explanations in place. Opening a definition in a comparison or
    // inspector never replaces the sheet, its filters or the selected profile.
    static FrameworkElement GlossaryField(string field,out Border? explanation,double font=13.8)
    {
        var terms=ProfileGlossary.ForField(field);
        if(terms.Length==0){explanation=null;return Text(field,font,"Secondary",false,true);}
        var info=new Border().Show(false);
        explanation=info;
        var link=Btn(field,style:"QuietButton");
        link.Name="GlossaryField";
        link.Padding=new Thickness(2,1,2,1);
        link.MinHeight=20;link.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        var caption=Cols(-1,0);
        var label=caption.Put(Text("",font,"AccentInk",false,true));
        Locale.Preserve(label);
        var indicator=caption.Put(Glyph("down",13,"Muted").Pad(4),1);
        link.Content=caption;
        void State(bool shown)
        {
            indicator.Symbol=shown?"up":"down";
            label.Text=ProfileGlossary.Label(field,Locale.English);
            link.NameAs(Locale.Choose(shown?"Скрыть пояснение · ":"Объяснить · ",
                shown?"Hide explanation · ":"Explain · ")+label.Text);
        }
        bool initialLanguage=Locale.English;
        void Translate()
        {
            initialLanguage=Locale.English;
            link.Hint(Locale.Choose("Что это значит? Нажмите ещё раз, чтобы свернуть.",
                "What does this mean? Select again to collapse."));
            State(info.Visibility==Visibility.Visible);
        }
        Translate();
        link.IsVisibleChanged+=(_,_)=>{if(link.IsVisible&&initialLanguage!=Locale.English)Translate();};
        link.Click+=(_,_)=>
        {
            if(!link.IsVisible||!link.IsEnabled||Window.GetWindow(link) is not ShellWindow)return;
            bool show=info.Visibility!=Visibility.Visible;
            State(show);
            info.Show(show);
            if(!show){info.Child=null;return;}
            var content=Stack();
            Locale.Preserve(content);
            bool english=Locale.English;
            var top=content.Put(Cols(-1,0));
            var heading=top.Put(Text("",13,"AccentInk",true,true));
            var language=top.Put(Btn("",style:"QuietButton"),1);
            language.Padding=new Thickness(8,3,8,3);language.MinHeight=26;
            var entries=content.Put(Stack());
            void Paint()
            {
                heading.Text=english?"Glossary":"Словарь";
                LanguageSwitch(language,english);
                entries.Children.Clear();
                foreach(var term in terms)
                {
                    if(entries.Children.Count!=0)entries.Put(Divider(9));
                    var title=term.Abbreviation?term.Id+"  ·  "+term.Title(english):term.Title(english);
                    entries.Put(Text(title,14,"Ink",true,true).Pad(0,3));
                    entries.Put(GlossaryDefinition(term,english));
                }
            }
            language.Click+=(_,_)=>{english=!english;Paint();};
            Paint();
            info.Child=Card(content,13,"Subtle",10,null).Pad(0,2,0,9);
            Motion.Fade(info,false,true,125);
            SmoothScroll.RevealSection(link,info);
        };
        return link;
    }

    static void LanguageSwitch(ActionButton button,bool english)
    {
        string hint=english?"Читать по-русски":"Read in English";
        button.Content=english?"Русский":"English";
        button.NameAs(hint).Hint(hint);
        button.Ink("AccentInk");
    }
    static StackPanel GlossaryDefinition(GlossaryEntry entry,bool english)
    {
        var content=Stack();
        if(!english&&entry.Abbreviation)
            content.Put(Text(entry.English,12.9,"AccentInk",false,true).Pad(0,3));
        content.Put(Body(entry.Explanation(english),13.8,"Ink").Pad(0,5));
        content.Put(Text(entry.Source,12.2,"Muted",false,true).Pad(0,7));
        return content;
    }
    void ShowGlossary(string term="")
    {
        if(sheet.Active||closing||writing)return;
        HideDrawer();
        bool english=Locale.English;
        var body=Stack();
        var top=body.Put(Cols(-1,0).Pad(0,0,0,8));
        var hint=top.Put(Body(Locale.Choose("Поиск без сети · русская и английская раскладки",
            "Search offline with a Russian or English keyboard"),13.4,"Secondary").Pad(0,0,10));
        Locale.Preserve(hint);
        var language=top.Put(Btn("",style:"SecondaryButton"),1);
        Locale.Preserve(language);
        language.MinHeight=31;
        language.Padding=new Thickness(10,4,10,4);
        var host=body.Put(new Border());
        var chips=body.Put(new WrapPanel().Pad(0,8,0,0));
        var summary=body.Put(Text("",12.8,"Muted",false,true).Pad(0,6,0,8));
        Locale.Preserve(summary);
        AutomationProperties.SetLiveSetting(summary,AutomationLiveSetting.Polite);
        var rows=body.Put(Stack());
        Locale.Preserve(rows);
        var entries=new Dictionary<string,(StackPanel Panel,ActionButton Toggle,Action<bool,bool> Expand)>();
        ActionButton? first=null;
        string? selected=null;
        var search=Search(Locale.Choose("Термин или слово","Term or keyword"),out var input,s=>Filter(s));
        input.MaxLength=150;
        host.Child=search;
        foreach(string chip in new[]{"IMS","SWB","USSD","VoWiFi","APN","5G"})
        {
            var shortcut=chips.Put(Btn(chip,()=>{input.Text=chip;input.Focus();input.SelectAll();},
                style:"QuietButton").Pad(0,0,5,4));
            shortcut.Padding=new Thickness(10,3,10,3);shortcut.MinHeight=30;
            shortcut.Ink("AccentInk");
            shortcut.NameAs(Locale.Choose("Найти · ","Find · ")+chip);
            OnOff(shortcut,false,"Tint","Subtle");
        }
        void Populate()
        {
            LanguageSwitch(language,english);
            entries.Clear();rows.Children.Clear();
            foreach(var article in ProfileGlossary.All)
            {
                var panel=Stack().Pad(0,0,0,3);
                string name=(article.Abbreviation?article.Id+" · ":"")+article.Title(english);
                var toggle=panel.Put(Btn(name,style:"QuietButton"));
                toggle.Name="GlossaryTerm";toggle.Tag=article.Id;
                toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                toggle.Padding=new Thickness(9,8,9,8);
                var header=Cols(0,-1,0);
                if(article.Abbreviation)header.Put(Pill(article.Id).Pad(0,0,10));
                header.Put(Text(article.Title(english),14,"Ink",true,true),1);
                var arrow=header.Put(Glyph("down",16,"Muted").Pad(7),2);
                toggle.Content=header;
                var detail=panel.Put(new Border().Show(false));
                void Expand(bool show,bool reveal)
                {
                    if(show==(detail.Visibility==Visibility.Visible))return;
                    detail.Show(show);
                    arrow.Symbol=show?"up":"down";
                    OnOff(toggle,show,"Tint","Clear");
                    if(!show)return;
                    detail.Child??=GlossaryDefinition(article,english).Pad(12,2,12,10);
                    if(reveal)
                    {
                        Motion.Fade(detail,false,true,125);
                        SmoothScroll.RevealSection(toggle,detail);
                    }
                }
                toggle.Click+=(_,_)=>
                {
                    if(!sheet.Owns(body)||!toggle.IsVisible)return;
                    bool show=selected!=article.Id;
                    if(selected!=null&&entries.TryGetValue(selected,out var prior))prior.Expand(false,false);
                    selected=show?article.Id:null;
                    Expand(show,true);
                };
                entries.Add(article.Id,(panel,toggle,Expand));
            }
        }
        void Filter(string query,bool keep=false)
        {
            var lookup=ProfileGlossary.Lookup(query,english);
            var found=lookup.Entries;
            if(!keep)selected=lookup.Open;
            summary.Text=found.Length==0?Locale.Choose("Совпадений нет. Попробуйте другое слово или очистите поиск.",
                    "No matches. Try another word or clear the search."):
                Locale.Choose("Найдено","Found")+"  "+found.Length+" / "+ProfileGlossary.All.Length+
                (lookup.Correction==""?"":Locale.Choose("   ·   С учётом раскладки — ","   ·   Keyboard layout match — ")+lookup.Correction);
            first=null;
            rows.Children.Clear();
            foreach(var entry in found)
            {
                var view=entries[entry.Id];
                view.Expand(entry.Id==selected,false);
                rows.Put(view.Panel);
                first??=view.Toggle;
            }
        }
        language.Click+=(_,_)=>{english=!english;Populate();Filter(input.Text,true);};
        input.PreviewKeyDown+=(_,eventArgs)=>
        {
            if(eventArgs.Key is not (Key.Down or Key.Enter)||first==null)return;
            eventArgs.Handled=true;
            if(eventArgs.Key==Key.Enter)
            {
                if(!Equals(selected,first.Tag))first.RaiseEvent(new RoutedEventArgs(ActionButton.ClickEvent,first));
            }
            first.Focus();
        };
        Populate();
        if(term.Length>0)input.Text=term;else Filter("");
        var close=Btn(Locale.Choose("Закрыть","Close"),sheet.Dismiss,style:"Primary");
        sheet.ShowContent(GlossaryCaption,body,[close],"book",674,query:input,height:700);
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>
        {
            if(!sheet.Owns(body))return;
            input.Focus();input.SelectAll();
        });
    }
}
