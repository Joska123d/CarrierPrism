#if QA
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CarrierSelector;

// Exercises only the WPF QA application on the existing isolated lab desktop.
// One row per observation. Do not mix data across executions.
internal sealed partial class ShellWindow
{
    async Task UxChecks(string mode,string folder,Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                         Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        if(Environment.GetEnvironmentVariable("CS_QA_HOME") is not {Length:>0} owned||
            SnapshotTimeline.Folder!=Path.Combine(owned,"Data"))throw new InvalidOperationException("Needs a private lab");
        var dst=Path.Combine(folder,"ux.ndjson");
        if(File.Exists(dst))throw new InvalidOperationException("Duplicate session");
        var findings=new List<string>();
        void Note(string key,bool ok,object evidence)
        {
            File.AppendAllText(dst,JsonSerializer.Serialize(new{key,ok,evidence})+"\n");
            Lab.Log($"UX {key} {ok}");
            if(!ok)findings.Add(key);
        }
        TextBox Input()=>RenderedItems<TextBox>(sheet).Single(x=>x.IsVisible);
        ListBox Rows()=>RenderedItems<ListBox>(sheet).Single(x=>x.IsVisible&&x.Name=="PickerMatches");
        ActionButton Commit()=>RenderedItems<ActionButton>(sheet).Single(x=>x.IsVisible&&
            AutomationProperties.GetName(x) is "Выбрать модель" or "Select model" or "Выбрать сборку" or "Select build");
        string[] Captions()=>Rows().Items.Cast<ListBoxItem>().Select(x=>AutomationProperties.GetName(x)).ToArray();
        string[] Codes()=>Rows().Items.Cast<ListBoxItem>().Select(x=>x.Tag is PhoneModel m?m.Product:((IosChoice)x.Tag).Build).ToArray();
        async Task Terms(string q){Input().Text=q;await wait(96);}
        Activate();SetReleaseOptions(false,false);theme("light",false,false);resize(550,595);
        Navigate(Section.Downloads);await wait(400);
        int reads=fake.readAttempts;
        if(mode=="uxvacant")
        {
            Navigate(Section.Library);await wait(190);
            BookTab(true);BookSources(downloads);BookList(true);BookShowList();await wait(190);
            var prior=downloads.Model.Rows.Select(r=>r.Data).ToArray();
            var target=downloads.Model.Target!;
            var chosen=bookRows[17];
            var id=chosen.Id;
            chosen.Button.Focus();await wait(230);
            var initial=bookScroll.VerticalOffset;
            BookRefresh(target);await wait(240);
            Note("retainedFocus",bookRows.Any(x=>x.Id==id&&x.Button.IsKeyboardFocused&&x.Button!=chosen.Button)&&
                Math.Abs(bookScroll.VerticalOffset-initial)<1.5&&initial>90,new{id,initial,bookScroll.VerticalOffset,
                focused=bookRows.FirstOrDefault(x=>x.Button.IsKeyboardFocused).Id});
            var removed=BookSet.Selected(id)!.Name;
            string marked=bookKey;
            downloads.Model.Update(new(){Target=target,Rows=prior.Where(p=>p.Name!=removed).ToArray()});
            BookRefresh(target);await wait(210);
            chosen.Button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,chosen.Button));
            Note("removedFocus",bookRows.All(x=>x.Id!=id)&&bookQuery.IsKeyboardFocused&&bookKey==marked&&!bookHasDetails,
                new{removed,prior=id,marked,bookKey,bookQuery.IsKeyboardFocused,bookHasDetails,count=bookRows.Count});
            bookRows[11].Button.Focus();await wait(120);
            BookRefresh(target);bookQuery.Focus();bookQuery.Text="Vodafone";await wait(250);
            Note("lateRefresh",bookQuery.Text=="Vodafone"&&bookScroll.VerticalOffset<1.5&&bookQuery.IsKeyboardFocused&&
                bookRows.Count>0&&bookRows.All(x=>x.Id.Contains("Vodafone",StringComparison.OrdinalIgnoreCase)),
                new{bookQuery.Text,bookQuery.IsKeyboardFocused,bookScroll.VerticalOffset,results=bookRows.Select(x=>x.Id).ToArray()});
        }
        if(mode=="uxmotion")
        {
            theme("light",true,false);await wait(365);
            var prior=iphone.SelectedItem;
            int attempts=0;
            bool valid=true,animate=Palette.Animate;
            while(attempts<4)
            {
                attempts++;
                LookupModel(iphone);
                await wait(55);
                var input=Input();input.Text="A3473";
                var old=Commit();
                sheet.Dismiss();LookupBuild();await wait(110);
                var fresh=Input();fresh.Text="RC";
                old.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,old));
                Press(fresh,Key.M,true);
                await wait(150);
                valid&=sheet.Active&&fresh.IsKeyboardFocused&&Input()==fresh&&fresh.Text=="RC"&&
                    iphone.SelectedItem==prior&&Math.Abs(sheet.Opacity-1)<.01;
                sheet.Dismiss();await wait(65);
            }
            await wait(245);
            Note("retired",valid&&!sheet.Active&&!sheet.IsHitTestVisible&&!sheet.IsVisible,new{animate,attempts,valid,sheet.Active,sheet.IsVisible,sheet.IsHitTestVisible,selected=iphone.Text});
            LookupBuild();await wait(94);theme("dark",false,false);await wait(160);
            var field=Input();
            field.Text="RC";var x=AtStage(field);var p=AtStage(Commit());
            resize(1330,825);await wait(220);bool retained=field.IsKeyboardFocused&&field.Text=="RC"&&!Commit().IsEnabled;
            resize(550,595);await wait(260);
            Note("resize",retained&&AtStage(field)==x&&AtStage(Commit())==p&&Math.Abs(sheet.Opacity-1)<.01&&!Palette.Animate&&
                ReferenceEquals(iphone.SelectedItem,prior),new{retained,Palette.Animate,sheet.Opacity,old=x.ToString(),now=AtStage(field).ToString(),
                    was=p.ToString(),next=AtStage(Commit()).ToString()});
            var source=ios.SelectedItem;Press(field,Key.Escape);await wait(135);bool cleared=sheet.Active&&field.Text==""&&field.IsKeyboardFocused;
            Press(field,Key.Escape);await wait(145);
            Note("clearClose",cleared&&!sheet.Active&&ReferenceEquals(source,ios.SelectedItem)&&!sheet.IsHitTestVisible,new{cleared,sheet.Active,sheet.IsHitTestVisible,build=ios.Text});
            Navigate(Section.Guide);await wait(280);searchApn.Text="250-20";await wait(145);
            var before=operators.SingleOrDefault(x=>x.Button.IsVisible)?.Id;
            Locale.SetLanguage("en");await wait(175);bool en=RenderedItems<TextBlock>(stage).Any(t=>t.IsVisible&&t.Text.StartsWith("A network code"));
            var now=operators.SingleOrDefault(x=>x.Button.IsVisible)?.Id;
            await shot("apn-dark-en",1);
            Locale.SetLanguage("ru");await wait(220);bool ru=RenderedItems<TextBlock>(stage).Any(t=>t.IsVisible&&t.Text.StartsWith("Код сети"));
            Note("apnLocale",before==now&&now=="t2"&&en&&ru&&searchApn.Text=="250-20",new{before,now,en,ru,searchApn.Text});
            searchApn.Text="";await wait(240);
            var logos=operators.Select(op=>new {op.Id,resource=OperatorIdentity.Image(op.Id)!=null,
                image=MeasuredControls(op.Button).OfType<Border>().Any(g=>g.Background is ImageBrush brush&&
                    ReferenceEquals(brush.ImageSource,OperatorIdentity.Image(op.Id))&&g.ActualWidth>=24)}).ToArray();
            Note("icons",logos.Length>=10&&logos.All(x=>x.image&&x.resource),new{logos});
        }
        if(mode=="uxdensity")
        {
            foreach(var scheme in new[]{"light","dark"})
            {
                Locale.SetLanguage(scheme=="light"?"ru":"en");theme(scheme,false,false);await wait(190);
                LookupModel(iphone);await wait(220);await Terms("18 Pro Max");
                var field=Input();var buttons=Rows();var apply=RenderedItems<ActionButton>(sheet).Last(x=>x.IsVisible&&!x.IsEnabled);
                var dpi=VisualTreeHelper.GetDpi(stage);
                var box=new Border{UseLayoutRounding=true,SnapsToDevicePixels=true};
                TextOptions.SetTextFormattingMode(box,TextFormattingMode.Display);
                windowEdge.Child=null;
                try
                {
                    box.Child=stage;
                    foreach(int rate in new[]{100,125,150,175,200,225,250,275,300,125})
                    {
                        double factor=rate/100d;
                        VisualTreeHelper.SetRootDpi(box,new DpiScale(factor,factor));
                        box.InvalidateMeasure();box.Measure(new Size(550,595));box.Arrange(new Rect(0,0,550,595));box.UpdateLayout();
                        double actual=VisualTreeHelper.GetDpi(buttons).DpiScaleX;
                        var elements=MeasuredControls(sheet).ToArray();
                        var label=elements.OfType<TextBlock>().Where(t=>t.Text.Length>0&&t.ActualHeight>=8).ToArray();
                        var defects=label.Where(t=>InspectText(t) is "dots" or "orphan" or "empty").Select(t=>InspectText(t)+":"+t.Text).ToArray();
                        var captions=MeasuredControls(topbar).OfType<ActionButton>().Where(x=>x.Content is Vector v&&v.Symbol is "winMin" or "winMax" or "winClose"||x==quickTheme).ToArray();
                        var rectangles=captions.Select(c=>AtStage(c)).OrderBy(r=>r.X).ToArray();
                        var vectors=elements.Concat(MeasuredControls(topbar)).OfType<Vector>().Where(x=>x.ActualWidth>0).ToArray();
                        var hollow=vectors.Where(v=>VisualTreeHelper.GetDrawing(v) is not {Bounds.IsEmpty:false}).Select(x=>x.Symbol).ToArray();
                        var entries=buttons.Items.Cast<ListBoxItem>().Select(row=>AtStage(row)).ToArray();
                        var region=AtStage(buttons);
                        bool separated=AtStage(field).Bottom<=region.Top&&region.Bottom<=AtStage(apply).Top;
                        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(550*factor),(int)Math.Ceiling(595*factor),96*factor,96*factor,PixelFormats.Pbgra32);
                        bitmap.Render(box);
                        using var lines=new StringWriter();
                        TraceContrast(lines,bitmap,factor,scheme,Section.Downloads,label);
                        var colors=lines.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(t=>t.TrimEnd().Split('\t')).Where(c=>c.Length>=9).ToArray();
                        var ratios=colors.Where(c=>double.Parse(c[5],System.Globalization.CultureInfo.InvariantCulture)>=.52)
                            .Select(c=>new {caption=c[8],ratio=double.Parse(c[6],System.Globalization.CultureInfo.InvariantCulture)}).ToArray();
                        Note("dpi-"+scheme,actual==factor&&defects.Length==0&&entries.Length==2&&entries.All(r=>r.Top>=region.Top-1.1&&r.Bottom<=region.Bottom+1.1)&&
                            field.Text=="18 Pro Max"&&buttons.SelectedIndex==-1&&separated,new{rate,actual,defects,labels=label.Length,
                                list=region.ToString(),rows=entries.Select(x=>x.ToString()),input=field.Text,buttons.SelectedIndex,separated});
                        Note("title-"+scheme,captions.Length==4&&rectangles.All(r=>r.X>=0&&r.Right<=551&&r.Width>=30&&r.Height>=28)&&
                            rectangles.Skip(1).Select((r,i)=>r.Left>=rectangles[i].Right-.2&&Math.Abs(r.Top-rectangles[i].Top)<1.1).All(v=>v)&&
                            hollow.Length==0,new{rate,positions=rectangles.Select(r=>r.ToString()),vectors=vectors.Select(v=>v.Symbol),hollow});
                        Note("contrast-"+scheme,ratios.Length>=3&&ratios.All(x=>x.ratio>=4.5),new{rate,ratios});
                        if(rate is 100 or 300)SaveImage(bitmap,Path.Combine(folder,$"model-{scheme}-{rate}.png"));
                    }
                }
                finally{VisualTreeHelper.SetRootDpi(box,dpi);box.Child=null;windowEdge.Child=stage;}
                await wait(180);sheet.Dismiss();await wait(150);
            }
        }
        if(mode=="uxmodel")
        {
            var start=iphone.SelectedItem;
            iphone.Focus();Press(iphone,Key.M,true);await wait(235);
            Note("modelShortcut",sheet.Active&&Input().IsKeyboardFocused,new{sheet.Title,selected=iphone.Text});
            await Terms("18 Pro Max");
            var names=Captions();
            var results=Rows();
            Note("variants",Codes().Length==2&&Codes().Contains("iPhone19,3")&&Codes().Contains("iPhone19,7")&&
                 !Commit().IsEnabled&&iphone.SelectedItem==start&&names.Any(x=>x.Contains("A3473"))&&names.Any(x=>x.Contains("A3717")),
                 new{names,ids=Codes(),results.SelectedIndex,Commit().IsEnabled});
            await shot("variants-ru",1);
            Press(Input(),Key.Up);await wait(110);
            Note("upLast",results.SelectedIndex==results.Items.Count-1&&Commit().IsEnabled&&Input().IsKeyboardFocused&&iphone.SelectedItem==start,
                 new {results.SelectedIndex,results.Items.Count,Input().IsKeyboardFocused,selection=iphone.Text});
            Press(Input(),Key.Down);await wait(80);
            Note("endClamp",results.SelectedIndex==results.Items.Count-1&&iphone.SelectedItem==start,new {results.SelectedIndex,results.Items.Count});
            foreach(var (phrase,want) in new (string,string)[]{("17 PM","iPhone18,2"),("айфон 17 про макс","iPhone18,2"),("iPhone18,1","iPhone18,1"),
                 ("V64sAP","iPhone19,7"),("v64AP","iPhone19,3"),("iPhone 18 PM США","iPhone19,3"),("18 pm international","iPhone19,7")})
            {
                await Terms(phrase);
                bool has=RenderedItems<ListBox>(sheet).Any(l=>l.Name=="PickerMatches"&&l.IsVisible);
                var actual=has?Codes():[];
                Note("model:"+phrase,actual.SequenceEqual([want])&&Input().Text==phrase&&iphone.SelectedItem==start&&Commit().IsEnabled,
                     new{phrase,want,actual,Commit().IsEnabled});
            }
            await Terms("A3473 A3717");
            Note("conflict",!Commit().IsEnabled&&iphone.SelectedItem==start,new{Input().Text,Commit().IsEnabled});
            await Terms("A3717");Press(Input(),Key.Enter);await wait(245);
            Note("numberEnter",!sheet.Active&&iphone.SelectedItem is PhoneModel{Product:"iPhone19,7"},new{sheet.Active,model=iphone.Text});
            if(sheet.Active)sheet.Dismiss();
        }
        if(mode=="uxbuild")
        {
            resize(1350,826);await wait(140);
            var prior=(IosChoice)ios.SelectedItem;
            ios.Focus();Press(ios,Key.B,true);await wait(195);
            Note("buildShortcut",sheet.Active&&Input().IsKeyboardFocused,new{sheet.Active,sheet.Title,device=iphone.Text});
            if(!sheet.Active)
            {
                ios.IsDropDownOpen=true;await wait(210);
                var bar=(ContentControl)ios.Template.FindName("PART_Families",ios);
                click(BookVisual<ActionButton>(bar).Single(x=>x.Name=="SearchBuilds"));await wait(225);
            }
            var list=Rows();
            var menu=ios.Items.Cast<IosChoice>().ToArray();
            foreach(var label in new[]{"бета","RC"})
            {
                await Terms(label);
                string channel=label=="бета"?"beta":"rc";
                var expected=menu.Where(x=>x.Channel==channel).Select(x=>x.Build);
                Note("channel:"+label,Codes().Length>0&&Codes().SequenceEqual(expected)&&!Commit().IsEnabled&&ReferenceEquals(ios.SelectedItem,prior),
                    new{label,expected,actual=Codes(),Commit().IsEnabled});
            }
            await Terms("бета");await shot("build-ru",1);
            Press(Input(),Key.Down);var first=list.SelectedIndex;Press(Input(),Key.PageDown);await wait(180);
            int after=list.SelectedIndex;Press(Input(),Key.PageUp);await wait(160);
            Note("page",first==0&&after>1&&list.SelectedIndex==0&&Input().IsKeyboardFocused&&ReferenceEquals(ios.SelectedItem,prior),
                new{first,after,list.SelectedIndex,list.Items.Count,Input().IsKeyboardFocused});
            var exact=menu.First(x=>x.Channel=="beta"&&x!=prior);
            var raw=exact.Describe("iOS");await Terms(raw);
            Note("exactBuild",Codes().SequenceEqual([exact.Build])&&Commit().IsEnabled&&ReferenceEquals(ios.SelectedItem,prior),
                 new{raw,codes=Codes(),Commit().IsEnabled});
            await Terms("iPadOS "+exact.DisplayLabel+exact.BuildSuffix);
            Note("otherOS",Codes().Length==0&&!Commit().IsEnabled,new{Input().Text,codes=Codes(),Commit().IsEnabled});
            await shot("wrong-os",1);
            await Terms(raw);Press(Input(),Key.Enter);await wait(310);
            Note("buildCommit",!sheet.Active&&ios.SelectedItem is IosChoice r&&r.Build==exact.Build,
                 new {sheet.Active,want=exact.Build,actual=ios.SelectedItem?.ToString()});
            if(sheet.Active)sheet.Dismiss();await wait(150);
            var priorMenu=ios.ItemsSource;
            var retained=ios.SelectedItem;
            LookupBuild();await wait(185);await Terms(prior.Build);
            loadingPickers=true;
            try
            {
                ios.ItemsSource=menu.Where(x=>x!=prior).ToArray();ios.SelectedItem=retained;
                click(Commit());await wait(165);
                var input=RenderedItems<TextBox>(sheet).Single();
                var changed=RenderedItems<TextBlock>(sheet).FirstOrDefault(t=>t.Text.Contains("Список обновился."))?.Text;
                Note("stale",sheet.Active&&!Commit().IsEnabled&&ReferenceEquals(ios.SelectedItem,retained)&&input.Text==prior.Build&&
                    input.IsKeyboardFocused&&input.IsEnabled&&Codes().Length==0&&changed!=null,
                    new{sheet.Active,changed,actual=ios.SelectedItem?.ToString(),want=retained?.ToString(),prior.Build,input.Text,input.IsEnabled,input.IsKeyboardFocused,hits=Codes()});
                await shot("stale-menu",1);
                if(input.IsEnabled)
                {
                    await Terms(exact.Build);
                    Note("resume",Commit().IsEnabled&&Codes().SequenceEqual([exact.Build])&&ReferenceEquals(ios.SelectedItem,retained),new{Commit().IsEnabled,hits=Codes()});
                }
            }
            finally
            {
                sheet.Dismiss();ios.ItemsSource=priorMenu;ios.SelectedItem=retained;loadingPickers=false;
            }
        }
        if(mode=="uxnames")
        {
            Navigate(Section.Guide);await wait(235);
            foreach(var (phrase,ids) in new (string,string)[]{("МТС РФ","mts"),("МТС РБ","mtsby"),("250-20","t2"),("25002","mega"),
                ("250-11","yota"),("25050","sber"),("257-02","mtsby"),("250-02 Yota",""),("250-20 СберМобайл",""),("25020 РБ",""),
                ("МТС РФ РБ",""),("25002 25011",""),("250-02 РФ","mega"),("25011 Yota","yota"),("25099","beeline")})
            {
                searchApn.Text=phrase;await wait(42);
                var actual=string.Join("|",operators.Where(x=>x.Button.Visibility==Visibility.Visible).Select(x=>x.Id));
                Note("apn:"+phrase,actual==ids&&searchApn.Text==phrase,new{phrase,ids,actual});
            }
            searchApn.Text="250-20";await wait(120);await shot("apn-code",1);
            searchApn.Text="МТС РБ";await wait(75);searchApn.Focus();Press(searchApn,Key.Enter);await wait(155);
            bool details=guideSelection=="mtsby"&&guideDetails.IsVisible;
            Press(guideBack,Key.Escape);await wait(140);
            Note("countryReturn",details&&guideSelection=="mtsby"&&countries.IsVisible&&searchApn.Text=="МТС РБ"&&
                operators.Single(x=>x.Id=="mtsby").Button.IsKeyboardFocused,new{details,guideSelection,searchApn.Text,countries.IsVisible});
            searchApn.Clear();await wait(180);guideScroll.ScrollToEnd();await wait(190);
            var entry=operators.Last(x=>x.Button.IsVisible);entry.Button.Focus();await wait(105);
            var oldOffset=guideScroll.VerticalOffset;
            click(entry.Button);await wait(165);click(guideBack);await wait(250);
            Note("apnReturn",guideSelection==entry.Id&&entry.Button.IsKeyboardFocused&&oldOffset>10&&Math.Abs(oldOffset-guideScroll.VerticalOffset)<2,
                new{guideSelection,entry.Id,entry.Button.IsKeyboardFocused,oldOffset,guideScroll.VerticalOffset,guideScroll.ScrollableHeight});
            await shot("apn-return",1);
        }
        if(mode=="uxreturn")
        {
            Navigate(Section.Library);await wait(200);BookTab(true);await wait(150);
            var expected=bookRows.Select(x=>x.Id).ToArray();
            var chosen=bookRows[Math.Min(18,bookRows.Count-2)];
            string[] filters=bookSelected.Select(x=>x.ToString()!).ToArray();
            string query=bookQuery.Text;
            chosen.Button.Focus();await wait(170);
            bookScroll.ScrollToVerticalOffset(Math.Max(0,bookScroll.VerticalOffset+63));await wait(135);
            double offset=bookScroll.VerticalOffset;
            click(chosen.Button);await wait(200);
            bool open=bookHasDetails&&bookBack.IsVisible&&bookKey==chosen.Id;
            if(open)Press(bookBack,Key.Escape);await wait(245);
            var snapshot=new{open,chosen.Id,bookKey,chosen.Button.IsKeyboardFocused,q=bookQuery.Text,filters,offset,bookScroll.VerticalOffset,expected};
            Note("bookReturn",open&&chosen.Button.IsKeyboardFocused&&query==bookQuery.Text&&bookKey==chosen.Id&&bookRows.Select(x=>x.Id).SequenceEqual(expected)&&
                 bookSelected.Select(x=>x.ToString()).SequenceEqual(filters)&&offset>60&&Math.Abs(offset-bookScroll.VerticalOffset)<2,snapshot);
            await shot("book-return",1);
            bookQuery.Focus();bookQuery.Text="Vodafone";await wait(200);
            int n=bookRows.Count;
            var last=bookRows[^1];
            last.Button.Focus();await wait(130);click(last.Button);await wait(170);
            if(bookHasDetails&&bookBack.IsVisible)Press(bookBack,Key.Escape);await wait(190);
            Note("bookQuery",last.Button.IsKeyboardFocused&&bookKey==last.Id&&bookQuery.Text=="Vodafone"&&n==bookRows.Count&&n>1,
                new{last.Id,bookKey,bookQuery.Text,n,last.Button.IsKeyboardFocused});
            bookQuery.Clear();await wait(160);bookQuery.Focus();
            Press(bookQuery,Key.Down);await wait(165);
            var from=bookRows.FindIndex(x=>x.Button.IsKeyboardFocused);
            if(from>=0)Press(bookRows[from].Button,Key.Down);await wait(120);
            int to=bookRows.FindIndex(x=>x.Button.IsKeyboardFocused);
            Note("bookNavigation",from>=0&&to==from+1&&!bookHasDetails,new{from,to,bookHasDetails,count=bookRows.Count});
            var more=BookVisual<ActionButton>(bookIndex).First(x=>AutomationProperties.GetName(x)=="Показать ещё");
            click(more);await wait(160);
            var anchor=bookRows[47];anchor.Button.Focus();await wait(230);
            var retained=bookRows.Select(x=>x.Id).ToArray();
            var start=bookScroll.VerticalOffset;
            Press(anchor.Button,Key.F5);await wait(345);
            Note("refresh",bookRows.Any(x=>x.Id==anchor.Id&&x.Button.IsKeyboardFocused)&&start>0&&Math.Abs(start-bookScroll.VerticalOffset)<2&&
                retained.SequenceEqual(bookRows.Select(x=>x.Id)),new{anchor.Id,start,bookScroll.VerticalOffset,initial=retained.Length,currentCount=bookRows.Count,
                focused=bookRows.FirstOrDefault(x=>x.Button.IsKeyboardFocused).Id});
            await shot("book-refresh",1);
            resize(1270,810);Navigate(Section.Downloads);await wait(340);
            downloads.Reset();downloads.QueryBox.Text="Vodafone";await wait(270);
            downloads.Model.Order(OrderByProfile.Region);downloads.Filter(ProfileFilter.Remote);await wait(185);
            var seen=downloads.Model.View.Cast<ProfileRow>().Select(x=>x.Key).ToArray();
            var exact=downloads.Model.View.Cast<ProfileRow>().ElementAt(Math.Min(13,seen.Length-1));
            downloads.Select(exact);await wait(165);
            var item=(ListBoxItem)downloads.List.ItemContainerGenerator.ContainerFromItem(exact);
            item.Focus();await wait(180);
            var y=downloads.Viewport!.VerticalOffset;
            Press(item,Key.Enter);await wait(255);
            bool opened=sheet.Active;string header=sheet.Title;
            if(opened)sheet.Dismiss();await wait(220);
            Note("catalogContext",opened&&downloads.Selected==exact&&downloads.QueryBox.Text=="Vodafone"&&item.IsKeyboardFocused&&
                downloads.Model.Sort==OrderByProfile.Region&&downloads.Model.Filter==ProfileFilter.Remote&&y>5&&Math.Abs(y-downloads.Viewport!.VerticalOffset)<2&&
                downloads.Model.View.Cast<ProfileRow>().Select(x=>x.Key).SequenceEqual(seen),
                new{header,opened,exact.Key,now=downloads.Selected?.Key,y,after=downloads.Viewport!.VerticalOffset,order=downloads.Model.Sort.ToString(),
                    filter=downloads.Model.Filter.ToString(),item.IsKeyboardFocused,rows=seen});
        }
        if(mode=="uxsearch")
        {
            foreach(var (query,want) in new (string,string)[]{("МТС РФ","MTS_ru"),("МТС РБ","MTS_by"),("250-20","Tele2_ru"),("25002","MegaFon_ru"),
                ("@CY =MTN_cy","MTN_cy|MTN_cy"),("25002 Yota",""),("25011 Yota","MegaFon_Yota_ru"),
                ("25020 СберМобайл",""),("25050 СберМобайл","Tele2_Sberbank_ru")})
            {
                downloads.FocusSearch();downloads.QueryBox.Text=query;Press(downloads.QueryBox,Key.Down);await wait(185);
                var hit=string.Join("|",downloads.Model.View.Cast<ProfileRow>().Select(x=>x.Name));
                Note("catalog:"+query,hit==want&&downloads.QueryBox.Text==query&&!sheet.Active&&!busy,
                    new{query,want,hit,details=sheet.Active,focus=downloads.List.IsKeyboardFocusWithin});
            }
            Press(downloads.QueryBox,Key.D,true);await wait(178);
            foreach(var (query,want) in new (string,string)[]{("мщцшаш","VoWiFi"),("фзт","APN"),("вай фай приоритет","priority")})
            {
                await Terms(query);
                var match=RenderedItems<ActionButton>(sheet).First(b=>b.Name=="GlossaryTerm"&&b.IsVisible);
                var correction=RenderedItems<TextBlock>(sheet).FirstOrDefault(t=>t.Text.Contains("С учётом раскладки"))?.Text??"";
                Note("glossary:"+query,(string?)match.Tag==want&&Input().Text==query&&((query.Length<10)==(correction!="")),
                     new{query,want,match.Tag,Input().Text,correction});
                if(want=="VoWiFi")await shot("glossary-ru",1);
            }
            if(sheet.Active)sheet.Dismiss();
        }
        if(mode=="uxscreen")
        {
            KeyReference();await wait(190);
            var keys=RenderedItems<TextBlock>(sheet).Select(x=>x.Text).Where(s=>s.StartsWith("Ctrl +")).ToArray();
            Note("reference",keys.Contains("Ctrl + M")&&keys.Contains("Ctrl + B"),new {keys});
            sheet.Dismiss();await wait(140);
            Locale.SetLanguage("en");theme("dark",false,false);await wait(200);
            LookupBuild();await wait(210);await Terms("RC");
            var field=Input();var rows=Rows();double initial=AtStage(field).Top;
            foreach(var scale in new[]{1d,1.25,1.5,2,2.5,3})
            {
                string stamp="build-en-"+Math.Round(scale*100);
                await shot(stamp,scale);
                var b=AtStage(field);
                var l=AtStage(rows);
                var button=AtStage(Commit());
                var dim=VisualTreeHelper.GetDpi(stage);
                Note(stamp,field.IsKeyboardFocused&&b.Bottom<=l.Top&&l.Bottom<=button.Top&&button.Bottom<=stage.ActualHeight&&
                    b.Left>=0&&b.Right<=stage.ActualWidth&&Math.Abs(initial-b.Top)<1.1&&!Palette.Animate,
                    new{render=scale,actual=dim.DpiScaleX,field=b.ToString(),list=l.ToString(),commit=button.ToString(),stage.ActualWidth,stage.ActualHeight,
                        sheet.Title,field.Text,field.IsKeyboardFocused});
            }
            await Terms("missing");double empty=AtStage(field).Top;
            await Terms("beta");double valid=AtStage(field).Top;
            Note("still",Math.Abs(initial-empty)<=1&&Math.Abs(initial-valid)<=1&&field.IsKeyboardFocused,new{initial,empty,valid});
            sheet.Dismiss();await wait(180);
            theme("system",true,false);resize(1280,790);await wait(240);
            LookupModel(iphone);await wait(280);await Terms("18 Pro Max");await shot("model-en-system",1);
            var english=Captions();
            var enTitle=sheet.Title;
            await Terms("18 PM international");
            var enCodes=RenderedItems<ListBox>(sheet).Any(l=>l.Name=="PickerMatches"&&l.IsVisible)?Codes():[];
            Note("localizedMarket",enCodes.SequenceEqual(["iPhone19,7"]),new{codes=enCodes,Input().Text});
            sheet.Dismiss();await wait(235);
            Locale.SetLanguage("ru");theme("light",false,false);await wait(245);
            LookupModel(iphone);await wait(265);await Terms("18 Pro Max");
            Note("switch",english.All(x=>!x.Any(c=>c is >= 'А' and <= 'я'))&&Captions().Any(x=>x.Contains("США"))&&
                Captions().Length==english.Length&&enTitle!=sheet.Title,new{english,ru=Captions(),enTitle,sheet.Title});
            sheet.Dismiss();
        }
        Note("isolated",reads==fake.readAttempts&&!writing&&!busy,new{reads,fake.readAttempts,writing,busy});
        Lab.Require(findings.Count==0,"UX requirements, deviations · "+string.Join(", ",findings));
    }
}
#endif
