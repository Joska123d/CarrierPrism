using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Globalization;
using System.Collections;

namespace CarrierSelector;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? name=null)=>PropertyChanged?.Invoke(this,new(name));
    protected bool Store<T>(ref T fieldValue,T value,[CallerMemberName] string? name=null)
    {
        if(EqualityComparer<T>.Default.Equals(value,fieldValue))return false;
        fieldValue=value; Changed(name); return true;
    }
}

public sealed record Location(string Name,string Code,bool International,string Note,string Also)
{
    private static readonly Dictionary<string,BitmapSource> flags=[];
    private static readonly Dictionary<string,string> countries;
    private static readonly HashSet<string> globals;
    private static readonly Dictionary<string,string[]> special;
    static Location()
    {
        using var s=typeof(Location).Assembly.GetManifestResourceStream("CarrierSelector.Regions.json")!;
        using var d=JsonDocument.Parse(s);
        countries=d.RootElement.GetProperty("COUNTRIES").Deserialize<Dictionary<string,string>>()!;
        globals=d.RootElement.GetProperty("GLOBAL_PROFILES").Deserialize<HashSet<string>>()!;
        special=d.RootElement.GetProperty("SPECIAL_REGIONS").Deserialize<Dictionary<string,string[]>>()!;
    }
    public static Location Lookup(PackageData data)=>ForName(data.Name,data.GlobalFlag);
    internal static Location ForName(string name,bool? global=null)
    {
        var suffix=name.Contains('_') ? name[(name.LastIndexOf('_')+1)..].ToUpperInvariant() : "";
        var text=countries.GetValueOrDefault(suffix,"");
        var code=suffix switch {"UK"=>"GB","FRANCE"=>"FR","GERMANY"=>"DE","ITALY"=>"IT",_=>suffix};
        if(global??globals.Contains(name))return new("Международный","",true,
            "Профиль для нескольких стран. Набор доступных сетей зависит от оператора и тарифа.",text);
        if(special.TryGetValue(name,out var label))return new(label[0],name=="Uros"?"SE":"",false,label[1],"");
        return text.Length>0?new(text,code,false,"",""):
            new("Без региона","",false,"Для этой версии не удалось надёжно определить регион.","");
    }

    public BitmapSource? Flag
    {
        get
        {
            if(Code.Length!=2)return null;
            if(flags.TryGetValue(Code,out var f))return f;
            string name=$"CarrierSelector.flag.{Code.ToLowerInvariant()}.png";
            using var stream=typeof(Location).Assembly.GetManifestResourceStream(name);
            if(stream==null)return null;
            var bitmap=new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption=BitmapCacheOption.OnLoad;
            bitmap.StreamSource=stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return flags[Code]=bitmap;
        }
    }
}

