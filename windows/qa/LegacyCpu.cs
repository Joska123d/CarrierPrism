#if QA
using System.Runtime.Intrinsics.X86;

namespace CarrierSelector;

// Feature switches affect this .NET process. They do not emulate a CPU or
// guarantee the behaviour of unmanaged DLLs on another operating system.
internal sealed partial class ShellWindow
{
    async Task CpuPaths(string mode,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        Lab.Log($"CPU runtime {Environment.Version}, x64 {Environment.Is64BitProcess}, SSE2 {Sse2.IsSupported}, SSE3 {Sse3.IsSupported}, SSSE3 {Ssse3.IsSupported}, SSE41 {Sse41.IsSupported}, SSE42 {Sse42.IsSupported}, POPCNT {Popcnt.IsSupported}, AVX {Avx.IsSupported}, AVX2 {Avx2.IsSupported}");
        Lab.Require(Environment.Is64BitProcess&&Environment.Version.Major==10,"compatible x64 runtime");
        if(mode!="cpucontrol")
            Lab.Require(!Sse42.IsSupported&&!Avx.IsSupported&&!Avx2.IsSupported&&!Popcnt.IsSupported,
                "managed extended instruction paths unavailable");
        if(mode=="cpuscalar")Lab.Require(!Sse2.IsSupported,"no hardware intrinsics");
        if(mode=="cpulegacy")Lab.Require(Sse2.IsSupported&&!Sse3.IsSupported&&!Ssse3.IsSupported&&!Sse41.IsSupported,"SSE2 baseline");
        var old=plan.ToArray();
        GuideSources();
        VoiceExamplesCheck();
        var guide=Handbook.Examples.Snapshots.First(s=>!s.Target.Tablet);
        var comparison=new ProfileComparison(guide.Find("MTN_cy")!,guide.Find("MegaFon_ru")!);
        Lab.Require(comparison.Total>=31&&comparison.Differences>0&&comparison.Filter(false,new("APN")).Length>0,
            "read guide, compare profiles and search");
        foreach(var section in Enum.GetValues<Section>())
        {
            Navigate(section);await wait(95);
            Lab.Require(current==section&&stage.ActualHeight>200&&stage.ActualWidth>300,"section "+section);
        }
        Lab.Require(plan.SequenceEqual(old),"selection intact");
        await shot("cpu",1);
    }
}
#endif
