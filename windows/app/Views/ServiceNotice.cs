using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Informational only. The value comes from the file or a labelled example.
    // The host is deliberately plain text. No browser, DNS lookup or probe.
    static Border ServiceNotice(string value,string line="",bool compact=false)
    {
        var grid=Cols(compact?-1:0,compact?0:-1);
        if(!compact)grid.Put(Box("globe","Accent","Tint",32,17).Pad(0,0,11));
        var text=grid.Put(Stack(),compact?0:1);
        var label=(line.Length==0?"":line+" · ")+Handbook.Server;
        text.Put(Text(label,12.7,"Secondary",true,true));
        text.Put(Text(value,14.4,Handbook.HasServer(value)?"AccentInk":"Ink",true,true).Pad(0,3));
        if(!compact)text.Put(Body(Handbook.ServerNotice(value),12.8,"Secondary").Pad(0,4));
        var card=Card(grid,compact?10:13,"Subtle",12,null);
        card.Hint(Handbook.Tip(Handbook.Server));
        return card;
    }
}
