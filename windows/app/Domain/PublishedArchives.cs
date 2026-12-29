using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// An offline reference for previously released program ZIPs only. It never
// grants trust to a profile, provides an installation path or opens a URL.
internal static class PublishedArchives
{
    static readonly Lazy<IReadOnlyList<ProjectArchive>> items=new(Read);
    internal static IReadOnlyList<ProjectArchive> All=>items.Value;
    // A public revision has one digest. A known digest also identifies only
    // one revision, even if a response supplies a different byte count.
    internal static bool Conflicts(ProjectArchive candidate)=>All.Any(entry=>
        candidate!=entry&&(entry.Sha256==candidate.Sha256||
            entry.Version==candidate.Version&&entry.Revision==candidate.Revision));

    static IReadOnlyList<ProjectArchive> Read()
    {
        try
        {
            using var stream=typeof(PublishedArchives).Assembly.GetManifestResourceStream("CarrierSelector.PublishedArchives.json");
            if(stream==null)return [];
            var history=JsonSerializer.Deserialize<AppRelease[]>(stream,JsonFormat.Options);
            return Parse(history);
        }
        catch(Exception ex) when(ex is IOException or JsonException or NotSupportedException)
        {
            // A missing reference never constitutes a match.
            return [];
        }
    }

    internal static IReadOnlyList<ProjectArchive> Parse(IEnumerable<AppRelease?>? entries)
    {
        if(entries==null)return [];
        var versions=new HashSet<(string,int)>();
        var hashes=new HashSet<string>(StringComparer.Ordinal);
        var result=new List<ProjectArchive>();
        foreach(var entry in entries)
        {
            if(entry?.WindowsZip is not {} archive||!versions.Add((archive.Version,archive.Revision))||
                !hashes.Add(archive.Sha256))return [];
            result.Add(archive with{EarlierName=archive.Version is "8.3.0" or "8.4.0" or "8.4.1" or "8.4.2"});
        }
        return result.AsReadOnly();
    }
}
