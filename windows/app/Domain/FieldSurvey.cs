namespace CarrierSelector;

// One file of one name in one device/build pair. Count declarations,
// not users, networks or independent tests. Neither the local profile
// nor the OS from a different device is inferred from this survey.
internal sealed record DeclarationGroup(int Examined,int Boards,int Declared,
    int Withheld,DeclarationGroup.Example[] Entries,DeclarationGroup.Context[] Related)
{
    internal sealed record Context(ReadingSource Kind,string Value,string Source,string Path,
        int Count,Firmware Target,string Edition,string Revision);
    internal int Assisted=>Related.Where(x=>x.Kind!=ReadingSource.Omitted).Sum(x=>x.Count);
    internal int Absent=>Related.Where(x=>x.Kind==ReadingSource.Omitted).Sum(x=>x.Count);
    internal sealed record Example(string Value,int Count,Firmware Target,
        string Edition,string Revision,bool Board,bool Alternate);
}

internal sealed record SurveyColumn(int Index,string Name,DeclarationGroup Same,
    DeclarationGroup Others)
{
    public override string ToString()=>Name;
}

internal static class FieldSurvey
{
    sealed record Sample(Firmware Target,string Edition,string When,string Version,
        int Flags,string[] Text,string Trace,bool Alternate,GuideFile Profile);

    static DeclarationGroup Summary(Sample[] all,int boards,int index)
    {
        int claimed=0,untyped=0;
        var examples=new Dictionary<string,DeclarationGroup.Example>(StringComparer.Ordinal);
        var related=new Dictionary<(ReadingSource,string,string,string),DeclarationGroup.Context>();
        foreach(var point in all)
        {
            char origin=point.Trace[2+index];
            if((point.Flags&(1<<index))==0)
            {
                // Use the reader from the actual card. Never promote a
                // regional rule or a conditional SIM setting to a literal.
                var reading=FieldReading.For(point.Profile,Handbook.Examples.Fields[index]);
                if(reading.Indirect||reading.Kind==ReadingSource.Omitted)
                {
                    var key=(reading.Kind,reading.Source,reading.Value,reading.Path);
                    if(related.TryGetValue(key,out var sibling))
                        related[key]=sibling with{Count=sibling.Count+1};
                    else
                        related.Add(key,new(reading.Kind,reading.Value,reading.Source,reading.Path,1,
                            point.Target,point.Edition,point.Version));
                }
                else untyped++;
                continue;
            }
            string value=index==26
                ?Handbook.Center(FileTrace.Read(point.Profile).Trace)?.Lookup??"Указан центр MMS":point.Text[index];
            claimed++;
            if(examples.TryGetValue(value,out var found))
                examples[value]=found with{Count=found.Count+1};
            else
                examples.Add(value,new(value,1,point.Target,point.Edition,point.Version,
                    origin=='b',index==4&&point.Alternate));
        }
        return new(all.Length,boards,claimed,untyped,
            examples.Values.OrderByDescending(x=>x.Count).ToArray(),
            related.Values.OrderBy(x=>x.Kind==ReadingSource.Omitted)
                .ThenByDescending(x=>x.Count).ToArray());
    }

    internal static SurveyColumn[] Find(ArchiveLibrary book,Firmware target,string package)
    {
        int name=Array.IndexOf(book.Names,package);
        if(name<0||!PhoneModel.MatchesBoard(target.Product,target.Hardware))return [];
        var candidates=new List<Sample>();
        foreach(var page in book.Pages)
        {
            bool own=target.Product==page.Product;
            if(own&&target.Build==page.Build||page.Target.Tablet!=target.Tablet||
                own&&!page.Hardware.Equals(target.Hardware,StringComparison.OrdinalIgnoreCase))continue;
            foreach(int id in page.Ids)
            {
                var row=book.Rows[id];
                if(row[0]!=name)continue;
                var v=book.Variants[row[2]];
                var edition=page.Target;
                var policy=Handbook.SystemFor(edition);
                var entry=book.Entry(id,edition,policy,Handbook.ContextFor(edition,policy));
                candidates.Add(new(edition,page.ToString(),page.Release!.Released,book.Versions[row[1]],
                    v[6],book.Values[v[5]],book.Traces[v[4]],v[7]==1,entry));
                break;
            }
        }
        var sorted=candidates.OrderByDescending(x=>x.When,StringComparer.Ordinal)
            .ThenByDescending(x=>x.Target.Build,StringComparer.Ordinal).ThenBy(x=>x.Target.Product,StringComparer.Ordinal);
        var same=sorted.Where(x=>x.Target.Product==target.Product).ToArray();
        var other=sorted.Where(x=>x.Target.Product!=target.Product).ToArray();
        int devices=other.Select(x=>x.Target.Product).Distinct().Count();
        return Handbook.ForDevice(target.Tablet).SelectMany(g=>g.Index)
            .Select(i=>new SurveyColumn(i,book.Fields[i],Summary(same,same.Length==0?0:1,i),Summary(other,devices,i))).ToArray();
    }
}
