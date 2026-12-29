using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// A historical reading may explain a change, but must never become the
// selected profile's value, a feature flag, a filter, or an installation rule.
internal sealed record OtherRelease(string Title,string Text,bool HasValue);

internal sealed record VersionEvidence(int Schema,string[] Columns,string[][] Notes,
    VersionEvidence.SeriesEntry[] Series,string Source)
{
    internal sealed record SeriesEntry(string Product,string Hardware,string[] Scope,
        string[] Builds,Dictionary<string,int[]> Rows);

    internal bool Valid(string[] fields)
    {
        if(Schema!=1||Columns is not {Length:31}||!Columns.SequenceEqual(fields)||
           Source is not {Length:64}||!Source.All(char.IsAsciiHexDigitLower)||
           Series is not {Length:>0 and <=512}||Notes is not {Length:>0 and <=32768})return false;
        foreach(var note in Notes)
            if(note is not [{Length:>0 and <=112},{Length:>0 and <=1200}]||
               note.Any(line=>string.IsNullOrWhiteSpace(line)||line.Contains("Нет данных",StringComparison.OrdinalIgnoreCase)||
                        line.Any(c=>c is '<' or '>' or '@'||char.IsControl(c)&&c!='\n')))return false;

        var boards=new HashSet<(string,string)>();
        foreach(var series in Series)
        {
            if(series is not {Product.Length:>0,Hardware.Length:>0,Scope.Length:>0 and <=512,
               Builds.Length:>0 and <=4096,Rows.Count:>0 and <=8192}||
               !boards.Add((series.Product,series.Hardware.ToUpperInvariant()))||
               BuiltInReleases.All.GetValueOrDefault(series.Product) is not {} editions)return false;
            var builds=new HashSet<string>(StringComparer.Ordinal);
            foreach(string build in series.Scope.Concat(series.Builds))
                if(string.IsNullOrWhiteSpace(build)||!builds.Add(build)||editions.Count(e=>e.Build==build)!=1)return false;
            var visible=Handbook.ForDevice(series.Product.StartsWith("iPad",StringComparison.Ordinal))
                .SelectMany(g=>g.Index).ToHashSet();
            // The first number describes the scope checked for this name.
            // Any following numbers are ordered pairs: column and observation.
            foreach(var (name,row) in series.Rows)
            {
                if(string.IsNullOrWhiteSpace(name)||row is not {Length:>0 and <=63}||
                   row.Length%2==0||(uint)row[0]>=(uint)Notes.Length)return false;
                int previous=-1;
                for(int n=1;n<row.Length;n+=2)
                {
                    if(row[n]<=previous||!visible.Contains(row[n])||(uint)row[n+1]>=(uint)Notes.Length||
                       row[0]==row[n+1])return false;
                    previous=row[n];
                }
            }
        }
        return true;
    }

    internal OtherRelease? Find(Firmware target,string name,int column)
    {
        foreach(var series in Series)
        {
            if(series.Product!=target.Product||
               !string.Equals(series.Hardware,target.Hardware,StringComparison.OrdinalIgnoreCase)||
               !series.Scope.Contains(target.Build)||!series.Rows.TryGetValue(name,out var row))continue;
            int id=row[0];
            for(int n=1;n<row.Length&&row[n]<=column;n+=2)
                if(row[n]==column){id=row[n+1];break;}
            var note=Notes[id];
            return new(note[0],note[1],id!=row[0]);
        }
        return null;
    }
}

internal static partial class Handbook
{
    static readonly Lazy<VersionEvidence?> otherReleases=new(()=>
    {
        try
        {
            var book=Read<VersionEvidence>("VersionEvidence");
            return book.Valid(Examples.Fields)?book:null;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return null;}
    });
    internal static OtherRelease? AlsoSeen(GuideFile file,FieldReading reading)
    {
        if(reading.Kind!=ReadingSource.Omitted||file.Bundled||file.Values is not {Length:31}||
           string.IsNullOrEmpty(file.FieldBasis)||(file.CatalogFamily??file.ArchiveTarget) is not {} target||
           FieldContext.Platform(file)!=target.Tablet||
           file.ArchiveTarget!=null&&!target.Same(file.ArchiveTarget))return null;
        int column=Array.IndexOf(Examples.Fields,reading.Label);
        if(column<0||target.Tablet&&!ForDevice(true).Any(g=>g.Index.Contains(column)))return null;
        if(ArchiveStory.FromArchive(file))return ArchiveStory.Find(file,target,column);
        if(otherReleases.Value is not {} book||Reference(target) is not {} set)return null;
        // A live catalogue must match the verified edition in full. An
        // unsupported model, custom profile or similarly named kit cannot
        // acquire a historical note from an adjacent column.
        if(!Array.Exists(set.Files,f=>ReferenceEquals(file,f)||!f.Bundled&&f.Name==file.Name&&
           f.Version==file.Version&&f.Values.SequenceEqual(file.Values)))return null;
        return book.Find(target,file.Name,column);
    }
}
