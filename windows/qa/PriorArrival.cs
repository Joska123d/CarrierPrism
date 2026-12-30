#if QA
using System.Windows.Controls;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task VerifyPriorArrival(Demo fake,Func<int,Task> wait)
    {
        Navigate(Section.Recovery);
        await wait(180);
        var original=connected!;
        int reads=fake.readAttempts;
        var keep=plan.ToArray();
        var report=new ReadOne.Response(ReadOne.Failure.None,
            new HistoryBySlot.Record(AssignmentHistory.Entry.Plan,HistoryBySlot.Scope.Group,[]));
        string TextInCard()=>string.Join(" ",BookVisual<TextBlock>(sheet).Select(x=>x.Text));
        ActionButton Open()=>BookVisual<ActionButton>(sheet).Single(x=>x.Name=="AssignmentReport");
        ShowAssignments();await wait(160);
        var old=Open();
        int calls=0;
        var pending=new TaskCompletionSource<ReadOne.Response?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ReadOne.Response?> Pick(Func<bool> active){calls++;return pending.Task;}
        var first=WithReport(old,Pick);
        await WithReport(old,Pick);
        Lab.Require(calls==1&&programFileDialog,"only one file read can be in flight");
        pending.SetResult(null);await first;
        Lab.Require(!programFileDialog&&Open()==old,"cancel restores original comparison without loading");
        await WithReport(old,_=>throw new UnauthorizedAccessException("SYNTHETIC_DETAIL_NEVER_SHOW"));
        await wait(140);
        Lab.Require(sheet.Active&&!programFileDialog&&TextInCard().Contains("Проверьте доступ")&&
            !TextInCard().Contains("SYNTHETIC_DETAIL"),"denied retry hides local exception and unlocks picker");
        sheet.Dismiss();await wait(165);
        ShowAssignments();await wait(155);
        old=Open();pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        first=WithReport(old,Pick);
        Locale.SetLanguage("en");await wait(90);Locale.SetLanguage("ru");await wait(105);
        pending.SetResult(report);await first;await wait(120);
        Lab.Require(Open()==old&&!programFileDialog,"returned language cannot resurrect an abandoned result");
        pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        first=WithReport(old,Pick);sheet.Dismiss();await wait(150);ShowAssignments();await wait(145);
        var replacement=Open();pending.SetResult(report);await first;
        Lab.Require(Open()==replacement&&old!=replacement&&!programFileDialog,"a reopened pane is not owned by the earlier request");
        pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        first=WithReport(replacement,Pick);connected=original with{};
        pending.SetResult(report);await first;await wait(185);
        var layout=TextInCard();
        Lab.Require(layout.Contains("Тогда")&&layout.Contains("Нет актуального чтения")&&!layout.Contains("MegaFon_ru"),
            "USB replacement while importing keeps historical data only");
        sheet.Dismiss();await wait(160);connected=original;
        ShowAssignments();await wait(155);
        await WithReport(Open(),_=>Task.FromResult<ReadOne.Response?>(report));await wait(160);
        layout=TextInCard();
        Lab.Require(layout.Contains("Тогда")&&layout.Contains("Сейчас")&&!layout.Contains("Нет актуального чтения"),
            "unchanged context keeps current and historical sections distinct");
        Lab.Require(reads==fake.readAttempts&&keep.SequenceEqual(plan)&&!writing&&!programFileDialog&&calls==4,
            "no USB read, residual action or plan change in history race");
        sheet.Dismiss();
    }
}
#endif
