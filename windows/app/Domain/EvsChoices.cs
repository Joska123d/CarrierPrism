namespace CarrierSelector;

// EVS Primary composition, 3GPP TS 26.441 table 1 and TS 26.445 A.3.1.
// Read-only guidance. The absence of a plist attribute never describes a
// device's SDP. No information is inferred across separate codec records.
internal static class EvsChoices
{
    internal const string ReceiveNote="Если при согласовании звонка (SDP) тоже нет ch-aw-recv, резервирование в начале выключено. Позже оно может включиться.";
    internal const string Basis="EVS Primary · возможные сочетания в рамках каждой записи по 3GPP TS 26.441, табл. 1. Значение 5,9 кбит/с — среднее для переменной скорости.";
    internal const string Reference="Условия согласования приведены в 3GPP TS 26.445, A.3.1 (IANA, audio/EVS). Приложение не читает параметры разговора.";
    internal const string Unusual="В таблице EVS Primary нет точного совпадения. Сохранены исходные значения файла.";
    static readonly string[] Bands=["NB","WB","SWB","FB"];
    static readonly string[] Rate=["5.9","7.2","8","9.6","13.2","16.4","24.4","32","48","64","96","128"];
    static readonly (int From,int Through)[] Windows=[(0,6),(0,11),(3,11),(5,11)];

    // Only canonical values are mapped. A newer, different or malformed
    // attribute is never rounded to the closest standard value.
    internal static string Possible(VoiceMode mode)
    {
        if(mode.Band is null||mode.Rate is null)return "";
        int low=mode.Band switch{"nb" or "nb-wb" or "nb-swb" or "nb-fb"=>0,"wb"=>1,"swb"=>2,"fb"=>3,_=>-1};
        int high=mode.Band switch{"nb"=>0,"wb" or "nb-wb"=>1,"swb" or "nb-swb"=>2,"fb" or "nb-fb"=>3,_=>-1};
        if(low<0||high<0||mode.Rate.Length is 0 or >13||
            !mode.Rate.All(x=>char.IsAsciiDigit(x)||x is '.' or '-'))return "";
        if(mode.Rate.Count(x=>x=='-')>1)return "";
        var parts=mode.Rate.Split('-');
        int first=Array.IndexOf(Rate,parts[0]),last=Array.IndexOf(Rate,parts[^1]);
        if(first<0||last<0||(parts.Length>1&&first>=last))return Unusual;
        var combinations=new List<string>();
        for(int i=low;i<=high;i++)
        {
            int from=Math.Max(first,Windows[i].From),to=Math.Min(last,Windows[i].Through);
            if(from>to)continue;
            combinations.Add(Bands[i]+" · "+string.Join(" / ",Rate[from..(to+1)]).Replace('.',',')+" кбит/с");
        }
        return combinations.Count==0?Unusual:string.Join("\n",combinations);
    }
    internal static string Fallback(VoiceMode mode)
    {
        if(mode.Rate==null&&mode.Band==null)
            return "Если в SDP тоже нет br и bw, включая отдельные параметры приёма и передачи, допустимы совместимые сочетания EVS Primary.";
        if(mode.Rate==null)
            return "Если в SDP тоже нет br, br-send и br-recv, доступны скорости для согласованной полосы.";
        if(mode.Band==null)
            return "Если в SDP тоже нет bw, bw-send и bw-recv, доступны полосы для согласованной скорости.";
        return "";
    }
    internal static string Explain(IReadOnlyList<VoiceMode>? modes,bool includeFile=false,bool receive=true)
    {
        if(modes==null||modes.Count is 0 or >8||modes.Any(x=>x is null))return "";
        var details=new List<string>();
        for(int i=0;i<modes.Count;i++)
        {
            string note=Possible(modes[i]);
            if(note=="")note=Fallback(modes[i]);
            if(note.Length!=0)details.Add((modes.Count>1?"Режим "+(i+1)+"\n":"")+
                (includeFile?modes[i].Description+"\n":"")+note);
        }
        if(details.Count==0)return "";
        details.Insert(0,Basis);
        if(receive&&modes.Any(x=>x.Receive==null))details.Add(ReceiveNote);
        details.Add(Reference);
        return string.Join("\n",details);
    }
}
