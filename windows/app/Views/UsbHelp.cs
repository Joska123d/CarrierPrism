using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static ActionButton UsbHelpButton(Action open)
    {
        var button=Btn("Диагностика USB",open,"device","SecondaryButton",16);
        button.HorizontalAlignment=HorizontalAlignment.Left;
        return button.Hint("Состояние службы Apple в Windows и помощь с подключением");
    }

#if QA
    Func<Task<AppleService.State>> readService=AppleService.Check;
#else
    static Task<AppleService.State> readService()=>AppleService.Check();
#endif

    Func<Task> AddServiceCheck(StackPanel host,ActionButton copy,SupportReport report)
    {
        var body=Stack();
        host.Put(Card(body,15,"Subtle",12,null).Pad(0,14,0,6));
        body.Put(Text("Apple Mobile Device Service",14.5,"Ink",true,true));
        var state=body.Put(Text("Проверяем службу в Windows…",14,"Secondary",true,true).Pad(0,4));
        var hint=body.Put(Body("",13.5,"Secondary").Pad(0,6));
        var links=body.Put(new WrapPanel());
        const string usb="https://support.apple.com/ru-ru/108643";
        const string amds="https://support.apple.com/ru-ru/102347";
        var check=BookAction(links,"Проверить службу",null,"refresh");
        check.Hint("Обновить состояние в Windows без обращения к iPhone или iPad");
        bool Active()=>!closed&&!closing&&sheet.Owns(host)&&sheet.OwnsCommand(copy);
        BookAction(links,"Помощь с USB",()=>{if(Active())OpenProject(usb);},"external").Hint(usb);
        BookAction(links,"Служба iTunes",()=>{if(Active())OpenProject(amds);},"external").Hint(amds);
        body.Put(Body("Проверка не меняет службы и драйверы. Сводка для 4PDA содержит статус службы и обезличенные сведения о подключении.",12.6).Pad(0,8));
        // All controls and the baseline report belong to this dialog only.
        // A late answer cannot affect another connection, the journal, or
        // a dialog that has since been reopened for a different device.
        bool pending=false;
        async Task RefreshService()
        {
            if(pending||!Active())return;
            pending=true;
            check.IsEnabled=copy.IsEnabled=false;
            copy.Tag=null;
            SetButton(copy,CopyTitle,"copy");
            copy.Hint("Дождитесь проверки службы");
            hint.Text="";
            state.Text="Проверяем службу в Windows…";
            state.Ink("Secondary");
            AppleService.State status;
            try{status=await readService();}
            catch(Exception){status=AppleService.State.Unknown;}
            if(!Active())return;
            (state.Text,hint.Text)=AppleService.Explain(status);
            state.Ink(status==AppleService.State.Running?"Good":status==AppleService.State.Unknown?"Secondary":"Warning");
            var updated=report.WithService(status);
            copy.Tag=updated;
            copy.Hint(updated.Text);
            check.IsEnabled=copy.IsEnabled=true;
            pending=false;
        }
        check.Click+=async(_,_)=>await RefreshService();
        return RefreshService;
    }
}