public sealed class ProfileRow:Observable
{
    public PackageData Data {get;private set;}
    public Location Region {get;private set;}
    public string Key=>Data.Key;
    public string Name=>Data.Name;
    public System.Windows.Media.ImageSource? OperatorImage=>OperatorIdentity.Image(OperatorIdentity.Profile(Data.Name));
    public string Version=>Data.Version;
    public string Caption=>Name+" "+Version;
    public string State=>Data.State;
    public bool CanFetch=>Data.Source=="apple" && State is "cloud" or "error";
    public bool Available=>State is "saved" or "included";
    public bool Preview=>Data.PreviewFacts&&State=="cloud"&&Data.Features.Count>0;
    public bool CanCompare=>Available||Preview;
    public bool Bundled=>State=="included";
    public bool CanMark=>CanFetch&&!Busy&&!Queued;
    public string Badge=>Queued?"В очереди":Busy?(ReadBack?"На диске":"Загрузка"):State switch{"checking"=>"Проверка…","included"=>"В комплекте","saved"=>"Скачан","error"=>"Повторить",_=>"Скачать"};
    public string ToolTipText=>Queued?"Убрать из очереди · "+Caption:
        Busy?ReadBack?"Файлы сохранены. Дождитесь итоговой сверки.":"Пакет уже входит в текущую загрузку":State switch
    {
        "checking"=>"Идёт проверка. Статус и параметры появятся после сверки файлов.",
        "included"=>"Встроен в приложение. Скачивать не нужно.",
        "saved"=>"Проверен на компьютере. Открыть параметры.",
        "error"=>"Пакет недоступен. Повторить загрузку и проверку.",
        _=>"Скачать только "+Caption+" на компьютер"
    };
    public bool Favorite {get;set=>Store(ref field,value);}
    public bool Marked {get;set=>Store(ref field,value);}
    public int Priority {get;private set;}=5;
    string onLine="",rankSlot="kOne";
    bool showingLines;
    public bool OtherLine {get;private set=>Store(ref field,value);}
    public bool Current {get;private set=>Store(ref field,value);}
    public bool Recommended {get;private set=>Store(ref field,value);}
    public bool InPlan {get;private set=>Store(ref field,value);}
    void TransferChanged()
    {
        Changed(nameof(Badge));Changed(nameof(ToolTipText));Changed(nameof(CanMark));Changed(nameof(Description));
    }
    public bool Busy {get;set{if(Store(ref field,value))TransferChanged();}}
    public bool Queued {get;set{if(Store(ref field,value))TransferChanged();}}
    public bool ReadBack {get;set{if(Store(ref field,value))TransferChanged();}}
    public string Explanation {get;private set=>Store(ref field,value);}="";
    public string Index {get;private set;}
    public string FavoriteKey=>Name;
    public string Sortable {get;private set;}
    public string Country=>Region.Name;
    public string Marker=>InPlan?"В плане":showingLines&&onLine.Length>0?onLine:Recommended?"Выбор":"";
    public string Description=>$"{Caption}, {Region.Name}, {Badge}"+(Current?", активный":"")+(Recommended?", рекомендован":"");
    static readonly Dictionary<string,string> aliases=new(StringComparer.OrdinalIgnoreCase)
    {
        ["MobiCom_mn"]="мобиком мобикоммн монголия",["Tele2_ru"]="теле2 t2 т2 теледва",
        ["MegaFon_ru"]="мегафон мегафона",["MTN_cy"]="мтн кипр epic",["MTS_ru"]="мтс",
        ["Vodafone_hu"]="водафон венгрия",["Beeline_ru"]="билайн",["Yota_ru"]="йота",
        ["VimpelCom_ru"]="билайн beeline вимпелком",["MegaFon_Yota_ru"]="йота yota",
        ["Tele2_Sberbank_ru"]="сбермобайл сбербанк sbermobile",["mobilkom_by"]="а1 a1 velcom велком",
        ["MTS_by"]="мтс беларусь мтсby",["life_by"]="лайф life бест"
    };
    public static string SearchName(string name)=>Normalize(name+" "+aliases.GetValueOrDefault(name,""));
    static string VersionKey(string version)=>string.Join(".",version.Split('.').Select(n=>n.PadLeft(8,'0')));
    static string SearchIndex(PackageData data,Location location)=>Normalize(string.Join(' ',data.Name,data.Version,location.Code,
           location.Name,location.Also,aliases.GetValueOrDefault(data.Name,""),location.International?"global worldwide международный":"",
           ServerIndex(data.Features.GetValueOrDefault(Handbook.Server,""))));
    public static string ServerIndex(string value)=>Handbook.HasServer(value)?"сервер "+value:"";
    public static string Normalize(string s)
    {
        var b=new StringBuilder(s.Length);
        foreach(var c in s.ToLowerInvariant())if(char.IsLetterOrDigit(c))b.Append(c=='ё'?'е':c);
        return b.ToString();
    }
    public ProfileRow(PackageData data)
    {
        Data=data;
        Region=Location.Lookup(data);
        Index=SearchIndex(data,Region);
        Sortable=VersionKey(data.Version);
    }
    public bool Replace(PackageData d,bool merge=false)
    {
        if(d.Key!=Key || d.Name!=Name || d.Version!=Version)throw new InvalidOperationException("Пакет изменился.");
        bool changed=State!=d.State||Data.GlobalFlag!=d.GlobalFlag||Data.Original!=d.Original||Data.PreviewFacts!=d.PreviewFacts||
            Data.Features.GetValueOrDefault(Handbook.Server)!=d.Features.GetValueOrDefault(Handbook.Server);
        Data=merge?Data with{State=d.State,Original=d.Original,PreviewFacts=d.PreviewFacts,GlobalFlag=d.GlobalFlag??Data.GlobalFlag,Features=d.Features}:d;
        if(changed)
        {
            Region=Location.Lookup(Data);
            Index=SearchIndex(Data,Region);
            Changed(string.Empty);
        }
        return changed;
    }
    public bool Rank(CatalogData feed)
    {
        var before=Priority;
        var old=onLine;
        string? active=null;
        foreach(var (id,line) in feed.Lines)
        {
            if(line.Profile!=Name||line.Version!=Version)continue;
            if(active!=null){active="Обе SIM";break;}
            active=Ui.Slot(id);
        }
        onLine=active??"";
        Priority=Data.Recommended.Contains(rankSlot)?0:onLine==Ui.Slot(rankSlot)||onLine=="Обе SIM"?1:onLine!=""?2:3;
        if(old!=onLine)Changed(nameof(Marker));
        return before!=Priority;
    }
    public void ForSlot(string slot,SimLine? sim,string? planned,bool favorite)
    {
        string previous=Marker;
        Current=sim is not null && sim.Profile==Name && sim.Version==Version;
        showingLines=sim!=null;
        OtherLine=showingLines&&!Current&&onLine!="";
        InPlan=planned==Key;
        Recommended=showingLines&&Data.Recommended.Contains(slot);
        rankSlot=slot;
        Priority=Recommended?0:Current?1:onLine!=""?2:3;
        Explanation=showingLines?Data.Notes.GetValueOrDefault(slot,"").TrimStart('★',' '):"";
        Favorite=favorite;
        if(previous!=Marker){Changed(nameof(Marker));Changed(nameof(Description));}
    }
}
public enum ProfileFilter { All, Suggested, Saved, Starred, Global, Pending, Included, Problems, Cached, Remote, Marked }
public enum OrderByProfile { Name, Region, Version, Status, Smart }
public sealed class CatalogModel
{
    readonly List<ProfileRow> rows=[];
    readonly Dictionary<string,ProfileRow> byKey=[];
    readonly HashSet<string> favorites;
    private ProfileSearch tokens=new("");
    public string Search {get;private set;}="";
    public ProfileFilter Filter {get;private set;}
    public OrderByProfile Sort {get;private set;}
    public bool Descending {get;private set;}
    public ListCollectionView View {get;}
    public Firmware? Target {get;private set;}
    public IReadOnlyCollection<ProfileRow> Rows=>rows;
    public IReadOnlyDictionary<string,ProfileRow> Index=>byKey;
    public ProfileRow? Row(string? key)=>key!=null?byKey.GetValueOrDefault(key):null;
    public List<ProfileRow> Marked=>rows.Where(x=>x.Marked&&x.CanMark).ToList();
    public int Included=>rows.Count(x=>x.Bundled);
    public int Available=>rows.Count(x=>x.Available);
    public int Saved=>rows.Count(x=>x.State=="saved");
    public int Cloud=>rows.Count(x=>x.State=="cloud");
    public int Errors=>rows.Count(x=>x.State=="error");
    public int Total=>rows.Count;
    public int Dynamic=>rows.Count-Included;

