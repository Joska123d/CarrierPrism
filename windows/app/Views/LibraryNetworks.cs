using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    const string MarketLimit="Услуги указаны для SIM своей сети. Они не переносятся вместе с профилем.";
    void NetworkStamp(Panel parent,GuideFile file,bool tablet)
    {
        if(file.Bundled)return;
        var line=Handbook.NetworksFor(tablet)?.Find(file,tablet);
        var local=tablet?null:Handbook.Manual.ByNative(file.Name);
        if(line==null&&local==null)return;
        var group=Stack();
        if(line!=null)
        {
            var head=group.Put(Cols(-1,0));
            head.Put(Text(line.Caption,13.8,"Ink",true,true).Pad(0,0,9));
            var action=head.Put(Icon(LocalOnly?"copy":"external",LocalOnly?
                "Скопировать ссылку на справку Apple":"Открыть справку Apple",()=>
            {
                if(LocalOnly)CopyText(line.Network.Url);
                else OpenProject(line.Network.Url);
            },15),1);
            action.Hint(line.Network.Url);
            group.Put(Body(line.Network.Title,13.5,"AccentInk").Pad(0,2));
            group.Put(Body(line.Source+" · Для "+(tablet?"iPad Wi-Fi + Cellular":"iPhone")+" с SIM этого оператора. Уточните условия у оператора для вашей модели.",12.6,"Secondary").Pad(0,5));
        }
        else if(local!=null)
        {
            group.Put(Text("Условия оператора · "+local.Name,13.8,"Ink",true,true));
            group.Put(Body(local.VoicePolicy,13.3,"Secondary").Pad(0,4));
        }
        parent.Put(Card(group,13,"Subtle",10,null).Pad(0,11,0,9));
    }

    void NetworkBrowser(string initial="",bool tablet=false)
    {
        if(Handbook.NetworksFor(tablet) is not {} directory)return;
        var root=Stack();
        var devices=root.Put(new WrapPanel().Pad(0,0,0,5));
        var advice=root.Put(Body("",13.1,"Secondary").Pad(0,0,0,10));
        Action<string>? update=null;
        root.Put(Search("Страна, оператор или услуга",out var query,q=>update?.Invoke(q)));
        query.MaxLength=110;
        query.Hint("Поиск по названию сети, страны, профиля или услуги. Например, Россия LTE или MobiCom_mn.");
        var bar=root.Put(Cols(-1,0,0).Pad(0,11,0,10));
        var title=bar.Put(Text("",13,"Secondary",true,true).Pad(0,0,8));
        int page=0;
        var list=directory.Rows;
        const int size=12;
        var previous=bar.Put(Btn("Назад",style:"SecondaryButton").NameAs("Предыдущие сети"),1);
        var next=bar.Put(Btn("Далее",style:"SecondaryButton").NameAs("Следующие сети").Pad(6),2);
        var rows=root.Put(Stack());
        void Channels(bool focus)
        {
            devices.Children.Clear();
            ActionButton? selected=null;
            foreach(bool isTablet in new[]{false,true})
            {
                if(Handbook.NetworksFor(isTablet) is not {} other)continue;
                var b=BookOption(devices,isTablet?"iPad":"iPhone",()=>
                {
                    if(!sheet.Owns(root)||tablet==isTablet)return;
                    tablet=isTablet;directory=other;
                    Channels(true);Change(query.Text);
                },tablet==isTablet);
                if(tablet==isTablet)selected=b;
            }
            advice.Text=tablet?"Сводка Apple для iPad Wi-Fi + Cellular. Звонки через устройства iCloud требуют связанного iPhone. Профиль iPad не заменяет его.":
                "Сведения Apple об услугах на iPhone. Условия зависят от страны, модели и тарифа.";
            if(focus)selected?.Focus();
        }
        void Change(string text)
        {
            page=0;list=directory.Select(text);Render();
        }
        void Go(int step)
        {
            if(!sheet.Owns(root))return;
            page=Math.Clamp(page+step,0,Math.Max(0,(list.Length-1)/size));
            Render();
            if(Ui.Parent<ScrollViewer>(root) is {} view)
            {
                SmoothScroll.Cancel(view);view.ScrollToTop();
            }
            if(step>0&&!next.IsEnabled)previous.Focus();
            if(step<0&&!previous.IsEnabled)next.Focus();
        }
        void Render()
        {
            rows.Children.Clear();
            int start=page*size,stop=Math.Min(start+size,list.Length);
            title.Text=list.Length>size?$"Сети {start+1}–{stop} из {list.Length}":$"Найдено сетей · {list.Length}";
            previous.IsEnabled=page>0;next.IsEnabled=stop<list.Length;
            previous.Show(list.Length>size);next.Show(list.Length>size);
            if(list.Length==0)
            {
                rows.Put(Body("Совпадений нет. Попробуйте название страны или сети. Упоминание в справке есть не у каждого оператора.",14).Pad(0,7));
                rows.Put(Btn("Все сети",()=>{query.Clear();query.Focus();},"back","SecondaryButton").Pad(0,12));
                return;
            }
            for(int i=start;i<stop;i++)
            {
                var cell=list[i];var data=cell.Network;
                var panel=Stack();
                var caption=panel.Put(Cols(-1,0));
                caption.Put(Text(cell.Caption,15.2,"Ink",true,true).Pad(0,0,7));
                string verb=LocalOnly?"Скопировать адрес источника":"Открыть источник";
                caption.Put(Icon(LocalOnly?"copy":"external",verb+" · "+cell.Caption,()=>
                {
                    if(LocalOnly)CopyText(data.Url);else OpenProject(data.Url);
                },15).Hint(data.Url),1);
                panel.Put(Body(data.Title,13.8,"AccentInk").Pad(0,2));
                if(cell.Names.Length>0)panel.Put(Body(string.Join(" · ",cell.Names),13.1,"Secondary").Pad(0,6));
                panel.Put(Body(cell.Source,12.4,"Muted").Pad(0,4));
                rows.Put(Card(panel,13,"Subtle",10,null).Pad(0,0,0,9));
            }
        }
        previous.Click+=(_,_)=>Go(-1);next.Click+=(_,_)=>Go(1);
        Channels(false);update=Change;
        if(initial.Length>0)query.Text=initial;else Render();
        var info=Body(MarketLimit+" Список может быть неполным.",12.8,"Secondary");
        sheet.ShowContent("Сети и услуги",root,[Btn("Закрыть",sheet.Dismiss,style:"Primary")],"signal",701,query:query,note:info);
    }
}
