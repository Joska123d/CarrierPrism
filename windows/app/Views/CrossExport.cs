using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using CarrierPrism.Transfer;
using static CarrierSelector.Ui;
using CrossKey=CarrierPrism.Transfer.Selection;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    internal ActionButton CrossExportButton()
    {
        string Label()=>Locale.Choose("Справочник для Cross…","Export for Cross…");
        var button=Btn(Label(),ShowCrossExport,"book","SecondaryButton");
        void Paint()=>SetButton(button,Label(),"book");
        button.Loaded+=(_,_)=>{Locale.Changed+=Paint;Paint();};
        button.Unloaded+=(_,_)=>Locale.Changed-=Paint;
        return button;
    }

    sealed record ExportRow(CrossKey Key,string Caption)
    {
        public string Description=>Caption;
        public override string ToString()=>Caption;
    }

    sealed class ExportList:ListBox
    {
        public void Mark(IEnumerable<ExportRow> rows)=>SetSelectedItems(rows);
    }

    void ShowCrossExport()
    {
        if(writing||closing||sheet.Active)return;
        string L(string ru,string en)=>Locale.Choose(ru,en);
        string title=L("Справочник для Cross","Export for Cross");
        try
        {
            var book=ReferencePack.Embedded();
            var models=book.Snapshots.DistinctBy(x=>x.Target.Product).ToArray();
            string ModelLabel(Catalog c)=>c.Title[..c.Title.LastIndexOf(" · ",StringComparison.Ordinal)]
                .Replace("США",L("США","USA")).Replace("Международная",L("Международная","International"));
            var body=Rows(0,0,0,0,0,-1,0);
            body.Put(Body(L("Только встроенные примеры для просмотра. При смене фильтра выбор сохраняется. Повторный щелчок снимает выделение.",
                "Built-in examples for viewing only. Filters preserve your selection. Click a selected row to clear it.")).Pad(0,0,0,10));
            ComboBox Filter(string label,int line)
            {
                var row=body.Put(Cols(106,-1).Pad(0,0,0,7),row:line);
                row.Put(Body(label));
                var field=row.Put(new ComboBox{MinHeight=34,MaxDropDownHeight=280,HorizontalAlignment=HorizontalAlignment.Stretch},1);
                AutomationProperties.SetName(field,label);
                return field;
            }
            var model=Filter(L("Модель","Model"),1);
            var catalog=Filter(L("Каталог","Catalog"),2);
            model.ItemsSource=new[]{L("Все модели","All models")}.Concat(models.Select(ModelLabel)).ToArray();
            model.SelectedIndex=0;
            var selected=new HashSet<CrossKey>();
            int[] visibleCatalogs=[];
            bool updating=false;
            var list=body.Put(new ExportList{SelectionMode=SelectionMode.Multiple,MinHeight=95,MaxHeight=255,
                ItemTemplate=(DataTemplate)Application.Current.FindResource("CrossCaption"),
                Style=Style("FlatList"),ItemContainerStyle=Style("CatalogItem"),VerticalContentAlignment=VerticalAlignment.Center},row:5);
            VirtualizingPanel.SetIsVirtualizing(list,true);
            VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
            ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(list,L("Профили","Profiles"));
            var count=body.Put(Body("").Pad(0,9,0,0),row:6);
            // Keep the summary in the same viewport whenever two rows can fit.
            // At extreme sizes the sheet can still scroll and its footer stays available.
            ScrollViewer? host=null;
            void Fit(object? sender,SizeChangedEventArgs? args)
            {
                if(host is null||host.ViewportHeight<1)return;
                double occupied=body.RowDefinitions.Where((_,i)=>i!=5).Sum(row=>row.ActualHeight);
                var gap=(body.Parent as FrameworkElement)?.Margin??default;
                double limit=Math.Clamp(Math.Floor(host.ViewportHeight-occupied-gap.Top-gap.Bottom)-3,95,255);
                if(Math.Abs(list.MaxHeight-limit)>.8)list.MaxHeight=limit;
            }
            body.Loaded+=(_,_)=>{
                host=Ui.Parent<ScrollViewer>(body);
                if(host!=null)host.SizeChanged+=Fit;
                Fit(null,null);
            };
            body.SizeChanged+=Fit;
            body.Unloaded+=(_,_)=>{if(host!=null)host.SizeChanged-=Fit;host=null;};
            var save=Btn(L("Сохранить…","Save…"),style:"Primary");
            var close=Btn(L("Отмена","Cancel"),sheet.Dismiss);
            ExportRow[] visible=[];
            string query="";
            void Count()
            {
                int sets=selected.Select(s=>s.Catalog).Distinct().Count();
                count.Text=L($"В списке {visible.Length}   ·   Выбрано профилей {selected.Count}   ·   Каталогов {sets}",
                    $"{visible.Length} visible   ·   {selected.Count} selected   ·   {sets} {(sets==1?"catalog":"catalogs")}");
                save.IsEnabled=selected.Count!=0;
            }
            string LocalTitle(string t)=>t.Replace("США",L("США","USA")).Replace("Международная",L("Международная","International"));
            // Create descriptors once. Re-filter immutable keys, retaining choices across searches.
            var entries=book.Snapshots.Select((snap,i)=>{
                string suffix="   ·   "+LocalTitle(snap.Title);
                return snap.Files.Select((f,j)=>new ExportRow(new(i,j),f.Name+"  "+f.Version+
                    (f.Bundled?L("  (в комплекте)","  (bundled)"):"")+suffix)).ToArray();
            }).ToArray();
            void Render()
            {
                updating=true;
                try
                {
                    visible=visibleCatalogs.Where(i=>catalog.SelectedIndex<1||i==visibleCatalogs[catalog.SelectedIndex-1])
                        .SelectMany(i=>entries[i]).Where(x=>x.Caption.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
                    list.ItemsSource=visible;
                    list.Mark(visible.Where(item=>selected.Contains(item.Key)));
                    Count();
                }
                finally{updating=false;}
            }
            void Renew()
            {
                updating=true;
                visibleCatalogs=Enumerable.Range(0,book.Snapshots.Length).Where(i=>
                    model.SelectedIndex<=0||book.Snapshots[i].Target.Product==models[model.SelectedIndex-1].Target.Product).ToArray();
                catalog.ItemsSource=new[]{L("Все каталоги","All catalogs")}.Concat(visibleCatalogs.Select(i=>
                    LocalTitle(book.Snapshots[i].Title))).ToArray();
                catalog.SelectedIndex=0;
                Render();
            }
            list.SelectionChanged+=(_,e)=>{
                if(updating)return;
                foreach(ExportRow r in e.RemovedItems)selected.Remove(r.Key);
                foreach(ExportRow r in e.AddedItems)selected.Add(r.Key);
                Count();
            };
            model.SelectionChanged+=(_,_)=>Renew();
            catalog.SelectionChanged+=(_,_)=>{if(!updating)Render();};
            body.Put(Search(L("Профиль или сборка","Profile or build"),out var search,q=>{query=q.Trim();Render();}),row:3);
            var actions=body.Put(Cols(-1,8,-1).Pad(0,8,0,8),row:4);
            actions.Put(Btn(L("Выделить видимые","Select visible"),()=>list.SelectAll()));
            actions.Put(Btn(L("Снять весь выбор","Clear all"),()=>{selected.Clear();Render();}),2);
            Renew();
            save.Click+=async (_,_)=>{
                if(!sheet.Owns(body)||selected.Count==0||closing||writing)return;
                try
                {
                    var dialog=new SaveFileDialog{
                        Filter="CarrierPrism Cross (*.cprx)|*.cprx",FileName="CarrierPrism-Reference.cprx",
                        DefaultExt=".cprx",AddExtension=true,CheckPathExists=true,AddToRecent=false,OverwritePrompt=false,
                        Title=L("Укажите новое имя файла","Choose a new file name")};
                    if(dialog.ShowDialog(this)!=true||!sheet.Owns(body)||closing||writing)return;
                    var keys=selected.ToArray();
                    string path=dialog.FileName;
                    body.IsEnabled=save.IsEnabled=false;
                    count.Text=L("Сохраняю выбранные примеры…","Saving selected examples…");
                    close.IsEnabled=false;
                    int bytes=await Task.Run(()=>{
                        var payload=ReferencePack.Export(keys);
                        ReferencePack.SaveNew(path,payload);
                        return payload.Length;
                    });
                    if(!sheet.Owns(body)||closing)return;
                    sheet.Hide();
                    sheet.Explain(title,L($"Сохранено профилей {keys.Length} · {bytes:N0} байт. Откройте в Cross раздел «Профили» и нажмите «Справочник…».",
                        $"Saved {keys.Length} profiles · {bytes:N0} bytes. Open Profiles in Cross and choose Reference…"));
                }
                catch(Exception e)when(e is not OutOfMemoryException)
                {
                    if(!sheet.Owns(body)||closing)return;
                    body.IsEnabled=save.IsEnabled=close.IsEnabled=true;
                    count.Text=L("Не удалось сохранить. Выберите новое имя в доступной локальной папке.",
                        "Could not save. Choose a new name in a writable local folder.");
                }
            };
            sheet.ShowContent(title,body,[close,save],"book",765,query:search,height:710);
        }
        catch(Exception e)when(e is not OutOfMemoryException)
        {
            sheet.Explain(title,L("Встроенные примеры недоступны.","Built-in examples are unavailable."));
        }
    }
}
