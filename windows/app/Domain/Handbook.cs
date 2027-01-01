using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace CarrierSelector;

// The guide is read-only. An example never carries a session, a package key or a write action.
internal sealed record GuideLink(string Label,string Url)
{
    // Group only destinations which passed the existing allowlist.
    public string Category=>new Uri(Url).Host switch
    {
        "support.apple.com" or "www.apple.com"=>"Apple",
        "github.com"=>"Исходный проект",
        "4pda.to"=>"Отзывы на 4PDA",
        "msk.t2.ru" or "5g.t2.ru" or "www.company.rt.ru" or "blog.rt.ru" or "t.me" or
        "support.mts.ru" or "moskva.mts.ru" or "www.tbank.ru" or "www.yota.ru" or
        "volte.yota.ru" or "sbermobile.ru" or "gpbmobile.ru" or "lipetsk.beeline.ru" or
        "assistance.orange.fr" or "blog.meo.pt" or "ee.co.uk" or
        "institucional.meo.pt" or "iphone.three.com.hk" or "norlys.dk" or
        "support.mobicom.mn" or "www.a1.si" or "www.att.com" or
        "www.epic.com.cy" or "www.jio.com" or "www.ncell.com.np" or
        "www.one.hu" or "www.softbank.jp" or "www.spark.co.nz" or
        "www.sunrise.ch" or "www.telekom.de" or "www.telenor.no" or
        "www.telstra.com.au" or "www.vini.pf" or "www.vodafone.de" or
        "esim.holafly.com" or "esim.redteago.com" or "help.esim-go.com" or
        "help.flexiroam.com" or "help.roamless.com" or "help.simly.io" or
        "help.yesim.app" or "new.tele2.kz" or "support.alosim.com" or
        "support.gigsky.com" or "tele2.kz" or "travel.vodafone.com" or
        "www.bell.ca" or "www.bnesim.com" or "www.nomadesim.com" or
        "www.o2.co.uk" or "www.o2online.de" or "www.orange.pl" or
        "www.play.pl" or "www.rogers.com" or "www.telus.com" or
        "www.vodafone.co.uk" or
        "only.yt" or "ri.oi.com.br" or "shop.megafon.ru" or
        "www.btcbahamas.com" or "www.cyta.com.cy" or "www.docomopacific.com" or
        "www.libertypr.com" or "www.mtn.ng" or
        "moskva.beeline.ru"=>"Операторы",
        _=>"Дополнительные материалы"
    };
    public bool Allowed=>Uri.TryCreate(Url,UriKind.Absolute,out var link)&&link.Scheme==Uri.UriSchemeHttps&&
        link.IsDefaultPort&&link.UserInfo==""&&(link.Host is "github.com" or "support.apple.com"
        or "support.mts.ru" or "moskva.mts.ru" or "www.tbank.ru" or "www.yota.ru" or "sbermobile.ru" or "gpbmobile.ru"
        or "www.company.rt.ru" or "lipetsk.beeline.ru"||
        Url is "https://msk.t2.ru/help/article/vowifi-technology" or "https://msk.t2.ru/help/article/ios-setup"
        or "https://msk.t2.ru/journal/article/conference-call"
        or "https://msk.t2.ru/help/article/more-about-volte-technology"
        or "https://msk.t2.ru/help/article/iphone14-tethering-setup"
        or "https://msk.t2.ru/help/article/transfer-conditions"
        or "https://msk.t2.ru/help/article/transfer-with-your-number"
        or "https://assistance.orange.fr/article/appels-wi-fi-appeler-grace-au-reseau-wifi_729530"
        or "https://blog.meo.pt/chamadas-por-wi-fi/"
        or "https://ee.co.uk/help/mobile/manage-use/using-phone-features/use-wifi-calling"
        or "https://institucional.meo.pt/media/comunicados/2024/janeiro/meo-5g-gratis-e-para-sempre"
        or "https://iphone.three.com.hk/website/iphone3wificall/index-en.html"
        or "https://moskva.beeline.ru/customers/products/refarming/"
        or "https://moskva.beeline.ru/customers/products/vowifi/"
        or "https://moskva.mts.ru/about/media-centr/soobshheniya-kompanii/novosti-mts-v-rossii-i-mire/2026-06-08/mts-pereklyuchit-v-lte-bolee-90-ploshhadok-3g-v-2026-godu"
        or "https://msk.t2.ru/help/article/for-new-subscribers-tele2"
        or "https://msk.t2.ru/journal/article/voice-mail"
        or "https://norlys.dk/erhverv/hjaelp/telefoni-old/funktioner/wifi-opkald/"
        or "https://norlys.dk/kundeservice/mobil/mms-problemer/"
        or "https://pressrelease.by/2026/03/27/mts-zvonki-v-seti-4g-vyrosli-v-1-5-raza/"
        or "https://support.mobicom.mn/120687/gar-utasnii-suljeenii-tohirgoo-hiih-zaavar"
        or "https://support.mobicom.mn/mon/gar-utas-tohirgoo/internet-tohirgoo-hiih-zaavar-android"
        or "https://support.mobicom.mn/mon/volte/volte"
        or "https://www.a1.si/volte-vowifi"
        or "https://www.att.com/device-support/article/wireless/000097173/apple/"
        or "https://www.epic.com.cy/en/news/~A14xdAQc/network-upgrade-gradual-phaseminusout-of-3g-from-february-2026"
        or "https://www.epic.com.cy/en/page/Bk7E0p8ee/voicemail"
        or "https://www.jio.com/help/faq/mobile/international-services/postpaid-ir-wi-fi-calling/what-services-are-currently-available-on-wi-fi-calling-while-roaming-internationally/"
        or "https://www.kv.by/news/1068894-life-rasshiril-set-4g-po-vsey-strane"
        or "https://www.kv.by/news/1072041-teper-zvonki-zvuchat-luchshe-a1-zapustil-tehnologiyu-evs-po-vsey-belarusi"
        or "https://www.ncell.com.np/en/individual/offers/vowifi"
        or "https://www.one.hu/szolgaltatasok/hasznos/vowifi"
        or "https://www.softbank.jp/en/sbnews/entry/20240415_01"
        or "https://www.spark.co.nz/help/mobile/understand/wifi-calling/"
        or "https://www.spark.co.nz/help/vowifi-calling/"
        or "https://www.sunrise.ch/en/mobile/wifi-calling"
        or "https://www.telekom.de/hilfe/wlan-call"
        or "https://www.telenor.no/dekning/innendorsdekning/wifi-tale/"
        or "https://www.telstra.com.au/support/mobiles-devices/telstra-wifi-calling"
        or "https://www.vini.pf/assistance/mobile/parametrage-mobile"
        or "https://www.vodafone.de/hilfe/wifi-calling.html"
        or "https://esim.holafly.com/faq/connection-or-qr-issues/imessage-not-working/"
        or "https://esim.holafly.com/faq/how-to-use-an-esim/why-am-i-receiving-sms-on-esim/"
        or "https://esim.redteago.com/esim-call-text"
        or "https://help.esim-go.com/hc/en-gb/articles/53597502538769-eSIM-capabilities-what-your-customers-eSIMs-can-and-can-t-do"
        or "https://help.flexiroam.com/hc/en-us/articles/31245844453401-Does-the-eSIM-have-a-mobile-number"
        or "https://help.roamless.com/en/articles/10757152-the-roamless-esim"
        or "https://help.simly.io/en/articles/9814003-can-i-make-and-receive-phone-calls-and-sms-with-my-esim"
        or "https://help.simly.io/en/articles/9823958-how-to-enable-personal-hotspot"
        or "https://help.simly.io/en/articles/9832749-why-is-my-esim-not-working-on-ios"
        or "https://help.yesim.app/es/can-i-make-phone-calls-or-send-sms-messages-with-yesim-esim/"
        or "https://new.tele2.kz/new/news/sms-wifi"
        or "https://support.alosim.com/hc/en-us/articles/24040285482893-How-do-I-call-and-text-with-an-eSIM"
        or "https://support.gigsky.com/en/articles/16411762-can-i-make-phone-calls-using-gigsky"
        or "https://tele2.kz/new/vowifi"
        or "https://travel.vodafone.com/our-destinations/uk"
        or "https://www.bell.ca/Mobility/Wi-Fi-Calling"
        or "https://www.bnesim.com/app/"
        or "https://www.nomadesim.com/help-center/en/articles/9886329-do-nomad-esims-come-with-a-phone-number"
        or "https://www.nomadesim.com/help-center/en/articles/9886346-enable-imessage-facetime-with-nomad-esim"
        or "https://www.o2.co.uk/help/international-and-network/wifi/wifi-calling"
        or "https://www.o2online.de/service/wlan-telefonie/"
        or "https://www.orange.pl/omnibook/wi-fi-calling-w-orange"
        or "https://www.play.pl/uslugi/wifi-calling-volte"
        or "https://www.rogers.com/support/mobility/wifi-calling-everything-you-need-to-know"
        or "https://www.telus.com/en/support/article/wifi-calling-explained"
        or "https://www.vodafone.co.uk/mobile/visual-voicemail"
        or "https://apps.apple.com/by/app/life-registration/id1505487510"
        or "https://moskva.beeline.ru/customers/support/sim-i-nomer/prozedury/kak-perenesti-esim-na-noviy-smartfon/"
        or "https://msk.t2.ru/help/article/how-to-transfer-esim-to-another-phone"
        or "https://only.yt/contact-nous/"
        or "https://only.yt/notre-reseau/"
        or "https://ri.oi.com.br/sobre-a-oi/historico/"
        or "https://sbermobile.ru/faq/esim/kak-pereustanovit-esim-na-drugoe-ustrojstvo.html"
        or "https://shop.megafon.ru/connect/esim"
        or "https://support.mts.ru/mts_mobilnaya_svyaz/esim/kak-perenesti-esim-v-novii-telefon"
        or "https://urcabahamas.bs/sectors/electronic-communications/5g/"
        or "https://www.btcbahamas.com/btc-optimizes-its-mobile-network"
        or "https://www.btcbahamas.com/esim"
        or "https://www.cyta.com.cy/faq-mobile-internet/en"
        or "https://www.cyta.com.cy/faq-volte/en"
        or "https://www.cyta.com.cy/faq-wifi-calling/en"
        or "https://www.cyta.com.cy/ios-settings/en"
        or "https://www.docomopacific.com/support/tutorials/apn-settings/"
        or "https://www.libertypr.com/es/postpaid/terminos-condiciones"
        or "https://www.llv.li/en/national-administration/office-for-communications/electronic-communication/mobile-communications"
        or "https://www.mtn.ng/5g-ios/"
        or "https://www.mtn.ng/VOLTE/"
        or "https://www.mtn.ng/personal/internet-settings/"
        or "https://www.yota.ru/support/mobile/kak-perenesti-esim-na-drugoe-ustroystvo-ili-udalit"
        or "https://5g.t2.ru/"
        or "https://www.apple.com/iphone/cellular/"
        or "https://volte.yota.ru/"
        or "https://moskva.beeline.ru/customers/products/mobile/5g/"
        or "https://moskva.beeline.ru/shop/review/kak-vklyuchit-rezhim-modema-na-iphone/"
        or "https://blog.rt.ru/b2c/kak-vklyuchit-rezhim-modema-na-iphone-i-nastroit-razdachu-interneta.htm"
        or "https://t.me/megafon_online/1159" or "https://t.me/megafon_online/2068"||
        link.Host=="4pda.to"&&System.Text.RegularExpressions.Regex.IsMatch(Url,
            @"\A"+System.Text.RegularExpressions.Regex.Escape("https://4pda.to/forum/index.php?showtopic=")+@"(?:1055886|1131653|1131658)&view=findpost&p=[1-9][0-9]{0,9}\z"));
}
internal sealed record GuideChoice(string Key,string Title,string Benefit,string Risk)
{
    public string Name=>Key.Split('@')[0];
    public string Label=>Key.Length==0?Title:Key.Replace('@',' ');
}
internal readonly record struct OperatorHit(string Detail,GuideChoice? Preview=null);
internal sealed record GuideOperator(string Id,string Name,string Country,string Native,string Apn,string Aliases,
    string Goal,string Base,GuideChoice[] Choices,string Report,string Check,string[] Refs,string Alert="",string VoicePolicy="",
    AccessPointAdvice? ManualApn=null)
{
    public string Caption=>Id=="other"?Name:Name+" · "+Country;
    internal string NativeSummary(GuideSet set,GuideFile? native)=>
        Native.Length==0||GuideScope.Resolve(set.Target,native).Reviewed()?Base:
        native is {Values.Length:>0}?SetupFacts.Voice(native):"Параметры штатного пакета для этой сборки нужно уточнить.";
    // Phone recommendations, anecdotes and APN values must not produce
    // operator matches on an iPad. Its package index is searched separately.
    public string TabletSearch(GuideSet set)=>ProfileRow.Normalize(string.Join(" ",Name,Aliases,Country,
        Native.Length>0&&set.Find(Native)!=null?Native:"",
        Id=="t2"||TabletApnPair.Read(set.Target,Native)!=null?"APN":""));
    // Both keys are references to immutable views, never a firmware label.
    // Index only the guide text, never the user's queries or SIM context.
    readonly record struct SearchField(string Text,OperatorHit Hit);
    sealed class FieldsFor(GuideSet data)
    {
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<GuideOperator,SearchField[]> lines=new();
        SearchField[] Build(GuideOperator op)=>op.SearchFields(data).ToArray();
        public SearchField[] Read(GuideOperator op)=>lines.TryGetValue(op,out var hit)?hit:lines.GetValue(op,Build);
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GuideSet,FieldsFor> search=new();
    public OperatorHit? Find(GuideSet set,ProfileSearch words)
    {
        if(words.Length==0)return new OperatorHit("");
        foreach(var line in search.GetValue(set,static data=>new FieldsFor(data)).Read(this))
            if(words.Match(line.Text))return line.Hit;
        return null;
    }
    internal IEnumerable<GuideChoice> CatalogChoices(GuideSet set)=>
        Choices.Where(c=>c.Key.Length==0||set.Find(c.Key) is {Bundled:false});
    IEnumerable<SearchField> SearchFields(GuideSet set)
    {
        if(set.Target.Tablet){yield return new(TabletSearch(set),new(""));yield break;}
        // A query may combine an operator with a single recommendation or
        // observation. Never combine unrelated alternatives into one result.
        string Fields(params string[] values)=>string.Join(" ",values.Select(ProfileRow.Normalize));
        string identity=Fields(Name,Aliases,Country,Native,Apn);
        yield return new(identity,new(""));
        string core=identity+" "+Fields(Goal,NativeSummary(set,set.Find(Native)));
        yield return new(core,new("Штатные настройки"));
        var choices=CatalogChoices(set).ToArray();
        foreach(var c in choices)
            if(c.Key.Length>0)yield return new(identity+" "+Fields(c.Key),new(c.Label,c));
        foreach(var c in choices)
        {
            if(c.Key.Length>0)
            {
                var file=set.Find(c.Key);
                var scope=GuideScope.Resolve(set.Target,file,c.Key);
                if(!scope.Reviewed())
                {
                    // Search what is on screen for this version. Old notes
                    // must not match when the card shows only file data.
                    var observed=file!=null&&scope!=AdviceScope.Unread?SetupFacts.Voice(file):"";
                    yield return new(identity+" "+Fields(c.Key,file?.LongTitle??"",scope.Reason(),observed),new(c.Label,c));
                    continue;
                }
            }
            string key=identity+" "+Fields(c.Key,c.Title,c.Benefit);
            yield return new(key,new(c.Label,c));
            yield return new(key+" "+Fields(c.Risk),new(c.Label+" · Что учесть",c));
        }
        foreach(var (note,section) in new[]{(VoicePolicy,"Условия оператора"),(Alert,"Предупреждение"),
                                             (Report,"Что известно по отзывам"),(Check,"Что проверить на телефоне")})
            if(note.Length>0)yield return new(identity+" "+Fields(note),new(section));
    }
}
internal sealed record GuideNote(string Benefit,string Risk,string[] Refs);
internal sealed record FieldReference(string Platform,int[] Fields,string Name,string Source,string Hint,string Fact)
{
    public bool Highlight {get;init;}
    public bool Travel {get;init;}
    internal bool Applies(GuideFile f,bool tablet,int index)=>
        Platform==(tablet?"iPad":"iPhone")&&Fields.Contains(index)&&
        (Name==""||!f.Bundled&&(f.International!=true||Travel)&&Name==f.Name);
}
internal sealed record GuideManual(string Date,GuideOperator[] Entries,Dictionary<string,GuideNote> Notes,
    Dictionary<string,GuideLink> Sources,TabletFindings? TabletApn=null)
{
    public FieldReference[] FieldLinks {get;init;}=[];
    // Index the immutable guide once. Lookups run for every visible field and
    // every row of the offline export. An edited copy gets its own index.
    sealed class References(FieldReference[] rules)
    {
        public readonly Dictionary<(bool Tablet,string Profile,int Index),FieldReference> Items=Build(rules);
        static Dictionary<(bool,string,int),FieldReference> Build(FieldReference[] rules)
        {
            var result=new Dictionary<(bool,string,int),FieldReference>();
            foreach(var rule in rules)
            {
                if(rule?.Platform is not ("iPad" or "iPhone")||rule.Fields==null||rule.Name==null)continue;
                foreach(int i in rule.Fields)
                    if(i is >=0 and <31)result.TryAdd((rule.Platform=="iPad",rule.Name,i),rule);
            }
            return result;
        }
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FieldReference[],References> directory=new();
    FieldReference? Rule(GuideFile f,bool tablet,int i,string name)
    {
        if(i is <0 or >=31||FieldLinks is not {Length:>0})return null;
        var index=directory.GetValue(FieldLinks,static rules=>new References(rules));
        if(!index.Items.TryGetValue((tablet,name,i),out var rule)||!rule.Applies(f,tablet,i)||
            string.IsNullOrEmpty(rule.Source)||Sources.GetValueOrDefault(rule.Source) is not {Allowed:true})return null;
        return rule;
    }
    internal GuideLink? SourceFor(GuideFile f,bool tablet,int i)
    {
        var rule=OperatorReference(f,tablet,i)??Rule(f,tablet,i,"");
        return rule==null?null:Sources.GetValueOrDefault(rule.Source);
    }
    internal FieldReference? OperatorReference(GuideFile f,bool tablet,int i)=>
        !f.Bundled&&!string.IsNullOrEmpty(f.Name)&&
        Rule(f,tablet,i,f.Name) is {Fact.Length:>0,Hint.Length:>0} named?named:null;
    public GuideOperator? ById(string id)=>Entries.FirstOrDefault(e=>e.Id==id);
    internal AccessPointAdvice? Advice(string id)=>ById(id) is {ManualApn:{} tips} op&&tips.ValidFor(op,Sources)?tips:null;
    public GuideNote? NoteFor(string name,string version)=>Notes.GetValueOrDefault(name+"@"+version)??Notes.GetValueOrDefault(name);
    public GuideOperator? ByNative(string name)=>name==""?null:Entries.FirstOrDefault(e=>e.Native.Equals(name,StringComparison.OrdinalIgnoreCase));
}

internal sealed record GuideFile(string Name,string Version,bool Bundled,bool? International,string[] Values)
{
    public bool Preview { get; init; }
    internal static string PreviewNote(params GuideFile[] files)
    {
        var previews=files.Where(f=>f.Preview).Select(f=>ComparisonText.Cell(f.Caption)).Distinct().ToArray();
        return previews.Length==0?"":"Из проверенной прошивки Apple без сохранения пакета — "+string.Join(", ",previews)+".";
    }
    public DeviceEvidence? DeviceEvidence {get;init;}
    internal Firmware? CatalogFamily {get;init;}
    internal Firmware? ArchiveTarget {get;init;}
    internal string? FieldBasis {get;init;}
    internal string? SystemBasis {get;init;}
    internal OsObservations? Observed {get;init;}
    public VoiceMode[]? VoiceModes {get;init;}
    public bool? AirplaneCalls {get;init;}
    internal static string? AirplaneNote(bool? value,bool tablet)=>tablet?null:value switch
    {
        false=>"В авиарежиме профиль запрещает звонки по Wi-Fi. При включённой сотовой связи VoWiFi может работать.",
        true=>"В авиарежиме профиль разрешает звонки по Wi-Fi. Для звонка также нужна поддержка оператора.",
        _=>null
    };
    internal string ReleaseId=>Name+"@"+Version;
    internal const string KitSuffix="@kit";
    public string Id=>Bundled?ReleaseId+KitSuffix:ReleaseId;
    internal static string Selection(ProfileRow row)=>row.Name+"@"+row.Version+
        (row.Data.Source=="app"?KitSuffix:"");
    internal static string DescribeId(string key)=>
        key.EndsWith(KitSuffix,StringComparison.Ordinal)?
            key[..^KitSuffix.Length].Replace('@',' ')+" из комплекта":key.Replace('@',' ');
    public string Caption=>Name+" "+Version;
    public string LongTitle=>Caption+(Bundled?" · В комплекте":"");
    public override string ToString()=>LongTitle;
    public string SortKey=>string.Join(".",Version.Split('.').Select(elt=>elt.PadLeft(8,'0')));
    public string Field(string label)
    {
        int i=Array.IndexOf(Handbook.Examples.Fields,label);
        return i>=0&&i<Values.Length?Values[i]:"Нет данных";
    }
    public Location Region=>Location.ForName(Name,International);
    // Exact labels from this release only. A cellular name or status bar label
    // must not be used as evidence for a Wi-Fi calling indicator or service.
    internal (string Text,string Source) OperatorMark
    {
        get
        {
            if(Values.Length!=31||FileTrace.Read(this).Trace is not {} trace)return ("","");
            if(Handbook.BaseName(trace) is {Length:>0} name)return (name,"CarrierName");
            if(FieldContext.StatusLabel(trace) is {Length:>0} status)return (status,"StatusBarCarrierName");
            return ("","");
        }
    }
    // CFBundleIdentifier was checked for these five iPhone files. Never treat
    // it as the SIM's network name or use an iPad label from a similar file.
    internal string KnownIdentifier=>ArchiveTarget is {Tablet:false} os&&!Bundled&&
        (CatalogFamily==null||os.Same(CatalogFamily))&&Values.Length==31&&
        Name is ("ATT_Dish_MVNO_US" or "Dish_MVNO_US" or "BootstrapCAM_ATT_US" or
            "BootstrapCAM_Orange_France" or "BootstrapCAM_Telstra_au")&&OperatorMark.Text==""
        ?"com.apple."+Name:"";
    internal string OperatorCaption=>OperatorMark switch
    {
        (var n,"CarrierName")=>"Имя сети в файле «"+n+"»",
        (var n,"StatusBarCarrierName")=>"В строке состояния «"+n+"»",
        _=>""
    };
    public static GuideFile From(ProfileRow entry)=>new(entry.Name,entry.Version,entry.Data.Source=="app",entry.Data.GlobalFlag,
        entry.CanCompare&&entry.Data.Features.Count>0?
            Handbook.Examples.Fields.Select(k=>entry.Data.Features.GetValueOrDefault(k,"Нет данных")).ToArray():[])
        {
            Preview=entry.Preview,
            CatalogFamily=entry.Family,
            FieldBasis=entry.CanCompare?entry.Data.FieldBasis:null,
            SystemBasis=entry.CanCompare?entry.Data.SystemBasis??Handbook.SystemFor(entry.Family):null,
            Observed=entry.CanCompare?Handbook.ContextFor(entry.Family,entry.Data.SystemBasis??Handbook.SystemFor(entry.Family)):null,
            DeviceEvidence=entry.CanCompare?entry.Data.DeviceEvidence:null,
            VoiceModes=entry.CanCompare?entry.Data.VoiceModes:null,
            AirplaneCalls=entry.CanCompare?entry.Data.AirplaneCalls:null
        };
}
internal sealed record GuideSet(Firmware Target,string Title,GuideFile[] Files)
{
    [System.Text.Json.Serialization.JsonIgnore] public GuideMatch? Match {get;init;}
    // Keep the original snapshot and the identity of every file. The view is
    // scoped before resolving names, explicit versions, searches or comparisons.
    internal GuideSet ByOrigin(bool bundled)
    {
        if(Files.All(f=>f.Bundled==bundled))return this;
        return this with {Files=Files.Where(f=>f.Bundled==bundled).ToArray(),Match=bundled?null:Match};
    }
    // A selected row has a source. A documentation link can omit it.
    // Never open the first of two indistinguishable live rows.
    internal GuideFile? Selected(string id)=>Files.Where(x=>
        StringComparer.OrdinalIgnoreCase.Equals(x.Id,id)).Take(2).ToArray() is [var item]?item:null;
    // Test uniqueness before filtering unread rows. An empty twin and a
    // populated copy have the same display name, version and provenance.
    internal IEnumerable<GuideFile> Comparable()=>Files.GroupBy(f=>f.Id,StringComparer.OrdinalIgnoreCase)
        .Where(g=>g.Count()==1).Select(g=>g.First())
        .Where(f=>f.Values.Length==Handbook.Examples.Fields.Length);
    // An explicit version (notably Telia_dk 68.0) must never be silently replaced by the latest one.
    public GuideFile? Find(string key)
    {
        if(string.IsNullOrEmpty(key))return null;
        if(key.Contains('@'))
        {
            if(key.EndsWith(GuideFile.KitSuffix,StringComparison.OrdinalIgnoreCase))return Selected(key);
            return Files.Any(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Id,key))?
                Selected(key):Selected(key+GuideFile.KitSuffix);
        }
        var best=Files.Where(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Name,key)).OrderBy(x=>x.Bundled)
            .ThenByDescending(x=>x.SortKey,StringComparer.Ordinal).FirstOrDefault();
        return best==null?null:Selected(best.Id);
    }
}
internal sealed record CountryDefaults(Firmware Target,string Russia,string Belarus);
internal sealed record GuideSamples(string[] Fields,GuideSet[] Snapshots);
internal static partial class Handbook
{
    static T Read<T>(string name)
    {
        using var stream=typeof(Handbook).Assembly.GetManifestResourceStream("CarrierSelector."+name+".json")
            ??throw new InvalidDataException("Справочник недоступен.");
        return JsonSerializer.Deserialize<T>(stream,JsonFormat.Options)??throw new InvalidDataException("Не удалось прочитать справочник.");
    }
    static readonly Lazy<GuideManual> manual=new(()=>Read<GuideManual>("ProfileGuide"));
    static readonly Lazy<RadioVariant[]> radio=new(()=>RadioVariant.Checked(
        Read<RadioVariant[]>("RadioVariants"),Read<RadioVariant[]>("TabletVariants")));
    internal static IReadOnlyList<RadioVariant> Variants=>radio.Value;
    static readonly Lazy<CountryDefaults[]> country=new(()=>Read<CountryDefaults[]>("CountryDefaults"));
    internal static IReadOnlyList<CountryDefaults> Countries=>country.Value;
    static readonly Lazy<GuideSamples> samples=new(()=>
    {
        var original=Read<GuideSamples>("GuideExamples");
        var extra=typeof(Handbook).Assembly.GetManifestResourceNames()
            .Where(s=>s.StartsWith("CarrierSelector.Example.",StringComparison.Ordinal)&&s.EndsWith(".json",StringComparison.Ordinal))
            .OrderBy(s=>s,StringComparer.Ordinal).Select(s=>Read<GuideSet>(s["CarrierSelector.".Length..^5]));
        var result=original with {Snapshots=[..original.Snapshots,..extra]};
        var details=Read<GuideDetails>("GuideDetails");
        foreach(var set in result.Snapshots)
        {
            details.Attach(set);
            atlas.Value?.Attach(set,result.Fields);
        }
        try
        {
            var voice=Read<VoiceExamples>("VoiceExamples");
            foreach(var set in result.Snapshots)voice.Attach(set);
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException)
        {
            // The main examples remain usable without this optional fact.
        }
        return result;
    });
    public static GuideManual Manual=>manual.Value;
    public static GuideSamples Examples=>samples.Value;
    public static GuideSet? Exact(Firmware? target)=>target==null?null:Examples.Snapshots.FirstOrDefault(x=>x.Target.Same(target));
    public static readonly (string Title,int[] Index)[] Groups=
    [
        ("Проверка услуг оператором",[30]),
        ("Звонки и звук",[0,1,6,18,19]),
        ("Звонки по Wi-Fi",[2,3,4,5,16,17]),
        ("Сеть и меню устройства",[7,8,9,10,20,21,22]),
        ("Сообщения и USSD",[11,12,23,24,13,27]),
        ("Интернет и раздача",[14,15,25,26]),
        ("Голосовая почта",[28,29])
    ];
    // Keep the underlying 31 fields for offline verification. Only describe
    // cellular data features when the user is comparing iPadOS profiles.
    static readonly (string Title,int[] Index)[] DataGroups=
    [
        ("Проверка услуг оператором",[30]),
        ("Сеть и меню устройства",[7,8,9,10,20,22]),
        ("Интернет и раздача",[14,15])
    ];
    internal static (string Title,int[] Index)[] ForDevice(bool tablet)=>tablet?DataGroups:Groups;
    public const string Server="Сервер проверки услуг";
    public const string Absent="Не указан";
    public const string Hidden="Адрес скрыт";
    public static bool HasServer(string value)=>value==Hidden||value.Contains('.');
    public static string ServerNotice(string value)=>value switch
    {
        Absent=>"Профиль не задаёт адрес сервера проверки услуг. Устройство может использовать другие службы.",
        Hidden=>"Адрес сервера указан, но безопасно показать домен не удалось.",
        "" or "Нет данных"=>"Не удалось прочитать адрес для этой модели. Наличие сервера неизвестно.",
        _=>"Устройство может обращаться к этому серверу для проверки услуг. Домен в файле не доказывает отправку данных."
    };
    public static string Tip(string key)=>key switch
    {
        ProfileAttribute.Airplane=>"Отдельное правило для звонков по Wi-Fi в авиарежиме. Если значение не указано, по файлу нельзя предсказать результат. Приоритет Wi-Fi и переход на LTE проверяются отдельно.",
        string k when k.StartsWith("Режим EVS ",StringComparison.Ordinal)=>
            "Номер обозначает порядок записей в файле. "+VoiceMode.Limit+" "+VoiceMode.Redundancy,
        ProfileAttribute.Listed=>"Модель сопоставлена со списком устройств пакета. Наличие в списке не гарантирует работу услуг. Отсутствие модели и отсутствие самого списка — разные случаи.",
        ProfileAttribute.Scope=>"Профиль может содержать общие настройки и дополнения для отдельных аппаратных плат. Название модели на коробке не всегда определяет вариант платы.",
        ProfileAttribute.Conditions=>"В списке устройств найдены отдельные правила для SIM. Применимость к конкретному абоненту по этому признаку определить нельзя.",
        Server=>"Домен из CarrierEntitlements → ServerAddress. Это отдельная проверка услуг, независимо от APN. CarrierPrism к этому серверу не подключается. Отсутствие адреса не исключает других запросов.",
        "VoLTE по умолчанию"=>"Голос в LTE. Значение пакета не подтверждает регистрацию номера в сети IMS.",
        "Переключатель VoLTE"=>"Скрытый переключатель не означает, что голос в LTE отключён.",
        "VoWiFi без проверки услуги"=>"Параметр проверки со стороны iPhone. Сам оператор должен разрешить звонки по Wi-Fi.",
        "Приоритет звонков" or "Приоритет в роуминге"=>"IMS не означает принудительный Wi-Fi. Итоговый выбор зависит от профиля, iOS и условий сети. Домашнее правило и правило в роуминге читаются отдельно.",
        "Передача звонка между сетями"=>"Признак передачи вызова в настройках Wi-Fi. Это не проверка SRVCC, то есть перехода текущего звонка из LTE в 2G или 3G.",
        "EVS"=>"Кодек речи. SWB означает сверхширокую полосу. Для его использования нужны совместимые устройства и сеть на обоих концах вызова.",
        "Сервер конференций"=>"Если адрес строится по SIM, в него подставляются коды сети SIM. Фиксированный адрес может быть чужим. Фактическое объединение звонков нужно проверить.",
        "VoNR по умолчанию"=>"Голос по радиосети 5G. Необходима поддержка со стороны сети и iPhone.",
        "Выбор 5G в меню" or "5G Авто по умолчанию" or "5G по умолчанию"=>"Это параметр файла. Для подключения нужны доступный диапазон, покрытие, подходящая модель, тариф и разрешение оператора.",
        "SMS через IMS в Wi-Fi"=>"Приём SMS при отсутствии сотового сигнала проверяется отдельно от VoWiFi. SMS и iMessage используют разные механизмы.",
        "SMS через IMS в LTE" or "SMS через IMS в 5G"=>"Параметр передачи обычных SMS через IMS в указанном типе сети. Не является тестом доставки.",
        "Резервная отправка SMS через 2G/3G"=>"Разрешение на возврат к сети с коммутацией каналов для SMS при VoLTE. Требуется доступное покрытие.",
        "USSD через IMS"=>"Короткие запросы к оператору. Наличие параметра не подтверждает ответ сети.",
        "APN интернета" or "Режим модема" or "APN для MMS"=>"Точка доступа в файле. Возможность изменения на устройстве зависит от оператора. Используйте данные своей SIM.",
        "Номер активации iMessage"=>"Тип адресата служебной SMS. При повторной активации возможна плата по тарифу. Номер из профиля набирать не нужно.",
        "Кнопка голосовой почты"=>"Какой номер набирает кнопка. Он не подтверждает работу визуальной почты. Перед звонком проверьте у оператора стоимость вызова.",
        "Визуальная почта · настройки IMAP"=>"Параметры получения записей из почтового ящика. Чтобы проверить доставку, попросите оставить новое сообщение. Старые записи могут сохраниться после смены профиля.",
        "Имя при Wi-Fi-звонке" or "Подпись сети LTE"=>"Подпись в настройках пакета. Название на дисплее может зависеть от SIM и текущей сети.",
        _=>"Явный параметр в файле для выбранной модели. Если записи нет, сделать вывод о работе функции нельзя."
    };
}
