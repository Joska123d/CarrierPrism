using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// The device view and the shareable summary must agree. Keep the engine's
// zero-padding rule: 73.0, 73.00 and 73.0.0 describe the same version.
internal static class AssignmentComparison
{
    // A degraded USB reply can still carry fields from a previous catalog.
    // Drop those only in the display copy. Keep the actual USB row and its ownership.
    internal static SimLine ForDisplay(CatalogData source,SimLine row)=>source.Ready?row:
        row with{CatalogSource="unknown",CatalogMatch="unknown",CatalogIdentifier="",CatalogVersion=""};
    internal static string Verified(SimLine line)
    {
        if(line.CatalogSource is not ("firmware" or "local")||line.CatalogProfile.Length==0||
           string.IsNullOrWhiteSpace(line.Profile))return "unknown";
        if(line.Profile!=line.CatalogProfile)return line.CatalogMatch=="different"?"different":"unknown";
        if(line.CatalogMatch=="same-id")return "same-id";
        static int[]? Parts(string value)
        {
            if(value is not {Length:>0 and <=48})return null;
            var input=value.Split('.');
            if(input.Length>7)return null;
            int[] parts=new int[7];
            for(int i=0;i<input.Length;i++)
            {
                if(input[i].Length is 0 or >6||!input[i].All(char.IsAsciiDigit))return null;
                parts[i]=int.Parse(input[i],System.Globalization.CultureInfo.InvariantCulture);
            }
            return parts.Any(n=>n>0)?parts:null;
        }
        if(Parts(line.Version) is not {} device||Parts(line.CatalogVersion) is not {} catalog)return "unknown";
        int order=device.AsSpan().SequenceCompareTo(catalog);
        string state=order==0?"same":order<0?"older":"newer";
        return state==line.CatalogMatch?state:"unknown";
    }
}

// A separate, opt-in export. Never pass UI strings, imported history, paths,
// identifiers, network names or the user's SIM labels to the clipboard.
internal sealed partial class SupportReport
{
    internal static string? AssignmentSummary(CatalogData source)
    {
        if(source.Target is not {Product:{Length:>0}} target||source.Lines==null)return null;
        static string L(string ru,string en)=>Locale.Choose(ru,en);
        static bool SafeVersion(string value)=>value is {Length:<=8}&&NumericVersion().IsMatch(value);
        static string Label(string name,string version)=>name+(SafeVersion(version)?" "+version:"");
        static bool Known(string name)=>name is {Length:>0 and <=100}&&PublicVocabulary.IsPackage(name);
        string device=PublicVocabulary.Model(target.Product)==null?L("Устройство Apple","Apple device"):Device(target);
        if(Locale.English)device=device.Replace("3-го поколения","3rd generation").Replace("12,9″","12.9″")
            .Replace("до 512 ГБ","up to 512 GB").Replace(" ТБ"," TB");
        var text=new List<string>{
            "CarrierPrism "+AppVersion+" · "+L("Сверка привязок","Assignment check"),device};
        bool found=false;
        foreach(var slot in new[]{"kOne","kTwo"})
        {
            if(!source.Lines.TryGetValue(slot,out var line)||line==null)continue;
            if(line.Identified!=true)
            {
                text.Add("");
                text.Add((slot=="kOne"?"SIM 1":"SIM 2")+" · "+AssignmentReading.Incomplete);
                continue;
            }
            found=true;
            line=AssignmentComparison.ForDisplay(source,line);
            bool live=Known(line.Profile);
            bool fromBuild=line.CatalogSource=="firmware";
            bool knownRef=(fromBuild||line.CatalogSource=="local")&&Known(line.CatalogProfile);
            string actual=live?Label(line.Profile,line.Version):
                string.IsNullOrWhiteSpace(line.Profile)?L("не прочитан","unreadable"):L("имя скрыто","name withheld");
            text.Add("");
            text.Add((slot=="kOne"?"SIM 1":"SIM 2")+L(" · На устройстве · "," · On device · ")+actual);
            if(ConfirmationCheck.General(line.Profile))text.Add(AssignmentReading.Generic);
            if(knownRef)
            {
                string origin=fromBuild?L("Каталог сборки","Build catalog"):L("Локальная справка","Local reference");
                text.Add(origin+" · "+Label(line.CatalogProfile,line.CatalogVersion));
            }
            else if((fromBuild||line.CatalogSource=="local")&&line.CatalogProfile.Length>0)
                text.Add(L("Имя профиля из каталога скрыто","Catalog profile name withheld"));
            else text.Add(L("Нет подтверждённого соответствия в каталоге","No confirmed catalog match"));
            if(live&&knownRef)
            {
                string state=AssignmentComparison.Verified(line);
                if(state is "same" or "older" or "newer"&&(!SafeVersion(line.Version)||!SafeVersion(line.CatalogVersion)))
                    state="same-id";
                string result=state switch
                {
                    "different"=>L("Названия различаются","Different profile names"),
                    "same"=>L("Имя и версия совпадают","Name and version match"),
                    "older"=>L("На устройстве более ранняя версия","Earlier version on device"),
                    "newer"=>L("На устройстве более новая версия","Newer version on device"),
                    "same-id"=>L("Имя совпадает, версия не подтверждена","Name matches, version unconfirmed"),
                    _=>L("Результат сравнения не подтверждён","Comparison unconfirmed")
                };
                text.Add(result);
            }
            var note=AssignmentReading.Notice(line);
            if(note!="")text.Add(note);
        }
        if(!found)return null;
        if(!source.Ready)text.Add(L("Каталог сборки недоступен.","Build catalog unavailable."));
        text.Add("");
        text.Add(L("По этой сверке нельзя определить, осталась ли привязка AirLift.",
                   "This check cannot establish whether an AirLift assignment remains."));
        return string.Join(Environment.NewLine,text);
    }
}

