using Avalonia;
using Avalonia.Controls;

namespace CarrierPrism;

public sealed partial class MainWindow
{
    Control RevisionPicker(ProfileCursor state,ProfileRow selected,Action render)
    {
        var current=Library.Archive.Match(state.Current(catalogs).Target);
        if(current==null||selected.Bundled||selected.Notes==null)
        {
            state.ResetComparison();
            return ProfileTable(state,selected,render);
        }
        var cancel=ActionButton(T("Назад","Back"),()=>{state.PickingVersion=false;render();});
        var list=Stack(7);
        foreach(var edition in Library.Archive.For(current.Product))
        {
            if(edition==current)continue;
            var candidate=Library.Archive.Find(edition,selected.Name);
            if(candidate==null)continue;
            string label=edition.Release.Describe(edition.Device.SystemName);
            int n=Library.Compare(candidate,selected,true).Length;
            var action=ActionButton(T("Сравнить","Compare"),()=>
            {
                state.ResetComparison();
                state.Baseline=candidate;
                state.ComparingBuild=edition.Build;
                state.Differences=n>0;
                render();
            },true,T("Сравнить с ","Compare with ")+label);
            var stat=n==0?T("поля совпадают","matching fields"):
                T("различий ","differences ")+n+" / "+Library.Book.Fields.Length;
            list.Children.Add(Box(Row("*,Auto",Stack(4,Text(label,14,Ink,true),
                Text(T("Профиль ","Profile ")+candidate.Version+"  ·  "+stat,13,Muted)),action),12,CanvasColor));
        }
        if(list.Children.Count==0)
            list.Children.Add(Text(T("В других каталогах этой модели такой профиль не найден.",
                "No other catalog for this model contains this profile."),15,Muted));
        var heading=Stack(7,Row("*,Auto",Text(ProfileTitle(selected),19,Ink,true),cancel),
            Text(Library.ModelName(current.Title,en),14,Accent,true),
            Text(T("Выбери другую сборку. Учитываются значения и их источники. Номер версии сам по себе не считается отличием.",
                "Pick another build. Differences include values and their sources. A version change alone does not count."),13,Muted));
        heading.Margin=new(0,0,0,13);
        return Column("Auto,*",heading,Scroll(list));
    }
}
