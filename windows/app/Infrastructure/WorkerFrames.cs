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
    // Consecutive rich inventories can exceed the normal buffer. Keep at
    // most a weak reference to one cleared spill block per reader, so the
    // next large answer can reuse it without pinning a large object in idle
    // sessions or putting private replies into a process-wide pool.
    const int SpillLimit=4*1024*1024;
    WeakReference<byte[]>? spill;
    byte[] Grow(int size)
    {
        if(size<=ReuseLimit)return scratch=new byte[size];
        if(size>SpillLimit)return new byte[size];
        if(spill!=null&&spill.TryGetTarget(out var prior)&&prior.Length>=size)return prior;
        var buffer=new byte[size];
        if(spill==null)spill=new(buffer);
        else spill.SetTarget(buffer);
        return buffer;
    }

    // Decode the final payload as the requested type once. A missing
    // value is not a successful receipt, including for value types.
    internal sealed class Reply<T>:Notification
    {
        bool supplied;
        public T? Data{get;init{field=value;supplied=true;}}
        internal bool HasData=>supplied;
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
                        var larger=Grow(Math.Max(capacity,used+size));
                        buffer.AsSpan(0,used).CopyTo(larger);
                        buffer.AsSpan(0,used).Clear();
                        buffer=larger;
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
        if(msg==null||expected<=0||msg.Id!=expected||msg.Code==null||msg.Message==null)
            throw new InvalidDataException();
        if(msg.Type=="final")
        {
            if(msg.Success!=(msg.Code.Length==0)||msg.Success!=msg.HasData)throw new InvalidDataException();
            if(msg.Success)
            {
                var result=msg.Result();
                if(result is DeviceProbe probe&&!probe.Consistent()||
                   result is ReturnInventory inventory&&!inventory.Consistent()||
                   result is CatalogData {Observation:{} observed} catalog&&
                   (!observed.Consistent()||observed.Matched&&!catalog.Ready))
                    throw new InvalidDataException();
            }
            return msg;
        }
        // Progress is posted asynchronously to WPF. A malformed update must
        // be rejected here, before a dispatcher callback can consume it.
        if(msg.Success||msg.HasData||msg.Renew||msg.Code.Length!=0)throw new InvalidDataException();
        bool valid=msg.Type switch
        {
            "confirm"=>ConfirmationCheck.Complete(msg),
            "log"=>msg.Text!=null,
            "progress"=>msg.Phase!=null&&msg.Label!=null&&msg.Key!=null&&
                msg.Done>=0&&msg.Total>=0&&(msg.Total==0||msg.Done<=msg.Total)&&
                msg.Bytes>=0&&msg.Failures>=0&&msg.Verified>=0,
            "items"=>msg.Items is {Length:>0 and <=18} items&&
                items.All(x=>x is {State:"saved"}&&ConfirmationCheck.Identifier(x.Key,32))&&
                items.DistinctBy(x=>x.Key,StringComparer.Ordinal).Count()==items.Length,
            "outline"=>msg.Outline!=null,
            "reconnect"=>!string.IsNullOrEmpty(msg.Phase)&&msg.Label!=null&&msg.Remaining>=0,
            _=>false
        };
        if(!valid)throw new InvalidDataException();
        return msg;
    }
}
