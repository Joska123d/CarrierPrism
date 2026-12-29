namespace CarrierSelector;

// Sparse, read-only supplement for verified examples. A missing row is
// deliberately unknown. A local package always uses its own analysis.
internal sealed record VoiceExamples(int Schema,VoiceExamples.Map[] Sets)
{
    internal sealed record Map(Firmware Target,string Roster,int[] Blocked,int[] Permitted);
    internal bool Attach(GuideSet set)
    {
        if(Schema!=1||Sets is not {Length:>0 and <=1024}||set.Match!=null||
           !set.Target.Product.StartsWith("iPhone",StringComparison.Ordinal))return false;
        var found=Sets.Where(x=>x!=null&&set.Target.Same(x.Target)).Take(2).ToArray();
        if(found is not [var map]||map.Blocked==null||map.Permitted==null||
           map.Blocked.Length>set.Files.Length||map.Permitted.Length>set.Files.Length||
           map.Roster!=GuideDetails.Roster(set.Files))return false;
        var indices=new HashSet<int>();
        foreach(int n in map.Blocked.Concat(map.Permitted))
            if(n<0||n>=set.Files.Length||set.Files[n].Bundled||!indices.Add(n))return false;
        // Validate the entire map before publishing any change.
        foreach(int i in map.Blocked)set.Files[i]=set.Files[i] with{AirplaneCalls=false};
        foreach(int i in map.Permitted)set.Files[i]=set.Files[i] with{AirplaneCalls=true};
        return true;
    }
}
