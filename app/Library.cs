using System.Text.Json;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace CarrierPrism;

internal sealed record SourceDevice(string Product,string Version,string Build);
internal sealed record Sample(SourceDevice Target,string Title,ProfileRow[] Files);
internal sealed record Examples(string[] Fields,Sample[] Snapshots);
internal sealed record Radio(string Product,string Model,string Name,string Market,int[] Bands,string Source,string? OtherProduct=null);

internal static class Library
{
    internal static Stream Resource(string name)=>typeof(Library).Assembly.GetManifestResourceStream("CarrierPrism.Assets."+name)
        ??throw new InvalidDataException("Resource unavailable: "+name);
    static T Read<T>(string name)
    {
        using var s=Resource(name+".json");
        return JsonSerializer.Deserialize<T>(s,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
            ??throw new InvalidDataException(name);
    }
    public static readonly Examples Book=Read<Examples>("GuideExamples");
    public static readonly Dictionary<string,IosChoice[]> Builds=Read<Dictionary<string,IosChoice[]>>("Builds");
    public static readonly PhoneModel[] Models=Read<PhoneModel[]>("Models")
        .OrderBy(x=>x.Tablet).ThenByDescending(x=>int.Parse(x.Product.Split(',')[0][(x.Tablet?4:6)..],CultureInfo.InvariantCulture))
        .ThenBy(x=>x.Name,StringComparer.Ordinal).ToArray();
    public static readonly Radio[] Radios=Read<Radio[]>("Radios");
    public static readonly CatalogArchive Archive;
    static Library()
    {
        foreach(var m in Models)
            if(m.Region!="")m.Label=m.Name+" · "+m.Region;
        Archive=CatalogArchive.Load(Book,Models,Builds);
    }
    public static PhoneModel[] Devices(string query)
    {
        if(string.IsNullOrWhiteSpace(query))return Models;
        var q=query.Trim();
        if(q.Length==5&&q.StartsWith("A",StringComparison.OrdinalIgnoreCase)&&q.Skip(1).All(char.IsAsciiDigit))
        {
            var ids=Radios.Where(v=>q.Equals(v.Model,StringComparison.OrdinalIgnoreCase)).SelectMany(x=>new[]{x.Product,x.OtherProduct}).ToHashSet();
            return Models.Where(x=>ids.Contains(x.Product)).ToArray();
        }
        return PickerSearch.Models(Models,q);
    }
    public static ProfileRow[] Profiles(Sample s,string q)
    {
        var match=new CatalogSearch(q);
        return s.Files.Where(match.Match).ToArray();
    }
    public static ProfileRow[] VisibleProfiles(Sample s,string q,bool bundled)
    {
        var match=new CatalogSearch(q);
        return s.Files.Where(row=>row.Bundled==bundled&&match.Match(row)).ToArray();
    }
    public static string ModelName(string name,bool en)=>!en?name:name.Replace("12,9″","12.9″")
        .Replace("3-го поколения","3rd generation").Replace("до 512 ГБ","up to 512 GB").Replace(" ТБ"," TB")
        .Replace("США","USA").Replace("Международная","International");
    public static string Region(ProfileRow row,bool en)
    {
        var region=row.Region;
        if(!en)return region.Name;
        if(region.International)return "International";
        if(region.Code.Length==2)try{return new RegionInfo(region.Code).EnglishName;}catch(ArgumentException){}
        return region.Name switch{
            "Несколько стран"=>"Multiple countries","Карибский регион"=>"Caribbean","Тестовые сети"=>"Test networks",
            "Частные сети"=>"Private networks","Заводской тест"=>"Factory test","Общий профиль"=>"Generic profile",
            _=>"Region unspecified"};
    }
    public static string Value(string s,bool en)
    {
        // Missing data in a reference snapshot never proves that a service is off.
        if(s=="Нет данных")return en?"Not recorded":"В примере не указано";
        if(!en)return s;
        return s.Replace("нет флага правки","editing unspecified").Replace("редактируется","editable")
            .Replace("фиксирован","fixed").Replace("Выключено","Off").Replace("Включено","On")
            .Replace("Адрес скрыт","Address hidden").Replace("До ","Up to ")
            .Replace("Есть","Present").Replace("Задан в файле","Set in file").Replace("Короткий номер","Short code")
            .Replace("Международный","International").Replace("Не задан","Unset").Replace("Не указан","Unspecified")
            .Replace("Несколько","Multiple").Replace("Номер задан","Number set").Replace("По коду сети","By network code")
            .Replace("Сотовая сеть","Cellular");
    }
    // Same predicate as the Windows profile table. Different absence explanations
    // are useful context, but they do not make two missing settings unequal.
    public static bool DifferentCenter(FieldNote a,FieldNote b)=>
        a.CenterKey>0&&b.CenterKey>0&&a.CenterKey!=b.CenterKey;
    public static bool Differs(ProfileRow a,ProfileRow b,int i)
    {
        if(a.Values[i]!=b.Values[i])return true;
        if(a.Notes is null||b.Notes is null)return false;
        var x=a.Notes[i];var y=b.Notes[i];
        if(!x.Incomplete&&!y.Incomplete&&i!=26)return false;
        return i==26&&DifferentCenter(x,y)||(x.Indirect||y.Indirect)&&x.Short!=y.Short;
    }
    public static int[] Compare(ProfileRow current,ProfileRow? baseline,bool differences)=>
        Enumerable.Range(0,Book.Fields.Length).Where(i=>baseline==null||!differences||Differs(current,baseline,i)).ToArray();

    public static void Check()
    {
        static void Expect(bool ok,string text)
        {
            if(!ok)throw new InvalidDataException(text);
            Console.WriteLine("OK "+text);
        }
        Expect(Book.Snapshots.Length==19&&Book.Fields.Length==31,"19 catalogs, 31 fields");
        var rows=Book.Snapshots.SelectMany(s=>s.Files).ToArray();
        Expect(rows.Length==12183&&rows.All(r=>r.Values.Length==31),"12183 rows, 377673 values");
        Expect(Value("Билайн WiFiCall",true)=="Билайн WiFiCall","preserve carrier Wi-Fi label");
        Expect(Book.Fields.All(f=>!Regex.IsMatch(ProfileGlossary.Label(f,true),"[А-я]")),"English parameter labels");
        Expect(rows.All(r=>r.Values.All(v=>v=="Билайн WiFiCall"||!Regex.IsMatch(Value(v,true),"[А-я]"))),"English values");
        var sample=Book.Snapshots[0];
        foreach(var (query,expected) in new[]{("25020","Tele2_ru"),("25002","MegaFon_ru"),("257-02","MTS_by"),
            ("@CY =MTN_cy","MTN_cy"),("MobiCom Mongolia","MobiCom_mn"),("Йота","MegaFon_Yota_ru")})
            Expect(Profiles(sample,query) is {Length:>0} list&&list.All(p=>p.Name==expected),query);
        Expect(Profiles(sample,"@CY =MTN_cy").Select(x=>x.Version).Order().SequenceEqual(new[]{"72.0","73.0"}),"both MTN packages");
        Expect(rows.Count(x=>x.Bundled)==6&&Profiles(sample,"=MTN_cy").Single(x=>x.Bundled).Version=="72.0","bundled profiles");
        Expect(VisibleProfiles(sample,"=MTN_cy",false).Single().Version=="73.0"&&
            VisibleProfiles(sample,"=MTN_cy",true).Single().Version=="72.0","build and extra packages isolated");
        var beta=Book.Snapshots.Single(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24D5036h");
        Expect(VisibleProfiles(beta,"=MTN_cy",false).Single().Version=="74.5.1"&&
            VisibleProfiles(beta,"",true).Length==0,"iOS 27.4 beta 1 exact packages");
        Expect(Book.Snapshots.All(s=>VisibleProfiles(s,"",false).Length+VisibleProfiles(s,"",true).Length==s.Files.Length),"lossless catalog split");
        Expect(Devices("A2461").Select(x=>x.Product).Order().SequenceEqual(new[]{"iPad13,10","iPad13,11"}),"shared iPad number");
        var a=Profiles(sample,"=Tele2_ru").Single();
        var b=Profiles(sample,"=MobiCom_mn").Single();
        Expect(Compare(a,a,true).Length==0&&Compare(a,b,true).Length>0&&Compare(a,b,false).Length==31,"compare / only differences");
        Expect(Models.Length==65&&Models.All(m=>Builds.ContainsKey(m.Product))&&Builds.Values.Sum(x=>x.Length)==7571,"65 targets, 7571 release records");
        Expect(Devices("17 PM").Single().Product=="iPhone18,2"&&Devices("A3523").Single().Product=="iPhone18,1","model number and alias");
        Expect(Devices("7 Pro").Length==0&&Devices("iPad13,1").Length==0&&Devices("iPad13,10").Length==1,"numeric boundaries");
        Expect(Devices("18 Pro Max").Length==2&&Devices("V64sAP").Single().Product=="iPhone19,7","board variants");
        foreach(bool english in new[]{true,false})
            Expect(Models.All(m=>Devices(ModelName(m.Label,english)).Any(x=>x.Product==m.Product)),"model names round trip "+english);
        var builds=Builds["iPhone18,1"];
        Expect(PickerSearch.Versions(builds,"iOS","iOS 27.2.1 (24B156)").Length==1,"release by exact build");
        Expect(PickerSearch.Versions(builds,"iOS","iPadOS 27.2.1").Length==0,"separate operating systems");
        Expect(ProfileGlossary.All.Length==44&&ProfileGlossary.Lookup("мщцшаш",false).Entries[0].Id=="VoWiFi","44 terms and inverted keyboard");
        foreach(bool english in new[]{true,false})
            Expect(ProfileGlossary.All.All(t=>ProfileGlossary.Lookup(t.Id,english).Entries[0].Id==t.Id),"exact glossary IDs "+english);
        Expect(Archive.CatalogCount==751&&Archive.RowCount==372920&&Models.All(m=>Archive.For(m.Product).Length>0),"751 firmware catalogs across 65 model/board pairs");
        Expect(rows.All(r=>r.Notes is {Length:31}),"provenance for all examples");
        var target=Models.Single(m=>m.Product=="iPhone18,1");
        var release=builds.Single(x=>x.Build=="24D5036h");
        var first=Archive.Match(target,release);
        var second=Archive.Match(target,builds.Single(x=>x.Build=="24D5036l"));
        Expect(first!=null&&second!=null&&first!=second&&
            new[]{first,second}.All(ed=>ed.Count==680&&Archive.Find(ed,"MTN_cy")?.Version=="74.5.1"),"separate beta 1 build IDs");
        Expect(Archive.Match(target with{Hardware="V64AP"},release)==null&&Archive.Match(target,release with{Version="27.3"})==null,
            "no cross-board or version fallback");
        var t2=Archive.Find(Archive.Match(sample.Target)!,"Tele2_ru")!;
        Expect(t2.Notes?[0].Kind=="System"&&t2.Notes[2].Kind=="Region"&&t2.Notes[5].Kind=="Omitted"&&
            Compare(t2,a,true).Length==0,"t2 system, region and omitted sources");
        using var icon=Resource("Brand.png");
        Expect(icon.Length>1000,"icon embedded");
    }
}
