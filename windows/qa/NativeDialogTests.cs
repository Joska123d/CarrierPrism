#if QA
using System.IO;
using Microsoft.Win32;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Construct the real native-dialog configuration. Never show a picker, inspect
    // the user's recent files or write an export while this test is running.
    static void NativeDialogChecks(string folder)
    {
        static bool Russian(string value)=>value.Any(c=>c is >= '\u0400' and <= '\u04ff');
        bool original=Locale.English;
        try
        {
            foreach(bool en in new[]{false,true,false})
            {
                Locale.SetLanguage(en?"en":"ru");
                var path=Path.Combine(folder,"Originals");
                var release=new ProjectArchive("1.2.3",2,123,new string('0',64));
                var log=NativeDialogs.EventLog(new DateTime(2026,1,2,3,4,5));
                var profile=NativeDialogs.ProfileZip(path);
                var app=NativeDialogs.ProgramZip(release);
                var plain=NativeDialogs.ProgramZip(null);
                var first=NativeDialogs.ProgramZip(release with { Revision=1 });
                var old=NativeDialogs.ProgramZip(release with { EarlierName=true });
                foreach(var picker in new FileDialog[]{log,profile,app,plain,first,old})
                {
                    bool save=picker==log;
                    Lab.Require(Russian(picker.Title)!=en&&Russian(picker.Filter)!=en&&
                        picker.Filter.Split('|') is [_,var suffix]&&suffix==(save?"*.txt":"*.zip")&&
                        !picker.AddToRecent&&!picker.DereferenceLinks&&picker.RestoreDirectory&&
                        (save||picker is OpenFileDialog{CheckFileExists:true,Multiselect:false}),
                        "localized native caption and filter, private single file selection");
                }
                Lab.Require(profile.InitialDirectory==path&&profile.Title.Contains("Apple")&&
                    app.Title.Contains("CarrierPrism 1.2.3")&&app.Title.EndsWith(en?"revision 2":"редакция 2")&&
                    plain.Title.Contains("ZIP")&&!plain.Title.Contains("1.2.3")&&first.Title.EndsWith("1.2.3")&&
                    old.Title.Contains("CarrierSelector 1.2.3")&&
                    log.FileName=="CarrierPrism-20260102-030405.txt"&&log.AddExtension&&log.OverwritePrompt,
                    "archive version, original product name and neutral log file name");
            }
        }
        finally{Locale.SetLanguage(original?"en":"ru");}
        const string privateText=@"C:\USER_PRIVATE\private.zip";
        foreach(bool english in new[]{false,true})
        {
            foreach(Exception cause in new Exception[]{new PortablePath.TemporaryPathError(),
                new AdapterFiles.RedirectedPath(),new UnauthorizedAccessException(privateText),
                new IOException(privateText,unchecked((int)0x80070070)),new IOException(privateText,unchecked((int)0x80070020)),
                new FileNotFoundException(privateText),new IOException(privateText),new PathTooLongException(privateText),
                new Exception(privateText)})
            {
                string message=Startup.StartupMessage(new Exception(privateText,cause),false,english);
                Lab.Require(!message.Contains(privateText)&&Russian(message)!=english&&message.Contains(SupportReport.AppVersion)&&
                    message.EndsWith($"0x{cause.HResult:X8}"),"localized startup guidance omits private details");
            }
            Lab.Require(Startup.StartupMessage(new Exception(),false,english).Contains("--software")&&
                !Startup.StartupMessage(new Exception(),true,english).Contains("--software"),
                "no software rendering retry loop in either language");
        }
    }
}
#endif
