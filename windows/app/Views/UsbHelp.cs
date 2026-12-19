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

    void AddServiceCheck(StackPanel host)
    {
        var body=Stack();
        host.Put(Card(body,15,"Subtle",12,null).Pad(0,14,0,6));
        body.Put(Text("Apple Mobile Device Service",14.5,"Ink",true,true));
        var state=body.Put(Text("Проверяем службу в Windows…",14,"Secondary",true,true).Pad(0,4));
        var hint=body.Put(Body("",13.5,"Secondary").Pad(0,6));
        var links=body.Put(new WrapPanel());
        const string usb="https://support.apple.com/ru-ru/108643";
        const string amds="https://support.apple.com/ru-ru/102347";
        BookAction(links,"Подключение по USB",()=>OpenProject(usb),"external").Hint(usb);
        BookAction(links,"Служба для iTunes",()=>OpenProject(amds),"external").Hint(amds);
        body.Put(Body("Обе инструкции откроются на сайте Apple. Проверка не меняет службы и драйверы Windows.",12.6).Pad(0,8));
        _=ShowServiceStatus(state,hint);
    }

    async Task ShowServiceStatus(TextBlock state,TextBlock hint)
    {
        var status=await AppleService.Check();
        // These controls belong only to this dialog. A late reply cannot touch
        // the connection indicator or replace a newer read or confirmation.
        if(closed||closing)return;
        (state.Text,hint.Text)=AppleService.Explain(status);
        state.Ink(status==AppleService.State.Running?"Good":status==AppleService.State.Unknown?"Secondary":"Warning");
    }
}
