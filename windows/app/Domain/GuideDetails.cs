using System.Security.Cryptography;
using System.Text;

namespace CarrierSelector;

// Public example data only. This table is never used to verify a package.
internal sealed record GuideDetails(int Schema,GuideDetails.Map[] Sets,GuideDetails.Facts[] Kinds)
{
    internal sealed record Facts(DeviceEvidence DeviceEvidence,VoiceMode[]? VoiceModes);
    internal sealed record Map(Firmware Target,string Roster,int[] Indices);
    internal static string Roster(GuideFile[] files)
    {
        string text=string.Join('\n',files.Select(f=>f.ReleaseId+"|"+(f.Bundled?"1":"0")));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    internal bool Attach(GuideSet set)
    {
        if(Schema!=1||Sets==null||Kinds is not {Length:>0 and <=4096})return false;
        var matches=Sets.Where(x=>x!=null&&set.Target.Same(x.Target)).Take(2).ToArray();
        if(matches.Length!=1)return false;
        var map=matches[0];
        if(map.Indices==null||map.Indices.Length!=set.Files.Length||map.Roster!=Roster(set.Files))return false;
        // Check the whole mapping before modifying the private, not-yet-published snapshot.
        foreach(int id in map.Indices)
            if(id<0||id>=Kinds.Length||Kinds[id] is not {DeviceEvidence:not null} facts||
               facts.VoiceModes is {Length:>8}||facts.VoiceModes?.Any(mode=>mode==null)==true)return false;
        for(int i=0;i<set.Files.Length;i++)
        {
            var detail=Kinds[map.Indices[i]];
            set.Files[i]=set.Files[i] with{DeviceEvidence=detail.DeviceEvidence,VoiceModes=detail.VoiceModes};
        }
        return true;
    }
}
