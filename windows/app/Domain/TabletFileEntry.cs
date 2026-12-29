namespace CarrierSelector;

// Provenance for an already selected, unambiguous row. Called only on
// GuideSet.Comparable() or after checking identity with GuideSet.Selected().
// Live and archive rows must match the requested board and build exactly.
// Only the embedded guide instance may use a separately verified source
// build. This does not replace the displayed edition or its own OS rules.
internal static partial class Handbook
{
    internal static Firmware? FileOrigin(GuideSet catalog,GuideFile file)
    {
        if(file.Bundled||file.Values.Length!=31)return null;
        if(file.CatalogFamily is {} family)
            return catalog.Match==null&&catalog.Target.Same(family)&&
                (file.ArchiveTarget==null||family.Same(file.ArchiveTarget))?family:null;
        if(file.ArchiveTarget==null||!ReferenceEquals(Reference(catalog.Target),catalog))return null;
        var source=catalog.Match?.Source??catalog.Target;
        return source.Same(file.ArchiveTarget)?source:null;
    }
}

// iPad compatibility remains data-only. This appendix reads what the file
// contains for inspection, never a service result or a SIM recommendation.
internal readonly record struct TabletFileEntry(int Index,string Value,string Source,string Note,bool Explicit)
{
    internal string Title=>Handbook.Examples.Fields[Index];
    internal bool Context=>PathOverride!=null;
    string? PathOverride {get;init;}
    internal string Path=>PathOverride??FieldReading.Rules[Index].Key;
    internal const string Limit="Эти записи описывают файл iPadOS. Они не подтверждают звонки, отправку SMS или MMS на iPad.";
    internal static readonly int[] Columns=Enumerable.Range(0,31)
        .Except(Handbook.ForDevice(true).SelectMany(g=>g.Index)).ToArray();

    internal static TabletFileEntry[] Read(GuideSet catalog,GuideFile file)
    {
        if(!catalog.Target.Tablet||!ReferenceEquals(catalog.Selected(file.Id),file)||
           Handbook.FileOrigin(catalog,file) is not {} source)return [];
        return Read(source,file);
    }

    internal static TabletFileEntry[] Read(Firmware target,GuideFile file)
    {
        if(!target.Tablet||file.Bundled||file.Values.Length!=31||
            !target.Same(file.CatalogFamily??file.ArchiveTarget)||
            file.ArchiveTarget!=null&&!target.Same(file.ArchiveTarget)||
            FileTrace.Read(file).Trace is not {} trace)return [];
        return Columns.Select(ReadEntry).ToArray();

        TabletFileEntry ReadEntry(int i)
        {
            char mark=trace.Sources[i];
            string value=file.Values[i];
            if(mark is 'p' or 'b'&&!FieldReading.Empty(value)&&value!=Handbook.Absent&&value!=Handbook.Hidden)
            {
                string source=mark=='b'?"Для этой платы":"В профиле";
                if(i==26&&Handbook.Center(trace) is {} service)
                    return new(i,service.Lookup,source,service.Details,true);
                return new(i,value,source,i is 27 or 28?"Показан тип записи без полного номера.":"",true);
            }
            if(value!=Handbook.Hidden&&mark!='?'&&value!="Неизвестно")
            {
                if(FieldSupport.Companion(trace,i) is {} fact)
                    return new(i,fact.Value,fact.Source,fact.Note,false){PathOverride=fact.Path};
                if(trace.SimRules?.GetValueOrDefault(i) is {Length:>0} option)
                    return new(i,option,"Для части SIM","Совпадение условий с вашей SIM не проверялось.",false)
                        {PathOverride="OverrideConfiguration → "+FieldReading.Rules[i].Key};
            }
            if(i==25&&trace.Conditional[2] is {Length:>0} options)
                return new(i,options=="*"?"Несколько APN":options.Replace(","," / "),"По типу сети",
                    "Для MMS перечислены отдельные варианты APN.",false){PathOverride="apns → configuration → type-mask 4"};
            if(value==Handbook.Hidden||mark=='?'||value=="Неизвестно")
                return new(i,"Запись особого формата","Проверка файла","Исходный текст не выводится.",false);
            string reason=i==25&&(trace.Tags.Contains("blank4")||trace.Tags.Contains("empty4"))
                ?"Для MMS имя APN пустое":FieldSupport.Absence(trace,i,FieldReading.Rules[i].Missing);
            return new(i,reason,"Проверено в файле","",false);
        }
    }
}
