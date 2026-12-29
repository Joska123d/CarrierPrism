using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// Compile the offline guide from the very same read-only projection used by
// the desktop. This code exists only when the diagnostic target is selected.
internal sealed partial class ShellWindow
{
    static void ExportOfflineReadings(string folder)
    {
        var labels=Handbook.Examples.Fields;
        // Intern complete vectors and paragraphs, never fragments of a key
        // or value. Every reference can be reconstructed without a heuristic.
        var pool=new List<object[]>();
        var paragraphs=new List<string>();
        var dictionary=new Dictionary<string,int>(StringComparer.Ordinal);
        int Part(string paragraph)
        {
            if(dictionary.TryGetValue(paragraph,out int known))return known;
            dictionary.Add(paragraph,paragraphs.Count);
            paragraphs.Add(paragraph);
            return paragraphs.Count-1;
        }
        var related=new Dictionary<int,string>();
        var briefs=new List<object[]>();
        var byTopic=new Dictionary<FieldContext.Topic,int>();
        var shortcuts=new List<int[]>();
        int Register(FieldContext.Topic topic)
        {
            if(byTopic.TryGetValue(topic,out int known))return known;
            byTopic.Add(topic,briefs.Count);
            briefs.Add([topic.Row,topic.Caption,topic.Tip,topic.Local,topic.External,topic.Source]);
            return briefs.Count-1;
        }
        var vectors=new List<int[]>();
        var positions=new Dictionary<string,int>(StringComparer.Ordinal);
        var addresses=new Dictionary<FieldReading,int>();
        var maps=new Dictionary<string,object>();
        int total=0,covered=0,history=0;
        var digests=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var set in Handbook.Examples.Snapshots.Concat(Handbook.Matches))
        {
            var indices=new List<int>(set.Files.Length);
            using var trace=System.Security.Cryptography.IncrementalHash.CreateHash(
                System.Security.Cryptography.HashAlgorithmName.SHA256);
            foreach(var file in set.Files)
            {
                var ids=new int[labels.Length];
                for(int i=0;i<ids.Length;i++)
                {
                    var r=FieldReading.For(file,labels[i]);
                    if(Handbook.AlsoSeen(file,r) is {} note)
                    {
                        if(r.Kind!=ReadingSource.Omitted||file.Bundled||string.IsNullOrWhiteSpace(note.Text))
                            throw new InvalidDataException("A comparison was attached to an ineligible field");
                        var lineEvidence=string.Join('\0',file.Name,file.Version,r.Label,note.HasValue?"1":"0",note.Title,note.Text);
                        trace.AppendData(System.Text.Encoding.UTF8.GetBytes(lineEvidence+"\n"));
                        covered++;
                        if(note.HasValue)history++;
                    }
                    if(r.Kind==ReadingSource.Unavailable||FieldReading.Empty(r.Value)||r.Path.Length==0||
                        r.Value==Handbook.Absent||r.Source.Length==0||r.Detail.Length==0)
                        throw new InvalidDataException(set.Title+" · "+file.Name+" · "+labels[i]);
                    if(!addresses.TryGetValue(r,out int id))
                    {
                        id=pool.Count;addresses.Add(r,id);
                        var notes=r.Detail.Split('\n').Select(Part).ToArray();
                        if(!string.Equals(r.Detail,string.Join('\n',notes.Select(i=>paragraphs[i])),StringComparison.Ordinal))
                            throw new InvalidDataException("Inconsistent explanation dictionary");
                        pool.Add([r.Value,r.Source,r.Kind.ToString(),r.Path,notes,r.Secondary]);
                        if(r.RelatedHint is {Length:>0} label)related.Add(id,label);
                    }
                    ids[i]=id;
                    total++;
                }
                var topics=FieldContext.Topics(file,set.Target.Tablet).Select(Register).ToArray();
                var stamp=string.Join(',',ids);
                if(!positions.TryGetValue(stamp,out int pos))
                {
                    pos=vectors.Count;
                    positions.Add(stamp,pos);
                    vectors.Add(ids);shortcuts.Add(topics);
                }
                if(!ids.AsSpan().SequenceEqual(vectors[pos]))throw new InvalidDataException("Inconsistent row vector");
                if(!topics.AsSpan().SequenceEqual(shortcuts[pos]))throw new InvalidDataException("Mismatched topic vector");
                indices.Add(pos);
            }
            var key=set.Target.Product+"/"+set.Target.Build;
            digests.Add(key,Convert.ToHexStringLower(trace.GetHashAndReset()));
            string equivalent=set.Match is {} m?m.Source.Product+"/"+m.Source.Build:"";
            maps.Add(key,new{set.Title,equivalent,roster=GuideDetails.Roster(set.Files),indices});
        }
        var lines=string.Join("\n",digests.Select(pair=>pair.Key+" "+pair.Value));
        var digest=System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(lines));
        Lab.Log($"Version references {covered} examples {history} digest {Convert.ToHexStringLower(digest)}");
        var result=new {schema=2,fields=labels,tablet=Handbook.ForDevice(true).SelectMany(v=>v.Index),pool,paragraphs,vectors,maps,briefs,shortcuts,related};
        using var dest=File.Open(Path.Combine(folder,"GuideReadings.json"),FileMode.Create,FileAccess.Write);
        JsonSerializer.Serialize(dest,result,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        Lab.Require(total==818958&&maps.Count==41&&dest.Length<12582912,"all verified display facts fit the offline guide");
        Lab.Log($"Display facts {total}, compact readings {pool.Count}, catalogs {maps.Count}, bytes {dest.Length}, vectors {vectors.Count}, paragraphs {paragraphs.Count}");
    }
}
