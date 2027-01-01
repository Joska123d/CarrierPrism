using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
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

internal sealed record DownloadFailure(string Title,string Advice)
{
    internal static DownloadFailure Explain(string? kind)=>new(SupportReport.Category(kind),kind switch
    {
        "space"=>"Освободите место на диске с программой и повторите загрузку.",
        "access" or "PermissionError"=>"Проверьте, можно ли сохранять файлы в папке программы.",
        "path"=>"Закройте приложение и перенесите его вместе с Data ближе к корню диска.",
        "file-busy"=>"Закройте программу, в которой открыт файл, и повторите загрузку.",
        "signature" or "SignatureError" or "BundleSignatureError" or "reference" or "integrity" or "IntegrityError"=>
            "Откройте каталог заново и повторите проверку. Пакет без подтверждения установить нельзя.",
        "source-limit" or "source-busy"=>"Подождите и повторите загрузку позже.",
        "source-changed"=>"Заново откройте каталог этой сборки и повторите загрузку.",
        "source-dropped" or "source-timeout" or "timeout" or "network" or "source" or "source-range"=>
            "Проверьте подключение к интернету и повторите загрузку.",
        _=>"Повторите загрузку. Установка доступна только после проверки пакета."
    });
}

public sealed class ProfileRow:Observable
{
    // This small stamp never points back to the catalog or another row.
    internal CatalogTotalsStamp? TotalsStamp {get;init;}
    public PackageData Data {get;private set;}
    internal Firmware? Family {get;init;}
    public Location Region {get;private set;}
    public string Key=>Data.Key;
    public string Name=>Data.Name;
    public System.Windows.Media.ImageSource? OperatorImage=>OperatorIdentity.Image(OperatorIdentity.Profile(Data.Name));
    // A package can be in the portable distribution as well as in Apple's
    // catalog. Different origins are not updates and have distinct row keys.
    public string OriginNote {get;private set;}="";
    public string VersionSource=>OriginNote==""?"":Data.Source=="app"?"Комплект":"Apple";
    public string InlineRelease=>OriginNote==""?Version:Version+" · "+VersionSource;
    internal void ShowOrigins(string note)
    {
        if(note==OriginNote)return;
        OriginNote=note;
        Changed(nameof(VersionSource));Changed(nameof(InlineRelease));
        Changed(nameof(OriginNote));Changed(nameof(Description));
    }
    public string Version=>Data.Version;
    public string Caption=>Name+" "+Version;
    public string State=>Data.State;
    // A reason belongs to a single live catalog row, not to the package name
    // across OS builds. Never retain a worker message, file name or key here.
    internal DownloadFailure? TransferCause {get;private set;}
    internal void ExplainFailure(string? kind)
    {
        if(State!="error")return;
        TransferCause=DownloadFailure.Explain(kind);
        Changed(nameof(ToolTipText));
    }
    bool offline;
    internal void SetOffline(bool value)
    {
        if(offline==value)return;
        offline=value;
        Changed(nameof(CanFetch));TransferChanged();
    }
    public bool Missing=>Data.Source=="apple"&&State is "cloud" or "error";
    public bool CanFetch=>!offline&&Missing;
    public bool Available=>State is "saved" or "included";
    public bool Preview=>Data.PreviewFacts&&State=="cloud"&&Data.Features.Count>0;
    public bool CanCompare=>Available||Preview;
    public bool Bundled=>State=="included";
    public bool CanMark=>CanFetch&&!Busy&&!Queued;
    public bool CanRemove=>Data.Source=="apple"&&State=="saved"&&!Busy&&!Queued;
    public string Badge=>Queued?"В очереди":Busy?(ReadBack?"На диске":"Загрузка"):State switch{
        "checking"=>"Проверка…","included"=>"В комплекте","saved"=>"Скачан",
        "error"=>offline?"Ошибка":"Повторить",_=>offline?"Нет на ПК":"Скачать"};
    public string ToolTipText=>Queued?"Убрать из очереди · "+Caption:
        Busy?ReadBack?"Файлы сохранены. Дождитесь итоговой сверки.":"Пакет уже входит в текущую загрузку":State switch
    {
        "checking"=>"Идёт проверка. Статус и параметры появятся после сверки файлов.",
        "included"=>"Встроен в приложение. Скачивать не нужно.",
        "saved"=>"Проверен на компьютере. Открыть параметры.",
        "error" when TransferCause is {} why=>why.Title+". "+(offline?"Открыть сведения.":"Повторить загрузку и проверку."),
        "error"=>offline?"Копия не прошла проверку. Открыть сведения.":"Пакет недоступен. Повторить загрузку и проверку.",
        _ when offline=>"Пакет не сохранён. Открыть сведения.",
        _=>"Скачать только "+Caption+" на компьютер"
    };
    public string FavoriteAction=>(Favorite?"Убрать из избранного · ":"В избранное · ")+Name+" · все версии";
    public bool Favorite
    {
        get;
        set
        {
            if(!Store(ref field,value))return;
            Changed(nameof(FavoriteAction));Changed(nameof(Description));
        }
    }
    public bool Marked {get;set=>Store(ref field,value);}
    public bool RemoveMarked {get;set=>Store(ref field,value&&CanRemove);}
    public int Priority {get;private set;}=5;
    string onLine="",rankSlot="kOne";
    bool showingLines;
    public bool OtherLine {get;private set=>Store(ref field,value);}
    public bool Current {get;private set=>Store(ref field,value);}
    bool multipleOrigins;
    internal bool AmbiguousCurrent {get;private set=>Store(ref field,value);}
    public bool Recommended {get;private set=>Store(ref field,value);}
    public bool InPlan {get;private set=>Store(ref field,value);}
    void TransferChanged()
    {
        if(!CanRemove)RemoveMarked=false;
        Changed(nameof(Badge));Changed(nameof(ToolTipText));Changed(nameof(CanMark));Changed(nameof(CanRemove));Changed(nameof(Description));
    }
    public bool Busy {get;set{if(Store(ref field,value))TransferChanged();}}
    public bool Queued {get;set{if(Store(ref field,value))TransferChanged();}}
    public bool ReadBack {get;set{if(Store(ref field,value))TransferChanged();}}
    public string Explanation {get;private set=>Store(ref field,value);}="";
    public string Index {get;private set;}
    public string FavoriteKey=>Name;
    public string Sortable {get;}
    public string Country=>Region.Name;
    public string Marker=>AmbiguousCurrent?"Уточнить":InPlan?"В плане":showingLines&&onLine.Length>0?onLine:Recommended?"Выбор":"";
    public string Description=>$"{Caption}, {Region.Name}, {Badge}"+
        (AmbiguousCurrent?", название и версия совпадают у нескольких файлов":Current?", активен на выбранной SIM":OtherLine?", активен на другой SIM":"")+
        (InPlan?", в плане":"")+(Recommended?", рекомендован":"")+(Favorite?", в избранном":"")+(OriginNote==""?"":"\n"+OriginNote);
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
    // Search may only reveal the server shown by a current file or a live preview.
    static string VisibleServer(PackageData data)=>
        (data.State is "saved" or "included"||data.State=="cloud"&&data.PreviewFacts)
            ?data.Features.GetValueOrDefault(Handbook.Server,""):"";
    static string SearchIndex(PackageData data,Location location)=>Normalize(string.Join(' ',data.Name,data.Version,location.Code,
           location.Name,location.Also,aliases.GetValueOrDefault(data.Name,""),location.International?"global worldwide международный":"",
           ServerIndex(VisibleServer(data))));
    public static string ServerIndex(string value)=>Handbook.HasServer(value)?"сервер "+value:"";
    public static string Normalize(string s)
    {
        if(s.Length==0)return string.Empty;
        // Keep the original invariant Unicode casing semantics. Typical
        // names fit on the stack, pasted input must never grow the stack.
        Span<char> buffer=s.Length<=256?stackalloc char[s.Length]:new char[s.Length];
        int length=s.AsSpan().ToLowerInvariant(buffer);
        if(length<0){buffer=s.ToLowerInvariant().ToCharArray();length=buffer.Length;}
        int count=0;
        foreach(char c in buffer[..length])if(char.IsLetterOrDigit(c))buffer[count++]=c=='ё'?'е':c;
        return count==s.Length&&buffer.SequenceEqual(s.AsSpan())?s:new string(buffer[..count]);
    }
    public ProfileRow(PackageData data,bool offline=false):this(data,offline,null){}
    internal ProfileRow(PackageData data,bool offline,Dictionary<string,string>? orderKeys)
    {
        this.offline=offline;
        Data=data;
        Region=Location.Lookup(data);
        Index=SearchIndex(data,Region);
        if(orderKeys!=null&&orderKeys.TryGetValue(data.Version,out var key))Sortable=key;
        else
        {
            Sortable=VersionKey(data.Version);
            orderKeys?.Add(data.Version,Sortable);
        }
    }
    public bool Replace(PackageData d,bool merge=false)
    {
        if(d.Key!=Key || d.Name!=Name || d.Version!=Version)throw new InvalidOperationException("Пакет изменился.");
        if(TransferCause!=null){TransferCause=null;Changed(nameof(ToolTipText));}
        bool stateChanged=State!=d.State;
        bool regionChanged=Data.GlobalFlag!=d.GlobalFlag;
        bool serverChanged=VisibleServer(Data)!=VisibleServer(d);
        bool changed=stateChanged||regionChanged||serverChanged||Data.Original!=d.Original||Data.PreviewFacts!=d.PreviewFacts||
            !Data.SameDetails(d)||!PackageData.EqualMap(Data.Features,d.Features);
        // Cache replies replace file facts, including an absent GlobalMVNO.
        // Recommendations and eligibility are specific to this SIM view.
        Data=merge?Data with{State=d.State,Original=d.Original,PreviewFacts=d.PreviewFacts,GlobalFlag=d.GlobalFlag,
            FileNotes=changed?null:Data.FileNotes,
            Features=d.Features,DeviceEvidence=d.DeviceEvidence,VoiceModes=d.VoiceModes,
            FieldBasis=d.FieldBasis,SystemBasis=d.SystemBasis,
            AirplaneCalls=d.AirplaneCalls,BeelineIncomingRisk=d.BeelineIncomingRisk}:d;
        if(stateChanged)TotalsStamp?.Invalidate();
        if(!CanRemove)RemoveMarked=false;
        if(changed)
        {
            if(regionChanged)Region=Location.Lookup(Data);
            if(regionChanged||serverChanged)Index=SearchIndex(Data,Region);
            Changed(string.Empty);
        }
        return changed;
    }
    bool MatchesActive(SimLine? sim)=>
        sim is not null && sim.Profile==Name && sim.Version==Version &&
        !ConfirmationCheck.General(Name) && ConfirmationCheck.ValidPackageLabel(Name+" "+Version);

