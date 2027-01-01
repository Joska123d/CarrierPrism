using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace CarrierPrism;

public sealed partial class MainWindow
{
    static ContentControl PanelHost()=>new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    string? releaseAnchor;
    void OpenArchive(ArchivedPage entry)
    {
        if(entry.Product!=model)return;
        releaseAnchor=entry.Build;
        archive=new ProfileCursor(entry);
        var suggested=guide.Selection?.Name;
        if(suggested!=null)archive.Selection=Library.Archive.Find(entry,suggested);
        Navigate(5,en,dark);
    }
    Control DevicePage()
    {
        var n=Text("",13,Muted);var detail=PanelHost();
        var list=Choices(T("Устройства","Devices"));
        PhoneModel[] rows=[];bool filling=false;
        void Render()
        {
            if(filling)return;
            if(list.SelectedIndex<0||list.SelectedIndex>=rows.Length){detail.Content=None();return;}
            var d=rows[list.SelectedIndex];
            if(model!=d.Product)releaseAnchor=null;
            model=d.Product;
            var numbers=string.Join("    ",Library.Radios.Where(r=>r.Product==model||r.OtherProduct==model).Select(r=>r.Model).Distinct());
            if(numbers.Length==0)numbers=d.Numbers;
            var heading=Stack(7,Text(Library.ModelName(d.Label,en),23,Ink,true),Text(model+"   ·   "+d.Hardware+(d.Tablet?"   ·   Wi-Fi + Cellular":""),14,Muted));
            if(numbers.Length>0)heading.Children.Add(Text(numbers,13,Accent,true));
            var count=Text("",13,Muted);
            var view=PanelHost();
            var hasRows=new CheckBox{Content=T("Только с профилями","With profiles only"),IsChecked=onlyCatalogs,FontSize=13};
            void Refresh()
            {
                if(model!=d.Product)return;
                var index=Library.Archive;
                var releases=PickerSearch.Versions(Library.Builds[d.Product],d.SystemName,versions);
                var table=Stack(0);Button? anchor=null;
                int visible=0,withCatalog=0;
                foreach(var b in releases)
                {
                    var entry=index.Match(d,b);
                    if(onlyCatalogs&&entry==null)continue;
                    visible++;
                    string label=b.Describe(d.SystemName);
                    Control choice;
                    if(entry!=null)
                    {
                        withCatalog++;
                        var open=ActionButton(T("Профили","Profiles")+" · "+entry.Count+"   ›",()=>OpenArchive(entry),true,
                            T("Открыть профили · ","Open profiles · ")+label);
                        open.Padding=new(10,6);open.FontSize=13;open.MinHeight=33;open.MinWidth=119;
                        choice=open;
                        if(releaseAnchor==b.Build)anchor=open;
                    }
                    else
                    {
                        choice=Text(T("Без каталога","No catalog"),12,Muted);
                        ToolTip.SetTip(choice,T("В этом справочнике ещё нет профилей этой сборки.","This build has no profiles in the offline guide yet."));
                    }
                    var date=Text(b.ReleaseDay,12,Muted);
                    date.Margin=new(10,0,14,0);
                    var row=Row("*,Auto,Auto",Text(label,14,Ink,true),date,choice);
                    row.MinHeight=34;
                    table.Children.Add(new Border{Padding=new(4,8),Child=row,BorderBrush=Stroke,BorderThickness=new(0,0,0,1)});
                }
                count.Text=T("Выпуски","Releases")+"   "+visible+" / "+Library.Builds[d.Product].Length+
                    T("    ·    Каталоги  ","    ·    Catalogs  ")+withCatalog+" / "+index.For(d.Product).Length;
                view.Content=visible==0?None():Scroll(table);
                if(anchor is {} current)
                    Dispatcher.UIThread.Post(()=>{if(current.IsLoaded)current.BringIntoView();},DispatcherPriority.Loaded);
            }
            hasRows.IsCheckedChanged+=(_,_)=>{onlyCatalogs=hasRows.IsChecked==true;Refresh();};
            var input=Search(versions,T("Версия или сборка","Version or build"),q=>{versions=q;releaseAnchor=null;Refresh();});
            var top=Stack(9,heading,input,Row("*,Auto",count,hasRows));
            top.Margin=new(0,0,0,8);Refresh();
            detail.Content=Column("Auto,*",top,view);
        }
        void Filter()
        {
            rows=Library.Devices(models);
            n.Text=rows.Length+" / "+Library.Models.Length;
            filling=true;
            Fill(list,rows.Select(x=>Library.ModelName(x.Label,en)).ToArray(),Array.FindIndex(rows,m=>m.Product==model));
            filling=false;Render();
        }
        list.SelectionChanged+=(_,_)=>Render();
        var view=Browser(T("Устройства","Devices"),T("Модель, плата или A‑номер","Model, board or A-number"),models,s=>{models=s;Filter();},list,n,detail);
        Filter();return view;
    }

    Control GlossaryPage()
    {
        var n=Text("",13,Muted);var detail=PanelHost();
        var list=Choices(T("Термины","Terms"));
        GlossaryEntry[] rows=[];bool filling=false;
        void Render()
        {
            if(filling)return;
            if(list.SelectedIndex<0||list.SelectedIndex>=rows.Length){detail.Content=None();return;}
            var item=rows[list.SelectedIndex];term=item.Id;
            var name=Text(term,31,Accent,true);
            var definition=Text(item.Explanation(en),17,Ink);definition.LineHeight=27;
            var content=Stack(19,name,Text(item.Title(en),22,Ink,true),definition,
                Box(Stack(6,Text(T("Источник","Reference"),13,Accent,true),Text(item.Source,14,Muted)),15,Tint));
            var related=Library.Book.Fields.Where(f=>ProfileGlossary.ForField(f).Contains(item)).ToArray();
            if(related.Length>0)
            {
                content.Children.Add(Text(T("В сравнении профилей","In profile comparison"),16,Ink,true));
                foreach(var f in related)content.Children.Add(Text("•   "+ProfileGlossary.Label(f,en),15,Muted));
            }
            detail.Content=Scroll(content);
        }
        void Filter(bool preserve=false)
        {
            rows=ProfileGlossary.Lookup(terms,en).Entries;
            n.Text=rows.Length+" / "+ProfileGlossary.All.Length;filling=true;
            Fill(list,rows.Select(x=>x.Id).ToArray(),preserve||terms.Length==0?Array.FindIndex(rows,x=>x.Id==term):0);
            filling=false;Render();
        }
        list.SelectionChanged+=(_,_)=>Render();
        var view=Browser(T("Словарь","Glossary"),T("Термин или его значение","Term or definition"),terms,s=>{terms=s;Filter();},list,n,detail);
        Filter(true);return view;
    }
}
