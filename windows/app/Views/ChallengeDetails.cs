using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// The receipt stays intact in the expanded view. Suppress duplicated preparation
// messages in the short view, retaining any warnings and unrecognized lines.
internal sealed partial class ShellWindow
{
    static void AddTranscript(StackPanel content,Notification msg,CatalogData? displayed)
    {
        bool install=msg.Targets.Count!=0&&msg.KindName is "INSTALL" or "RESTORE" or "FOREIGN";
        var duplicate=new HashSet<string>(StringComparer.Ordinal);
        if(displayed!=null && msg.KindName is "UPDATE" or "ROLLBACK")
            foreach(var (id,pair) in msg.Targets)
                if(displayed.Lines.TryGetValue(id,out var line))
                    duplicate.Add($"{Slot(id)} · {line.Now} → {string.Join(' ',pair)}");
        var unique=new HashSet<string>();
        var plan=new List<string>();
        foreach(string raw in msg.Summary.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var text=raw.Trim();
            if(!unique.Add(text) || duplicate.Contains(text))continue;
            if(Regex.IsMatch(text,@"^Пакет .{1,250}: проверяю локальный кеш[.…]+$"))continue;
            if(install&&(text=="План:"||Regex.IsMatch(text,@"^SIM [12] → [\w.-]+ \d+(?:\.\d+)*( · [^·\n]+)?$") &&
                !text.Contains("старая версия",StringComparison.OrdinalIgnoreCase)))continue;
            if(text=="Отменить можно на следующем шаге: не вводите INSTALL.")continue;
            if(text.StartsWith('⚠') || text.StartsWith("ВНИМАНИЕ",StringComparison.OrdinalIgnoreCase))
            {
                content.Put(BoxedInfo(text.TrimStart('⚠','\uFE0F',' '),"warning","Warning","WarningTint").Pad(0,0,0,9));
                continue;
            }
            if(Regex.IsMatch(text,@"^SIM [12]: обратный пакет .+ подготовлен\.$"))
            {
                var ready=content.Put(Cols(0,-1).Pad(0,3,0,3));
                ready.Put(Glyph("verified",17,"Good").Pad(0,0,9));
                ready.Put(Body(text.Replace(": обратный пакет"," · пакет возврата"),13,"Secondary"),1);
                continue;
            }
            plan.Add(text);
        }
        if(plan.Count>0)content.Put(Body(string.Join("\n",plan),13.5,"Secondary").Pad(0,3,0,6));
        bool classic=msg.KindName is "INSTALL" or "RESTORE" or "FOREIGN" or "RESET" or "DELETE_CACHE" or "CLEAR" or "UPDATE" or "ROLLBACK" or "RETRY";
        if(!classic && msg.Prompt!=msg.KindName && msg.Prompt!="")content.Put(Body(msg.Prompt,13,"Muted").Pad(0,8));
        if(msg.Details=="")return;
        var more=Body(msg.Details,13.1,"Secondary").Pad(0,8).Show(false);
        var button=content.Put(Btn("Подробности проверки",style:"QuietButton").Pad(0,8));
        SetButton(button,"Подробности проверки","down");
        button.Click+=(_,_)=>{
            bool open=!more.IsVisible;
            more.Show(open);
            SetButton(button,open?"Свернуть подробности":"Подробности проверки",open?"up":"down");
            if(open)Motion.Fade(more,false,true,130);
        };
        button.Ink("AccentInk");
        button.Padding=new Thickness(1,5,10,5);
        button.HorizontalAlignment=HorizontalAlignment.Left;
        content.Put(more);
    }
}
