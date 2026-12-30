using System.Text.Json;
namespace CarrierSelector;

// Be deliberately stricter for standalone analysis than the application's
// best-effort preview. Unknown extensions may change the meaning of a record.
internal static class StrictEvidence
{
    static bool Text(JsonElement obj,string key,bool optional)
    {
        if(!obj.TryGetProperty(key,out var value))return optional;
        if(optional&&value.ValueKind==JsonValueKind.Null)return true;
        return value.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(value.GetString());
    }
    internal static HistoryBySlot.Record? Read(string leaf,ReadOnlyMemory<byte> bytes)
    {
        try
        {
            var evidence=HistoryBySlot.Parse(leaf,bytes.Span);
            if(evidence.Context==HistoryBySlot.Scope.Rejected||evidence.UnknownFields)return null;
            if(bytes.Span.StartsWith("\uFEFF"u8))bytes=bytes[3..];
            using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions
                {AllowDuplicateProperties=false,MaxDepth=12});
            var top=document.RootElement;
            if(leaf=="result.json")
            {
                var installation=top.GetProperty("installation");
                if(!Text(installation,"log_error",true))return null;
                if(installation.TryGetProperty("nr_data_verified",out var nr)&&
                    nr.ValueKind is not (JsonValueKind.False or JsonValueKind.True))return null;
            }
            if(leaf=="journal.json")
            {
                foreach(string field in new[]{"source","link","exported"})
                    if(!Text(top,field,false))return null;
                if(!Text(top,"operation_error",true))return null;
            }
            return evidence;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or
            ArgumentException or KeyNotFoundException or FormatException or OverflowException)
        {return null;}
    }
}
