// Read-only supplement for the CarrierPrism 8.13.1 CarrierSIM history reader.
// A record describes an event in the past. No cross-file or present-SIM identity is inferred.
using System.Text.Json;
using Existing = CarrierSelector.AssignmentHistory;
using Kind = CarrierSelector.AssignmentHistory.Entry;

namespace CarrierSelector;

internal static class HistoryBySlot
{
    internal enum Scope { Rejected, FileRows, OneOldSlot, Group, Unspecified, StageOnly }
    internal enum Finding
    {
        Planned, RemovalIntended, NoRemovalPlanned,
        RecordedMatch, ObservedWithoutTarget, NotVerified, Different, NoSelection,
        IncompleteOperation, IncompleteLog, BeforeRollback, UnknownFormat
    }
    internal sealed record Row(int HistoricalSlot, Finding State, string? Expected, string? Selected,
        bool Hidden);
    internal sealed record Record(Kind Event, Scope Context, Row[] Rows, bool UnknownFields=false);

    // Data must be an unchanged in-memory copy from the original guarded picker.
    // No disk or device access, no arbitrary strings in the returned model.
    internal static Record Parse(string name, ReadOnlySpan<byte> original)
    {
        if(original.Length>Existing.Limit) return Rejected(Kind.TooLarge);
        byte[] copy=original.ToArray();
        try
        {
            var known=Existing.Parse(name,copy);
            if(known.Type is Kind.Unsupported or Kind.Unreadable or Kind.TooLarge)
                return Rejected(known.Type);
            ReadOnlyMemory<byte> data=copy;
            if(data.Span.StartsWith("\uFEFF"u8)) data=data[3..];
            using var doc=JsonDocument.Parse(data,new JsonDocumentOptions
                {AllowDuplicateProperties=false,MaxDepth=12});
            var top=doc.RootElement;
            if(name=="journal.json")
            {
                bool extra=Extra(top,"schema","target","phase","payload_hash","udid_hash","complete",
                    "source","link","exported","requires_recovery","books_restored","recovered_by",
                    "operation_error");
                // Even a recovery marked successful does not identify a SIM.
                if(top.TryGetProperty("recovered_by",out var by)&&string.IsNullOrWhiteSpace(by.GetString()))
                    return Rejected(Kind.Unsupported);
                return new(known.Type,Scope.StageOnly,[],extra);
            }
            if(known.Type is Kind.RemovePlan or Kind.NoRemoval)
            {
                if(!top.TryGetProperty("sims",out var sims))return new(known.Type,Scope.Unspecified,[]);
                if(sims.ValueEquals("all"))return new(known.Type,Scope.Group,[]);
                int slot=sims.ValueEquals("1")?1:2;
                return new(known.Type,Scope.OneOldSlot,
                    [new(slot,known.Type==Kind.RemovePlan?Finding.RemovalIntended:Finding.NoRemovalPlanned,
                        null,null,false)]);
            }
            var rows=new List<Row>();
            bool plan=known.Type==Kind.Plan;
            var installation=plan?default:top.GetProperty("installation");
            bool unknown=!plan&&Extra(installation,"ipcc_installation_completed","log_error","nr_data_verified");
            bool incomplete=!plan&&!installation.GetProperty("ipcc_installation_completed").GetBoolean();
            bool logError=!plan&&installation.TryGetProperty("log_error",out var error)
                &&error.ValueKind!=JsonValueKind.Null;
            foreach(var item in top.GetProperty("slots").EnumerateArray())
            {
                int slot=item.GetProperty("slot").ValueEquals("kOne")?1:2;
                string? expected=item.GetProperty(plan?"bundle":"expected").GetString();
                string? selected=plan?null:item.GetProperty("selected").GetString();
                // Use canonical whitelist values from 8.13.1. Hidden rows never lose their slot.
                string? safeExpected=Known(expected,known),safeSelected=Known(selected,known);
                bool hidden=(expected!=null&&safeExpected==null)||(selected!=null&&safeSelected==null);
                var state=plan?Finding.Planned:
                    known.Type==Kind.Rollback?Finding.BeforeRollback:
                    unknown?Finding.UnknownFormat:
                    incomplete?Finding.IncompleteOperation:
                    logError?Finding.IncompleteLog:
                    selected==null?Finding.NoSelection:
                    !item.GetProperty("verified").GetBoolean()?Finding.NotVerified:
                    expected==null?Finding.ObservedWithoutTarget:
                    expected!=selected?Finding.Different:Finding.RecordedMatch;
                rows.Add(new(slot,state,safeExpected,safeSelected,hidden));
            }
            return new(known.Type,Scope.FileRows,rows.OrderBy(r=>r.HistoricalSlot).ToArray(),unknown);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or
            ArgumentException or KeyNotFoundException or FormatException or OverflowException)
        {return Rejected(Kind.Unsupported);}
        finally{Array.Clear(copy);}
    }