internal sealed partial class ShellWindow
{
    void ShowAssignmentSummary(CatalogData source)
    {
        static string L(string ru,string en)=>Locale.Choose(ru,en);
        var currentRows=AssignmentReading.Capture(source);
        bool Current()=>currentRows()&&!closed&&!closing&&!busy&&!writing&&!waitingForClose&&!trustPaused&&current==Section.Recovery&&
            Connected&&!adapterUncertain&&ReferenceEquals(source,connected);
        void Outdated()=>sheet.Explain(L("Обновите сверку","Refresh the comparison"),
            L("Данные изменились. Прочитайте устройство по USB и откройте сводку заново.",
              "The data has changed. Read the device via USB and reopen the summary."),"warning");
        if(!Current()||SupportReport.AssignmentSummary(source) is not {} snapshot){Outdated();return;}
        var body=Stack();
        body.Put(Body(L("Проверьте текст перед копированием. Номера, идентификаторы SIM и устройства, файлы и журнал исключены. Программа ничего не отправляет.",
                        "Review the text before copying. Phone numbers, SIM and device IDs, files and logs are excluded. Nothing is sent."),
                        13.5,"Secondary").Pad(0,0,0,14));
        var exact=Text(snapshot,14,"Ink",false,true);
        Locale.Preserve(exact);
        exact.Name="AssignmentsPayload";
        body.Put(Card(exact,16));
        var note=Body("",13.5,"Secondary");
        note.Show(false);
        AutomationProperties.SetLiveSetting(note,AutomationLiveSetting.Polite);
        body.Put(note.Pad(0,10));
        var back=Btn(L("Назад","Back"),()=>{
            if(!sheet.Owns(body))return;
            sheet.Hide();
            ShowAssignments();
        });
        back.Name="AssignmentsBack";
        var copy=Btn(L("Скопировать","Copy"),()=>{
            if(!sheet.Owns(body))return;
            if(!Current()||SupportReport.AssignmentSummary(source)!=snapshot||exact.Text!=snapshot){Outdated();return;}
            bool ok=TryCopy(snapshot);
            note.Text=ok?L("Сводка скопирована.","Summary copied."):
                L("Буфер обмена занят. Повторите копирование.","Clipboard unavailable. Try copying again.");
            note.Ink(ok?"Good":"Warning");
            note.Show(true);
            note.BringIntoView();
        },"copy","Primary");
        copy.Name="AssignmentsCopy";
        sheet.ShowContent(L("Сводка для 4PDA","Summary for 4PDA"),body,[back,copy],"copy",610,focus:back);
    }
}
