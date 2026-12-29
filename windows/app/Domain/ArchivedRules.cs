using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// Read-only observations from the very same Apple build. No region can be
// borrowed from a neighbouring device, another build, or the user's SIM.
internal sealed record ArchivedRules(string Policy,string Details,LayerSurvey Survey,
    Dictionary<string,string[]> Areas)
{
    internal string Extra(string name)=>Areas.TryGetValue(name,out var flags)?flags[1]:"..";
    internal bool Valid(HashSet<string> allowed,bool tablet)
    {
        if(!SystemEvidence.Flags(Details,8)||Survey==null||!Survey.ValidFor(Policy,true,tablet)||
           Areas==null||Areas.Count>allowed.Count)return false;
        var found=new string('-',31).ToCharArray();
        foreach(var (area,record) in Areas)
        {
            if(!allowed.Contains(area)||record is not {Length:2}||record[0] is not {Length:31} main||
               !SystemEvidence.Flags(record[1],2)||main.All(c=>c=='-')&&record[1]=="..")return false;
            for(int i=0;i<31;i++)
            {
                if(main[i]=='-')continue;
                if(i is not (0 or 1 or 2 or 7 or 8 or 9)||main[i] is not ('1' or '0'))return false;
                found[i]='+';
            }
        }
        if(!Survey.Countries.AsSpan().SequenceEqual(found))return false;
        for(int i=0;i<31;i++)
            if((Policy[i]!='-')!=(Survey.General[i]=='+'))return false;
        string Read(string name)=>Areas.GetValueOrDefault(name)?[0]??new string('-',31);
        return Read("Russia")==Policy[32..63]&&Read("Belarus")==Policy[64..];
    }
    internal OsObservations Apply(Firmware f)=>new(f.Tablet,NetworkGuide.For(f.Product),
        Details,Extra("Russia"),Extra("Belarus"),true,Survey){EditionRegions=Areas};
}

internal sealed record ArchiveSystems(int Schema,string Source,ArchivedRules[] Groups,Dictionary<string,int> Targets)
{
    internal bool Valid()
    {
        if(Schema!=1||Source is not {Length:64}||!Source.All(char.IsAsciiHexDigitLower)||
           Groups is not {Length:>0 and <=4096}||Targets is not {Count:>0 and <=4096}||
           Handbook.Markets is not {} directory)return false;
        var allowed=directory.Items.Select(r=>r.Key).ToHashSet(StringComparer.Ordinal);
        var checkedKinds=new HashSet<(int,bool)>();
        foreach(var (name,index) in Targets)
        {
            var id=name.Split('|');
            if(id.Length!=4||id[1]!=id[1].ToUpperInvariant()||!PhoneModel.MatchesBoard(id[0],id[1])||
               BuiltInReleases.All.GetValueOrDefault(id[0])?.Any(c=>c.Build==id[2]&&c.Version==id[3])!=true||
               (uint)index>=Groups.Length)return false;
            bool tablet=id[0].StartsWith("iPad",StringComparison.Ordinal);
            if(checkedKinds.Add((index,tablet))&&(Groups[index]==null||!Groups[index].Valid(allowed,tablet)))return false;
        }
        return checkedKinds.Select(k=>k.Item1).Distinct().Count()==Groups.Length;
    }
    internal ArchivedRules? For(Firmware? f)
    {
        if(f==null||string.IsNullOrEmpty(f.Hardware))return null;
        string key=string.Join('|',f.Product,f.Hardware.ToUpperInvariant(),f.Build,f.Version);
        return Targets.TryGetValue(key,out var i)?Groups[i]:null;
    }
}

internal static partial class Handbook
{
    static readonly Lazy<ArchiveSystems?> osLibrary=new(()=>
    {
        try
        {
            var index=Read<ArchiveSystems>("ArchiveSystems");
            return index.Valid()?index:null;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return null;}
    });
    internal static ArchiveSystems? OsLibrary=>osLibrary.Value;
    internal static OsObservations? EditionContext(Firmware? model,string? policy)
    {
        if(model==null||policy==null||OsLibrary?.For(model) is not {} group||policy!=group.Policy)return null;
        return group.Apply(model);
    }
}
