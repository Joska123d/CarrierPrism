using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;

namespace CarrierSelector;

/// <summary>Version labels from the running framework and the packaged inventory.
/// The About page stays available when USB, the network or the adapter is unavailable.</summary>
internal static class BuildComponents
{
    static readonly Lazy<string> components=new(Read);
    internal static string Summary=>components.Value;
    internal static string RuntimeName=>".NET "+Environment.Version.Major;

    static string Read()
    {
        var binary=typeof(BuildComponents).Assembly;
        var lang=binary.GetCustomAttributes<AssemblyMetadataAttribute>()
                       .FirstOrDefault(a=>a.Key=="CompilerLanguage")?.Value;
        var result=new List<string>();
        if(Version.TryParse(lang,out var parsed))result.Add("C# "+parsed.Major);
        result.Add(RuntimeInformation.FrameworkDescription);
        try
        {
            using var stream=binary.GetManifestResourceStream("CarrierSelector.Transport");
            if(stream!=null)
            {
                using var archive=new ZipArchive(stream,ZipArchiveMode.Read);
                var entry=archive.GetEntry("Versions.txt");
                if(entry is {Length:>0 and <=65536})
                {
                    using var reader=new StreamReader(entry.Open());
                    result.AddRange(DescribeAdapter(reader.ReadToEnd()));
                }
            }
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException)
        {
            // Optional documentation is independent of the adapter integrity check.
        }
        return string.Join("  ·  ",result);
    }

    internal static IEnumerable<string> DescribeAdapter(string text)
    {
        var rows=text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries);
        foreach(var name in new[]{"CPython","pymobiledevice3"})
        {
            string prefix=name+" ";
            var matches=rows.Where(r=>r.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            if(matches.Length==1&&Version.TryParse(matches[0].AsSpan(prefix.Length),out var version))
                yield return name+" "+version;
        }
    }
}
