using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One chosen column and one source. Never combine a live subset with a
// reference catalog and never treat an OS default as a carrier setting.
internal sealed partial class ShellWindow
{
    const string ExploreTitle="Другие профили этой сборки";
    const string ExploreValue="Значение в других профилях";
    const string ExploreProfile="Профиль для сравнения";
    const string ExploreCompare="Сравнить по параметру";
    sealed record EvidenceChoice(GuideFile File,FieldReading Reading)
    {
        internal string ShownValue=>Reading.Direct&&Reading.Label=="Адрес центра MMS"
            ?Handbook.Center(FileTrace.Read(File).Trace)?.Lookup??"Указан центр MMS":Reading.Value;
        public override string ToString()=>File.Caption+" · "+Reading.Source;
    }
    sealed record EvidenceList(bool Direct,string Source,string Value,EvidenceChoice[] Choices)
    {
        public override string ToString()=>Source+" · "+Value+"  ("+Choices.Length+")";
    }

    static bool EligiblePeer(GuideFile file,GuideSet catalog,string exclude)=>
        !file.Name.Equals(exclude,StringComparison.OrdinalIgnoreCase)&&Handbook.FileOrigin(catalog,file)!=null;

    static GuideFile[] EligiblePeers(GuideSet catalog,string exclude)=>
        catalog.Comparable().Where(f=>EligiblePeer(f,catalog,exclude)).ToArray();

    static bool EligibleValue(FieldReading r)=>r.Kind is ReadingSource.File or ReadingSource.Board or
        ReadingSource.Companion or ReadingSource.Conditional;

    static EvidenceList[] NearbyFiles(GuideFile[] peers,string label)
    {
        var items=new List<EvidenceChoice>();
        foreach(var f in peers)
        {
            var r=FieldReading.For(f,label);
            if(!EligibleValue(r))continue;
            items.Add(new(f,r));
        }
        return items.GroupBy(x=>(x.Reading.Direct,Source:x.Reading.Direct?"В файле":x.Reading.Source,Value:x.ShownValue))
            .Select(g=>new EvidenceList(g.Key.Direct,g.Key.Source,g.Key.Value,g
                .OrderBy(x=>x.File.Name,StringComparer.OrdinalIgnoreCase).ThenByDescending(x=>x.File.SortKey,StringComparer.Ordinal).ToArray()))
            .OrderByDescending(g=>g.Direct).ThenByDescending(g=>g.Choices.Length)
            .ThenBy(g=>g.Source,StringComparer.Ordinal).ThenBy(g=>g.Value,StringComparer.Ordinal).ToArray();
    }

    void EditionChoices(StackPanel parent,StackPanel panel,GuideFile file,BookSource source,SurveyColumn column,ComboBox selector)
    {
        var catalog=source.Set;
        var tools=parent.Put(Stack());
        var toggle=tools.Put(Btn(ExploreTitle,icon:"search",style:"SecondaryButton").Pad(0,8));
        toggle.HorizontalAlignment=HorizontalAlignment.Left;
        toggle.Hint("Найти другое значение в открытом каталоге. При выборе не меняются рекомендации и план для SIM.");
        var host=tools.Put(Stack());
        int ticket=0;
        bool Shown()=>sheet.Owns(panel)&&ReferenceEquals(selector.SelectedItem,column)&&
            parent.Children.Contains(tools)&&tools.IsVisible;
        bool Active()=>!closing&&current==Section.Library&&bookPackages&&ReferenceEquals(bookActive,source)&&
            bookKey==file.Id&&ReferenceEquals(catalog.Selected(file.Id),file);

        toggle.Click+=async(_,_)=>
        {
            if(!Shown())return;
            int request=++ticket;
            if(host.Children.Count>0)
            {
                host.Children.Clear();SetButton(toggle,ExploreTitle,"search");return;
            }
            SetButton(toggle,"Скрыть другие профили","close");
            var note=host.Put(Body("Проверяем записи сборки…",13,"Secondary").Pad(0,7));
            const string changed="Каталог изменился. Откройте свежую карточку профиля.";
            if(!Active()){note.Text=changed;return;}
            var rows=EligiblePeers(catalog,file.Name);
            int available=catalog.Files.Count(f=>!f.Bundled&&!f.Name.Equals(file.Name,StringComparison.OrdinalIgnoreCase));
            var matches=await Task.Run(()=>NearbyFiles(rows,column.Name));
            if(!Shown()||request!=ticket)return;
            if(!Active()){note.Text=changed;return;}
            int direct=matches.Where(g=>g.Direct).Sum(g=>g.Choices.Length);
            int other=matches.Where(g=>!g.Direct).Sum(g=>g.Choices.Length);
            string count=rows.Length==available?$"Проверено других профилей — {available}.":
                $"Проверено других профилей — {rows.Length} из {available}. Учтены только прочитанные файлы с однозначным источником.";
            note.Text=count+$" Прямых значений — {direct}. Дополнительных записей — {other}.";
            if(matches.Length==0)
            {
                host.Put(Body("В проверенных файлах такой записи нет. Общая настройка ОС и правила региона не участвуют в подборе.",13,"Secondary").Pad(0,4));return;
            }
            var body=host.Put(Stack());
            body.Put(Text("Значение",13.1,"Ink",true,true).Pad(0,9));
            var values=body.Put(Picker(ExploreValue).Pad(0,5));
            body.Put(Text("Профиль",13.1,"Ink",true,true).Pad(0,8));
            var options=body.Put(Picker(ExploreProfile).Pad(0,5));
            var preview=body.Put(Body("",12.8,"Secondary").Pad(0,7));
            var compare=body.Put(Btn(ExploreCompare,icon:"compare",style:"SecondaryButton").Pad(0,7));
            compare.HorizontalAlignment=HorizontalAlignment.Left;
            body.Put(Body("Здесь показаны записи других операторов. Совпадение не подтверждает совместимость с вашей SIM.",12.6,"Secondary").Pad(0,6));
            options.SelectionChanged+=(_,_)=>
            {
                compare.IsEnabled=false;preview.Text="";
                if(options.SelectedItem is not EvidenceChoice item)return;
                preview.Text=item.File.Caption+" · "+(item.Reading.Direct?item.ShownValue:item.Reading.Short)+"\n"+item.Reading.Path;
                compare.IsEnabled=true;
            };
            values.SelectionChanged+=(_,_)=>
            {
                if(values.SelectedItem is not EvidenceList bucket)return;
                options.ItemsSource=bucket.Choices;options.SelectedIndex=0;
            };
            values.ItemsSource=matches;
            // Do not suggest a particular profile. Start with the largest group.
            values.SelectedIndex=0;

            compare.Click+=(_,_)=>
            {
                if(request!=ticket||!Shown()||
                   options.SelectedItem is not EvidenceChoice peer)return;
                if(!Active()||!ReferenceEquals(catalog.Selected(peer.File.Id),peer.File)||
                   !EligiblePeer(peer.File,catalog,file.Name)||
                   FieldReading.For(peer.File,column.Name)!=peer.Reading)
                {
                    note.Text=changed;compare.IsEnabled=false;return;
                }
                void Return()
                {
                    if(!Active()){sheet.Dismiss();return;}
                    OpenSurvey(panel,compare);
                }
                BookCompare(file,peer.File,column.Name,Return);
            };
        };
    }
}
