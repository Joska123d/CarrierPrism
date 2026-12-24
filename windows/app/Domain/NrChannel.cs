using System.Globalization;
using System.Text.RegularExpressions;

namespace CarrierSelector;

internal enum ChannelInput { Empty,Valid,WrongField,Malformed,Outside }
internal static class NrInput
{
    // No loose extraction from a pasted diagnostic report. Spaces may only
    // occur in explicit thousands groups, or in one known field label.
    static readonly Regex shape=new(
        @"\A(?:(?:DL +)?NR(?:-|_| |\u2011|\u2010)?ARFCN(?: *[:=] *| +))?(?<number>[0-9]{1,7}|[0-9]{1,3}(?: [0-9]{3}){1,2})\z",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    internal static ChannelInput Parse(string? input,out NrChannel? value)
    {
        value=null;
        if(input==null||input.Length==0)return ChannelInput.Empty;
        if(input.Length>48||input.Any(char.IsControl))return ChannelInput.Malformed;
        var text=input.Replace('\u00a0',' ').Replace('\u202f',' ').Trim(' ');
        if(text=="")return ChannelInput.Empty;
        if(new[]{"EARFCN","GSCN","PCI","SSB","MHz","МГц","GHz","ГГц","LTE"}.Any(k=>
            text.Contains(k,StringComparison.OrdinalIgnoreCase)))return ChannelInput.WrongField;
        var parsed=shape.Match(text);
        if(!parsed.Success)return ChannelInput.Malformed;
        var digits=parsed.Groups["number"].Value.Replace(" ","");
        if(digits.Length>7||!int.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out int number))
            return ChannelInput.Outside;
        value=NrChannel.FromNumber(number);
        return value==null?ChannelInput.Outside:ChannelInput.Valid;
    }
}

// 3GPP TS 38.104 §5.4.2 (global NR raster) and TS 38.101-1 v18.9.0,
// Table 5.4.2.3-1 (selected downlink bands). The step is part of each
// raster. A band match says nothing about network registration or channel width.
internal readonly record struct NrChannel(int Number,int Kilohertz,int[] Bands)
{
    internal const int Maximum=3_279_165;
    internal string Frequency=>(Kilohertz/1000m).ToString("0.###",CultureInfo.InvariantCulture).Replace('.',',')+" МГц";
    internal string Options=>string.Join(", ",Bands.Select(i=>"n"+i.ToString(CultureInfo.InvariantCulture)));
    internal int[]? ListedFor(RadioVariant? model)=>model is {HasSpecs:true}
        ?Bands.Intersect(model.Bands).ToArray():null;
    readonly record struct Raster(int Band,int First,int Step,int Last);
    static readonly Raster[] ranges=[
        new(1,422000,20,434000),new(3,361000,20,376000),new(5,173800,20,178800),
        new(7,524000,20,538000),new(8,185000,20,192000),new(18,172000,20,175000),
        new(20,158200,20,164200),new(26,171800,20,178800),new(28,151600,20,160600),
        new(34,402000,20,405000),new(38,514000,20,524000),new(39,376000,20,384000),
        new(40,460000,20,480000),new(41,499200,3,537999),new(48,636667,1,646666),
        new(65,422000,20,440000),new(66,422000,20,440000),new(77,620000,1,680000),
        new(78,620000,1,653333),new(79,693334,1,733333),new(90,499200,3,537999),
        new(90,499200,20,538000)
    ];

    internal static NrChannel? FromNumber(int number)
    {
        if(number is <0 or >Maximum)return null;
        int khz=number switch
        {
            <600_000=>number*5,
            <2_016_667=>3_000_000+(number-600_000)*15,
            _=>24_250_080+(number-2_016_667)*60
        };
        List<int>? choices=null;
        foreach(var r in ranges)
        {
            if(number<r.First||number>r.Last||(number-r.First)%r.Step!=0)continue;
            choices??=[];
            if(!choices.Contains(r.Band))choices.Add(r.Band);
        }
        return new NrChannel(number,khz,choices?.ToArray()??[]);
    }
}
