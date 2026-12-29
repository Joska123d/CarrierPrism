using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace CarrierSelector;

// Diagnostics only. Records the strings produced by FieldReading in the
// offline archive. Only exact, allowlisted public MMS strings may include a URL.
// This diagnostic file contains no raw files, credentials, free-form descriptions,
// device data or service requests are used in this export.
internal sealed class ArchiveReadout
{
    readonly record struct Entry(string Label,string Origin,string Value,string Source,string Path,string Near,string Also);
    readonly Dictionary<Entry,int> keys=[];
    readonly Dictionary<string,int> tags=new(StringComparer.Ordinal);
    readonly List<Entry> readings=[];
    readonly record struct Network(string Caption,string Source,string Market);
    readonly List<Network> networks=[];
    readonly Dictionary<Network,int> networkIndex=[];
    readonly List<int[]> lookup=[];
    readonly List<int[]> content=[];
    readonly List<object> releases=[];
    readonly List<int> positions=[];
    long cells;
    int primary;
    internal void Record(FieldReading r,bool visible=true,MessageCenter? center=null)
    {
        if(visible)primary++;
        if(center!=null&&(!center.Valid||r.Label!=Handbook.Examples.Fields[26]||!r.Direct||
            r.Value!="Есть"||r.Secondary!=center.Summary))
            throw new InvalidDataException("MMS center differs from the verified vocabulary");
        var entry=new Entry(r.Label,r.Kind.ToString(),r.Value,r.Source,r.Path,r.Secondary,r.RelatedHint??"");
        if(!keys.TryGetValue(entry,out int key))
        {
            foreach(var text in new[]{r.Label,r.Value,r.Source,r.Path}.Concat(new[]{entry.Near,entry.Also}.Where(s=>s.Length>0)))
                if(string.IsNullOrWhiteSpace(text)||text.Length>300||text.Any(char.IsControl)||
                    text.Contains("Нет данных")||(text.Contains("://")&&text!=center?.Summary)||text.Contains('@')||
                    text.Contains('<')||text.Contains('>'))
                    throw new InvalidDataException("Unsafe text in diagnostic reference "+r.Label);
            readings.Add(entry);key=keys.Count;keys.Add(entry,key);
        }
        positions.Add(key);cells++;
    }
    internal void Row(ArchiveLibrary book,int row,GuideFile file,bool tablet)
    {
        var record=book.Rows[row];
        if(book.Names[record[0]]!=file.Name||book.Versions[record[1]]!=file.Version||
           primary!=(tablet?9:31)||positions.Count<primary)
            throw new InvalidDataException("Archive display order differs from inventory");
        var id=string.Join(',',positions);
        if(!tags.TryGetValue(id,out int index))
        {
            lookup.Add(positions.ToArray());index=tags.Count;tags.Add(id,index);
        }
        var identity=file.OperatorMark;
        var network=new Network(identity.Text,identity.Source,file.Region.Name);
        if(!networkIndex.TryGetValue(network,out int n))
        {
            if(identity.Text.Length>24||network.Market.Length==0||network.Market.Length>96||
                (identity.Text.Length==0)!=(identity.Source=="")||
                identity.Source is not ("" or "CarrierName" or "StatusBarCarrierName")||
                (identity.Text+network.Market).Any(c=>char.IsControl(c)||c is '<' or '>' or '@'))
                throw new InvalidDataException("Invalid operator identity");
            n=networks.Count;networks.Add(network);networkIndex.Add(network,n);
        }
        content.Add([record[0],record[1],index,n]);
        positions.Clear();primary=0;
    }
    internal void Page(ArchivedPage page,PhoneModel model)
    {
        if(page.Ids.Length!=content.Count)throw new InvalidDataException("Partial screen export");
        releases.Add(new{page.Product,page.Hardware,page.Version,page.Build,page.Proof,
            Model=model.Label,Title=page.ToString(),Date=page.Release!.Released,Rows=content.ToArray()});
        content.Clear();
    }
    internal void Complete(ArchiveLibrary book,string folder,int total,int extra)
    {
        if(primary!=0||positions.Count!=0||content.Count!=0||cells!=(long)total+extra||
            releases.Count!=book.Pages.Length)throw new InvalidDataException("Incomplete archive display export");
        var data=new{schema=3,networks,book.Source,book.Names,book.Versions,book.Fields,
            checks=FieldReading.Rules.Select(x=>x.Check).ToArray(),readings,lookup,releases,total,extra};
        using var save=File.Open(Path.Combine(folder,"ArchiveReadout.json.gz"),FileMode.CreateNew,FileAccess.Write);
        using(var compressor=new GZipStream(save,CompressionLevel.Optimal,leaveOpen:true))
            JsonSerializer.Serialize(compressor,data,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        Lab.Require(save.Length<12*1024*1024,"bounded diagnostic display index");
        Lab.Log($"Display projection {readings.Count} strings groups {lookup.Count} length {save.Length}");
    }
}
