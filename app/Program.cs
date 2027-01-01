using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("Check")]
namespace CarrierPrism;

public sealed class PrismApp:Application
{
    public override void Initialize()=>Styles.Add(new FluentTheme());
    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow=desktop.Args is ["--window-test"]?WindowTest.Create(desktop):new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.SequenceEqual(new[]{"--self-test"})){Console.OutputEncoding=new System.Text.UTF8Encoding(false);Library.Check();ImportedHistory.SelfTest();return 0;}
        return AppBuilder.Configure<PrismApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
    }
}
