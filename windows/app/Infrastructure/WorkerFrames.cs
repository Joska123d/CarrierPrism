using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// One reader per redirected process. Frame length is bounded, even without
// a terminator. A complete JSON value without its LF is not a receipt.
internal sealed class WorkerFrames(Stream input,int maxBytes=32*1024*1024)
{
    readonly byte[] chunk=new byte[16384];
    int begin,end;
    static readonly JsonSerializerOptions WireOptions=new(JsonFormat.Options)
    {
        AllowDuplicateProperties=false,
        NumberHandling=System.Text.Json.Serialization.JsonNumberHandling.Strict
    };

    // Each adapter owns its own reader. Retain at most one moderate buffer,
    // never a large one-off inventory or a shared pool of device replies.
    const int ReuseLimit=512*1024;
    byte[] scratch=[];
    // Decode the final payload as the requested type once. A missing
    // value is not a successful receipt, including for value types.
    internal sealed class Reply<T>:Notification
    {
        bool supplied;
        public T? Data{get;init{field=value;supplied=true;}}
        internal T Result()=>supplied&&Data is not null?Data:throw new InvalidDataException();
    }

    internal Task<Reply<T>> Next<T>(long expected)=>Consume(Parse<T>,expected);

    // All consumers must detach from the input before returning. Only the
    // consumed part of chunk can be wiped, since the next line may follow it.
    internal async Task<T> Consume<T>(Func<ReadOnlyMemory<byte>,long,T> decode,long expected=0)
    {
        byte[] buffer=scratch;
        int used=0;
        try
        {
            while(true)
            {
                if(begin==end)
                {
                    begin=0;
                    end=await input.ReadAsync(chunk.AsMemory(),CancellationToken.None).ConfigureAwait(false);
                    if(end==0)throw new EndOfStreamException();
                }
                int lf=Array.IndexOf(chunk,(byte)'\n',begin,end-begin);
                int size=(lf<0?end:lf)-begin;
                var piece=chunk.AsMemory(begin,size);
                begin=lf<0?end:lf+1;
                try
                {
                    if(size>maxBytes-used)throw new InvalidDataException();
                    if(lf>=0&&used==0)return decode(piece,expected);
                    if(used+size>buffer.Length)
                    {
                        int capacity=(int)Math.Min(maxBytes,Math.Max(chunk.Length*2,buffer.LongLength*2));
                        var larger=new byte[Math.Max(capacity,used+size)];
                        buffer.AsSpan(0,used).CopyTo(larger);
                        buffer.AsSpan(0,used).Clear();
                        buffer=larger;
                        if(buffer.Length<=ReuseLimit)scratch=buffer;
                    }
                    piece.Span.CopyTo(buffer.AsSpan(used));
                    used+=size;
                }
                finally{piece.Span.Clear();}
                if(lf>=0)return decode(buffer.AsMemory(0,used),expected);
            }
        }
        finally{buffer.AsSpan(0,used).Clear();}
    }

#if QA
    internal int Retained=>scratch.Length;
    internal bool Cleared=>!scratch.AsSpan().ContainsAnyExcept((byte)0);
    internal Task<ReadOnlyMemory<byte>> Read()=>
        Consume<ReadOnlyMemory<byte>>(static (bytes,_)=>bytes.ToArray());
#endif

    internal static Reply<T> Parse<T>(ReadOnlyMemory<byte> frame,long expected)
    {
        var msg=JsonSerializer.Deserialize<Reply<T>>(frame.Span,WireOptions);
        if(msg==null||msg.Id!=expected||msg.Type is not
           ("final" or "confirm" or "log" or "progress" or "items" or "outline" or "reconnect"))
            throw new InvalidDataException();
        if(msg.Type=="final"&&msg.Success)_=msg.Result();
        if(msg.Type=="confirm"&&!ConfirmationCheck.Complete(msg))throw new InvalidDataException();
        return msg;
    }
}