    public bool Rank(CatalogData feed,bool? ambiguous=null)
    {
        if(ambiguous.HasValue)multipleOrigins=ambiguous.Value;
        var before=Priority;
        var old=onLine;
        string? active=null;
        foreach(var (id,line) in feed.Lines)
        {
            if(multipleOrigins||!MatchesActive(line))continue;
            if(active!=null){active="Обе SIM";break;}
            active=Ui.Slot(id);
        }
        onLine=active??"";
        Priority=Data.SuggestedFor(rankSlot,feed.Lines.GetValueOrDefault(rankSlot))?0:onLine==Ui.Slot(rankSlot)||onLine=="Обе SIM"?1:onLine!=""?2:3;
        if(old!=onLine)Changed(nameof(Marker));
        return before!=Priority;
    }
    public void ForSlot(string slot,SimLine? sim,string? planned,bool favorite)
    {
        string previous=Marker;
        var old=(Current,OtherLine,InPlan,Recommended,AmbiguousCurrent);
        bool matches=MatchesActive(sim);
        AmbiguousCurrent=matches&&multipleOrigins;
        Current=matches&&!multipleOrigins;
        showingLines=sim!=null;
        OtherLine=showingLines&&!Current&&onLine!="";
        InPlan=planned==Key;
        Recommended=!AmbiguousCurrent&&Data.SuggestedFor(slot,sim);
        rankSlot=slot;
        Priority=Recommended?0:Current?1:onLine!=""?2:3;
        // Most rows have no note. A params char[] for each row and each
        // SIM switch generated more allocations than the actual changes.
        string note=showingLines?Data.Notes.GetValueOrDefault(slot,""):"";
        if(showingLines&&Available&&Data.FileNotes?.GetValueOrDefault(slot) is {Length:>0} details)
            note=note.Length==0?details:note+" · "+details;
        var text=note.AsSpan().TrimStart("★ ");
        if(!text.SequenceEqual(Explanation))
            Explanation=text.Length==note.Length?note:text.ToString();
        Favorite=favorite;
        if(previous!=Marker)Changed(nameof(Marker));
        if(old!=(Current,OtherLine,InPlan,Recommended,AmbiguousCurrent))Changed(nameof(Description));
    }
}
public enum ProfileFilter { All, Suggested, Saved, Starred, Global, Pending, Included, Problems, Cached, Remote, Marked }
public enum OrderByProfile { Name, Region, Version, Status, Smart }
internal sealed class CatalogTotalsStamp
{
    int counted=-1;
    (int Saved,int Included,int Cloud,int Errors,int Portable) counts;
    internal void Invalidate()=>counted=-1;
#if QA
    internal int Scans {get;private set;}
#endif
    internal (int Saved,int Included,int Cloud,int Errors,int Portable) Read(List<ProfileRow> rows)
    {
        if(counted==rows.Count)return counts;
#if QA
        Scans++;
#endif
        counts=default;
        foreach(var row in rows)
        {
            // The preview has no cache states yet. Origin is known from the first frame.
            if(row.Data.Source=="app")counts.Portable++;
            switch(row.State)
            {
                case "saved":counts.Saved++;break;
                case "included":counts.Included++;break;
                case "cloud":counts.Cloud++;break;
                case "error":counts.Errors++;break;
            }
        }
        counted=rows.Count;
        return counts;
    }
}

