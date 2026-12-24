using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CarrierSelector;

// Display-only metadata. These names never participate in bundle selection,
// update eligibility, matching a SIM for a write, or checking a signature.
internal static class OperatorIdentity
{
    // Match a packet by exact Apple filename, not by substrings such as "Tele2"
    // (also used in Tele2_Sberbank_ru and in a number of foreign networks).
    static readonly Dictionary<string,string> profiles=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tele2_ru"]="t2",["T2_ru"]="t2",["MegaFon_ru"]="mega",
        ["VimpelCom_ru"]="beeline",["Beeline_ru"]="beeline",
        ["MegaFon_Yota_ru"]="yota",["Yota_ru"]="yota",
        ["Tele2_Sberbank_ru"]="sber",["Sberbank_ru"]="sber",
        ["MTS_ru"]="mts",["MTS_by"]="mtsby",["mobilkom_by"]="a1",["life_by"]="life"
    };
    public static string Profile(string name)=>profiles.GetValueOrDefault(name,"");
    public static string Line(SimLine line)
    {
        if(line.Operator==null||line.Mnc==null||line.Mcc==null)return "";
        string op=ProfileRow.Normalize(line.Operator);
        string code=line.Mcc+line.Mnc.PadLeft(2,'0');
        // Explicit SIM branding takes precedence over a host network.
        // Never deduce the operator from an installed foreign profile.
        if(line.Mcc is not ("" or "250" or "257"))return "";
        var named=op switch
        {
            "т2" or "t2" or "tele2" or "теле2" or "t2tele2" or "tele2ru" or "t2ru"=>"t2",
            "мегафон" or "megafon" or "megaphone" or "megafonru"=>"mega",
            "mts" or "мтс" or "mobiletelesystems"=>line.Mcc switch{"257"=>"mtsby","250"=>"mts",_=>""},
            "mtsrus" or "mtsru" or "мтсроссия"=>"mts",
            "билайн" or "beeline" or "vimpelcom" or "beelineru"=>"beeline",
            "йота" or "yota" or "yotaru"=>"yota",
            "сбермобайл" or "sbermobile" or "сбербанк" or "sberbank"=>"sber",
            "ростелеком" or "ростелекоммобайл" or "rostelecom" or "rtmobile"=>"rt",
            "тмобайл" or "тбанкмобайл" or "тинькоффмобайл" or "tbankmobile" or "tinkoffmobile" or "tmobileru"=>"tm",
            "tmobile" when code=="25062"&&line.Usable=>"tm",
            "втбмобайл" or "vtbmobile"=>"vtb",
            "газпромбанкмобайл" or "gpbmobile" or "гпбмобайл"=>"gpb",
            "беларусьмтсby" or "мтсбеларусь" or "мтсby" or "mtsby" or "mtsbelarus"=>"mtsby",
            "беларусьa1" or "беларусьа1" or "a1by" or "а1by" or "a1belarus" or "velcom"=>"a1",
            "life" or "лайф" or "a1" or "а1" when line.Mcc=="257"=>op is "a1" or "а1"?"a1":"life",
            "беларусьlife" or "lifeby" or "lifebelarus" or "bestby"=>"life",
            _=>""
        };
        if(named!="")
        {
            if(line.Mcc!="" && (line.Mcc=="257")!=(named is "a1" or "life" or "mtsby"))return "";
            return named;
        }
        // Avoid showing a host's logo when an unknown MVNO supplies its own name.
        if(!line.Usable)return "";
        if(op!="" && op is not ("оператор" or "неизвестно" or "неизвестныйоператор" or "unknown" or "carrier")
           && !(op.All(char.IsAsciiDigit)&&(op==code||op==line.Mcc+line.Mnc)))return "";
        return code switch
        {
            "25001"=>"mts","25002"=>"mega","25011"=>"yota","25020"=>"t2","25050"=>"sber","25099"=>"beeline",
            "25062"=>"tm",
            "25701"=>"a1","25702"=>"mtsby","25704"=>"life",_=>""
        };
    }

    internal static string? KnownName(string key)=>Handbook.Manual.ById(key) switch
    {
        {Id:"mtsby"}=>"МТС Беларусь",
        {Id:"mts"}=>"МТС Россия",
        {Id:not "other"} op=>op.Name,
        _=>null
    };

    // Never use the active bundle's brand or another line's host network
    // in place of a SIM name. This property is not part of the wire object.
    internal static string Label(SimLine line)
    {
        string? known=KnownName(Line(line));
        if(known!=null)return known;
        string original=line.Operator?.Trim()??"";
        return ProfileRow.Normalize(original) is "" or "carrier" or "unknown" or "неизвестно"
            or "оператор" or "неизвестныйоператор" or "операторнеопределён"
            ?(line.Kind=="eSIM"?"eSIM":"Оператор не определён"):original;
    }

    static readonly Dictionary<string,ImageSource> cache=new(StringComparer.Ordinal);
    public static ImageSource? Image(string id)
    {
        if(id=="")return null;
        if(cache.TryGetValue(id,out var cached))return cached;
        using var s=typeof(OperatorIdentity).Assembly.GetManifestResourceStream("CarrierSelector.operator."+id);
        if(s==null)return null;
        var source=new BitmapImage();
        source.BeginInit();
        source.CacheOption=BitmapCacheOption.OnLoad;
        source.StreamSource=s;
        source.DecodePixelWidth=160;
        source.EndInit();
        source.Freeze();
        // Keep transparent marks readable in both Windows themes.
        var group=new DrawingGroup();
        using(var dc=group.Open())
        {
            Rect bounds=new(0,0,160,160);
            dc.DrawRectangle(id=="t2"?Brushes.Black:Brushes.White,null,bounds);
            dc.DrawImage(source,bounds);
        }
        group.Freeze();
        var image=new DrawingImage(group);image.Freeze();
        return cache[id]=image;
    }
    public static Border Tile(ImageSource icon,double size)
    {
        var b=new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size*.185),
            Background=new ImageBrush(icon){Stretch=Stretch.Uniform},VerticalAlignment=VerticalAlignment.Center};
        RenderOptions.SetBitmapScalingMode(b,BitmapScalingMode.HighQuality);
        return b;
    }
}
