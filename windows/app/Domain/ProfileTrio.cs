namespace CarrierSelector;

// One native profile and two documented choices from one frozen source.
// The operator baseline is a catalog entry, never assumed to be installed.
internal sealed record ProfileTrio(GuideFile Native,GuideFile[] Options,int First,int Second)
{
    internal static ProfileTrio? Create(GuideSet set,GuideOperator op,GuideFile? selected)
    {
        if(set.Target.Tablet||string.IsNullOrEmpty(op.Native)||op.Choices.Length<2)return null;
        GuideFile? Available(string key)
        {
            var file=set.Find(key);
            if(file==null||file.Values.Length!=Handbook.Examples.Fields.Length)return null;
            // Do not present an arbitrary copy if a live source is ambiguous.
            return set.Files.Count(x=>x.Id==file.Id&&x.Bundled==file.Bundled)==1?file:null;
        }
        var original=Available(op.Native);
        if(original==null)return null;
        var options=op.Choices.Select(x=>Available(x.Key)).OfType<GuideFile>()
            .Where(x=>x.Id!=original.Id).DistinctBy(x=>x.Id).ToArray();
        if(options.Length<2)return null;
        int first=Math.Max(0,Array.FindIndex(options,f=>f.Id==selected?.Id));
        // Prefer two profiles from the chosen release to a legacy bundled
        // alternative. A user can still explicitly choose a bundled option.
        string? pair=op.Id switch{"mts"=>"Vodafone_ro","mega" or "t2"=>"MobiCom_mn",_=>null};
        var other=options.Where((_,i)=>i!=first).OrderBy(f=>f.Bundled).ThenByDescending(f=>f.Name==pair).First();
        return new(original,options,first,Array.IndexOf(options,other));
    }

    internal const string UnknownNote="В этих строках нет явных значений. По ним нельзя определить, работает ли услуга. Проверьте её на своей SIM.";
    internal bool UsesPreview(int first,int second)=>Native.Preview||Options[first].Preview||Options[second].Preview;
    internal sealed record Field(string Group,string Label,string Baseline,string A,string B)
    {
        static bool Unknown(string s)=>string.IsNullOrWhiteSpace(s)||s is "Нет данных" or "Не задан" or "Не задано" or "Неизвестно";
        internal bool Unspecified=>Unknown(Baseline)&&Unknown(A)&&Unknown(B);
        internal bool Different=>Baseline!=A||Baseline!=B;
        internal bool Includes(ProfileSearch query)=>query.Length==0||query.Match(
            ProfileComparison.SearchIndex(Group,new(Label,Baseline,A))+" "+ProfileRow.Normalize(B));
    }
    internal Field[] Rows(int first,int second)
    {
        if(first==second||first<0||second<0||first>=Options.Length||second>=Options.Length)return [];
        var result=new List<Field>();
        foreach(var attr in ProfileAttribute.Available(false,Native,Options[first],Options[second]))
            result.Add(new(attr.Group,attr.Name,attr.Value(Native),attr.Value(Options[first]),attr.Value(Options[second])));
        foreach(var group in Handbook.Groups)
            foreach(int i in group.Index)
                result.Add(new(group.Title,Handbook.Examples.Fields[i],Native.Values[i],
                    Options[first].Values[i],Options[second].Values[i]));
        return result.ToArray();
    }
    internal string Export(string source,int first,int second,IReadOnlyList<Field> fields,bool table)
    {
        if(fields.Count==0)return "";
        string Clean(string s)=>ComparisonText.Cell(s);
        string Line(params string[] cells)=>string.Join('\t',cells.Select(Clean));
        string[] labels=[Native.LongTitle,Options[first].LongTitle,Options[second].LongTitle];
        string preview=GuideFile.PreviewNote(Native,Options[first],Options[second]);
        var output=new List<string>();
        if(table)
        {
            output.Add(Line("Источник","Раздел","Параметр",labels[0],labels[1],labels[2]));
            string origin=preview==""?source:source+" · "+preview;
            foreach(var row in fields)
                output.Add(Line(origin,row.Group,row.Label,row.Baseline,row.A,row.B));
        }
        else
        {
            output.Add(Clean(source));
            output.Add(string.Join("  /  ",labels.Select(Clean)));
            output.Add("Сначала штатный профиль из каталога, затем два варианта.");
            string? section=null;
            foreach(var row in fields)
            {
                if(section!=row.Group){output.Add("");output.Add(Clean(row.Group));section=row.Group;}
                output.Add("• "+Clean(row.Label)+" — "+string.Join("  /  ",new[]{row.Baseline,row.A,row.B}.Select(Clean)));
            }
            output.Add("");
            if(fields.All(f=>f.Unspecified))output.Add(UnknownNote);
            if(preview!="")output.Add(preview);
            output.Add("Сравнение файлов. Доступность услуг зависит от устройства и сети.");
        }
        return string.Join(Environment.NewLine,output);
    }
}
