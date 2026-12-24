using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static (Border Card,TextBlock Heading,TextBlock Body) SurveyCard(string tone)
    {
        var heading=Text("",15,"AccentInk",true,true);
        var hint=Body("",13.6,"Secondary");
        heading.LineHeight=hint.LineHeight;
        var resultBody=Stack(heading,hint.Pad(0,4));
        resultBody.VerticalAlignment=VerticalAlignment.Center;
        var answer=Card(resultBody,12,tone,12,null);
        // Reserve space for wrapped results without setting a ceiling. Larger
        // text can always grow. Updating an answer must not move the picker.
        answer.SizeChanged+=(_,e)=>{
            if(!e.WidthChanged)return;
            double width=e.NewSize.Width;
            heading.FontSize=width<405?14:15;
            int rows=width<410?5:width<615?4:3;
            answer.MinHeight=rows*hint.LineHeight+4+answer.Padding.Top+answer.Padding.Bottom;
        };
        AutomationProperties.SetLiveSetting(answer,AutomationLiveSetting.Polite);
        return (answer,heading,hint);
    }
}
