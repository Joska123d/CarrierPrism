#if QA
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void CheckCatalogSearch(CatalogData catalog)
    {
        var model=new CatalogModel([]);
        model.Update(catalog);
        var cases=new (string Term,string Expected,ProfileFilter Filter)[]
        {
            ("MobiCom Mongolia","MobiCom_mn 73.0",ProfileFilter.All),
            ("МТС РФ","MTS_ru 73.0",ProfileFilter.All),
            ("МТС РБ","MTS_by 73.0",ProfileFilter.All),
            ("Vodafone United Kingdom","Vodafone_uk 73.0",ProfileFilter.All),
            ("Vodafone HUN","Vodafone_hu 73.0",ProfileFilter.All),
            ("@us =ATT_US","ATT_US 73.0.3",ProfileFilter.All),
            ("@GB =O2_UK","O2_UK 73.0",ProfileFilter.All),
            ("эпик Кипр 72.0","MTN_cy 72.0",ProfileFilter.All),
            ("Tele2,Россия;73.0","Tele2_Sberbank_ru 73.0|Tele2_ru 73.0",ProfileFilter.All),
            ("72.0/MTN|Cyprus","MTN_cy 72.0",ProfileFilter.All),
            ("1&1 Germany =1and1_de","1and1_de 73.0",ProfileFilter.All),
            ("250-20","Tele2_ru 73.0",ProfileFilter.All),
            ("25002","MegaFon_ru 73.0",ProfileFilter.All),
            ("250 99","VimpelCom_ru 73.0",ProfileFilter.All),
            ("257-02","MTS_by 73.0",ProfileFilter.All),
            ("25701 velcom","mobilkom_by 73.0",ProfileFilter.All),
            ("257/04","life_by 73.0",ProfileFilter.All),
            ("25011","MegaFon_Yota_ru 73.0",ProfileFilter.All),
            ("25050","Tele2_Sberbank_ru 73.0",ProfileFilter.All),
            ("25001 @BY","",ProfileFilter.All),
            ("=Tele2_ru","Tele2_ru 73.0",ProfileFilter.All),
            ("=MTN_cy","MTN_cy 72.0|MTN_cy 73.0",ProfileFilter.All),
            ("ьщишсщь_ьт","MobiCom_mn 73.0",ProfileFilter.All),
            ("Т2","Tele2_ru 73.0",ProfileFilter.All),
            ("Cyprus","MTN_cy 72.0",ProfileFilter.Included),
        };
        var failures=new List<string>();
        foreach(var (term,expected,filter) in cases)
        {
            model.Query(term,filter);
            string result=string.Join("|",model.View.Cast<ProfileRow>()
                .Select(r=>r.Caption).Order(StringComparer.Ordinal));
            Lab.Log($"Profile search {term} => {result}");
            if(result!=expected||model.Search!=term)failures.Add(term);
        }
        Lab.Require(failures.Count==0,"catalog search sets, mismatches: "+string.Join(", ",failures));
        // A shared network code does not identify a virtual operator. A search
        // by brand should still find a profile even if the MNC is ambiguous.
        foreach(var (term,expected) in new (string,string)[]{
            ("Йота","MegaFon_Yota_ru"),("Yota","MegaFon_Yota_ru"),
            ("МегаФон","MegaFon_ru"),("=MegaFon_ru","MegaFon_ru"),
            ("MegaFon","MegaFon_Yota_ru|MegaFon_ru"),
            ("25002 Йота",""),("25011 Yota","MegaFon_Yota_ru"),
            ("25020 СберМобайл",""),("СберМобайл","Tele2_Sberbank_ru")})
        {
            model.Query(term,ProfileFilter.All);
            var names=string.Join("|",model.View.Cast<ProfileRow>().Select(r=>r.Name).Order(StringComparer.Ordinal));
            Lab.Log($"Profile brand {term} => {names}");
            Lab.Require(names==expected,"carrier name and shared network code "+term+" => "+names);
        }
        foreach(string shortQuery in new[]{"","r","ru","gb","73","7","T2","а1","a1","ё","О2","73,0"})
        {
            var old=new ProfileSearch(shortQuery);
            model.Query(shortQuery,ProfileFilter.All);
            var keys=model.View.Cast<ProfileRow>().Select(r=>r.Key).ToHashSet();
            Lab.Require(model.Rows.All(r=>old.Match(r.Index)==keys.Contains(r.Key)),
                "short query and punctuation parity "+shortQuery);
        }
        foreach(var invalid in new[]{"@","=","@RU @BY","@US @GB","25000","25799",
            "25002 25011","=MTN_cy =MTS_ru","=MTN","=@","@XXX","25062"})
        {
            model.Query(invalid,ProfileFilter.All);
            Lab.Require(model.View.IsEmpty,"no partial result "+invalid);
        }
        model.Query("@CY =mtn_CY",ProfileFilter.Cached);
        var row=model.View.Cast<ProfileRow>().Single();
        Lab.Require(row.Name=="MTN_cy"&&row.Version=="73.0","name, region and local state intersect");
        var prior=row.Data;
        row.RemoveMarked=true;
        model.Apply([prior with{GlobalFlag=true}]);
        Lab.Require(model.View.IsEmpty&&!row.RemoveMarked,"country change removes hidden deletion check");
        model.Apply([prior]);
        Lab.Require(model.View.Count==1&&!row.RemoveMarked,"no stale deletion after country restored");
        model.Query("250‑02 @ru",ProfileFilter.Cached);
        Lab.Require(model.View.Cast<ProfileRow>().Single().Name=="MegaFon_ru","nonbreaking hyphen in network code");
        model.Query(string.Join(" ",Enumerable.Repeat("Cyprus",512)),ProfileFilter.Included);
        Lab.Require(model.View.Cast<ProfileRow>().Single().Name=="MTN_cy","repeated country names");
    }
}
#endif
