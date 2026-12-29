namespace CarrierSelector;

// Scope of a paragraph written by the guide author, not proof of package
// integrity, a carrier entitlement, device compatibility or availability.
internal enum AdviceScope { Tablet, Missing, Unread, Unstudied, Different, OtherVersion, Example, Equivalent, Archive }

internal static class GuideScope
{
    internal static bool Reviewed(this AdviceScope scope)=>scope is AdviceScope.Example or AdviceScope.Equivalent;

    internal static AdviceScope Resolve(Firmware? target,GuideFile? file,string? specific=null)
    {
        if(target?.Tablet==true)return AdviceScope.Tablet;
        if(file==null)return AdviceScope.Missing;
        if(file.Values.Length!=Handbook.Examples.Fields.Length||file.Values.All(f=>string.IsNullOrWhiteSpace(f)||f=="Нет данных"))
            return AdviceScope.Unread;
        if(ArchiveStory.FromArchive(file)&&file.ArchiveTarget?.Same(target)==true)return AdviceScope.Archive;
        var source=Handbook.Reference(target);
        var known=source?.Selected(file.Id);
        if(known==null)return AdviceScope.Unstudied;
        if(!known.Values.AsSpan().SequenceEqual(file.Values)||known.International!=file.International||
           known.AirplaneCalls!=file.AirplaneCalls||known.DeviceEvidence!=file.DeviceEvidence||
           (known.VoiceModes==null)!=(file.VoiceModes==null)||
           !known.VoiceModes.AsSpan().SequenceEqual(file.VoiceModes))
            return AdviceScope.Different;
        // Generic notes were written for versions 73.0/74.0. Other versions
        // require an explicit entry. A package title alone is not a version.
        if(specific?.Contains('@')==true
            ?!StringComparer.Ordinal.Equals(specific,file.ReleaseId)
            :file.Version is not ("73.0" or "74.0"))return AdviceScope.OtherVersion;
        return source!.Match==null?AdviceScope.Example:AdviceScope.Equivalent;
    }

    internal static AdviceScope ForNote(Firmware? target,GuideFile? file)=>
        Resolve(target,file,file!=null&&Handbook.Manual.Notes.ContainsKey(file.ReleaseId)?file.ReleaseId:null);

    internal static string Reason(this AdviceScope scope)=>scope switch
    {
        AdviceScope.Tablet=>"У iPad свой набор параметров мобильных данных.",
        AdviceScope.Missing=>"Точный вариант в этом каталоге не найден.",
        AdviceScope.Unread=>"Сначала прочитайте параметры этого пакета.",
        AdviceScope.Archive=>"В архиве показаны настройки файлов. Отдельной рекомендации для этой сборки нет.",
        AdviceScope.Unstudied=>"В гиде нет точного примера для этой модели, сборки и источника.",
        AdviceScope.Different=>"Параметры отличаются от примера для этой сборки.",
        AdviceScope.OtherVersion=>"Совет из гида относится к другой версии пакета.",
        AdviceScope.Equivalent=>"Для этой сборки использован сверенный пример из другой прошивки.",
        _=>"Параметры соответствуют примеру для этой модели и сборки."
    };
}
