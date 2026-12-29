using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// Scope of a *build-time* comparison with an Apple restore image. The
// embedded fingerprint identifies the package, not the phone's state.
// Matching a displayed row is never a substitute for rechecking the file.
internal sealed record KitOrigin(string Product,string Hardware,string Name,string Version,
    string Build,string Os,string Release,string Content,string View)
{
    internal string Description=>$"{Name} {Version} · из комплекта. При подготовке выпуска файлы совпали с пакетом "+
        $"из {Release} для этой модели. На устройстве может быть установлена другая версия ОС.";

    internal static bool Valid(KitOrigin[]? rows)
    {
        if(rows is not {Length:>0 and <=1024})return false;
        var seen=new HashSet<(string,string,string,string)>();
        foreach(var item in rows)
        {
            if(item is not {Product.Length:>0,Hardware.Length:>0,Name.Length:>0 and <=64,
                Version.Length:>0 and <=24,Os.Length:>0,Build.Length:>0,Release.Length:>0,
                Content.Length:64,View.Length:64}||
                !item.Product.StartsWith("iPhone",StringComparison.Ordinal)||
                !item.Content.All(char.IsAsciiHexDigitLower)||!item.View.All(char.IsAsciiHexDigitLower)||
                !seen.Add((item.Product,item.Hardware.ToUpperInvariant(),item.Name,item.Version))||
                GuideMatch.Release(new(item.Product,item.Hardware,item.Os,item.Build))!=item.Release)return false;
        }
        return true;
    }

    internal static string? Explain(GuideFile file)
    {
        if(!file.Bundled||file.Values is not {Length:31}||string.IsNullOrEmpty(file.FieldBasis)||
           (file.CatalogFamily??file.ArchiveTarget) is not {} actual||FieldContext.Platform(file)!=false||
           file.ArchiveTarget!=null&&!actual.Same(file.ArchiveTarget))return null;
        var row=Handbook.Kits.FirstOrDefault(r=>r.Product==actual.Product&&r.Name==file.Name&&
            StringComparer.OrdinalIgnoreCase.Equals(r.Hardware,actual.Hardware)&&r.Version==file.Version);
        if(row==null||file.Values.Any(v=>v==null||v.Contains('\n')||v.Contains('\r'))||
            file.FieldBasis.Contains('\n')||file.FieldBasis.Contains('\r'))return null;
        var data=Encoding.UTF8.GetBytes(file.FieldBasis+"\n"+string.Join('\n',file.Values));
        return Convert.ToHexStringLower(SHA256.HashData(data))==row.View?row.Description:null;
    }
}

internal static partial class Handbook
{
    static readonly Lazy<KitOrigin[]> kitFile=new(()=>
    {
        try
        {
            var items=Read<KitOrigin[]>("KitOrigins");
            return KitOrigin.Valid(items)?items:[];
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return [];}
    });
    internal static IReadOnlyList<KitOrigin> Kits=>kitFile.Value;
}
