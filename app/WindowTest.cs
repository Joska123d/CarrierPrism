using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Security.Cryptography;

namespace CarrierPrism;

// Optional test of the actual desktop executable. Accepts no input path and
// never uses the working reference store, a user's documents, a network or USB.
internal static class WindowTest
{
    internal static MainWindow Create(IClassicDesktopStyleApplicationLifetime app)
    {
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        var directory=Directory.CreateTempSubdirectory("CrossWindow-");
        string path=directory.FullName;
        if(OperatingSystem.IsMacOS()&&path.StartsWith("/var/",StringComparison.Ordinal)
            &&Directory.ResolveLinkTarget("/var",true)?.FullName=="/private/var")path="/private"+path;
        var store=new ReferenceStore(path);
        string file=Path.Combine(path,"Профили для проверки.cprx");
        var window=new MainWindow(path){Width=1000,Height=690};
        window.Opened+=async (_,_)=>{
            int exit=1;
            try
            {
                await Exercise(window,file,store);
                exit=0;
            }
            catch(Exception failure)
            {
                Console.WriteLine("CHECK FAILED "+failure.GetType().Name+
                    (failure is InvalidDataException ? " "+failure.Message : ""));
            }
            finally
            {
                try
                {
                    if(File.Exists(file))File.Delete(file);
                    if(File.Exists(store.StatePath))File.Delete(store.StatePath);
                    directory.Delete();
                }
                catch{exit=2;}
                Console.WriteLine("WINDOW RESULT "+exit);
                app.Shutdown(exit);
            }
        };
        return window;
    }
    static async Task Exercise(MainWindow w,string file,ReferenceStore store)
    {
        static void Need(bool condition,string name)
        {
            if(!condition)throw new InvalidDataException(name);
            Console.WriteLine("WINDOW "+name);
        }
        IEnumerable<T> View<T>()where T:Control=>w.GetVisualDescendants().OfType<T>().Where(t=>t.IsEffectivelyVisible);
        string Labels()=>string.Join('|',View<TextBlock>().Select(t=>t.Text));
        void Click(string caption)
        {
            var button=View<Button>().FirstOrDefault(b=>b.Content as string==caption&&b.IsEnabled);
            if(button==null)throw new InvalidDataException("button");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Render()
        {
            await Dispatcher.UIThread.InvokeAsync(w.UpdateLayout,DispatcherPriority.Background);
            await Task.Delay(70);
        }
        string Frame()
        {
            using var image=new RenderTargetBitmap(new PixelSize((int)w.Bounds.Width,(int)w.Bounds.Height),new Vector(96,96));
            image.Render(w);
            using var bytes=new MemoryStream();
            image.Save(bytes,new PngBitmapEncoderOptions());
            if(bytes.Length<7000)throw new InvalidDataException("empty render");
            return Convert.ToHexStringLower(SHA256.HashData(bytes.GetBuffer().AsSpan(0,(int)bytes.Length)));
        }
        await Render();
        Need(w.IsVisible&&w.TryGetPlatformHandle() is {} handle&&handle.Handle!=IntPtr.Zero&&w.Bounds.Width>400,"native handle");
        w.Navigate(0,false,false);await Render();
        string profiles=Frame();
        Need(View<ListBox>().Single().ItemCount==679&&Labels().Contains("Tele2_ru")&&Labels().Contains("Правило РФ"),"catalog");
        Console.WriteLine("FRAME guide "+profiles);
        w.Navigate(1,true,true);await Render();
        View<TextBox>().Last().Text="24D5036h";await Render();
        Click("Profiles · 680   ›");await Render();
        View<TextBox>().Single().Text="=MTN_cy";await Render();
        Need(View<ListBox>().Single().ItemCount==1&&Labels().Contains("74.5.1")&&!Labels().Contains("72.0"),"archive");
        Click("Versions");await Render();Click("Compare");await Render();
        Need(Labels().Contains("24D5036h")&&Labels().Contains("24D5036l")&&Labels().Contains("/ 31"),"release comparison");
        using(var reference=Library.Resource("Pair.cprx"))
        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))reference.CopyTo(output);
        w.Navigate(4,true,true);await w.OpenReference(file);await Render();
        Need(w.PendingReference?.Count==2&&!File.Exists(store.StatePath),"preview without writes");
        await w.ApplyReference();await Render();
        Need(w.CurrentReference?.Count==2&&store.Load().Active?.Count==2,"import");
        Click("Compare with…");await Render();
        View<ListBox>().Single().SelectedIndex=1;await Render();
        string comparison=Frame();
        Need(profiles!=comparison&&Labels().Contains("14 / 31"),"local comparison");
        Console.WriteLine("FRAME compare "+comparison);
        w.Navigate(4,true,true);await w.OpenPrevious();await w.ApplyReference();await Render();
        Need(store.Load().Active==null&&w.CurrentReference==null&&View<ComboBox>().Single().ItemCount==19,"restore");
        w.Navigate(2,false,false);await Render();View<TextBox>().Single().Text="мщцшаш";await Render();
        Need(Labels().Contains("VoWiFi"),"dictionary");
        w.Navigate(3,true,false);await Render();
        Need(Labels().Contains("Start by checking"),"recovery default");
        View<ComboBox>().Single().SelectedItem="AirLift";await Render();
        Need(Labels().Contains("AirLift")&&Labels().Contains("Do not repeat IPCC resets"),"recovery help");
        w.Navigate(6,true,false);await Render();View<TextBox>().Single().Text="AirLift";await Render();
        Need(Labels().Contains("result.json")&&Labels().Contains("journal.json"),"FAQ");
    }
}
