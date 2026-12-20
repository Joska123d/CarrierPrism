using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One compact tip by default. Keep the same focusable button while expanding,
// and hide suggestions unrelated to the table when searching for a field.
internal sealed class ReviewPanel : Border
{
    readonly TextBlock headline;
    readonly ActionButton more;
    readonly StackPanel details;
    readonly TextBlock lead;
    readonly Vector symbol;
    ChangeNote[] current=[];
    bool expanded;
    string selected="";

    internal ReviewPanel()
    {
        CornerRadius=new(11);
        Padding=new(13,11,13,11);
        Margin=new(0,0,0,12);
        var content=Cols(0,-1);
        Child=content;
        symbol=content.Put(Glyph("info",18,"AccentInk").Pad(0,1,10,0));
        symbol.VerticalAlignment=VerticalAlignment.Top;
        var body=content.Put(Stack(),1);
        headline=body.Put(Text("",13.5,"AccentInk",true,true));
        lead=body.Put(Body("",13.5,"Ink").Pad(0,3));
        more=body.Put(Btn("Подробнее",Toggle,style:"SecondaryButton").Pad(0,8));
        more.HorizontalAlignment=HorizontalAlignment.Left;
        details=body.Put(Stack());
        System.Windows.Automation.AutomationProperties.SetLiveSetting(lead,System.Windows.Automation.AutomationLiveSetting.Polite);
        this.Show(false);
    }

    internal void Update(ChangeNote[] notes,string target="")
    {
        this.Show(notes.Length>0);
        if(target==selected&&current.SequenceEqual(notes))return;
        selected=target;
        current=notes;
        expanded=false;
        details.Children.Clear();
        if(current.Length==0){lead.Text="";return;}
        bool warn=notes[0].Attention;
        string tone=warn?"Warning":"AccentInk";
        this.Paint(BackgroundProperty,warn?"WarningTint":"Tint");
        headline.Text=(warn?"Что учесть":"Изменения")+" · "+target;
        headline.Ink(tone);
        lead.Text=notes[0].Text;
        symbol.Symbol=warn?"warning":"info";
        symbol.Ink(tone);
        foreach(var note in notes.Skip(1))
        {
            var line=details.Put(Cols(0,-1).Pad(0,6));
            line.Put(Text("•",13.5,note.Attention?"Warning":"AccentInk",true).Pad(0,0,7));
            line.Put(Body(note.Text,13.4,"Ink"),1);
        }
        more.Show(notes.Length>1);
        RenderButton();
    }

    void Toggle()
    {
        expanded=!expanded;
        RenderButton();
    }

    void RenderButton()
    {
        details.Show(expanded);
        string label=expanded?"Свернуть подсказки":$"Все подсказки ({current.Length})";
        SetButton(more,label);
        more.NameAs(label);
    }
}
