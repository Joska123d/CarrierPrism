namespace CarrierSelector;

// Three distinct profiles from one frozen source. A manually selected
// baseline need not be the operator's default or the installed package.
internal sealed record ProfileTrio(GuideFile Native,GuideFile[] Options,int First,int Second)
{
    internal bool Tablet {get;init;}
    internal bool Manual {get;init;}
    internal bool FromSim {get;init;}
    internal static ProfileTrio? Select(GuideSet set,GuideFile selected,GuideFile? preferred)
    {
        if(!ReferenceEquals(set.Selected(selected.Id),selected)||selected.Values.Length!=Handbook.Examples.Fields.Length)
            return null;
        var choices=set.Comparable().Where(f=>!ReferenceEquals(f,selected))
            .OrderBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).ThenBy(f=>f.Bundled)
            .ThenByDescending(f=>f.SortKey,StringComparer.Ordinal).ToArray();
        if(choices.Length<2)return null;
        int first=Math.Max(0,Array.FindIndex(choices,f=>ReferenceEquals(f,preferred)));
        int second=Array.FindIndex(choices,f=>f!=choices[first]&&!f.Bundled&&f.Name==selected.Name);
        if(second<0)second=Array.FindIndex(choices,f=>f!=choices[first]&&!f.Bundled);
        if(second<0)second=first==0?1:0;
        return new(selected,choices,first,second){Tablet=set.Target.Tablet,Manual=true};
    }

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


    // The operator card offers a short, frozen set of exact files. Changing
    // the left column here must never reassign a SIM or a wizard baseline.
    internal ProfileTrio? InOrder(IReadOnlyList<GuideFile> ordered)
    {
        if(FromSim||Manual||Tablet||ordered.Count!=3)return null;
        GuideFile[] all=[Native,..Options];
        if(all.Select(x=>x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=all.Length||
            ordered.Any(f=>!all.Any(item=>ReferenceEquals(item,f)))||
            ordered.Distinct(ReferenceEqualityComparer.Instance).Count()!=3)return null;
        var choices=all.Where(f=>!ReferenceEquals(f,ordered[0])).ToArray();
        int At(int i)=>Array.FindIndex(choices,f=>ReferenceEquals(f,ordered[i]));
        return new(ordered[0],choices,At(1),At(2)){Manual=!ReferenceEquals(Native,ordered[0])};
    }

    internal const string UnknownNote="В основных ключах профилей нет явных значений. По ним нельзя определить, работает ли услуга. Общие правила ОС и дополнительные источники отмечены отдельно.";
    internal const string IncompleteNote="В основных ключах есть неполные данные. Связанные настройки помогают сравнить файлы. Работу услуги нужно проверить на своей SIM.";
    internal bool UsesPreview(int first,int second)=>Native.Preview||Options[first].Preview||Options[second].Preview;
    internal sealed record Field(string Group,string Label,string Baseline,string A,string B)
    {
        internal bool Unspecified=>ComparedValue.MissingKey(Baseline)&&ComparedValue.MissingKey(A)&&ComparedValue.MissingKey(B);
        internal bool HasGap=>ComparedValue.Incomplete(Label,Baseline)||ComparedValue.Incomplete(Label,A)||ComparedValue.Incomplete(Label,B);
        internal bool ExplicitDifference(string value)=>value!=Baseline&&!ComparedValue.Incomplete(Label,Baseline)&&!ComparedValue.Incomplete(Label,value);
        internal bool Different=>Baseline!=A||Baseline!=B;
        internal bool Includes(ProfileSearch query)=>query.Length==0||query.Match(
            ProfileComparison.SearchIndex(Group,new(Label,Baseline,A))+" "+ProfileRow.Normalize(B));
    }
    internal readonly record struct Cells(FieldReading Original,FieldReading First,FieldReading Second)
    {
        internal FieldReading At(int i)=>i==0?Original:i==1?First:Second;
        internal bool Extra=>Original.Indirect||First.Indirect||Second.Indirect;
        internal bool Delta=>Extra&&(Original.Short!=First.Short||Original.Short!=Second.Short)||
            Original.Label=="Адрес центра MMS"&&(CenterDiff(Original,First)||CenterDiff(Original,Second)||CenterDiff(First,Second));
        internal bool DifferentCenter(int i)=>i>0&&Original.Label=="Адрес центра MMS"&&CenterDiff(Original,At(i));
        static bool CenterDiff(FieldReading x,FieldReading y)=>x.Direct&&y.Direct&&x.Secondary!=""&&y.Secondary!=""&&
            x.Secondary!=y.Secondary;
        internal bool Match(ProfileSearch q)=>q.Match(Original.Search+" "+First.Search+" "+Second.Search);
    }
    internal Cells Read(Field row,int first,int second)=>new(FieldReading.For(Native,row.Label,row.Baseline),
        FieldReading.For(Options[first],row.Label,row.A),FieldReading.For(Options[second],row.Label,row.B));
    internal Field[] Rows(int first,int second)
    {
        if(first==second||first<0||second<0||first>=Options.Length||second>=Options.Length)return [];
        var result=new List<Field>();
        foreach(var attr in ProfileAttribute.Available(Tablet,Native,Options[first],Options[second]))
            result.Add(new(attr.Group,attr.Name,attr.Value(Native),attr.Value(Options[first]),attr.Value(Options[second])));
        foreach(var group in Handbook.ForDevice(Tablet))
            foreach(int i in group.Index)
                result.Add(new(group.Title,Handbook.Examples.Fields[i],Native.Values[i],
                    Options[first].Values[i],Options[second].Values[i]));
        return result.ToArray();
    }
    internal string Export(string source,int first,int second,IReadOnlyList<Field> fields,bool table,Func<string,string>? display=null)
    {
        if(fields.Count==0)return "";
        string Clean(string s)=>ComparisonText.Share(s,display);
        string[] Content(Field r)=>ComparisonText.Readings(r.Label,display,(Native,r.Baseline),
            (Options[first],r.A),(Options[second],r.B));
        string Line(params string[] cells)=>string.Join('\t',cells.Select(Clean));
        string[] labels=[Native.LongTitle,Options[first].LongTitle,Options[second].LongTitle];
        string preview=GuideFile.PreviewNote(Native,Options[first],Options[second]);
        var output=new List<string>();
        if(table)
        {
            output.Add(Line("Источник","Раздел","Параметр",labels[0],labels[1],labels[2]));
            string origin=preview==""?Clean(source):ComparisonText.Cell(Clean(source)+" · "+Clean(preview));
            foreach(var row in fields)
                output.Add(origin+"\t"+Line(row.Group,row.Label)+"\t"+string.Join('\t',Content(row)));
        }
        else
        {
            output.Add(Clean(source));
            output.Add(string.Join("  /  ",labels.Select(Clean)));
            output.Add(Clean(FromSim?"Первый файл совпадает с профилем SIM по имени и версии. Далее приведены два варианта.":
                Manual?"Основа сравнения — выбранный файл. Два других профиля приведены для сопоставления.":
                "Сначала штатный профиль из каталога, затем два варианта."));
            string? section=null;
            foreach(var row in fields)
            {
                if(section!=row.Group){output.Add("");output.Add(Clean(row.Group));section=row.Group;}
                output.Add("• "+Clean(row.Label)+" — "+string.Join("  /  ",Content(row)));
            }
            output.Add("");
            if(fields.All(f=>f.Unspecified))output.Add(Clean(UnknownNote));
            else if(fields.Any(f=>f.HasGap))output.Add(Clean(IncompleteNote));
            if(preview!="")output.Add(Clean(preview));
            output.Add(Clean("Сравнение файлов. Доступность услуг зависит от устройства и сети."));
        }
        return string.Join(Environment.NewLine,output);
    }
}
