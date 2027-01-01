using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static FrameworkElement BookLogo(string id,double size=32)
        =>OperatorIdentity.Image(id) is {} logo?OperatorIdentity.Tile(logo,size):Box("globe","Muted","Field",size,size*.6);
    static FrameworkElement BookFlag(GuideFile f,double size)
        =>Handbook.Manual.ByNative(f.Name) is {} op?BookLogo(op.Id,size):RegionSign(f.Region,size);
    // The row and its page are one snapshot. Identifiers can coincide after
    // a refresh. A queued command must still belong to the displayed index.
    bool OwnsBookItem(ActionButton item)=>current==Section.Library&&!sheet.Active&&!closing&&
        bookIndex.IsVisible&&item.IsEnabled&&ReferenceEquals(item.Parent,bookIndex);

    sealed record LineMarker(string Id,Border Frame,TextBlock Label,ActionButton? Item,string Name);
    readonly List<LineMarker> operatorMarkers=[];
    LineMarker? operatorHeading;
    LineMarker MarkOperator(Grid owner,string id,ActionButton? item=null,string name="")
    {
        var text=Natural("",item==null?12.4:11.5,"AccentInk",true);
        var badge=owner.Put(Card(text,0,"Tint",7,null).Pad(6),2);
        badge.Padding=new Thickness(item==null?9:6,4,item==null?9:6,4);
        badge.VerticalAlignment=VerticalAlignment.Center;
        var marker=new LineMarker(id,badge,text,item,name);
        UpdateLineMarker(marker);
        return marker;
    }

    void UpdateLineMarker(LineMarker marker)
    {
        // A sample from another firmware is a reference, never a statement
        // about which lines are active on that model.
        bool matches=!bookActive.Snapshot&&Connected&&!adapterUncertain&&connected!.Ready&&BookSet.Target.Same(connected.Target);
        bool Has(string key)=>matches&&connected!.Lines.GetValueOrDefault(key) is {Usable:true,Identified:not false} sim&&
            OperatorIdentity.Line(sim)==marker.Id;
        var pair=(Has("kOne"),Has("kTwo"));
        string title=pair switch{(true,true)=>"SIM 1 и 2",(true,_)=>"SIM 1",(_,true)=>"SIM 2",_=>""};
        marker.Label.Text=title;
        marker.Frame.Show(title!="");
        marker.Item?.NameAs(marker.Name+(title==""?"":" · "+(pair==(true,true)?"SIM 1 и SIM 2":title)));
    }

    void RefreshBookMarkers()
    {
        if(current!=Section.Library||bookActive==null)return;
        foreach(var marker in operatorMarkers)UpdateLineMarker(marker);
        if(operatorHeading!=null)UpdateLineMarker(operatorHeading);
    }

    ActionButton BookRow(string id,string name,string sub,FrameworkElement logo,bool pinned=false)
    {
        var b=Btn(name,style:"QuietButton").NameAs(name+" "+sub).Hint(name+(sub.Length>0?" · "+sub:""));
        b.Click+=(_,_)=>{if(OwnsBookItem(b))BookPick(id);};
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.BorderThickness=new Thickness(1);
        b.Padding=new Thickness(9,7,9,7);
        b.Radius=new CornerRadius(10);
        var g=Cols(0,-1,0);
        g.Put(logo.Pad(0,0,10));
        var lines=g.Put(Stack(),1);
        lines.Put(Text(name,14,"Ink",true,true));
        if(sub.Length>0)lines.Put(Text(sub,12.3,"Muted",false,true).Pad(0,1));
        if(!bookPackages)operatorMarkers.Add(MarkOperator(g,id,b,(name+" "+sub).TrimEnd()));
        b.Content=g;
        if(pinned)bookRows.Insert(0,(b,id));
        else bookRows.Add((b,id));
        return b;
    }
    // A GuideSet owns an immutable snapshot. The same file name and
    // version may have different fields after a refresh, so key by identity.
    readonly Dictionary<GuideFile,string> bookDescriptions=new(ReferenceEqualityComparer.Instance);
    bool BookTextMatches(GuideFile f,ProfileSearch words)
    {
        if(words.Length==0)return true;
        if(bookDescriptions.TryGetValue(f,out var cached))return words.Match(cached);
        var region=f.Region;
        string index=ProfileRow.SearchName(f.Name)+ProfileRow.Normalize(" "+f.Version+" "+region.Name+" "+
            region.Also+" "+(f.Bundled?"комплект":"")+" "+Handbook.Manual.ByNative(f.Name)?.Aliases+" "+
            ProfileRow.ServerIndex(f.Field(Handbook.Server)))+" "+ProfileRow.Normalize(f.OperatorMark.Text+" "+f.KnownIdentifier);
        bookDescriptions.Add(f,index);
        return words.Match(index);
    }
    void BookList(bool choose,int keep=0)
    {
        OnOff(bookNetworks,!bookPackages,"Surface");OnOff(bookFiles,bookPackages,"Surface");
        bool hasKit=bookPackages&&BookOrigin(true).Files.Length>0;
        bookOrigins.Show(bookPackages&&(bookKits||hasKit));
        bookKitTab.IsEnabled=hasKit;
        OnOff(bookAppleTab,!bookKits,"Surface");OnOff(bookKitTab,bookKits,"Surface");
        BookUpdateFilter();
        bookIndex.Children.Clear();bookRows.Clear();operatorMarkers.Clear();
        BookTop(bookScroll);
        var words=new ProfileSearch(bookQuery.Text);
        bool tablet=BookSet.Target.Tablet;
        bookQuery.Hint(bookPackages?"Название пакета, имя сети, регион, версия или сервер проверки услуг. Работают обе раскладки.":
            tablet?"Оператор, страна или APN для iPad. Для поиска пакета откройте «Профили».":"Оператор, профиль, APN, отзывы и ограничения. Можно искать в обеих раскладках.");
        bookPreviews.Clear();
        var manual=Handbook.Manual;
        if(!bookPackages)
        {
            var hits=new Dictionary<string,OperatorHit>();
            foreach(var op in manual.Entries)
            {
                if(op.Find(BookView,words) is not {} hit)continue;
                hits.Add(op.Id,hit);
                if(hit.Preview!=null)bookPreviews[op.Id]=hit.Preview;
            }
            var ops=manual.Entries.Where(x=>hits.ContainsKey(x.Id)).ToArray();
            string origin="";
            if(words.Length==0)
            {
                var known=ops.Where(x=>x.Id!="other").ToArray();
                bookTotal.Text=$"Операторы · {known.Length}    Страны · {known.Select(x=>x.Country).Distinct().Count()}";
            }
            else bookTotal.Text="Найдено  ·  "+ops.Length;
            foreach(var op in ops)
            {
                if(origin!=op.Country)
                {
                    bool first=origin=="";
                    origin=op.Country;
                    bookIndex.Put(Text(origin.ToUpperInvariant(),11.4,"Muted",true).Pad(6,first?3:12,0,5));
                }
                bookIndex.Put(BookRow(op.Id,op.Name,hits[op.Id].Detail,BookLogo(op.Id,29)).Pad(0,0,1,2));
            }
            if(choose&&ops.All(x=>x.Id!=bookId))bookId=ops.FirstOrDefault()?.Id??"";
        }
        else
        {
            bool Featured(GuideFile f)=>(!BookSet.Target.Tablet&&manual.NoteFor(f.Name,f.Version)!=null)||manual.ByNative(f.Name)!=null;
            bool Filter(GuideFile f)=>BookMatches(f)&&BookTextMatches(f,words);
            var order=new[]{"MTN_cy","MobiCom_mn","Vodafone_tr","Telia_dk","Ncell_np","Vodafone_hu","MTS_ua"};
            int Position(GuideFile f)
            {
                int i=words.Length==0&&!BookSet.Target.Tablet?Array.IndexOf(order,f.Name):-1;
                return i<0?order.Length:i;
            }
            string exact=words.Length==0?"":ProfileRow.Normalize(bookQuery.Text);
            var matches=BookView.Files.Where(Filter)
                .OrderByDescending(f=>words.Length==0&&Featured(f))
                .ThenBy(Position)
                .ThenByDescending(f=>words.Length!=0&&ProfileRow.Normalize(f.Name)==exact)
                .ThenBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).ThenByDescending(f=>f.SortKey,StringComparer.Ordinal).ToArray();
            bookTotal.Text=bookKits?$"Комплект  ·  {matches.Length} из {BookView.Files.Length}":
                $"Профили  ·  {matches.Length} из {BookView.Files.Length}";
            if(choose&&matches.All(x=>x.Id!=bookKey)){bookKey=matches.FirstOrDefault()?.Id??"";bookUnavailable="";}
            bookLimit=0;
            string pinnedId="";
            void More()
            {
                int next=Math.Min(Math.Max(keep,bookLimit+32),matches.Length);
                for(;bookLimit<next;bookLimit++)
                {
                    var item=matches[bookLimit];
                    if(words.Length==0&&(bookLimit==0||Featured(item)!=Featured(matches[bookLimit-1])))
                        bookIndex.Put(Text(Featured(item)?(BookSet.Target.Tablet?"РОССИЯ И БЕЛАРУСЬ":"С ПОЯСНЕНИЯМИ"):"ОСТАЛЬНЫЕ ПРОФИЛИ",11.4,"Muted",true).Pad(6,bookLimit==0?3:10,0,5));
                    if(item.Id==pinnedId)continue;
                    string desc=item.Region.Name+" · "+item.Version+(item.Bundled?" · Комплект":"");
                    if(words.Length>0&&item.OperatorMark.Text is {Length:>0} label&&
                       words.Match(ProfileRow.Normalize(label))&&!item.Name.Contains(label,StringComparison.OrdinalIgnoreCase))
                        desc+=" · "+label;
                    var badge=BookFlag(item,27);
                    bookIndex.Put(BookRow(item.Id,item.Name,desc,badge).Pad(0,0,1,2));
                }
                if(bookLimit<matches.Length)
                {
                    var more=bookIndex.Put(Btn("Показать ещё",null,"down","SecondaryButton").Pad(1,6,1,6));
                    more.Click+=(_,_)=>
                    {
                        if(!OwnsBookItem(more))return;
                        bool continueReading=more.IsKeyboardFocusWithin;
                        int first=bookRows.Count;
                        bookIndex.Children.Remove(more);More();BookSelection();
                        // Keep the keyboard in the list, including the final batch.
                        // A pinned last entry may already be visible.
                        if(continueReading&&bookRows.Count>0)
                            bookRows[Math.Min(first,bookRows.Count-1)].Button.Focus();
                    };
                }
            }
            More();
            if(matches.Any(x=>x.Id==bookKey)&&bookRows.All(x=>x.Id!=bookKey)&&BookView.Find(bookKey) is {} picked)
            {
                pinnedId=picked.Id;
                var pinned=BookRow(picked.Id,picked.Name,picked.Region.Name+" · "+picked.Version,BookFlag(picked,27),pinned:true);
                bookIndex.Children.Insert(0,pinned.Pad(0,0,1,5));
            }
        }
        BookSelection();
        if(bookRows.Count==0)
        {
            bookIndex.Put(Body(bookKits?(hasKit?"В комплекте совпадений нет. Измените запрос или сбросьте фильтры.":
                "В этом источнике нет комплектных профилей. Выберите Apple."):
                bookPackages?(bookSelected.Count>0?"Совпадений нет. Измените фильтры или очистите строку поиска.":"В этой сборке совпадений нет. Измените запрос или выберите другую сборку."):tablet?"Введите название оператора или страну. Звонки описаны в примерах для iPhone.":"Попробуйте другое название или посмотрите раздел «Профили».").Pad(6,12,8,7));
            if(!bookPackages&&words.Length>0)
            {
                bool? clearFilters=null;
                foreach(var file in BookView.Files)
                {
                    if(!BookTextMatches(file,words))continue;
                    clearFilters=!BookMatches(file);
                    if(clearFilters==false)break;
                }
                if(clearFilters.HasValue)OfferPackages(clearFilters.Value);

                void OfferPackages(bool clear)
                {
                    var set=BookView;string query=bookQuery.Text;
                    var offer=bookIndex.Put(Btn(clear?"Искать без фильтров":"Искать в профилях",null,"package","SecondaryButton").Pad(4,4,6,2));
                    offer.Click+=(_,_)=>{
                        if(!OwnsBookItem(offer)||bookPackages||!ReferenceEquals(set,BookView)||bookQuery.Text!=query)return;
                        if(clear)bookSelected.Clear();
                        bookPackages=true;bookKits=false;bookUnavailable="";bookReturn="";
                        BookList(true);
                        BookFocus();
                    };
                }
            }
            if(bookQuery.Text!="")
            {
                var reset=bookIndex.Put(Btn("Сбросить поиск",style:"SecondaryButton").Pad(4,6,6));
                reset.Click+=(_,_)=>{if(OwnsBookItem(reset))bookQuery.Clear();};
            }
        }
        if(choose)
        {
            if(bookRows.Count>0)BookDraw(false);
            else {ClearBookPage();BookEmpty("По вашему запросу ничего не найдено.");}
        }
    }
}
