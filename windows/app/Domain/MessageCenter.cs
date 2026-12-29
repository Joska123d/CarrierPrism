using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CarrierSelector;

// Closed vocabulary, created from the same package as the reader.
// Addresses are literal plist values: render as text, never navigate or resolve.
internal sealed record MessageCenter(string Address,int Size,int Recipients,int Dimension,int Rate,bool Proxy)
{
    static readonly Regex Format=new(@"\A(?:https?://)?[a-zA-Z0-9.-]+(?::[0-9]{1,5})?(?:/[A-Za-z0-9_./-]*)?\??\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex Digits=new(@"[0-9]{6}",RegexOptions.CultureInvariant);
    internal bool Valid=>Address is {Length:>0 and <=95}&&!Address.Contains("..")&&Format.IsMatch(Address)&&
        !Digits.IsMatch(Address)&&Size>=0&&Recipients>=0&&Dimension>=0&&Rate>=0;
    internal static int Index(string tag)
    {
        const string digits="0123456789abcdefghijklmnopqrstuvwxyz";
        if(tag.Length!=3||tag[0]!='Z')return -1;
        int a=digits.IndexOf(tag[1]),b=digits.IndexOf(tag[2]);
        return a<0||b<0?-1:a*36+b;
    }
    static string N(int n)=>n.ToString("N0",CultureInfo.InvariantCulture).Replace(',','\u202f');
    internal string Summary=>Size is >0 and <=16777216?Address+" · "+N(Size)+" Б":Address;
    // A compact text label for history and selectors. Include the protocol
    // without producing a clickable URL, even after copying a comparison.
    internal string Lookup=>Address.StartsWith("https://",StringComparison.Ordinal)
        ?Summary[8..]+" · HTTPS":Address.StartsWith("http://",StringComparison.Ordinal)
        ?Summary[7..]+" · HTTP":Summary+" · без схемы";
    internal string Details
    {
        get
        {
            var facts=new List<string>();
            if(!Address.Contains("://",StringComparison.Ordinal))
                facts.Add("В MMSC записан адрес без схемы. Программа не добавляет её сама.");
            if(Size>0)
                facts.Add(Size<=16777216?"MaxMessageSize в файле — "+N(Size)+" байт.":
                    "В MaxMessageSize записано необычно большое значение "+N(Size)+". Считать его лимитом оператора нельзя.");
            if(Recipients>0)facts.Add("Число получателей (MaxRecipients) — до "+N(Recipients)+".");
            if(Dimension>0)facts.Add("Размер изображения (MaxImageDimension) — до "+N(Dimension)+" пикселей.");
            if(Rate>0)facts.Add("В MaxVideoBitrate записано "+N(Rate)+".");
            if(Proxy)facts.Add("В профиле отдельно указан прокси MMS.");
            facts.Add("Адрес показан как текст. Фактические ограничения зависят от сети и тарифа.");
            return string.Join(" ",facts);
        }
    }
}

internal static partial class Handbook
{
    static readonly Lazy<MessageCenter[]> centerIndex=new(()=>
    {
        try
        {
            var rows=Read<MessageCenter[]>("MessageCenters");
            return rows is {Length:>0 and <=1296}&&rows.All(r=>r?.Valid==true)&&rows.Distinct().Count()==rows.Length
                ?rows:[];
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return [];}
    });
    internal static MessageCenter? Center(FileTrace? trace)
    {
        if(trace is not {CenterId:>=0}||trace.Sources[26] is not ('p' or 'b'))return null;
        var rows=centerIndex.Value;
        return trace.CenterId<rows.Length?rows[trace.CenterId]:null;
    }
}
