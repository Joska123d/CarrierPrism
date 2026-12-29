using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace CarrierSelector;

// One serial operations channel. Progress, cancellation and approval travel independently
// of UI selection. Never replay a command, including after a broken pipe.
internal sealed partial class AdapterClient(bool filesOnly,bool offline=false,NetworkMode? network=null) : IAdapter
{
    internal bool LockedOffline {get;}=offline;
    internal NetworkMode Network {get;}=network??new();
    internal bool Offline=>LockedOffline||Network.Local;
    readonly SemaphoreSlim activity=new(1,1);
    readonly SemaphoreSlim output=new(1,1);
    // A previous process may finish reporting after the replacement starts.
    // Keep diagnostics scoped to a single worker. Never echo arbitrary stderr.
    private sealed class BootStatus { public volatile string? Code; }
    private BootStatus boot=new();
    Process? process;
    WorkerFrames? frames;
    long sequence;
    volatile bool closing;
    volatile bool inWrite;
    Task? shutdown;
    readonly object lifetime=new();
    // At most one process can be active. A command awaits retirement before
    // releasing activity. Window shutdown must also join an earlier retirement.
    Task<int?>? retiring;
    private Task<int?> Retire(bool protect)
    {
        lock(lifetime)
        {
            if(process is not {} old)return retiring??Task.FromResult<int?>(null);
            process=null;
            frames=null;
            return retiring=Task.Run(()=>Close(old,protect));
        }
    }

    private (Process,WorkerFrames,long) Start(bool changing)
    {
        lock(lifetime)
        {
            var active=StartLocked();
            retiring=null;
            inWrite=changing;
            return (active,frames!,Interlocked.Increment(ref sequence));
        }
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
        if(LockedOffline)start.Environment["CARRIER_CDN_OFFLINE"]="1";
        var current=boot=new BootStatus();
#if QA
        if(filesOnly&&Environment.GetEnvironmentVariable("TEST_MODE")=="adapterlife")
            start.ArgumentList[0]="--lab-pipe";
        // The isolated lab denies networking by default. Propagate its one
        // explicit offline bit, never any of its configurable search paths.
        if(filesOnly&&Environment.GetEnvironmentVariable("CARRIER_CDN_OFFLINE")=="1")
            start.Environment["CARRIER_CDN_OFFLINE"]="1";
        if(!filesOnly)Lab.UseVirtualTransport(start);
#endif
        var child=Process.Start(start)??throw new IOException();
        child.ErrorDataReceived+=(_,e)=>{
            if(e.Data?.StartsWith("ADAPTER:",StringComparison.Ordinal)==true)
                 current.Code=TestCode(e.Data[8..].Trim());
        };
        process=child;
        frames=new WorkerFrames(child.StandardOutput.BaseStream);
        child.BeginErrorReadLine();
        return child;
    }

