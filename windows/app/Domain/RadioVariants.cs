using System.Text.RegularExpressions;

namespace CarrierSelector;

// Public Apple identifiers are shared by all units of one hardware variant.
// Neither the serial number nor the device's marketing region is required.
internal sealed record RadioVariant(string Model,string Name,string Product,string Market,string Source,int[] Bands,
    string? OtherProduct=null)
{
    const string Identification="https://support.apple.com/ru-ru/108044";
    const string TabletIdentification="https://support.apple.com/ru-ru/108043";
    internal bool Tablet=>Name?.StartsWith("iPad ",StringComparison.Ordinal)==true;
    internal bool WifiOnly=>Tablet&&Product=="";
    internal bool Matches(string? product)=>!string.IsNullOrEmpty(product)&&(product==Product||product==OtherProduct);
    internal bool LteOnly=>Tablet&&!WifiOnly&&NetworkGuide.For(Product)==RadioClass.LteOnly;
    internal bool HasSpecs=>Bands.Length!=0;
    internal bool SafeSource=>Source=="https://www.apple.com/iphone/cellular/"||
        Source!=null&&Source.Length<80&&Regex.IsMatch(Source,@"\Ahttps://support\.apple\.com/[a-z]{2}-[a-z]{2}/[0-9]{6}\z");
    // Capacity variants of the same iPad can share a regional A-number.
    // Do not infer the board from the first/only entry in a filtered picker.
    sealed record Pair(string First,string Other,string Board,string Large);
    static readonly Pair[] pairs=[
        new("iPad13,6","iPad13,7","J518","1–2 ТБ"),
        new("iPad13,10","iPad13,11","J523","1–2 ТБ"),
        new("iPad8,3","iPad8,4","J318","1 ТБ"),
        new("iPad8,7","iPad8,8","J321","1 ТБ")];
    static bool ValidPair(string first,string? second)=>second==null?
        !pairs.Any(p=>p.First==first||p.Other==first):
        pairs.Any(p=>p.First==first&&p.Other==second);

    internal readonly record struct Choice(PhoneModel Model,string Capacity);
    internal Choice[] Choices(IEnumerable<PhoneModel> items)
    {
        if(WifiOnly)return [];
        var candidates=items.Where(m=>Matches(m.Product)).Take(3).ToArray();
        if(OtherProduct==null)return candidates.Length==1&&PhoneModel.MatchesBoard(Product,candidates[0].Hardware)
            ?[new(candidates[0],"")]:[];
        var pair=pairs.FirstOrDefault(p=>p.First==Product&&p.Other==OtherProduct);
        if(pair==null||candidates.Length!=2)return [];
        var left=candidates.FirstOrDefault(m=>m.Product==Product);
        var right=candidates.FirstOrDefault(m=>m.Product==OtherProduct);
        if(left==null||right==null||
            !StringComparer.OrdinalIgnoreCase.Equals(left.Hardware,pair.Board+"AP")||
            !StringComparer.OrdinalIgnoreCase.Equals(right.Hardware,pair.Board+"XAP"))return [];
        return [new(left,"До 512 ГБ"),new(right,pair.Large)];
    }
    bool ValidProduct()
    {
        if(!Tablet)return OtherProduct==null&&Name.StartsWith("iPhone ",StringComparison.Ordinal)&&
            Regex.IsMatch(Product,@"\AiPhone[1-9][0-9]?,[1-9][0-9]?\z")&&Source!=TabletIdentification&&
            HasSpecs!=(Source==Identification);
        if(Source==Identification||Source=="https://www.apple.com/iphone/cellular/"||
           HasSpecs==(Source==TabletIdentification)||!ValidPair(Product,OtherProduct))return false;
        if(WifiOnly)return !HasSpecs&&Market=="Только Wi-Fi";
        if(Market=="Только Wi-Fi"||!Product.StartsWith("iPad",StringComparison.Ordinal))return false;
        var radio=NetworkGuide.For(Product);
        return radio!=RadioClass.Unlisted&&(!HasSpecs||radio==RadioClass.FiveG)&&
            (OtherProduct==null||NetworkGuide.For(OtherProduct)==radio);
    }

    bool Valid(bool tablet)=>SafeSource&&Model!=null&&Regex.IsMatch(Model,@"\AA[0-9]{4}\z")&&
        Product!=null&&Tablet==tablet&&Name is {Length:>=6 and <=44}&&!Name.Any(char.IsControl)&&
        !string.IsNullOrWhiteSpace(Market)&&Market.Length<90&&!Market.Any(char.IsControl)&&
        Bands is {Length:<=100}&&ValidProduct()&&
        Bands.All(n=>n is >0 and <1024)&&Bands.SequenceEqual(Bands.Distinct().Order());

    internal static RadioVariant[] Checked(IEnumerable<RadioVariant> source,IEnumerable<RadioVariant>? tablets=null)=>source
        .Select(x=>(row:x,tablet:false)).Concat((tablets??[]).Select(x=>(row:x,tablet:true)))
        .Where(x=>x.row?.Model!=null).GroupBy(x=>x.row.Model,StringComparer.OrdinalIgnoreCase)
        .Where(g=>g.Count()==1).Select(g=>g.First()).Where(x=>x.row.Valid(x.tablet)).Select(x=>x.row).ToArray();

    internal static RadioVariant? Find(string? input)
    {
        if(input==null||input.Length>12||input.Any(char.IsControl))return null;
        var digits=input.Trim();
        if(digits.Length>=1&&digits[0] is 'a' or 'A' or 'А' or 'а')digits=digits[1..].TrimStart(' ');
        if(digits.Length!=4||!digits.All(char.IsAsciiDigit))return null;
        string code="A"+digits;
        return Handbook.Variants.FirstOrDefault(x=>x.Model==code);
    }

    internal static RadioVariant[] For(string product)=>Handbook.Variants.Where(x=>x.Matches(product)).ToArray();
}
