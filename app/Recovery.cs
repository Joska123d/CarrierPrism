using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace CarrierPrism;

public sealed partial class MainWindow
{
    int method;
    bool closed,opening;
    sealed record Overview(string Title,string Detail,string[] Packages);
    Overview[]? imported;
    int revision;
    internal void Display(string leaf,ReadOnlyMemory<byte> data)
    {
        imported=new[]{false,true}.Select(english=>{
            var (title,desc,packages)=ImportedHistory.Inspect(leaf,data,english);
            return new Overview(title,desc,packages);
        }).ToArray();
    }
    internal static async Task<(string Leaf,int Length)> ReadRecord(string path,byte[] bytes)
    {
        if(bytes.Length!=ImportedHistory.Limit+1)throw new ArgumentException(nameof(bytes));
        string leaf=Path.GetFileName(path).ToLowerInvariant();
        if(leaf is not ("plan.json" or "result.json" or "journal.json"))
        return ("",0);
        var len=await Task.Run(()=>{
            byte[] data;
            try{data=LocalData.Read(path,ImportedHistory.Limit);}
            catch(CarrierPrism.Transfer.Rejected r) when(r.Reason==CarrierPrism.Transfer.Fault.Unsupported&&new FileInfo(path).Length>ImportedHistory.Limit){return bytes.Length;}
            try{data.CopyTo(bytes,0);return data.Length;}
            finally{Array.Clear(data);}
        });
        return (leaf,len);
    }
    async Task OpenHistory()
    {
        if(opening||closed)return;
        int now=++revision;opening=true;
        byte[] bytes=new byte[ImportedHistory.Limit+1];
        try
        {
            if(!StorageProvider.CanOpen)throw new NotSupportedException();
            var files=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{
                Title=T("Выбрать запись CarrierSIM","Choose a CarrierSIM record"),
                AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("CarrierSIM JSON"){Patterns=["*.json","*.JSON"]}]});
            if(files.Count==0)return;
            if(closed||now!=revision){foreach(var picked in files)picked.Dispose();return;}
            imported=null;
            if(page==3)Build();
            var path=SingleFile(files)??throw new IOException();
            var (leaf,len)=await ReadRecord(path,bytes);
            if(!closed&&now==revision)Display(leaf,bytes.AsMemory(0,len));
        }
        catch(NotSupportedException)
        {
            if(!closed&&now==revision)imported=[
                new("Выбор файлов недоступен","Проверь доступность системного окна выбора файлов в этой среде.",[]),
                new("File picker unavailable","Check if the desktop file picker is available in this environment.",[])];
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!closed&&now==revision)imported=[
                new("Не удалось открыть файл","Выбери доступный локальный файл CarrierSIM размером до 128 КБ.",[]),
                new("Could not open the file","Choose a readable local CarrierSIM file up to 128 KB.",[])];
        }
        finally
        {
            Array.Clear(bytes);opening=false;
            if(!closed&&page==3)Build();
        }
    }

    Control RecoveryPage()
    {
        var desc=Text(T("Здесь можно прочитать историю CarrierSIM и понять, что именно было сделано. Данные на устройстве не меняются.",
            "Read a CarrierSIM record and check what was done. This view makes no changes to your device."),15,Muted);desc.LineHeight=23;
        var choose=ActionButton(opening?T("Читаю…","Reading…"):T("Выбрать файл…","Choose file…"),()=>_ = OpenHistory(),true);
        choose.IsEnabled=!opening;
        var history=Stack(14,Text("CarrierSIM",21,Ink,true),desc,Text("plan.json    /    result.json    /    journal.json",14,Accent,true),
            Text(T("Один файл до 128 КБ. Номера SIM и идентификаторы устройства не выводятся.",
                "One file up to 128 KB. SIM numbers and device identifiers are not displayed."),14,Muted),choose);
        if(imported!=null)
        {
            var x=imported[en?1:0];
            var result=Stack(10,Text(x.Title,17,Ink,true),Text(x.Detail,14,Ink));
            if(x.Packages.Length>0)result.Children.Add(Text(T(
                "Примеры с таким именем. Устройство и версия пакета по записи не определяются.",
                "Examples by name. This record cannot identify the device or package version."),13,Muted));
            foreach(string p in x.Packages)
            {
                var sets=catalogs;
                var target=sets[guide.Index].Files.Any(f=>f.Name==p)?guide.Index:Array.FindIndex(sets,s=>s.Files.Any(f=>f.Name==p));
                bool fromBuiltIn=target<0;
                if(fromBuiltIn)
                {
                    sets=Library.Book.Snapshots;
                    target=Array.FindIndex(sets,s=>s.Files.Any(f=>f.Name==p));
                }
                if(target<0)continue;
                result.Children.Add(Text(sets[target].Title,12,Muted));
                var open=ActionButton(p+"   →",()=>{guide=new ProfileCursor{Query="="+p,Index=target};
                    if(fromBuiltIn){catalogs=Library.Book.Snapshots;usingExamples=true;}
                    guide.Bundled=!catalogs[target].Files.Any(row=>row.Name==p&&!row.Bundled);
                    Navigate(0,en,dark);},false,T("Найти профиль в каталоге","Find profile in catalog"));
                result.Children.Add(open);
            }
            history.Children.Add(Box(result,14,Tint));
            history.Children.Add(ActionButton(T("Очистить результат","Clear result"),()=>{++revision;imported=null;Build();}));
        }
        var guidance=Stack(15,Text(T("Как вернуться к оператору","Restoring carrier settings"),21,Ink,true),
            Text(T("Каким способом меняли настройки?","How were the settings changed?"),15,Muted));
        var options=new ComboBox{ItemsSource=en?new[]{"Unknown","IPCC","AirLift","Configuration profile (.mobileconfig)"}:
            new[]{"Неизвестно","IPCC","AirLift","Профиль конфигурации (.mobileconfig)"},SelectedIndex=method,
            HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Stretch,CornerRadius=new(8),MinHeight=39};
        var host=PanelHost();
        void Explain()
        {
            if(options.SelectedIndex<0)return;
            method=options.SelectedIndex;
            string[] steps=method switch{
                1=>[T("Для назначения IPCC","For an IPCC assignment"),
                    T("В полной версии для Windows открой «Восстановление → Сверить привязки». Прочитай iPhone по USB и выбери одну SIM. Проверь линию и ожидаемый профиль до подтверждения сброса IPCC.",
                      "Open Recovery in the full Windows app. Compare profiles over USB, select one SIM and check the line and expected profile before confirming an IPCC reset."),
                    T("Если профиль неизвестен или прошлая операция не завершена, остановись и повтори чтение. После сброса дождись проверки. Правило AirLift при этом может остаться.","If the target or the previous result is unknown, stop and re-read. After a reset, wait for verification. A separate AirLift rule may remain.")],
                2=>[T("Нужна отдельная проверка","A separate check is needed"),
                    T("Старое правило AirLift может сохраниться после возврата штатного пакета. Совпадение имени и версии профиля не подтверждает снятия правила.",
                      "An old AirLift rule can persist after restoring a carrier package. Matching the profile name and version cannot confirm its removal."),
                    T("На iOS 27.2.1 (24B156) снятие старого правила без стирания данных или замены SIM не подтверждено. Не повторяй сброс IPCC и не удаляй eSIM ради проверки.",
                      "On iOS 27.2.1 (24B156) removal without erasure or SIM replacement remains unconfirmed. Do not repeat IPCC resets or delete your eSIM to test it.")],
                3=>[T("Проверь установленный профиль","Identify the installed profile"),
                    T("На iPhone открой «Настройки → Основные → VPN и управление устройством». Проверь название и организацию.",
                      "On iPhone, open Settings → General → VPN & Device Management. Check the name and organization."),
                    T("Удаление профиля затрагивает связанные данные и настройки. Не удаляй чужой или рабочий профиль. Правила AirLift в этом списке не проверяются.",
                      "Removing a profile affects its associated data and settings. Do not remove work or unfamiliar profiles. This list cannot verify AirLift rules.")],
                _=>[T("Начни со сверки","Start by checking"),
                    T("На iPhone открой «Настройки → Основные → Об этом устройстве». Посмотри версию оператора для каждой SIM. В полной версии для Windows доступна сверка по USB.",
                      "On iPhone, open Settings → General → About and check the carrier version for each SIM. USB comparison is available in the full Windows app."),
                    T("В плане записано намерение. Итог смотри в результате операции. По имени профиля нельзя узнать, какая программа его назначила.",
                      "A plan describes intent. Check the result for the outcome. A profile name cannot identify the app that assigned it.")]
            };
            var box=Stack(13,Text(steps[0],17,Accent,true));
            foreach(var s in steps.Skip(1)){var line=Text(s,15,Ink);line.LineHeight=23;box.Children.Add(line);}
            host.Content=box;
        }
        options.SelectionChanged+=(_,_)=>Explain();
        guidance.Children.Add(options);guidance.Children.Add(host);Explain();
        var left=Box(Scroll(history),22);left.Margin=new(0,0,14,0);
        return Row("*,1.12*",left,Box(Scroll(guidance),22));
    }
}
