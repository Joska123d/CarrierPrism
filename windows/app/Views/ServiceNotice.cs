using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void ShowPlanServers(StackPanel panel,IEnumerable<(string Slot,string? Host)> values)
    {
        // Even when the address is absent, keep its SIM labels visible.
        foreach(var group in values.GroupBy(x=>x.Host,StringComparer.Ordinal))
        {
            string lines=string.Join(" и ",group.Select(x=>Slot(x.Slot)));
            if(group.Key is {} server)
                panel.Put(ServiceNotice(server,lines).Pad(0,0,0,12));
            else
                panel.Put(Body(lines+" · Адрес сервера проверки услуг станет доступен после чтения пакета.",13).Pad(0,0,0,12));
        }
    }

    // Informational only. The value comes from the file or a labelled example.
    // The host is deliberately plain text. No browser, DNS lookup or probe.
    static Border ServiceNotice(string value,string line="",bool compact=false,GuideFile? file=null)
    {
        var grid=Cols(compact?-1:0,compact?0:-1);
        if(!compact)grid.Put(Box("globe","Accent","Tint",32,17).Pad(0,0,11));
        var text=grid.Put(Stack(),compact?0:1);
        var label=(line.Length==0?"":line+" · ")+Handbook.Server;
        text.Put(Text(label,12.7,"Secondary",true,true));
        var reading=file!=null?FieldReading.For(file,Handbook.Server):(FieldReading?)null;
        string show=reading?.Display??(FieldReading.Empty(value)?"Адрес не прочитан":value);
        text.Put(Text(show,14.4,Handbook.HasServer(value)?"AccentInk":"Ink",true,true).Pad(0,3));
        if(!compact)text.Put(Body(Handbook.ServerNotice(value),12.8,"Secondary").Pad(0,4));
        var card=Card(grid,compact?10:13,"Subtle",12,null);
        card.Hint(reading?.Help??Handbook.Tip(Handbook.Server));
        return card;
    }
}
