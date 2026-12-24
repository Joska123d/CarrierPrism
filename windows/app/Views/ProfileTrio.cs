using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void ShowTrio(ProfileTrio trio,GuideOperator op,BookSource source)
    {
        var panel=Stack();
        var reference=op.Caption+" · "+source.Label;
        panel.Put(Body(reference,13.4,"Secondary"));
        var baseInfo=panel.Put(Cols(0,-1).Pad(0,12));
        baseInfo.Put(Box("sim","Accent","Tint",37,18).Pad(0,0,10));
        baseInfo.Put(Stack(Text("Штатный профиль по каталогу",12.6,"Muted",false,true),
            Text(trio.Native.LongTitle,15.2,"Ink",true,true)),1);
        var pickers=panel.Put(Cols(-1,0,-1).Pad(0,11));
        pickers.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        pickers.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var first=pickers.Put(Picker("Первый вариант"));
        var swap=pickers.Put(Icon("swap","Поменять варианты местами"),1);
        var second=pickers.Put(Picker("Второй вариант"),2);
        foreach(var picker in new[]{first,second})
        {
            picker.IsSynchronizedWithCurrentItem=false;
            picker.ItemsSource=trio.Options;
        }
        first.SelectedIndex=trio.First;
        second.SelectedIndex=trio.Second;
        swap.VerticalAlignment=VerticalAlignment.Center;
        void Fit(double width)
        {
            bool narrow=width<620;
            Grid.SetRow(second,narrow?1:0);Grid.SetColumn(second,narrow?0:2);
            Grid.SetRowSpan(swap,narrow?2:1);
            pickers.ColumnDefinitions[2].Width=narrow?GridLength.Auto:new(1,GridUnitType.Star);
            second.Margin=new Thickness(0,narrow?7:0,0,0);
            swap.Margin=new Thickness(6,0,narrow?0:6,0);
        }
        Fit(ActualWidth-96);
        pickers.SizeChanged+=(_,e)=>Fit(e.NewSize.Width);
        var tags=panel.Put(new WrapPanel().Pad(0,10));
        Action? refresh=null;
        var only=BookToggle(tags,"Только отличия",false,_=>refresh?.Invoke());
        var fast=new Dictionary<string,ActionButton>();
        string find="";
        panel.Put(Search("Параметр или значение",out var search,s=>{find=s;refresh?.Invoke();}).Pad(0,5));
        search.Hint("Ctrl + F · Поиск по трём колонкам, включая названия параметров");
        foreach(var s in new[]{"VoWiFi","5G","SMS","Раздача","EVS"})
        {
            var b=BookOption(tags,s,()=>search.Text=search.Text==s?"":s,false);
            b.NameAs("Фильтр · "+s);
            fast.Add(s,b);
        }
        var hint=panel.Put(Body("",12.8,"Secondary").Pad(0,10,0,7));
        var rows=panel.Put(Stack());
        var summary=Text("",13.5,"AccentInk",true,true);
        AutomationProperties.SetLiveSetting(summary,AutomationLiveSetting.Polite);
        var copy=Btn("Скопировать",icon:"copy").Hint("Скопировать видимые строки для сообщения");
        var table=Btn("В таблицу",icon:"table").Hint("Вставить данные по столбцам");
        int left=trio.First,right=trio.Second,revision=0;
        bool changing=false,compact=ActualWidth-96<683;
        ProfileTrio.Field[] visible=[];
        string count="";
        void PaintRows()
        {
            ++revision;
            rows.Children.Clear();
            foreach(var (label,b) in fast)
            {
                bool active=find==label;
                OnOff(b,active,"Tint","Surface");
                if(b.Content is TextBlock line)line.Ink(active?"AccentInk":"Secondary");
                b.Paint(Control.BorderBrushProperty,active?"Accent":"Stroke");
                AutomationProperties.SetItemStatus(b,active?"Выбрано":"");
            }
            var fields=trio.Rows(left,right);
            var query=new ProfileSearch(find);
            var matches=fields.Where(f=>f.Includes(query)).ToArray();
            visible=only.IsChecked==true?matches.Where(t=>t.Different).ToArray():matches;
            bool unspecified=matches.Length>0&&matches.All(x=>x.Unspecified);
            string preview=GuideFile.PreviewNote(trio.Native,trio.Options[left],trio.Options[right]);
            hint.Text=(unspecified?ProfileTrio.UnknownNote:"Цвет выделяет отличия от штатного профиля. Услуги зависят от модели и сети.")+
                (preview==""?"":" "+preview);
            count=$"Показано {visible.Length} из {fields.Length}   ·   "+
                (unspecified?"Нет явных значений":$"С отличиями {matches.Count(x=>x.Different)}");
            summary.Text=count;summary.Ink("AccentInk");
            copy.IsEnabled=table.IsEnabled=visible.Length!=0;
            if(visible.Length==0)
            {
                bool hidden=matches.Length>0;
                rows.Put(Body(unspecified?"Снимите фильтр отличий, чтобы увидеть все строки.":hidden?"В найденных строках нет отличий.":"Параметры не найдены."));
                if(hidden)rows.Put(Btn("Показать все значения",()=>only.IsChecked=false,"compare","SecondaryButton"));
                else rows.Put(Btn("Очистить поиск",search.Clear,"close","SecondaryButton"));
                return;
            }
            string[] headings=[trio.Native.Caption,trio.Options[left].Caption,trio.Options[right].Caption];
            Grid Wide()=>Cols(-1.22,-1,-1,-1);
            foreach(var group in visible.GroupBy(r=>r.Group))
            {
                var top=rows.Put((compact?Cols(-1):Wide()).Pad(0,8,0,3));
                top.Put(Text(group.Key,13.5,"AccentInk",true,true).Pad(7,3,7,3));
                if(!compact)
                    for(int i=0;i<3;i++)top.Put(Text(headings[i],12.9,"Secondary",true,true).Pad(7,3,7,3),i+1);
                foreach(var field in group)
                {
                    var line=compact?Cols(-1,-1.15):Wide();
                    string[] values=[field.Baseline,field.A,field.B];
                    if(compact)
                        for(int i=0;i<4;i++)line.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                    var key=line.Put(Text(field.Label,13.6,compact?"Ink":"Secondary",compact,true).Pad(8,8,8,compact?3:8));
                    if(compact)Grid.SetColumnSpan(key,2);
                    for(int i=0;i<3;i++)
                    {
                        bool diff=values[i]!=field.Baseline;
                        if(compact)line.Put(Text(headings[i],12.8,"Secondary",false,true).Pad(8,3,7,i==2?9:3),0,i+1);
                        line.Put(Text(values[i],13.5,!BookRead(values[i])?"Muted":diff?"AccentInk":"Ink",diff,true)
                            .Pad(7,compact?3:8,7,compact&&i!=2?3:8),compact?1:i+1,compact?i+1:0);
                    }
                    var card=rows.Put(Card(line,0,field.Different?"Hint":"Subtle",8,null).Pad(0,0,0,3));
                    card.Hint(Handbook.Tip(field.Label));
                }
            }
        }
        void Pick(int a,int b,bool changedFirst)
        {
            if(changing||a<0||b<0)return;
            if(a==b){if(changedFirst)b=left;else a=right;}
            changing=true;
            try
            {
                first.SelectedIndex=left=a;
                second.SelectedIndex=right=b;
            }
            finally{changing=false;}
            PaintRows();
        }
        first.SelectionChanged+=(_,_)=>Pick(first.SelectedIndex,second.SelectedIndex,true);
        second.SelectionChanged+=(_,_)=>Pick(first.SelectedIndex,second.SelectedIndex,false);
        swap.Click+=(_,_)=>Pick(right,left,true);
        rows.SizeChanged+=(_,e)=>{
            if(!e.WidthChanged||e.NewSize.Width<=0)return;
            bool next=e.NewSize.Width<683;
            if(compact==next)return;
            compact=next;PaintRows();
        };
        refresh=PaintRows;
        async Task Share(bool asTable)
        {
            if(visible.Length==0)return;
            int request=++revision;
            bool ok=TryCopy(trio.Export(reference,left,right,visible,asTable));
            summary.Text=ok?(asTable?"Скопировано по столбцам":"Скопировано для сообщения"):
                "Буфер обмена занят. Повторите копирование.";
            summary.Ink(ok?"Good":"Warning");
            await Task.Delay(ok?2000:3600);
            if(request==revision){summary.Text=count;summary.Ink("AccentInk");}
        }
        copy.Click+=async(_,_)=>await Share(false);
        table.Click+=async(_,_)=>await Share(true);
        PaintRows();
        sheet.ShowContent("Три профиля рядом",panel,[copy,table,Btn("Закрыть",sheet.Dismiss,style:"Primary")],
            "compare",1024,query:search,note:summary);
    }
}
