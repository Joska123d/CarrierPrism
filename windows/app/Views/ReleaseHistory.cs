using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    ReleaseDiff? chosenPair;
    ActionButton pickPair=null!,leavePair=null!;
    readonly TextBlock pairNotice=Body("",13.5,"Warning");
    bool comparingPair;

    // Keep the two headings readable and keyboard accessible even when
    // comparing archives in reverse or when there were no changed entries.
    void PairLinks(ReleaseDiff pair,Firmware prior)
    {
        releaseTotals.Inlines.Clear();
        void Link(Firmware target)
        {
            string title=SystemTitle(target);
            var link=new System.Windows.Documents.Hyperlink{
                ToolTip="Открыть каталог · "+title,Focusable=true};
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"AccentInk");
            System.Windows.Automation.AutomationProperties.SetName(link,"Открыть каталог "+title);
            link.Click+=(_,_)=>{
                if(ReferenceEquals(pair,chosenPair)&&current==Section.Releases&&
                   releaseTotals.IsVisible&&releaseTotals.Inlines.Contains(link)&&
                   !busy&&checking==null&&!sheet.Active&&!closing&&!waitingForClose)
                    _=ShowRelease(null,target);
            };
            releaseTotals.Inlines.Add(link);
            link.Inlines.Add(new System.Windows.Documents.Run(title));
        }
        Link(prior);
        releaseTotals.Inlines.Add(new System.Windows.Documents.Run("  →  "));
        Link(pair.Target);
    }

    void ClearPair()
    {
        chosenPair=null;
        pairNotice.Text="";
        pairNotice.Show(false);
        firstChange=0;
        releaseQuery.Clear();
        ShowChanges();
    }

    IosChoice[] HistoryChoices(PhoneModel model)=>
        (releases.GetValueOrDefault(model.Product)??[]).DistinctBy(x=>x.Build).ToArray();

    void PickPair()
    {
        if(WatchModel is not {} model||checking!=null||busy||closing||sheet.Active)return;
        var choices=HistoryChoices(model);
        if(choices.Length<2)
        {
            sheet.Explain("Нужны два выпуска",LocalOnly?OfflinePairHint:"Подключитесь к интернету и обновите список. "+RepeatCheck);
            return;
        }
        IosChoice? Find(Firmware? item)=>item==null?null:choices.FirstOrDefault(x=>x.Build==item.Build&&x.Version==item.Version);
        var to=Find(chosenPair?.Target)??Find(feed?.Target)??choices.FirstOrDefault(x=>x.Channel=="stable")??choices[0];
        var from=Find(chosenPair?.Baseline)??Find(CompareFrom(model));
        if(from==null||from==to)from=choices.FirstOrDefault(x=>x!=to&&x.Channel=="stable")??choices.First(x=>x!=to);
        var content=Stack(Text(model.Label,16,"Ink",true,true));
        content.Put(Body(LocalOnly?"Здесь только каталоги, найденные на ПК при запуске. Перед сравнением программа проверит оба файла.":
            "Сравните каталоги одной модели. Если каталога нет на компьютере, программа запросит его в интернете. Данные устройства и план установки не изменятся.").Pad(0,6));
        ComboBox Pick(string label,IosChoice selected)
        {
            content.Put(Text(label,13,"Secondary",true).Pad(0,15,0,6));
            var box=content.Put(Picker(label));
            box.ItemTemplate=(DataTemplate)FindResource(model.SystemName+"Choice");
            box.ItemsSource=choices;
            box.SelectedItem=selected;
            return box;
        }
        var left=Pick("Исходный выпуск "+model.SystemName,from);
        var right=Pick("Сравнить с выпуском "+model.SystemName,to);
        var warning=content.Put(Body("Выберите разные сборки.",13,"Warning").Pad(1,8));
        var reverse=content.Put(Btn("Поменять местами",()=>{(left.SelectedItem,right.SelectedItem)=(right.SelectedItem,left.SelectedItem);},
            "swap","QuietButton").Pad(0,9));
        reverse.HorizontalAlignment=HorizontalAlignment.Left;
        var go=Btn("Сравнить",()=>{
            if(!sheet.Active||left.SelectedItem is not IosChoice a||right.SelectedItem is not IosChoice b||a.Build==b.Build)return;
            sheet.Dismiss();
            Firmware Select(IosChoice x)=>new(model.Product,model.Hardware,x.Version,x.Build);
            _=ComparePair(model,Select(a),Select(b));
        },"compare","Primary");
        void Validate()
        {
            bool same=left.SelectedItem is not IosChoice a||right.SelectedItem is not IosChoice b||a.Build==b.Build;
            warning.Show(same);go.IsEnabled=reverse.IsEnabled=!same;
        }
        left.SelectionChanged+=(_,_)=>Validate();
        right.SelectionChanged+=(_,_)=>Validate();
        Validate();
        sheet.ShowContent("Сравнить выпуски",content,[Btn("Отмена",sheet.Dismiss),go],"compare",540,focus:go);
    }

    async Task ComparePair(PhoneModel model,Firmware from,Firmware to,bool localPair=false)
    {
        if(WatchModel!=model||busy||checking!=null||versionRequest!=null||closed||closing||waitingForClose||!ready)return;
        if(!Fits(model,from)||!Fits(model,to)||from.Build==to.Build)return;
        using var cts=new CancellationTokenSource();
        var worker=releaseWorker=CreateFilesWorker();
        checking=cts;checkingBasis=CompareFrom(model);runningCheck=ReleaseCheck.Manual;comparingPair=true;
        bool Live()=>checking==cts&&!cts.IsCancellationRequested&&!closed&&!closing&&WatchModel==model;
        if(!localPair)ClearPair();
        else pairNotice.Text="";
        releaseStep.Text="Сравниваем "+SystemTitle(from)+" и "+SystemTitle(to)+"…";
        RenderReleases();Motion.Spin(releaseIcon,true);
        try
        {
            var progress=new Progress<Notification>(ev=>{
                if(Live()&&ev.Type=="progress")
                    releaseStep.Text="Сравниваем "+SystemTitle(from)+" и "+SystemTitle(to)+(ev.Bytes>0?"   ·   "+SizeString(ev.Bytes):"…");
            });
            var result=await worker.Call<ReleaseDiff>("changes",new{target=to,baseline=from,history=true,watch=FocusNames(to),localPair},progress,cts.Token);
            if(!Live())return;
            if(result?.Matches(from,to,true)!=true)
                throw new InvalidOperationException("Не удалось подтвердить выбранные сборки.");
            chosenPair=result;
            if(!localPair){firstChange=0;releaseQuery.Clear();}
        }
        catch(Exception ex)
        {
            if(!Live())return;
            pairNotice.Text=localPair?RText("Файлы не удалось проверить заново. Показаны предыдущие результаты. ",
                    "Could not check the files again. The previous results are shown. ")+ExplainError(ex):
                "Сравнение не завершено. "+ExplainError(ex);
            Record(pairNotice.Text,"warn");
            RememberProblem(SupportReport.Failure("changes",to,ex));
        }
        finally
        {
            if(worker is AdapterClient c)await c.DisposeAsync();
            if(checking==cts)
            {
                comparingPair=false;checking=null;releaseWorker=null;checkingBasis=null;
                if(!closed&&!closing)
                {
                    Motion.Spin(releaseIcon,false);
                    RenderReleases();
                    if(current==Section.Releases&&chosenPair!=null)releaseTotals.BringIntoView();
                    if(releasePending)TryPendingRelease();
                    TryRefreshVersions();
                }
            }
        }
    }
}
