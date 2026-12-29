using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace CarrierSelector;

// Immutable, review-only data. A page is local to the guide and is never
// a recommendation, a download, a set of trusted hashes or a SIM plan.
internal sealed record ArchivedPage(string Product,string Hardware,string Version,string Build,string Proof,int[] Ids)
{
    internal Firmware Target=>new(Product,Hardware,Version,Build);
    internal bool Fits(PhoneModel model)=>Product==model.Product&&
        string.Equals(Hardware,model.Hardware,StringComparison.OrdinalIgnoreCase);
    internal IosChoice? Release=>BuiltInReleases.All.GetValueOrDefault(Product)?
        .FirstOrDefault(c=>c.Build==Build&&c.Version==Version);
    public override string ToString()=>Release?.Describe(Target.SystemName)??$"{Target.SystemName} {Version} ({Build})";
}

// Small integer pools keep repeated rows and evidence out of the executable.
// Validate a complete graph on a worker; materialise only one page in the UI.
internal sealed record ArchiveLibrary(int Schema,string Source,string[] Fields,string[] Inputs,
    int Distinct,int Samples,string[] Names,string[] Versions,string[][] Values,string[] Traces,
    DeviceEvidence[] Devices,VoiceMode[]?[] Voices,ServiceRecord?[] Services,int[][] Variants,int[][] Rows,ArchivedPage[] Pages)
{
    static bool ValidId<T>(int index,T[] list)=>(uint)index<(uint)list.Length;
    static bool Digest(string s)=>s is {Length:64}&&s.All(char.IsAsciiHexDigitLower);
    static bool Text(string? s)=>s is {Length:>0 and <=240}&&!string.IsNullOrWhiteSpace(s)&&
        !s.Any(c=>c is '<' or '>' or '@'||char.IsControl(c))&&!s.Contains("://",StringComparison.Ordinal);
    static bool? Flag(int n)=>n==1?true:n==0?false:null;
    internal bool Valid()
    {
        if(Schema!=3||!Digest(Source)||Fields is not {Length:31}||
           !Fields.SequenceEqual(Handbook.Examples.Fields)||Inputs is not {Length:>0 and <=4096}||
           Inputs.Any(s=>!Text(s))||Inputs.Distinct().Count()!=Inputs.Length||
           Distinct<=0||Samples<Distinct||Names is not {Length:>0 and <=8192}||
           Names.Any(n=>!Text(n)||n.Any(c=>c is '/' or '\\' or '|'))||
           Names.Distinct(StringComparer.Ordinal).Count()!=Names.Length||
           Versions is not {Length:>0 and <=4096}||
           Versions.Any(s=>!Text(s)||!s.All(c=>char.IsAsciiDigit(c)||c=='.'))||
           Values is not {Length:>0 and <=65536}||Values.Any(a=>a is not {Length:31}||a.Any(x=>!Text(x)))||
           Traces is not {Length:>0 and <=65536}||Traces.Any(t=>FileTrace.Parse(t)==null)||
           Devices is not {Length:>0 and <=128}||
           Devices.Any(d=>d==null||d.List is not ("listed" or "outside" or "none" or "unknown" or "literal-in" or "literal-out")||
               d.Partial&&(!d.Exact||d.Conditions)||
               d.Scope is not ("board" or "common" or "other"))||
           Voices is not {Length:>0 and <=4096}||Voices.Any(v=>v!=null&&(v.Length is 0 or >8||
               v.Any(item=>item==null||new[]{item.Band,item.Rate,item.Receive}
                   .Any(s=>s!=null&&(!Text(s)||s.Length>13)))))||
           Services is not {Length:>0 and <=4096}||Services.Any(s=>s!=null&&(!s.Structure||s.Seals!=null))||
           Variants is not {Length:>0 and <=131072}||Rows is not {Length:>0 and <=1048576}||
           Pages is not {Length:>0 and <=4096})return false;
        foreach(var v in Variants)
        {
            if(v is not {Length:9}||v[0] is <-1 or >1||!ValidId(v[1],Devices)||!ValidId(v[2],Voices)||
               v[3] is <-1 or >1||!ValidId(v[4],Traces)||!ValidId(v[5],Values)||v[6]<0||
               v[7] is <0 or >1||v[7]==1&&(v[6]&16)==0||!ValidId(v[8],Services))return false;
            var server=Values[v[5]][30];
            if(Handbook.HasServer(server)!=(Services[v[8]] is {NoAddress:false})||
               Services[v[8]] is {NoAddress:true}&&server!=Handbook.Absent)return false;
            for(int i=0;i<31;i++)
            {
                if((v[6]&(1<<i))==0)continue;
                string value=Values[v[5]][i];
                if(Traces[v[4]][i+2] is not ('p' or 'b')||FieldReading.Empty(value)||
                   value is Handbook.Absent or Handbook.Hidden)return false;
            }
        }
        foreach(var r in Rows)
            if(r is not {Length:3}||!ValidId(r[0],Names)||!ValidId(r[1],Versions)||!ValidId(r[2],Variants))return false;
        var seen=new HashSet<(string,string)>();
        var pages=new HashSet<string>(StringComparer.Ordinal);
        int count=0;
        var distinct=new int[Names.Length];
        foreach(var p in Pages)
        {
            if(p==null||!Text(p.Product)||!Text(p.Hardware)||!Text(p.Version)||!Text(p.Build)||
               !Digest(p.Proof)||!p.Hardware.EndsWith("AP",StringComparison.OrdinalIgnoreCase)||
               !PhoneModel.MatchesBoard(p.Product,p.Hardware)||p.Release==null||
               !seen.Add((p.Product,p.Build))||p.Ids is not {Length:>0 and <=8192})return false;
            string board=p.Hardware[..^2].ToLowerInvariant();
            if(!pages.Add(p.Product+"_"+board+"_"+p.Build))return false;
            foreach(int i in p.Ids)
            {
                if(!ValidId(i,Rows))return false;
                int name=Rows[i][0];
                if(distinct[name]==seen.Count)return false;
                distinct[name]=seen.Count;
            }
            count+=p.Ids.Length;
        }
        return count>=Samples&&Inputs.All(pages.Contains);
    }

    internal ArchivedPage[] Editions(PhoneModel model)=>Pages.Where(p=>p.Fits(model))
        .OrderByDescending(p=>p.Release!.Released,StringComparer.Ordinal)
        .ThenByDescending(p=>p.Release!.Channel=="stable")
        .ThenByDescending(p=>p.Build,StringComparer.Ordinal).ToArray();

    internal GuideSet Show(PhoneModel model,ArchivedPage page)
    {
        if(!page.Fits(model)||!Pages.Any(p=>ReferenceEquals(p,page)))
            throw new InvalidDataException("Выберите выпуск для этой модели.");
        return Project(model,page,page.Ids);
    }

    // Prepare only the single package being compared, not hundreds of
    // complete catalogs. The archival rows never enter the live catalog.
    internal GuideSet[] Revisions(PhoneModel model,string name,string exclude)
    {
        int wanted=Array.IndexOf(Names,name);
        if(wanted<0)return [];
        List<GuideSet> matches=[];
        foreach(var page in Editions(model))
        {
            if(page.Build==exclude)continue;
            int pos=Array.FindIndex(page.Ids,i=>Rows[i][0]==wanted);
            if(pos>=0)matches.Add(Project(model,page,[page.Ids[pos]]));
        }
        return matches.ToArray();
    }

    // Share exactly the same projection between the full page and a
    // search result. Only the full page is registered for history links.
    internal GuideFile Entry(int index,Firmware target,string? system,OsObservations? observed)
    {
        var row=Rows[index];
        var v=Variants[row[2]];
        return new(Names[row[0]],Versions[row[1]],false,Flag(v[0]),(string[])Values[v[5]].Clone())
        {
            DeviceEvidence=Devices[v[1]],
            VoiceModes=Voices[v[2]] is {} audio?(VoiceMode[])audio.Clone():null,
            AirplaneCalls=Flag(v[3]),
            FieldBasis=Traces[v[4]],SystemBasis=system,Observed=observed,
            CatalogFamily=target,ArchiveTarget=target
        };
    }

    GuideSet Project(PhoneModel model,ArchivedPage page,int[] indices)
    {
        var target=page.Target;
        var system=Handbook.SystemFor(target);
        var observed=Handbook.ContextFor(target,system);
        GuideFile File(int index)=>Entry(index,target,system,observed);
        var set=new GuideSet(target,model.Label+" · "+page,indices.Select(File).ToArray());
        ArchiveStory.Attach(this,model,set);
        return set;
    }
}

internal static class ProfileArchive
{
    // Do not retain hundreds of pages permanently. An open guide references
    // only its own files and strings; the weak cache is optional.
    static readonly object gate=new();
    static WeakReference<ArchiveLibrary>? cache;
    internal static ArchiveLibrary Open()
    {
        lock(gate)
        {
            if(cache!=null&&cache.TryGetTarget(out var saved))return saved;
            using var stream=typeof(ProfileArchive).Assembly.GetManifestResourceStream("CarrierSelector.ArchiveProfiles.json.gz")
                ??throw new InvalidDataException("Архив профилей недоступен.");
            using var data=new GZipStream(stream,CompressionMode.Decompress);
            var view=JsonSerializer.Deserialize<ArchiveLibrary>(data,JsonFormat.Options);
            if(view==null||!view.Valid())throw new InvalidDataException("Не удалось проверить справочные данные.");
            cache=new(view);
            return view;
        }
    }
}
