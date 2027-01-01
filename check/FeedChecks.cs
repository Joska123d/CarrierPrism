using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CarrierPrism;
using CarrierPrism.Transfer;

// Replies are deterministic, use an in-memory handler, and never reach a network.
internal static class FeedChecks
{
    internal sealed class Mock:HttpMessageHandler
    {
        internal readonly List<Uri> Calls=[];
        internal readonly Queue<Func<CancellationToken,Task<HttpResponseMessage>>> Answers=new();
        internal void Send(HttpStatusCode code,byte[] content,string? uri=null)=>Answers.Enqueue(_=>{
            var r=new HttpResponseMessage(code){Content=new ByteArrayContent(content)};
            if(uri!=null)r.Headers.Location=new Uri(uri,UriKind.RelativeOrAbsolute);
            return Task.FromResult(r);
        });
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)
        {
            if(req.RequestUri==null||req.Method!=HttpMethod.Get||req.Headers.Authorization!=null||
                req.Headers.Contains("Cookie")||req.Content!=null||req.RequestUri.Scheme!="https")throw new InvalidDataException("privacy");
            Calls.Add(req.RequestUri);
            return Answers.Dequeue()(cancel);
        }
    }
    static int passed;
    static void Check(bool ok,string reason)
    {
        if(!ok)throw new InvalidDataException("Feed: "+reason);
        passed++;
    }
    static void Refused(Func<object?> call,string note)
    {
        try{call();}
        catch(Exception ex)when(ex is FeedFailure or Rejected or JsonException or OperationCanceledException){passed++;return;}
        throw new InvalidDataException("Accepted "+note);
    }
    static byte[] Index(GuideAsset a,bool draft=false,bool preview=false,string? url=null,string? tag=null,int copies=1)=>
        JsonSerializer.SerializeToUtf8Bytes(new object[]{
            new{tag_name="v99.0.0",draft=false,prerelease=false},
            new{tag_name=tag??a.Tag,draft,prerelease=preview,assets=Enumerable.Range(0,copies)
                .Select(_=>new{name=a.FileName,state="uploaded",digest="sha256:"+a.Digest.ToLowerInvariant(),
                browser_download_url=url??a.FileUrl.AbsoluteUri,size=a.Bytes})}
        });
    public static void Run(string root)
    {
        var bytes=File.ReadAllBytes(Path.Combine(root,"Pair.cprx"));
        var entry=new GuideAsset(new(8,14,2),bytes.Length,ReferencePack.Hash(bytes));
        var index=Index(entry);
        var mock=new Mock();
        using var client=new HttpClient(mock);
        var network=new ReferenceFeed(client);
        Check(ReferenceFeed.Select(index)==entry,"reading release");
        Check(ReferenceFeed.Select(Index(entry,draft:true))==null&&ReferenceFeed.Select(Index(entry,preview:true))==null,"skip non-release");
        foreach(var bad in new[]{"v8.14.2","cross-v8.14.2+local","cross-v08.14.2","cross-v8.14","cross-v8.14.2.0","cross-v8.14.0"})
            Check(ReferenceFeed.Select(Index(entry,tag:bad))==null,"ignored "+bad);
        Refused(()=>ReferenceFeed.Select("{"u8.ToArray()),"truncated metadata");
        Refused(()=>ReferenceFeed.Select("[{\"tag_name\":\"a\",\"tag_name\":\"b\"}]"u8.ToArray()),"duplicate field");
        Refused(()=>ReferenceFeed.Select(Index(entry,copies:2)),"ambiguous asset");
        Refused(()=>ReferenceFeed.Select(Index(entry,url:"https://github.com/elsewhere/wrong")),"other release");
        Refused(()=>ReferenceFeed.Select(Index(entry with {Digest="123"})),"no digest");
        Refused(()=>ReferenceFeed.Select(Index(entry with {Bytes=ReferencePack.Limit+1})),"oversized");
        mock.Send(HttpStatusCode.OK,index);
        Check(network.Check(default).GetAwaiter().GetResult()==entry&&mock.Calls.Count==1&&
            mock.Calls[0].AbsolutePath=="/repos/Joska123d/CarrierPrism/releases","only metadata");
        mock.Send(HttpStatusCode.TooManyRequests,[]);
        Refused(()=>network.Check(default).GetAwaiter().GetResult(),"quota");
        const string cdn="https://release-assets.githubusercontent.com/package/data";
        mock.Send(HttpStatusCode.Found,[],cdn);
        Refused(()=>network.Check(default).GetAwaiter().GetResult(),"redirected index");
        Candidate Read()=>network.Download(entry,"state",default).GetAwaiter().GetResult();
        foreach(var address in new[]{"/external","http://release-assets.githubusercontent.com/file",
            "https://release-assets.githubusercontent.com.example.net/data","https://user@release-assets.githubusercontent.com/file",
            "https://release-assets.githubusercontent.com:9443/file","https://example.net/file"})
        {
            mock.Send(HttpStatusCode.Found,[],address);Refused(Read,"unexpected redirect");
        }
        mock.Send(HttpStatusCode.Found,[],cdn);mock.Send(HttpStatusCode.Found,[],cdn);Refused(Read,"redirect chain");
        foreach(byte[] wrong in new[]{bytes[..^1],bytes.Append((byte)0).ToArray(),new byte[bytes.Length]})
        {
            mock.Send(HttpStatusCode.OK,wrong);
            Refused(Read,"wrong payload");
        }
        var invalid=new byte[bytes.Length];
        mock.Send(HttpStatusCode.OK,invalid);
        Refused(()=>network.Download(entry with{Digest=ReferencePack.Hash(invalid)},"",default).GetAwaiter().GetResult(),"matching asset, invalid CPRX");
        mock.Send(HttpStatusCode.Found,[],cdn);mock.Send(HttpStatusCode.OK,bytes);
        var item=Read();
        Check(item.Info?.Count==2&&item.Token=="state"&&item.Info.Sha256==entry.Digest,"review only");
        Check(mock.Answers.Count==0,"requests match");
        var dir=Directory.CreateTempSubdirectory("CrossFeed-");
        var store=new ReferenceStore(dir.FullName);
        var window=new MainWindow(dir.FullName){Updates=network};
        void Pump(){Dispatcher.UIThread.RunJobs();window.UpdateLayout();Dispatcher.UIThread.RunJobs();}
        void Wait(Task task)
        {
            for(int i=0;i<2000&&!task.IsCompleted;i++){Pump();Thread.Sleep(3);}
            if(!task.IsCompleted)throw new TimeoutException("Feed UI");
            task.GetAwaiter().GetResult();Pump();
        }
        void Click(string caption)
        {
            var b=window.GetVisualDescendants().OfType<Button>().Single(x=>x.IsEnabled&&x.Content as string==caption);
            b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Pump();
        }
        string Text()=>string.Join(' ',window.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text));
        try
        {
            int before=mock.Calls.Count;
            window.Show();Pump();window.Navigate(4,false,true);Pump();
            Check(before==mock.Calls.Count,"open offline");
            mock.Send(HttpStatusCode.OK,index);
            Wait(window.CheckReference());
            Check(mock.Calls.Count==before+1&&Text().Contains("8.14.2")&&window.PendingReference==null&&!File.Exists(store.StatePath),"no auto-download");
            mock.Send(HttpStatusCode.OK,bytes);Wait(window.CheckReference(true));
            Check(window.PendingReference?.Count==2&&!File.Exists(store.StatePath)&&Text().Contains("SHA-256"),"verified preview");
            Click("Отмена");
            Check(!File.Exists(store.StatePath)&&window.PendingReference==null,"cancel preview");
            mock.Answers.Enqueue(t=>Task.Delay(Timeout.Infinite,t).ContinueWith<HttpResponseMessage>(_=>throw new OperationCanceledException(t),TaskScheduler.Default));
            var hang=window.CheckReference();Pump();Click("Остановить");Wait(hang);
            Check(!window.ReferenceBusy&&Text().Contains("остановлена")&&!File.Exists(store.StatePath),"stop");
            var gate=new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Answers.Enqueue(_=>gate.Task);
            var delayed=window.CheckReference();Pump();window.Navigate(2,false,true);Pump();
            gate.SetResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(index)});
            Wait(delayed);window.Navigate(4,true,true);Pump();
            Check(!window.ReferenceBusy&&window.PendingReference==null&&!Text().Contains("8.14.2"),"stale response");
            mock.Send(HttpStatusCode.OK,index);Wait(window.CheckReference());
            mock.Send(HttpStatusCode.OK,bytes);Wait(window.CheckReference(true));
            Wait(window.ApplyReference());
            Check(store.Load().Active?.Sha256==entry.Digest&&window.CurrentReference?.Count==2,"explicit acceptance");
            window.Navigate(4,true,true);Pump();
            mock.Send(HttpStatusCode.OK,index);Wait(window.CheckReference());
            Check(Text().Contains("not downloaded again"),"already active");
            mock.Send(HttpStatusCode.Forbidden,[]);Wait(window.CheckReference());
            Check(store.Load().Active?.Sha256==entry.Digest&&Text().Contains("limited requests"),"preserved on failure");
            Wait(window.OpenPrevious());Wait(window.ApplyReference());
            Check(store.Load().Active==null&&window.CurrentReference==null,"restore");
            Check(mock.Answers.Count==0,"no hidden requests");
        }
        finally
        {
            window.Close();
            if(File.Exists(store.StatePath))File.Delete(store.StatePath);
            dir.Delete();
        }
        Console.WriteLine($"OK {passed} update checks");
    }
}
