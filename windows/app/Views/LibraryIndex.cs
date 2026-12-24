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
    ActionButton BookRow(string id,string name,string sub,FrameworkElement logo,bool mine=false,bool pinned=false)
    {
        var b=Btn(name,()=>BookPick(id),style:"QuietButton").NameAs(name+" "+sub).Hint(name+(sub.Length>0?" · "+sub:""));
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.BorderThickness=new Thickness(1);
        b.Padding=new Thickness(9,7,9,7);
        b.Radius=new CornerRadius(10);
        var g=Cols(0,-1,0);
        g.Put(logo.Pad(0,0,10));
        var lines=g.Put(Stack(),1);
        lines.Put(Text(name,14,"Ink",true,true));
        if(sub.Length>0)lines.Put(Text(sub,12.3,"Muted",false,true).Pad(0,1));
        if(mine)g.Put(Glyph("sim",16,"Accent").Pad(6),2);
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
            ProfileRow.ServerIndex(f.Field(Handbook.Server)));
        bookDescriptions.Add(f,index);
        return words.Match(index);
    }
    void BookList(bool choose,int keep=0)
    {
        OnOff(bookNetworks,!bookPackages,"Surface");OnOff(bookFiles,bookPackages,"Surface");
        BookUpdateFilter();
        bookIndex.Children.Clear();bookRows.Clear();
        BookTop(bookScroll);
        var words=new ProfileSearch(bookQuery.Text);
        bool tablet=BookSet.Target.Tablet;
        bookQuery.Hint(bookPackages?"Название, регион, версия или сервер проверки услуг. Работают обе раскладки.":
            tablet?"Оператор, страна или APN для iPad. Для поиска пакета откройте «Профили».":"Оператор, профиль, APN, отзывы и ограничения. Можно искать в обеих раскладках.");
        bookPreviews.Clear();
        var manual=Handbook.Manual;
        if(!bookPackages)
        {
            var hits=new Dictionary<string,OperatorHit>();
            foreach(var op in manual.Entries)
            {
                if(op.Find(BookSet,words) is not {} hit)continue;
                hits.Add(op.Id,hit);
                if(hit.Preview!=null)bookPreviews[op.Id]=hit.Preview;
            }
            var ops=manual.Entries.Where(x=>hits.ContainsKey(x.Id)).ToArray();
            string origin="";
            string mine=MyOperatorId();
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
                bookIndex.Put(BookRow(op.Id,op.Name,hits[op.Id].Detail,BookLogo(op.Id,29),op.Id==mine).Pad(0,0,1,2));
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
            var matches=BookSet.Files.Where(Filter)
                .OrderByDescending(f=>words.Length==0&&Featured(f))
                .ThenBy(Position)
                .ThenByDescending(f=>words.Length!=0&&ProfileRow.Normalize(f.Name)==exact)
                .ThenBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).ThenByDescending(f=>f.SortKey,StringComparer.Ordinal).ToArray();
            bookTotal.Text=$"Профили  ·  {matches.Length} из {BookSet.Files.Length}";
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
                    var badge=BookFlag(item,27);
                    bookIndex.Put(BookRow(item.Id,item.Name,desc,badge).Pad(0,0,1,2));
                }
                if(bookLimit<matches.Length)
                {
                    var more=bookIndex.Put(Btn("Показать ещё",null,"down","SecondaryButton").Pad(1,6,1,6));
                    more.Click+=(_,_)=>
                    {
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
            if(matches.Any(x=>x.Id==bookKey)&&bookRows.All(x=>x.Id!=bookKey)&&BookSet.Find(bookKey) is {} picked)
            {
                pinnedId=picked.Id;
                var pinned=BookRow(picked.Id,picked.Name,picked.Region.Name+" · "+picked.Version,BookFlag(picked,27),pinned:true);
                bookIndex.Children.Insert(0,pinned.Pad(0,0,1,5));
            }
        }
        BookSelection();
        if(bookRows.Count==0)
        {
            bookIndex.Put(Body(bookPackages?(bookSelected.Count>0?"Совпадений нет. Измените фильтры или очистите строку поиска.":"В этой сборке совпадений нет. Измените запрос или выберите другую сборку."):tablet?"Введите название оператора или страну. Звонки описаны в примерах для iPhone.":"Попробуйте другое название или посмотрите раздел «Профили».").Pad(6,12,8,7));
            if(!bookPackages&&words.Length>0)
            {
                bool? clearFilters=null;
                foreach(var file in BookSet.Files)
                {
                    if(!BookTextMatches(file,words))continue;
                    clearFilters=!BookMatches(file);
                    if(clearFilters==false)break;
                }
                if(clearFilters.HasValue)OfferPackages(clearFilters.Value);

                void OfferPackages(bool clear)
                {
                    var set=BookSet;string query=bookQuery.Text;
                    bookIndex.Put(Btn(clear?"Искать без фильтров":"Искать в профилях",()=>{
                        if(current!=Section.Library||bookPackages||!ReferenceEquals(set,BookSet)||bookQuery.Text!=query)return;
                        if(clear)bookSelected.Clear();
                        bookPackages=true;bookUnavailable="";bookReturn="";
                        BookList(true);
                        BookFocus();
                    },"package","SecondaryButton").Pad(4,4,6,2));
                }
            }
            if(bookQuery.Text!="")bookIndex.Put(Btn("Сбросить поиск",bookQuery.Clear,style:"SecondaryButton").Pad(4,6,6));
        }
        if(choose)
        {
            if(bookRows.Count>0)BookDraw(false);
            else {bookCanvas.Children.Clear();BookEmpty("По вашему запросу ничего не найдено.");}
        }
    }
}
