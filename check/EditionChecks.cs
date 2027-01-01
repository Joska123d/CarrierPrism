using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CarrierPrism;
using System.Text.RegularExpressions;

internal static class EditionChecks
{
    internal static void Run(string output)
    {
        var index=Library.Archive;
        int n=0,test=0;
        void Need(bool condition,string id){if(!condition)throw new InvalidDataException(id);test++;}
        foreach(var page in index.All)
        {
            var set=index.Open(page);
            Need(index.Match(set.Target)==page&&set.Files.Length==page.Count&&!set.Files.Any(r=>r.Bundled),page.Title);
            Need(set.Files.GroupBy(f=>f.Name).All(g=>g.Count()==1),"unique carrier");
            foreach(var file in set.Files)
            {
                if(file.Notes is not {Length:31} notes||notes.Any(t=>t.Value=="Нет данных"||
                    t.Source.Length==0||t.English.Length==0||t.EnglishSource.Length==0))
                    throw new InvalidDataException(page.Build+" missing cell");
                n++;
            }
        }
        Need(n==372920,"archive size");
        var available=Library.Devices("18 Pro Max");
        Need(available.Length==2,"device variants");
        var pageA=index.For(available[0].Product)[0];
        Need(index.Match(available[0] with{Hardware=available[1].Hardware},pageA.Release)==null,"no board alias");
        try{index.Open(pageA with {});throw new InvalidOperationException("foreign page");}catch(InvalidDataException){test++;}
        var window=new MainWindow(Path.Combine(Path.GetTempPath(),"CrossUI-"+Guid.NewGuid().ToString("N"))){Width=890,Height=570};
        void Pump(){Dispatcher.UIThread.RunJobs();window.UpdateLayout();Dispatcher.UIThread.RunJobs();}
        IEnumerable<T> All<T>()where T:Control=>window.GetVisualDescendants().OfType<T>().Where(t=>t.IsEffectivelyVisible);
        string Seen()=>string.Join('|',All<TextBlock>().Select(t=>t.Text));
        void Click(string text)
        {
            var b=All<Button>().FirstOrDefault(b=>b.Content is string z && z.StartsWith(text,StringComparison.Ordinal))
                ??throw new InvalidDataException("button not found: "+text);
            b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Pump();
        }
        void Image(string file)
        {
            Pump();
            using var shot=window.CaptureRenderedFrame()??throw new InvalidOperationException("render failed");
            shot.Save(Path.Combine(output,file+".png"),new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            if(file.Contains("-en-"))Need(!Regex.IsMatch(Seen(),"[А-я]"),file);
        }
        try
        {
            window.Show();Pump();
            window.Navigate(1,false,true);Pump();
            All<TextBox>().First().Text="A3523";Pump();
            All<TextBox>().Last().Text="24D5036h";Pump();
            Need(Seen().Contains("iPhone 17 Pro")&&Seen().Contains("24D5036h")&&!Seen().Contains("24D5036l"),"release filter");
            All<CheckBox>().First().IsChecked=true;Pump();
            Image("edition-ru-filter");
            Click("Профили · 680");
            Need(All<ListBox>().Single().ItemCount==680&&Seen().Contains("24D5036h")&&!Seen().Contains("Комплект  "),"exact archive");
            All<TextBox>().Single().Text="=MTN_cy";Pump();
            Need(All<ListBox>().Single().ItemCount==1&&Seen().Contains("74.5.1")&&!Seen().Contains("72.0"),"kit excluded");
            Click("Версии");Image("edition-ru-history");
            Need(Seen().Contains("24D5036l")&&Seen().Contains("24B156"),"timeline visible");
            Click("Сравнить");
            Need(Seen().Contains("24D5036h")&&Seen().Contains("24D5036l")&&Seen().Contains(" / 31"),"release pair");
            Image("edition-ru-compare");
            window.Navigate(5,true,false);Pump();
            Need(All<TextBox>().Single().Text=="=MTN_cy"&&Seen().Contains("24D5036l"),"language and theme");
            Image("edition-en-compare");
            Click("End comparison");
            var dropdown=All<ComboBox>().Single();
            dropdown.SelectedIndex=dropdown.Items.OfType<string>().ToList().FindIndex(s=>s.Contains("24B156"));Pump();
            Need(Seen().Contains("73.0")&&!Seen().Contains("72.0")&&!Seen().Contains("74.5.1"),"no stale fields");
            Click("‹  Back");Need(All<TextBox>().Last().Text=="24D5036h"&&All<CheckBox>().First().IsChecked==true,"back and filter");
            All<TextBox>().Last().Text="";Pump();
            Need(All<Button>().Count(b=>b.Content is string c&&c.StartsWith("Profiles · ",StringComparison.Ordinal))==9,"available only");
            Image("edition-en-device");
            window.Navigate(0,false,false);Pump();
            Need(All<ComboBox>().Single().ItemCount==19&&Seen().Contains("Tele2_ru")&&Seen().Contains("Правило РФ"),"no cursor leakage");
            Click("Все каталоги  ·");
            Need(All<CheckBox>().First().IsChecked==true&&Seen().Contains("iPhone18,1"),"shortcut to archive");
            Click("FAQ");All<TextBox>().Single().Text="AirLift";Pump();
            Need(Seen().Contains("plan.json")&&Seen().Contains("AirLift"),"recovery FAQ");
            Image("edition-ru-faq");
            window.Navigate(6,true,false);Pump();
            Need(Seen().Contains("AirLift")&&Seen().Contains("record"),"search across language");
            Image("edition-en-faq");
            Click("‹  Back");Need(Seen().Contains("iPhone18,1"),"return from FAQ");
            Need(window.CurrentReference==null,"no writes");
        }
        finally{window.Close();}
        Console.WriteLine($"OK {test} archive checks, {n} rows / {n*31} cells");
    }
}
