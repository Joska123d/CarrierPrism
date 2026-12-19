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
    ActionButton BookRow(string id,string name,string sub,FrameworkElement logo,bool mine=false)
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
        bookRows.Add((b,id));
        return b;
    }
    void BookList(bool choose,int keep=0)
    {
        OnOff(bookNetworks,!bookPackages,"Surface");OnOff(bookFiles,bookPackages,"Surface");
        BookUpdateFilter();
        bookIndex.Children.Clear();bookRows.Clear();
        BookTop(bookScroll);
        string[] words=bookQuery.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)
            .Select(ProfileRow.Normalize).Where(s=>s!="").ToArray();
        bool Match(string field)=>words.All(w=>field.Contains(w,StringComparison.Ordinal));
        var manual=Handbook.Manual;
        if(!bookPackages)
        {
            var ops=manual.Entries.Where(x=>Match(x.Search)).ToArray();
            string origin="";
            string mine=MyOperatorId();
            bookTotal.Text=words.Length==0?"13 операторов  ·  2 страны":"Найдено  ·  "+ops.Length;
            foreach(var op in ops)
            {
                if(origin!=op.Country)
                {
                    bool first=origin=="";
                    origin=op.Country;
                    bookIndex.Put(Text(origin.ToUpperInvariant(),11.4,"Muted",true).Pad(6,first?3:12,0,5));
                }
                bookIndex.Put(BookRow(op.Id,op.Name,"",BookLogo(op.Id,29),op.Id==mine).Pad(0,0,1,2));
            }
            if(choose&&ops.All(x=>x.Id!=bookId))bookId=ops.FirstOrDefault()?.Id??"";
        }
        else
        {
            bool Featured(GuideFile f)=>(!BookSet.Target.Tablet&&manual.NoteFor(f.Name,f.Version)!=null)||manual.ByNative(f.Name)!=null;
            bool Filter(GuideFile f)
            {
                if(!BookMatches(f))return false;
                if(words.Length==0)return true;
                var region=f.Region;
                string index=ProfileRow.SearchName(f.Name)+ProfileRow.Normalize(" "+f.Version+" "+region.Name+" "+
                    region.Also+" "+(f.Bundled?"комплект":"")+" "+manual.ByNative(f.Name)?.Aliases+" "+
                    ProfileRow.ServerIndex(f.Field(Handbook.Server)));
                return Match(index);
            }
            var order=new[]{"MTN_cy","MobiCom_mn","Vodafone_tr","Telia_dk","Ncell_np","Vodafone_hu","MTS_ua"};
            int Position(GuideFile f)
            {
                int i=words.Length==0&&!BookSet.Target.Tablet?Array.IndexOf(order,f.Name):-1;
                return i<0?order.Length:i;
            }
            var matches=BookSet.Files.Where(Filter)
                .OrderByDescending(f=>words.Length==0&&Featured(f))
                .ThenBy(Position)
                .ThenByDescending(f=>words.Length!=0&&ProfileRow.Normalize(f.Name)==ProfileRow.Normalize(bookQuery.Text))
                .ThenBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).ThenByDescending(f=>f.SortKey,StringComparer.Ordinal).ToArray();
            bookTotal.Text=$"Профили  ·  {matches.Length} из {BookSet.Files.Length}";
            if(choose&&matches.All(x=>x.Id!=bookKey)){bookKey=matches.FirstOrDefault()?.Id??"";bookUnavailable="";}
            bookLimit=0;
            void More()
            {
                int next=Math.Min(Math.Max(keep,bookLimit+32),matches.Length);
                for(;bookLimit<next;bookLimit++)
                {
                    var item=matches[bookLimit];
                    if(words.Length==0&&(bookLimit==0||Featured(item)!=Featured(matches[bookLimit-1])))
                        bookIndex.Put(Text(Featured(item)?(BookSet.Target.Tablet?"РОССИЯ И БЕЛАРУСЬ":"С ПОЯСНЕНИЯМИ"):"ОСТАЛЬНЫЕ ПРОФИЛИ",11.4,"Muted",true).Pad(6,bookLimit==0?3:10,0,5));
                    string desc=item.Region.Name+" · "+item.Version+(item.Bundled?" · Комплект":"");
                    var badge=BookFlag(item,27);
                    bookIndex.Put(BookRow(item.Id,item.Name,desc,badge).Pad(0,0,1,2));
                }
                if(bookLimit<matches.Length)
                {
                    var more=bookIndex.Put(Btn("Показать ещё",null,"down","SecondaryButton").Pad(1,6,1,6));
                    more.Click+=(_,_)=>{bookIndex.Children.Remove(more);More();BookSelection();};
                }
            }
            More();
            if(matches.Any(x=>x.Id==bookKey)&&bookRows.All(x=>x.Id!=bookKey)&&BookSet.Find(bookKey) is {} picked)
            {
                var pinned=BookRow(picked.Id,picked.Name,picked.Region.Name+" · "+picked.Version,BookFlag(picked,27));
                bookIndex.Children.Insert(0,pinned.Pad(0,0,1,5));
            }
        }
        BookSelection();
        if(bookRows.Count==0)
        {
            bookIndex.Put(Body(bookPackages?(bookSelected.Count>0?"Совпадений нет. Измените фильтры или очистите строку поиска.":"В этой сборке совпадений нет. Измените запрос или выберите другую сборку."):"Попробуйте другое название или посмотрите раздел «Профили».").Pad(6,12,8,7));
            if(bookQuery.Text!="")bookIndex.Put(Btn("Сбросить поиск",bookQuery.Clear,style:"SecondaryButton").Pad(4,6,6));
        }
        if(choose)
        {
            if(bookRows.Count>0)BookDraw(false);
            else {bookCanvas.Children.Clear();BookEmpty("По вашему запросу ничего не найдено.");}
        }
    }
}
