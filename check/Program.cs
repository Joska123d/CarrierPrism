using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CarrierPrism;
using System.Text;
using System.Text.RegularExpressions;

Console.OutputEncoding=new UTF8Encoding(false);

if(args is ["--verify-release", var expected])
{
    var provider=ReferenceFeed.GitHub;
    var listing=provider.Check(CancellationToken.None).GetAwaiter().GetResult();
    if(listing is null||listing.Digest!=expected.ToUpperInvariant())throw new InvalidDataException("Unexpected guide digest");
    var candidate=provider.Download(listing,"",CancellationToken.None).GetAwaiter().GetResult();
    var report=candidate.Info??throw new InvalidDataException("No preview");
    if(report.Count<1||report.Length!=listing.Bytes||candidate.Bytes is null||CarrierPrism.Transfer.ReferencePack.Hash(candidate.Bytes)!=listing.Digest)
        throw new InvalidDataException("Wrong guide");
    Console.WriteLine($"OK {listing.Tag} | {listing.FileName} | {report.Document.Data.Snapshots.Length} | {report.Count} | {report.Length} | {listing.Digest}");
    return;
}
if (args.Length is < 1 or > 2 || args[0].StartsWith("--",StringComparison.Ordinal))
    throw new ArgumentException("Expected a screenshot directory and an optional fixture directory, <fixtures> --boundaries, or --verify-release <SHA256>.");
// Resolve arguments at the CLI boundary. App file readers deliberately reject relative paths.
args[0]=Path.GetFullPath(args[0]);
if(args.Length==2&&args[1]=="--boundaries"){Boundary.Run(args[0]);return;}
if(args.Length==2)
{
    args[1]=Path.GetFullPath(args[1]);
    if(!Directory.Exists(args[1]))throw new DirectoryNotFoundException(args[1]);
}
Directory.CreateDirectory(args[0]);
AppBuilder.Configure<PrismApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false})
    .WithInterFont().SetupWithoutStarting();
