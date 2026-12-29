using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One temporary set per currently connected line. Never store identifiers,
// choices or per-line assumptions in the portable settings.
internal sealed partial class ShellWindow
{
    readonly Dictionary<string,(SetupSession Context,LineWish Flags)> setupWishes=[];

    void CheckWishes()
    {
        ForgetConditions();
        foreach(var (key,entry) in setupWishes.ToArray())
            if(!Connected||SetupSession.Capture(connected,key)!=entry.Context)setupWishes.Remove(key);
    }
    LineWish Wishes(SetupSession ctx)=>
        setupWishes.TryGetValue(ctx.Slot,out var item)&&item.Context==ctx?item.Flags:LineWish.None;

    void WishBar(StackPanel host,SetupSession ctx,SetupGoal goal)
    {
        var active=Wishes(ctx);
        bool tablet=ctx.Firmware.Tablet;
        int Columns(double width)=>tablet?1:width>=1020?6:width>=520?3:2;
        var titleLine=host.Put(Cols(-1,0).Pad(2,12,2,4));
        titleLine.Put(Text("Что ещё важно",13.5,"Secondary",true));
        if(!tablet)
        {
            int n=SetupBenefits.All.Count(w=>(active&w)!=0);
            titleLine.Put(Text(n==0?"Можно выбрать несколько":$"Выбрано {n} из {SetupBenefits.All.Length}",12.5,"Muted",false,true),1);
        }
        var row=host.Put(new System.Windows.Controls.Primitives.UniformGrid{Columns=Columns(setupPage.ActualWidth)}.Pad(-3,0,-3));
        if(tablet){row.MaxWidth=240;row.HorizontalAlignment=HorizontalAlignment.Left;}
        else row.SizeChanged+=(_,args)=>row.Columns=Columns(args.NewSize.Width);
        void Change(string id,ActionButton button,LineWish next)
        {
            if(!CanChange||setupFetching||sheet.Active||setupStep!=1||setupGoal!=goal||
                current!=Section.Wizard||ctx!=setupIdentity||SetupSession.Capture(connected,slot)!=ctx||
                !ReferenceEquals(button,setupActions.GetValueOrDefault(id)))return;
            if(next==LineWish.None)setupWishes.Remove(ctx.Slot);
            else setupWishes[ctx.Slot]=(ctx,next);
            bool focus=button.IsKeyboardFocusWithin;
            ShowSetup();
            if(focus)setupActions.GetValueOrDefault(id=="clearWishes"?"wishHome":id)?.Focus();
        }
        foreach(var wish in SetupBenefits.Allowed(ctx.Firmware.Tablet))
        {
            var title=SetupBenefits.Title(wish);
            var id="wish"+wish;
            bool selected=(active&wish)!=0;
            var button=row.Put(Btn(title,null,selected?"check":"plus","Basic",14).Pad(3,3,3,3));
            button.Padding=new Thickness(7,7,7,7);
            button.FontSize=13;
            button.Paint(Control.BorderBrushProperty,selected?"Accent":"Frame");
            button.Paint(Control.BackgroundProperty,selected?"Tint":"Surface");
            button.Paint(ActionButton.HotBrushProperty,selected?"NavPick":"Hover");
            button.Ink(selected?"AccentInk":"Secondary");
            button.IsEnabled=CanChange&&!setupFetching;
            button.NameAs(title+(selected?" · выбрано, нажмите для отмены":" · учесть при сравнении"));
            button.Click+=(_,_)=>Change(id,button,active^wish);
            setupActions[id]=button;
        }
        if(tablet)return;
        var clear=row.Put(Btn("Снять выбор",null,"restore","QuietButton",14).Pad(3,3,3,3));
        clear.NameAs("Снять все пожелания для "+Slot(ctx.Slot)).Hint("Очистить только пожелания для этой линии. План сохранится.");
        clear.IsEnabled=CanChange&&!setupFetching&&active!=LineWish.None;
        clear.Click+=(_,_)=>Change("clearWishes",clear,LineWish.None);
        setupActions["clearWishes"]=clear;
    }

    readonly record struct CatalogWants(LineWish Flags,GuideFile? Original,bool Example)
    {
        internal (LineWish,string?,bool) CacheKey=>(Flags,SetupBenefits.AccessPoint(Original,"Режим модема"),Example);
    }

    CatalogWants SelectedWants(CatalogPane pane)
    {
        if(setupWishes.Count==0||pane!=profiles||!Connected||SetupSession.Capture(connected,slot) is not {} ctx||
           !ctx.Firmware.Same(pane.Model.Target))return default;
        var flags=Wishes(ctx);
        if((flags&LineWish.Tether)==0)return new(flags,null,false);
        var baseline=SetupBaseline.Resolve(ctx,pane.Model.Rows);
        return new(flags,baseline.File,baseline.File!=null&&baseline.Row is not {CanCompare:true,Data.Features.Count:>0});
    }
    void IndicateWishes(StackPanel host,CatalogWants wants,ProfileRow row)
    {
        if(wants.Flags==LineWish.None)return;
        var read=row.CanCompare&&row.Data.Features.Count>0&&row.State is not ("error" or "checking");
        var facts=SetupBenefits.Read(ConnectedTablet,wants.Flags,wants.Original,read?GuideFile.From(row):null);
        if(facts.Length==0)return;
        var detail=read?"По параметрам файла. Услуги зависят от сети и тарифа.":"Параметры ещё не подтверждены.";
        if(wants.Example)detail+=" Для текущей SIM адрес раздачи взят из примера этой сборки.";
        WishSummary(host,facts,"Пожелания для "+Slot(slot),detail);
    }
    void WishSummary(StackPanel host,WishFact[] facts,string heading="",string detail="")
    {
        if(facts.Length==0)return;
        var panel=Stack();
        host.Put(Card(panel,12,"Hint",10,null).Pad(0,9));
        if(heading.Length!=0)panel.Put(Text(heading,13.7,"Ink",true,true).Pad(0,0,0,5));
        foreach(var fact in facts)
        {
            bool warn=fact.State is WishState.Conflict or WishState.Different;
            var text=SetupBenefits.Title(fact.Wish)+" · "+fact.Text;
            panel.Put(Body(text,13.4,warn?"Warning":"Ink").Pad(0,2,0,2));
        }
        if(detail.Length!=0)panel.Put(Body(detail,12.6,"Secondary").Pad(0,6));
    }
}
