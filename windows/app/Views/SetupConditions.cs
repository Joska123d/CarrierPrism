using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    readonly Dictionary<string,(SetupSession Context,LineConditions Data)> setupConditions=[];

    void ForgetConditions()
    {
        foreach(var (key,value) in setupConditions.ToArray())
            if(!Connected||SetupSession.Capture(connected,key)!=value.Context)setupConditions.Remove(key);
    }
    LineConditions Conditions(SetupSession ctx)=>
        setupConditions.TryGetValue(ctx.Slot,out var item)&&item.Context==ctx?item.Data.ForDevice(ctx.Firmware.Tablet):default;

    void SituationCard(StackPanel host,SetupSession ctx,SetupGoal goal)
    {
        var op=GuidedSetup.Network(ctx.Line);
        bool tablet=ctx.Firmware.Tablet;
        var state=Conditions(ctx);
        bool voice=!tablet&&goal is SetupGoal.Wifi or SetupGoal.Both&&op is {VoicePolicy.Length:>0};
        if(voice)host.Put(BoxedInfo(op!.VoicePolicy,"info","Warning","WarningTint").Pad(0,11));
        var controls=host.Put(new WrapPanel());
        if(voice)BookAction(controls,"Условия и отзывы",()=>{
            if(Current()&&!sheet.Active)BookReferences(op!.Refs);
        },"external").IsEnabled=!setupFetching&&!busy;
        bool Current()=>current==Section.Wizard&&!setupFetching&&!busy&&!writing&&Connected&&
            ReferenceEquals(host,setupPage.Child)&&setupGoal==goal&&setupIdentity==ctx&&SetupSession.Capture(connected,slot)==ctx;
        string region=state.Area==UseArea.Unspecified?"Регион":LineConditions.Label(state.Area);
        string label=state.Porting?(state.Area==UseArea.Unspecified?"Перенос номера":region+" · перенос номера"):
            state.Area==UseArea.Unspecified&&!tablet?"Регион и перенос номера":region;
        var open=BookAction(controls,label,()=>{if(Current()&&!sheet.Active)ChooseConditions(ctx,goal,Current);},"globe");
        open.IsEnabled=!busy&&!setupFetching;
        setupActions["area"]=open;
        open.Hint("Указать условия для "+Slot(ctx.Slot)+". Только до отключения устройства.");
        if(state==default)return;
        var links=state.Sources(op,tablet);
        if(links.Length>0)BookAction(controls,"Справка",()=>{
            if(Current()&&!sheet.Active)BookReferences(links);
        },"book").IsEnabled=!busy&&!setupFetching;
        if(state.Porting)host.Put(BoxedInfo(state.Transfer(op),"info","Warning","WarningTint").Pad(0,9));
        if(state.Location(op,tablet,goal) is {Length:>0} context)
            host.Put(Body(context,13.4,"Secondary").Pad(0,9));
    }

    void ChooseConditions(SetupSession ctx,SetupGoal goal,Func<bool> currentPage)
    {
        var op=GuidedSetup.Network(ctx.Line);
        bool tablet=ctx.Firmware.Tablet;
        var before=Conditions(ctx);
        var form=Stack();
        form.Put(Text(Slot(ctx.Slot)+"  ·  "+ctx.Line.DisplayName,16.3,"Ink",true,true));
        form.Put(Body("Только для этой линии. Геолокация не используется. Выбор не сохраняется после отключения устройства.",13.6,"Secondary").Pad(0,6));
        form.Put(Text("Где будете пользоваться связью",14.2,"Ink",true,true).Pad(0,16,0,6));
        var areas=Enum.GetValues<UseArea>();
        var region=form.Put(Picker("Место использования"));
        region.ItemsSource=areas.Select(LineConditions.Label).ToArray();
        region.SelectedIndex=Array.IndexOf(areas,before.Area);
        var information=Stack();
        CheckBox? transfer=null;
        if(!tablet)
            transfer=BookToggle(form,"Идёт перенос номера",before.Porting,_=>Preview());
        form.Put(information);
        LineConditions Value()=>new(region.SelectedIndex>=0&&region.SelectedIndex<areas.Length?
            areas[region.SelectedIndex]:UseArea.Unspecified,transfer?.IsChecked==true);
        void Preview()
        {
            var active=Value();
            information.Children.Clear();
            if(active.Porting)
            {
                information.Put(BoxedInfo(active.Transfer(op),"info","Warning","WarningTint").Pad(0,9));
                information.Put(Body("Дождитесь подтверждения от оператора. Проверьте обычные звонки, SMS в обе стороны и мобильный интернет. Удалять eSIM для проверки без указания оператора не нужно.",13.5,"Secondary").Pad(0,8));
            }
            if(active.Location(op,tablet,goal) is {Length:>0} note)information.Put(Body(note,13.6).Pad(0,10));
        }
        region.SelectionChanged+=(_,_)=>Preview();
        Preview();
        var apply=Btn("Применить",()=>{
            if(!sheet.Owns(form))return;
            if(!currentPage()||Conditions(ctx)!=before)
            {
                sheet.Hide();
                Say("Условия изменились. Проверьте выбранную SIM и откройте настройки заново.","Warning");
                return;
            }
            var value=Value().ForDevice(tablet);
            sheet.Hide();
            if(value==before)return;
            if(value==default)setupConditions.Remove(ctx.Slot);
            else setupConditions[ctx.Slot]=(ctx,value);
            ShowSetup();
            setupActions.GetValueOrDefault("area")?.Focus();
        },style:"Primary");
        var reset=Btn("Сбросить",()=>{
            if(!sheet.Owns(form))return;
            region.SelectedIndex=0;
            if(transfer!=null)transfer.IsChecked=false;
        });
        sheet.ShowContent(tablet?"Регион":"Регион и перенос номера",form,[reset,Btn("Отмена",sheet.Dismiss),apply],"globe",530);
    }
}