    static bool Extra(JsonElement element,params ReadOnlySpan<string> allowed)
    {
        foreach(var k in element.EnumerateObject())if(!allowed.Contains(k.Name))return true;
        return false;
    }
    static string? Known(string? raw,Existing.Summary summary)
    {
        if(raw==null)return null;
        return summary.Packages.FirstOrDefault(x=>raw==x+".bundle");
    }
    static Record Rejected(Kind kind)=>new(kind,Scope.Rejected,[]);

    internal static string Describe(Record record,bool en)
    {
        string T(string ru,string english)=>en?english:ru;
        if(record.Context==Scope.Rejected)
            return T("Запись не удалось проверить. Выберите один исходный файл.",
                "Could not verify the record. Select one original file.");
        var lines=new List<string>();
        // History screen also displays the existing localized event heading.
        if(record.Context==Scope.StageOnly)
            lines.Add(T("Журнал описывает один этап. К какой SIM он относится, неизвестно.",
                "The journal describes one stage. Its SIM is unknown."));
        if(record.Context==Scope.Group)
            lines.Add(T("Общий план. Для отдельных SIM результат не указан.",
                "Group plan. There is no outcome for individual SIMs."));
        if(record.Context==Scope.Unspecified)
            lines.Add(T("В плане нет номера слота. Определить линию нельзя.",
                "This plan does not specify a slot. The line cannot be identified."));
        if(record.UnknownFields)
            lines.Add(T("Часть полей незнакома. Для вывода о результате сведений недостаточно.",
                "Some fields are unfamiliar. There is not enough information to determine the outcome."));
        foreach(var r in record.Rows)
        {
            var explanation=r.State switch
            {
                Finding.Planned=>T("План назначения. Сведений о выполнении нет.","Assignment planned. Execution is unknown."),
                Finding.RemovalIntended=>T("План снятия привязки. Результат неизвестен.","Removal planned. Outcome unknown."),
                Finding.NoRemovalPlanned=>T("Снятие не планировалось.","No removal was planned."),
                Finding.RecordedMatch=>T("В файле выбранный пакет совпал с ожидаемым.","Selected and expected packages matched in this record."),
                Finding.ObservedWithoutTarget=>T("Ожидаемый пакет не указан. Сравнить нельзя.","No expected package was recorded. Cannot compare."),
                Finding.NotVerified=>T("Проверка пакета не подтверждена.","Package check was not confirmed."),
                Finding.Different=>T("Пакеты различались, несмотря на отметку о проверке.","Packages differed despite the verification flag."),
                Finding.NoSelection=>T("В файле нет сведений о выбранном пакете.","No selection was recorded."),
                Finding.IncompleteOperation=>T("Завершение установки в файле не подтверждено.","The file does not confirm that installation finished."),
                Finding.IncompleteLog=>T("В записи отмечена ошибка журнала. Итог неизвестен.","The record indicates a log error. Outcome unknown."),
                Finding.BeforeRollback=>T("Данные до отката. Результат после отката неизвестен.","Before rollback. The subsequent result is unknown."),
                _=>T("Результат не определён.","Outcome unknown.")
            };
            lines.Add($"{T("Слот в файле","Slot in file")} {r.HistoricalSlot} · {explanation}");
            if(r.Expected!=null)lines.Add(T("Ожидался · ","Expected · ")+r.Expected);
            if(r.Selected!=null)lines.Add(T("Указан в файле · ","Recorded · ")+r.Selected);
            if(r.Hidden)lines.Add(T("Неизвестные названия скрыты.","Unrecognized names are hidden."));
        }
        lines.Add(T("Это история. Совпадение слота с нынешней SIM и снятие AirLift не подтверждены. Для сравнения нужно отдельное чтение по USB.",
            "This is history. The current SIM and the removal of AirLift are not confirmed. A separate USB reading is needed for comparison."));
        return string.Join(Environment.NewLine,lines);
    }
}