    public CatalogModel(HashSet<string> favorites,bool smart=false)
    {
        this.favorites=favorites;
        Sort=smart?OrderByProfile.Smart:OrderByProfile.Name;
        View=new ListCollectionView(rows){Filter=Match,CustomSort=new ProfileOrder(Sort,false)};
    }

    bool Match(object o)
    {
        if(o is not ProfileRow r)return false;
        bool keep=Filter switch{
            ProfileFilter.Suggested=>r.Recommended,ProfileFilter.Saved=>r.Available,
            ProfileFilter.Starred=>r.Favorite,ProfileFilter.Global=>r.Region.International,
            ProfileFilter.Marked=>r.Marked&&r.CanFetch,ProfileFilter.Pending=>r.CanFetch,ProfileFilter.Cached=>r.State=="saved",ProfileFilter.Remote=>r.State=="cloud",ProfileFilter.Included=>r.Bundled,ProfileFilter.Problems=>r.State=="error",_=>true};
        return keep&&tokens.Match(r.Index);
    }
    public bool Query(string text,ProfileFilter filter)
    {
        if(Search==text && filter==Filter)return false;
        Search=text;
        Filter=filter;
        tokens=new(text);
        View.Refresh();
        return true;
    }
    public void Order(OrderByProfile key)
    {
        Descending=key==Sort?!Descending:key==OrderByProfile.Version;
        Sort=key;
        View.CustomSort=new ProfileOrder(key,Descending);
    }

