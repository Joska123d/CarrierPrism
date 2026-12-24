using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    const string ReferenceAdvice="Для этой сборки не хватает контрольных данных. Проверьте подключение к интернету и повторите загрузку. До сверки с Apple установка этих профилей недоступна.";

    void AddTransferProblems(StackPanel report,FailureItem[] issues,Action summary)
    {
        // Group the whole result before limiting visible text. A later error
        // can require different action from a long run of identical failures.
        var groups=issues.GroupBy(x=>(x.Kind,Body:x.Kind=="reference"?ReferenceAdvice:x.Reason)).ToArray();
        bool more=issues.Length>14||groups.Length>8;
        foreach(var group in groups.Take(8))
        {
            var sample=group.Take(more?3:14).ToArray();
            int hidden=group.Count()-sample.Length;
            string title=string.Join(", ",sample.Select(f=>f.Title))+(hidden>0?$" и ещё {hidden}":"");
            report.Put(Text(title,14,"Ink",true,true).Pad(0,14));
            report.Put(Body(group.Key.Body,13.5).Pad(0,4));
            Record(title+" · "+group.Key.Body,"error");
        }
        if(!more)return;
        if(groups.Length>8)report.Put(Body($"Показано 8 причин из {groups.Length}.").Pad(0,9));
        report.Put(Btn($"Все ошибки ({issues.Length})",()=>
        {
            if(sheet.Active&&report.IsVisible&&report.IsEnabled)ShowTransferProblems(issues,summary);
        },"search","SecondaryButton").Pad(0,12));
    }

    void ShowTransferProblems(FailureItem[] items,Action back)
    {
        const int pageSize=12;
        var body=Stack();
        var list=Stack();
        var status=Text("",13.5,"Secondary",true,true);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var filtered=items;
        int first=0;
        bool Active()=>sheet.Active&&body.IsVisible&&body.IsEnabled;
        var prev=Btn("Назад").NameAs("Предыдущая страница");
        var next=Btn("Вперёд").NameAs("Следующая страница");
        var done=Btn("К результату",()=>{if(Active())back();},style:"Primary");
        void Draw(int start)
        {
            first=start;
            prev.IsEnabled=first>0;
            int end=Math.Min(filtered.Length,first+pageSize);
            next.IsEnabled=end<filtered.Length;
            status.Text=end==0?"Совпадений нет":$"Показано {first+1}–{end} из {filtered.Length}";
            list.Children.Clear();
            for(int i=first;i<end;i++)
            {
                var item=filtered[i];
                list.Put(Text(item.Title,14,"Ink",true,true).Pad(0,13));
                list.Put(Body(item.Reason,13.5,"Secondary").Pad(0,4));
            }
            if(Ui.Parent<ScrollViewer>(body) is {} view)
            {
                SmoothScroll.Cancel(view);
                view.ScrollToTop();
            }
        }
        void Move(int step)
        {
            if(!Active()||first+step<0||first+step>=filtered.Length)return;
            Draw(first+step);
            if(!next.IsEnabled)prev.Focus();
            else if(!prev.IsEnabled)next.Focus();
        }
        prev.Click+=(_,_)=>Move(-pageSize);
        next.Click+=(_,_)=>Move(pageSize);
        body.Put(Search("Название пакета или причина",out var field,value=>
        {
            string q=value.Trim();
            filtered=q.Length==0?items:items.Where(x=>
                x.Title?.Contains(q,StringComparison.OrdinalIgnoreCase)==true||
                x.Reason?.Contains(q,StringComparison.OrdinalIgnoreCase)==true).ToArray();
            Draw(0);
        }));
        field.IsUndoEnabled=false;
        body.Put(status.Pad(0,12));
        body.Put(list);
        Draw(0);
        sheet.ShowContent("Ошибки загрузки",body,[prev,next,done],"warning",600,query:field,height:625);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,()=>
        {
            if(Active())field.Focus();
        });
    }
}
