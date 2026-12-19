using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// One serial operations channel. Progress, cancellation and approval travel independently
// of UI selection. Never replay a command, including after a broken pipe.
internal sealed class AdapterClient(bool filesOnly) : IAdapter
{
    readonly SemaphoreSlim activity=new(1,1);
    readonly SemaphoreSlim output=new(1,1);
    // A previous process may finish reporting after the replacement starts.
    // Keep diagnostics scoped to a single worker. Never echo arbitrary stderr.
    private sealed class BootStatus { public volatile string? Code; }
    private BootStatus boot=new();
    Process? process;
    long sequence;
    volatile bool closing;
    volatile bool inWrite;
    readonly object lifetime=new();
    private Process? Detach()
    {
        lock(lifetime)
        {
            var old=process;
            process=null;
            return old;
        }
    }

    private Process Start()
    {
        lock(lifetime)return StartLocked();
    }
    private Process StartLocked()
    {
        if(closing)throw new ObjectDisposedException(nameof(AdapterClient));
        if(process is { HasExited:false })return process;
        process?.Dispose();
        var exe=Environment.ProcessPath!;
        var root=Path.GetDirectoryName(exe)!;
        var start=new ProcessStartInfo(exe)
        {
            WorkingDirectory=root, UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        start.ArgumentList.Add(filesOnly?"--adapter-files":"--adapter");
        foreach(var key in start.Environment.Keys.Where(k=>k.StartsWith("PYTHON",StringComparison.OrdinalIgnoreCase)||
               k.StartsWith("CARRIER_CDN_",StringComparison.OrdinalIgnoreCase)||k.StartsWith("_PYI_",StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        if(filesOnly)start.Environment["USBMUXD_SOCKET_ADDRESS"]="127.0.0.1:0";
        var current=boot=new BootStatus();
#if QA
        if(filesOnly&&Environment.GetEnvironmentVariable("TEST_MODE") is "actualversions" or "actualclean" or "actualreleaseoffline")
            start.Environment["CARRIER_CDN_OFFLINE"]="1";
        if(!filesOnly)Lab.UseVirtualTransport(start);
#endif
        var child=Process.Start(start)??throw new IOException();
        child.ErrorDataReceived+=(_,e)=>{
            if(e.Data?.StartsWith("ADAPTER:",StringComparison.Ordinal)==true)
                 current.Code=TestCode(e.Data[8..].Trim());
        };
        process=child;
        child.BeginErrorReadLine();
        return child;
    }

    private async Task Send(Process p,long id,string method,object args)
    {
        string encoded=JsonSerializer.Serialize(new{id,method,args},JsonFormat.Options);
        await output.WaitAsync().ConfigureAwait(false);
        try
        {
            if(p.HasExited)throw new EndOfStreamException();
            await p.StandardInput.WriteLineAsync(encoded).ConfigureAwait(false);
            await p.StandardInput.FlushAsync().ConfigureAwait(false);
        }
        finally{output.Release();}
    }

    public async Task Answer(long id,string nonce,bool approved)
    {
        if(process is not {} p || id!=Interlocked.Read(ref sequence))return;
        try {await Send(p,id,"answer",new{nonce,approved}).ConfigureAwait(false);}
        catch(Exception ex) when(ex is IOException or InvalidOperationException) { }
    }
    private async Task Stop(Process p,long id)
    {
        try{await Send(p,id,"stop",new{}).ConfigureAwait(false);}
        catch(Exception ex) when(ex is IOException or InvalidOperationException) { }
    }

    // A USB driver may not return from a read, even after the coroutine has
    // been cancelled. Keep a hard inactivity limit outside the worker. No
    // write operation is ever subject to this rule.
    internal static async Task<string?> Reader(Task<string?> line, string method,
        CancellationToken cancel, int readSeconds=90, int stopMilliseconds=2500)
    {
        if(method is not ("probe" or "read"))return await line.ConfigureAwait(false);
        using var deadline=new CancellationTokenSource();
        deadline.CancelAfter(TimeSpan.FromSeconds(method=="probe"?15:readSeconds));
        using var reg=cancel.Register(()=>deadline.CancelAfter(stopMilliseconds));
        try {return await line.WaitAsync(deadline.Token).ConfigureAwait(false);}
        catch(OperationCanceledException) when(deadline.IsCancellationRequested)
        {
            // Closing the specific worker will release its outstanding pipe read.
            _=line.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
            throw new TimeoutException();
        }
    }

    public async Task<T> Call<T>(string method,object? args=null,IProgress<Notification>? stream=null,CancellationToken cancel=default)
    {
        await activity.WaitAsync(cancel).ConfigureAwait(false);
        bool changing=method is "bind" or "reset" or "restore" or "apply" or "delete";
        try
        {
            var p=await Task.Run(Start,cancel).ConfigureAwait(false);
            long id=Interlocked.Increment(ref sequence);
            inWrite=changing;
            await Send(p,id,method,args??new{}).ConfigureAwait(false);
            using var registration=cancel.Register(()=>_ = Stop(p,id));
            for(;;)
            {
                string? line=await Reader(p.StandardOutput.ReadLineAsync(),method,cancel).ConfigureAwait(false);
                if(line is null || line.Length>32*1024*1024)throw new EndOfStreamException();
                var msg=JsonSerializer.Deserialize<Notification>(line,JsonFormat.Options)??throw new InvalidDataException();
                if(msg.Id!=id)throw new InvalidDataException();
                if(msg.Type=="final")
                {
                    // Only a completed command can relinquish an unresponsive
                    // observation thread. All receipts and locks are settled.
                    if(msg.Renew && changing && Detach() is {} spent)
                        await Close(spent,false).ConfigureAwait(false);
                    if(!msg.Success) throw new AdapterException(msg.Code,msg.Message);
                    return msg.Data.Deserialize<T>(JsonFormat.Options)??throw new InvalidDataException();
                }
                if(msg.Type=="confirm" && stream is null)await Answer(id,msg.Nonce,false).ConfigureAwait(false);
                else stream?.Report(msg);
            }
        }
        catch(TimeoutException) when(method is "probe" or "read")
        {
            if(Detach() is {} spent)await Close(spent,false).ConfigureAwait(false);
            if(cancel.IsCancellationRequested)throw new OperationCanceledException(cancel);
            throw new AdapterException("usb_timeout",
                "Служба USB не ответила вовремя. Разблокируйте устройство и обновите данные. Сеанс USB будет открыт заново.");
        }
        catch(AdapterException){throw;}
        catch(OperationCanceledException){throw;}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or InvalidOperationException
                or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            var p=Detach();
            int? exit=p==null?null:await Close(p,changing).ConfigureAwait(false);
            throw Failure(changing,boot.Code,exit);
        }
        finally{inWrite=false;activity.Release();}
    }

    internal static string TestCode(string? code)=>code switch
    {
        "access" or "integrity" or "redirect" or "path" or "runtime-clr"=>code,
        _=>"runtime"
    };
    internal static AdapterException Failure(bool changing,string? cause,int? exit)
    {
        if(changing)return new("unknown",
            "Связь прервана. Результат неизвестен. Проверьте устройство и журнал, прежде чем продолжать.");
        string code=exit==unchecked((int)0x80131506)?"runtime-clr":TestCode(cause);
        return new(code,code switch
        {
            "access"=>"Нет доступа к файлам программы. Перенесите распакованную папку в место, где можно сохранять файлы.",
            "integrity"=>"Не прошла проверка файлов. Заново распакуйте исходный ZIP в чистую папку. Сохраните прежнюю Data отдельно.",
            "redirect"=>"Папка Data или часть пути перенаправлена. Распакуйте ZIP в обычную локальную папку без ссылок.",
            "path"=>"Путь к файлам слишком длинный. Распакуйте ZIP ближе к корню локального диска.",
            "runtime-clr"=>"Встроенный модуль завершился с кодом 0x80131506. Сохраните Data. Проверьте запуск из новой папки и укажите код в сообщении на 4PDA.",
            _=>"Не удалось открыть встроенный модуль. Проверьте доступ к папке Data и перезапустите приложение."
        });
    }

    private static async Task<int?> Close(Process p,bool changing)
    {
        try
        {
            try {p.StandardInput.Close();} catch (Exception ex) when(ex is IOException or InvalidOperationException) { }
            using var wait=new CancellationTokenSource(changing?2000:1600);
            try{await p.WaitForExitAsync(wait.Token).ConfigureAwait(false);return p.ExitCode;}
            catch(OperationCanceledException) when(!changing)
            {
                if(!p.HasExited)p.Kill(false);
            }
            catch(OperationCanceledException) { } // No forced shutdown during a write.
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally{p.Dispose();}
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        closing=true;
        var p=Detach();
        if(p!=null)await Close(p,inWrite).ConfigureAwait(false);
    }
}
