using Microsoft.Win32;

namespace CarrierSelector;

// The title and filter cross into Windows before there is a WPF visual tree.
// Build them when the user clicks, including after a language change.
internal static class NativeDialogs
{
    internal static SaveFileDialog EventLog(DateTime stamp)=>new()
    {
        Title=Locale.Choose("Сохранить журнал без текста сообщений","Save log without message text"),
        Filter=Locale.Choose("Текстовый документ","Text document")+" (*.txt)|*.txt",
        FileName=FormattableString.Invariant($"CarrierPrism-{stamp:yyyyMMdd-HHmmss}.txt"),
        DefaultExt="txt",OverwritePrompt=true,AddExtension=true,
        AddToRecent=false,RestoreDirectory=true,DereferenceLinks=false
    };

    internal static OpenFileDialog ProgramZip(ProjectArchive? archive)
    {
        string title=Locale.Choose("Выберите ZIP с программой","Select the app ZIP file");
        if(archive!=null)
        {
            string revision=archive.Revision==1?"":Locale.Choose(" · редакция "," · revision ")+archive.Revision;
            string name=archive.Product+" "+archive.Version+revision;
            title=Locale.Choose(title+" "+name,"Select the ZIP file for "+name);
        }
        return new OpenFileDialog
        {
            Title=title,Filter=Locale.Choose("Архив программы","App archive")+" (*.zip)|*.zip",
            CheckFileExists=true,Multiselect=false,AddToRecent=false,RestoreDirectory=true,DereferenceLinks=false
        };
    }

    internal static OpenFileDialog ProfileZip(string folder)=>new()
    {
        Title=Locale.Choose("Сверить архив с прошивкой Apple","Compare the archive with Apple firmware"),
        InitialDirectory=folder,Filter=Locale.Choose("Архивы CarrierPrism","CarrierPrism archives")+" (*.zip)|*.zip",
        CheckFileExists=true,Multiselect=false,AddToRecent=false,RestoreDirectory=true,DereferenceLinks=false
    };
}
