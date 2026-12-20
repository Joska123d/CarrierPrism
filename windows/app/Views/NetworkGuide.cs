using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    void ShowNetwork(GuideSet set,GuideFile? file,GuideOperator? op)
    {
        var facts=NetworkGuide.Read(set.Target,file,op?.Id??"");
        var panel=Stack();
        panel.Put(Body(set.Title,14,"Secondary").Pad(0,0,0,12));
        string hardware=facts.Radio switch
        {
            RadioClass.LteOnly=>"Модем · до LTE",
            RadioClass.FiveG=>"Модем · есть поддержка 5G",
            _=>"Модем · нужна проверка"
        };
        BookInfo(panel,set.Target.Tablet?"tablet":"device",hardware,facts.Equipment,"Ink");
        panel.Put(Divider(14));
        BookInfo(panel,"package",file?.Caption??"Профиль",facts.Menu,"Ink");
        panel.Put(Divider(14));
        BookInfo(panel,"signal",op==null||op.Id=="other"?"Сеть оператора":op.Caption,facts.Operator,"Ink");
        panel.Put(Card(Stack(Text("Что проверить",14.4,"AccentInk",true,true),
            Body(facts.Action,13.8,"Secondary").Pad(0,4)),14,"Tint",11,null).Pad(0,15,0,9));
        panel.Put(Body("Здесь показаны сведения о модели и файле. Профиль не добавляет частоты модему. Регистрация в сети не проверялась.",12.9));
        sheet.ShowContent("От чего зависит 5G",panel,[Btn("Источники",()=>BookReferences(facts.Sources),"external"),
            Btn("Закрыть",sheet.Dismiss,style:"Primary")],"signal",672);
    }
}