    private async Task<bool> Send(Process p,long id,string method,object args)
    {
        var encoded=WorkerCommand.Encode(id,method,args,Offline);
        await output.WaitAsync().ConfigureAwait(false);
        try
        {
            if(closing||p.HasExited)throw new EndOfStreamException();
            var input=p.StandardInput.BaseStream;
            await input.WriteAsync(encoded.WrittenMemory).ConfigureAwait(false);
            await input.FlushAsync().ConfigureAwait(false);
            return true;
        }
        finally{encoded.Clear();output.Release();}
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
    // been cancelled. Keep a hard inactivity limit outside the worker.
    // Local settings use atomic replace. No device write is timed out here.
    // The local startup handshake must finish before the window can offer a
    // retry. Bound a silent Python import or library read as well as USB.
    static bool IsTimedRead(string method)=>method is "probe" or "read" or "settings" or "hello" or "health" or "app_release";
    internal static async Task<T> Reader<T>(Task<T> line, string method,
        CancellationToken stopDeadline, int readSeconds=90)
    {
        bool timed=IsTimedRead(method);
        if(!timed && !(stopDeadline.CanBeCanceled && CanRetireOnStop(method)))
            return await line.ConfigureAwait(false);
        var inactivity=timed?TimeSpan.FromSeconds(method switch {
            "probe"=>15,"settings"=>Math.Min(12,readSeconds),"app_release"=>Math.Min(30,readSeconds),
            _=>readSeconds}):Timeout.InfiniteTimeSpan;
        try {return await line.WaitAsync(inactivity,stopDeadline).ConfigureAwait(false);}
        catch(Exception ex) when(ex is TimeoutException || ex is OperationCanceledException && stopDeadline.IsCancellationRequested)
        {
            // Closing the specific worker will release its outstanding pipe read.
            _=line.ContinueWith(t=>{_=t.Exception;},CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
            throw new TimeoutException();
        }
    }

    // Limit only the time AFTER an explicit stop of a file operation. Sending
    // another progress frame must never renew this allowance. Never force a
    // device command, a confirmed import or a deletion through this path.
    internal static bool CanRetireOnStop(string method)=>method is
        "download" or "originals" or "catalog" or "disk" or "compare_original" or "archive_check"
        or "updates" or "rollback" or "return_files";

    public async Task<T> Call<T>(string method,object? args=null,IProgress<Notification>? stream=null,CancellationToken cancel=default)
    {
        await activity.WaitAsync(cancel).ConfigureAwait(false);
        bool changing=method is "bind" or "reset" or "restore" or "apply" or "delete" or "delete_profiles";
        try
        {
            var (p,reader,id)=await Task.Run(()=>Start(changing),cancel).ConfigureAwait(false);
            // Progress may reset the inactivity timer, never the deadline after Stop.
            var grace=IsTimedRead(method)?2500:CanRetireOnStop(method)?8000:0;
            using var retire=cancel.CanBeCanceled&&grace>0?new CancellationTokenSource():null;
            using var limit=retire==null?default:cancel.Register(()=>retire.CancelAfter(grace));
            cancel.ThrowIfCancellationRequested();
            // A large request can fill stdin before we receive the first frame.
            // Send Stop only after the full command, preserving request order.
            await Reader(Send(p,id,method,args??new{}),method,retire?.Token??default).ConfigureAwait(false);
            using var registration=cancel.Register(()=>_=Stop(p,id));
            for(;;)
            {
                if(retire is {IsCancellationRequested:true})throw new TimeoutException();
                var msg=await Reader(reader.Next<T>(id),method,retire?.Token??default).ConfigureAwait(false);
#if QA
                if(method is "news" or "changes" or "catalog" or "download")Lab.FileProgress(msg);
#endif
                if(msg.Type=="final")
                {
                    // Only a completed command can relinquish an unresponsive
                    // observation thread. All receipts and locks are settled.
                    if(msg.Renew)await Retire(changing&&!msg.Success).ConfigureAwait(false);
                    if(!msg.Success) throw new AdapterException(msg.Code,msg.Message);
                    var result=msg.Result();
                    if(method=="read"&&(result is not CatalogData catalog||!catalog.ConsistentRead()))
                        throw new InvalidDataException("Не удалось подтвердить сеанс чтения USB.");
                    return result;
                }
                if(msg.Type=="confirm" && stream is null)await Answer(id,msg.Nonce,false).ConfigureAwait(false);
                else stream?.Report(msg);
            }
        }
        catch(TimeoutException) when(IsTimedRead(method))
        {
            await Retire(false).ConfigureAwait(false);
            if(cancel.IsCancellationRequested)throw new OperationCanceledException(cancel);
            if(method=="settings")throw new AdapterException("timeout",
                "Не удалось подтвердить сохранение. Проверьте параметры при следующем запуске.");
            if(method is "hello" or "health")throw new AdapterException("timeout",
                "Модуль запуска не ответил вовремя. Проверьте доступ к папке программы и повторите запуск.");
            if(method=="app_release")throw new AdapterException("timeout",
                "Не удалось получить ответ от GitHub. Повторите проверку позже.");
            throw new AdapterException("usb_timeout",
                "Служба USB не ответила вовремя. Разблокируйте устройство и обновите данные. Сеанс USB будет открыт заново.");
        }
        catch(TimeoutException) when(cancel.IsCancellationRequested&&CanRetireOnStop(method))
        {
            await Retire(false).ConfigureAwait(false);
            if(method is "updates" or "rollback" or "return_files")
                throw new AdapterException("stopped_files","Проверка остановлена. На устройство ничего не отправлено. Повторите чтение по USB.");
            throw new AdapterException("stopped_files","Загрузка или проверка не ответила на отмену. Обновите кеш выбранной сборки.");
        }
        catch(AdapterException){throw;}
        catch(OperationCanceledException){throw;}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or InvalidOperationException
                or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            int? exit=await Retire(changing).ConfigureAwait(false);
            if(method is "delete" or "delete_profiles")
                throw new AdapterException("storage","Связь с хранилищем прервалась. Проверьте кеш перед повторным удалением.");
            throw Failure(changing,boot.Code,exit);
        }
        finally{inWrite=false;activity.Release();}
    }

    internal static string TestCode(string? code)=>code switch
    {
        "access" or "integrity" or "redirect" or "path" or "temp-path" or "runtime-clr" or "space" or "file-busy"=>code,
        _=>"runtime"
    };
    internal static AdapterException Failure(bool changing,string? cause,int? exit)
    {
        if(changing)return new("unknown",
            "Связь прервана. Результат неизвестен. Проверьте устройство и журнал, прежде чем продолжать.");
        string code=exit==unchecked((int)0x80131506)?"runtime-clr":TestCode(cause);
        return new(code,code switch
        {
            "space"=>Startup.SpaceHelp,
            "file-busy"=>Startup.LockedHelp,
            "access"=>Startup.AccessHelp,
            "integrity"=>"Не прошла проверка файлов. Заново распакуйте исходный ZIP в чистую папку. Сохраните прежнюю Data отдельно.",
            "redirect"=>Startup.RedirectHelp,
            "temp-path"=>Startup.TemporaryHelp,
            "path"=>"Путь к файлам слишком длинный. Распакуйте ZIP ближе к корню локального диска.",
            "runtime-clr"=>"Встроенный модуль завершился с кодом 0x80131506. Сохраните Data. Проверьте запуск из новой папки и укажите код в сообщении на 4PDA.",
            _=>"Не удалось открыть встроенный модуль. Проверьте доступ к папке Data и перезапустите приложение."
        });
    }

    private async Task<int?> Close(Process p,bool changing)
    {
        try
        {
            // The input pipe must not be disposed during a write. If the
            // child has stopped reading, let termination break the pipe first.
            if(output.Wait(0))
            {
                try {p.StandardInput.Close();} catch (Exception ex) when(ex is IOException or InvalidOperationException) { }
                finally {output.Release();}
            }
            using var wait=new CancellationTokenSource(changing?2000:1600);
            try{await p.WaitForExitAsync(wait.Token).ConfigureAwait(false);return p.ExitCode;}
            catch(OperationCanceledException) when(!changing)
            {
                if(!p.HasExited)p.Kill(false);
                // Termination is asynchronous. Let the OS release worker
                // handles before the next refresh attempts to use the cache.
                using var killed=new CancellationTokenSource(2000);
                try{await p.WaitForExitAsync(killed.Token).ConfigureAwait(false);return p.ExitCode;}
                catch(OperationCanceledException){}
            }
            catch(OperationCanceledException) { } // No forced shutdown during a write.
        }
        catch(Exception ex) when(ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally{p.Dispose();}
        return null;
    }

    // Cancel, completion and window shutdown can race. They all join the
    // same close, including while the process is still reacting to EOF.
    internal Task ShutdownAsync()
    {
        lock(lifetime)
        {
            if(shutdown!=null)return shutdown;
            closing=true;
            return shutdown=Retire(inWrite);
        }
    }
    public ValueTask DisposeAsync()=>new(ShutdownAsync());
}
