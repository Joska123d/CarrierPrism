using Avalonia;
using Avalonia.Controls;
using CarrierPrism.Transfer;
using System.Text.Json;

namespace CarrierPrism;

public sealed partial class MainWindow
{
    internal ReferenceFeed Updates {get;set;}=ReferenceFeed.GitHub;
    CancellationTokenSource? feedJob;
    GuideAsset? availableAsset,pendingAsset;
    FeedError? feedError;
    bool checkedFeed,fetchingData;
    void ClearFeed()
    {
        availableAsset=pendingAsset=null;
        feedError=null;checkedFeed=fetchingData=false;
    }
    void StopFeed()
    {
        ClearFeed();
        if(feedJob is not {} job)return;
        feedJob=null;
        ++transferRevision;
        readingPack=false;
        job.Cancel();
    }
    internal async Task CheckReference(bool download=false)
    {
        if(page!=4||closed||pending!=null||ReferenceBusy)return;
        var item=download?availableAsset:null;
        if(download&&item==null)return;
        string token=saved.Token;
        int id=++transferRevision;
        using var cancel=new CancellationTokenSource();
        if(!download)ClearFeed();
        feedError=null;transferIssue=null;feedJob=cancel;
        readingPack=true;fetchingData=download;Build();
        bool Current()=>!closed&&page==4&&id==transferRevision&&ReferenceEquals(feedJob,cancel);
        try
        {
            if(item==null)
            {
                var reply=await Updates.Check(cancel.Token);
                if(Current()){checkedFeed=true;availableAsset=reply;}
            }
            else
            {
                var candidate=await Task.Run(()=>Updates.Download(item,token,cancel.Token));
                if(Current()){pending=candidate;pendingAsset=item;}
            }
        }
        catch(Exception ex)when(ex is not OutOfMemoryException)
        {
            if(Current())feedError=ex switch {
                FeedFailure fail=>fail.Error,Rejected=>FeedError.Incompatible,
                JsonException=>FeedError.Unexpected,_=>FeedError.Unavailable};
        }
        finally
        {
            if(Current()){readingPack=false;feedJob=null;fetchingData=false;Build();}
        }
    }
    Control FeedPanel()
    {
        string title=T("Обновление справочника","Guide updates");
        string hint=T("По кнопке Cross проверяет выпуски на GitHub. Модель, история и файлы остаются на компьютере. Скачивание и замена набора требуют отдельных подтверждений.",
            "Check GitHub releases on request. Your model, history and files stay on this computer. Download and replacement each require your confirmation.");
        Button button;
        if(feedJob!=null)
        {
            title=fetchingData?T("Получаю справочник…","Downloading the guide…"):T("Проверяю GitHub…","Checking GitHub…");
            button=ActionButton(T("Остановить","Stop"),()=>{StopFeed();feedError=FeedError.Cancelled;Build();});
        }
        else
        {
            button=ActionButton(T("Проверить на GitHub","Check GitHub"),()=>_=CheckReference());
            if(feedError!=null)
            {
                title=feedError switch{
                    FeedError.Quota=>T("GitHub ограничил запросы. Повтори позже.","GitHub has limited requests. Try again later."),
                    FeedError.Unexpected=>T("Не удалось подтвердить адрес или сведения о выпуске.","The release address or details could not be verified."),
                    FeedError.Checksum=>T("Размер или SHA-256 не совпадает с выпуском.","Size or SHA-256 does not match the release."),
                    FeedError.TooLarge=>T("Размер файла выходит за допустимые пределы.","File size is outside the accepted range."),
                    FeedError.Cancelled=>T("Проверка остановлена","Check stopped"),
                    FeedError.Incompatible=>T("Этот набор не прошёл проверку формата и строк.","This set did not pass the format and row checks."),
                    _=>T("Нет ответа от GitHub","GitHub did not respond")};
                hint=T("Набор не менялся. Можно работать без интернета или выбрать локальный файл.",
                    "The saved set is unchanged. You can continue offline or choose a local file.");
            }
            else if(checkedFeed)
            {
                if(availableAsset is not {} item)
                    title=T("Подходящего выпуска на GitHub пока нет","No compatible release found on GitHub");
                else if(item.Digest==saved.Active?.Sha256||(item.Version==ReferenceFeed.Included&&saved.Active==null))
                {
                    title=T($"Справочник {item.Version} уже доступен",$"Guide {item.Version} is available here");
                    hint=T("Более свежего набора не найдено. Файл повторно не загружался.",
                        "No newer set was found. The file was not downloaded again.");
                }
                else
                {
                    title=T($"Справочник {item.Version} · {item.Bytes/1048576d:N1} МиБ",$"Guide {item.Version} · {item.Bytes/1048576d:N1} MiB");
                    hint=T("Сначала откроется просмотр. Проверь дату и состав перед заменой. Встроенный архив останется на месте.",
                        "You will see a preview. Check the date and contents before replacing your set. The built-in archive is preserved.");
                    button=ActionButton(T("Скачать и проверить","Download and verify"),()=>_=CheckReference(true),true);
                }
            }
        }
        button.Margin=new(12,0,0,0);
        return Box(Row("*,Auto",Stack(6,Text(title,16,Ink,true),Text(hint,14,Muted)),button),16,Surface);
    }
}