public sealed class CatalogModel
{
    readonly List<ProfileRow> rows=[];
    readonly Dictionary<string,ProfileRow> byKey=[];
    readonly HashSet<string> favorites;
    private CatalogSearch tokens=new("");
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
    // Marked was read on this UI thread. The live view may differ from
    // the filter expression during a batch, so count actual membership.
    internal int HiddenMarks(IReadOnlyList<ProfileRow> marked)
    {
        if(marked.Count==0||View.Count==rows.Count)return 0;
        if(marked.Count<=32)return OutsideView(marked);
        int outside=marked.Count;
        foreach(ProfileRow row in View)if(row.Marked&&row.CanMark)outside--;
        return outside;
    }
    internal int OutsideView(IReadOnlyList<ProfileRow> chosen)
    {
        if(chosen.Count==0||View.Count==0)return chosen.Count;
        if(View.Count==rows.Count)return chosen.Count(r=>Row(r.Key)!=r);
        if(chosen.Count<=32)
        {
            int missing=0;
            for(int i=0;i<chosen.Count;i++)if(!View.Contains(chosen[i]))missing++;
            return missing;
        }
        // Arbitrary selections (wizard, queue or review), not necessarily
        // all the marked rows. Never infer visibility from the key alone.
        var visible=new HashSet<ProfileRow>(View.Count);
        foreach(ProfileRow row in View)visible.Add(row);
        return chosen.Count(r=>!visible.Contains(r));
    }
    public List<ProfileRow> RemovalSelection=>Filter==ProfileFilter.Cached
        ?View.Cast<ProfileRow>().Where(r=>r.RemoveMarked&&r.CanRemove).ToList():[];
    readonly CatalogTotalsStamp totals=new();
#if QA
    internal int TotalScans=>totals.Scans;
#endif
    public int Included=>totals.Read(rows).Included;
    public int Available=>Saved+Included;
    public int Saved=>totals.Read(rows).Saved;
    public int Cloud=>totals.Read(rows).Cloud;
    public int Errors=>totals.Read(rows).Errors;
    public int Total=>rows.Count;
    // Total and Rows are the complete inventory used by recovery and cache validation.
    // ScopeTotal includes only one source, before applying search and state filters.
    internal int Portable=>totals.Read(rows).Portable;
    internal bool InKit=>Filter==ProfileFilter.Included;
    public int Dynamic=>rows.Count-Portable;
    internal int ScopeTotal=>InKit?Portable:Dynamic;

