using System.Globalization;
using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// Apple's public list describes a network in its home country. It says
// nothing about a particular APN, a foreign SIM or the contents of an IPSW.
// No call to this class is made from the installer or the recommendation ranker.
internal sealed record CarrierListing(string Code,string Name,string Offers,string Article)
{
    internal static readonly (char Flag,string Text,string Terms)[] Labels=
    [
        ('v',"VoLTE","звонки LTE голос 4G"),('w',"Вызовы по Wi-Fi","VoWiFi wifi вайфай"),
        ('5',"5G","5G"),('l',"LTE","LTE 4G"),('p',"Режим модема","раздача hotspot tethering"),
        ('m',"Визуальная почта","голосовая почта VVM"),('e',"eSIM","eSIM"),
        ('r',"RCS","сообщения RCS"),('f',"FaceTime по сотовой сети","FaceTime"),
        ('c',"Звонки по Wi-Fi на устройствах iCloud","iCloud"),
        ('s',"Спутниковые функции оператора","спутник"),('h',"Handoff для iPhone","handoff"),
        ('i',"iMessage","iMessage"),('q',"Режим модема может потребовать подписку","раздача hotspot tethering"),
        ('u',"Снятие операторской блокировки","разблокировка у оператора")
    ];
    internal bool Tablet=>Article is "101586" or "118626" or "118628" or "106344" or "109502";
    static readonly HashSet<string> PhoneArticles=["108048","109510","109518","109520","109526","118609"];
    internal bool Valid=>Code is {Length:2}&&Code.All(char.IsAsciiLetterUpper)&&
        Name is {Length:>0 and <=60}&&Name.All(c=>!char.IsControl(c)&&c is not ('|' or '<' or '>' or '@'))&&
        Offers is {Length:>0 and <=12}&&Offers.Distinct().Count()==Offers.Length&&
        (Tablet?Offers.All("5lefpciuq".Contains):PhoneArticles.Contains(Article)&&Offers.All("vw5lpmerfcsh".Contains));
    internal string Title=>string.Join(" · ",Labels.Where(x=>Offers.Contains(x.Flag)).Select(x=>x.Text));
    internal string Terms=>string.Join(" ",Labels.Where(x=>Offers.Contains(x.Flag)).Select(x=>x.Terms));
    internal string Url=>"https://support.apple.com/en-us/"+Article;
}
internal sealed record NetworkReference(CarrierListing Network,string Country,string Date,string[] Names)
{
    static string LocalNames(string[] names)=>string.Join(" ",names.Select(n=>Handbook.Manual.ByNative(n))
        .OfType<GuideOperator>().Select(entry=>entry.Name+" "+entry.Aliases));
    internal string Search {get;}=ProfileRow.Normalize(string.Join(" ",Network.Name,Country,Network.Code,
        Network.Title,Network.Terms,string.Join(" ",Names),LocalNames(Names)));
    internal string Caption=>Network.Name+" · "+Country;
    internal string Source=>"Apple · "+Date;
    internal string Summary=>Caption+". В справке Apple для "+(Network.Tablet?"iPad":"iPhone")+" перечислены "+Network.Title+
        ". Сведения относятся к своей сети оператора, без привязки к версии профиля.";
}
internal sealed record CarrierNetworks(int Schema,Dictionary<string,DateOnly> Dates,Dictionary<string,string> Markets,
    CarrierListing[] Facts,Dictionary<string,int> Profiles)
{
    internal CarrierDirectory? Directory(bool tablet=false)
    {
        if(Schema!=1||Dates==null||Markets==null||Profiles==null||Facts is not {Length:>0 and <=4096}||
            Profiles.Count>8192||Dates.Count!=(tablet?5:6)||Markets.Count>300||Profiles.Any(p=>p.Key.Length is 0 or >88||
                !p.Key.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.')||p.Value<0||p.Value>=Facts.Length))
            return null;
        var local=CultureInfo.GetCultureInfo("ru-RU");
        var names=Profiles.ToLookup(p=>p.Value,p=>p.Key);
        var index=new Dictionary<string,NetworkReference>(StringComparer.Ordinal);
        var used=new HashSet<(string,string)>();
        var all=new List<NetworkReference>();
        for(int i=0;i<Facts.Length;i++)
        {
            var row=Facts[i];
            if(row==null||!row.Valid||row.Tablet!=tablet||!used.Add((row.Code,row.Name))||
               !Markets.TryGetValue(row.Code,out var region)||string.IsNullOrWhiteSpace(region)||
               !Dates.TryGetValue(row.Article,out var date)||date.Year is <2007 or >2099)return null;
            var entry=new NetworkReference(row,region,date.ToString("d MMMM yyyy",local),names[i].ToArray());
            foreach(string name in entry.Names)
            {
                if(Location.ForName(name).Code!=row.Code)return null;
                index.Add(name,entry);
            }
            all.Add(entry);
        }
        if(Dates.Keys.Except(Facts.Select(r=>r.Article)).Any())return null;
        return new(tablet,index,all.OrderBy(q=>q.Network.Code=="RU"?0:q.Network.Code=="BY"?1:2)
            .ThenBy(q=>q.Country,StringComparer.Create(local,true)).ThenBy(q=>q.Network.Name,StringComparer.OrdinalIgnoreCase).ToArray());
    }
}

internal sealed record CarrierDirectory(bool IsTablet,Dictionary<string,NetworkReference> Pairs,NetworkReference[] Rows)
{
    internal NetworkReference? Find(GuideFile file,bool tablet)
    {
        if(tablet!=IsTablet||file.Bundled||file.CatalogFamily is {} target&&target.Tablet!=tablet||file.International==true||
           !Pairs.TryGetValue(file.Name,out var item)||file.Region.Code!=item.Network.Code)return null;
        return item;
    }
    internal NetworkReference[] Select(string text)
    {
        if(string.IsNullOrWhiteSpace(text))return Rows;
        if(Pairs.TryGetValue(text.Trim(),out var exact))return [exact];
        var words=new ProfileSearch(text);
        return Rows.Where(t=>words.Match(t.Search)).ToArray();
    }
}

internal static partial class Handbook
{
    static Lazy<CarrierDirectory?> LoadNetworks(bool tablet)=>new(()=>
    {
        try{return Read<CarrierNetworks>(tablet?"TabletNetworks":"CarrierNetworks").Directory(tablet);}
        catch(Exception e) when(e is IOException or InvalidDataException or JsonException or ArgumentException or FormatException)
        {return null;}
    });
    static readonly Lazy<CarrierDirectory?> publicNetworks=LoadNetworks(false),tabletNetworks=LoadNetworks(true);
    internal static CarrierDirectory? Networks=>publicNetworks.Value;
    internal static CarrierDirectory? NetworksFor(bool tablet)=>tablet?tabletNetworks.Value:Networks;
}
