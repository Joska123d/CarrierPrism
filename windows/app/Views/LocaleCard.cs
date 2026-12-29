using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    ActionButton languageRu=null!,languageEn=null!;

    Border LanguageCard()
    {
        var box=Stack();
        box.Put(Text("Язык интерфейса",18,"Ink",true,true).Pad(0,0,0,12));
        var row=box.Put(Cols(-1,8,-1));
        languageRu=row.Put(Btn("Русский",()=>SelectLanguage("ru")));
        languageEn=row.Put(Btn("English",()=>SelectLanguage("en")),2);
        Locale.Preserve(languageRu);
        Locale.Preserve(languageEn);
        void Paint()
        {
            OnOff(languageRu,!Locale.English);
            OnOff(languageEn,Locale.English);
        }
        box.Loaded+=(_,_)=>{Locale.Changed+=Paint;Paint();};
        box.Unloaded+=(_,_)=>Locale.Changed-=Paint;
        box.Put(Body("Язык можно сменить без перезапуска.").Pad(0,8));
        return Card(box,21);
    }

    void SelectLanguage(string language)
    {
        if(!ready||closing||writing||preferences.Language==language)return;
        preferences.Language=language;
        Locale.SetLanguage(language);
        QueueSettings();
    }

    internal bool RichHeading(TextBlock block)=>block==releaseHeading||block==releaseTotals;
}
