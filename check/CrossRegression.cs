using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CarrierPrism;

// Invoke on the headless UI thread, after initialization. The caller owns scratch.
internal static class CrossRegression
{
    internal static void Run(string scratch,string pairFile)
    {
        var path=Path.Combine(scratch,"CrossSelection-"+Guid.NewGuid().ToString("N"));
        var store=new ReferenceStore(path);
        var window=new MainWindow(path){Width=890,Height=570};
        int checks=0;
        void Require(bool ok,string id){if(!ok)throw new InvalidDataException(id);checks++;}
        void Pump(){Dispatcher.UIThread.RunJobs();window.UpdateLayout();Dispatcher.UIThread.RunJobs();}
        void Navigate(int page,bool en=false,bool dark=false){window.Navigate(page,en,dark);Pump();}
        T Get<T>()where T:Control=>window.GetVisualDescendants().OfType<T>().First(t=>t.IsEffectivelyVisible);
        string Labels()=>string.Join('\n',window.GetVisualDescendants().OfType<TextBlock>().Select(t=>t.Text));
        void Wait(Task task)
        {
            for(int i=0;i<2000&&(!task.IsCompleted||window.ReferenceBusy);i++){Pump();Thread.Sleep(6);}
            if(!task.IsCompleted||window.ReferenceBusy)throw new TimeoutException();
            task.GetAwaiter().GetResult();Pump();
        }
        try
        {
            window.Show();Pump();
            bool mac=OperatingSystem.IsMacOS();
            var main=mac?RawInputModifiers.Meta:RawInputModifiers.Control;
            var other=mac?RawInputModifiers.Control:RawInputModifiers.Meta;
            foreach(var (page,term)in new[]{(0,"25020"),(1,"A3523"),(2,"IMS")})
            {
                Navigate(page);var field=Get<TextBox>();field.Text=term;Pump();
                foreach(var mod in new[]{other,main|other,main|RawInputModifiers.Alt,main|RawInputModifiers.Shift,main})
                {
                    Get<Button>().Focus();Pump();
                    window.KeyPressQwerty(PhysicalKey.F,mod);
                    window.KeyReleaseQwerty(PhysicalKey.F,mod);Pump();
                    Require(mod==main?field.IsFocused&&field.SelectedText==term:!field.IsFocused,$"shortcut-{page}-{mod}");
                }
            }

            Navigate(0);Get<TextBox>().Text="";Pump();
            var chooser=Get<ComboBox>();
            var labels=chooser.Items.OfType<string>().ToList();
            int phone=labels.FindIndex(s=>s.Contains("24B156"));
            int tablet=labels.FindIndex(s=>s.Contains("iPad")&&s.Contains("24C69"));
            Require(phone>=0&&tablet>=0,"reference choices");
            chooser.SelectedIndex=phone;Pump();
            var list=Get<ListBox>();
            int tele2=list.Items.OfType<string>().ToList().FindIndex(s=>s.StartsWith("Tele2_ru ",StringComparison.Ordinal));
            Require(tele2>=0,"Tele2 row");list.SelectedIndex=tele2;Pump();
            chooser.SelectedIndex=tablet;Pump();
            Require(Get<ListBox>().SelectedIndex==-1,"unrelated package");
            Navigate(0,false,true);Require(Get<ListBox>().SelectedIndex==-1,"choice after theme");
            Navigate(0,true,true);Require(Get<ListBox>().SelectedIndex==-1,"choice after language");
            Navigate(2);Navigate(0);Require(Get<ListBox>().SelectedIndex==-1,"choice after returning");
            Get<TextBox>().Text="=MegaFon_ru";Pump();
            Require(Get<ListBox>().SelectedItem?.ToString()?.StartsWith("MegaFon_ru ")==true,"explicit search");

            // Publish a known set locally while the window has only built-in examples.
            var expected=store.Apply(store.PreviewFile(pairFile,"")).Active!;
            var loading=window.ReloadReference();
            window.Navigate(4,false,false);window.Navigate(0,false,false);Wait(loading);
            Require(window.CurrentReference?.Sha256==expected.Sha256&&Get<ListBox>().ItemCount==expected.Count,"load survives navigation");
            File.WriteAllBytes(store.StatePath,[0,1,2,3]);Wait(window.ReloadReference());
            Require(window.CurrentReference?.Sha256==expected.Sha256&&Get<ListBox>().ItemCount==expected.Count,"last readable data");
            Require(Labels().Contains("прошлый набор")&&!Labels().Contains("встроенные примеры",StringComparison.OrdinalIgnoreCase),"last readable label");
            Navigate(0,true);
            Require(Labels().Contains("previous local set")&&!Labels().Contains("built-in examples",StringComparison.OrdinalIgnoreCase),"last readable label en");
            Require(new FileInfo(store.StatePath).Length==4,"preserve saved file");
            Console.WriteLine($"cross-regression | {checks} passed");
        }
        finally
        {
            window.Close();
            if(File.Exists(store.StatePath))File.Delete(store.StatePath);
            if(Directory.Exists(path))Directory.Delete(path);
        }
    }
}