    // A read may return the same USB identity with different cache details.
    // Compare the actual on-screen rows, including local download results,
    // instead of trusting an old device handle or a profile count.
    public bool HasSameRows(CatalogData next)
    {
        if(Target?.Same(next.Target)!=true||rows.Count!=next.Rows.Length)return false;
        static bool EqualMap(Dictionary<string,string> a, Dictionary<string,string> b)
        {
            if(a.Count!=b.Count)return false;
            foreach(var (key,value) in a)
                if(!b.TryGetValue(key,out var current)||value!=current)return false;
            return true;
        }
        for(int i=0;i<rows.Count;i++)
        {
            var a=rows[i].Data;var b=next.Rows[i];
            if(a.Key!=b.Key||a.Name!=b.Name||a.Version!=b.Version||a.Source!=b.Source||a.State!=b.State||
               a.Original!=b.Original||a.PreviewFacts!=b.PreviewFacts||a.Eligible!=b.Eligible||a.GlobalFlag!=b.GlobalFlag||a.Compatibility!=b.Compatibility||
               !a.Recommended.AsSpan().SequenceEqual(b.Recommended)||
               !EqualMap(a.Notes,b.Notes)||!EqualMap(a.Features,b.Features))return false;
        }
        return true;
    }
    // Validate the entire batch before touching Target, row objects, marks
    // or the active CollectionView. A bad last row must not leave a hybrid.
    void ValidateRows(PackageData[] source,bool reuse)
    {
        if(source==null)throw new InvalidDataException("Пустой ответ каталога.");
        var keys=new HashSet<string>(source.Length,StringComparer.Ordinal);
        foreach(var d in source)
        {
            if(d is null||string.IsNullOrWhiteSpace(d.Key)||string.IsNullOrWhiteSpace(d.Name)||
               string.IsNullOrWhiteSpace(d.Version)||d.Source is not ("apple" or "app")||
               d.State is not ("saved" or "checking" or "cloud" or "error" or "included")||
               d.State!="checking"&&((d.State=="included")!=(d.Source=="app"))||
               d.Recommended==null||d.Notes==null||d.Features==null||
               d.Notes.ContainsValue(null!)||d.Features.ContainsValue(null!))
                throw new InvalidDataException("Неполные сведения о профиле. Обновите каталог.");
            if(!keys.Add(d.Key))throw new InvalidDataException("Профили дублируются в каталоге.");
            if(reuse&&byKey.TryGetValue(d.Key,out var old)&&
               (old.Name!=d.Name||old.Version!=d.Version||old.Data.Source!=d.Source))
                throw new InvalidDataException("Состав профиля изменился. Обновите каталог.");
        }
    }
    internal void Validate(CatalogData feed)
    {
        if(feed.Lines==null||feed.Lines.ContainsValue(null!)||feed.Excluded==null)
            throw new InvalidDataException("Неполные данные о линиях. Обновите устройство.");
        ValidateRows(feed.Rows,Target?.Same(feed.Target)==true);
    }
    public bool Update(CatalogData feed)
    {
        Validate(feed);
        bool same=Target!=null&&Target.Same(feed.Target);
        Target=feed.Target;
        var source=feed.Rows;
        bool changed=same && (rows.Count!=source.Length || source.Any(r=>!byKey.ContainsKey(r.Key)));
        bool refresh=false;
        if(!same||changed)
        {
            var old=same?new Dictionary<string,ProfileRow>(byKey):[];
            rows.Clear();byKey.Clear();
            foreach(var data in source)
            {
                if(!old.TryGetValue(data.Key,out var row))row=new ProfileRow(data);
                else row.Replace(data);
                if(!row.CanFetch)row.Marked=false;
                row.Rank(feed);
                row.Favorite=favorites.Contains(row.Name);
                byKey.Add(data.Key,row);
                rows.Add(row);
            }
            View.Refresh();
        }
        else
        {
            foreach(var d in source)
            {
                var row=byKey[d.Key];
                bool eligible=Match(row);
                string country=row.Country;
                bool updated=row.Replace(d);
                if(row.Rank(feed)&&Sort==OrderByProfile.Smart)refresh=true;
                if(!row.CanFetch)row.Marked=false;
                if(updated && (eligible!=Match(row)||Sort==OrderByProfile.Status||country!=row.Country && Sort==OrderByProfile.Region))refresh=true;
            }
            if(refresh)View.Refresh();
        }
        return same;
    }
    public void Apply(PackageData[] items)
    {
        ValidateRows(items,true);
        bool refresh=false;
        foreach(var item in items)
        {
            if(!byKey.TryGetValue(item.Key,out var row))continue;
            bool matched=Match(row);
            string country=row.Country;
            if(row.Replace(item,true)&&(matched!=Match(row)||Sort==OrderByProfile.Status||country!=row.Country&&Sort==OrderByProfile.Region))
                refresh=true;
            if(!row.CanFetch)row.Marked=false;
        }
        if(refresh)View.Refresh();
    }
    public void SetLine(string slot,SimLine? line,string? pending)
    {
        bool refresh=false;
        foreach(var row in rows)
        {
            var matched=Match(row);
            int rank=row.Priority;
            row.ForSlot(slot,line,pending,favorites.Contains(row.Name));
            if(Sort==OrderByProfile.Smart&&rank!=row.Priority)refresh=true;
            if(matched!=Match(row))refresh=true;
        }
        if(refresh)View.Refresh();
    }
    public void MarkAll(bool value)
    {
        foreach(ProfileRow r in View)if(r.CanMark||!value)r.Marked=value;
    }
    public void UnmarkAll(){foreach(var r in rows)r.Marked=false;}
    public void Clear(){if(rows.Count>0){rows.Clear();View.Refresh();}byKey.Clear();Target=null;}
    sealed class ProfileOrder(OrderByProfile sort,bool descending):IComparer
    {
        public int Compare(object? a, object? b)
        {
            if(a is not ProfileRow x || b is not ProfileRow y)return 0;
            int k=sort switch{
                OrderByProfile.Smart=>x.Priority.CompareTo(y.Priority),
                OrderByProfile.Region=>StringComparer.CurrentCultureIgnoreCase.Compare(x.Country,y.Country),
                OrderByProfile.Version=>StringComparer.Ordinal.Compare(x.Sortable,y.Sortable),
                OrderByProfile.Status=>StringComparer.Ordinal.Compare(x.State,y.State),
                _=>StringComparer.OrdinalIgnoreCase.Compare(x.Name,y.Name)};
            if(k!=0)return descending?-Math.Sign(k):k;
            k=StringComparer.OrdinalIgnoreCase.Compare(x.Name,y.Name);
            if(k!=0)return k;
            k=StringComparer.Ordinal.Compare(y.Sortable,x.Sortable);
            return k!=0?k:StringComparer.Ordinal.Compare(x.Key,y.Key);
        }
    }
}
