using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace CarrierSelector;

// Translate presentation only. Never change an item source, selection key, editable
// value, model, number format or command. A Russian installation needs no resource load.
internal static partial class Locale
{
    static readonly Lazy<Dictionary<string,string>> Table=new(()=>
    {
        using var stream=typeof(Locale).Assembly.GetManifestResourceStream("CarrierSelector.LocaleEnglish.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!;
    });
    static readonly DependencyProperty Keep=DependencyProperty.RegisterAttached("PreserveSource",
        typeof(bool),typeof(Locale),new FrameworkPropertyMetadata(false,FrameworkPropertyMetadataOptions.Inherits));
    static readonly ConditionalWeakTable<DependencyObject,Dictionary<DependencyProperty,(string Ru,string En)>> labels=new();
    static bool queued,painting;
    public static bool English {get;private set;}
    public static event Action? Changed;
    public static string Choose(string ru,string en)=>English?en:ru;
    public static void Preserve(DependencyObject target)=>target.SetValue(Keep,true);
    public static string Display(string? raw)
    {
        if(string.IsNullOrEmpty(raw)||!English||!Cyrillic(raw))return raw??"";
        return Render(raw,0);
    }

    static bool Cyrillic(string text)
    {
        foreach(char c in text)if(c is >= '\u0400' and <= '\u04ff')return true;
        return false;
    }

    public static void Attach(string? language)
    {
        English=language=="en";
        EventManager.RegisterClassHandler(typeof(Window),FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender,_)=>{
                var window=(Window)sender;
                window.LayoutUpdated-=OnLayout;
                window.LayoutUpdated+=OnLayout;
                OnLayout(null,EventArgs.Empty);
            }));
    }
    public static void SetLanguage(string? language)
    {
        if(English==(language=="en"))return;
        English=language=="en";
        if(!English)
        {
            foreach(var pair in labels.ToArray())
                foreach(var (property,values) in pair.Value)
                    if(pair.Key.GetValue(property) is string s&&s==values.En)
                        pair.Key.SetCurrentValue(property,values.Ru);
            labels.Clear();
        }
        Changed?.Invoke();
        if(English)Refresh();
    }

    static void OnLayout(object? s,EventArgs args)
    {
        if(!English||painting||queued)return;
        queued=true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Render,new Action(()=>
        {
            queued=false;
            if(English)Refresh();
        }));
    }

    static void Refresh()
    {
        if(painting)return;
        painting=true;
        try
        {
            foreach(var source in PresentationSource.CurrentSources.OfType<PresentationSource>().ToArray())
                if(source.Dispatcher.CheckAccess()&&!source.IsDisposed&&source.RootVisual is Visual root)
                    Visit(root,root as ShellWindow);
        }
        finally{painting=false;}
    }

    static void Visit(DependencyObject element,ShellWindow? shell)
    {
        if(element is not Visual||(bool)element.GetValue(Keep))return;
        if(element is Window)Translate(element,Window.TitleProperty);
        if(element is Control or TextBlock or Border or Panel)
        {
            Translate(element,AutomationProperties.NameProperty);
            Translate(element,AutomationProperties.HelpTextProperty);
            Translate(element,AutomationProperties.ItemStatusProperty);
            if(element.GetValue(ToolTipService.ToolTipProperty) is TextBlock tip)
            {
                if(!(bool)tip.GetValue(Keep))Translate(tip,TextBlock.TextProperty);
            }
            else Translate(element,ToolTipService.ToolTipProperty);
        }
        // Localize a field's label and hint, but never its editable content.
        if(element is TextBoxBase or PasswordBox)return;
        if(element is TextBlock block)
        {
            if(shell?.RichHeading(block)==true)
            {
                // Editing a Run changes its container's version even if no siblings move.
                foreach(var inline in block.Inlines.ToArray())
                    if(inline is Run)Translate(inline,Run.TextProperty);
                    else if(inline is Span span)
                        foreach(var run in span.Inlines.OfType<Run>().ToArray())Translate(run,Run.TextProperty);
            }
            else Translate(block,TextBlock.TextProperty);
            return;
        }
        if(element is AccessText)Translate(element,AccessText.TextProperty);
        int n=VisualTreeHelper.GetChildrenCount(element);
        for(int i=0;i<n;++i)Visit(VisualTreeHelper.GetChild(element,i),shell);
    }

    static void Translate(DependencyObject element,DependencyProperty property)
    {
        if(element.GetValue(property) is not string source||!Cyrillic(source))return;
        if(labels.TryGetValue(element,out var cache)&&cache.TryGetValue(property,out var pair)&&pair.En==source)return;
        var translated=Display(source);
        if(translated==source)return;
        labels.GetOrCreateValue(element)[property]=(source,translated);
        element.SetCurrentValue(property,translated);
    }
}
