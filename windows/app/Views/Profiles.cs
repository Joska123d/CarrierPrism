using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static readonly string[] Slots=["kOne","kTwo"];
    readonly Border missingIndex=Card(null,12,"WarningTint",12,null);
    readonly TextBlock indexExplanation=Text("",13.5,"Secondary",false,true);
    ActionButton retryIndex=null!;
    readonly Grid profileBody=Rows(0,0,-1), lineGroup=Cols(-1,13,-1),panes=Cols(-1,0,0);
    readonly Dictionary<string,ActionButton> simButtons=[];
    readonly Border inspector=Card(),inspectorBody=new();
    readonly StackPanel inspectorFooter=Stack();
    readonly Border detailHeader=new();
    readonly TextBlock planText=Text("План",13.5,"ActionText",true);
    readonly Border planBadge=Card(null,0,"White",10,null);
    ActionButton planButton=null!,moreDetails=null!,goDownloads=null!;
    ActionButton primaryAction=null!,secondaryAction=null!;
    string previouslyShown="";
    bool attachedDetails,shortLayout;
    void BuildPages()
    {
        pages[Section.Wizard]=MakeSetup();
        pages[Section.Profiles]=MakeProfiles();
        pages[Section.Downloads]=MakeDownloads();
        pages[Section.Releases]=MakeReleases();
        pages[Section.Storage]=MakeStorage();
        pages[Section.Recovery]=MakeRecovery();
        pages[Section.Settings]=MakeSettings();
        pages[Section.Journal]=MakeJournal();
        pages[Section.Guide]=MakeGuide();
        pages[Section.Library]=MakeLibrary();
        pages[Section.About]=MakeAbout();
        RefreshWelcome();RefreshSim();RenderRecovery();
    }
    void ArrangePage()
    {
        double body=ActualWidth-(pocket?0:collapsed?74:232)-main.Margin.Left-main.Margin.Right-5;
        int choice=(body>=996?2:body>=870?1:0)+(ActualHeight<725?4:0)+(ActualWidth<970?8:0)+(body<700?16:0)
            +(ActualHeight<665?32:0)+(body<830?64:0)+(body<660?128:0)+(ActualHeight<695?256:0)
            +(body<775?512:0)+(body<800?1024:0)+(body<760?2048:0)+(body<586?4096:0)+(body<515?8192:0)+(pocket?16384:0);
        if(orient!=choice)
        {
            orient=choice;shortLayout=ActualHeight<725;
            attachedDetails=body>=870;
            if(body<586)
            {
                moreDetails.Content=Glyph("info",18);
                moreDetails.Hint("О профиле");
                moreDetails.Padding=new Thickness(9,7,9,7);
            }
            else
            {
                SetButton(moreDetails,"О профиле","info");
                moreDetails.ClearValue(PaddingProperty);
            }
            panes.ColumnDefinitions[1].Width=new GridLength(attachedDetails?14:0);
            panes.ColumnDefinitions[2].Width=new GridLength(attachedDetails?(body>=996?310:279):0);
            inspector.Show(attachedDetails);
            lineGroup.Margin=new Thickness(0,0,0,shortLayout?10:16);
            welcomeTitle.FontSize=body<700?25:32;
            welcomeData.Margin=body<700?new Thickness(22,25,0,26):new Thickness(37,34,8,35);
            if(body<700)welcomeLayout.ColumnDefinitions[0].Width=Size(-1.6);
            else welcomeLayout.ColumnDefinitions[0].Width=Size(-1.22);
            RefreshSim();UpdateCommands();RenderDetail();
            profiles.CompactHeight(ActualHeight<665);
            downloads.CompactHeight(ActualHeight<695);
            ArrangeDownloads(body);ArrangeTools(body);ArrangeReleases(body);
            if(current==Section.Wizard)ShowSetup();
        }
    }
    static Grid Fact(string title,string? value,string tone="Ink",double font=13.5,bool line=true)
    {
        var g=Cols(-1.1,-1.15);
        g.Put(Text(title,font,"Muted",false,true).Pad(0,8,12,8));
        var fine=value is not (null or "");
        var text=g.Put(Text(fine?value!:"Нет данных",font,fine?tone:"Muted",true,true).Pad(0,8,0,8),1);
        text.TextAlignment=TextAlignment.Right;
        if(line)g.Put(Divider(),0,0,2).VerticalAlignment=VerticalAlignment.Bottom;
        return g;
    }
    Grid MakeProfiles()
    {
        var wrapper=new Grid();
        wrapper.Put(profileBody);
        welcome=wrapper.Put(Welcome());
        var actions=Line();
        pageButtons[Section.Profiles]=actions;
        goDownloads=actions.Put(Btn("Загрузки",()=>Navigate(Section.Downloads),"download","SecondaryButton").Pad(0,0,10));
        moreDetails=actions.Put(Btn("О профиле",()=>{if(profiles.Selected is {} r)ViewProfile(profiles,r);},"info").Pad(0,0,9));
        planButton=actions.Put(Btn("План",ReviewPlan,"sim","Primary").Pad(0,0,10));
        planButton.Padding=new Thickness(14,8,14,8);
        planBadge.MinWidth=19;planBadge.MinHeight=19;
        planButton.Content=Line(Glyph("sim",17).Pad(0,0,8),planText,planBadge.Pad(9));
        profileBody.Put(lineGroup);
        for(int i=0;i<2;i++)
        {
            string key=Slots[i];
            var b=Btn(Slot(key),()=>ChooseSim(key),style:"Basic");
            b.Radius=new CornerRadius(15);
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            b.VerticalContentAlignment=VerticalAlignment.Center;
            b.Paint(ActionButton.HotBrushProperty,"Hint");
            simButtons[key]=lineGroup.Put(b,i*2);
        }
        var notice=Cols(-1,0);
        notice.Put(indexExplanation).VerticalAlignment=VerticalAlignment.Center;
        retryIndex=notice.Put(Btn("Повторить",()=>_=RefreshExplicit(),"refresh").Pad(13),1);
        missingIndex.Child=notice;
        profileBody.Put(missingIndex.Show(false).Pad(0,0,0,11),0,1);
        profileBody.Put(panes,0,2);
        panes.Put(profiles);
        profiles.Selection+=_=>RenderDetail();
        profiles.Details+=r=>ViewProfile(profiles,r);
        profiles.Favorite+=ToggleFavorite;
        profiles.Download+=r=>_ = Fetch(profiles,[r]);
        profiles.EmptyClick+=()=>Navigate(Section.Downloads);
        panes.Put(inspector,2);
        var detail=Rows(0,-1,0);
        inspector.Child=detail;
        detail.Put(detailHeader.Pad(18,16,16,0));
        detail.Put(Scroll(inspectorBody,true).Pad(18,0,4),0,1);
        detail.Put(inspectorFooter.Pad(17,0,17,17),0,2);
        inspectorFooter.Put(Divider().Pad(0,0,0,13));
        primaryAction=inspectorFooter.Put(Btn("Скачать пакет",PrimaryClick,"download","Primary"));
        primaryAction.MinHeight=39;
        secondaryAction=inspectorFooter.Put(Btn("Сравнить",()=>{
            if(profiles.Selected is {} entry)Compare(profiles,entry);
        },"compare").Pad(0,8));
        return wrapper;
    }
    SimLine? ActiveSim(CatalogPane item)=>connected?.Target?.Same(item.Model.Target)==true?connected.Lines.GetValueOrDefault(slot):null;
    ProfileRow? NativeCurrent(CatalogPane p)
    {
        var sim=ActiveSim(p);
        if(sim==null)return null;
        return p.Model.Rows.FirstOrDefault(r=>r.Name==sim.Profile && r.Version==sim.Version);
    }
    void AcceptProfiles(CatalogData view)
    {
        bool fresh=profiles.Model.Target?.Same(view.Target)!=true;
        var line=view.Lines.GetValueOrDefault(slot);
        var active=view.Rows.FirstOrDefault(r=>r.Recommended.Contains(slot))??view.Rows.FirstOrDefault(r=>r.Name==line?.Profile&&r.Version==line.Version);
        profiles.Accept(view,active?.Key);
        if(view.Target is {} target)BookRefresh(target);
        if(view.Target?.Tablet==true&&profiles.Model.Filter==ProfileFilter.Suggested)profiles.Filter(ProfileFilter.All);
        foreach(var key in plan.Keys.ToArray())
            if(profiles.Model.Row(plan[key]) is not {Data.Eligible:true,Available:true}||view.Lines.GetValueOrDefault(key)?.Usable!=true)plan.Remove(key);
        MarkerUpdate();
        if(fresh && profiles.Selected is {} r)
        {
            if(profiles.Model.View.Contains(r))profiles.Select(r);
        }
        RenderDetail();
    }
    void MarkerUpdate()
    {
        foreach(var p in new[]{profiles,downloads})
            p.Sync(()=>p.Model.SetLine(slot,ActiveSim(p),connected?.Target?.Same(p.Model.Target)==true?plan.GetValueOrDefault(slot):null));
        RefreshSim();SetProfileAccess();ShowSetup();
    }
    void ChooseSim(string next)
    {
        if(writing||slot==next || connected?.Lines.ContainsKey(next)!=true)return;
        slot=next;MarkerUpdate();
        if(profiles.Model.Filter==ProfileFilter.Suggested && profiles.Model.View.Count==0)
            profiles.Filter(ProfileFilter.All);
        if(attachedDetails)Motion.Fade(detailHeader,false,false,135);
        if(simButtons[next].Content is Grid art)Motion.Fade(art,false,false,140);
    }
    static Border CarrierMark(SimLine? data,bool small)
    {
        if(data!=null&&OperatorIdentity.Image(OperatorIdentity.Line(data)) is {} logo)
            return OperatorIdentity.Tile(logo,small?35:44);
        var symbol=data==null?"freeSlot":(data.Kind??"").Contains("esim",StringComparison.OrdinalIgnoreCase)?"esim":"sim";
        var mark=Box(symbol,data==null?"Muted":"Accent",data==null?"Field":"Tint",small?35:44,small?19:23);
        return mark;
    }
    void RefreshSim()
    {
        if(simButtons.Count==0)return;
        foreach(var (id,b) in simButtons)
        {
            var sim=connected?.Lines.GetValueOrDefault(id);
            bool only=ConnectedTablet&&connected!.Lines.Count<=1;
            var first=only?(connected!.Lines.Keys.FirstOrDefault()??Slots[0]):Slots[0];
            b.Show(!only||id==first);
            Grid.SetColumn(b,only||id==Slots[0]?0:2);
            Grid.SetColumnSpan(b,only?3:1);
            bool active=id==slot,compact=shortLayout||pocket;
            var grid=Cols(0,-1,0);
            if(active&&!compact&&!plan.ContainsKey(id))grid.Put(new Resonance(),0,0,3);
            grid.Put(CarrierMark(sim,compact).Pad(0,0,compact?11:14));
            var center=grid.Put(Stack(),1);
            var heading=center.Put(Cols(0,-1));
            heading.Put(Text(Slot(id),compact?13:14,active?"AccentInk":"Muted",true));
            var title=sim==null?"Свободно":sim.Operator!=""?sim.Operator:"Оператор";
            heading.Put(Text(title,compact?15:16.5,"Ink",true).Pad(10),1);
            string label=sim==null?"Нет активной линии":sim.Usable?sim.Now:sim.Status;
            if(sim?.Kind=="eSIM"&&!pocket)label+="   ·   eSIM";
            center.Put(Text(label,13,sim is {Usable:false}?"Warning":"Secondary").Pad(0,compact?2:5)).Hint(label);
            var tail=grid.Put(Line(),2);
            if(plan.TryGetValue(id,out var item) && profiles.Model.Row(item) is {} marked)
            {
                if(pocket)tail.Put(Glyph("sim",15,"Purple").Pad(3,0,5)).Hint("В плане · "+marked.Caption);
                else tail.Put(Pill("В плане","Purple","PurpleTint").Pad(4,0,10)).Hint(marked.Caption);
            }
            var check=tail.Put(Card(null,0,active?"Action":"Surface",12,active?"Action":"Frame"));
            check.Width=check.Height=20;
            if(active)check.Child=Glyph("check",13,"ActionText").Center();
            b.Content=grid;
            b.MinHeight=compact?66:86;
            b.Padding=compact?new Thickness(13,9,13,9):new Thickness(17,13,17,13);
            b.BorderThickness=new Thickness(2);
            b.Paint(Control.BorderBrushProperty,active?"Accent":"Stroke");
            b.Paint(Control.BackgroundProperty,active?"Hint":"Surface");
            b.NameAs($"{Slot(id)} · {title} · {label}"+(active?" · Выбрана":""));
            b.IsEnabled=sim!=null&&!writing;
        }
    }
    void SetProfileAccess()
    {
        bool incomplete=Connected&&(!connected!.Ready||connected.Summary==null||adapterUncertain);
        var tabletLine=ConnectedTablet&&connected!.Lines.Count==1?connected.Lines.Values.First():null;
        missingIndex.Show(incomplete||ConnectedTablet);
        retryIndex.Show(incomplete);
        if(ConnectedTablet&&!incomplete)
        {
            indexExplanation.Text=tabletLine==null?"Для изменения профиля на iPad нужна одна активная SIM. Доступны просмотр и загрузка.":
                !tabletLine.Usable?"iPad · "+tabletLine.Status+" Доступны просмотр и загрузка.":
                "iPad Cellular · экспериментальная поддержка. Изменения касаются мобильного интернета и режима модема.";
            indexExplanation.Hint("Голосовые службы iPhone не переносятся. Перед записью программа проверит наличие точного исходного пакета.");
        }
        if(incomplete)
        {
            indexExplanation.Text=adapterUncertain?"Для продолжения заново прочитайте устройство.":
                pocket?"Для изменений нужен точный каталог.":
                connected!.Rows.Length==0?"Нет каталога для этой сборки. Изменения приостановлены.":
                "Видны только пакеты из комплекта. Для изменения профилей нужен каталог этой сборки.";
            indexExplanation.Hint(connected!.Warning!=""?connected.Warning:indexExplanation.Text);
        }
        retryIndex.IsEnabled=ready&&!busy&&!closing;
        profiles.CloudAvailable=ready&&!closing&&(!busy||CanQueue(profiles));
        goDownloads.Show(!Connected&&!filesOnly);
        planButton.Show(Connected);
        moreDetails.Show(Connected&&!attachedDetails);
        moreDetails.IsEnabled=profiles.Selected!=null&&!writing;
        planButton.IsEnabled=!writing&&!incomplete&&(!ConnectedTablet||tabletLine?.Usable==true);
        planBadge.Show(plan.Count>0);
        if(plan.Count>0)planBadge.Child=Text(plan.Count.ToString(),11.5,"Hero",true).Center();
        planText.Text=plan.Count>0||pocket?"План":"План установки";
        planButton.NameAs("План установки · "+plan.Count);
        foreach(var (k,button) in simButtons)button.IsEnabled=!writing&&connected?.Lines.ContainsKey(k)==true;
        welcomeRetry.IsEnabled=!closing&&!busy;
        var row=profiles.Selected;
        if(row==null){inspectorFooter.Show(false);return;}
        inspectorFooter.Show(true);
        var readyForPlan=PlanPermitted(row);
        bool inPlan=plan.GetValueOrDefault(slot)==row.Key;
        SetButton(primaryAction,ActionTitle(row),row.CanFetch?(row.Queued?"minus":CanQueue(profiles)?"queue":"download"):row.Current?"check":inPlan?"minus":"plus");
        primaryAction.IsEnabled=CanRequest(profiles,row)&&!(busy&&RequiresArchive(profiles,row))||readyForPlan;
        primaryAction.Hint(RequiresArchive(profiles,row)?"Подпись не подтверждена. Доступна только сверка с Apple и сохранение ZIP.":row.CanFetch?row.ToolTipText:row.Current?"По данным USB этот профиль уже активен":
            readyForPlan?"Сначала вы сможете проверить план":"Проверьте устройство, линию и доступность пакета");
        secondaryAction.IsEnabled=!writing&&row.CanCompare;
    }
    string ActionTitle(ProfileRow row)=>row.CanFetch?(row.Busy?"Загружается…":row.Queued?"Убрать из очереди":RequiresArchive(profiles,row)?"Сохранить ZIP":CanQueue(profiles)?"В очередь":"Скачать пакет"):row.Current?"Уже на "+Slot(slot):
        row.InPlan?"Убрать из плана":"В план для "+Slot(slot);
    bool PlanPermitted(ProfileRow r)=>CanChange&&r.Data.Eligible&&r.Available&&!r.Current&&ActiveSim(profiles)?.Usable==true&&profiles.Model.Row(r.Key)==r;
    void PrimaryClick()
    {
        if(profiles.Selected is not {} row)return;
        if(row.CanFetch)_=Fetch(profiles,[row]);else Place(row);
    }
    void Place(ProfileRow row)
    {
        if(!PlanPermitted(row))return;
        if(plan.GetValueOrDefault(slot)==row.Key)plan.Remove(slot);
        else plan[slot]=row.Key;
        MarkerUpdate();
        Say(plan.ContainsKey(slot)?$"{Slot(slot)} · {row.Caption} в плане. Изменения ещё не применены.":$"{Slot(slot)} · профиль убран из плана","Muted");
        Motion.Fade(planButton,false,false,150);
    }
}