Library.Check();
ImportedHistory.SelfTest();
var lab=Directory.CreateTempSubdirectory("PrismFixture-");
try
{
    var sample=Path.Combine(lab.FullName,"PLAN.JSON");
    byte[] buffer=new byte[ImportedHistory.Limit+1];
    File.WriteAllText(sample,"{}");
    var record=Task.Run(()=>MainWindow.ReadRecord(sample,buffer)).GetAwaiter().GetResult();
    Require(record.Leaf=="plan.json"&&record.Length==2,"local file and upper case extension");
    File.WriteAllBytes(sample,new byte[ImportedHistory.Limit+20]);
    var oversized=Task.Run(()=>MainWindow.ReadRecord(sample,buffer)).GetAwaiter().GetResult();
    Require(oversized.Length==buffer.Length,"bounded read");
    File.Delete(sample);
}
finally{lab.Delete();}
var window=new MainWindow(Path.Combine(Path.GetTempPath(),"CrossEmpty-"+Guid.NewGuid().ToString("N")));
window.Show();
void Pump(){Dispatcher.UIThread.RunJobs();window.UpdateLayout();Dispatcher.UIThread.RunJobs();}
T Get<T>()where T:Control=>window.GetVisualDescendants().OfType<T>().First();
string All()=>string.Join("|",window.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text));
void Require(bool test,string name){if(!test)throw new Exception(name);Console.WriteLine("OK "+name);}
void Snap(string file)
{
    Pump();
    using var shot=window.CaptureRenderedFrame()??throw new InvalidOperationException("render failed");
    shot.Save(Path.Combine(args[0],file+".png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    if(file.Contains("-en-"))Require(!Regex.IsMatch(All(),"[А-я]"),"English "+file);
}
void Search(string text){var box=window.GetVisualDescendants().OfType<TextBox>().First(t=>t.IsEffectivelyVisible);box.Text=text;Pump();}
foreach(bool en in new[]{false,true})
foreach(bool dark in new[]{false,true})
foreach(int i in new[]{0,1,2,3})
{
    window.Width=dark?890:1140;window.Height=dark?570:764;
    window.Navigate(i,en,dark);Pump();Snap("screen-"+(en?"en":"ru")+"-"+(dark?"dark":"light")+"-"+i);
}
window.Navigate(0,false,false);Pump();
Get<ComboBox>().SelectedIndex=1;Pump();
Require(Get<ListBox>().SelectedItem?.ToString()=="Tele2_ru   74.0","selection follows version change");
Get<ComboBox>().SelectedIndex=0;Pump();
Search("25020");
Require(Get<ListBox>().ItemCount==1&&All().Contains("Tele2_ru"),"lookup t2");
Get<Button>();var pin=window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()=="Сравнить с…");
pin.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Pump();
Search("=MobiCom_mn");
Require(All().Contains("Tele2_ru")&&All().Contains("MobiCom_mn"),"comparison");
Get<CheckBox>().IsChecked=true;Pump();
Snap("comparison");
Search("@CY =MTN_cy");
bool OnlyMtn(string version) => Get<ListBox>().ItemCount==1 &&
    Get<ListBox>().Items[0]?.ToString()?.StartsWith("MTN_cy   "+version,StringComparison.Ordinal)==true;
Require(OnlyMtn("73.0"),"firmware only");
Button? OriginButton(string prefix)=>window.GetVisualDescendants().OfType<Button>().SingleOrDefault(
    b=>b.IsEffectivelyVisible && b.Content is string z && z.StartsWith(prefix+"  ",StringComparison.Ordinal));
void Origin(string prefix)
{
    (OriginButton(prefix)??throw new InvalidOperationException(prefix)).RaiseEvent(
        new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Pump();
}
Origin("Комплект");
Require(OnlyMtn("72.0")&&Get<ListBox>().SelectedIndex==-1&&
    !window.GetVisualDescendants().OfType<CheckBox>().Any(),"no silent kit substitution");
Get<ListBox>().SelectedIndex=0;Pump();
Require(All().Contains("Из комплекта"),"bundled flag visible");
Snap("bundled");
Origin("Прошивка");
Require(OnlyMtn("73.0")&&Get<ListBox>().SelectedIndex==-1,"no silent firmware substitution");
Get<ListBox>().SelectedIndex=0;Pump();
Get<ComboBox>().SelectedIndex=Array.FindIndex(Library.Book.Snapshots,
    s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24D5036h");Pump();
Require(OnlyMtn("74.5.1")&&OriginButton("Комплект")==null,"beta contains only its own profile");
Snap("beta");
Get<ComboBox>().SelectedIndex=3;Pump();
Require(!window.GetVisualDescendants().OfType<CheckBox>().Any(),"no stale comparison in another catalog");
Search("=MegaFon_ru");Pump();
Require(All().Contains("поддержку звонков и SMS"),"iPad data fields separated");Snap("tablet");
window.Navigate(1,true,false);Pump();Search("A3523");Require(All().Contains("iPhone18,1"),"A-number");
window.GetVisualDescendants().OfType<TextBox>().Last().Text="24B156";Pump();
Require(All().Contains("27.2.1 (24B156)"),"build search");Snap("build-en-check");
window.Navigate(2,false,false);Pump();Search("мщцшаш");Require(All().Contains("VoWiFi"),"inverse layout");
string hash=new('a',64);
window.Display("plan.json",Encoding.UTF8.GetBytes($$"""{"before":"{{hash}}","after":"{{hash}}","slots":[{"slot":"kOne","plmn":"25020","bundle":"MTN_cy.bundle"}]}"""));
window.Navigate(3,false,false);Pump();
Get<ComboBox>().SelectedIndex=2;Pump();Snap("history");
Require(All().Contains("AirLift")&&All().Contains("MTN_cy")&&!All().Contains(hash)&&!All().Contains("25020"),"safe summary");
window.Navigate(3,true,true);Pump();Snap("history-en-test");
var jump=window.GetVisualDescendants().OfType<Button>().First(b=>b.Content is TextBlock t&&t.Text=="MTN_cy   →");
jump.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Pump();
Require(Get<ListBox>().ItemCount==1&&OnlyMtn("73.0"),"history jump to firmware only");
window.Navigate(2,true,true);Pump();Search("IMS");Require(All().Contains("IMS"),"glossary");
window.Close();
EditionChecks.Run(args[0]);
if(args.Length==2)
{
    FeedChecks.Run(args[1]);
    ComparisonChecks.Run(args[1]);
    var suite=Directory.CreateTempSubdirectory("CrossFlow-");
    string Pack(string name)=>Path.Combine(args[1],name+".cprx");
    string saved=Path.Combine(suite.FullName,"Reference.cprs");
    void Observe(string k,bool ok,string note)
    {
        if(!ok)throw new InvalidDataException(k+" "+All()[..Math.Min(380,All().Length)]);
        Console.WriteLine(k+" | "+note);
    }
    void Wait(Task task)
    {
        for(int i=0;i<2000&&(!task.IsCompleted||window.ReferenceBusy);i++){Pump();Thread.Sleep(6);}
        if(!task.IsCompleted||window.ReferenceBusy)throw new TimeoutException();
        task.GetAwaiter().GetResult();Pump();
    }
    void Click(string caption)
    {
        var b=window.GetVisualDescendants().OfType<Button>().First(b=>b.Content?.ToString()==caption&&b.IsEnabled);
        b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Pump();
    }
    try
    {
        CrossRegression.Run(suite.FullName,Pack("Pair"));
        window=new MainWindow(suite.FullName){Width=890,Height=570};window.Show();Pump();
        window.Navigate(0,false,true);Pump();Click("Справочник…");
        Wait(window.OpenReference(Pack("Pair")));Snap("transfer-ru-dark");
        Observe("preview-ru",All().Contains("Профилей 2")&&All().Contains("Tele2_ru 73.0")&&All().Contains("MobiCom_mn 73.0")&&All().Contains("UTC")&&All().Contains("байт")&&
            All().Contains("SHA-256")&&All().Contains("Авторство не подтверждено")&&All().Contains("V53AP")&&!File.Exists(saved),
            "до записи видны источник, дата UTC, число профилей, размер, SHA-256, плата и предел проверки");
        window.Navigate(4,true,false);Pump();Snap("transfer-en-light");
        Observe("preview-en",All().Contains("2 profiles")&&All().Contains("Apply set")&&All().Contains("unverified")&&!File.Exists(saved),
            "после смены языка выбранный набор сохранён, нет преждевременной записи");
        Click("Cancel");Observe("preview-cancel",window.PendingReference==null&&!File.Exists(saved),"кнопка отмены сбрасывает только просмотр");
        window.Navigate(4,false,false);Pump();
        Wait(window.OpenReference(Pack("Full")));
        void ConfirmActions(string name,string apply,string cancel,bool english)
        {
            Button Action(string caption)=>window.GetVisualDescendants().OfType<Button>().Single(b=>b.Content as string==caption);
            double Y(string caption)
            {
                var b=Action(caption);
                var point=b.TranslatePoint(default,window)??throw new InvalidDataException(caption);
                if(!b.IsEffectivelyVisible||!b.IsEnabled||point.Y<0||point.X<0||
                    point.Y+b.Bounds.Height>window.ClientSize.Height||point.X+b.Bounds.Width>window.ClientSize.Width||
                    b.GetVisualAncestors().OfType<ScrollViewer>().Any())throw new InvalidDataException("Action clipped or scrollable");
                return point.Y;
            }
            var y=Y(apply);
            var toggles=window.GetVisualDescendants().OfType<Expander>().ToArray();
            var scroll=toggles.First().GetVisualAncestors().OfType<ScrollViewer>().First();
            bool sources=All().Contains(english?"Firmware  679   ·   Bundled  2":"Прошивка  679   ·   Комплект  2");
            Observe(name+"-top",toggles.Length==19&&toggles.All(x=>x.Content==null)&&sources&&Math.Abs(Y(cancel)-y)<1&&!File.Exists(saved),
                "оба действия видны, прошивка и комплект разделены, списки ещё не созданы");
            toggles[0].IsExpanded=true;Pump();
            var list=(ListBox)toggles[0].Content!;
            Observe(name+"-open",list.ItemCount==681&&Math.Abs(Y(apply)-y)<1&&Math.Abs(Y(cancel)-y)<1,"раскрытие состава не сдвигает действия");
            toggles[0].IsExpanded=false;Pump();
            scroll.ScrollToEnd();Pump();
            Observe(name+"-end",toggles[0].Content==null&&scroll.Offset.Y>0&&Math.Abs(Y(apply)-y)<1&&Math.Abs(Y(cancel)-y)<1,
                "список освобождён, действия на месте в конце страницы");
            scroll.ScrollToHome();Pump();
        }
        ConfirmActions("full-ru","Применить набор","Отмена",false);Snap("full-ru");
        window.Navigate(4,true,true);Pump();
        ConfirmActions("full-en","Apply set","Cancel",true);Snap("full-en");
        Click("Cancel");Observe("full-cancel",window.PendingReference==null&&!File.Exists(saved),"крупный набор не сохраняется при отмене");
        var load=window.OpenReference(Pack("Full"));window.Navigate(2,false,false);Wait(load);
        window.Navigate(4,false,false);Pump();
        Observe("late",window.PendingReference==null&&!All().Contains("Применить набор")&&!File.Exists(saved),
            "завершение проверки большого набора после ухода не открыло скрытое подтверждение");
        Wait(window.OpenReference(Pack("Pair")));Click("Применить набор");Wait(Task.CompletedTask);
        Click("Сравнить с…");
        Get<ListBox>().SelectedIndex=1;Pump();
        Get<CheckBox>().IsChecked=true;Pump();
        Observe("pair",All().Contains("14 / 31")&&All().Contains("автор не подтверждён"),"открыта локальная пара, отличия видны вместе с оговоркой об авторстве");
        Click("Справочник…");Wait(window.OpenReference(Pack("Tablet")));Click("Применить набор");Wait(Task.CompletedTask);
        Observe("switch",All().Contains("поддержку звонков и SMS")&&!All().Contains("14 / 31")&&
            !window.GetVisualDescendants().OfType<CheckBox>().Any()&&Get<ListBox>().ItemCount==1,
            "после замены пары на планшетный набор старой базы сравнения нет, предупреждение про голосовые функции видно");
        var second=window.CurrentReference?.Sha256;window.Close();
        window=new MainWindow(suite.FullName);window.Show();Wait(Task.CompletedTask);
        Observe("resume",window.CurrentReference?.Sha256==second&&second!=null&&Get<ListBox>().ItemCount==1,
            "новое окно восстановило тот же набор по SHA-256, без доступа к исходному пути");
        window.Navigate(3,true,false);window.Display("plan.json",HistoryBoundary.Plan("MTN_cy"));window.Navigate(3,true,false);Pump();
        var go=window.GetVisualDescendants().OfType<Button>().First(b=>b.Content is TextBlock t&&t.Text=="MTN_cy   →");
        go.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Pump();
        Observe("jump",All().Contains("Built-in examples")&&OnlyMtn("73.0"),
            "для отсутствующего MTN_cy выполнен переход на явно отмеченные встроенные примеры без замены сохранённого набора");
        Click("Reference…");Wait(window.ReloadReference());
        Observe("local-again",window.CurrentReference?.Sha256==second,"при перечитывании доступен прежний пользовательский набор");
        Wait(window.OpenPrevious());Click("Apply set");Wait(Task.CompletedTask);
        Observe("ui-restore",Get<ListBox>().ItemCount==2&&window.CurrentReference?.Count==2,"по кнопке восстановлены обе первоначальные строки");
        window.Close();
        File.WriteAllBytes(saved,[0,1,2,3]);
        window=new MainWindow(suite.FullName);window.Show();Wait(Task.CompletedTask);
        window.Navigate(0,false,false);Pump();
        Observe("fallback",All().Contains("Не удалось открыть сохранённые")&&Get<ComboBox>().ItemCount==19&&new FileInfo(saved).Length==4,
            "повреждённое сохранение оставлено на месте, открыт встроенный каталог с отдельной пометкой");
        window.Close();
    }
    finally{if(File.Exists(saved))File.Delete(saved);suite.Delete();}
}
Console.WriteLine("Complete");
