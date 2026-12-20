#if QA
using System.IO;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void CatalogChecks(Demo demo)
    {
        var feed=demo.Read<CatalogData>("device");
        var first=feed.Rows.First(d=>d.State=="cloud");
        var second=feed.Rows.Last(d=>d.State=="cloud");
        var m=new CatalogModel([]);
        m.Update(feed);
        foreach(var (query,name) in new (string,string)[]{
            ("ьщишсщь_ьт","MobiCom_mn"),("МоБиКом 73","MobiCom_mn"),("vtufajy","MegaFon_ru"),
            ("ntkt2","Tele2_ru"),("Т2","Tele2_ru"),("ьет Кипр","MTN_cy"),("MOBICOM-mn","MobiCom_mn"),
            ("мтс Беларусь","MTS_by"),("df la-zzz","")})
        {
            m.Query(query,ProfileFilter.All);
            Lab.Require(m.Search==query&&(name==""?m.View.IsEmpty:m.View.Cast<ProfileRow>().Any(r=>r.Name==name)),
                        "profile search "+query+" => "+name);
        }
        Lab.Require(!new ProfileSearch("ru").Match("кг")&&!new ProfileSearch("123").Match("321"),
                    "do not transform region codes or version numbers");
        m.Query(first.Name,ProfileFilter.Pending);
        var selected=m.Row(first.Key)!;
        selected.Marked=true;
        var change=first with{State="saved"};
        var other=feed.Target! with{Build="99A1234"};
        var original=feed.Rows.ToArray();
        void Refuse(Action update,string why)
        {
            bool refused=false;
            try{update();}
            catch(InvalidDataException){refused=true;}
            catch(InvalidOperationException){refused=true;}
            Lab.Require(refused&&m.HasSameRows(feed)&&ReferenceEquals(m.Row(first.Key),selected)
                &&selected.Marked&&m.Search==first.Name&&m.View.Contains(selected),why);
        }
        Refuse(()=>m.Update(feed with{Target=other,Rows=[first,first]}),"duplicate rows cannot replace target");
        Refuse(()=>m.Update(feed with{Rows=[change,second with{Name="Other"}]}),"no partial catalog replacement");
        Refuse(()=>m.Update(feed with{Rows=[change,second with{Source="app"}]}),"source is part of identity");
        Refuse(()=>m.Apply([change,second with{Version="70.9"}]),"no partial patch");
        Refuse(()=>m.Apply([change,first]),"duplicate patch rejected");
        Refuse(()=>m.Apply([change,second with{Features=null!}]),"null map rejected");
        Refuse(()=>m.Update(feed with{Target=other,Rows=[null!]}),"missing item rejected");
        Refuse(()=>m.Update(feed with{Target=other,Rows=[second with{State="unknown"}]}),"invalid state rejected");
        m.Apply([change]);
        Lab.Require(selected.State=="saved"&&!selected.Marked&&!m.View.Contains(selected),"valid patch still applied");
        m.Update(feed with{Target=other,Rows=original});
        Lab.Require(m.Target!.Same(other)&&m.Row(first.Key)!.State=="cloud","valid new build accepted");
    }
}
#endif