    bool offline;
    internal void SetOffline(bool value)
    {
        if(offline==value)return;
        offline=value;
        foreach(var row in rows)row.SetOffline(value);
    }
    public CatalogModel(HashSet<string> favorites,bool smart=false,bool offline=false)
    {
        this.offline=offline;
        this.favorites=favorites;
        Sort=smart?OrderByProfile.Smart:OrderByProfile.Name;
        View=new ListCollectionView(rows){Filter=Match,CustomSort=new ProfileOrder(Sort,false)};
    }

    bool Match(object o)
    {
        // The firmware view must never acquire a row just because a package with
        // a matching name is shipped with the app, even while the cache is being read.
        if(o is not ProfileRow r||r.Data.Source!=(InKit?"app":"apple"))return false;
        bool keep=Filter switch{
            ProfileFilter.Suggested=>r.Recommended,ProfileFilter.Saved=>r.Available,
            ProfileFilter.Starred=>r.Favorite,ProfileFilter.Global=>r.Region.International,
            ProfileFilter.Marked=>r.Marked&&r.CanFetch,ProfileFilter.Pending=>r.Missing,ProfileFilter.Cached=>r.State=="saved",ProfileFilter.Remote=>r.State=="cloud",ProfileFilter.Included=>true,ProfileFilter.Problems=>r.State=="error",_=>true};
        return keep&&tokens.Match(r);
    }
    void KeepVisibleRemoval(ProfileRow row)
    {
        // A recheck can change the matching region or service while the
        // text remains unchanged. Hidden deletion choices never reappear.
        if(row.RemoveMarked&&(Filter!=ProfileFilter.Cached||!Match(row)))row.RemoveMarked=false;
    }
    public bool Query(string text,ProfileFilter filter)
    {
        if(Search==text && filter==Filter)return false;
        Search=text;
        Filter=filter;
        tokens=new(text);
        View.Refresh();
        // Never carry destructive picks into a different list or a hidden search result.
        foreach(var row in rows)KeepVisibleRemoval(row);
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
        for(int i=0;i<rows.Count;i++)
            if(!rows[i].Data.SameEntry(next.Rows[i]))return false;
        return true;
    }
    // Validate the entire batch before touching Target, row objects, marks
    // or the active CollectionView. A bad last row must not leave a hybrid.
    void ValidateRows(PackageData[] source,bool reuse)
    {
        if(source==null)throw new InvalidDataException("Пустой ответ каталога.");
        // A matching prefix already has unique keys by construction. Check
        // every field as usual but build a temporary set only on the first
        // change of order or membership. Include the whole prefix in it.
        HashSet<string>? keys=null;
        for(int i=0;i<source.Length;i++)
        {
            var d=source[i];
            if(d?.ValidEntry()!=true)
                throw new InvalidDataException("Неполные сведения о профиле. Обновите каталог.");
            ProfileRow? old=null;
            if(keys==null&&reuse&&i<rows.Count&&d.Key==rows[i].Key)old=rows[i];
            else
            {
                if(source.Length>1)
                {
                    if(keys==null)
                    {
                        keys=new(source.Length,StringComparer.Ordinal);
                        for(int j=0;j<i;j++)keys.Add(source[j].Key);
                    }
                    if(!keys.Add(d.Key))throw new InvalidDataException("Профили дублируются в каталоге.");
                }
                if(reuse)byKey.TryGetValue(d.Key,out old);
            }
            if(old!=null&&
               (old.Name!=d.Name||old.Version!=d.Version||old.Data.Source!=d.Source))
                throw new InvalidDataException("Состав профиля изменился. Обновите каталог.");
        }
    }
    internal void Validate(CatalogData feed)
    {
        if(feed.Lines==null||feed.Lines.ContainsValue(null!)||feed.Excluded==null)
            throw new InvalidDataException("Неполные данные о линиях. Обновите устройство.");
        ValidateRows(feed.ForDownloads().Rows,Target?.Same(feed.Target)==true);
    }
    // Phone views may be filtered by compatibility. A finished disk or online
    // inventory must account for each remotely sourced row exactly once.
    internal static void ValidateInventory(CatalogData feed,bool filtered=false)
    {
        if(feed.DownloadOnly is not {Length:0})
        {
            var combined=feed.ForDownloads();
            if(!filtered||feed.DownloadOnly==null||ReferenceEquals(feed,combined))
                throw new InvalidDataException("Дополнения к каталогу не совпали с данными устройства.");
            feed=combined;
            filtered=false;
        }
        if(!feed.Ready&&feed.Summary==null&&(feed.Rows.Length==0||
            filtered&&feed.Rows.All(x=>x.State=="included")))return;
        int cached=0,missing=0,errors=0;
        foreach(var row in feed.Rows)
        {
            switch(row.State)
            {
                case "included":continue;
                case "saved":cached++;break;
                case "cloud":missing++;break;
                case "error":errors++;break;
                default:throw new InvalidDataException("Проверка каталога не завершена. Повторите её.");
            }
        }
        int total=cached+missing+errors;
        // A phone view can omit incompatible rows, never invent a
        // locally checked row or a pending one. Avoid 32-bit wraparound.
        // A complete tablet catalog can have no installable rows for a
        // specific board. Never accept this exception in a file inventory
        // or with any active write permission.
        bool blocked=feed.Restriction is "tablet-compatibility" or "tablet-return";
        bool passive=filtered&&feed.Target?.Tablet==true&&feed.Handle==""&&feed.Context==""&&
            !string.IsNullOrWhiteSpace(feed.Warning)&&feed.Lines.Values.All(line=>!line.Usable);
        bool none=feed.Restriction=="tablet-compatibility";
        if(!feed.Ready||feed.Summary is not {Total:>0} stats||
           (total==0)!=none||none&&feed.Rows.Length!=0||blocked&&!passive||
           (long)stats.Cached+stats.Missing+stats.Errors!=stats.Total||
           cached>stats.Cached||missing>stats.Missing||errors>stats.Errors||
           !filtered&&total!=stats.Total)
            throw new InvalidDataException("Список профилей и счётчики не совпали. Обновите каталог.");
    }
    public bool Update(CatalogData feed)
    {
        Validate(feed);
        bool same=Target!=null&&Target.Same(feed.Target);
        if(!same&&Target!=null&&InKit)
        {
            Filter=ProfileFilter.All;
            Search="";
            tokens=new("");
        }
        Target=feed.Target;
        var source=feed.Rows;
        // HasSameRows compares wire order. Reconcile a permutation once, so
        // subsequent identical reads do not invalidate wizard actions forever.
        bool changed=rows.Count!=source.Length;
        if(same&&!changed)
            for(int i=0;i<source.Length;i++)
                if(rows[i].Key!=source[i].Key){changed=true;break;}
        bool refresh=false;
        if(!same||changed)
        {
            var old=same?new Dictionary<string,ProfileRow>(byKey):[];
            totals.Invalidate();
            rows.Clear();byKey.Clear();
            // A device reports a name/version but no local source or row key.
            // Keys cannot change identity in-place. Rebuild only on inventory changes.
            var seen=new HashSet<(string,string)>(source.Length);
            // This information is scoped to the entire inventory, not the
            // active filter. Build it only when membership or order changes.
            var paired=source.Where(x=>x.Source=="app").Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);
            if(paired.Count>0)paired.IntersectWith(source.Where(x=>x.Source=="apple").Select(x=>x.Name));
            var duplicates=new HashSet<(string,string)>();
            // Most rows in a firmware share one version. This index lives
            // only while building the current table, never across sessions.
            Dictionary<string,string> orderKeys=new(StringComparer.Ordinal);
            foreach(var item in source)
                if(!seen.Add((item.Name,item.Version)))duplicates.Add((item.Name,item.Version));
            foreach(var data in source)
            {
                if(!old.TryGetValue(data.Key,out var row))
                    row=new ProfileRow(data,offline,orderKeys){TotalsStamp=totals,Family=Target};
                else
                {
                    row.Replace(data);
                    orderKeys.TryAdd(data.Version,row.Sortable);
                }
                if(!row.CanFetch)row.Marked=false;
                KeepVisibleRemoval(row);
                row.ShowOrigins(paired.Contains(data.Name)
                    ?(data.Source=="app"?"Комплект CarrierPrism · ":"Каталог Apple · ")+data.Version:"");
                row.Rank(feed,duplicates.Contains((data.Name,data.Version)));
                row.Favorite=favorites.Contains(row.Name);
                byKey.Add(data.Key,row);
                rows.Add(row);
            }
            View.Refresh();
        }
        else
        {
            for(int i=0;i<source.Length;i++)
            {
                var d=source[i];
                var row=rows[i];
                bool eligible=Match(row);
                string country=row.Country;
                bool updated=row.Replace(d);
                if(row.Rank(feed)&&Sort==OrderByProfile.Smart)refresh=true;
                if(!row.CanFetch)row.Marked=false;
                KeepVisibleRemoval(row);
                if(updated && (eligible!=Match(row)||Sort==OrderByProfile.Status||country!=row.Country && Sort==OrderByProfile.Region))refresh=true;
            }
            if(refresh)View.Refresh();
        }
        return same;
    }
    internal void ValidatePatch(PackageData[] items)=>ValidateRows(items,true);
    public void Apply(PackageData[] items)
    {
        ValidatePatch(items);
        bool refresh=false;
        foreach(var item in items)
        {
            if(!byKey.TryGetValue(item.Key,out var row))continue;
            bool matched=Match(row);
            string country=row.Country;
            if(row.Replace(item,true)&&(matched!=Match(row)||Sort==OrderByProfile.Status||country!=row.Country&&Sort==OrderByProfile.Region))
                refresh=true;
            if(!row.CanFetch)row.Marked=false;
            KeepVisibleRemoval(row);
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
        foreach(ProfileRow r in View)
        {
            if(Filter==ProfileFilter.Cached)r.RemoveMarked=value;
            else if(r.CanMark||!value)r.Marked=value;
        }
    }
    public void ClearRemoval(){foreach(var r in rows)r.RemoveMarked=false;}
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
