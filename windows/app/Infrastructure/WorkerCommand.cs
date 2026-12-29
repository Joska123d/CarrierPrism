using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace CarrierSelector;

// Keep the exact UTF-8 byte budget in sync with cs_service.requests.
// The reader counts the end of line. No part of a rejected command is sent.
internal static class WorkerCommand
{
    const int Limit=1024*1024;
    static readonly JsonSerializerOptions Options=new(JsonFormat.Options)
    {
        Encoder=JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    internal static ArrayBufferWriter<byte> Encode(long id,string method,object args,bool? offline=null)
    {
        var buffer=new ArrayBufferWriter<byte>();
        using(var json=new Utf8JsonWriter(buffer,new JsonWriterOptions { Encoder=Options.Encoder }))
        {
            if(offline.HasValue)JsonSerializer.Serialize(json,new{id,method,args,offline=offline.Value},Options);
            else JsonSerializer.Serialize(json,new{id,method,args},Options);
        }
        if(buffer.WrittenCount>=Limit)
        {
            buffer.Clear();
            throw new AdapterException("size",method=="settings"
                ?"Слишком большой список избранного. Сократите его и снова сохраните настройки."
                :"Слишком много данных для одного запроса. Выберите меньше профилей и повторите.");
        }
        buffer.GetSpan(1)[0]=(byte)'\n';
        buffer.Advance(1);
        return buffer;
    }
}
